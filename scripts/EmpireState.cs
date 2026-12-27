using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public enum EmpireKind { Games, Engine, OS, Hardware, Fab, Cloud, Store, Legal, Software, AdvancedPackaging, ArchitectureLab, Compiler }
public enum EmpireStrategy { Delivery, Quality, Frontier }
public enum EmpireTerms { Minimum, Standard, Buyout }
public enum EmpireModel { License, Oem, Freemium, OpenCore, Index, SaaS, WebApps, Creators, MaaS }
public enum EmpireAssetClass { Shell, Equipment, Packaging, Datacenter, Gpu }
public enum EmpireSeverity { Chronicle, Brief, Urgent }
// Year is a scenario benchmark. Old scenario mods identify their technology by product ID.
public record EmpirePrototype(string Id, string Zh, string En, string Family, int Year, double Price, string Hook, double Y2k, string RequiredTech = null)
{
    public string RequiredTech { get; init; } = RequiredTech ?? Id;
    public bool IsAvailable(Func<string, bool> isTechnologyAvailable) => isTechnologyAvailable?.Invoke(RequiredTech) == true;
}
public record EmpireRegion(string Id, string Zh, string En, double Power, double Piracy, double Labor, double Yield, double Risk,
    double Grid, double Pue, double Gray, double Console, double Pc, double[] Tam)
{
    // January market sizes in millions, 1960 through 2030. Tam retains the three public scenario anchors.
    public double[] DecadeMarkets { get; init; }
    // Potential buyers in the career opening snapshot. Monthly demand uses current adoption and confidence.
    internal double? OpeningMarketUnits { get; init; }
}
public record EmpireEntrant(int Key, int Legacy, string Name, string Type, string Asset, double Market, double Maturity, double Margin, int Quarters, int Warning, string CapitalSource = "", int ParentReserve = 0);
public record EmpireCycle(int From,int Through,string[] Regions,double Demand,double Memory);
public record EmpireScenario(EmpirePrototype[] Products, EmpireRegion[] Regions, EmpireEntrant[] Entrants,EmpireCycle[] Cycles)
{
    public EmpireCycle Cycle(int year,string region)=>null;
    public double Demand(int year,string region)=>Cycle(year,region)?.Demand??1;
    public static EmpireScenario Load(string json)
    {
        var s = JsonSerializer.Deserialize<EmpireScenario>(json);
        if (s?.Products is not { Length: > 0 } || s.Regions is not { Length: > 0 } || s.Entrants == null || s.Cycles==null || s.Cycles.Any(c=>c==null||c.Regions==null||c.From>c.Through||c.Demand<=0||c.Memory<=0) ||
            s.Products.Any(p => p==null || p.Price <= 0 || string.IsNullOrEmpty(p.Id) || string.IsNullOrWhiteSpace(p.RequiredTech) || string.IsNullOrEmpty(p.Hook)) || s.Products.Select(p=>p.Id).Distinct().Count()!=s.Products.Length ||
            s.Regions.Any(r => r==null || r.Tam?.Length != 3 || r.Tam.Any(n=>n<=0) || r.DecadeMarkets != null && (r.DecadeMarkets.Length != 8 || r.DecadeMarkets.Any(n => !double.IsFinite(n) || n <= 0)) || r.Grid <= 0 || r.Pue < 1 || r.Console<0 || r.Pc<0 || r.Console+r.Pc>1 || r.Labor<=0 || r.Piracy is <0 or >1) || s.Regions.Select(r=>r.Id).Distinct().Count()!=s.Regions.Length ||
            s.Entrants.Any(e=>e==null || e.Quarters < 1 || e.Warning != 2 || e.Key is < 1 or > 4 || string.IsNullOrWhiteSpace(e.CapitalSource) || e.ParentReserve <= 0) || s.Entrants.Select(e=>e.Key).Distinct().Count()!=s.Entrants.Length)
            throw new JsonException("Invalid empire scenario");
        return s;
    }
}

public enum EmpireEquipmentResult { Rejected, Submitted, Installed }

// The game ledger and rival register remain the owners of cash. A frame lives for one command or close.
public sealed class EmpireFrame
{
    public const string Player = "@player";
    public Func<string,double> RegionalDemand = _=>1, MemoryIndex = _=>1, TradeRisk = _=>0;
    public List<int> AdviserIds = new();
    public int Month, Year, Seed, NamedLeads, StudioCrew, Architecture;
    public string LegalRegion;
    internal Func<EmpireKind,double> ResearchReservation;
    public double ArchitecturePerformance;
    public int? StudioHeadcount;
    public Func<EmpireDivision,double,double> SpatialFriction;
    public Action<EmpireDivision> HouseCampusDivision, VacateCampusDivision;
    public Action<EmpireDivision, EmpireDivision> MergeCampusDivisions;
    public Func<EmpireDivision,double> ClimateLaborShare;
    public Func<EmpireDivision,double> WorkplaceWageIndex;
    internal Func<double, string, double> F19EmployerContribution;
    public Func<EmpireDivision,double> CampusHiringFactor;
    public Func<EmpireDivision,bool> CampusHiringBlocked;
    public Func<EmpireDivision,double> CampusDebtMultiplier, CampusTurnover, CampusFlightFactor, CampusBurnFactor;
    internal Func<bool, bool> ResolveHardwareIncident;
    public double Reputation = 65, PhysicalRevenue, TotalRevenue, Debt, SharePrice, IdleServers, HardwareRevenue, HardwareCost;
    public bool OemReady, SecureKernel; public double EnterpriseReach=1; public double EnterpriseBidCompetition; public double LiquidCash;
    public double RelevantMarketShare;
    public bool UnifiedPressureAntitrust;
    public bool Listed, Broadband, Payments, Isolation, VirtualHardware, Tensor, ShippedServer, EfficientServer, Compiler, SupplierOs;
    public EmpireScenario Rules;
    public Func<string, bool> IsTechnologyAvailable;
    internal Func<string, double> SoftwareTechnologyGrade;
    internal Action<EmpireSoftware, string> ShipSoftwareTechnology;
    internal Func<string, int?> SoftwareDateDigits;
    public Func<string, bool> CanResearchTechnology;
    public Func<string, bool> CanProveTechnology;
    public Action<string, int> DeliverTechnology;
    public Func<EmpireValuation> CompanyValuation;
    public Func<string, double, bool> CanBuyControl;
    public Func<string, double, bool> BuyControl;
    public Func<EmpireKind, bool> AcquisitionRestrictsBusiness;
    public bool OutsideControl, InvestorKpi;
    public IssuerCovenant Charter;
    public Func<string, bool> ExecuteAntitrustRemedy;
    public Action<EmpireKind> HiringSignal, PatentSignal;
    public Action<double> AccrueInterest;
    public Func<double, double, bool> PayLegalFiling;
    public Action<double> WriteOffBond;
    public Action<string,double> ReleaseBond;
    public Action<double> DivestitureClosed;
    public Func<double, string, bool> Pay;
    public Func<EmpireAssetClass, string, double, EmpireEquipmentResult> ProcureEquipment;
    public Action<double, string> Receive;
    internal Action<double, double> ReceiveSoftwareSettlement;
    public Action<string, double> TransferToRival;
    public double StandardRoyaltiesPaid;
    public Func<string,double,double> CollectDamages;
    public Func<string,double,double> FundKnight;
    public Action<double> ReturnKnightPrincipal;
    public Func<EmpireOpponent,bool> MadCounter;
    internal double InjunctionBondShare = 1.25;
    internal double PatentDamagesShare = .22;
    internal double PatentFilingCost = 6500;
    internal double QuoteInjunctionBond(EmpireOpponent target) => IndustryPatentLaw.InjunctionBond(target, InjunctionBondShare);
    public Func<EmpireOpponent,bool> ProfitableSuit;
    internal Func<string, bool, TechnologyPatentClaim[]> PatentClaims;
    internal Func<string, bool> BroadPatentStandstill;
    public Action<string> SuitFiled;
    internal Func<string, PatentReviewOrder> PatentReview;
    internal Func<PatentReviewOrder, bool> StartPatentReview;
    internal Func<bool> LegacyPatentReviewPending;
    internal Action<EmpireCase, EmpireNotice> LegalCaseSettled;
    public Func<string,bool> OpenBilateralCase;
    public Action<string> UnilateralTerms;
    public bool NamedNpe;
    public Func<EmpireDivision,double,bool> AcceptDivestiture;
    public Func<EmpireDivision,EmpireSaleOffer[]> DivestitureOffers;
    public Func<EmpireDivision,EmpireSaleOffer,bool> CloseDivestitureOffer;
    public Func<double, double> RentToRivals;
    public List<EmpireOpponent> Opponents = new();
}
public record EmpireOpponent(string Id, double Patents, double Exposure, double WindowRevenue, bool Npe = false)
{
    internal double EnjoinableRevenue { get; init; } = WindowRevenue * Exposure;
    internal double? EstimatedCash { get; init; }
}
public record EmpireNotice(int Month, EmpireSeverity Level, string Code, string Subject, double Value);
public record EmpireLayoff(int Month, EmpireKind Kind, int Count, int CompanyBefore, int UnitBefore, int Sequence=0, int DivisionId=0)
{
    public bool? CountedInWave { get; init; }
}
public record EmpireAlumni(int Month, EmpireKind Specialty, int People, EmpireTerms Terms, int Stars)
{
    public double? DepartmentKnowledge { get; init; }
    public double? ArchitectureKnowledge { get; init; }
}
public record EmpireAsset(EmpireKind Kind, EmpireAssetClass Class, double Price, int Month, string Region, int DivisionId = 0);
public record EmpireExpense(int Month, double Sales, double Opex, double Depreciation, double Capex, double SoftwareSales, double SoftwareCost, decimal IncomeTax = 0, decimal CustomsDuty = 0, decimal IncomeTaxPaid = 0)
{
    public FixF21TaxStatement TaxDetails { get; init; } = new();
}
public record EmpireCase(string Target, int Due, double Bond, bool Wins, bool Mad, bool Npe, double Damages)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public TechnologyPatentClaim TechnologyClaim { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? LossFee { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? MonthlyCounterFee { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OutsideCounsel { get; init; }
}
public sealed class EmpireRoute
{
    public double Bom {get;set;}=1; public double Performance {get;set;}=1;
    public int Id {get;set;} public bool Frontier {get;set;} public double Difficulty {get;set;}
    public double Alternate {get;set;} public double Progress {get;set;} public double SecondProgress {get;set;}
    public bool Reviewed {get;set;} public double Target {get;set;} = 1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string TechnologyId { get; set; }
}
public enum EmpireOrderStep { Approved, KernelResearch, FabEquipment, WaferContract, Hosting, Court, HostingBuild }
public sealed record EmpireCommission(int Route, int Approved, EmpireOrderStep Step = EmpireOrderStep.Approved,
    string Subject = "", int Due = -1, int Reference = 0);
public sealed class EmpireHostingOrder
{
    public int Route { get; set; }
    public string Tenant { get; set; } = "";
    public int Start { get; set; }
    public int Until { get; set; }
    public int Seats { get; set; }
    public double Rate { get; set; }
    public double LastPaid { get; set; }
    public double Received { get; set; }
}
public sealed class EmpireDivision
{
    public int Id { get; set; }
    public bool CounterofferUsed { get; set; }
    public EmpireSaleOffer AcceptedCounteroffer { get; set; }
    public bool DelegatedSlim { get; set; }
    public bool DelegatedRiskProduction { get; set; }
    public string DelegatedNamePattern { get; set; } = "";

    public string DelegatedHardwareName(int year) => (string.IsNullOrWhiteSpace(DelegatedNamePattern) ? "HW {year}-{sequence}" : DelegatedNamePattern)
        .Replace("{year}", year.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("{sequence}", Success.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Trim();
    public CompetitorPackageQualification PackageStudy { get; set; }
    public bool PendingWorkoutSale {get;set;}
    public EmpireKind Kind {get;set;} public int Staff {get;set;} public int Target {get;set;}
    public double DeliveredBom {get;set;}=1; public double DeliveredPerformance {get;set;}=1;
    public int Rigor {get;set;} = 1; [JsonConverter(typeof(EmpireExplorationQuotaConverter))] public double Quota {get;set;} = .15; public double Principal {get;set;} = .12;
    public int ReorgUntil {get;set;} public int ReorgMonth {get;set;}=-36;
    public double CampusTurnoverRemainder {get;set;}
    public double Knowledge {get;set;} public double Labs {get;set;} public double Debt {get;set;}
    public int TrustUntil {get;set;} public int ExecutedDeliveries {get;set;} public int Success {get;set;} public int Failed {get;set;}
    public EmpireCommission Commission { get; set; }
    // Pre-order saves counted completed studies as executed. Their real orders cannot be reconstructed.
    public int FulfilledOrders { get; set; }
    public int LastFulfilled { get; set; } = -1;
    [JsonIgnore] public bool UsesCommission => Kind is EmpireKind.OS or EmpireKind.Fab or EmpireKind.Cloud or EmpireKind.Legal;
    public int Weight {get;set;} = 1; public bool Auto {get;set;} public bool? DelegationChoice {get;set;} public bool Zoom {get;set;} public bool NamedDirection {get;set;} public int NamedLeadId {get;set;}
    public EmpireStrategy Strategy {get;set;} public int Revision {get;set;} public int NextCycle {get;set;}
    public double BudgetEfficiency {get;set;} = 1; public string Hub {get;set;} = "NA";
    public List<string> Hubs {get;set;} = new(){"NA"}; public List<double> Funding {get;set;} = new();
    public EmpireRoute Route {get;set;} public int UsedCuts {get;set;} public int LastShock {get;set;} = -12;
    public double PatentHistory {get;set;} public double Compliance {get;set;}
}
public sealed partial class EmpireSoftware
{
    public string Id {get;set;} public string Region {get;set;} public EmpireModel Model {get;set;}
    public int Launch {get;set;} public int Notice {get;set;} = -1; public bool Migration {get;set;}
    public int CliffUntil {get;set;} public double CliffCut {get;set;} public double Users {get;set;}
    public double PriceFactor {get;set;} = 1; public double LastPrice {get;set;} = 1;
    public int Architectures {get;set;} = 1; public int Apis {get;set;} = 1; public int Compliance {get;set;} = 1;
    public double RivalCustomers {get;set;} public double Churned {get;set;} public double FreshContracts {get;set;}
    public bool Audited {get;set;} public double LastSales {get;set;} public double LastCosts {get;set;}
    public double CodeDebt {get;set;} = .05; public bool Frozen {get;set;}
    [JsonIgnore] public int Locked => (int)Math.Ceiling(2 * (1 + CodeDebt) * (1 + .12*(Architectures-1)) * (1 + .16*(Apis-1)) * (1 + .15*(Compliance-1)));
}
public sealed partial class EmpireState : IJsonOnDeserialized
{
    public int LastMonth {get;set;} = -1; public int Serial {get;set;} public int Budget {get;set;}
    public List<EmpireDivision> Divisions {get;set;} = new(){new(){Kind=EmpireKind.Games, Id=1}};
    public int DivisionSequence { get; set; } = 1;
    public List<EmpireHostingOrder> HostingOrders { get; set; } = new();
    public List<EmpireSoftware> Products {get;set;} = new(); public List<EmpireAsset> Assets {get;set;} = new();
    public List<EmpireLayoff> Layoffs {get;set;} = new(); public List<EmpireAlumni> Alumni {get;set;} = new();
    public List<EmpireCase> Cases {get;set;} = new(); public List<EmpireExpense> Books {get;set;} = new();
    public List<EmpireNotice> History {get;set;} = new(); public int ScarUntil {get;set;} public double Scar {get;set;}
    public double Arrears {get;set;} public double StandingDelta {get;set;} public double LockIn {get;set;}
    public double PendingCapex {get;set;} public double PendingOpex {get;set;} public int LastFinanceQuarter {get;set;} = -1;
    public EmpireDivision Find(EmpireKind kind) => Divisions.Find(d => d.Kind==kind);
    public bool Has(EmpireKind kind) => Find(kind)!=null;
    public EmpireNotice Note(int month, EmpireSeverity level, string code, string subject="", double value=0)
    {
        var notice = new EmpireNotice(month,level,code,subject,value);
        History.Add(notice);
        if (History.Count>256) History.RemoveAt(0);
        return notice;
    }
    public static double Draw(int seed, int serial, int salt)
    {
        uint h=unchecked((uint)seed*2654435761u+(uint)serial*2246822519u+(uint)salt*3266489917u);
        h ^= h >> 16; h = unchecked(h*2246822519u); h ^= h >> 13;
        return (h+.5)/4294967296d;
    }
    public static double RouteDraw(int seed, int id, int salt, double variance)
    {
        double normal=Math.Sqrt(-2*Math.Log(Draw(seed,id,salt)))*Math.Cos(2*Math.PI*Draw(seed,id,salt+1));
        return Math.Clamp(1+normal*variance,.55,1.80);
    }
    private static bool ValidStoredFee(double? fee) => fee is not double value || double.IsFinite(value) && value >= 0;

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (LastMonth < -1 || Budget < 0 || Divisions==null || DivisionSequence < 0 ||
            Divisions.Any(d=>d==null) || Divisions.Where(d => d.Id > 0).GroupBy(d => d.Id).Any(g => g.Skip(1).Any()) || Divisions.Any(d=>d.Id < 0 || !Enum.IsDefined(d.Kind) || d.FulfilledOrders<0 || d.FulfilledOrders>d.ExecutedDeliveries || d.Staff<0 || d.Target is <0 or >200000 || d.Hubs==null || !d.Hubs.Contains(d.Hub) || d.Weight is <0 or >10 || d.Principal is <0 or >1 || d.BudgetEfficiency is <0 or >1 || d.Funding?.Count is null or >36 ||
                (!double.IsFinite(d.CampusTurnoverRemainder) || d.CampusTurnoverRemainder is <0 or >=1) || d.Knowledge is <0 or >1 || d.Rigor is <0 or >2 || !EmpireExploration.Valid(d.Quota) || d.Route is {Difficulty:<.55 or >1.8}) ||
            Divisions.Any(d => d.Route is { TechnologyId: { } tech } r && (d.Kind != EmpireKind.Software || r.Id <= 0 || r.Id > Serial ||
                string.IsNullOrWhiteSpace(tech) || tech != tech.Trim() || tech.Any(char.IsControl))) ||
            Divisions.Any(d => d.Commission is {} o && (!d.UsesCommission || o.Route <= 0 || o.Route > Serial || o.Approved < 0 || o.Approved > LastMonth || !Enum.IsDefined(o.Step) || o.Subject == null || d.Route != null)) ||
            HostingOrders == null || HostingOrders.Any(o => o == null || string.IsNullOrEmpty(o.Tenant) || o.Route <= 0 || o.Start < 1 || o.Until <= o.Start || o.Seats < 1 || !double.IsFinite(o.Rate) || o.Rate <= 0 || !double.IsFinite(o.Received) || o.Received < 0) ||
            HostingOrders.Select(o=>o.Route).Distinct().Count()!=HostingOrders.Count ||
            Products==null || Products.Any(p=>p==null || p.Users<0 || string.IsNullOrEmpty(p.Id) || !Enum.IsDefined(p.Model)) || Products.Select(p=>p.Id).Distinct().Count()!=Products.Count || Books==null || Books.Count>36 || History==null || History.Count>256 ||
            CourtEscrowDue == null || CourtEscrowDue.Any(p => string.IsNullOrWhiteSpace(p.Key) || !double.IsFinite(p.Value) || p.Value <= 0) ||
            Cases==null || Cases.Any(c=>c==null || c.Bond<0 || c.Due<0 || string.IsNullOrEmpty(c.Target) || !ValidStoredFee(c.LossFee) || !ValidStoredFee(c.MonthlyCounterFee)) || Assets==null || Assets.Any(a=>a==null || a.Price<0 || !Enum.IsDefined(a.Class)) ||
            RegionPrices==null || RegionPrices.Values.Any(x=>x is <.4 or >2) || Markets==null || Markets.Values.Any(m=>m==null || m.Installed?.Length!=3 || m.Eligible?.Length!=3 || m.Orders?.Length!=3) ||
            Licenses==null || EntryDue==null || EntryStreak==null || EntryObserved==null || Layoffs==null || Alumni==null || AlumniProcessed<0 || AlumniProcessed>Alumni.Count ||
            CloudRivalMW == null || CloudRivalMW.Any(x => string.IsNullOrWhiteSpace(x.Key) || !double.IsFinite(x.Value) || x.Value < 0) || CloudStage is <0 or >3 || Oversell is <1 or >2.5 || Scar<0 || Sbc is <0 or >.6 || Arrears<0 || Divisions.Sum(d=>(long)d.Staff)>200000)
            throw new JsonException("Invalid empire campaign");
        DivisionSequence = Math.Max(DivisionSequence, Divisions.Select(d => d.Id).DefaultIfEmpty(0).Max());
        foreach (var division in Divisions.Where(d => d.Id == 0)) division.Id = checked(++DivisionSequence);
    }
}
