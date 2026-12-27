using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    public IndustryFrontiers Frontiers { get; set; } = new();
}

// Persist identifiers and quantities only. The desk and the chronicle translate on every read.
public sealed class IndustryFrontiers
{
    public Dictionary<string, IndustryWallProject> Projects { get; set; } = new();
    public string Active { get; set; } = "";
    public int LastMonth { get; set; } = -1;
    public string FirstWall { get; set; } = "";
    public int CeremonyMonth { get; set; } = -1;
    public int ChronicleCount { get; set; }
    // Null distinguishes count-only beta saves from a signature containing zero highlights.
    public List<IndustryMilestone> SignedHighlights { get; set; }
    public string Signatory { get; set; }
    public string Business { get; set; } = "";
    public string School { get; set; } = "";
    public bool Trusted { get; set; }
    // One-off corporate events the achievement layer reads verbatim instead of re-deriving.
    public bool WentPrivate { get; set; }
    public double LastDivestiturePrice { get; set; }
    public bool RegionLocked { get; set; }
    public List<string> DisabledRules { get; set; } = new();
    public List<IndustryFrontierRace> Races { get; set; } = new();
    public string RecoveryIp { get; set; } = "";
    public double FoundryReceipts { get; set; }
    public int RecoveryMonth { get; set; } = -1;
    public int Restructurings { get; set; }
    public float PledgedReceipts { get; set; }
    public string ConsoleDesign { get; set; } = "";
    public Dictionary<string, double> SectorReceipts { get; set; } = new();
    public bool ReceiptsAtPosting { get; set; }
    public int CashEntriesSeenToday { get; set; }
    public int LastReceiptDay { get; set; } = -1;
    public Dictionary<string, int> Adopted { get; set; } = new();
    public Dictionary<string, string> Turnarounds { get; set; } = new();
    public Dictionary<string, int> Remasters { get; set; } = new();
    // Every asymmetric school that finished a final wall once, in completion order.
    public HashSet<string> SchoolsCompleted { get; set; } = new(StringComparer.Ordinal);
}

public enum IndustryFrontierStage { Pilot, Proven, Validation, Shipped }

public sealed class IndustryWallProject
{
    public string Route { get; set; } = "";
    public IndustryFrontierStage Stage { get; set; }
    public int Funding { get; set; } = 1;
    public double RouteDifficulty { get; set; } = 1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SignedWallIntervalDifficulty { get; set; }
    public bool MidpointReviewed { get; set; }
    public double Proof { get; set; }
    public double Validation { get; set; }
    public int Lots { get; set; }
    public IndustryHardwareLine ConvertedLine { get; set; }
    public long Accepted { get; set; }
    public float Spent { get; set; }
    public int ValidationMonth { get; set; } = -1;
    public int ShippedMonth { get; set; } = -1;
    public string Flagship { get; set; } = "";
    public string FlagshipTitle { get; set; } = "";
    public float Receipts { get; set; }
    public int LastFundedMonth { get; set; } = -1;
}

public sealed partial class IndustryFrontierRace
{
    public string Wall { get; set; } = "";
    public string Studio { get; set; } = "";
    public int Deadline { get; set; }
    public int StrikeMonth { get; set; } = -1;
    public string Response { get; set; } = "";
    public string Pivot { get; set; } = "";
    public int ProtectionUntil { get; set; } = -1;
    public bool Beaten { get; set; }
}

internal sealed record FrontierRoute(string Wall, bool Hardware, double SetupFactor, double BurnFactor, double Learning, int Royalty);
internal sealed record FrontierBalance(int FrontierThreshold, int MinResearchers, int ProofTarget, int PilotSetup,
    int PilotMonth, int ValidationSetup, int ValidationMonth, int InitialYield, int CommercialYield, int RivalBenchmarkYear,
    int WarningMonths, int SecondRaceMonths, int LegendBeforeYear, int RecoveryMonths, int LossOfLicensesMonth,
    Dictionary<string, FrontierRoute> Routes, double RouteSigma, double ReviewNarrowing)
{
    internal static readonly string[] Walls = ["silicon", "memory", "compiler", "graphics"];
    internal static readonly string[] Rules = ["antitrust", "rivals", "poison", "fab_cost", "retirement"];
    private static readonly Lazy<FrontierBalance> Source = new(() => JsonSerializer.Deserialize<FrontierBalance>(
        Godot.FileAccess.GetFileAsString("res://scripts/industry_endgame/balance_config.json")) ?? throw new JsonException("Frontier balance missing"));
    internal static FrontierBalance Config => Source.Value;
}
