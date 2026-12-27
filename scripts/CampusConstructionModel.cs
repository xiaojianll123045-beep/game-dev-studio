using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record CampusBuildItem(string Zh,double Price,double Monthly,double Thermal,double Light,double Network);
internal sealed record CampusSpaceType(string Zh,string Use,double Minimum,int Limit,double Price,double Monthly,double Effect,bool Staffed);
internal sealed record CampusLift(int MaxStops,double MaxTravelM,double MinRiseM,double MaxRiseM,double[] ShaftM,double SpeedMps,int RatedKg,int Persons,bool OneWay,string Id);
internal sealed record CampusFireRule(int Year,string[] Sites,string[] Needs);
internal sealed record CampusEquipmentTier(string Name,double Factor,string Tech);
internal sealed record CampusBuildRules(Dictionary<string,double> Sites,Dictionary<string,CampusBuildItem> Items,Dictionary<string,CampusSpaceType> Rooms,CampusLift[] Lifts,CampusFireRule[] Fire,CampusEquipmentTier[] Tiers,double Fine,int Grace,double TheftRisk,double FireRisk,double LossFraction,double Mortgage,int[] StageMonths)
{
    public CampusClearHeightLayers ClearHeightLayers { get; init; } = new();
    internal static readonly JsonSerializerOptions Json = new(){PropertyNameCaseInsensitive=true};
    internal static CampusBuildRules Load(string json) => JsonSerializer.Deserialize<CampusBuildRules>(json,Json) ?? throw new JsonException("Missing construction rules");
    internal string[] Requirements(int year,string site) => Fire.Where(f=>year>=f.Year && (f.Sites.Contains("*")||f.Sites.Contains(site))).SelectMany(f=>f.Needs).Distinct().Order(StringComparer.Ordinal).ToArray();
}
internal sealed record CampusClearHeightLayers
{
    public Dictionary<string, double> StructureM { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, double> CeilingM { get; init; } = new(StringComparer.Ordinal);

    internal double NetHeight(CampusLevelPlan floor, CampusSpacePlan room) =>
        floor.Height - StructureM.GetValueOrDefault(floor.Structure) - CeilingM.GetValueOrDefault(room.Ceiling);
}
internal sealed record CampusWallRun(int Id, CampusPoint A, CampusPoint B, string Kind);
internal sealed record CampusWallWindow(int Id, CampusPoint At, string Kind);
internal sealed record CampusLevelPlan(int Id,int Building,int Storey,double Height,CampusPoint[] Outline,string Structure="slab",string Wall="brick",string Glass="single",string Window="casement",string Roof="flat") {
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public CampusWallWindow[] FittedWindows {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public CampusWallRun[] Partitions {get;init;}
    public double InsulationMm {get;init;}
    public CampusPoint[][] Voids {get;init;}=[];
    // Built-in preset (BP01-BP40) that created this level; null for hand-built or imported plans.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string PresetId {get;init;}
}
internal sealed record CampusSpacePlan(int Id,int Level,string Kind,CampusPoint[] Outline,int Units,string Surface="concrete",string Ceiling="exposed",string Color="ivory") { public CampusPoint[][] Cutouts {get;init;}=[]; }
// Outside is node zero. Both landings of a vertical span use At, including basement openings.
internal sealed record CampusOpening(int Id,int From,int To,string Kind,CampusPoint At,CampusPoint? Far=null) { public double Width {get;init;}=1; public int ShaftId {get;init;} [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public double? PitDepthM {get;init;} }
internal sealed record CampusAwning(int Id,int Building,CampusPoint[] Outline);
internal sealed record CampusHostLease(int Level,int HostStoreys,int LandingSpace);
internal sealed record CampusTerminal(int Space,string Kind,int Tier,int Count) { [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int Angle {get;init;} [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public CampusPoint? At {get;init;} }
internal sealed record CampusBuildPlan {
    public CampusHostLease HostLease {get;init;}
    public List<CampusAwning> Awnings {get;init;}=[];
    public int LastLevel {get;set;}
    public int LastSpace {get;set;}
    public int LastOpening {get;set;}
    public List<CampusLevelPlan> Levels {get;init;}=[];
    public List<CampusSpacePlan> Spaces {get;init;}=[];
    public List<CampusOpening> Openings {get;init;}=[];
    public List<CampusTerminal> Terminals {get;init;}=[];
    internal CampusBuildPlan Copy() => this with {Awnings=[..Awnings],Levels=[..Levels],Spaces=[..Spaces],Openings=[..Openings],Terminals=[..Terminals]};
    internal int NextLevel=>checked(Math.Max(LastLevel,Levels.Select(f=>f.Id).DefaultIfEmpty().Max())+1);
    internal int NextSpace=>checked(Math.Max(LastSpace,Spaces.Select(f=>f.Id).DefaultIfEmpty().Max())+1);
    internal int NextOpening=>checked(Math.Max(LastOpening,Openings.Select(f=>f.Id).DefaultIfEmpty().Max())+1);
}
internal sealed record CampusFloorFact(int Id,int Building,int Storey,double Height,double Area,string Structure,string Wall,string Glass,string Window,string Roof,double Insulation,double Daylight);
internal sealed record CampusSpaceFact(int Id,int Level,string Kind,string Use,double Area,int Capacity,string Surface,string Ceiling,double Monthly,double Effect,bool Staffed,string[] Systems,double Network);
internal sealed record CampusEdgeFact(int Id,int From,int To,string Kind) { public int ShaftId {get;init;} public double Width {get;init;}=1; }
internal sealed record CampusPart(string Key,string Spec,double Quantity,double BasePrice,string Life);
internal sealed record CampusBuildFacts(CampusFloorFact[] Floors,CampusSpaceFact[] Rooms,CampusEdgeFact[] Edges,CampusTerminal[] Terminals,CampusPart[] Parts) { public CampusHostLease HostLease {get;init;} }
internal sealed record CampusAsset(string Spec,double Quantity,double Cost,int Month,int Life) {
    public int? Commissioned {get;init;}
    internal double Book(int month) => Commissioned is {} service?CampusFloor.Value(Cost,service,month,Life):Cost;
}
internal sealed record CampusAcceleration(int Month,int RemainingBefore,double Paid);
internal sealed record CampusNotice(int Space,string Rule,int Issued,int Due,double Fine) { public bool Enforced {get;init;} }
internal sealed record CampusLoss(int Month,int Site,int Space,string Kind,string Asset,double Amount);
internal sealed record CampusManagement(bool Expand=true,bool Climate=true,bool Fire=true,bool Computers=true)
{
    public double? ComputerMonthlyBudget { get; init; }
}
internal sealed class CampusTitle {
    public int Id {get;set;}
    public string Region {get;set;}
    public string Location {get;set;}
    public string Division {get;set;}
    public CampusPoint[] Boundary {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool StarterGarage {get;init;}
    public bool LandRecorded {get;set;}
    public double Land {get;set;}
    public int LandAssessmentYear {get;set;} = -1;
    public double AssessedLandTax {get;set;}
    public bool Sold {get;set;}
    public bool Retired {get;set;}
    public SortedSet<int> SoldLevels {get;set;}=[];
    public double SoldLandShare {get;set;}
    public List<CampusRental> Rentals {get;set;}=[];
    public int HostLeaseEnds {get;set;}
    public double HostLeaseRent {get;set;}
    public SortedSet<int> LetLevels {get;set;}=[];
    public bool Let {get;set;}
    public double Lien {get;set;}
    public double LienRate {get;set;}
    public double LienInstallment {get;set;}
    public int LienStarts {get;set;}
    public int LienMatures {get;set;}
    internal HashSet<int> PrivateLevels() => LetLevels.Concat(SoldLevels).Concat(Rentals.Where(r=>r.Active && r.Level!=0 && r.Room==0).Select(r=>r.Level)).ToHashSet();
    internal bool PrivateRoom(CampusSpaceFact room) => LetLevels.Contains(room.Level) || SoldLevels.Contains(room.Level) ||
        Rentals.Any(r=>r.Active && (r.Room==room.Id || r.Level==room.Level && r.Room==0));
    internal IEnumerable<CampusAsset> HeldAssets()
    {
        if(SoldLevels.Count==0)return Assets.Values;
        var privateRooms=Facts.Rooms.Where(r=>SoldLevels.Contains(r.Level)).Select(r=>r.Id).ToHashSet();
        var ownedBuildings=Facts.Floors.Where(f=>!SoldLevels.Contains(f.Id)).Select(f=>f.Building).ToHashSet();
        bool Private(CampusOpening opening) => privateRooms.Contains(opening.From) && (opening.To==0 || privateRooms.Contains(opening.To));
        var privateKeys=new HashSet<string>(StringComparer.Ordinal);
        foreach(int floor in SoldLevels)privateKeys.Add("f/"+floor);
        foreach(int id in privateRooms){privateKeys.Add("r/"+id);privateKeys.Add("t/"+id);}
        foreach(var awning in Layout.Awnings.Where(a=>!ownedBuildings.Contains(a.Building)))privateKeys.Add("awning/"+awning.Id);
        foreach(var opening in Layout.Openings.Where(Private))if(opening.ShaftId==0)privateKeys.Add("e/"+opening.Id);
        foreach(var shaft in Layout.Openings.Where(o=>o.ShaftId>0).GroupBy(o=>o.ShaftId))if(shaft.All(Private))privateKeys.Add("shaft/"+shaft.Key);
        return Assets.Where(a=> {
            int offset=a.Key.IndexOf('/');
            int end=a.Key.IndexOfAny(['/','@'],offset+1);
            return !privateKeys.Contains(a.Key[..end]);
        }).Select(a=>a.Value);
    }
    public int LastClose {get;set;}
    public CampusFloodClosure FloodClosure {get;set;}
    public int Work {get;set;}
    public CampusConstructionJob Job {get;set;}
    public int FireCheckedMonth {get;set;} = -1;
    // Legacy saves retain their persisted access flags until the next safety inspection.
    public bool ImmediateFireClosure {get;set;}
    private bool HasFireClosure(int space) => Notices.Any(n => n.Space == space && (ImmediateFireClosure || n.Enforced));
    public int[] FireAnnouncements {get;set;} = [];
    internal int[] StageLengths(CampusBuildRules rules) => Job?.Stages ?? rules.StageMonths;
    internal bool UnderWork(CampusSpaceFact room) => Work>0 && (Job==null || Job.Rooms.Contains(room.Id) ||
        Facts.Floors.Any(f=>f.Id==room.Level && Job.Buildings.Contains(f.Building)));
    internal bool UnderStructuralWork(int building) => Work>0 && (Job==null || Job.Buildings.Contains(building));
    internal HashSet<int> SealedRooms() => Facts.Rooms.Where(r=>UnderWork(r) || Rentals.Any(lease=>lease.Active && lease.Room==r.Id) || HasFireClosure(r.Id)).Select(r=>r.Id).ToHashSet();
    public int Start {get;set;}
    public int Tier {get;set;}
    public CampusManagement Management {get;set;}=new();
    // Replay omits editor geometry. Retired IDs still affect future construction commands.
    public int[] IssuedIds => [Layout.LastLevel, Layout.LastSpace, Layout.LastOpening];
    public CampusBuildPlan Layout {get;set;}=new();
    public CampusBuildFacts Facts {get;set;}=new([],[],[],[],[]);
    public SortedDictionary<string,CampusAsset> Assets {get;set;}=new(StringComparer.Ordinal);
    public SortedSet<int> BlockedRooms {get;set;}=[];
    internal void RefreshAccess(){var reached=CampusEgress.Reachable(Facts,PrivateLevels(),SealedRooms());BlockedRooms=new(Facts.Rooms.Where(r=>r.Staffed&&!reached.Contains(r.Id)).Select(r=>r.Id));}
    public List<CampusAcceleration> Accelerations {get;set;}=[];
    public List<CampusNotice> Notices {get;set;}=[];
    public List<CampusLoss> Losses {get;set;}=[];
    internal bool Available => !Sold && !Let && !Rentals.Any(r=>r.Active && r.Level==0) && (Work==0 || Job!=null) && Division!=CampusEstate.Vacant;
    internal bool Usable(CampusSpaceFact room) => Available && !PrivateRoom(room) && !BlockedRooms.Contains(room.Id) && !UnderWork(room) && !HasFireClosure(room.Id) && (room.Kind!="server" || room.Systems.Contains("ups") && room.Systems.Contains("generator"));
    internal double Book(int month) => Sold?0:Land*(1-SoldLandShare)+HeldAssets().Sum(a=>a.Book(month));
    internal double Depreciation(int month) => Sold?0:HeldAssets().Sum(a=>a.Book(month-1)-a.Book(month));
}
internal sealed class CampusLandRegister {
    public List<CampusMarketBasis> MarketBasis {get;set;}=[];
    public List<CampusTitle> Titles {get;set;}=[];
    public int NextId {get;set;}=1;
    internal IEnumerable<CampusTitle> Held(string region=null) => Titles.Where(s=>!s.Sold && (region==null || s.Region==region));
    internal bool HasOperatingCapacity(int site,int building) => Held().Any(s=>s.Id==site && s.Layout.HostLease==null && s.Facts.Rooms.Any(r=>r.Use is ("Office" or "Lab") && r.Capacity>0 && s.Usable(r) && s.Facts.Floors.Any(f=>f.Id==r.Level && f.Building==building)));
}

internal sealed record CampusMarketBasis(int Close, string Region, string Kind, decimal Premium);
