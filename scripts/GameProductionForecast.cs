using System;
using System.Collections.Generic;
using System.Linq;

// Calendar projection only. The signed EstimatedMonths * ProjectCalendarCapacity remains work,
// not a release date. Estimates assume prompt decisions and hold today's visible rates constant.
internal static class GameProductionForecast
{
    internal const int MaxMonths = 1200;
    internal static int WholeMonths(float months) => (int)Math.Ceiling(months);
    internal static string Duration(float? months) => months is float value
        ? Loc.TrF("newgame.flow.duration", Math.Max(.1f, value)) : Loc.Tr("newgame.ui.pending");

    // A capped surcharge on work done this month replaces adding interest to the entire
    // signed workload every month. Debt still generates bugs, but cannot make work compound.
    internal static float Progress(float completed, float limit, float capacity, float signedWork, float debtOverhead)
    {
        float work = float.IsFinite(signedWork) && signedWork > 0 ? signedWork : 12f;
        return Math.Min(Math.Max(0, limit - completed), Math.Max(0, capacity) / (work * (1 + debtOverhead)));
    }

    internal readonly record struct Date(int Month, int Day);
}

public partial class GameDevManager
{
    // Preview projects carry a non-persistent ID so existing queries cannot mint a replay ID.
    private const string ForecastProjectId = "";

    internal Team ForecastCrew(GameProject project) => (project == null ? null : ProductionTeam(project)) ?? ForecastCrew(
        GameManager.DefaultTeamWorkKindForProject(project) ?? DefaultTeamWorkKind.NewGame);

    private Team ForecastCrew(string kind) => Services.TeamManager is { } staffing
        ? staffing.PickDefaultTeam(kind, _gm.Automation, CanTakeProject) ?? staffing.Teams.Find(CanTakeProject) : null;

    internal GameProject ScopeForecastProject(float baseMonths, float scale, Team crew, float[] resources, GameGenre genre, GameTheme theme,
        Platform platform, GameEngine engine, string[] components, DesignBlueprint blueprint, GameProject source)
    {
        var rules = ProjectScopeRules.Settings;
        float capacity = ProjectCalendarCapacity(rules, scale, crew);
        if (capacity <= 0) return null;
        var project = new GameProject
        {
            DesktopId = ForecastProjectId, Phase = DevPhase.Planning, Genre = genre, Theme = theme, Platform = platform,
            PostRelease = source == null ? PostReleaseType.None : PostReleaseType.Sequel, Scale = scale, BaseProject = source,
            EstimatedMonths = rules.NominalMonths(baseMonths, scale) * ProjectReleaseRules.Settings.SequelWorkMultiplier(source) / capacity,
            ProjectCalendarCapacity = capacity, Blueprint = ProjectCostDesign(blueprint), EquippedComponents = components?.ToList() ?? [],
            BudgetGraphics = resources[0], BudgetAudio = resources[1], BudgetGameplay = resources[2]
        };
        project.BindEngine(engine ?? _gm.Engines.FirstOrDefault(e => e.AvailableForNewProjects));
        if (UsesLegacyGenreThemeRules(project) && GetLegacyCompat(genre, theme) < .4f) project.EstimatedMonths *= 1.6f;
        ApplyWorkTechnology(project, preview: true);
        if (components is { Length: > 3 }) project.EstimatedMonths *= 1 + ComponentTimePenalty(components.Length);
        if (project.Blueprint is { } design)
            project.EstimatedMonths += design.Quote(platform, components).ExtraMonths;
        return project;
    }

    private GameProject FollowupForecastProject(GameProject source, PostReleaseType type, FollowupTerms terms, FollowupPreview quote)
    {
        var project = new GameProject
        {
            DesktopId = ForecastProjectId, Phase = DevPhase.Planning, PostRelease = type, BaseProject = source,
            Genre = source.Genre, Theme = source.Theme, Platform = type == PostReleaseType.Port ? NextPortPlatform(source) ?? source.Platform : source.Platform,
            Scale = quote.Scale, EstimatedMonths = quote.Months, F06MinimumFollowupMonths = terms == null ? 0 : quote.Months,
            BudgetGraphics = source.BudgetGraphics, BudgetAudio = source.BudgetAudio, BudgetGameplay = source.BudgetGameplay
        };
        project.BindEngine(_gm.Engines.FirstOrDefault(e => e.AvailableForNewProjects));
        if (type == PostReleaseType.Sequel)
        {
            project.ProjectCalendarCapacity = ProjectCalendarCapacity(ProjectScopeRules.Settings, project.Scale, ForecastCrew(project));
            if (project.ProjectCalendarCapacity <= 0) return null;
            project.EstimatedMonths /= project.ProjectCalendarCapacity;
            if (_gm.HasIndustryCampaign)
            {
                var design = ProjectCostDesign(null);
                project.Blueprint = design;
                project.EstimatedMonths += design.Quote(project.Platform).ExtraMonths;
            }
        }
        else if (terms == null && !UsesGameUpdateSlot(type)) ApplyWorkTechnology(project, preview: true);
        return project;
    }

    internal float? ForecastWizardMonths(NewGameDraft draft, Team team, GameEngine engine, Platform platform, WizardProjectPlan plan,
        AdaptationEstimate estimate, IndustryPlatformTarget target)
    {
        if (team == null || plan == null || estimate == null) return null;
        if (plan.TargetIsasBySystem is { } plannedIsas)
        {
            var estimatedIsas = estimate.Targets.Where(row => row.Included).ToDictionary(row => row.SystemId,
                row => row.TargetIsaIds.ToArray(), StringComparer.Ordinal);
            if (!WizardProjectPlan.SameTargetIsas(plannedIsas, estimatedIsas)) return null;
        }
        // TotalMonths already includes the signed ISA work and parallel rewrite schedule.
        float capacity = WizardCalendarCapacity(team, plan.ScalePercent / 100f);
        if (capacity <= 0) return null;
        var project = new GameProject
        {
            DesktopId = ForecastProjectId, Phase = DevPhase.Planning, Genre = draft.Genre, Theme = draft.Theme,
            Platform = platform, Scale = plan.ScalePercent / 100f,
            EstimatedMonths = (float)estimate.TotalMonths, ProjectCalendarCapacity = capacity,
            WizardPlan = _gm.SignBuildLanguages(plan),
            Blueprint = target == null ? ProjectCostDesign(null) : ProjectCostDesign(null)?.ForTarget(target),
            BudgetGraphics = plan.ResourceShares[0], BudgetAudio = plan.ResourceShares[1], BudgetGameplay = plan.ResourceShares[2]
        };
        project.BindEngine(engine);
        return ForecastRemainingMonths(project, team);
    }

    internal float? ForecastRemainingMonths(GameProject project, Team selectedTeam = null)
    {
        var date = ForecastCompletion(project, selectedTeam);
        if (!date.HasValue) return null;
        var now = _gm.ProductionForecastToday;
        return Math.Max(0f, date.Value.Month - now.Month + date.Value.Day / (float)_gm.ProductionForecastMonthDays(date.Value.Month) -
            now.Day / (float)_gm.ProductionForecastMonthDays(now.Month));
    }

    internal int? ForecastCompletionMonth(GameProject project) => ForecastCompletion(project, null)?.Month;

    private GameProductionForecast.Date? ForecastCompletion(GameProject p, Team selectedTeam)
    {
        if (p == null || _gm == null || p.IsCancelledAfterProto) return null;
        var now = _gm.ProductionForecastToday;
        if (p.IsReleased) return now;
        if (p.RecoveryWork is { } recovery) return _gm.ProductionForecastBusinessDay(recovery.DueDay);
        int releaseFrom = p.Playtest?.ReleaseFromMonth ?? 0;
        if (IsReleaseCandidate(p) && p.StagePlan == null)
        {
            if (p.F06QAFixesScheduled) return null; // No fixed completion date for optional QA.
            return releaseFrom > now.Month ? new(releaseFrom, 0) : now;
        }
        if (p.Phase == DevPhase.Idle) return null; // e.g. an external vendor order

        var team = selectedTeam ?? ForecastCrew(p);
        bool full = UsesFullProduction(p);
        bool serial = full && !IsSequelProject(p);
        bool concept = full && (p.Phase is DevPhase.Planning or DevPhase.ConceptPlanning);
        bool marketingStarted = p.MarketingSprintStarted || p.Phase == DevPhase.Marketing;
        bool finalPlan = p.StagePlan?.Target == PlanTarget.FinalDevelopment;
        bool inMarketing = p.Phase == DevPhase.Marketing && !finalPlan;
        bool marketingPlan = p.StagePlan?.Target == PlanTarget.Marketing;
        bool marketingPlanDone = false;
        if (p.Blueprint?.Prototype is { Phase: PrototypePhase.Review } or { RebootAt: > 0, Rebooted: false })
            return null; // The review or known upcoming reboot needs a player choice.
        int month = now.Month, day = now.Day;
        int limitMonth = month + GameProductionForecast.MaxMonths;
        int conceptApproved = p.ConceptApprovedDay;
        int workResumes = _gm.ProductionForecastWorkResumes;
        int crashEnds = month + Math.Max(0, (DebtMgr?.CrashRecoveryMonths ?? 0) - 1);
        float completed = p.DevProgress, spent = p.MonthsSpent;
        float signedWork = _gm.ProductionForecastWork(p);
        float debtOverhead = p.ExistingDesktopId == ForecastProjectId && p.Blueprint?.Engineering != null
            ? GameProject.ProductionDebtOverhead((float)Math.Clamp(p.Blueprint.EngineeringDebt, 0, 100)) : p.NextMonthSlowFromDebt;
        int sprintLength = p.MarketingSprintMonths > 0 ? p.MarketingSprintMonths : (MarketingSprintMinimum + MarketingSprintMaximum) / 2;
        int targetMonth = p.MarketingStartMonth >= 0 ? p.MarketingStartMonth + sprintLength :
            month + Math.Max(1, sprintLength - p.MarketingSprintSpent);
        float firstRate = 0, laterRate = 0;
        if (team != null && !_gm.IndustryTeamOnAuditContract(team))
        {
            CalculateModuleWork(team, p, out float pace, period: StudioPeriod.ForecastMonth);
            firstRate = PrototypeProductionCapacity(p, ProductionCapacity(team, p, 1, 1, crashRecovery: false, period: StudioPeriod.ForecastMonth)) * pace;
            // Vacation/personal leave already charged to this month must not be charged on every future tick.
            float Attendance(Employee member) => WorkingThisMonth(member) && !_gm.IsActiveTalentSupervisor(member) ? 1 : 0;
            CalculateModuleWork(team, p, out pace, Attendance, StudioPeriod.Future);
            laterRate = PrototypeProductionCapacity(p, ProductionCapacity(team, p, 1, 1, crashRecovery: false,
                attendance: Attendance, workShare: 1, period: StudioPeriod.Future)) * pace;
        }

        int stageDays(PlanTarget stage) => ForecastPlanningDays(p, stage, team);
        int monthDays() => _gm.ProductionForecastMonthDays(month);
        void NextMonth() { month++; day = 0; }
        bool Plan(int days)
        {
            while (days > monthDays() - day)
            {
                days -= monthDays() - day;
                NextMonth();
                if (month >= limitMonth) return false;
            }
            day += days;
            return true;
        }
        GameProductionForecast.Date Finish()
        {
            if (day == monthDays()) NextMonth();
            return releaseFrom > month ? new(releaseFrom, 0) : new(month, day);
        }

        if (p.Blueprint?.Prototype is { Phase: PrototypePhase.Redesign } redesign)
        {
            month = Math.Max(month + 1, redesign.ResumeMonth);
            day = 0;
            concept = true;
        }
        if (concept)
        {
            if (!Plan(stageDays(PlanTarget.Concept))) return null;
            conceptApproved = _gm.ProductionForecastMonthStart(month) + day;
        }

        while (month < limitMonth)
        {
            // A rework may leave billed planning completed but reopen work below the gate.
            if (marketingPlan && !marketingPlanDone)
            {
                if (!Plan(stageDays(PlanTarget.Marketing))) return null;
                marketingPlanDone = true;
            }
            if (marketingPlan && completed >= MarketingProgressGate)
            {
                marketingStarted = true;
                inMarketing = serial;
                targetMonth = month + sprintLength;
                marketingPlan = false;
            }
            if (inMarketing)
            {
                if (team == null || _gm.IndustryTeamOnAuditContract(team)) return null;
                // The sprint uses calendar months, including time elapsed on a blocked close.
                int next = Math.Max(month + 1, Math.Max(workResumes + 1, targetMonth));
                spent += Math.Max(0, sprintLength - p.MarketingSprintSpent);
                month = next;
                day = 0;
                inMarketing = false;
                finalPlan = true;
            }
            if (finalPlan)
            {
                if (!Plan(stageDays(PlanTarget.FinalDevelopment))) return null;
                completed = Math.Max(completed, MarketingProgressGate);
                finalPlan = false;
            }
            if (completed >= 1)
                return !full || Plan(stageDays(PlanTarget.Polish)) ? Finish() : null;
            if (team == null || laterRate <= 0 && firstRate <= 0) return null;

            float rate = month == now.Month ? firstRate : laterRate;
            int closeDay = _gm.ProductionForecastMonthStart(month + 1);
            float share = GameManager.ProductionShareAtClose(conceptApproved, closeDay, monthDays());
            bool marketingGate = full && !marketingStarted;
            if (month >= workResumes && month >= crashEnds && share > 0 && rate > 0)
            {
                float cap = ProductionStageLimit(marketingGate, spent + 1, p.F06MinimumFollowupMonths);
                completed += GameProductionForecast.Progress(completed, cap, rate * share, signedWork, debtOverhead);
                spent++;
            }
            NextMonth();
            if (marketingGate && completed >= MarketingProgressGate) marketingPlan = true;
        }
        return null;
    }
}

public partial class GameManager
{
    internal static float ProductionShareAtClose(int approval, int close, int days) => approval <= 0 ? 1f :
        Math.Clamp((close - approval) / (float)days, 0f, 1f);
    internal float GameProductionShare(int approval) => !_closingMonth ? 1f :
        ProductionShareAtClose(approval, SettledBusinessDays, WorkMonthDays);
    internal int ProductionForecastMonthDays(int month) => _calendar.MonthLength(month);
    internal int ProductionForecastMonthStart(int month) => _calendar.Start(month);
    internal int ProductionForecastWorkResumes => HasIndustryCampaign ? Crisis.WorkResumes : 0;
    internal GameProductionForecast.Date ProductionForecastToday => new(GameMonth,
        Math.Clamp(SettledBusinessDays - _calendar.Start(GameMonth), 0, _calendar.MonthLength(GameMonth) - 1));
    internal GameProductionForecast.Date ProductionForecastBusinessDay(int businessDay)
    {
        int month = _calendar.MonthOf(businessDay);
        return new(month, Math.Max(0, businessDay - _calendar.Start(month) - 1));
    }

    // Read the same compiler/engineering quote that FreezeIndustryBuildProfile will apply,
    // without signing a build, mutating the blueprint, fixing bugs, or consuming RNG.
    internal double ProductionForecastTechnologyGrade(string tech) => OwnedSoftwareTechnologyGrade(PlayerTechCompany, tech);

    internal float ProductionForecastWork(GameProject project)
    {
        if (!HasIndustryCampaign || project.ExistingDesktopId == null || !CanSelectIndustryBuild(project)) return project.ProductionWorkMonths;
        var tech = IndustryTech;
        int percent = SliderAssemblyPercent(tech.DraftAssemblyMix?.GetValueOrDefault(project.ExistingDesktopId ?? "", tech.AssemblyPercent) ?? tech.AssemblyPercent);
        if (!tech.CompilerAvailable || RequiresIsaAssemblyMix(project)) percent = 100;
        var settings = tech.PreviewAssembly(percent);
        if (project.Blueprint?.Quote(project.Platform, project.EquippedComponents, settings).Fits == false)
        {
            settings = tech.PreviewAssembly(100);
            if (project.Blueprint?.Quote(project.Platform, project.EquippedComponents, settings).Fits == false)
                return project.ProductionWorkMonths;
        }
        var profile = QuoteIndustryBuild(project, settings, GameMonth);
        double duration = (project.PostRelease == PostReleaseType.Port ? profile.PortLabor : 1) / profile.Speed;
        double fraction = Math.Clamp(1 - project.DevProgress, 0, 1);
        return (float)Math.Max(.25, project.EstimatedMonths * (1 + fraction * (duration - 1))) * project.ProjectCalendarCapacity;
    }
}
