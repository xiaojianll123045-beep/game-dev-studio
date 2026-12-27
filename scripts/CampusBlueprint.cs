using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record CampusBlueprintFloor(CampusRoom[] Rooms, CampusInterior Interior)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public CampusCorridor[] Corridors {get;init;}
}
public sealed record CampusBlueprint([property: JsonPropertyName("schema_version")] string Version,
    [property: JsonPropertyName("scope")] string Scope, CampusRoom[] Rooms, CampusInterior Interior)
{
    [JsonPropertyName("blueprint_uuid")] public string Id { get; init; }
    [JsonPropertyName("author_name")] public string Author { get; init; }
    [JsonPropertyName("bounding_box_m")] public double[] Bounds { get; init; }
    [JsonPropertyName("estimated_capex_usd")] public double Estimate { get; init; }
    [JsonPropertyName("summary_stats")] public CampusSpatial Summary { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public CampusCorridor[] Corridors {get;init;}
    [JsonPropertyName("floors")] public CampusBlueprintFloor[] Floors { get; init; }
    [JsonPropertyName("preset"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CampusPresetConfiguration Preset { get; init; }
}
public partial class GameManager
{
    private const string CampusLibrary = "user://campus_blueprints";
    private static readonly string[] CampusScopes = ["SINGLE_ROOM", "SINGLE_FLOOR", "WHOLE_BUILDING"];
    private int _blueprintScope, _blueprintRoom;
    private string _blueprintPath;
    private static IEnumerable<string> BlueprintFiles()
    {
        var sources = new[]{ProjectSettings.GlobalizePath(CampusLibrary)}.Concat(ModManager.LoadedMods.Where(ModManager.IsEnabled)
            .Select(m=>Path.Combine(ProjectSettings.GlobalizePath(m.Folder), "campus_blueprints")));
        foreach (var dir in sources.Where(Directory.Exists))
            foreach (var file in Directory.EnumerateFiles(dir, "*.campus_bp").Order(StringComparer.Ordinal)) yield return file;
    }
    private static bool InRoom(CampusRoom room, float x, float z) => CampusFootprint.Contains(CampusFootprint.Boundary(room),new(x,z));
    private CampusBlueprint MakeBlueprint(CampusFloor selected)
    {
        string scope=CampusScopes[_blueprintScope];
        if (ExportCampusPreset(selected, scope) is { } preset) return preset;
        var floors=(scope=="WHOLE_BUILDING" ? Estate.Floors.Where(f=>f.Building==selected.Building).OrderBy(f=>f.Id).ToArray() : [selected]);
        var payload=new List<CampusBlueprintFloor>();
        foreach(var floor in floors) {
            var rooms=floor.Rooms.Select(x=>x.Room).ToArray();
            var style=RoomLayout(floor,Industry.CampusInteriors.GetValueOrDefault(floor.Id),FloorRules(floor));
            if(scope!="SINGLE_ROOM" && floor.Id==1){
                // Garage furniture belongs to the old 2D grid. Capture its visible items as portable props.
                var replicas=CampusFurniture(floor,style).Where(p=>IsGarageSlot(p.Kind)).Select(CampusPieces.PortableGarage);
                style=style with {Props=[..style.Props,..replicas],MovedFurniture=[]};
            }
            if(scope=="SINGLE_ROOM") {
                int i=Math.Clamp(_blueprintRoom,0,rooms.Length-1);var room=rooms[i];
                style=new CampusInterior {Props=style.Props.Where(p=>InRoom(room,p.X,p.Z)).ToList(),
                    GeneratedRooms=[style.GeneratedRooms[i]],NextRoomSlot=style.NextRoomSlot,
                    Walls=style.Walls.Where(w=>InRoom(room,w.X,w.Z)&&InRoom(room,w.EndX,w.EndZ)).ToList()};
                rooms=[room];
            }
            payload.Add(new(rooms,style){Corridors=scope=="SINGLE_ROOM" || floor.Corridors.Count==0?null:floor.Corridors.ToArray()});
        }
        var stats=new CampusEstate {Floors=payload.Select((p,i)=>new CampusFloor {Id=i+1,BuildingId=1,Rooms=p.Rooms.Select(r=>new CampusInstallation(r,0,0,0)).ToList()}).ToList()};
        var first=payload[0];double index=CampusLandIndex(selected.Region), area=CR.FloorWidth*CR.FloorDepth;
        double shell=scope=="WHOLE_BUILDING"?area*(CR.LandPerArea+floors.Length*CR.ShellPerArea):0;
        double fitout=payload.SelectMany(p=>p.Rooms).Sum(r=>r.Area*CR.FitoutPerArea+(r.Use==CampusUse.Lab?r.Units*CR.LabEquipment:0));
        return new("2.3.3",scope,first.Rooms,first.Interior){Id=Guid.NewGuid().ToString("N"),Author=Founder.CompanyName,
            Bounds=[scope=="SINGLE_ROOM"?first.Rooms[0].Width:CR.FloorWidth,4.2*floors.Length,scope=="SINGLE_ROOM"?first.Rooms[0].Depth:CR.FloorDepth],
            Corridors=scope=="SINGLE_FLOOR"?first.Corridors:null,Estimate=(fitout+shell)*index,Summary=stats.Evaluate(CR,"Studio",0,facilityAccess:FacilityAccess),Floors=scope=="WHOLE_BUILDING"?payload.ToArray():null};
    }
    private readonly record struct RoomStamp(int X,int Z);
    private static CampusRoom StampRoom(CampusRoom source,RoomStamp stamp,out Func<float,float> transformZ,out bool mirror)
    {
        mirror=(source.Z<CR.FloorDepth/2)!=(stamp.Z<CR.FloorDepth/2);
        bool flip=mirror;float Z(float z)=>stamp.Z+(flip?source.Depth-(z-source.Z):z-source.Z);
        transformZ=Z;
        return source with {X=stamp.X,Z=stamp.Z,Outline=source.Outline?.Select(p=>new CampusPoint(p.X+stamp.X-source.X,Z((float)p.Z))).ToArray()};
    }
    private static CampusInterior MergeStyle(CampusInterior original,CampusInterior added,int dx,Func<float,float> z,bool mirror)
    {
        CampusProp Move(CampusProp p)=>p with {X=p.X+dx,Z=z(p.Z),Angle=mirror?Mathf.PosMod(180-p.Angle,360):p.Angle};
        var group=added.GeneratedRooms.Single();
        // Preserve the source identity on an empty floor, otherwise allocate a fresh room slot.
        int slot=Math.Max(original.NextRoomSlot,group.Slot);
        var pieces=group.Pieces.Select(p=>Move(p) with {Kind=$"{p.Kind.Split('/')[0]}/{slot}/{p.Kind.Split('/')[2]}"}).ToArray();
        return original with { NextRoomSlot=slot+1, GeneratedRooms=[..original.GeneratedRooms,new() {Slot=slot,Pieces=pieces,ManagedOffice=group.ManagedOffice}],
            Props=[..original.Props,..added.Props.Select(Move)],
            Walls=[..original.Walls,..added.Walls.Select(w=>w with {X=w.X+dx,Z=z(w.Z),EndX=w.EndX+dx,EndZ=z(w.EndZ)})]};
    }
    private CampusRoom OfficialOfficeRoom(int _) => RoomFor(0,0,6,CR.RoomDepth,CampusUse.Office) with {
        FacilityId = OfficialOfficeFacility()
    };
    private string OfficialOfficeFacility() => WorldTechnology.IsAvailable(CampusFacilityAccess.GeometryTech) ? "quiet_code" :
        WorldTechnology.IsAvailable("wide") ? "open_studio" : "garage_desk";
    private CampusBlueprint OfficialBlueprint(string scope,CampusUse use)
    {
        CampusRoom Preset(int x,int z,int width,CampusUse kind,string id)=>RoomFor(x,z,width,CR.RoomDepth,kind) with {FacilityId=id};
        string facility=use switch {CampusUse.Office=>"garage_desk",CampusUse.Lab=>"scope_lab",CampusUse.Amenity=>"coffee_bar",_=>"war_room"};
        var room = Preset(0, 0, 6, use, use == CampusUse.Office ? OfficialOfficeFacility() : facility);
        if(scope=="SINGLE_ROOM")return new("2.3.3",scope,[room],new());
        var floor=new CampusBlueprintFloor([room,Preset(6,0,6,CampusUse.Office,OfficialOfficeFacility()),
            Preset(0,CR.FloorDepth-CR.RoomDepth,6,CampusUse.Collaboration,"review_board")],new());
        return new("2.3.3",scope,floor.Rooms,floor.Interior){Floors=scope=="WHOLE_BUILDING"?
            [floor,new([Preset(0,0,8,CampusUse.Lab,"scope_lab"),Preset(8,0,6,CampusUse.Amenity,"canteen")],new())]:null};
    }
    private string BlueprintFacilityLockReason(CampusBlueprintFloor[] layouts) => layouts?
        .Where(floor => floor?.Rooms != null).SelectMany(floor => floor.Rooms).Select(room => FacilityLockReason(room.FacilityId))
        .FirstOrDefault(reason => reason != null);

    private bool BlueprintSchema(CampusBlueprint bp,out CampusBlueprintFloor[] layouts,CampusFloor target=null)
    {
        layouts=[];
        if(bp?.Version!="2.3.3"||bp.Preset!=null||!CampusScopes.Contains(bp.Scope))return false;
        layouts=bp.Scope=="WHOLE_BUILDING"?bp.Floors:[new(bp.Rooms,bp.Interior){Corridors=bp.Corridors}];
        bool single=bp.Scope=="SINGLE_ROOM";
        var rules=bp.Scope=="SINGLE_FLOOR" && target!=null?FloorRules(target):CR;
        return layouts is {Length:>0 and <=256} && (!single || layouts[0]?.Rooms?.Length==1) &&
            layouts.All(p=>p?.Rooms!=null && (single?p.Corridors is null or {Length:0}:CampusFootprint.Accessible(rules,0,p.Rooms,p.Corridors??[])) && p.Rooms.Length<=rules.FloorWidth*rules.RoomDepth && p.Rooms.All(r=>r.Fits(rules) && CanPlaceFacility(r)) && ValidBlueprintInterior(p.Interior,rules) && CampusGeneratedLayout.Valid(p.Interior,p.Rooms,rules));
    }
    // Keyboard and 2D quick-apply retain the existing nearest-free placement contract.
    private bool PlaceBlueprint(CampusBlueprint bp,CampusFloor target,bool commit,out double cost)
    {
        cost=0;if(InStarterGarage || target==null||target.Division==CampusEstate.Vacant||!BlueprintSchema(bp,out var layouts,target))return false;
        if(bp.Scope!="SINGLE_ROOM")return PlaceBlueprintAt(bp,layouts,target,default,commit,out cost);
        var room=bp.Rooms[0];
        foreach(int z in Enumerable.Range(0,CR.FloorDepth-room.Depth+1).OrderBy(z=>Math.Abs(z-room.Z)))
            foreach(int x in Enumerable.Range(0,CR.FloorWidth-room.Width+1).OrderBy(x=>Math.Abs(x-room.X)))
                if(PlaceBlueprintAt(bp,layouts,target,new(x,z),false,out cost))
                    return !commit||PlaceBlueprintAt(bp,layouts,target,new(x,z),true,out cost);
        return false;
    }
    private CampusFloor[] SiteBuildings(CampusFloor target)=>Estate.Floors.Where(f=>f.Region==target.Region).GroupBy(f=>f.Building)
        .OrderBy(g=>g.Key).Select(g=>g.OrderBy(f=>f.Id).First()).ToArray();
    private static Vector2 SiteCenter(int i)=>new(29+i%5*10,-3-i/5*9);
    private bool PlaceBlueprintAt(CampusBlueprint bp,CampusBlueprintFloor[] layouts,CampusFloor target,RoomStamp stamp,bool commit,out double cost)
    {
        cost=0;
        if (InStarterGarage) return false;
        var access = FacilityAccess;
        if(target.Division==CampusEstate.Vacant || layouts.Any(layout => layout.Rooms.Any(room => !CampusFacilityCatalog.CanUse(room, access))))return false;
        bool whole=bp.Scope=="WHOLE_BUILDING",single=bp.Scope=="SINGLE_ROOM";
        var targetRules=FloorRules(target);
        var current=RoomLayout(target,Industry.CampusInteriors.GetValueOrDefault(target.Id),targetRules);
        if(bp.Scope=="SINGLE_FLOOR" && (target.Id==1 && _roomMgr.CampusGaragePlacements().Any() || target.Corridors.Count!=0 || target.Rooms.Count!=0 || current.Props.Count+current.Walls.Count+current.MovedFurniture.Count+current.GalleryProps.Count>0 || current.WarmLight || current.Facade!="era"))return false;
        var draft=new CampusEstate {Floors=[],NextId=Estate.NextId,PreferredTier=target.Tier};
        var styles=new Dictionary<int,CampusInterior>();double total=0,index=CampusLandIndex(target.Region);
        bool Quote(double n){total+=n;return true;}
        var copy=new CampusFloor {Id=target.Id,Division=target.Division,Region=target.Region,Shell=target.Shell,Land=target.Land,Rooms=[..target.Rooms],Corridors=[..target.Corridors]};
        if(!whole)draft.Floors.Add(copy);
        CampusFloor first=null;
        foreach(var layout in layouts){
            var f=whole?draft.Open(CR,target.Region,target.Division,GameMonth,index,true,Quote,first):copy;
            first??=f;var rooms=layout.Rooms;
            var rules=whole?CR:targetRules;
            CampusInterior style;
            try { style=CampusGeneratedLayout.Materialize(layout.Interior,rooms,single?CR:rules); }
            catch(JsonException) {return false;}
            if (rooms.Where((room, i) => room.Use == CampusUse.Office &&
                style.GeneratedRooms[i].Workstations().Count() != room.Capacity(CR)).Any()) return false;
            if(single){
                var moved=StampRoom(rooms[0],stamp,out var transformZ,out var mirror);
                if(!moved.Fits(rules)||f.Rooms.Any(i=>i.Room.Intersects(moved)))return false;
                style=MergeStyle(current,style,moved.X-rooms[0].X,transformZ,mirror);
                rooms=[moved];
            } else {
                style=style with { Props=[..style.Props], Walls=[..style.Walls], GalleryProps=[..style.GalleryProps],
                    MovedFurniture=[..style.MovedFurniture], GeneratedRooms=[..style.GeneratedRooms] };
            }
            if(!single)f.Corridors=[..layout.Corridors??[]];
            if(rooms.Length>0 && !draft.InstallRooms(rules,f,rooms,GameMonth,index,Quote,access))return false;
            if(!CheckFittedInterior(f,style,rules))return false;
            styles.Add(f.Id,style);
        }
        var newFloors=draft.Floors.ToArray();var passages=new List<(CampusFloor Owner,CampusFloor Copy)>();
        if(whole){
            var sites=SiteBuildings(target);var center=SiteCenter(sites.Length);
            for(int i=0;i<sites.Length;i++){
                var near=sites[i];if(near.Division==CampusEstate.Vacant||!near.Owned||center.DistanceSquaredTo(SiteCenter(i))>100)continue;
                var peer=new CampusFloor {Id=near.Id,BuildingId=near.Building,Region=near.Region,Land=near.Land,Shell=near.Shell,PassageFitouts=[..near.PassageFitouts]};
                draft.Floors.Add(peer);
                draft.GeometryChanged();
                if(!draft.Connect(CR,peer,first,GameMonth,index,Quote))return false;
                passages.Add((near,peer));
            }
        }
        cost=total;if(!commit)return true;
        if(total>0 && !PayCampus(total))return false;
        if(whole){Estate.Floors.AddRange(newFloors);Estate.NextId=draft.NextId;_campusFloor=first.Id;
            foreach(var passage in passages)passage.Owner.PassageFitouts=passage.Copy.PassageFitouts;
            Estate.Bridges.AddRange(draft.Bridges);
        }else {target.Rooms=copy.Rooms;target.Corridors=copy.Corridors;}
        foreach(var pair in styles)Industry.CampusInteriors[pair.Key]=pair.Value;
        Estate.GeometryChanged();return true;
    }
    private Rect2 DropArea(CampusBlueprint bp,CampusFloor target,Vector2 at,out bool inside)
    {
        var floor=new Rect2(0,0,CR.FloorWidth,CR.FloorDepth);
        if(bp.Scope=="WHOLE_BUILDING"){
            var parcel=new Rect2(SiteCenter(SiteBuildings(target).Length)-new Vector2(4.5f,3.5f),9,7);inside=parcel.HasPoint(at);return parcel;
        }
        inside=floor.HasPoint(at);if(bp.Scope!="SINGLE_ROOM")return floor;
        var room=bp.Rooms[0];var spaces=target.Spaces();
        var rules=FloorRules(target);
        float left=at.X-room.Width*.5f,top=at.Y-room.Depth*.5f;
        int Snap(float raw,int limit,IEnumerable<int> anchors)=>anchors.Where(n=>n>=0 && n<=limit && Math.Abs(n-raw)<=.8f)
            .OrderBy(n=>Math.Abs(n-raw)).ThenBy(n=>n).FirstOrDefault(Math.Clamp(Mathf.RoundToInt(raw),0,limit));
        int z=Snap(top,CR.FloorDepth-room.Depth,spaces.Where(s=>left+room.Width>s.X-1 && left<s.X+s.Width+1)
            .SelectMany(s=>new[]{s.Z-room.Depth,s.Z+s.Depth}).Append(rules.RoomDepth-room.Depth).Append(rules.FloorDepth-rules.RoomDepth));
        int x=Snap(left,CR.FloorWidth-room.Width,spaces.Where(s=>s.Z<=z+room.Depth && s.Z+s.Depth>=z)
            .SelectMany(s=>new[]{s.X-room.Width,s.X+s.Width}).Append(0).Append(CR.FloorWidth-room.Width));
        return new(x,z,room.Width,room.Depth);
    }
    private void AddCampusBlueprints(Container row,CampusFloor floor,Action<Container,string,Action,bool> button)
    {
        var scopes=new OptionButton();Theme.StyleOptionButton(scopes);foreach(var key in CampusScopes)scopes.AddItem(CText(key));scopes.Select(_blueprintScope);
        scopes.ItemSelected+=i=>{_blueprintScope=(int)i;DrawCampusTools();};row.AddChild(scopes);
        if(_blueprintScope==0 && floor.Rooms.Count>0){var rooms=new OptionButton();Theme.StyleOptionButton(rooms);foreach(var r in floor.Rooms) rooms.AddItem($"{CampusFacilityCatalog.RoomName(r.Room.FacilityId,r.Room.Use)} ({r.Room.X},{r.Room.Z})");_blueprintRoom=Math.Clamp(_blueprintRoom,0,floor.Rooms.Count-1);rooms.Select(_blueprintRoom);rooms.ItemSelected+=i=>_blueprintRoom=(int)i;row.AddChild(rooms);}
        button(row,CText("savebp"),()=>{
            try {
                var bp=MakeBlueprint(floor);var dir=ProjectSettings.GlobalizePath(CampusLibrary);Directory.CreateDirectory(dir);
                string stem=Path.Combine(dir,$"{floor.Region}-{floor.Id}-{bp.Scope}-{bp.Id}");
                var payload = JsonSerializer.SerializeToUtf8Bytes(bp);
                if (payload.LongLength > MaxBlueprintBytes) { Feedback(false, CText("invalid")); return; }
                System.IO.File.WriteAllBytes(stem+".campus_bp", payload);
                if (bp.Preset != null) _campusPresetSelection = stem + ".campus_bp";
                if(Alive(_campusView)) {using var image=_campusView.GetChild<SubViewport>(0).GetTexture().GetImage();if(!image.IsEmpty())image.SavePng(stem+".png");}
                _blueprintPath=stem+".campus_bp";Feedback(true);
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){Feedback(false);}
        },_blueprintScope!=0 || floor.Rooms.Count>0);
        string scope=CampusScopes[_blueprintScope];
        try {
            var entries=new List<(string Key,string Name,CampusBlueprint Preset)>();
            foreach(var use in scope=="SINGLE_ROOM"?Enum.GetValues<CampusUse>():new[]{CampusUse.Office})
                entries.Add(($"official/{scope}/{use}",$"{CText("official")} · {CText(scope=="SINGLE_ROOM"?use.ToString():scope)}",OfficialBlueprint(scope,use)));
            foreach(var path in BlueprintFiles())entries.Add((path,Path.GetFileNameWithoutExtension(path),null));
            var select=new OptionButton {FitToLongestItem=false,CustomMinimumSize=new(185,0)};Theme.StyleOptionButton(select);
            foreach(var entry in entries)select.AddItem(entry.Name);
            int selected=Math.Max(0,entries.FindIndex(e=>e.Key==_blueprintPath));select.Select(selected);row.AddChild(select);
            select.ItemSelected+=i=>{_blueprintPath=entries[(int)i].Key;DrawCampusTools();};
            var choice=entries[selected];var bp=choice.Preset;
            if (bp == null) bp = ReadBlueprintPackage(choice.Key);
            if (ValidPresetPackage(bp)) {
                AddCampusPresetOrder(row, bp, new(floor.Region, floor.Division, floor, false), button);
                return;
            }
            if(!BlueprintSchema(bp,out var layouts,floor)){
                var reason = BlueprintFacilityLockReason(layouts);
                button(row,reason ?? CText("invalid"),()=>{},false);return;
            }
            bool quick=PlaceBlueprint(bp,floor,false,out double quote);
            button(row,CText("loadbp")+(quick?$" ¥{quote:N0}":""),()=>Feedback(PlaceBlueprint(bp,floor,true,out _), BlueprintFacilityLockReason(layouts)),quick&&GovernanceCash>=quote);
            if(!Alive(_campusView))return;
            var drag=new Button {Text=CText("dragbp"),TooltipText=choice.Name};row.AddChild(drag);StudioSurfaces.ButtonSkin(drag);
            drag.SetDragForwarding(Callable.From<Vector2,Variant>(press=>{
                var tag = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Current };
                tag.AddThemeStyleboxOverride("panel", UiTheme.Box("card", "Fieldnotes"));
                var caption = WorkspaceUi.Text(choice.Name);
                caption.MouseFilter = Control.MouseFilterEnum.Ignore;
                caption.CustomMinimumSize = new(Mathf.Min(240, UiTheme.Body.GetStringSize(choice.Name,
                    fontSize: UiTheme.Size("body")).X + 1), 0);
                tag.AddChild(caption);
                drag.SetDragPreview(tag);
                bool site=bp.Scope=="WHOLE_BUILDING";
                var targetArea=site?DropArea(bp,floor,Vector2.Zero,out _):new Rect2(0,0,CR.FloorWidth,CR.FloorDepth);
                (Rect2 Area,int Revision,double Cash,bool Inside,CampusFacilityAccess Access)? last=null;CampusDropPreview preview=default;
                CampusDropPreview Place(Vector2 point,bool commit){
                    var area=DropArea(bp,floor,point,out bool inside);inside&=_campusInspect && !_campusGallery && SelectedFloor==floor && _campusPage==CampusShelf.Blueprints && ActiveCampusTier!=CampusTier.AUTO_ARCHITECT;
                    var key=(area,_campusRevision,GovernanceCash,inside,FacilityAccess);if(!commit && last==key)return preview;
                    var stamp=new RoomStamp((int)area.Position.X,(int)area.Position.Y);
                    double price=0;bool fits=inside && PlaceBlueprintAt(bp,layouts,floor,stamp,false,out price);
                    bool valid=fits && GovernanceCash>=price;
                    if(commit){valid=valid && PlaceBlueprintAt(bp,layouts,floor,stamp,true,out _);Feedback(valid, BlueprintFacilityLockReason(layouts));}
                    last=key;preview=new(area,valid,fits?$"¥{price:N0}":BlueprintFacilityLockReason(layouts) ?? CText("blocked"));return preview;
                }
                return _campusView.BeginBlueprintDrag(Place,targetArea,site);
            }),default,default);
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){button(row,CText("invalid"),()=>{},false);}
    }
    private static bool ValidBlueprintInterior(CampusInterior style,CampusRules rules)=>ValidInteriorData(style) && CheckFreeGeometry(style,rules);
    internal static bool IsGarageSlot(string slot)
    {
        var parts=slot.Split('/');return parts.Length==4 && parts[1]=="garage" && int.TryParse(parts[2],out int x) && x>=0 && int.TryParse(parts[3],out int z) && z>=0;
    }
    private static bool ValidInteriorData(CampusInterior style)
    {
        if(style?.Props==null||style.Walls==null||style.MovedFurniture==null||style.GalleryProps==null||style.Walls.Count>200||style.Props.Count+style.MovedFurniture.Count>2000||style.GalleryProps.Count>2000)return false;
        bool Point(float x,float z)=>float.IsFinite(x)&&float.IsFinite(z)&&x>=0&&x<=CR.FloorWidth&&z>=0&&z<=CR.FloorDepth;
        if(style.Props.Concat(style.MovedFurniture).Concat(style.GalleryProps).Any(p=>p==null||string.IsNullOrWhiteSpace(p.Kind)||p.Kind.Length>160||!Point(p.X,p.Z)||!float.IsFinite(p.Angle)))return false;
        if(style.MovedFurniture.Any(p=>CampusPieces.Skin(p) is {} skin && !CampusPieces.Office.Contains(skin))||style.MovedFurniture.Select(CampusPieces.Slot).Distinct().Count()!=style.MovedFurniture.Count)return false;
        return style.Walls.All(w=>w!=null&&Point(w.X,w.Z)&&Point(w.EndX,w.EndZ)&&float.IsFinite(w.Height)&&w.Height>0&&w.Height<=8);
    }
    private static bool CheckFreeGeometry(CampusInterior style,CampusRules rules=null)
    {
        rules ??= CR;
        var seen=new CampusInterior();
        foreach(var p in style.GalleryProps){if(!CampusLayoutAccess.FitsPiece(rules,seen,p,[],gallery:true))return false;seen.GalleryProps.Add(p);}
        foreach(var p in style.Props){if(!CampusLayoutAccess.FitsPiece(rules,seen,p,[]))return false;seen.Props.Add(p);}
        foreach(var w in style.Walls){if(!CampusLayoutAccess.CanWall(rules,seen,new(w.X,w.Z),new(w.EndX,w.EndZ),[]))return false;seen.Walls.Add(w);}
        return true;
    }
    private bool CheckFittedInterior(CampusFloor floor,CampusInterior style,CampusRules rules=null)
    {
        rules ??= FloorRules(floor);
        return ValidBlueprintInterior(style,rules) && !StudioInteriorBlocked(floor,style) && CheckFixtures(floor,style,CampusFurniture(floor,style),rules);
    }
    private static bool CheckFixtures(CampusFloor floor,CampusInterior style,CampusProp[] furniture,CampusRules rules,bool loading=false)
    {
        var rooms=floor.Spaces();
        if(!CampusFootprint.Accessible(rules,floor.Id,floor.Rooms.Select(i=>i.Room),floor.Corridors))return false;
        // A managed installation may share space with pre-existing loose exhibits. Validate
        // those exhibits against every other room, the corridors, walls and physical furniture.
        var managedRooms = new HashSet<CampusRoom>();
        var managedDesks = new HashSet<string>(StringComparer.Ordinal);
        if (style.GeneratedRooms != null) {
            for (int i = 0; i < style.GeneratedRooms.Count; i++) {
                var group = style.GeneratedRooms[i];
                if (!group.ManagedOffice) continue;
                managedRooms.Add(floor.Rooms[i].Room);
                foreach (var desk in group.Pieces) managedDesks.Add(desk.Kind);
            }
        }
        var physical = style with { Props = style.Props.Where(p => !CampusPieces.IsDecoration(p)).ToList() };
        var circulation = managedRooms.Count == 0 ? style.Props : style.Props.Where(p =>
            !CampusPieces.IsDecoration(p) || !CampusLayoutAccess.TouchesManagedOffice(p, managedRooms)).ToList();
        if (!CampusLayoutAccess.Walkable(rules,rooms,style.Walls,furniture.Concat(circulation))) return false;
        var otherFurniture = furniture.Where(p => !managedDesks.Contains(p.Kind)).ToArray();
        foreach(var p in style.Props) {
            bool exhibit = CampusPieces.IsDecoration(p);
            if (!CampusLayoutAccess.FitsPiece(rules,style,p,exhibit ? otherFurniture : furniture,p,rooms,
                skipEdges:exhibit ? managedRooms : null)) return false;
        }
        var overrides=style.MovedFurniture.Select(CampusPieces.Slot).ToHashSet(StringComparer.Ordinal);
        foreach(var p in furniture) {
            bool moved=overrides.Remove(p.Kind);
            if ((moved || style.GeneratedRooms!=null && !IsGarageSlot(p.Kind)) &&
                !CampusLayoutAccess.FitsPiece(rules,managedDesks.Contains(p.Kind) ? physical : style,p,furniture,p,rooms)) return false;
        }
        if(loading && floor.Id==1)overrides.RemoveWhere(IsGarageSlot);
        if(overrides.Count>0)return false;
        var seen=new CampusInterior {Props=circulation};
        foreach(var w in style.Walls){if(!CampusLayoutAccess.CanWall(rules,seen,new(w.X,w.Z),new(w.EndX,w.EndZ),furniture,rooms))return false;seen.Walls.Add(w);}
        return true;
    }
}
