using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal enum RivalProductKind { HistoricalLanguage, Language, OperatingSystem, Software, Chip, Driver, OsMajor, Compiler }

internal sealed class RivalProductResearchProject
{
    public RivalProductKind Kind { get; init; }
    public string Id { get; init; }
    public string CompanyId { get; init; }
    public string DirectionId { get; init; }
    public bool Historical { get; init; }
    public int StartedMonth { get; init; }
    public decimal RequiredPersonMonths { get; init; }
    public decimal CompletedPersonMonths { get; set; }
    public Dictionary<long, decimal> F19Contributors { get; init; } = new();
    public SoftwareProject Software { get; init; }
}

internal sealed record RivalSoftwareProduct(string CompanyId, SoftwareRelease Release);

internal sealed partial class RivalProductResearchState
{
    public int LastProgressMonth { get; set; } = -1;
    public int LastPlanningMonth { get; set; } = -1;
    public List<RivalProductResearchProject> Active { get; init; } = new();
    public List<RivalSoftwareProduct> SoftwareLibrary { get; init; } = new();
    public HashSet<string> FinishedDirections { get; init; } = new(StringComparer.Ordinal);

    internal static RivalProductResearchState Read(JsonElement root, int month)
    {
        if (!root.TryGetProperty("rivalProductResearch", out var saved)) return new();
        var state = saved.Deserialize<RivalProductResearchState>();
        if (state == null || state.LastPlanningMonth < -1 || state.LastPlanningMonth > month ||
            state.LastProgressMonth < -1 || state.LastProgressMonth > month ||
            state.Active == null || state.SoftwareLibrary == null || state.FinishedDirections == null)
            throw new JsonException("Invalid rival product research state.");

        var ids = new HashSet<(string CompanyId, RivalProductKind Kind, string Id)>();
        foreach (var project in state.Active)
        {
            if (project == null || string.IsNullOrWhiteSpace(project.Id) || string.IsNullOrWhiteSpace(project.CompanyId) ||
                string.IsNullOrWhiteSpace(project.DirectionId) || !Enum.IsDefined(project.Kind) ||
                project.StartedMonth < 0 || project.StartedMonth > month || project.RequiredPersonMonths <= 0 ||
                project.CompletedPersonMonths < 0 || project.CompletedPersonMonths > project.RequiredPersonMonths ||
                !ids.Add((project.CompanyId, project.Kind, project.Id)) ||
                (project.Kind == RivalProductKind.Software) != (project.Software != null) ||
                (project.Software != null && !ValidSoftware(project.Software)))
                throw new JsonException("Invalid rival product research project.");
        }
        if (state.SoftwareLibrary.Any(product => product?.Release?.Plan == null || string.IsNullOrWhiteSpace(product.CompanyId) ||
            !ValidSoftware(product.Release.Plan, released: true) || !FixF09SoftwareBusiness.ValidOperatingState(product.Release) || product.Release.Plan.Progress != 100))
            throw new JsonException("Invalid rival software release.");
        return state;
    }

    private static bool ValidSoftware(SoftwareProject plan, bool released = false) => SoftwareProject.ValidTitle(plan.Name) &&
        FixF09SoftwareBusiness.ValidCustomOrder(plan.F09CustomOrder) && Enum.IsDefined(plan.F09Hosting) &&
        plan.ProductLine?.Targets is { Count: > 0 } targets && (released || targets.Count == 1) &&
        targets.All(target => target != null && !string.IsNullOrWhiteSpace(target.SystemId)) &&
        !string.IsNullOrWhiteSpace(plan.ProductLine.LanguageId) &&
        plan.Effort is { Length: 3 } && plan.Allocation is { Length: 4 } && plan.Metrics is { Length: 4 } &&
        plan.Metrics.All(double.IsFinite) && double.IsFinite(plan.Defects) && plan.Progress is >= 0 and <= 100 &&
        double.IsFinite(plan.ProductLine.MainProjectWorkMultiplier) && plan.ProductLine.MainProjectWorkMultiplier > 0;
}
