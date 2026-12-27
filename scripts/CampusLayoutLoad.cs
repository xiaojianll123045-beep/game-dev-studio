using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized() => GameManager.ValidateSavedCampusLayouts(this);
}

public partial class GameManager
{
    internal static void ValidateSavedCampusLayouts(IndustryCampaignData state)
    {
        if(state.CampusInteriors==null || state.Campus?.Floors==null)throw new JsonException("Missing campus layout");
        foreach (var floor in state.Campus.Floors) {
            if (floor?.Rooms == null) throw new JsonException("Invalid campus room");
            var rules = FloorRules(floor,state.CampusLegacyRetrofits);
            if (floor.Rooms.Any(i=>i==null || !i.Room.Fits(rules)) ||
                !CampusFootprint.Accessible(rules,floor.Id,floor.Rooms.Select(i=>i.Room),floor.Corridors))
                throw new JsonException("Inaccessible campus space");
        }
        state.Campus.RestoreParcels();
        foreach(var (id,style) in state.CampusInteriors)
            if(!ValidInteriorData(style))throw new JsonException($"Invalid campus layout on floor {id}");
        foreach(var floor in state.Campus.Floors){
            var rules = FloorRules(floor,state.CampusLegacyRetrofits);
            int id=floor.Id;
            var original=state.CampusInteriors.GetValueOrDefault(id);
            if(original==null && floor.Rooms.Count==0) continue;
            var rooms=floor.Rooms.Select(i=>i.Room).ToArray();
            if(original!=null && !CampusGeneratedLayout.Valid(original,rooms,rules))throw new JsonException($"Invalid furniture manifest on floor {id}");
            var style=RoomLayout(floor,original,rules);
            state.CampusInteriors[id]=style;
            var furniture=GenerateCampusFurniture(floor,style,[]).ToList();
            if(floor.Id==1){
                // The 2D garage grid is restored separately. Its default cells have no record in this payload.
                foreach(var saved in style.MovedFurniture.Where(p=>IsGarageSlot(CampusPieces.Slot(p)))){
                    var slot=CampusPieces.Slot(saved);var visual=CampusPieces.Skin(saved);
                    if(visual!=null)furniture.Add(saved with {Kind=slot,VisualId=visual});
                }
            }
            if(CheckFreeGeometry(style,rules) && CheckFixtures(floor,style,furniture.ToArray(),rules,loading:true))continue;
            if(floor.Corridors.Count!=0 || floor.Rooms.Any(i=>i.Room.Z+i.Room.Depth!=rules.RoomDepth && i.Room.Z!=rules.FloorDepth-rules.RoomDepth) || !LegacyFurnitureSpacing(floor,style,rules))throw new JsonException($"Obstructed campus layout on floor {id}");
        }
    }
    // Earlier generic arrangements can fail today's full-footprint checks. Reconstruct the
    // old override list only on that failure, preserving the original compatibility test.
    private static bool LegacyFurnitureSpacing(CampusFloor floor, CampusInterior style, CampusRules rules)
    {
        var overrides=style.MovedFurniture.ToList();
        for(int i=0;i<floor.Rooms.Count;i++) {
            var room=floor.Rooms[i].Room;
            var group=style.GeneratedRooms[i];
            var defaults=CampusGeneratedLayout.CreatePieces(room,group.Slot,rules).ToDictionary(p=>p.Kind);
            foreach(var piece in group.Pieces) {
                if(!defaults.TryGetValue(piece.Kind,out var baseline) || piece.VisualId!=baseline.VisualId)return false;
                if(piece==baseline)continue;
                if(room.FacilityId!=null)return false;
                overrides.Add(piece with {Kind=$"{room.Use}/{i}/{piece.Kind.Split('/')[2]}"});
            }
        }
        return LegacyCampusSpacing(floor,style with {MovedFurniture=overrides},rules);
    }
    // Older tools used centre clearance and permitted moving a gallery piece up to the back wall.
    // Retain that tolerance only for objects and bare furniture slots the old tools could write.
    private static bool LegacyCampusSpacing(CampusFloor floor,CampusInterior style,CampusRules rules)
    {
        if(style.Props.Any(p=>p.Kind!="plant") || style.GalleryProps.Any(p=>p.Kind is not ("plant" or "arcade" or "art" or "keyboard")) ||
            style.MovedFurniture.Any(p=>CampusPieces.Skin(p)!=null))return false;
        var slots=RoomLayout(floor,null,rules).GeneratedRooms.SelectMany(r=>r.Pieces).Select(p=>p.Kind).ToHashSet(StringComparer.Ordinal);
        if(style.MovedFurniture.Any(p=>!slots.Contains(p.Kind) && !(floor.Id==1 && IsGarageSlot(p.Kind))))return false;
        var items=style.Props.Concat(style.MovedFurniture).ToArray();
        static Vector2 Center(CampusProp p)=>new(p.X,p.Z);
        for(int i=0;i<items.Length;i++){
            var p=Center(items[i]);if(p.X<.4f||p.X>CR.FloorWidth-.4f||p.Y<.4f||p.Y>CR.FloorDepth-.4f||p.Y>=rules.RoomDepth-.4f && p.Y<=rules.FloorDepth-rules.RoomDepth+.4f)return false;
            if(items.Take(i).Any(other=>p.DistanceSquaredTo(Center(other))<.49f))return false;
        }
        for(int i=0;i<style.GalleryProps.Count;i++)if(style.GalleryProps.Take(i).Any(p=>Center(p).DistanceSquaredTo(Center(style.GalleryProps[i]))<1))return false;
        var seen=new CampusInterior();foreach(var wall in style.Walls){
            Vector2 a=new(wall.X,wall.Z),b=new(wall.EndX,wall.EndZ);
            if(!CampusLayoutAccess.CanWall(rules,seen,a,b,[],floor.Rooms.Select(i=>i.Room)) ||
                items.Any(p=>Geometry2D.GetClosestPointToSegment(Center(p),a,b).DistanceTo(Center(p))<.42f))return false;
            seen.Walls.Add(wall);
        }
        return true;
    }
}
