using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameProject
{
    internal int ProducerLaunchAttempt { get; set; } = -1;
    internal string ProducerLaunchReport { get; set; } = "";
    internal string ProducerLaunchIssue { get; set; } = "";
}

public partial class GameManager
{
    private readonly HashSet<GameProject> _runningProducers = new();

    internal void RunProducer(GameProject p)
    {
        if (p == null || !IsManaged(p) || p.IsReleased || p.IsCancelledAfterProto ||
            !_devMgr.Projects.Contains(p) || !_runningProducers.Add(p)) return;
        var order = p.Producer;
        try
        {
            order.LastMonth = GameMonth;
            order.Issue = "";
            order.Report = Loc.TrF("loc.dynamic.50", p.DevProgress);
            var technology = TechnicalAuthorization.Review(this, p);
            if (technology.State == TechMandateState.ReviewRequired)
            {
                order.Issue = TechnicalAuthorization.Message(technology.Reason);
                return;
            }
            if (order.Spent < 0 || order.Budget < order.Spent)
            {
                order.Issue = BusinessText("请核对追加预算", "Check the spending limit");
                return;
            }
            var team = GameDevManager.ProductionTeam(p);
            if (team != null && (team.Task != TeamTask.DevelopGame || IndustryTeamOnAuditContract(team)))
            {
                order.Report = BusinessText("等待原团队归队", "Waiting for the assigned team");
                return;
            }
            if (p.Blueprint?.Prototype is { Phase: PrototypePhase.Review } prototype)
            {
                if (prototype.Confidence < prototype.Gate)
                {
                    order.Issue = BusinessText("原型未通过，请决定后续方案", "Prototype failed. Choose the next step.");
                    return;
                }
                // The signed production balance is part of the original project contract.
                long due = Math.Max(0, prototype.Remainder - prototype.ProductionPaid);
                if ((due > 0 && ExecutiveCashFloor(due) < 0) || !_devMgr.ResolvePrototype(p, PrototypeChoice.Commit))
                {
                    order.Issue = Loc.TrF("loc.dynamic.51", due);
                    return;
                }
            }
            if (team == null && (p.Phase == DevPhase.Planning || GameDevManager.CanChangeCrew(p)))
            {
                team = ProducerTeam();
                if (team == null || !(p.Phase == DevPhase.Planning ? _devMgr.StartDevelopment(p, team) : _devMgr.HandOverProject(p, team)))
                {
                    order.Issue = Loc.Tr("devmenu.no_team");
                    return;
                }
            }
            if (GameDevManager.NeedsPlaytestReview(p))
            {
                var offer = GameDevManager.PreviewPlaytest(p);
                bool rushed = order.TargetMonth > 0 && order.TargetMonth <= GameMonth + 1;
                bool rework = !rushed && (order.Mode == 3 || order.Mode == 2 && offer.Before < order.MinQuality)
                    && ProducerCanPay(p, offer.Fee);
                var choice = rework ? PlaytestChoice.Rework : rushed || p.BugCount > order.MaxBugs
                    ? PlaytestChoice.Trim : PlaytestChoice.Keep;
                if (!_devMgr.TryApplyPlaytest(p, choice))
                {
                    order.Issue = PlaytestText.Get("release.review");
                    return;
                }
                order.Spent += p.Playtest.Fee;
                order.Report = PlaytestText.Result(p.Playtest);
            }
            if (_devMgr.ProducerMarketingDue(p, GameMonth) && p.MarketingOfferedMonth != GameMonth)
            {
                var action = MarketingAction.Choices[order.Mode == 3 ? 1 : 0];
                int price = QuoteMarketingAction(p, GameMonth, action).Price;
                // Standard projects reserve most of the allowance for actual production.
                bool conserve = order.Mode == 2 && (p.MarketingSprintSpent > 0 || price > order.Budget / 3 || price > ExecutiveCashFloor() / 10);
                if (order.Mode == 1 || conserve || p.MarketingHype >= 46 || !ProducerCanPay(p, price))
                {
                    action = MarketingAction.Choices[3];
                    price = 0;
                }
                if (_devMgr.ApplyProducerMarketing(p, action, price))
                {
                    order.Spent += price;
                    order.Report = action.PriceLabel(price);
                }
            }
            if (p.StagePlan is { } plan && plan.WorkDone < GameDevManager.PlanningWork(p))
            {
                ProducerPlan(p, plan);
                return;
            }
            if (GameDevManager.IsReleaseCandidate(p)) ProducerFinish(p, team);
        }
        finally
        {
            if (!p.IsReleased && order.TargetMonth > 0 && GameMonth > order.TargetMonth && string.IsNullOrEmpty(order.Issue))
                order.Issue = BusinessText("已过目标发售月", "Release target missed");
            _runningProducers.Remove(p);
        }
    }

    private Team ProducerTeam() => _teamMgr.Teams.Where(t => _devMgr.CanTakeProject(t) &&
        t.Members.Any(GameDevManager.WorkingThisMonth) && !IndustryTeamOnAuditContract(t))
        .OrderByDescending(t => t.Members.Count(GameDevManager.WorkingThisMonth)).FirstOrDefault();

    private bool ProducerCanPay(GameProject p, long fee) => fee >= 0 && fee <= p.Producer.Budget - p.Producer.Spent &&
        (fee == 0 || _res.Money >= fee && ExecutiveCashFloor(fee) >= 0 && TechnicalAuthorization.AllowsAdditionalSpend(this, p, fee));

    private void ProducerPlan(GameProject p, ProjectStagePlan plan)
    {
        var order = p.Producer;
        order.Report = plan.Title;
        if (plan.PlannerId != 0) return;
        var best = Services.EmployeeManager.Employees.Where(e => _devMgr.AvailableForPlanning(p, e))
            .OrderByDescending(e => GameDevManager.PlannerSkill(p, e)).ThenBy(e => e.Id).FirstOrDefault();
        if (best != null && _devMgr.AssignStagePlanner(p, plan, best)) return;
        int fee = GameDevManager.PlanningFee(p);
        if (!order.AllowOutsource)
            order.Issue = BusinessText("缺少策划，请指派或允许委外", "Assign a planner or allow outsourcing");
        else if (!ProducerCanPay(p, fee) || !_devMgr.AssignStagePlanner(p, plan, null))
            order.Issue = Loc.TrF("loc.dynamic.52", fee);
        else order.Spent += fee;
    }

    private void ProducerFinish(GameProject p, Team team)
    {
        var order = p.Producer;
        if (p.QAWorksheet == null) _devMgr.RunQATest(p);
        float score = GameDevManager.PreviewReviewScore(p);
        order.Report = Loc.TrF("loc.dynamic.53", score, p.BugCount);
        bool defects = B02F05PreparationKey(p) == FixF02Text.Key("defects");
        if (p.BugCount > order.MaxBugs || score < order.MinQuality || defects)
        {
            team ??= ProducerTeam();
            if (team == null || team.Members.Count == 0)
            {
                order.Issue = Loc.Tr("devmenu.no_team");
                return;
            }
            if (p.PolishMonths >= 12 || order.TargetMonth > 0 && GameMonth >= order.TargetMonth)
                order.Issue = BusinessText("打磨仍未达标，请核对发售条件", "Polish targets unmet. Review release criteria.");
            if (p.BugCount > 0 && p.QAWorksheet is { } qa && qa.Found > qa.Fixed)
            {
                if (!_devMgr.ScheduleQAFixes(p, team)) order.Issue = Loc.Tr("devmenu.no_team");
                return;
            }
            // The QA worksheet only covers sampled bugs. Resume normal monthly polish for the rest.
            p.F06QAFixesScheduled = false;
            p.PolishStrat = PolishStrategy.Standard;
            p.Phase = DevPhase.Polishing;
            team.Task = TeamTask.DevelopGame;
            team.CurrentProject = p;
            return;
        }
        if (GameMonth < Math.Max(order.TargetMonth, p.Playtest?.ReleaseFromMonth ?? 0))
        {
            ParkProducerBuild(p, team);
            return;
        }
        string block = _devMgr.ReleaseBlockReason(p);
        if (block == "fix.f05.certification" && _devMgr.SubmitF05Certification(p, _devMgr.PreviewF05Certification(p)))
            block = _devMgr.ReleaseBlockReason(p);
        if (block != null)
        {
            ParkProducerBuild(p, team);
            order.Issue = PlaytestText.Get(block);
            return;
        }
        // Include all regional routes in the cap, then count only new receipts, even on a pending launch.
        bool edition = GameDevManager.IsMarketEdition(p);
        var source = edition ? p : p.BaseProject ?? p;
        long fees = 0;
        if ((edition || FixF02NeedsPatchCertification(p)) && F02Plan(source).Automatic)
        {
            var regions = p.F05Certificate?.Routes.Select(route => route.Region).Distinct() ?? new[] { HomeRegion };
            fees = regions.SelectMany(region => FixF02PreviewGamePublication(p, region, true))
                .Where(q => q.BlockKey == null).DistinctBy(q => q.Route).Sum(q => q.Total);
        }
        if (!ProducerCanPay(p, fees))
        {
            ParkProducerBuild(p, team);
            order.Issue = Loc.TrF("loc.dynamic.54", fees);
            return;
        }
        if (p.ProducerLaunchAttempt == GameMonth)
        {
            order.Report = p.ProducerLaunchReport;
            order.Issue = p.ProducerLaunchIssue;
            return;
        }
        p.ProducerLaunchAttempt = GameMonth;
        int start = F02.History.Count;
        string reason = _devMgr.TryLaunchProject(p, team);
        order.Spent += F02.History.Skip(start).Where(r => r.Quote.Owner == F02Player && r.Quote.Build == p.DesktopId)
            .Sum(r => r.Quote.Total);
        if (reason == FixF02Text.Key("pending")) order.Report = Loc.Tr(reason);
        else if (reason != null) order.Issue = PlaytestText.Get(reason);
        else order.Report = BusinessText("已发售", "Released");
        p.ProducerLaunchReport = order.Report;
        p.ProducerLaunchIssue = order.Issue;
        if (!p.IsReleased) ParkProducerBuild(p, team);
    }

    private static void ParkProducerBuild(GameProject p, Team team)
    {
        p.F06QAFixesScheduled = false;
        p.Phase = DevPhase.ReadyToRelease;
        if (team?.CurrentProject != p || team.Task != TeamTask.DevelopGame) return;
        team.CurrentProject = null;
        team.Task = TeamTask.None;
    }
}
