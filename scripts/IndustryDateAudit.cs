using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private sealed record DateAuditStaffRules(int LateAuditFatigue);
    private static readonly Lazy<DateAuditStaffRules> DateAuditStaff = new(() =>
        System.Text.Json.JsonSerializer.Deserialize<DateAuditStaffRules>(FileAccess.GetFileAsString(
            "res://scripts/story_events/date_audit.json")));

    private static IndustryDateFailure[] DateAuditAssets(IEnumerable<IndustryDateAsset> assets) =>
        assets.Select(asset => new IndustryDateFailure(asset.Kind, asset.Id)).ToArray();

    private static bool ValidAuditAssets(IndustryDateFailure[] items, List<IndustryDateAsset> assets) => items == null ||
        items.Length > 0 && items.Distinct().Count() == items.Length &&
        items.All(item => item != null && assets.Any(asset => asset.Kind == item.Kind && asset.Id == item.Id));

    private static bool ValidPlayerAudit(IndustryCrisisState state, int month) => state.AuditOrder is not { } order ||
        !string.IsNullOrWhiteSpace(order.Team) && order.Started >= 0 && order.Started <= month && order.DelayedMonths >= 0 && order.DelayedMonths <= month - order.Started &&
        order.Batches is { Length: > 0 } && order.Completed >= 0 && order.Completed < order.Batches.Length &&
        order.Batches.All(batch => batch != null && ValidAuditAssets(batch, state.Assets)) &&
        order.Batches.SelectMany(batch => batch).Distinct().Count() == order.Batches.Sum(batch => batch.Length) &&
        state.AuditBusyUntil == (long)order.Started + order.DelayedMonths + (long)order.Batches.Length * DateRules.AuditMonths;

    private static IndustryDateAsset[] CompleteDateAssets(List<IndustryDateAsset> assets, IEnumerable<IndustryDateFailure> order, int month)
    {
        var ids = order.ToHashSet();
        // A paid order from an older build still completes under the terms it was signed on.
        var complete = assets.Where(asset => ids.Contains(new(asset.Kind, asset.Id)) &&
            asset.LegacyExposedAt(int.MaxValue)).ToArray();
        foreach (var asset in complete) asset.Repaired = month;
        return complete;
    }

    private bool TeamHasDateAudit(Team team) => HasIndustryCampaign && Crisis.AuditOrder?.Team == team.DesktopId;

    private void RestoreDateAuditTeam()
    {
        if (Crisis.AuditOrder is not { } order || _teamMgr?.Teams.Find(team => team.DesktopId == order.Team) is not { } assigned) return;
        if (assigned.Task != TeamTask.None) return;
        assigned.Task = TeamTask.Outsource;
        assigned.OutsourceMonthsRemaining = Math.Max(0, Crisis.AuditBusyUntil - GameMonth);
    }

    private bool ScheduleDateAudit(IndustryDateAsset[] assets, Team assigned, long quote)
    {
        if (!HasIndustryCampaign || Crisis.AuditOrder != null || assigned == null || !SpareIndustryTeams.Contains(assigned) ||
            IndustryTeamOnAuditContract(assigned) || !assigned.Members.Any(GameDevManager.WorkingThisMonth)) return false;
        var batches = assets.GroupBy(asset => asset.Kind).OrderByDescending(group => group.Sum(DateRules.Claim))
            .ThenBy(group => group.Key, StringComparer.Ordinal).Select(DateAuditAssets).ToArray();
        if (!DateRules.TryAudit(Crisis.Assets, assets, GameMonth, IndustryYear, Crisis.AuditBusyUntil,
            price => price == quote && _res.SpendMoney(price, "maintenance", null, "industry.crisis.audit"))) return false;
        Crisis.AuditBusyUntil = GameMonth + batches.Length * DateRules.AuditMonths;
        Crisis.AuditOrder = new(assigned.DesktopId, GameMonth, batches);
        RestoreDateAuditTeam();
        return true;
    }

    private void FinishDateAudit()
    {
        if (Crisis.AuditOrder is not { } order) return;
        var assigned = _teamMgr?.Teams.Find(team => team.DesktopId == order.Team);
        if (assigned == null || assigned.Members.Count == 0 || assigned.CurrentContract != null || assigned.CurrentProject != null)
        {
            ReleaseDateAuditTeam(assigned);
            return;
        }
        if (GameMonth > order.Started && !assigned.Members.Any(e => assigned.ProductionAttendance(e, WorkMonthDays) > 0))
        {
            order.DelayedMonths++;
            Crisis.AuditBusyUntil++;
        }
        while (order.Completed < order.Batches.Length)
        {
            int due = order.Started + order.DelayedMonths + (order.Completed + 1) * DateRules.AuditMonths;
            if (GameMonth < due) break;
            var completed = CompleteDateAssets(Crisis.Assets, order.Batches[order.Completed++], due);
            if (CalendarYearAt(order.Started) == 1999)
                foreach (var employee in assigned.Members)
                    employee.Fatigue = Math.Min(100, employee.Fatigue + DateAuditStaff.Value.LateAuditFatigue *
                        assigned.ProductionAttendance(employee, WorkMonthDays));
            foreach (var asset in completed.Where(asset => !string.IsNullOrEmpty(asset.Name)))
                RecordIndustryMilestone($"audit:{asset.Kind}:{asset.Id}", "industry.crisis.repaired", asset.Name);
        }
        assigned.OutsourceMonthsRemaining = Math.Max(0, Crisis.AuditBusyUntil - GameMonth);
        if (order.Completed == order.Batches.Length) ReleaseDateAuditTeam(assigned);
    }

    private void ReleaseDateAuditTeam(Team assigned)
    {
        if (assigned is { Task: TeamTask.Outsource, CurrentContract: null, CurrentProject: null })
        {
            assigned.Task = TeamTask.None;
            assigned.OutsourceMonthsRemaining = 0;
        }
        Crisis.AuditOrder = null;
        Crisis.AuditBusyUntil = -1;
    }

    private Func<Team> DrawDateAuditTeams(VBoxContainer parent)
    {
        var teams = SpareIndustryTeams.Where(team => !IndustryTeamOnAuditContract(team) &&
            team.Members.Any(GameDevManager.WorkingThisMonth)).ToArray();
        if (teams.Length == 0 || GameMonth < Crisis.AuditBusyUntil) return () => null;
        var picker = new OptionButton { Name = "DateAuditTeam" };
        foreach (var team in teams) picker.AddItem(team.Name);
        parent.AddChild(picker);
        return () => teams[picker.Selected];
    }

    private void AddDateAuditAction(VBoxContainer parent, string label, IndustryDateAsset[] assets, Func<Team> assigned, string name = null)
    {
        long price = DateRules.AuditTotal(assets, IndustryYear);
        int months = assets.Select(asset => asset.Kind).Distinct().Count() * DateRules.AuditMonths;
        var button = WorkspaceUi.ActionButton(label + " · " + Loc.TrF("misc.total_cost", price) + " · " + Loc.TrF("blueprint.months", months), () =>
        {
            ScheduleDateAudit(assets, assigned(), price);
            ShowIndustryDesk("crisis");
        });
        if (name != null) button.Name = name;
        button.Disabled = assigned() == null || _res.Money < price;
        parent.AddChild(button);
    }
}
