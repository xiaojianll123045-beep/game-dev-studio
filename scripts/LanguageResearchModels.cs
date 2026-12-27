#nullable enable
using System;

public enum LanguageResearchTier { Lightweight, Standard, Complete }
public enum LanguageOrientation { Teaching, System, Business, ObjectOriented, Scripting, Functional, MemorySafe }
public enum LanguageToolComponent { StandardLibrary, Optimizer, Debugger, PortBackend }
// Separate from language-wide tools so existing enum values and save data stay stable.
public enum IsaToolComponent { Documentation, Assembler, Debugger, ExtensionBackend }
public enum LanguageBackendDifference { SameIsaFamily, RiscCiscTransition, NewArchitecture }
public enum LanguageResearchState { Developing, Stalled, AwaitingPublication, Completed, Aborted }
public enum LanguageResearchResultCode
{
    NoChange, InvalidInput, Progressed, NoTeam, NoProgress, InsufficientFunds,
    ToolAuthorizationRequired, PublicationPending, Completed, CompanyClosed
}

public sealed record LanguageResearchQuality(decimal Performance, decimal EaseOfUse, decimal Reliability, decimal Tooling);

public sealed record LanguageResearchPlan
{
    public string Name { get; init; } = "";
    public LanguageResearchTier Tier { get; init; }
    public LanguageOrientation Primary { get; init; }
    public LanguageOrientation? Secondary { get; init; }
    public string? InitialSystemId { get; init; }
    public string? HistoricalLanguageId { get; init; }
    public LanguageResearchQuality? Quality { get; init; }
}

public sealed record LanguageToolResearchPlan
{
    public string LanguageId { get; init; } = "";
    public LanguageToolComponent Component { get; init; }
    public string? TargetSystemId { get; init; }
    public string? TargetInstructionSetId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IsaToolComponent? IsaComponent { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public IsaExtension RequiredExtensions { get; init; }
    public LanguageBackendDifference Difference { get; init; }
    public bool Enhancement { get; init; }
}

public sealed record LanguageResearchMonth
{
    // Talent/attendance-adjusted effort; excludes this module's team-size coordination and handover.
    public decimal EffectivePersonMonths { get; init; }
    public int TeamSize { get; init; }
    // Nominal weighted wage already adjusted to the current year and region by the caller.
    public decimal WeightedMonthlyWage { get; init; }
    public decimal HandoverPersonMonths { get; init; }
    public bool CompanyClosed { get; init; }
}

public sealed record LanguageResearchProject
{
    public string Id { get; init; } = "";
    public string CompanyId { get; init; } = "";
    public string LanguageId { get; init; } = "";
    public int RaisedYear { get; init; }
    public int RaisedMonth { get; init; }
    public LanguageResearchPlan? Plan { get; init; }
    public LanguageToolResearchPlan? ToolPlan { get; init; }
    public decimal RequiredPersonMonths { get; init; }
    public decimal CompletedPersonMonths { get; init; }
    public decimal Spent { get; init; }
    public long LastSettledMonth { get; init; }
    public int CompletedYear { get; init; }
    public int CompletedMonth { get; init; }
    public LanguageResearchState State { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool OpeningEcosystem { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool OpeningThirdPartyLibrary { get; init; }
    public LanguageToolComponent? Component => ToolPlan?.Component;
    public bool IsActive => State is LanguageResearchState.Developing or LanguageResearchState.Stalled
        or LanguageResearchState.AwaitingPublication;
}

public sealed record LanguageResearchEstimate(decimal PersonYears, decimal CalendarMonths, decimal Cost);
public sealed record LanguageResearchResult(LanguageResearchResultCode Code, LanguageResearchProject? Project,
    decimal WorkApplied = 0m, decimal Charged = 0m);

public static class LanguageResearchNumbers
{
    private const decimal MonthsPerYear = 12m; // numeric §0.2
    private const decimal WageLoad = 1.3m; // numeric §0.3

    // numeric §3.2: the secondary orientation contributes its square root, not its full multiplier.
    public static decimal PersonYears(LanguageResearchTier tier, LanguageOrientation primary,
        LanguageOrientation? secondary, int year)
    {
        decimal basis = tier switch
        {
            LanguageResearchTier.Lightweight => 3m,
            LanguageResearchTier.Standard => 15m,
            LanguageResearchTier.Complete => 60m,
            _ => throw new ArgumentOutOfRangeException(nameof(tier))
        };
        if (year < 1960 || secondary == primary) throw new ArgumentException("Invalid year or duplicate orientation.");
        decimal era = year switch { < 1970 => 1.5m, < 1980 => 1.2m, < 2000 => 1m, < 2010 => .9m, _ => .85m };
        decimal secondaryFactor = secondary is { } value ? (decimal)Math.Sqrt((double)OrientationFactor(value)) : 1m;
        return basis * OrientationFactor(primary) * secondaryFactor * era;
    }

    private static decimal OrientationFactor(LanguageOrientation orientation) => orientation switch
    {
        LanguageOrientation.Teaching => .6m,
        LanguageOrientation.Scripting => .7m,
        LanguageOrientation.System or LanguageOrientation.Business => 1m,
        LanguageOrientation.ObjectOriented => 1.1m,
        LanguageOrientation.Functional => 1.2m,
        LanguageOrientation.MemorySafe => 1.5m,
        _ => throw new ArgumentOutOfRangeException(nameof(orientation))
    };

    // numeric §1.5: use the printed formula and difference table (its illustrative C amounts disagree).
    public static decimal ToolPersonYears(decimal firstVersionPersonYears, LanguageToolComponent component,
        LanguageBackendDifference difference, bool sameOwnerFirstBackend = false)
    {
        if (firstVersionPersonYears <= 0m) throw new ArgumentOutOfRangeException(nameof(firstVersionPersonYears));
        return firstVersionPersonYears * (component switch
        {
            LanguageToolComponent.StandardLibrary => .20m,
            LanguageToolComponent.Optimizer => .50m,
            LanguageToolComponent.Debugger => .15m,
            LanguageToolComponent.PortBackend => (.05m + .25m * (difference switch
            {
                LanguageBackendDifference.SameIsaFamily => .2m,
                LanguageBackendDifference.RiscCiscTransition => .6m,
                LanguageBackendDifference.NewArchitecture => 1m,
                _ => throw new ArgumentOutOfRangeException(nameof(difference))
            })) * (sameOwnerFirstBackend ? .8m : 1m),
            _ => throw new ArgumentOutOfRangeException(nameof(component))
        });
    }

    public static decimal PersonMonths(decimal personYears) => personYears * MonthsPerYear;
    public static decimal Coordination(int teamSize) => 1m / (1m + .02m * Math.Max(0, teamSize - 8)); // numeric §4.9
    public static decimal PersonMonthCost(decimal weightedMonthlyWage) => weightedMonthlyWage * WageLoad;

    // Talent-adjusted effort becomes usable work after size coordination and handover.
    public static decimal MonthlyWork(LanguageResearchMonth input, decimal remainingPersonMonths) =>
        Math.Clamp(input.EffectivePersonMonths * Coordination(input.TeamSize) - input.HandoverPersonMonths,
            0m, remainingPersonMonths);

    public static LanguageResearchEstimate Estimate(decimal personMonths, int teamSize, decimal weightedMonthlyWage)
    {
        if (personMonths < 0m || teamSize <= 0 || weightedMonthlyWage < 0m)
            throw new ArgumentOutOfRangeException(nameof(personMonths), "Invalid workload, team size or wage.");
        return new(personMonths / MonthsPerYear, personMonths / (teamSize * Coordination(teamSize)),
            personMonths * PersonMonthCost(weightedMonthlyWage));
    }
}
