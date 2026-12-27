using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    partial void AddConstructedClimateRooms(List<ClimateSpace> spaces)
    {
        foreach (var site in Estate.Sites().Where(s => !s.StarterGarage).OrderBy(t => t.Id))
        {
            var levels = site.Facts.Floors.ToDictionary(f => f.Id);
            var levelPlans = site.Layout.Levels.ToDictionary(f => f.Id);
            var roomPlans = site.Layout.Spaces.ToDictionary(r => r.Id);
            foreach (var room in site.Facts.Rooms.OrderBy(r => r.Id))
            {
                var level = levels[room.Level];
                if (room.Area <= 0) continue;
                int floorId = -site.Id;
                var summary = new CampusFloor { Id = floorId, Region = site.Region, Division = site.Division };
                var shell = BuiltClimateEnvelope(site.Location, level);
                ReadBuiltClimateInsulation(site, level, ref shell);
                var seat = new ClimateSeat(-site.Id, room.Id);
                spaces.Add(new(seat, ClimateBuiltId(site.Id,room.Id), summary, Math.Max(1,(int)Math.Round(room.Area)), room.Capacity,
                    Enum.TryParse<CampusUse>(room.Use,out var use) ? use : CampusUse.Collaboration, room.Kind) {
                    Building=ClimateBuiltId(site.Id,level.Building), Shell=shell, Operating=site.Usable(room), Storey=level.Storey, PlanLevel=level.Id,
                    OpensWindow = level.Storey >= 0 && level.Window == "casement" && level.Wall != "curtain" &&
                        ClimateExteriorWall(roomPlans[room.Id].Outline, levelPlans[level.Id].Outline) });
            }
        }
    }
    partial void AddBuiltClimateRoutes(CampusFloor floor,List<ClimateRoute> routes)
    {
        if (floor.TitleId == 0) return;
        var site = Estate.Sites(floor.Region).FirstOrDefault(s => s.Id == floor.TitleId);
        var level = site?.Layout.Levels.Find(l => l.Id == floor.PlanLevel);
        if (level == null) return;
        double x0=level.Outline.Min(p=>p.X), z0=level.Outline.Min(p=>p.Z);
        double width=Math.Max(1,level.Outline.Max(p=>p.X)-x0), depth=Math.Max(1,level.Outline.Max(p=>p.Z)-z0);
        var assets=HeatBook.Assets.Where(a=>a.Retired==null && a.Building==ClimateBuiltId(site.Id,level.Building)).ToArray();
        foreach(var asset in assets) {
            var eq=ThermalData.Equipment[asset.Item];
            if(asset.Room==0) routes.Add(new(-1,eq.Route,eq.Outdoor,true));
            foreach(var room in site.Layout.Spaces.Where(r=>r.Level==level.Id && (asset.Room==0 || ClimateBuiltId(site.Id,r.Id)==asset.Room))) {
                var target=new Godot.Vector2((float)((room.Outline.Average(p=>p.X)-x0)/width*24),(float)((room.Outline.Average(p=>p.Z)-z0)/depth*14));
                routes.Add(new(-1,eq.Route,asset.Room!=0 && eq.Outdoor,false,target));
            }
        }
    }
    private static ClimateEnvelope BuiltClimateEnvelope(string location, CampusFloorFact level)
    {
        double wall=BuildRules.Items[level.Wall].Thermal, glass=BuildRules.Items[level.Glass].Thermal, roof=BuildRules.Items[level.Roof].Thermal;
        return new(location,wall,glass,roof,level.Insulation/(wall*glass*roof));
    }
    partial void ReadBuiltClimateInsulation(CampusTitle site, CampusFloorFact level, ref ClimateEnvelope shell);
    // Negative identifiers are isolated from both the legacy garage and numbered campus installations.
    private static int ClimateBuiltId(int site, int local)
    {
        long diagonal = (long)site + local;
        return checked((int)-(diagonal * (diagonal + 1) / 2 + local));
    }
    partial void PurchaseManagedThermalEquipment(CampusTitle site)
    {
        if (ModDecisionReadOnly) return;
        var spaces = ClimateSpaces().Where(s => s.Seat.Floor == -site.Id && s.Operating).ToArray();
        var byBuilding = spaces.ToLookup(s => s.Building);
        var plan = PlanClimateBatch(spaces, room => {
            if (!HeatBook.Rooms.TryGetValue(room.Id, out var prior) || prior.People <= 0) return [];
            string group = prior.Felt < HeatRules.Low ? "heat" : prior.Felt > HeatRules.High ? "cool" : null;
            if (group == null || ActiveClimateAsset(room, "room", group) != null || ActiveClimateAsset(room, "building", group) != null) return [];
            var floor = byBuilding[room.Building].ToArray();
            var usable = ThermalData.Equipment.Values.Where(e => e.Group == group && ClimateRejection(room, e, true) == null);
            var current = EstimateClimateChoice(room, floor, "room", group, null);
            var pick = usable.Select(e => (Equipment: e, Estimate: EstimateClimateChoice(room, floor, e.Scope, group, e)))
                .Where(x => x.Estimate.Discomfort < current.Discomfort)
                .OrderByDescending(x => x.Estimate.Comfortable)
                .ThenBy(x => HeatBook.ManagedPurchaseLifecycle
                    ? (x.Equipment.Purchase + x.Equipment.Install) / x.Equipment.Life + x.Estimate.Monthly - current.Monthly
                    : x.Equipment.Purchase + x.Equipment.Install)
                .ThenBy(x => x.Equipment.Id, StringComparer.Ordinal).FirstOrDefault();
            return pick.Equipment == null ? [] : [pick.Equipment];
        }, true);
        ApplyClimateBatch(plan, managed: true, onPayment: paid => RecordCampusManagementPayment(site.Id, CampusManagedRule.Climate, paid));
    }
}
