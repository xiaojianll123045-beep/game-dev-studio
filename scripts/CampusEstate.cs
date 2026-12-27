using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

[JsonConverter(typeof(JsonStringEnumConverter<CampusTier>))]
public enum CampusTier { ARCHITECT_FREEFORM, ZONE_AUTO_FILL, BLUEPRINT_SNAP, AUTO_ARCHITECT }
[JsonConverter(typeof(JsonStringEnumConverter<CampusUse>))]
public enum CampusUse { Office, Collaboration, Lab, Amenity }
// A value snapshot lets the cached spatial totals follow a breakthrough (or rollback) within a month.
public readonly record struct CampusFacilityAccess(bool Geometry, bool Packaging, bool Eda)
{
    internal const string GeometryTech = "industry.wall.geometry", PackagingTech = "industry.wall.packaging", EdaTech = "eda";
    internal static string RequiredTechnology(string facilityId) => facilityId switch {
        "mocap_stage" => GeometryTech,
        "materials_pilot" => PackagingTech,
        "eda_suite" => EdaTech,
        _ => null
    };
    internal bool Allows(string facilityId) => RequiredTechnology(facilityId) switch {
        GeometryTech => Geometry, PackagingTech => Packaging, EdaTech => Eda, null => true,
        _ => false
    };
}

public sealed record StarterDeskCell(int X, int Y, int Facing);

public sealed record CampusRules(int FloorWidth, int FloorDepth, int RoomDepth, int SeatArea, int LabArea,
    double CollabAreaPerHead, int AmenityArea, double LabWeight, double LabScale, double LabMax,
    double CollabRelief, double CrowdFriction, double CrowdDebt, double CrowdBurn, double AmenityRate,
    double Retention, double EmployerBonus, double PreprodWeight, double LeasePerArea, double LandPerArea,
    double ShellPerArea, double FitoutPerArea, double LabEquipment, double FixedAmenityCost, double AmenityPerHeadCost,
    double LabPower, double AutoOccupancy, double RecruitBlock, double LeasebackDiscount, double DistressDiscount,
    double AnnualRentYield, int ShellLife, int FitoutLife, int EquipmentLife, double LandmarkCost, double LandmarkRep, double AnnualRentGrowth, double LinkedConnectivity, double ParkConnectivity, double RemoteConnectivity, double BridgeArea, double AmenityBurnRelief)
{
    public int StarterWidth { get; init; }
    public int StarterDepth { get; init; }
    public int StarterGridColumns { get; init; }
    public int StarterGridRows { get; init; }
    public StarterDeskCell[] StarterDeskLayout { get; init; }
    [JsonIgnore] public int StarterDesks => StarterDeskLayout.Length;
    public float StarterDeskWallDistance { get; init; }
    public float StudioExpansionPrice { get; init; }
    public double OfficeUtilitiesPerArea { get; init; }
    public double CollaborationUpkeepPerArea { get; init; }
    [JsonRequired] public double MaxCollaborationRelief { get; init; }
    [JsonRequired] public double MaxOrgFriction { get; init; }
    [JsonRequired] public double MaxRetentionRelief { get; init; }
    [JsonRequired] public double MaxPrototypeBonus { get; init; }
    [JsonRequired] public double MaxLandmarkRep { get; init; }
    [JsonRequired] public double IdleFabThreshold { get; init; }
    public double MarketGrowth(int months) => Math.Pow(1 + AnnualRentGrowth, Math.Max(0, months) / 12d);
}
public readonly record struct CampusRoom(CampusUse Use, int X, int Z, int Width, int Depth, int Units, bool Door = true, CampusPoint[] Outline = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string FacilityId { get; init; }
    [JsonIgnore] public int Area => Outline==null ? Width*Depth : (int)Math.Floor(CampusFootprint.Area(Outline));
    public bool Fits(CampusRules r) => Enum.IsDefined(Use) && X >= 0 && Width >= 2 && Width <= r.FloorWidth && X <= r.FloorWidth - Width &&
        Depth >= 2 && Depth <= r.RoomDepth && Z >= 0 && Z <= r.FloorDepth-Depth && (Z+Depth <= r.RoomDepth || Z >= r.FloorDepth-r.RoomDepth) && Door && CampusFootprint.Valid(this,r) && Units >= 0 && Units <= Area;
    public bool Intersects(CampusRoom b) => CampusFootprint.Overlap(this,b);
    public int Capacity(CampusRules r) => Math.Min(Units, Area / (Use switch { CampusUse.Office => r.SeatArea, CampusUse.Lab => r.LabArea, CampusUse.Amenity => r.AmenityArea, _ => 1 }));
}
public sealed class CampusFloor
{
    public int Id { get; set; }
    public string Region { get; set; } = "NA";
    public string Division { get; set; } = "Studio";
    public int Opened { get; set; }
    public int BuildingId { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int TitleId {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int PlanLevel {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool Subtenant {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? QualifiedSince {get;set;}
    public int? Parcel { get; set; }
    public List<CampusCorridor> Corridors { get; set; } = new();
    public CampusRoom[] Spaces() => Rooms.Select(i=>i.Room).Concat(Corridors.Select(c=>c.Shape)).ToArray();
    public CampusTier Tier { get; set; } = CampusTier.AUTO_ARCHITECT;
    // Legacy saves carry one combined fitout. New purchases keep their own service dates.
    public List<CampusCapitalWork> PassageFitouts { get; set; } = new();
    public double BridgeFitout { get; set; }
    public int BridgeMonth { get; set; }
    public double HeritageCost { get; set; }
    public int HeritageMonth { get; set; }
    [JsonIgnore] public int Building => BuildingId>0 ? BuildingId : Id;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool Transferred {get;set;}
    [JsonIgnore] public bool Owned => !Transferred && (TitleId>0 && !Subtenant || Land>0 || Shell>0);
    public double Land { get; set; }
    public double Shell { get; set; }
    public double Rent { get; set; }
    public bool Leaseback { get; set; }
    public int LeasebackMonth { get; set; }
    public double MonthlyRent(CampusRules r, int month) => Leaseback ? (month > LeasebackMonth ? Rent : 0) :
        month >= Opened ? Rent * r.MarketGrowth(month - Opened) : 0;
    public double LandMarketValue(CampusRules r, int month) => Land * r.MarketGrowth(month - Opened);
    public double RealEstateNav(CampusRules r, int month) => LandMarketValue(r, month) + Value(Shell, Opened, month, r.ShellLife);
    public int RetirementMonth { get; set; } = -1;
    public double RetirementDepreciation { get; set; }
    internal void Retire(int month, double expense)
    {
        if (RetirementMonth != month) { RetirementMonth = month; RetirementDepreciation = 0; }
        RetirementDepreciation += expense;
    }
    public double MonthlyDepreciation(CampusRules r, int month) => Book(r, month - 1) - Book(r, month) +
        (RetirementMonth == month ? RetirementDepreciation : 0);
    public List<CampusInstallation> Rooms { get; set; } = new();
    public double Book(CampusRules r, int month) => Land + PassageFitouts.Sum(w=>Value(w.Cost,w.Month,month,r.FitoutLife)) + Value(BridgeFitout,BridgeMonth,month,r.FitoutLife) + Value(Shell, Opened, month, r.ShellLife) + Value(HeritageCost,HeritageMonth,month,r.ShellLife) + Rooms.Sum(x => x.Book(r,month));
    internal static double Value(double cost, int start, int month, int life) => cost * (1 - Math.Clamp(month - start, 0, life) / (double)life);
}
public sealed record CampusInstallation(CampusRoom Room, int Month, double Fitout, double Equipment)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ClimateRoomId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int WorkplaceRoomId { get; set; }
    // Derived from the loaded furniture manifest. Standalone estimates use the design capacity.
    internal int? FittedOfficeSeats { get; set; }
    public double Book(CampusRules r, int month) => CampusFloor.Value(Fitout, Month, month, r.FitoutLife) + CampusFloor.Value(Equipment, Month, month, r.EquipmentLife);
}
public readonly record struct CampusSpatial(int Seats, double Lab, double Collaboration, double Amenity, double Crowding, double Upkeep)
{
    public double AmenityUpkeep { get; init; }
}
public sealed record CampusCapitalWork(int Month,double Cost);
public sealed record CampusBridge(int From,int To);
public sealed partial class CampusEstate
{
    [JsonIgnore] internal Func<int, CampusRoom, bool> StudioRoomBlocked { get; set; }
    public CampusTier PreferredTier { get; set; } = CampusTier.AUTO_ARCHITECT;
    public int NextId { get; set; } = 2;
    public List<CampusFloor> Floors { get; set; } = new() { new CampusFloor { Id=1 } };
    public List<CampusBridge> Bridges { get; set; } = new();
    public int HeritageFloor { get; set; }
    public const string Vacant = "Vacant";
    public bool CanLink(CampusFloor a, CampusFloor b) => a != null && b != null && a.TitleId==0 && b.TitleId==0 && a.Region == b.Region && a.Owned && b.Owned &&
        a.Building != b.Building && Floors.Contains(a) && Floors.Contains(b) && !Summary().DirectLinks.Contains(BuildingPair(a.Building, b.Building));

    private static (int, int) BuildingPair(int a, int b) => (Math.Min(a, b), Math.Max(a, b));
    public bool Connect(CampusRules r, CampusFloor source, CampusFloor target, int month, double index, Func<double,bool> pay)
    {
        if (!CanLink(source, target)) return false;
        double cost = r.BridgeArea * r.FitoutPerArea * index;
        if (!pay(cost)) return false;
        var (a, b) = source.Id < target.Id ? (source, target) : (target, source);
        a.PassageFitouts.Add(new(month, cost));
        Bridges.Add(new(a.Id, b.Id));
        GeometryChanged();
        return true;
    }

    public double Connectivity(CampusRules r, string division, string peer, string region = null)
    {
        var cache = Summary();
        if (!ReferenceEquals(cache.LinkRules, r)) { cache.Links.Clear(); cache.LinkRules = r; }
        var key = (division, peer, region);
        if (cache.Links.TryGetValue(key, out double previous)) return previous;
        var own = Premises(division, region);
        var partners = peer == null && region == null ? own : Premises(peer ?? division, null);
        double Toward(CampusFloor[] from, CampusFloor[] to) => from.Min(a =>
            to.Where(b => a != b || peer != null || to.Length == 1).Select(b =>
                a.Region != b.Region ? r.RemoteConnectivity :
                cache.Components[a.Building] == cache.Components[b.Building] ? r.LinkedConnectivity :
                (a.Owned || a.Leaseback) && (b.Owned || b.Leaseback) ? r.ParkConnectivity : r.RemoteConnectivity
            ).DefaultIfEmpty(r.LinkedConnectivity).Max());
        double factor = r.ParkConnectivity;
        if (own.Length > 0 && partners.Length > 0) {
            factor = Toward(own, partners);
            if (peer != null && region == null) factor = Math.Min(factor, Toward(partners, own));
        }
        cache.Links[key] = factor;
        return factor;
    }

    internal double WorkplaceLink(CampusRules rules, CampusFloor left, CampusFloor right) => left.Region != right.Region ? rules.RemoteConnectivity :
        Summary().Components[left.Building] == Summary().Components[right.Building] ? rules.LinkedConnectivity :
        (left.Owned || left.Leaseback) && (right.Owned || right.Leaseback) ? rules.ParkConnectivity : rules.RemoteConnectivity;

    private CampusFloor[] Premises(string division, string region)
    {
        var floors = Floors.Where(f => f.Division == division && (f.TitleId==0 || f.QualifiedSince.HasValue) && (region == null || f.Region == region) &&
            (f.Id != 1 || f.Rooms.Count > 0 || Floors.All(p => p.Id == 1 || p.Division != division))).ToArray();
        return floors;
    }
    public double Book(CampusRules r, int month) => ExtraValue(r,month,null,0) + Floors.Sum(f => f.Book(r, month));
    public sealed record ReturnedFitout(string Region, int Installed, double Cost, double AccruedDepreciation = 0)
    {
        public double Expense(CampusRules r, int month) => AccruedDepreciation +
            (month > Installed && month - Installed <= r.FitoutLife ? Cost / r.FitoutLife : 0);
    }
    public int LastReturnMonth { get; set; } = -1;
    public List<ReturnedFitout> ReturnedFitouts { get; set; } = new();
    public double MonthlyDepreciation(CampusRules r, int month, string region = null) =>
        ExtraValue(r,month,region,1) + Floors.Where(f => region == null || f.Region == region).Sum(f => f.MonthlyDepreciation(r, month)) +
        (month == LastReturnMonth ? ReturnedFitouts.Where(f => region == null || f.Region == region).Sum(f => f.Expense(r, month)) : 0);
    public double RealEstateNav(CampusRules r, int month) => ExtraValue(r,month,null,2) + Floors.Sum(f => f.RealEstateNav(r, month));
    public double SaleQuote(CampusRules r, CampusFloor floor, int month, bool crisis) => floor == null || floor.TitleId!=0 || !floor.Owned || !Floors.Contains(floor) ? 0 :
        Floors.Where(f => f.Building == floor.Building).Sum(f => f.RealEstateNav(r, month)) * (crisis ? r.DistressDiscount : r.LeasebackDiscount);

    private double ExtraValue(CampusRules r,int month,string region,int kind) {double v=0;IncludeBuiltAssets(r,month,region,kind,ref v);return v;}
    partial void IncludeBuiltAssets(CampusRules r,int month,string region,int kind,ref double value);
    partial void IncludeFloorFacilities(CampusFloor floor,CampusRules r,CampusFacilityAccess access,ref CapacityTotals totals);
    private struct CapacityTotals
    {
        public int Seats, Collaboration, Amenities, AmenityRooms, LabUnits, OfficeArea, PassageCount;
        public double Lab, BuildingUpkeep, Comfort;
        public void Add(CapacityTotals other)
        {
            BuildingUpkeep+=other.BuildingUpkeep; Comfort+=other.Comfort;
            Seats += other.Seats; Collaboration += other.Collaboration; Amenities += other.Amenities; AmenityRooms += other.AmenityRooms;
            LabUnits += other.LabUnits; Lab += other.Lab; OfficeArea += other.OfficeArea; PassageCount += other.PassageCount;
        }
    }
    private sealed class EstateSummary
    {
        public CampusRules Rules, LinkRules;
        public CampusFacilityAccess FacilityAccess;
        public readonly Dictionary<int,CapacityTotals> FloorTotals = new();
        public readonly Dictionary<(string Division, string Region), CapacityTotals> Totals = new();
        public readonly Dictionary<(string Division, string Peer, string Region), double> Links = new();
        public readonly HashSet<(int, int)> DirectLinks = new();
        public readonly Dictionary<int,int> Components = new();
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CampusEstate,EstateSummary> summaries = new();
    internal int WorkplaceGeometryRevision { get; private set; }
    internal void GeometryChanged() { summaries.Remove(this); WorkplaceGeometryRevision++; }
    private EstateSummary Summary() => summaries.GetValue(this, estate => {
        var cache = new EstateSummary();
        var byId = estate.Floors.ToDictionary(f => f.Id);
        foreach (var floor in estate.Floors) cache.Components[floor.Building] = floor.Building;
        int Root(int b) { while (cache.Components[b] != b) b = cache.Components[b]; return b; }
        foreach (var bridge in estate.Bridges) {
            int a = byId[bridge.From].Building, b = byId[bridge.To].Building;
            cache.DirectLinks.Add(BuildingPair(a,b));
            cache.Components[Root(a)] = Root(b);
        }
        foreach (var floor in estate.Floors) cache.Components[floor.Building] = Root(floor.Building);
        return cache;
    });
    // null division aggregates all owners. null region aggregates all regions.
    public CampusSpatial Evaluate(CampusRules r, string division, int crew, int existingSeats = 0, string region = null, int? campusHeadcount = null, CampusFacilityAccess facilityAccess = default, IReadOnlyList<int> floorIds = null)
    {
        var cache = Summary();
        if (!ReferenceEquals(cache.Rules, r) || cache.FacilityAccess != facilityAccess) {
            cache.Totals.Clear();
            cache.Links.Clear();
            foreach (var floor in Floors) {
                var sums = new CapacityTotals { PassageCount = floor.PassageFitouts.Count + (floor.BridgeFitout > 0 ? 1 : 0) };
                IncludeFloorFacilities(floor,r,facilityAccess,ref sums);
                foreach (var item in floor.Rooms) {
                    int n = item.Room.Capacity(r);
                    switch (item.Room.Use) {
                        case CampusUse.Office: sums.Seats += item.FittedOfficeSeats ?? n; sums.OfficeArea += item.Room.Area; break;
                        case CampusUse.Lab:
                            sums.LabUnits += n;
                            if (facilityAccess.Allows(item.Room.FacilityId)) sums.Lab += r.LabWeight * (1 - Math.Exp(-n / r.LabScale));
                            break;
                        case CampusUse.Collaboration: sums.Collaboration += item.Room.Area; break;
                        case CampusUse.Amenity: sums.Amenities += n; sums.AmenityRooms++; break;
                    }
                }
                cache.FloorTotals[floor.Id] = sums;
                Add(floor.Division, floor.Region); Add(floor.Division, null); Add(null, floor.Region); Add(null, null);
                void Add(string owner, string area) {
                    var key = (owner, area);
                    var value = cache.Totals.GetValueOrDefault(key); value.Add(sums); cache.Totals[key] = value;
                }
            }
            cache.Rules = r;
            cache.FacilityAccess = facilityAccess;
        }
        var t = cache.Totals.GetValueOrDefault((division, region));
        if (floorIds != null) { t = default; foreach (int id in floorIds) t.Add(cache.FloorTotals.GetValueOrDefault(id)); }
        return SpatialTotals(r,t,crew,existingSeats,campusHeadcount??crew);
    }
    private static CampusSpatial SpatialTotals(CampusRules r,CapacityTotals t,int crew,int existingSeats,int people) {
        int seats=existingSeats+t.Seats;
        double amenityUpkeep = t.AmenityRooms * (r.FixedAmenityCost + r.AmenityPerHeadCost * people);
        return new(seats, Math.Min(r.LabMax, t.Lab), Math.Min(1, t.Collaboration / Math.Max(1, crew * r.CollabAreaPerHead)),
            1 - Math.Exp(-r.AmenityRate * (t.Amenities+t.Comfort) / Math.Max(1, people)), crew / (double)Math.Max(1, seats),
            t.BuildingUpkeep + t.LabUnits * r.LabPower + amenityUpkeep +
            t.OfficeArea * r.OfficeUtilitiesPerArea + (t.Collaboration + t.PassageCount * r.BridgeArea) * r.CollaborationUpkeepPerArea) { AmenityUpkeep = amenityUpkeep };
    }
    public bool Install(CampusRules r,CampusFloor f, CampusRoom room,int month,double index,Func<double,bool> pay,CampusFacilityAccess facilityAccess=default)
        => InstallRooms(r, f, new[]{room},month,index,pay,facilityAccess);
    public bool InstallRooms(CampusRules r,CampusFloor f,IReadOnlyList<CampusRoom> rooms,int month,double index,Func<double,bool> pay,CampusFacilityAccess facilityAccess=default)
    {
        if (f == null || f.TitleId!=0 || f.Division == Vacant || !Floors.Contains(f) || rooms.Count == 0 || rooms.Count > r.FloorWidth*r.RoomDepth) return false;
        var additions = new List<CampusInstallation>(rooms.Count);
        foreach (var room in rooms) {
            if (!facilityAccess.Allows(room.FacilityId)) return false;
            if ((f.Id==1 && room.Z<r.RoomDepth && room.X<6) || !room.Fits(r) || (room.Use == CampusUse.Lab && !f.Owned) || f.Rooms.Any(x=>x.Room.Intersects(room)) || additions.Any(x=>x.Room.Intersects(room))) return false;
            if (StudioRoomBlocked?.Invoke(f.Id, room) == true) return false;
            additions.Add(new(room,month,room.Area*r.FitoutPerArea*index,room.Use == CampusUse.Lab ? room.Units*r.LabEquipment*index : 0));
        }
        if (!CampusFootprint.Accessible(r, f.Id, f.Rooms.Select(i=>i.Room).Concat(rooms), f.Corridors)) return false;
        if (!pay(additions.Sum(x=>x.Fitout+x.Equipment))) return false;
        f.Rooms.AddRange(additions); GeometryChanged();
        return true;
    }
    partial void ReserveLegacySlot(string region,CampusRules rules,ref int slot,IReadOnlySet<int?> used);
    public CampusFloor Open(CampusRules r,string region,string division,int month,double index,bool owned,Func<double,bool> pay,CampusFloor building = null)
    {
        if(building!=null && (building.TitleId!=0||!Floors.Contains(building)||building.Region!=region||!building.Owned||!owned))return null;
        int area=r.FloorWidth*r.FloorDepth;
        var f=new CampusFloor { Id=NextId,Tier=PreferredTier,BuildingId=building?.Building??NextId,Region=region,Division=division,Opened=month,Land=owned && building==null?area*r.LandPerArea*index:0,
            Shell=owned?area*r.ShellPerArea*index:0,Rent=owned?0:area*r.LeasePerArea*index };
        if (owned && !pay(f.Land+f.Shell)) return null;
        RestoreParcels();
        if(building!=null)f.Parcel=building.Parcel;
        else {var used=Floors.Where(p=>p.Region==region).Select(p=>p.Parcel).ToHashSet();int slot=0;while(used.Contains(slot))slot++;ReserveLegacySlot(region,r,ref slot,used);f.Parcel=slot;}
        Floors.Add(f); NextId++; GeometryChanged(); return f;
    }
    public double Sell(CampusRules r,CampusFloor f,int month,bool crisis)
    {
        if (!Floors.Contains(f) || f.TitleId!=0 || !f.Owned) return 0;
        double total=0;
        foreach(var storey in Floors.Where(x=>x.Building==f.Building)) {
            double proceeds=storey.RealEstateNav(r,month)*(crisis?r.DistressDiscount:r.LeasebackDiscount);
            storey.Retire(month, CampusFloor.Value(storey.Shell, storey.Opened, month - 1, r.ShellLife) - CampusFloor.Value(storey.Shell, storey.Opened, month, r.ShellLife));
            storey.Shell=storey.Land=0; storey.Leaseback=true; storey.LeasebackMonth=month;
            storey.Rent=proceeds*r.AnnualRentYield/12;
            total+=proceeds;
        }
        GeometryChanged();
        return total;
    }
    public CampusFloor HouseDivision(CampusRules r, string owner, string region, int month, double index, Func<double,bool> pay)
    {
        var assigned = Floors.Find(f => f.Division == owner && f.Region == region);
        if (assigned != null) return assigned;
        var vacant = Floors.Find(f => f.TitleId==0 && f.Division == Vacant && f.Region == region);
        if (vacant != null) {
            vacant.Division = owner; GeometryChanged(); return vacant;
        }
        var hq = Floors.Find(f => f.Region == region && f.TitleId==0 && f.Owned && f.Tier == CampusTier.AUTO_ARCHITECT);
        if (hq != null && Open(r, region, owner, month, index, true, pay, hq) is {} attached) return attached;
        return Open(r, region, owner, month, index, false, pay);
    }
    public int[] VacateDivision(CampusRules r, string owner, int month)
    {
        var vacated = Floors.Where(f => f.Division == owner && f.Id != 1).ToArray();
        foreach (var f in vacated) {
            f.Retire(month, f.Rooms.Sum(i => i.Book(r, month - 1) - i.Book(r, month)));
            f.Rooms.Clear(); f.Division = Vacant;
        }
        GeometryChanged();
        return vacated.Select(f => f.Id).ToArray();
    }
    public bool CanBuildHeritage(CampusRules r, CampusFloor floor, int month) => HeritageFloor == 0 &&
        floor != null && floor.Owned && floor.Division != Vacant && floor.Opened <= month && Floors.Contains(floor) &&
        Floors.Any(f => f.Building == floor.Building && (f.Owned || f.Leaseback) &&
            f.Division != Vacant && f.Opened <= month && (f.TitleId>0 && f.QualifiedSince<=month || f.Rooms.Any(room =>
                room.Month <= month && (room.Room.Use is CampusUse.Office or CampusUse.Lab) && room.Room.Capacity(r) > 0)));
    public bool BuildHeritage(CampusRules r, CampusFloor floor, int month, Func<double,bool> pay)
    {
        if (!CanBuildHeritage(r, floor, month) || !pay(r.LandmarkCost)) return false;
        HeritageFloor = floor.Id; floor.HeritageCost = r.LandmarkCost; floor.HeritageMonth = month;
        return true;
    }
    internal bool CanReturnLease(CampusFloor f, int month) => f != null && f.TitleId==0 && f.Id!=1 && !f.Owned && !f.Leaseback &&
        Floors.Contains(f) && CampusLeaseTerms.CanReturnLegacy(f.Opened,month);

    public bool ReturnLease(CampusFloor f, int month)
    {
        if (!CanReturnLease(f,month)) return false;
        Floors.Remove(f);
        if (LastReturnMonth != month) { LastReturnMonth = month; ReturnedFitouts.Clear(); }
        foreach (var vintage in f.Rooms.GroupBy(i => i.Month)) ReturnedFitouts.Add(new(f.Region, vintage.Key, vintage.Sum(i => i.Fitout)));
        if (f.RetirementMonth == month && f.RetirementDepreciation > 0) {
            // A division may vacate and return its lease in the same close.
            ReturnedFitouts.Add(new(f.Region, month, 0, f.RetirementDepreciation));
        }
        GeometryChanged(); return true;
    }
    // Old saves displayed buildings in regional building-ID order. Resolve their slots before any removal.
    internal void RestoreParcels()
    {
        foreach(var region in Floors.GroupBy(f=>f.Region)) {
            var groups=region.GroupBy(f=>f.Building).OrderBy(g=>g.Key).ToArray();
            var occupied=new HashSet<int>();
            foreach(var group in groups){
                var saved=group.Where(f=>f.Parcel.HasValue).Select(f=>f.Parcel.Value).Distinct().ToArray();
                if(saved.Length==0)continue;
                if(saved.Length!=1 || saved[0]<0 || saved[0]>int.MaxValue/16 || !occupied.Add(saved[0]))throw new JsonException("Invalid campus parcel");
                foreach(var floor in group)floor.Parcel=saved[0];
            }
            int next=0;
            foreach(var group in groups.Where(g=>!g.First().Parcel.HasValue)){
                while(!occupied.Add(next))next++;
                foreach(var floor in group)floor.Parcel=next;
            }
        }
    }
    public void Validate(CampusRules r,int month) => Validate(r,month,null);

    internal void Validate(CampusRules r,int month,Func<CampusFloor,CampusRules> floorRules)
    {
        if (LastReturnMonth < -1 || LastReturnMonth > month || ReturnedFitouts == null || ReturnedFitouts.Any(w => w == null || string.IsNullOrEmpty(w.Region) || !Finite(w.Cost) || !Finite(w.AccruedDepreciation) || w.Installed < 0 || w.Installed > LastReturnMonth) || Bridges==null || !Enum.IsDefined(PreferredTier) || Floors == null || NextId<1 || Floors.Any(f=>f==null) || Floors.Select(f=>f.Id).Distinct().Count()!=Floors.Count) throw new JsonException("Invalid campus estate");
        if (HeritageFloor != 0 && !Floors.Any(f => f.Id == HeritageFloor && (f.Owned || f.Leaseback)) ||
            Floors.GroupBy(f => f.Building).Any(g => !g.Any(f => f.Id == g.Key) || g.Any(f => f.Region != g.First().Region))) throw new JsonException("Invalid campus building");
        if(Bridges.Distinct().Count()!=Bridges.Count || Bridges.Any(b=>b==null || b.From>=b.To || Floors.Find(f=>f.Id==b.From) is not {} a || Floors.Find(f=>f.Id==b.To) is not {} z || a.Region!=z.Region || a.Building==z.Building))throw new JsonException("Invalid campus connection");
        foreach(var f in Floors) {
            if (f.RetirementMonth < -1 || f.RetirementMonth > month || !Finite(f.RetirementDepreciation) || f.BuildingId < 0 || f.Leaseback && f.Owned || f.PassageFitouts==null || f.PassageFitouts.Any(w=>w==null || w.Month<f.Opened || w.Month>month || !Finite(w.Cost)) || !Finite(f.BridgeFitout) || f.BridgeMonth<0 || f.BridgeMonth>month || !Enum.IsDefined(f.Tier) || f.Id<=0 || f.Id>=NextId || f.Opened<0 || f.Opened>month || f.LeasebackMonth<0 || f.LeasebackMonth>month || string.IsNullOrEmpty(f.Region) || string.IsNullOrEmpty(f.Division) ||
                !Finite(f.HeritageCost) || f.HeritageMonth<0 || f.HeritageMonth>month || !Finite(f.Land) || !Finite(f.Rent) || !Finite(f.Shell) || f.Rooms==null) throw new JsonException("Invalid campus floor");
            var rules=floorRules?.Invoke(f) ?? r;
            for(int i=0;i<f.Rooms.Count;i++) { var x=f.Rooms[i]; if(x==null || !x.Room.Fits(rules) || !Finite(x.Fitout) || !Finite(x.Equipment) || x.Month<f.Opened || x.Month>month || f.Rooms.Take(i).Any(y=>y.Room.Intersects(x.Room))) throw new JsonException("Invalid campus room"); }
            if(!CampusFootprint.Accessible(rules,f.Id,f.Rooms.Select(i=>i.Room),f.Corridors))throw new JsonException("Inaccessible campus floor");
        }
    }
    private static bool Finite(double value)=>double.IsFinite(value) && value>=0;
}
