using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record CampusProp(string Kind, float X, float Z, float Angle)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string VisualId {get; init;}
    [JsonIgnore] public string ComputerSeat { get; init; }
    [JsonIgnore] public string ComputerModel { get; init; }
    [JsonIgnore] public bool FlatDisplay { get; init; }
    [JsonIgnore] public float Spacing {get; init;}=1.44f;
}
public sealed record CampusWall(float X, float Z, float EndX, float EndZ, float Height);
public sealed record CampusInterior
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<CampusRoomFurniture> GeneratedRooms { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int NextRoomSlot { get; set; }
    public List<CampusProp> Props { get; set; } = new();
    public List<CampusWall> Walls { get; set; } = new();
    public string Facade { get; set; } = "era";
    public List<CampusProp> GalleryProps { get; set; } = new();
    public bool WarmLight { get; set; }
    public List<CampusProp> MovedFurniture { get; set; } = new();
}
public partial class IndustryCampaignData
{
    [JsonPropertyName("campus_spatial_summary_sim")] public CampusEstate Campus { get; set; } = new();
    [JsonPropertyName("campus_3d_scene_layout_cosmetic")] public Dictionary<int,CampusInterior> CampusInteriors { get; set; } = new();
}
public partial class GameManager
{
    private static readonly Lazy<CampusRules> CampusBalance = new(() => JsonSerializer.Deserialize<CampusRules>(FileAccess.GetFileAsString("res://scripts/campus_builder_balance.json")) ?? throw new JsonException("Missing campus rules"));
    private static CampusRules CR => CampusBalance.Value;
    internal static CampusRules OfficeSpaceRules => CR;
    public bool InStarterGarage => _roomMgr?.InStarterGarage == true;
    private CampusEstate Estate => Industry.Campus;
    private CampusRules FloorRules(CampusFloor floor) => FloorRules(floor, Industry.CampusLegacyRetrofits);
    private static CampusRules FloorRules(CampusFloor floor, IReadOnlyDictionary<int, CampusLegacyRetrofit> retrofits) =>
        floor.TitleId == 0 && retrofits?.GetValueOrDefault(floor.Id) is { } retrofit
            ? CampusFootprint.WithRoomBands(CR, retrofit.CorridorStart, retrofit.CorridorEnd) : CR;
    internal int CampusStudioSeats => HasIndustryCampaign ? Estate.Evaluate(CR, "Studio", 0, facilityAccess: FacilityAccess).Seats : 0;
    private int CampusStaff(string division, string region = null)
    {
        if (_workplace != null && !_loadingWorkplace) return WorkplaceStaff(division,region);
        int studio = region == null || region == HomeRegion ? _empMgr.Employees.Count : 0;
        if (division == "Studio") return studio;
        if (division == null) return studio + Empire.Divisions.Where(d => region == null || d.Hub == region).Sum(d => d.Staff);
        return CampusDivision(division) is {} d && (region == null || d.Hub == region) ? d.Staff : 0;
    }
    private CampusSpatial CampusStats(string division, string region = null)
    {
        if(_workplace!=null && !_loadingWorkplace) return WorkplaceSummary(division,region);
        int desks = (division is null or "Studio") && (region == null || region == HomeRegion) ? _roomMgr.PhysicalDeskCount : 0;
        var stats = Estate.Evaluate(CR, division, CampusStaff(division, region), desks, region, CampusStaff(null, region), FacilityAccess);
        if (region != null) return stats;
        double amenities = 0;
        foreach (var market in EmpireRules.Value.Regions)
            amenities += Estate.Evaluate(CR, division, 0, region: market.Id, campusHeadcount: CampusStaff(null, market.Id), facilityAccess: FacilityAccess).AmenityUpkeep;
        return stats with { Upkeep = stats.Upkeep - stats.AmenityUpkeep + amenities, AmenityUpkeep = amenities };
    }
    private double CampusLandIndex(string region) => EmpireRules.Value.Regions.First(r => r.Id == region).Labor * (double)(EconomicRegion(region)?.Next.RentIndex??1);
    private bool PayCampus(double amount) => amount > 0 && (_res.ExactCash != null || _res.Money - (float)amount < _res.Money) && PayDivisionCash(amount,"division_capex");
    private double ResearchCampusLab => HasIndustryCampaign ? Math.Max(CampusStats("Studio").Lab,
        Empire.Divisions.Where(d => d.Staff > 0 && d.Kind is EmpireKind.Hardware or EmpireKind.OS or EmpireKind.Engine or EmpireKind.Fab or EmpireKind.ArchitectureLab or EmpireKind.Compiler)
            .Select(d => CampusStats(CampusOwner(d)).Lab).DefaultIfEmpty().Max()) : 0;
    internal double CampusPrototypeBonus => HasIndustryCampaign ? Math.Min(CR.MaxPrototypeBonus, CR.PreprodWeight * CampusStats("Studio").Lab) : 0;
    internal double StudioCampusDebtFactor => HasIndustryCampaign ? 1 + CR.CrowdDebt * Math.Max(0, CampusStats("Studio").Crowding - 1) : 1;
    private bool CampusDistress => ActiveIncident("slump") || KernelLastStatement?.CoverageBreach == true;
    private bool CanBuildCampusHeritage(CampusFloor floor) => Estate.CanBuildHeritage(CR, floor, GameMonth);
    private bool BuildCampusHeritage(CampusFloor floor)
    {
        if (!Estate.BuildHeritage(CR, floor, GameMonth, PayCampus)) return false;
        RecordIndustryMilestone("campus.garage", "campus.heritage"); CampusChanged(); return true;
    }
    private static string CampusOwner(EmpireDivision division) => $"unit:{division.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
    private static bool LegacyCampusKind(string owner, out EmpireKind kind) =>
        Enum.TryParse(owner, out kind) && Enum.IsDefined(kind) && owner == kind.ToString();
    private static bool CampusOwnerToken(string owner) => owner is "Studio" or CampusEstate.Vacant ||
        LegacyCampusKind(owner, out _) || owner != null && owner.StartsWith("unit:", StringComparison.Ordinal) &&
        int.TryParse(owner.AsSpan(5), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id) && id > 0;
    private EmpireDivision CampusDivision(string owner) => LegacyCampusKind(owner, out var kind) ? Empire.Find(kind) :
        owner != null && owner.StartsWith("unit:", StringComparison.Ordinal) ? Empire.Divisions.Find(d => CampusOwner(d) == owner) : null;
    private static string UpgradeCampusOwner(EmpireState empire, string owner) =>
        LegacyCampusKind(owner, out var kind) && empire?.Find(kind) is {} d ? CampusOwner(d) : owner;

    private void HouseCampusDivision(EmpireDivision division)
    {
        if (InStarterGarage) return;
        string owner = CampusOwner(division);
        Estate.HouseDivision(CR, owner, division.Hub, GameMonth, CampusLandIndex(division.Hub), PayCampus);
        SupplyCampusSeats(owner, division.Hub, Math.Max(1, division.Staff), 0);
        CampusChanged();
    }
    private void MergeCampusDivisions(EmpireDivision target, EmpireDivision source)
    {
        string from = CampusOwner(source), to = CampusOwner(target);
        foreach (var site in Estate.Sites().Where(s => s.Division == from)) site.Division = to;
        foreach (var floor in Estate.Floors.Where(f => f.Division == from)) floor.Division = to;
        if (_workplace?.Divisions.Remove(from, out var allocation) == true) {
            if (!_workplace.Divisions.TryGetValue(to, out var destination)) _workplace.Divisions[to] = destination = new();
            foreach (var (site, staff) in allocation) destination[site] = destination.GetValueOrDefault(site) + staff;
        }
        Estate.GeometryChanged();
        CampusChanged();
    }
    private void VacateCampusDivision(string owner)
    {
        foreach(var site in Estate.Sites().Where(s=>s.Division==owner)){site.Division=CampusEstate.Vacant;SyncConstructionFloors(site);}
        foreach (int id in Estate.VacateDivision(CR, owner, GameMonth))
        {
            if (Industry.CampusInteriors.TryGetValue(id, out var style))
                SetCampusInterior(id, style.GalleryProps.Count > 0 ? new CampusInterior { GalleryProps = style.GalleryProps } : null);
        }
        CampusChanged();
    }
    private int _campusRevision;
    private void CampusChanged()
    {
        // Removing one desk leaves the room and its installation ID intact.
        var floor = SelectedFloor;
        var groups = CurrentInterior?.GeneratedRooms;
        if (_workplaceGeometry != Estate.WorkplaceGeometryRevision || groups != null && floor != null &&
            floor.Rooms.Where((item, i) => item.Room.Use == CampusUse.Office &&
                item.FittedOfficeSeats != groups[i].Pieces.Length).Any()) RefreshWorkplaceRoster();
        RefreshComputerAssignments(); _campusRevision++; MarkHUDDirty();
    }
    private void CampusOfficeMonth()
    {
        SettleCampusLighting();
        AdvanceCampusOfficeMonth();
        CloseCampusOfficeRent();
    }

    private void AdvanceCampusOfficeMonth()
    {
        AdvanceConstruction();
        RefreshWorkplaceRoster();
        int home = Estate.Floors.FirstOrDefault(f => f.Id == 1)?.Id ?? 0;
        foreach (var region in EmpireRules.Value.Regions) {
            int crew = CampusStaff("Studio", region.Id);
            int desks = Estate.Floors.Any(f => f.Id == home && f.Region == region.Id) ? _roomMgr.PhysicalDeskCount : 0;
            if (crew > 0) SupplyCampusSeats("Studio", region.Id, crew, desks);
        }
        foreach (var owner in Estate.Floors.Select(f => f.Division).Concat(Estate.Sites().Select(s => s.Division)).Distinct()
            .Where(o => o is not ("Studio" or CampusEstate.Vacant) && CampusDivision(o) == null).ToArray())
            VacateCampusDivision(owner);
        foreach (var division in Empire.Divisions) {
            if (division.Target == 0 && division.Staff == 0) continue;
            string owner = CampusOwner(division);
            if (!Estate.Floors.Any(f => f.Division == owner && f.Region == division.Hub)) HouseCampusDivision(division);
            foreach (var region in EmpireRules.Value.Regions) {
                int crew = CampusStaff(owner, region.Id);
                if (crew > 0) SupplyCampusSeats(owner, region.Id, crew, 0);
            }
        }
        RefreshWorkplaceRoster();
    }

    private void CloseCampusOfficeRent()
    {
        var leases = Estate.Floors.Where(f => f.TitleId == 0 && f.Rent > 0).ToLookup(WorkplaceCampus);
        var titles = Estate.Sites().ToDictionary(s => -s.Id);
        foreach (int site in WorkplaceSiteIds().Union(leases.Select(group => group.Key)).Order()) {
            var rents = leases[site]
                .Select(f => (Floor: f, Rent: f.MonthlyRent(CR, GameMonth))).ToArray();
            // Historical construction facts include a bundled lamp allowance. Replace it with the metered line above.
            double bundledLighting = titles.TryGetValue(site, out var title) ? CampusLightingLoad(title, operatingOnly: false).Monthly : 0;
            double bill = rents.Sum(r => r.Rent) + Math.Max(0, WorkplaceSiteStats(site).Upkeep - bundledLighting);
            if (bill <= 0) continue;
            if (!PayDivisionCash(bill, "rent")) { Empire.Arrears += bill; continue; }
            foreach (var (floor, rent) in rents) {
                if (rent > 0) PostEconomy(GameMonth, "player", "lease", floor.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), EconomyArea(floor.Region),
                    new WorldEconomy.FactorBill(WorldEconomy.Factor.LeaseM2Month, (decimal)CR.FloorWidth * CR.FloorDepth, (decimal)rent));
            }
        }
    }
    private void SupplyCampusSeats(string division, string region, int crew, int existing)
    {
        if (InStarterGarage) return;
        var titled=Estate.Sites(region).Where(s=>s.Division==division).ToArray();
        if(titled.Length>0 && !Estate.Floors.Any(f=>f.Id!=1 && f.TitleId==0 && f.Region==region && f.Division==division && f.Tier==CampusTier.AUTO_ARCHITECT))return;
        int seats = Estate.Evaluate(CR, division, crew, existing, region, facilityAccess: FacilityAccess).Seats;
        int missing = (int)Math.Ceiling(crew / CR.AutoOccupancy) - seats;
        if (missing <= 0) return;
        var managed = Estate.Floors.Where(f => f.TitleId==0 && f.Region == region && f.Division == division).ToArray();
        if (managed.Length == 0 ? Estate.PreferredTier != CampusTier.AUTO_ARCHITECT : managed.All(f => f.Tier != CampusTier.AUTO_ARCHITECT)) return;
        var standard = OfficialOfficeRoom(IndustryYear);
        double index = CampusLandIndex(region);
        double StripCost(int depth) => depth * CR.FitoutPerArea * index;
        double rent = CR.FloorWidth * CR.FloorDepth * CR.LeasePerArea * index;
        double reservedRent = 0;
        void Fill(CampusFloor f)
        {
            var rules = FloorRules(f);
            int depth = rules.RoomDepth;
            double stripCost = StripCost(depth);
            int AffordableWidth() => (int)Math.Clamp(Math.Floor((GovernanceCash - reservedRent) / stripCost), 0, rules.FloorWidth);
            foreach (int z in new[] { 0, rules.FloorDepth - depth }) {
                int x = f.Id == 1 && z == 0 ? 6 : 0;
                while (missing > 0 && x + 2 <= CR.FloorWidth && AffordableWidth() >= 2) {
                    int wanted = Math.Max(2, (int)Math.Ceiling(missing * (double)rules.SeatArea / depth));
                    int width = Math.Min(standard.Width, Math.Min(wanted, Math.Min(AffordableWidth(), CR.FloorWidth - x)));
                    while (width >= 2 && f.Rooms.Any(i => i.Room.Intersects(RoomFor(x, z, width, depth, standard.Use)))) width--;
                    if (width < 2) { x++; continue; }
                    var room = RoomFor(x, z, width, depth, standard.Use) with { FacilityId = standard.FacilityId };
                    if (!InstallFurnishedRoom(f, room, index, managed: true)) { x++; continue; }
                    missing -= room.Capacity(CR); x += width; CampusChanged();
                }
            }
        }
        foreach (var floor in managed.Where(f => f.Tier == CampusTier.AUTO_ARCHITECT)) {
            Fill(floor);
            if (missing <= 0) return;
        }
        while (missing > 0 && GovernanceCash - reservedRent >= rent + 2 * StripCost(CR.RoomDepth)) {
            var floor = Estate.Open(CR, region, division, GameMonth, index, false, PayCampus);
            floor.Tier = CampusTier.AUTO_ARCHITECT; reservedRent += rent;
            Fill(floor);
            if (floor.Rooms.Count == 0) { Estate.Floors.Remove(floor); Estate.NextId--; Estate.GeometryChanged(); break; }
        }
    }
    private void SettleCampusStudioCrowding()
    {
        var probabilities=WorkplaceFloors.GroupBy(WorkplaceCampus).ToDictionary(g=>g.Key,g=>Math.Min(1, CR.CrowdBurn*Math.Max(0,WorkplaceSiteStats(g.Key).Crowding-1)));
        foreach (var e in _empMgr.Employees.Where(e => e.CanLeaveVoluntarily && AtWork(e) && _workplace?.People.GetValueOrDefault(e.Id) is {Home:false} a &&
            EmpireState.Draw(MarketRivals.Seed, GameMonth, e.Id) < probabilities.GetValueOrDefault(a.Campus)).OrderBy(e => e.Id).ToArray())
            _empMgr.FireEmployee(e);
    }
#if DEBUG
    public void StartLegacyRoomDepthProbe()
    {
        if (IsInsideTree() || DisplayServer.GetName() != "headless" || !SteamManager.QaIsolationActive ||
            !OS.GetCmdlineUserArgs().Contains("--probe-f10"))
            throw new InvalidOperationException("F10 requires an isolated headless launch");
        GlobalSettings.EnsureLoaded();
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
        GlobalSettings.ReportPopupsEnabled = GlobalSettings.WindowGuidesEnabled = false;
        EnableIndustryHeadless();
        SetCareerOpening(1980, "NA", "1000000");
        SetIndustryReplaySeed(198010);
        Founder.HasCreated = Paused = true;
        Ready += RunLegacyRoomDepthProbe;
    }

    private async void RunLegacyRoomDepthProbe()
    {
        try {
            static void Need(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }
            // Ready can run synchronously inside AddChild. Wait until the bootstrap finishes attaching the scene.
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            for (int i = 0; i < 200 && Engines.Count == 0; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Need(Engines.Count > 0, "Career initialization failed");
            SetProcess(false);
            _res.SetCashDuringPlay(100_000_000,"cash_adjustment");
            // A fresh career starts in the garage, where furnished campus rooms cannot be installed.
            Need(InStarterGarage, "F10 expects the new-career starter garage");
            Need(_roomMgr.TryPurchaseStudioExpansion() && !InStarterGarage && _roomMgr.CurrentTier == HouseTier.SmallOffice,
                "F10 could not purchase the first office before building legacy rooms");
            
            _campusGallery = _campusSnap = false;
            _campusPage = CampusShelf.Layout;
            _campusTool = "zone";
            _campusUse = CampusUse.Collaboration;
            _campusFacility = "review_board";

            CampusFloor OpenLegacyFloor() {
                var floor = Estate.Open(CR,"NA","Studio",GameMonth,1,true,PayCampus);
                Need(floor is { Id: > 1 },"Could not open legacy test floor");
                floor.Tier = CampusTier.ARCHITECT_FREEFORM;
                _campusFloor = floor.Id;
                return floor;
            }
            void DrawBoth(CampusFloor floor, int depth) {
                int south = CR.FloorDepth - depth;
                BuildOnCampus(new(6,0),new(12,depth));
                BuildOnCampus(new(6,south),new(12,CR.FloorDepth-.125f));
                Need(floor.Rooms.Select(i => (i.Room.Z,i.Room.Depth)).SequenceEqual(new[] { (0,depth), (south,depth) }),
                    $"North/south zone geometry or final install failed at depth {depth}: {_campusFeedback}");
                var style = Industry.CampusInteriors[floor.Id];
                Need(style.GeneratedRooms.Count == 2 && style.GeneratedRooms.All(r => r.Pieces.Length > 0) && CheckFittedInterior(floor,style),
                    $"Furniture preflight failed at depth {depth}");
            }
            var original = OpenLegacyFloor();
            Need(ReferenceEquals(FloorRules(original),CR) && CR.RoomDepth == 6,"Default room depth changed");
            DrawBoth(original,6);
            var old = System.Text.Json.Nodes.JsonObject.Create(JsonSerializer.SerializeToElement(Industry));
            old.Remove("campus_legacy_retrofits");
            var oldStyle = old["campus_3d_scene_layout_cosmetic"][original.Id.ToString()].AsObject();
            oldStyle.Remove("GeneratedRooms");
            oldStyle.Remove("NextRoomSlot");
            using var oldJson = JsonDocument.Parse(old.ToJsonString());
            var migrated = CampusPersistence.ReadCampaign(oldJson.RootElement);
            ValidateCampus(migrated,GameMonth);
            Need(migrated.CampusInteriors[original.Id].GeneratedRooms.Count == 2,"Old save did not regenerate both rooms");
            GD.Print("F10_DEFAULT_AND_OLD_SAVE_PASS corridor=6..8 north=0..6 south=8..14");

            var widened = OpenLegacyFloor();
            CommitLegacyRetrofit(widened,new(CorridorStart:5,CorridorEnd:9));
            Need(FloorRules(widened).RoomDepth == 5 && FloorRules(original).RoomDepth == 6,"Effective depth must be per floor");
            DrawBoth(widened,5);
            double cash = GovernanceCash;
            BuildOnCampus(new(14,8),new(20,13));
            Need(widened.Rooms.Count == 2 && GovernanceCash == cash,"A zone intersecting the widened hall was installed or charged");
            using var packed = JsonDocument.Parse(CampusPersistence.WriteCampaign(Industry));
            var loaded = CampusPersistence.ReadCampaign(packed.RootElement);
            ValidateCampus(loaded,GameMonth);
            var restored = loaded.Campus.Floors.Single(f => f.Id == widened.Id);
            Need(restored.Rooms.Select(i => (i.Room.Z,i.Room.Depth)).SequenceEqual(new[] { (0,5),(9,5) }) &&
                loaded.CampusInteriors[widened.Id].GeneratedRooms.Count == 2,"Widened floor round trip changed its layout");
            GD.Print("F10_WIDENED_PASS corridor=5..9 north=0..5 south=9..14 furniture=both final_install=both save_roundtrip=pass");

            int floorId = widened.Id;
            var expectedRooms = RoomGeometry(widened);
            var expectedFurniture = FurnitureGeometry(Industry.CampusInteriors[floorId]);
            int expectedMonth = GameMonth;
            const string slot = "user://f10-widened-layout.json";
            Need(!System.IO.File.Exists(ProjectSettings.GlobalizePath(slot)), "F10 requires a fresh layout slot");
            Need(SaveGame(slot), "Formal F10 layout save failed");
            Need(SaveFileIO.Inspect(slot, out _, out bool draft) && !draft, "Formal F10 layout preview failed");
            Need(LoadGame(slot) && GameMonth == expectedMonth, "Formal F10 layout load failed or changed the month");

            var reloadedFloor = Estate.Floors.Single(floor => floor.Id == floorId);
            Need(RoomGeometry(reloadedFloor).SequenceEqual(expectedRooms), "Formal load changed room coordinates or dimensions");
            Need(Industry.CampusLegacyRetrofits.TryGetValue(floorId, out var corridor) &&
                corridor.CorridorStart == 5 && corridor.CorridorEnd == 9 && FloorRules(reloadedFloor).RoomDepth == 5,
                "Formal load changed the widened corridor bounds");
            var reloadedInterior = Industry.CampusInteriors[floorId];
            Need(FurnitureGeometry(reloadedInterior).SequenceEqual(expectedFurniture),
                "Formal load changed generated furniture IDs, positions or angles");
            GD.Print("F10_FORMAL_SAVE_LOAD_PASS rooms corridor furniture");

            static (int X, int Z, int Width, int Depth)[] RoomGeometry(CampusFloor floor) =>
                floor.Rooms.Select(installation => (installation.Room.X, installation.Room.Z, installation.Room.Width, installation.Room.Depth)).ToArray();

            static (int Slot, string Kind, string VisualId, float X, float Z, float Angle)[] FurnitureGeometry(CampusInterior interior) =>
                interior.GeneratedRooms.SelectMany(room => room.Pieces.Select(piece =>
                    (room.Slot, piece.Kind, piece.VisualId, piece.X, piece.Z, piece.Angle))).ToArray();
            GetTree().Quit();
        }
        catch (Exception error) {
            GD.PrintErr("F10_FAIL " + error);
            GetTree().Quit(1);
        }
    }
#endif

    private static void ValidateCampus(IndustryCampaignData s,int month)
    {
        if(s.Campus==null || s.CampusInteriors==null) throw new JsonException("Invalid campus data");
        s.Campus.Validate(CR,month,floor => FloorRules(floor,s.CampusLegacyRetrofits));
        ValidateConstruction(s,month);
        (s.Climate ?? throw new JsonException("Missing climate state")).Validate(s.Campus,month);
        foreach(var f in s.Campus.Floors) if (EconomicRegionCatalog.LegacyId(f.Region) == null || !CampusOwnerToken(f.Division)) throw new JsonException("Unknown campus owner");
        foreach (var floor in s.Campus.Floors) floor.Division = UpgradeCampusOwner(s.Empire, floor.Division);
        foreach (var site in s.Campus.Sites()) site.Division = UpgradeCampusOwner(s.Empire, site.Division);
        s.Campus.GeometryChanged();
        foreach(var interior in s.CampusInteriors.Values) if(interior?.GalleryProps==null || interior.Props==null || interior.Walls==null || interior.MovedFurniture==null || interior.Props.Concat(interior.MovedFurniture).Concat(interior.GalleryProps).Any(p=>p==null || !float.IsFinite(p.X)|| !float.IsFinite(p.Z)|| !float.IsFinite(p.Angle)) || interior.Walls.Any(w=>w==null || !float.IsFinite(w.X+w.Z+w.EndX+w.EndZ+w.Height))) throw new JsonException("Invalid campus interior");
    }
}
