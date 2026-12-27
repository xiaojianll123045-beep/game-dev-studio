using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record GameDispatchPlan(int? TargetMonth, int Priority);
internal sealed record GameDispatchQuote(GameDispatchPlan Plan, int? PreorderMonth, int? EffectiveMonth, string Block)
{
    internal decimal Cost => 0m;
}

internal sealed partial class AutomationState
{
    public Dictionary<string, GameDispatchPlan> GameDispatchPlans { get; set; } = new(StringComparer.Ordinal);
}

internal static class GameDispatchOrder
{
    internal static int? Due(int? target, int? preorder) => target is int t && preorder is int p
        ? Math.Min(t, p) : target ?? preorder;

    internal static IOrderedEnumerable<T> Sort<T>(IEnumerable<T> projects, int month, Func<T, int?> due,
        Func<T, int> priority, Func<T, double> invested, Func<T, string> id) => projects
        .OrderBy(project => due(project) is int target ? (long)Math.Max(month, target) : long.MaxValue)
        .ThenByDescending(project => priority(project)).ThenByDescending(invested).ThenBy(id, StringComparer.Ordinal);
}

public partial class GameManager
{
    private int? GamePreorderDue(GameProject project) => project.Preorder is { Outstanding: > 0 } preorder
        ? preorder.PromisedMonth ?? _devMgr.ForecastCompletionMonth(project)
        : null;

    internal GameDispatchPlan ReadGameDispatchPlan(GameProject project) => project == null ? new(null, 0) :
        Automation.GameDispatchPlans.GetValueOrDefault(project.DesktopId) ?? new(null, 0);

    internal GameDispatchQuote PreviewGameDispatch(GameProject project, int? targetMonth, int priority)
    {
        string block = project == null || project.IsReleased || !_devMgr.Projects.Contains(project)
            ? Loc.Tr("fix.f25.project_unavailable")
            : targetMonth < 0 || priority < 0 ? Loc.Tr("fix.f25.invalid_plan") : null;
        int? preorder = project == null ? null : GamePreorderDue(project);
        return new(new(targetMonth, priority), preorder, GameDispatchOrder.Due(targetMonth, preorder), block);
    }

    internal bool SetGameDispatchPlan(GameProject project, int? targetMonth, int priority)
    {
        var quote = PreviewGameDispatch(project, targetMonth, priority);
        if (quote.Block != null) return false;
        if (targetMonth == null && priority == 0) Automation.GameDispatchPlans.Remove(project.DesktopId);
        else Automation.GameDispatchPlans[project.DesktopId] = quote.Plan;
        return true;
    }

    private void RecoverGameDispatchPlans()
    {
        var active = _devMgr.Projects.Where(project => !project.IsReleased).ToDictionary(project => project.DesktopId, StringComparer.Ordinal);
        foreach (string id in Automation.GameDispatchPlans.Keys.Where(id => !active.ContainsKey(id)).ToArray())
            Automation.GameDispatchPlans.Remove(id);
        foreach (var project in active.Values)
            if (project.Preorder is { PromisedMonth: null } preorder && _devMgr.ForecastCompletionMonth(project) is int due)
                project.Preorder = preorder with { PromisedMonth = due };
    }
}
