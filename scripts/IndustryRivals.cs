using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class IndustryCampaignData
{
    public IndustryRivalsData Rivals { get; set; } = new();
}

// Names reference the real CompetitorAI roster. All other identifiers are language-independent.
public sealed class IndustryRivalsData
{
    public int Seed { get; set; }
    public int Quarter { get; set; } = -1;
    public int PrivateDividendQuarter { get; set; } = -1;
    public List<IndustryRivalFirm> Firms { get; set; } = new();
    public List<IndustryWaferAllocation> Wafers { get; set; } = new();
    public List<IndustryRivalReport> Reports { get; set; } = new();
    public List<IndustryRivalLaunch> Hardware { get; set; } = new();
    public Dictionary<int, IndustryProcessExperience> ProcessStaff { get; set; } = new();
    public Dictionary<int, double> ObservedOwnStarts { get; set; } = new();
    public bool ProcessStaffObserved { get; set; }
    public List<IndustryRivalScientist> Scientists { get; set; } = new();
    public HashSet<string> Validated { get; set; } = new();
    public HashSet<string> Assets { get; set; } = new();
    public Dictionary<int, string> EntryNames { get; set; } = new();
    public HashSet<int> Entries { get; set; } = new();
    public int DonationYear { get; set; } = -1;
    public int PriorityHires { get; set; }
    public string Crisis { get; set; } = "";
    public List<string> Coalition { get; set; } = new();
    public string Complainant { get; set; } = "";
    public IndustryRivalReviewOrder PendingReview { get; set; }
    public string Remedy { get; set; } = "";
    public int ReviewAfter { get; set; }
    public double Commission { get; set; } = .2;
    public double PerformanceShare { get; set; }
    public double ValueShare { get; set; }
    public double WaitingShare { get; set; }
    public string MarketLeader { get; set; } = "";
}

public sealed partial record EmpireTransferredHolding(EmpireKind Kind,int Month,int RetainedStaff,double Knowledge,double Liability,double MonthlyReceipts);
public sealed partial class IndustryRivalFirm
{
    private string _name;
    private bool _lookupIdentityObserved;
    internal static int LookupIdentityVersion;

    internal void ObserveLookupIdentity() => _lookupIdentityObserved = true;

    public int EmpireCliffUntil { get; set; }
    public double EmpireCliffCut { get; set; }
    public List<EmpireTransferredHolding> EmpireHoldings { get; set; } = new();
    public string Name
    {
        get => _name;
        set
        {
            if (_lookupIdentityObserved && _name != value)
                System.Threading.Interlocked.Increment(ref LookupIdentityVersion);
            _name = value;
        }
    }
    public string Type { get; set; }
    public string Asset { get; set; }
    public string Parent { get; set; } = "";
    // An open negotiation is valid for this session and this month only.
    internal RivalAcquisitionOffer AcquisitionOffer { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool AcquiredPlayerHardware { get; set; }
    public List<IndustryHardwareLine> DivestedLines { get; set; } = new();
    public double DistributionAccounts { get; set; }
    public double DistributionEntitlements { get; set; }
    public int EntrantRetailMonth { get; set; } = -1;
    public double EntrantRetailGross { get; set; }
    public double EntrantRetailCost { get; set; }
    internal double RetailMargin => EntrantRetailGross - EntrantRetailCost;
    public int EnterpriseAccounts { get; set; }
    public int EntrantKey { get; set; }
    public int EntrantYear { get; set; }
    public double Performance { get; set; }
    public double Price { get; set; }
    public double Sdk { get; set; }
    public double MaskToolMaturity { get; set; }
    public int LastOrders { get; set; }
    public double LastUnitCost { get; set; }
    public double PriorPerformance { get; set; }
    public double LastGain { get; set; }
    public int ModelQuarter { get; set; }
    public Dictionary<int, double> ProcessDensity { get; set; } = new();
    public Dictionary<int, IndustryHardwareBlueprint> ModelBlueprints { get; set; } = new();
    public Dictionary<int, IndustryRivalModel> ShippedModels { get; set; } = new();
    public string Move { get; set; } = "";
    public string Target { get; set; } = "";
    public int Due { get; set; }
    public int Stage { get; set; }
    public int StageQuarter { get; set; } = -1;
    public HashSet<string> Adopted { get; set; } = new();
    public HashSet<string> Teardowns { get; set; } = new();
    public List<IndustryRivalCopy> Diffusion { get; set; } = new();
    public double MarketShare { get; set; }
    public int InsiderUntil { get; set; } = -1;
    public int LastCounter { get; set; } = -100;
}

public sealed record IndustryRivalReviewMember(string Company, double TargetPerformance);
public sealed record IndustryRivalReviewOrder(int DueMonth, bool HighFee, List<IndustryRivalReviewMember> Members);
public sealed record IndustryWaferAllocation(int Quarter, string Lead, int MonthlyCapacity, Dictionary<string, int> Units);
public sealed record IndustryRivalCopy(int Due, double Performance, string Source = "", int FirstShipment = -1, int DueMonth = -1, double Opening = 0, double Leader = 0);
public sealed record IndustryProcessExperience(int Node, int Headcount, string Buyer = "");
public sealed record IndustryRivalLaunch(string Id, int Quarter, double Performance, double Price, double Sdk, double Appeal);
public sealed record IndustryRivalReport(int Quarter, string Studio, string Channel, string Subject, int Due, string Evidence = "", double Gain = 0);
public sealed class IndustryRivalScientist
{
    public string Name { get; set; }
    public string Employer { get; set; }
    public int Start { get; set; }
    public int Career { get; set; }
    public int EmployeeId { get; set; }
    public int Generation { get; set; }
    public bool FoundrySpecialist { get; set; }
    public int DepartedEmployeeId { get; set; }
    public long MarketPersonId { get; set; }
    public int AppointmentDue { get; set; } = -1;
    public string Recruiter { get; set; } = "";
    public int VacancyUntil { get; set; }
    public bool Mentor { get; set; }
}

public partial class GameManager
{
    private const string RivalPlayer = EmpireFrame.Player;
    private const string RivalPrefix = "industry.rivals.";
    private static readonly string[] OpeningConsumerProfiles = { "silicon", "toys", "platform", "follower" };
    private static readonly string[] RivalAssets = { "patent", "retail", "foundry", "compiler", "studio", "lab" };
    private IndustryRivalsData MarketRivals => Industry.Rivals ??= new();
    private int RivalQuarter => GameMonth / 3;
    // The campaign's macro-event balance file also accepts competition overrides; mods can override it at runtime.
    private static readonly Lazy<Dictionary<string, float>> RivalBalance = new(() => {
        using var doc = JsonDocument.Parse(Godot.FileAccess.GetFileAsString("res://scripts/industry_crisis/balance_config.json"));
        return doc.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number)
            .ToDictionary(p => p.Name, p => p.Value.GetSingle(), StringComparer.Ordinal);
    });
    private static double RivalLimit(string key, float fallback) => BalanceModDB.Get(key, RivalBalance.Value.GetValueOrDefault(key, fallback));
    private static string RivalText(string key, params object[] args) => Loc.TrF(RivalPrefix + key, args);
    private readonly record struct RivalDecisionCompany(AIStudio Studio, CompetitorLegalCompany Legal, int Id,
        bool Eligible, bool Controlled, bool InCourt, bool FullOperator);
    private readonly Dictionary<string, RivalDecisionCompany> _rivalDecisionStudios = new(StringComparer.Ordinal);
    private readonly HashSet<string> _rivalDecisionStudioNames = new(StringComparer.Ordinal);
    internal IReadOnlySet<string> RivalDecisionStudioNames =>
        KernelPhase == IndustryKernelPhase.Rivals ? _rivalDecisionStudioNames : null;
    private readonly Dictionary<string, IndustryRivalFirm> _rivalDecisionFirms = new(StringComparer.Ordinal);
    private readonly HashSet<string> _rivalDecisionSubsidiaries = new(StringComparer.Ordinal);

    private readonly Dictionary<AIStudio,float> _rivalDecisionQuotes = new();
    private readonly Dictionary<string, IndustryCompetitorDesk> _rivalDecisionDesks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _rivalDecisionCapacities = new(StringComparer.Ordinal);

    internal float ReadRivalDecisionQuote(AIStudio studio)
    {
        if (KernelPhase != IndustryKernelPhase.Rivals) return studio.SharePrice;
        if (!_rivalDecisionQuotes.TryGetValue(studio,out float quote))
            _rivalDecisionQuotes.Add(studio,quote = studio.SharePrice);
        return quote;
    }

    private void IndexRivalDecisionRoster()
    {
        _rivalDecisionQuotes.Clear();
        _rivalDecisionCapacities.Clear();
        _rivalDecisionUnitCosts.Clear();
        _rivalDecisionOperations.Clear();
        _rivalDecisionDesks.Clear();
        foreach (var desk in Industry.Competitors.Firms)
            _rivalDecisionDesks.Add(desk.Name, desk);
        _rivalDecisionStudios.Clear();
        _rivalDecisionStudioNames.Clear();
        var register = Industry.CompanyRegister;
        bool useLegalTier = HasIndustryCampaign && Population.Active.Count != 0;
        foreach (var studio in _competitor.Studios) {
            // An inactive studio can still hold a controlling stake in another company.
            _rivalDecisionStudioNames.Add(studio.Name);
            if (!studio.IsOperating) continue;
            int id = register.Find(IndustryReplay.StudioKey(studio.Name));
            var company = PopulationCompany(studio.Name);
            bool eligible = company == null || company.Founded < GameMonth;
            bool full = !useLegalTier || company?.Tier == CompetitorTier.Full;
            _rivalDecisionStudios.TryAdd(studio.Name, new(studio, company, id, eligible, ControlsCorporateStudio(studio), CourtFrozen(id), full));
        }
        _rivalDecisionFirms.Clear();
        _rivalDecisionSubsidiaries.Clear();
        foreach (var firm in MarketRivals.Firms) {
            _rivalDecisionFirms.TryAdd(firm.Name, firm);
            if (firm.Parent.Length != 0) _rivalDecisionSubsidiaries.Add(firm.Name);
        }
        _pressureStudioAliases?.Clear();
    }

    private IndustryRivalFirm FindRivalFirm(string name) => KernelPhase == IndustryKernelPhase.Rivals
        ? _rivalDecisionFirms.GetValueOrDefault(name)
        : TechReferencePath ? MarketRivals.Firms.Find(firm => firm.Name == name) : FindLiveRivalFirm(name);

    private AIStudio RivalStudio(string name)
    {
        if (_competitor == null || name == null) return null;
        if (KernelPhase == IndustryKernelPhase.Rivals) return _rivalDecisionStudios.GetValueOrDefault(name).Studio;
        if (!TechReferencePath) return FindLiveRivalStudio(name);
        foreach (var studio in _competitor.Studios)
            if (studio.Name == name && studio.IsOperating) return studio;
        return null;
    }
    private bool IndependentRival(IndustryRivalFirm firm)
    {
        if (firm.Parent.Length != 0) return false;
        if (KernelPhase == IndustryKernelPhase.Rivals)
            return _rivalDecisionStudios.TryGetValue(firm.Name, out var company) && company.FullOperator &&
                !company.InCourt && !company.Controlled;
        return !CourtFrozen(firm.Name) && PopulationFullOperator(firm.Name) &&
            RivalStudio(firm.Name) is {} studio && !ControlsCorporateStudio(studio);
    }
    private CompetitorSpecies RivalSpecies(IndustryRivalFirm firm) =>
        firm.Name != null && PopulationCompany(firm.Name) is { } company && BoardFor(company.Id) is { } board ? board.Species :
            CompetitorSpeciesIdentity.FromLegacyProfile(firm.Type, firm.Asset);

    private static AIStrategy RivalStrategy(CompetitorSpecies species) => species switch
    {
        CompetitorSpecies.PERF_HARDWARE_JUNKIE or CompetitorSpecies.IDM_SILICON_TITAN => AIStrategy.Aggressive,
        CompetitorSpecies.BLUE_OCEAN_TOYMASTER or CompetitorSpecies.PURE_IP_NPE => AIStrategy.NicheHunter,
        CompetitorSpecies.FAST_FOLLOWER_CLONER => AIStrategy.Copycat,
        CompetitorSpecies.ECOSYSTEM_HEGEMON or CompetitorSpecies.PURE_FOUNDRY_GIANT => AIStrategy.Balanced,
        _ => throw new ArgumentOutOfRangeException(nameof(species))
    };

    private string RivalWall(IndustryRivalFirm firm) => RivalSpecies(firm) switch
    {
        CompetitorSpecies.PERF_HARDWARE_JUNKIE => "memory",
        CompetitorSpecies.IDM_SILICON_TITAN or CompetitorSpecies.PURE_FOUNDRY_GIANT => "silicon",
        CompetitorSpecies.ECOSYSTEM_HEGEMON or CompetitorSpecies.PURE_IP_NPE => "compiler",
        CompetitorSpecies.BLUE_OCEAN_TOYMASTER or CompetitorSpecies.FAST_FOLLOWER_CLONER => "graphics",
        _ => throw new ArgumentOutOfRangeException(nameof(firm))
    };

    // A hardware unit must actually ship before its design can be copied. Id remains stable over save/load.
    internal void RecordIndustryRivalHardware(string id, double performance, double retailPrice, double sdk, double appeal)
    {
        if (!HasIndustryCampaign || string.IsNullOrWhiteSpace(id) || !(performance > 0 && retailPrice > 0) ||
            !double.IsFinite(performance + retailPrice + sdk + appeal)) return;
        var launches = MarketRivals.Hardware;
        var offer = new IndustryRivalLaunch(id, RivalQuarter, performance, retailPrice, Math.Clamp(sdk, 0, 1), Math.Clamp(appeal, 0, 1));
        int previous = launches.FindIndex(p => p.Id == id);
        if (previous < 0) launches.Add(offer);
        else launches[previous] = offer with { Quarter = launches[previous].Quarter, Performance = launches[previous].Performance };
        var product = Hardware.Products.Find(p => RivalHardwareId(p) == id && p.ShippedUnits > 0 && p.FirstSale?.Month == GameMonth);
        if (product != null) ExposePlayerArchitecture(product);
    }

    internal void RecordIndustryRivalInnovation(string id)
    {
        if (HasIndustryCampaign && !string.IsNullOrWhiteSpace(id)) MarketRivals.Validated.Add(id);
    }
    internal void RecordIndustryStoreCommission(double fraction)
    {
        if (HasIndustryCampaign && double.IsFinite(fraction)) MarketRivals.Commission = Math.Clamp(fraction, 0, 1);
    }
    internal bool HasIndustryRivalAsset(string id) => HasIndustryCampaign && MarketRivals.Assets.Contains(id);
    internal double IndustryRivalPlayerShare => (MarketRivals.PerformanceShare + MarketRivals.ValueShare) / 2;
    internal int IndustryRivalChiefs => MarketRivals.Scientists.Count(s => s.Employer == RivalPlayer && !s.Mentor && _empMgr.Employees.Any(e => e.Id == s.EmployeeId));
    internal string IndustryFrontierRival => MarketRivals.Firms.Where(f => IndependentRival(f) && RivalSpecies(f) != CompetitorSpecies.FAST_FOLLOWER_CLONER)
        .OrderByDescending(f => f.Stage).ThenByDescending(f => f.Performance).Select(f => f.Name).FirstOrDefault();

    private static int RivalDraw(int seed, int quarter, string salt, int range)
    {
        // Stable across processes and independent of UI access and ordering of other simulations.
        uint h = unchecked((uint)seed * 16777619u ^ (uint)quarter);
        foreach (char c in IndustryReplay.StudioKey(salt)) h = unchecked((h ^ c) * 16777619u);
        h ^= h >> 16;
        return (int)(h % (uint)range);
    }
    private void RivalReport(int q, string studio, string channel, string subject, int due, string evidence = "", double gain = 0,
        int? jobOpenings = null)
    {
        var log = MarketRivals.Reports;
        log.Add(new(q, studio, channel, subject, due, evidence, gain));
        if (log.Count > 96) log.RemoveAt(0);
        ObserveCompetitorReport(log[^1],jobOpenings);
        ObserveLeadershipReport(log[^1]);
    }
    private void RivalMilestone(string id, string key, params string[] names) => RecordIndustryMilestone("rival:" + id, RivalPrefix + key, names);
}
