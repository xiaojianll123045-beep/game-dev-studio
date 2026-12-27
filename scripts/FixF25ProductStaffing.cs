using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed record ProductStaffingQuote(int? Target, int Slots, int[] People, double DeliveryShare, string Block)
{
    internal decimal Cost => 0m;
}

internal sealed record ProductHandover(string Project, int Month, bool Switched, int SoftwareMonth = -1, double SoftwareDays = 0);

internal sealed partial class AutomationState
{
    public Dictionary<string, int> ProductStaffTargets { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<int, ProductHandover> ProductHandovers { get; set; } = new();
}

internal sealed partial class RivalProductResearchState
{
    public Dictionary<long, ProductHandover> Handovers { get; set; } = new();
}

internal static class ProductStaffingRules
{
    private sealed record Tuning(double PlanningMonths, double HandoverWorkShare);
    private static readonly Lazy<Tuning> Settings = new(() =>
    {
        var settings = JsonSerializer.Deserialize<Tuning>(FileAccess.GetFileAsString("res://data/fix_f25_staffing.json"));
        if (settings is not { PlanningMonths: > 0, HandoverWorkShare: > 0 and <= 1 })
            throw new InvalidOperationException("Invalid product staffing configuration");
        return settings;
    });

    internal static TalentAbility[] Slots(IEnumerable<(TalentAbility Role, double Months)> work, int available, int? target)
    {
        var needs = work.Where(row => row.Months > 0).ToArray();
        if (needs.Length == 0 || available <= 0) return [];
        int count = target ?? (int)Math.Min(available, Math.Max(needs.Length,
            Math.Ceiling(needs.Sum(row => row.Months) / Settings.Value.PlanningMonths)));
        count = Math.Clamp(count, 0, available);
        var slots = new List<TalentAbility>(count);
        var counts = new int[needs.Length];
        foreach (int i in Enumerable.Range(0, needs.Length).OrderByDescending(i => needs[i].Months).Take(count))
        {
            slots.Add(needs[i].Role);
            counts[i]++;
        }
        while (slots.Count < count)
        {
            int i = Enumerable.Range(0, needs.Length).MaxBy(i => needs[i].Months / (counts[i] + 1));
            slots.Add(needs[i].Role);
            counts[i]++;
        }
        return slots.ToArray();
    }

    internal static ProductHandover Transfer(ProductHandover prior, string project, int month) =>
        prior?.Project == project ? prior : new(project, month, prior != null, prior?.SoftwareMonth ?? -1, prior?.SoftwareDays ?? 0);

    internal static double WorkShare(ProductHandover entry, int month) =>
        entry is { Switched: true } && entry.Month == month ? Settings.Value.HandoverWorkShare : 1;
}

public partial class GameManager
{
    private TalentAbility[] ProductSlots(string id, string overrideId, int? target,
        params (TalentAbility Role, double Months)[] workload) => ProductStaffingRules.Slots(workload,
            Math.Max(1, _empMgr.Employees.Count), id == overrideId ? target : Automation.ProductStaffTargets.GetValueOrDefault(id) is > 0 and var stored ? stored : null);

    internal ProductStaffingQuote PreviewProductStaffing(string projectId, int? target)
    {
        var demands = ProductCrewDemands(projectId, target).ToArray();
        var demand = demands.FirstOrDefault(row => row.Id == projectId);
        if (demand == null) return new(target, 0, [], 0, Loc.Tr("fix.f25.project_unavailable"));
        if (target is <= 0 || target > _empMgr.Employees.Count)
            return new(target, 0, [], 0, Loc.Tr("fix.f25.invalid_plan"));
        var candidates = ProductCrewCandidates();
        var assigned = ProductCrewDispatch.Assign(demands, candidates, Automation.ProductPins, Automation.ProductCrew, true, B11ProductDispatchShare);
        var production = demand.Domain == TalentMarketDomain.Software && !demand.Maintenance;
        var people = _empMgr.Employees.Where(e =>
        {
            string assignment = Automation.ProductPins.GetValueOrDefault(e.Id) ?? assigned.GetValueOrDefault(e.Id);
            return production ? SoftwareStaffAvailable(e) && SoftwareDeliveryShare(e) > 0 &&
                (e.IsFounder || assignment == projectId || assignment == null && target == null) :
                assignment == projectId && AvailableForAutomation(e);
        }).ToArray();
        double capacity = people.Sum(e => (production ? SoftwareDeliveryShare(e) :
            LeadershipMonthlyDeliveryShare(e) * (1 - LeadershipParallelFraction(e))) * ProductStaffingRules.WorkShare(
                ProductStaffingRules.Transfer(Automation.ProductHandovers.GetValueOrDefault(e.Id), projectId, GameMonth), GameMonth));
        return new(target, demand.Roles.Length, people.Select(e => e.Id).ToArray(), capacity, null);
    }

    internal bool SetProductStaffTarget(string projectId, int? target)
    {
        if (PreviewProductStaffing(projectId, target).Block != null) return false;
        if (target is int count) Automation.ProductStaffTargets[projectId] = count;
        else Automation.ProductStaffTargets.Remove(projectId);
        return true;
    }

    internal string PreviewProductPin(Employee employee, string projectId)
    {
        if (employee == null || !_empMgr.Employees.Contains(employee) || !CanJoinProductCrew(employee) ||
            Automation.Pins.ContainsKey(employee.Id)) return Loc.Tr("fix.f25.invalid_plan");
        if (projectId == null) return null;
        var demand = ProductCrewDemands(projectId, null).FirstOrDefault(row => row.Id == projectId);
        return demand == null ? Loc.Tr("fix.f25.project_unavailable") :
            demand.Roles.Any(role => ProductSkill(employee, role) > 0) ? null : Loc.Tr("fix.f25.invalid_plan");
    }

    private void TrackProductWork(int employee, string project, int month)
    {
        var history = Automation.ProductHandovers;
        history[employee] = ProductStaffingRules.Transfer(history.GetValueOrDefault(employee), project, month);
    }

    private void TrackSoftwareWork(Employee employee, string project)
    {
        TrackProductWork(employee.Id, project, GameMonth);
        var entry = Automation.ProductHandovers[employee.Id];
        Automation.ProductHandovers[employee.Id] = entry with { SoftwareMonth = GameMonth,
            SoftwareDays = (entry.SoftwareMonth == GameMonth ? entry.SoftwareDays : 0) + SoftwareDeliveryShare(employee) };
    }

    private double SoftwareTimeAlreadyUsed(int employee, int month, int days) =>
        Automation.ProductHandovers.GetValueOrDefault(employee) is { } entry && entry.SoftwareMonth == month
            ? entry.SoftwareDays / days : 0;

    private double ProductWorkShare(int employee, string project, int month) => ProductStaffingRules.WorkShare(
        ProductStaffingRules.Transfer(Automation.ProductHandovers.GetValueOrDefault(employee), project, month), month);

    private double SoftwareProductWorkShare(Employee employee) => _software.Current is { } project
        ? ProductWorkShare(employee.Id, SoftwareCrewId(project), GameMonth) : 1;
}
