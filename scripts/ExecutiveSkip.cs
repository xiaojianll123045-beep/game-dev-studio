using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private HashSet<string> _knownDecisions;
    // Match the same signal identities regardless of the language used to display them.
    private IEnumerable<(string Id, string Text)> ExecutiveSignals()
    {
        if (ExecutiveCashFloor() < 0) yield return ("未来三个月有资金缺口", Loc.UiText("未来三个月有资金缺口", "Cash shortfall in the next three months."));
        if (PendingPlayerAcquisition != null) yield return ("收到收购提议", Loc.UiText("收到收购提议", "Acquisition offer received."));
        foreach (var e in _empMgr.Employees.Where(e => e.ConsideringOffer))
        {
            string name = e.DisplayName;
            yield return ($"{name} 正考虑其他公司的邀请", ExecutiveText($"{name} 正考虑其他公司的邀请", $"{name} is considering an offer from another company."));
        }
        foreach (var trend in _trendMgr.ActiveTrends)
        {
            string name = trend.Name;
            yield return ($"市场趋势 · {name}", ExecutiveText($"市场趋势 · {name}", $"Market trend · {name}"));
        }
        foreach (var p in _devMgr.Projects.Where(p => !p.IsReleased))
        {
            if (!IsManaged(p))
            {
                if (p.StagePlan?.PlannerId == 0)
                {
                    string id = $"{p.Name} · 等待策划 {p.StagePlan.Target}";
                    yield return (id, ExecutiveText($"{p.Name} · 等待策划 {p.StagePlan.Title}", $"{p.Name} · Waiting for planning: {p.StagePlan.Title}"));
                }
                if (GameDevManager.NeedsPlaytestReview(p))
                    yield return ($"{p.Name} · 等待试玩", ExecutiveText($"{p.Name} · 等待试玩", $"{p.Name} · Waiting for playtest"));
                if (GameDevManager.IsReleaseCandidate(p))
                    yield return ($"{p.Name} · 可安排发售", ExecutiveText($"{p.Name} · 可安排发售", $"{p.Name} · Ready to schedule for release"));
                if (p.Blueprint?.Prototype?.Phase == PrototypePhase.Review)
                    yield return ($"{p.Name} · 原型评审", ExecutiveText($"{p.Name} · 原型评审", $"{p.Name} · Prototype review"));
            }
            int? target = p.Producer?.TargetMonth > 0 ? p.Producer.TargetMonth : _devMgr.ForecastCompletionMonth(p);
            if (target == null) continue;
            foreach (var (studio, game, _) in _competitor.UpcomingReleases)
                if (studio.IsOperating && game.Genre == p.Genre && game.F04Launch is { } launch &&
                    launch.AnnouncedMonth <= GameMonth && launch.ReleaseMonth == target)
                    yield return ($"{p.Name} · 同档期竞品 {game.Name}", ExecutiveText($"{p.Name} · 同档期竞品 {game.Name}", $"{p.Name} · Competing release: {game.Name}"));
        }
    }

    private static string ExecutiveText(string chinese, System.FormattableString english) =>
        Loc.CurrentLang == 0 ? chinese : Loc.InlineFormat(english);

    private int _executiveReleases, _executiveJobs;
    internal void StartExecutiveSkip()
    {
        if (!ProducerAvailable) return;
        if (ImportantEventWaiting || !StartIndustryJump(IndustryMonthJump.Executive))
        {
            ShowToast(Loc.Tr("industry.pacing.seek"),
                Loc.UiText("请先处理当前重要事项或关闭阻塞窗口。", "Handle the pending decision or close the blocking window first."), DeskGold);
            return;
        }
        _executiveReleases = _devMgr.CompletedProjects.Count;
        _executiveJobs = _teamMgr.Teams.Count(t => t.Task == TeamTask.Outsource);
        _knownDecisions = ExecutiveSignals().Select(signal => signal.Id).ToHashSet();
    }

    private void CheckExecutiveSkip()
    {
        var reason = ImportantEventWaiting ? Loc.UiText("有重要事项待确认", "An important decision needs your attention.") :
            _devMgr.CompletedProjects.Count > _executiveReleases ? Loc.UiText("新作品已发售", "A new title has launched.") :
            _teamMgr.Teams.Count(t => t.Task == TeamTask.Outsource) < _executiveJobs ? Loc.UiText("外包交付已结算", "An outsourcing delivery has been settled.") :
            ExecutiveSignals().FirstOrDefault(signal => !_knownDecisions.Contains(signal.Id)).Text;
        if (reason == null && !_industryClock.Reached(GameMonth)) return;
        PauseIndustryClock();
        ShowToast(Loc.UiText("经营快进已暂停", "Fast-forward paused"),
            reason ?? Loc.UiText("已推进 24 个月", "Advanced 24 months."), DeskTeal);
    }
}
