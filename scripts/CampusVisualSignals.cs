using System;
using System.Collections.Generic;
using System.Linq;

// A new hall needs 18 MW of IT load before the regional PUE overhead, as in CanExpandCloud.
internal sealed record CampusPlant(int WaferTier = 0, int Capacity = 0, int Shells = 0, int Packaging = 0,
    int CloudHalls = 0, bool GridBlocked = false, bool RedAlert = false);

public partial class GameManager
{
    private void PresentCampusScene()
    {
        _campusView.SectionPicked = SelectCampusSection;
        var published = _campusView.TakePublishedMonth(GameMonth, _campusRevision);
        _campusView.Present(published != null && !CampusExhibitsChanged() ? published : CampusSnapshot());
    }

    private void SelectCampusSection(int id, bool gallery)
    {
        if (!HasStudioClock || !CanUseDeskWindows || _tutorialMgr.Active || ImportantEventWaiting) return;
        var floor = Estate.Floors.Find(f => f.Id == id && f.Region == _campusRegion);
        if (floor == null) return;
        OpenCampusTools();
        _campusFloor = id;
        _campusGallery = gallery;
        _campusTool = "inspect";
        _campusPolygon.Clear();
        CampusChanged();
    }

    private (CampusPlant Plant, bool Fab, bool Cloud, bool Idle, bool Alert) CampusIndustrialSignals(string region)
    {
        var styleRegion = EconomicRegionCatalog.LegacyId(region);
        var site = EmpireRules.Value.Regions.First(r => r.Id == styleRegion);
        var assets = Empire.Assets.Where(a => a.Region == region).ToArray();
        int CountPlant(EmpireAssetClass kind) => assets.Count(a => a.Kind == EmpireKind.Fab && a.Class == kind);
        var receipts = Engineering.EquipmentAuctions.SelectMany(a => a.Bids)
            .Where(b => b.Result == EquipmentBidResult.Installed).ToArray();
        var lineIds = Hardware.Lines.Select(l => l.CapitalId).Where(id => id > 0).ToHashSet();
        var lineRegions = receipts.Where(b => lineIds.Contains(b.InstalledLineId)).GroupBy(b => b.InstalledLineId)
            .ToDictionary(g => g.Key, g => g.MaxBy(b => b.Installed).Region);
        string home = EngineeringFabRegion;
        var lines = Hardware.Lines.Where(l => lineRegions.GetValueOrDefault(l.CapitalId, home) == region).ToArray();
        var installed = receipts.Where(b => b.Region == region && (lineIds.Contains(b.InstalledLineId) ||
            b.InstalledLineId == 0 && b.Recipient == RivalPlayer)).ToArray();
        // Pre-auction games retain their commissioned tier on the fab's home site.
        int tier = installed.Select(b => b.Tier).DefaultIfEmpty(0).Max();
        if (region == home && !receipts.Any(b => b.Tier == Engineering.InstalledTier &&
            (lineIds.Contains(b.InstalledLineId) || b.InstalledLineId == 0 && b.Recipient == RivalPlayer)))
            tier = Math.Max(tier, Engineering.InstalledTier);
        int capacity = lines.Sum(l => l.Capacity);
        bool idle = lines.Length == Hardware.Lines.Count && capacity > 0 ? Engineering.Utilization < CR.IdleFabThreshold :
            capacity == 0 || lines.Sum(l => (long)l.LastBuilt + l.LastRented) < capacity * CR.IdleFabThreshold;
        int shells = CountPlant(EmpireAssetClass.Shell);
        int packaging = Math.Max(CountPlant(EmpireAssetClass.Packaging), installed.Count(b => b.Tier == 3));
        if (tier == 3) packaging = Math.Max(1, packaging);
        int halls = assets.Count(a => a.Kind == EmpireKind.Cloud && a.Class == EmpireAssetClass.Datacenter);
        bool cloud = halls > 0 || Empire.Find(EmpireKind.Cloud)?.Hubs.Contains(region) == true;
        bool blocked = cloud && Empire.FreeSitePower(site) < 18 * site.Pue;
        bool red = Empire.Defect >= 0 || Empire.History.Any(n => n.Code == "recall" && n.Month == GameMonth) ||
            IndustryFactoryAvailability == 0 || IndustryYear == 2000 && Crisis.Rollover == "recall";
        bool repair = Hardware.Products.Any(p => !p.Retired && (p.RespinDue > 0 || p.PaidMaskRepairs > 0 && GameMonth < p.LaunchMonth));
        bool fab = shells > 0 || lines.Length > 0 || tier > 0 || CountPlant(EmpireAssetClass.Equipment) > 0 ||
            Empire.Find(EmpireKind.Fab)?.Hubs.Contains(region) == true;
        return (new(tier,capacity,shells,packaging,halls,blocked,red), fab, cloud, idle, red || repair);
    }

    private CampusBlock[] CampusBuildingsIn(string region) => Estate.Floors.Where(f => f.Region == region)
        .GroupBy(f => f.Building).OrderBy(g => g.Key).Select(g => {
            var floors = g.OrderBy(f => f.Opened).ThenBy(f => f.Id).ToArray();
            var level = Estate.Sites(region).FirstOrDefault(t => t.Id == floors[0].TitleId)?.Layout?.Levels.FirstOrDefault(l => l.Id == floors[0].PlanLevel);
            return new CampusBlock(CalendarYearAt(floors[0].Opened), floors.Length) {
                FloorIds = floors.Select(f => f.Id).ToArray(), QuietFloors = floors.Select(f => CampusShock(f.Division)).ToArray(),
                Building = g.Key, Division = floors[0].Division, Region = region,
                PresetId = level?.PresetId, Wall = level?.Wall, Roof = level?.Roof, Glass = level?.Glass, Window = level?.Window, Structure = level?.Structure
            };
        }).ToArray();

    private bool CampusShock(string owner)
    {
        var division = owner == "Studio" ? Empire.Find(EmpireKind.Games) : CampusDivision(owner);
        int month = Math.Max(Empire.LastCompanyShock, division?.LastShock ?? -12);
        return month >= 0 && GameMonth >= month && GameMonth - month < 3;
    }
}
