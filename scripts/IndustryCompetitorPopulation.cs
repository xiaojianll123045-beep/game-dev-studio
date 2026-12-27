using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    public IndustryCompetitorPopulation Population { get; set; } = new();
}

public enum CompetitorTier { Full = 1, Specialist = 2 }
public enum CompetitorPopulationChange { Founded, Promoted, Restructured, Archived }
public enum CompetitorPopulationWorkKind { Organization, Jobs, Knowledge, Review }
public sealed record CompetitorPopulationWork(int CompanyId, int Quarter, CompetitorPopulationWorkKind Kind);
public sealed record CompetitorPopulationEvent(int CompanyId, string Name, int Month, CompetitorPopulationChange Change);
public sealed record CompetitorLatentCompany(int Id, string Name, int Entry);
public sealed partial record CompetitorClosure(int Id, string Name, CompetitorTier Tier, int Founded, int Closed,
    int Staff, double UnpaidDebt, string Asset, int ParentId, string[] NamedStaff)
{
    public CompetitorLegacyWork[] Works { get; init; } = [];
}
public sealed record CompetitorRegionalPool(string Region, double Developers, double CloneDensity, double Piracy, double GrayCapacity);
public sealed record CompetitorCut(int Month, EmpireKind Department, int People, int CompanyBefore, int DivisionBefore);
public sealed record CompetitorIncubator(int ParentId, EmpireKind Department, int Due, int Staff, double Knowledge, double Architecture)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string ApplicantRegion { get; init; }
}
public sealed record CompetitorFunding(int InvestorId, int Month, double Cash);
public sealed partial class CompetitorLegalCompany
{
    public int Id { get; set; }
    public string Name { get; set; }
    public int Founded { get; set; }
    public CompetitorTier Tier { get; set; }
    public string Asset { get; set; }
    public int ParentId { get; set; } = -1;
    public double ParentHostility { get; set; }
    public CompetitorFunding Funding { get; set; }
    public List<EmpireDivision> Divisions { get; set; } = new();
    public List<CompetitorCut> Cuts { get; set; } = new();
    public double YearGross { get; set; }
    public int ObservedQuarters { get; set; }
    public int RankedYears { get; set; }
    public bool PuzzleAcquired { get; set; }
    public int LastSpecialistReviewQuarter { get; set; } = -1;
    public double UnclosedLicenseRevenue { get; set; }
    public bool InRestructuring { get; set; }
    public bool OrganizationBound { get; set; }
    public bool CompilerEstateBound { get; set; }
    public List<EmpireKind> SoldDivisions { get; set; } = new();
    public bool SoftwareOnly { get; set; }
}

public sealed partial class IndustryCompetitorPopulation
{
    // Shared by the two admission passes only. Saved populations already own their roster.
    [JsonIgnore] internal int OpeningSpecialistTarget { get; set; }
    // Order IDs survive save/load. Games and hardware predate the other sectors.
    internal static readonly EmpireKind[] VentureKinds = [
        EmpireKind.Games, EmpireKind.Hardware, EmpireKind.Engine, EmpireKind.OS,
        EmpireKind.Fab, EmpireKind.Cloud, EmpireKind.Store, EmpireKind.Legal,
        EmpireKind.Software, EmpireKind.AdvancedPackaging, EmpireKind.ArchitectureLab, EmpireKind.Compiler
    ];
    public int Month { get; set; } = -1;
    public int Quarter { get; set; } = -1;
    public List<CompetitorProcessTeam> ProcessTeams { get; set; } = new();
    public double PlayerHardwareReceipts { get; set; }
    public double PlayerHardwareBasis { get; set; }
    public int Serial { get; set; }
    public List<CompetitorLegalCompany> Active { get; set; } = new();
    public List<CompetitorPopulationWork> WorkQueue { get; set; } = new();
    public int WorkCursor { get; set; }
    public int WorkScheduledQuarter { get; set; } = -1;
    public bool IncubatorsScheduled { get; set; }
    public List<CompetitorLatentCompany> Dormant { get; set; } = new();
    public List<CompetitorClosure> Archive { get; set; } = new();
    public List<CompetitorIncubator> Incubators { get; set; } = new();
    public CompetitorRegionalPool[] Regions { get; set; } = Array.Empty<CompetitorRegionalPool>();
    // Third-party software publishing and hardware design have distinct customers and quarterly books.
    public int[] HighMarginQuarters { get; set; } = new int[2];
}

internal sealed record CompetitorPopulationRules(double OpeningWorldWeight, double OpeningHomeWeight, int RankLimit,
    int RankYears, double SpinChance,
    int SpinMinQuarters, int SpinMaxQuarters, double InheritMin, double InheritMax, double ParentHostility,
    int VentureQuarters, double VentureMargin, int VentureMaxBirths, int SeedCash,
    int Founders, [property: JsonConverter(typeof(EmpireExplorationQuotaConverter))] double ExplorationQuota, int[] OpeningDevelopers, int UsersPerDeveloper, double RegionalAdjustment,
    double ImitationShare, double PiracyResponse, int TalentMonths, int ReservePerWorker, int MinorityShares,
    double InterestCoverage, int DistressQuarters)
{
    internal int OpeningTarget(int year, string home)
    {
        double total = 0, local = 0;
        for (int i = 0; i < WorldOpening.RegionIds.Length; i++) {
            string region = WorldOpening.RegionIds[i];
            var users = WorldOpening.ReadRegionalUsers(year, region) ?? WorldOpening.For(year)?.ReadRegionalUsers(region);
            // Overlapping audiences: average their reach, then model diminishing returns per founding team.
            double audience = ((users?.ComputerUsers?.Value ?? 0) + (users?.InternetUsers?.Value ?? 0)) / 2;
            double teams = (OpeningDevelopers[i] + audience / UsersPerDeveloper) / Founders;
            double score = Math.Log2(1 + teams);
            total += score;
            if (region == home) local = score;
        }
        if (EconomicRegionCatalog.IsEmerging(home)) {
            var users = EmpireRegionalEconomyData.Annual(home, year);
            double audience = ((double)users.Computers + users.Internet) / 2;
            local = Math.Log2(1 + (OpeningDeveloperCount(home, year) + audience / UsersPerDeveloper) / Founders);
        }
        return (int)Math.Round(OpeningWorldWeight * total + OpeningHomeWeight * local, MidpointRounding.AwayFromZero);
    }

    internal double OpeningDeveloperCount(string region, int year)
    {
        int index = Array.IndexOf(WorldOpening.RegionIds, EconomicRegionCatalog.LegacyId(region));
        return OpeningDevelopers[index] * (EconomicRegionCatalog.IsEmerging(region)
            ? EmpireRegionalEconomyData.PopulationShare(region, year) : 1);
    }

    // Legacy desk DTO compatibility only. No admission, promotion, migration or save validation reads these.
    [Obsolete("Unbounded population: use observed counts rather than a fixed capacity display.")]
    internal int FullLimit => int.MaxValue;
    [Obsolete("Unbounded population: use observed counts rather than a fixed capacity display.")]
    internal int SpecialistLimit => int.MaxValue;
    [Obsolete("Unbounded population: use observed counts rather than a fixed capacity display.")]
    internal int StarLimit => int.MaxValue;
    internal static readonly CompetitorPopulationRules Value = Read();
    private static CompetitorPopulationRules Read()
    {
        var rules = IndustryCompetitorSpec.Section("population").Deserialize<CompetitorPopulationRules>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (rules is not { OpeningWorldWeight: > 0, OpeningHomeWeight: > 0,
            OpeningDevelopers.Length: 5, SeedCash: > 0, UsersPerDeveloper: > 0, RankYears: > 0, RankLimit: > 0,
            Founders: > 0, VentureQuarters: > 0, VentureMaxBirths: >= 1 and <= 2,
            MinorityShares: > 0 and < 50 } || rules.SpinMinQuarters < 1 ||
            rules.SpinMinQuarters > rules.SpinMaxQuarters || rules.InheritMin > rules.InheritMax || rules.OpeningDevelopers.Any(n => n < 0) ||
            new[] { rules.InheritMin, rules.InheritMax, rules.SpinChance, rules.RegionalAdjustment,
                rules.ImitationShare, rules.PiracyResponse, rules.ParentHostility, rules.VentureMargin }.Any(v => v < 0 || v > 1))
            throw new JsonException("Invalid competitor population balance");
        return rules;
    }

    internal int ForOpening(int year, string home)
    {
        int initialSpecialists = OpeningTarget(year, home);
#if DEBUG
        var factors = CompetitorQaFactors.State.Value;
        initialSpecialists = factors.RosterOverride ?? initialSpecialists;
        if (factors.Enabled)
            Godot.GD.Print("GDT_QA_INITIAL_SPECIALISTS " + JsonSerializer.Serialize(new { initialSpecialists }));
#endif
        return initialSpecialists;
    }
}

#if DEBUG
internal static class CompetitorQaFactors
{
    internal static readonly Lazy<(bool Enabled, int? RosterOverride, bool LegacyReach)> State = new(Read);

    private static (bool Enabled, int? RosterOverride, bool LegacyReach) Read()
    {
        if (Godot.OS.GetEnvironment("GDT_QA_FACTOR") != "1" ||
            Godot.OS.GetEnvironment("GDT_QA_NO_STEAM") != "1" ||
            Godot.DisplayServer.GetName() != "headless") return (false, null, false);

        bool legacyRoster = Godot.OS.GetEnvironment("GDT_QA_LEGACY_ROSTER") == "1";
        bool roster16 = Godot.OS.GetEnvironment("GDT_QA_ROSTER_16") == "1";
        if (legacyRoster && roster16)
            throw new InvalidOperationException("GDT_QA_LEGACY_ROSTER and GDT_QA_ROSTER_16 are mutually exclusive");
        bool legacyReach = Godot.OS.GetEnvironment("GDT_QA_LEGACY_REACH") == "1";
        Godot.GD.Print("GDT_QA_FACTOR_STATE " + JsonSerializer.Serialize(new { legacyRoster, legacyReach }));
        return (true, legacyRoster ? 8 : roster16 ? 16 : null, legacyReach);
    }
}
#endif
