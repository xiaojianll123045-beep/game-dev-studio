using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

public sealed record IndustryStudioAction(int CompanyId, string Company, int EffectiveMonth, AIStrategy Strategy,
    IndustryStudioTitlePlan Title)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string ResearchTechId { get; init; }
}

public sealed record IndustryStudioTitlePlan(string Name, int Duration, GameGenre Genre, GameTheme Theme,
    float Score, int ModuleMask, IndustryInfluenceWork Origin, IndustryInfluenceWork Source, int ModuleId,
    IndustryStudioDistribution Distribution, int EngineSlot, EngineBizModel? EngineModel, float EngineFee, float EngineRoyalty)
{
    public bool UsesExistingEngineLicense { get; init; }
    public int EngineGeneration { get; init; }
}

public partial class IndustryCampaignData
{
    public List<IndustryStudioAction> StudioActions { get; set; } = new();
}

public partial class GameManager
{
    internal List<IndustryStudioAction> PendingIndustryStudioActions => Industry.StudioActions;

    internal void DrawIndustryStudioDecisionProgress(int companyId, int current, int total)
    {
        if (!MonthDetailDue(current, total)) return;
        var registration = DynamicMarket?.Enterprise?.Units?.RegisteredCountries.GetValueOrDefault(companyId);
        if (registration?.Economy is { } economyId && EconomyData.ByCode.TryGetValue(economyId, out var economy) &&
            Loc.HasKey("month.progress.economy"))
            DrawMonthDetail("month.progress.economy", AtlasTime.Name(economy, CalendarYearAt(GameMonth), MonthInYear), current, total);
        else
            DrawMonthDetail("ui.company_progress", current, total);
    }

    internal bool CanPlanIndustryStudioActions(AIStudio studio)
    {
        if (studio.IsAcquired) return false;
        if (!VenturePlanningDue(studio, PopulationCompany(studio.Name), GameMonth) && !EcoGameStartupFirstProposal(studio)) return false;
        if (KernelPhase == IndustryKernelPhase.Rivals && _rivalDecisionStudios.TryGetValue(studio.Name, out var closed) &&
            ReferenceEquals(studio, closed.Studio)) return closed.Eligible && !closed.Controlled && !closed.InCourt;
        return !ControlsCorporateStudio(studio) && !CourtFrozen(studio.Name) && IndustryDecisionRosterIncludes(studio.Name);
    }

    internal AIStrategy? IndustryStudioStrategicDirection(AIStudio studio, int id, int month) =>
        id % 3 == month % 3 && FindRivalFirm(studio.Name) is {} firm && IndependentRival(firm) ? RivalStrategy(RivalSpecies(firm)) : null;

    internal string OrdinaryTitleEligibility(AIStudio studio, int id, int month)
    {
        if (!PopulationPublishesGames(studio.Name) || ControlsCorporateStudio(studio)) return "no_publishing_department";
        if (EcoReserveDeliveryTeam(studio)) return "staff_committed";
        if (studio.FoundedMonth > month || CompetitorGameStaff(studio) <= 0) return "no_team";
        if (EcoGameStartupProtected(studio))
            return EcoGameStartupFirstProposal(studio)
                ? FundedGameStartupGate(studio, month + 1, RivalGameLabor(studio, 1).Capacity, 1, out _, out _, out _)
                : "staff_committed";
        int minimum = FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty).MinProductionMonths;
        if (studio.Releases.Count == 0 && !_competitor.UpcomingReleases.Any(row => row.studio == studio)) {
            double capacity = RivalGameLabor(studio, 1).Capacity;
            if (capacity <= 0) return "no_effective_labor";
            minimum = CompetitorAI.B10MinimumTitleDuration(CompetitorAI.EcoStarterConcept("", minimum), null, CalendarYearAt(month + 1), capacity);
        }
        return CanFundCompetitorTitle(studio, minimum, out _)
            ? null : "initial_runway_or_staff_committed";
    }

    internal string OrdinaryTitleLaunchGate(AIStudio studio, IndustryStudioPlatform model, EngineExport desktop,
        int month, int duration, out double content, double engineFee = 0)
    {
        content = 0;
        var target = model == null ? null : StudioSalesTarget(model);
        double tools = engineFee;
        if (target != null) {
            var sdk = B02BestStudioSdkQuote(studio, CurrentModelSdkTarget(target));
            if (!sdk.HasAccess) tools += (double)sdk.Due;
        }
        if (studio.FoundedMonth > month || !CanFundCompetitorTitle(studio, duration, out content, tools)) return "runway_or_staff_committed";
        if (model != null && target == null) return "no_platform";
        if (model == null && desktop == null) return "no_desktop_toolchain";
        var form = target?.Platform ?? Platform.PC;
        var project = new GameProject { Platform = form, B02RequiresExplicitSystems = target == null };
        if (target?.SystemId == BallySystemId)
            project.WizardPlan = new() { SystemIds = [BallySystemId], LanguageId = model.LanguageId };
        else if (target == null)
            project.WizardPlan = RivalDesktopWizardPlan(desktop);
        string owner = GameRegionRivalOwner(studio.Name);
        return RegionalMarket.Regions.Any(region => GameRegionAccess(owner, region, month) &&
            GameDeviceCohorts(region, form, month).Any(cohort => cohort.Units > 0 && GameRunsInCohort(project, target, form, cohort, month)))
            ? null : "no_reachable_cohort";
    }

    // Evaluate actual desktop cohorts before buying tools. No kit, language, OS licence,
    // or audience entitlement is granted by this fallback.
    internal EngineExport PrepareOrdinaryDesktopToolchain(AIStudio studio, int month, int duration, double content, out bool training)
    {
        training = false;
        string company = RivalTechCompany(studio.Name), owner = GameRegionRivalOwner(studio.Name);
        var market = new RivalResearchInstalledMarket(this, month);
        var regions = RegionalMarket.Regions.Where(region => GameRegionAccess(owner, region, month)).ToArray();
        var preview = new WizardTechnology(this, company, previewDeployment: true).BuildSoftwareTargetReader(null);
        var live = new WizardTechnology(this, company, previewDeployment: false).BuildSoftwareTargetReader(null);
        var bases = market.DesktopRoutes(regions).OrderByDescending(row => row.Units)
            .ThenBy(row => row.Route.SystemId, StringComparer.Ordinal).ThenByDescending(row => row.Route.MajorVersion)
            .Take(RivalTechnologyTargetLimit)
            .Select(row => (row.Route, Audience: row.Units * PlatformNetworkDeveloperMultiplier(row.Route.SystemId, company),
                Quote: B02BestStudioSdkQuote(studio, SystemSdkTarget(row.Route.SystemId, row.Route.MajorVersion))))
            .Where(candidate => candidate.Audience > 0 && (candidate.Quote.HasAccess || candidate.Quote.CanBuy))
            .OrderByDescending(candidate => Math.Log(1 + candidate.Audience) -
                Math.Log(1 + candidate.Quote.Due / FixF01SdkBalance.Settings.AiPlatformFeeScale))
            .ThenBy(candidate => candidate.Route.SystemId, StringComparer.Ordinal).ThenBy(candidate => candidate.Route.MajorVersion);
        var languages = market.TechnologyLanguages.Take(RivalTechnologyLanguageLimit).Append("ASM").Distinct(StringComparer.Ordinal).ToArray();
        string train = null;
        decimal funds = Math.Min(RivalResearchAvailableCash(studio),
            (decimal)Math.Max(0, CompetitorCashAfterOperations(FindRivalFirm(studio.Name), studio, duration) - content));
        foreach (var candidate in bases) {
            var route = candidate.Route;
            string system = route.SystemId;
            int major = route.MajorVersion;
            if (OsProjects.FindProduct(system) is { } product &&
                !B06OsLicenseAllowed(product, product.FindVersion(major), company, month, null)) continue;
            foreach (var language in languages) {
                if (ProjectAdaptationRules.Classify(language, null, live(language, route)).CanSelect)
                    return RivalDesktopExport(company, route, language);
                if (!ProjectAdaptationRules.Classify(language, null, preview(language, route)).CanSelect) continue;
                var quote = candidate.Quote;
                if (!quote.HasAccess && (!quote.CanBuy || quote.Due > funds)) continue;
                if (F11LanguageEntitled(company, language)) {
                    if (!quote.HasAccess && TryBuyPlatformSdk(quote, studio) &&
                        ProjectAdaptationRules.Classify(language, null, live(language, route)).CanSelect)
                        return RivalDesktopExport(company, route, language);
                } else if (!TechAvailability.HasLanguageTraining(company, month) && train == null) {
                    var proposal = F11PreviewDeployment(company, language);
                    if (proposal.Allowed && proposal.Cost + quote.Due <= funds) train = language;
                }
            }
        }
        training = TechAvailability.HasLanguageTraining(company, month) || train != null && F11Deploy(company, train);
        return null;
    }

    internal bool CanApplyIndustryStudioAction(AIStudio studio, int id) => studio.IsOperating && !studio.IsAcquired &&
        !ControlsCorporateStudio(studio) && !CourtFrozen(studio.Name) &&
        Industry.CompanyRegister.Find(IndustryReplay.StudioKey(studio.Name)) == id;

    private static void ExpireStudioDecisions(IndustryCampaignData state, int month, bool beforeStudioExecution = false)
    {
        int closedThrough = beforeStudioExecution ? month - 1 : month;
        state.StudioActions.RemoveAll(action => action.EffectiveMonth <= closedThrough);
        if (state.StudioSecuritiesOrders is {} securities && securities.SignedMonth < month)
            state.StudioSecuritiesOrders = null;
    }

    private static void ValidateIndustryStudioActions(IndustryCampaignData state)
    {
        int previous = 0;
        if (state.StudioActions == null) throw new JsonException("Missing studio action queue");
        foreach (var action in state.StudioActions) {
            if (action == null || action.CompanyId <= previous || string.IsNullOrEmpty(action.Company) ||
                action.EffectiveMonth <= 0 || action.EffectiveMonth > (long)state.LastMonth + 1 || !Enum.IsDefined(action.Strategy))
                throw new JsonException("Invalid studio action");
            if (action.ResearchTechId != null && string.IsNullOrWhiteSpace(action.ResearchTechId))
                throw new JsonException("Invalid studio research order");
            previous = action.CompanyId;
            if (action.Title is {} plan && (string.IsNullOrWhiteSpace(plan.Name) || plan.Duration is < 2 or > 24 ||
                !Enum.IsDefined(plan.Genre) || !Enum.IsDefined(plan.Theme) || !float.IsFinite(plan.Score) || plan.Score is < 0 or > 95 ||
                (plan.Origin == null) != (plan.Source == null) || plan.EngineSlot < -1 ||
                (plan.EngineSlot < 0) != (plan.EngineModel == null) || plan.UsesExistingEngineLicense && plan.EngineSlot < 0 ||
                plan.EngineModel is {} model && !Enum.IsDefined(model) || !float.IsFinite(plan.EngineFee) || plan.EngineFee < 0 ||
                !float.IsFinite(plan.EngineRoyalty) || plan.EngineRoyalty is < 0 or > 1))
                throw new JsonException("Invalid studio title plan");
        }
    }
}

public partial class CompetitorAI
{
    private readonly List<(int Id, AIStudio Studio)> _industryStudioSources = new();
    private readonly List<StudioDecisionRow> _industryStudioRows = new();
    private readonly List<(int Row, StudioTitleCandidate Facts)> _industryStudioCandidates = new();
    private readonly StudioTitleInputs _industryTitleInputs = new();

    private readonly record struct StudioDecisionRow(int Id, string Name, AIStrategy OriginalStrategy, AIStrategy Strategy, string ResearchTechId);

    internal void PlanIndustryStudioActions(int month)
    {
        var actions = _gm.PendingIndustryStudioActions;
        int? controlledCompany = _gm.CloseInvalidCommandControl();
#if DEBUG
        if (RivalGameDecisionTraceEnabled)
            TraceRivalGameRoster(month, actions.Count != 0,
                Studios.Where(s => s.IsOperating).Select(s => (_gm.ReadRivalGameRosterId(s.Name), s.Name)));
#endif
        if (actions.Count != 0) {
            TraceRivalGame("plan_queue_busy");
            FlushRivalGameTrace(month);
            return;
        }
        var sources = _industryStudioSources;
        var rows = _industryStudioRows;
        var candidates = _industryStudioCandidates;
        var fundedProposals = new HashSet<int>();
        StudioTitleInputs titleInputs = null;
        try {
            int previousId = 0;
            bool ordered = true;
            foreach (var studio in Studios) {
                if (!studio.IsOperating) continue;
                int id = _gm.CompetitorCompanyId(studio.Name);
                if (id <= 0 || !_gm.CanPlanIndustryStudioActions(studio)) {
                    TraceRivalGame("no_decision_authority");
#if DEBUG
                    TraceRivalGameDecision(month, id, studio.Name, "no_decision_authority");
#endif
                    continue;
                }
#if DEBUG
                TraceRivalGameDecision(month, id, studio.Name, "decision_authority");
#endif
                ordered &= id > previousId;
                sources.Add((id, studio));
                previousId = id;
            }
            if (!ordered) sources.Sort(static (a, b) => a.Id.CompareTo(b.Id));
            ulong seed = IndustrySeed;
            using var random = new RandomNumberGenerator { Seed = seed ^ 0xa982f31e15b2d15dUL ^ (uint)month };
            GameManager.StudioResearchChoices researchChoices = null;
            foreach (var (id, studio) in sources) {
                var original = studio.Strategy;
                var direction = _gm.IndustryStudioStrategicDirection(studio, id, month);
                var strategy = direction ?? (original != AIStrategy.Balanced ? original : random.RandiRange(0, 100) switch {
                    < 25 => AIStrategy.Aggressive, < 50 => AIStrategy.Copycat, < 75 => AIStrategy.NicheHunter, _ => AIStrategy.Balanced
                });
                // Keep the shared decision stream aligned. The operator owns only the strategic posture.
                if (id == controlledCompany) strategy = original;
                rows.Add(new(id, studio.Name, original, strategy, _gm.ChooseStudioResearch(studio, id, strategy, month, ref researchChoices)));
            }

            var difficulty = FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty);
            // Independent businesses evaluate concepts independently; a global roll must not synchronize the whole industry.
            for (int i = 0; i < sources.Count; i++) {
                var (id, studio) = sources[i];
                _gm.DrawIndustryStudioDecisionProgress(id, i + 1, sources.Count);
                var gate = _gm.OrdinaryTitleEligibility(studio, id, month);
#if DEBUG
                if (RivalGameDecisionTraceEnabled)
                    TraceRivalGameDecision(month, id, studio.Name, gate ?? "eligible",
                        new { studio.FoundedMonth, releases = studio.Releases.Count, slot = id % 3, currentSlot = month % 3,
                            vendorBookings = _gm.F17VendorBookings(studio.Name), studio.EmployeeCount, studio.Money });
#endif
                if (gate != null) { TraceRivalGame(gate); continue; }
                TraceRivalGame("eligible");
                if (_gm.EcoGameStartupFirstProposal(studio)) {
                    if (titleInputs == null) {
                        titleInputs = _industryTitleInputs;
                        FreezeIndustryStudioTitleInputs(titleInputs, month);
                    }
                    fundedProposals.Add(i);
                    continue;
                }
                if (CompetitorBoardPolicy.Draw(seed, month, id, 19, 0) * (100d * difficulty.TitleRollMonths) >= difficulty.TitleChance) {
#if DEBUG
                    TraceRivalGameDecision(month, id, studio.Name, "proposal_roll_rejected");
#endif
                    continue;
                }
#if DEBUG
                TraceRivalGameDecision(month, id, studio.Name, "proposal_roll_passed");
#endif
                TraceRivalGame("proposal");
                if (titleInputs == null) {
                    titleInputs = _industryTitleInputs;
                    FreezeIndustryStudioTitleInputs(titleInputs, month);
                }
                candidates.Add((i, FreezeIndustryStudioCandidate(studio, rows[i].Strategy, titleInputs, month)));
            }

            // Finish capturing decision facts before the first mod callback.
            sources.Clear();
            int nextCandidate = 0;
            for (int i = 0; i < rows.Count; i++) {
                var row = rows[i];
                IndustryStudioTitlePlan title = null;
                if (fundedProposals.Contains(i) && _gm.EraGenre(GameGenre.ACT) &&
                    GameInitialUnlocks.IsThemeUnlocked(GameTheme.Modern, _gm.WorldTechnology)) {
                    string name = GameTitles.Unique(GameTheme.Modern, titleInputs.ReservedTitles, new Random((int)random.Randi()), titleInputs.TitleLanguage);
                    title = EcoStarterConcept(name, difficulty.MinProductionMonths);
                    TraceRivalGame("proposal");
                } else if (nextCandidate < candidates.Count && candidates[nextCandidate].Row == i) {
                    var frozen = candidates[nextCandidate++].Facts;
                    title = PlanIndustryStudioTitle(row, frozen, month, seed, random, titleInputs, difficulty);
                }
                if (title != null || row.Strategy != row.OriginalStrategy || row.ResearchTechId != null)
                    actions.Add(new(row.Id, row.Name, month + 1, row.Strategy, title) { ResearchTechId = row.ResearchTechId });
            }
        } finally {
            sources.Clear();
            rows.Clear();
            candidates.Clear();
            titleInputs?.Clear();
        }
        FlushRivalGameTrace(month);
    }

    private static IndustryStudioTitlePlan PlanIndustryStudioTitle(StudioDecisionRow row, in StudioTitleCandidate studio,
        int month, ulong seed, RandomNumberGenerator random, StudioTitleInputs inputs, FixF23Difficulty difficulty)
    {
        if (!inputs.Eligibility.CanSelectConcept) return null;
        var game = new AIStudio.AIGameRelease();
        var strategy = row.Strategy;
        int duration = random.RandiRange(difficulty.MinProductionMonths, difficulty.MaxProductionMonths);
        if (!inputs.Eligibility.TrySelectConcept(random, strategy, inputs.PlayerGenre, inputs.NicheCounts,
            ref game, ref duration, out var drawnGenre, difficulty)) return null;
        if (studio.IndustryId is {} studioId) {
            IReadOnlyList<int> ownDesigns = inputs.OwnDesignPositions.TryGetValue(studioId, out var positions) ? positions : Array.Empty<int>();
            game.InfluenceCredit = inputs.Eligibility.SelectModules(studioId, strategy, random,
                inputs.PlayerDesigns, inputs.RivalDesigns, ref game, inputs.PromotedMarkets, drawnGenre, ownDesigns);
            if (game.InfluenceCredit is {} influence)
                duration = (game.ModuleMask & ~influence.Source.ModuleMask) != 0 ? duration + 1 : Math.Max(2, duration - 1);
        }
        var titleRandom = new Random((int)random.Randi());
        game.Name = SelectStudioCourtSequel(inputs.CourtRights, row.Id, game.Genre, game.Theme, month);
        if (game.Name == null || !inputs.ReservedTitles.Add(game.Name))
            game.Name = GameTitles.Unique(game.Theme, inputs.ReservedTitles, titleRandom, inputs.TitleLanguage);
        if (GameplayInterceptors.Listening("rival.game_duration")) {
            int original = duration;
            var args = new Godot.Collections.Dictionary {
                ["studio"] = row.Name ?? "", ["name"] = game.Name ?? "", ["genre"] = game.Genre.ToString(),
                ["theme"] = game.Theme.ToString(), ["month"] = inputs.HookMonth, ["strategy"] = row.OriginalStrategy.ToString(),
                ["cash"] = studio.Cash, ["score"] = game.Score, ["sales"] = game.Sales
            };
            duration = (int)GameplayInterceptors.Number("rival.game_duration", args, () => original, 2, 24);
        }
        var distribution = GameManager.SelectIndustryStudioDistribution(row.Name, studio.Fans, studio.PlatformPreference, studio.PlatformOffers);
        // Historical native builds use the verified language route directly.
        var engine = distribution?.Model?.SystemId != null
            ? (Slot: -1, Model: (EngineBizModel?)null, Fee: 0f, Royalty: 0f, Generation: 0, Bonus: 0f)
            : SelectIndustryStudioEngine(studio, inputs, row.Id, month, seed);
        var credit = game.InfluenceCredit;
        return new(game.Name, duration, game.Genre, game.Theme, engine.Bonus, game.ModuleMask,
            credit?.Origin, credit?.Source, credit?.ModuleId ?? 0, distribution,
            engine.Slot, engine.Model, engine.Fee, engine.Royalty) {
                UsesExistingEngineLicense = engine.Slot >= 0 && studio.License != null, EngineGeneration = engine.Generation
            };
    }

    // Planning estimates, not historical cost or staffing observations. A small standalone
    // title uses a few effective member-months; later genres/features require more content
    // and testing. Concurrent projects reduce labor available, never shrink contracted work.
    internal static IndustryStudioTitlePlan EcoStarterConcept(string name, int minimum) =>
        new(name, minimum, GameGenre.ACT, GameTheme.Modern, 0, 0, null, null, 0, null, -1, null, 0, 0);

    private static double OrdinaryTitleWork(IndustryStudioTitlePlan plan, IndustryStudioPlatform model, int year)
    {
        double core = year < 1985 ? 1 : year < 1995 ? 1.75 : year < 2005 ? 2.5 : 3.25;
        double genre = plan.Genre is GameGenre.RPG or GameGenre.SIM or GameGenre.RTS ? .5 :
            plan.Genre is GameGenre.MMO or GameGenre.MOBA ? 1.5 : 0;
        double modules = .2 * System.Numerics.BitOperations.PopCount((uint)plan.ModuleMask);
        return plan.Duration * (core + genre + modules) + 2 * GameManager.F05StudioEngineering(model);
    }

    private static int OrdinaryTitleDuration(IndustryStudioTitlePlan plan, IndustryStudioPlatform model,
        double capacity, double work, double qualityShare) => Math.Max(
            plan.Duration + GameManager.F05StudioEngineering(model),
            (int)Math.Min(int.MaxValue, Math.Ceiling(work / (capacity * (1 - qualityShare)))));

    private void ApplyIndustryStudioActions(int month)
    {
        var actions = _gm.PendingIndustryStudioActions;
        GameManager.StudioPlatformOffer[] platformOffers = null;
        var planDesktop = _gm.B02RivalDesktopPlanner();
        int? controlledCompany = _gm.CloseInvalidCommandControl();
        foreach (var action in actions) {
            if (action.EffectiveMonth != month || Studios.Find(s => s.Name == action.Company) is not {} studio ||
                !_gm.CanApplyIndustryStudioAction(studio, action.CompanyId))
                continue;
            if (action.CompanyId != controlledCompany) studio.Strategy = action.Strategy;
            bool fundedStartup = _gm.EcoGameStartupProtected(studio);
            if (!fundedStartup && action.ResearchTechId != null) _gm.SettleStudioResearch(studio, action, month);
            if (action.Title is not {} p || !_gm.PopulationPublishesGames(studio.Name)) continue;
            bool starterAvailable = _gm.EraGenre(GameGenre.ACT) && GameInitialUnlocks.IsThemeUnlocked(GameTheme.Modern, _gm.WorldTechnology);
            if (fundedStartup ? !starterAvailable : !_gm.EraGenre(p.Genre) || !GameInitialUnlocks.IsThemeUnlocked(p.Theme, _gm.WorldTechnology)) continue;
            var distribution = p.Distribution;
            if (distribution?.Model is { } platform && !_gm.F05StudioCanSign(studio, platform, month,
                platformOffers ??= _gm.FreezeStudioPlatformOffers(month))) distribution = null;
            var desktop = distribution?.Model == null && !fundedStartup ? planDesktop(studio, p.EngineSlot) : null;
            int concurrent = UpcomingReleases.Count(item => item.studio == studio);
            var labor = _gm.RivalGameLabor(studio, concurrent + 1);
            if (labor.Capacity <= 0) {
                TraceRivalGame("no_effective_labor");
#if DEBUG
                if (RivalGameDecisionTraceEnabled)
                    TraceRivalGameDecision(month, action.CompanyId, studio.Name, "no_effective_labor", new { concurrent, labor.Capacity });
#endif
                continue;
            }
            double qualityShare = FixF23DecisionRules.Current.QualityWorkShare;
            double work = OrdinaryTitleWork(p, distribution?.Model, _gm.CalendarYearAt(month));
            work += _gm.RivalDesktopPortWork(studio, desktop, work, p.EngineSlot);
            int duration = OrdinaryTitleDuration(p, distribution?.Model, labor.Capacity, work, qualityShare);
            double engineFee = p.EngineSlot >= 0 && !p.UsesExistingEngineLicense ? p.EngineFee : 0;
            string block = _gm.OrdinaryTitleLaunchGate(studio, distribution?.Model, desktop, month, duration, out double content, engineFee);
            if (block != null && distribution?.Model != null) {
                distribution = null;
                desktop = planDesktop(studio, p.EngineSlot);
                work = OrdinaryTitleWork(p, null, _gm.CalendarYearAt(month));
                work += _gm.RivalDesktopPortWork(studio, desktop, work, p.EngineSlot);
                duration = OrdinaryTitleDuration(p, null, labor.Capacity, work, qualityShare);
                block = _gm.OrdinaryTitleLaunchGate(studio, null, desktop, month, duration, out content, engineFee);
            }
            if (block == "runway_or_staff_committed" && desktop?.RivalAdditionalBuilds is { Length: > 0 }) {
                desktop = desktop with { RivalAdditionalBuilds = null };
                work = OrdinaryTitleWork(p, null, _gm.CalendarYearAt(month));
                duration = OrdinaryTitleDuration(p, null, labor.Capacity, work, qualityShare);
                block = _gm.OrdinaryTitleLaunchGate(studio, null, desktop, month, duration, out content, engineFee);
            }
            if (starterAvailable && block == "runway_or_staff_committed" && concurrent == 0 && studio.Releases.Count == 0 &&
                !GameplayInterceptors.Listening("rival.game_duration")) {
                // A smaller first concept still needs its own tools, market access and full production work.
                int minimum = FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty).MinProductionMonths;
                var starter = EcoStarterConcept(p.Name, minimum);
                int reduced = B10MinimumTitleDuration(starter, null, _gm.CalendarYearAt(month), labor.Capacity);
                if (reduced < duration || engineFee > 0) {
                    p = starter;
                    desktop = _gm.B02RivalDesktopBuild(studio, -1);
                    work = OrdinaryTitleWork(p, null, _gm.CalendarYearAt(month));
                    duration = reduced;
                    block = _gm.OrdinaryTitleLaunchGate(studio, null, desktop, month, duration, out content);
                }
            }
            if (p.EngineSlot < 0 && (block is "no_desktop_toolchain" or "no_reachable_cohort")) {
                if (!fundedStartup) {
                    desktop = _gm.PrepareOrdinaryDesktopToolchain(studio, month, duration, content, out bool training);
                    if (training) TraceRivalGame("desktop_training_or_wait");
                    block = _gm.OrdinaryTitleLaunchGate(studio, null, desktop, month, duration, out content);
                }
            }
            PlatformSdkQuote startupSdk = null;
            if (fundedStartup) {
                if (concurrent != 0 || !_gm.EcoGameStartupFirstProposal(studio)) continue;
                p = EcoStarterConcept(p.Name, FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty).MinProductionMonths);
                distribution = null;
                work = OrdinaryTitleWork(p, null, _gm.CalendarYearAt(month));
                duration = OrdinaryTitleDuration(p, null, labor.Capacity, work, qualityShare);
                block = _gm.FundedGameStartupGate(studio, month, labor.Capacity, 0, out desktop, out startupSdk, out content);
            }
#if DEBUG
            if (RivalGameDecisionTraceEnabled)
                TraceRivalGameDecision(month, action.CompanyId, studio.Name, block ?? "launch_gate_pass",
                    new { duration, concurrent, labor.Capacity, platform = distribution?.Model?.Maker });
#endif
            if (block != null) { TraceRivalGame(block); continue; }
            if (fundedStartup && !_gm.BuyFundedGameTools(studio, startupSdk)) {
                TraceRivalGame("startup_sdk_requote_failed");
                continue;
            }
            var license = studio.License;
            bool licensed = p.EngineSlot < 0 || license != null && license.EngineSlot == p.EngineSlot &&
                license.Model == p.EngineModel && license.Fee == p.EngineFee && license.Royalty == p.EngineRoyalty &&
                (p.EngineGeneration == 0 || p.EngineGeneration == license.Generation);
            // An expired offer cannot silently be replaced by a newly priced contract.
            if (!licensed) {
                if (p.UsesExistingEngineLicense || license != null || p.EngineSlot >= _gm.Engines.Count) {
                    TraceRivalGame("engine_contract_unavailable");
#if DEBUG
                    if (RivalGameDecisionTraceEnabled)
                        TraceRivalGameDecision(month, action.CompanyId, studio.Name, "engine_contract_unavailable",
                            new { reason = "license_or_slot_changed", p.EngineSlot, p.EngineGeneration, p.UsesExistingEngineLicense,
                                currentSlot = license?.EngineSlot, currentGeneration = license?.Generation, slots = _gm.Engines.Count });
#endif
                    continue;
                }
                var engine = _gm.Engines[p.EngineSlot];
                var model = engine.OfferedLicenseModel;
                float fee = engine.LicenseFee(1);
                float royalty = model == EngineBizModel.Royalty ? Math.Clamp(engine.RoyaltyRate, 0, 1) : 0;
                bool offerChanged = model != p.EngineModel || fee != p.EngineFee || royalty != p.EngineRoyalty ||
                    p.EngineGeneration != 0 && engine.OfferedGeneration != p.EngineGeneration;
                if (offerChanged || !SignEngineLicense(studio, p.EngineSlot, month)) {
                    TraceRivalGame("engine_contract_unavailable");
#if DEBUG
                    if (RivalGameDecisionTraceEnabled)
                        TraceRivalGameDecision(month, action.CompanyId, studio.Name, "engine_contract_unavailable",
                            new { reason = offerChanged ? "offer_changed" : "signature_rejected", p.EngineSlot, p.EngineGeneration,
                                p.EngineModel, p.EngineFee, p.EngineRoyalty, offeredModel = model, offeredFee = fee, offeredRoyalty = royalty });
#endif
                    continue;
                }
            }
            if (distribution?.Model != null) {
                distribution = _gm.SignStudioPlatformSdk(studio, distribution);
                if (distribution?.Model == null) { TraceRivalGame("platform_sdk_contract_failed"); continue; }
            }
            var toolchain = distribution?.Model == null && desktop?.ImplementationLanguageId is { } implementation
                ? new EngineTechnicalRelease(implementation, new() { desktop }) : null;
            decimal headroom = _gm.F07TitleHeadroom(studio, content, duration);
            var external = !fundedStartup && p.EngineSlot < 0 && desktop?.RivalAdditionalBuilds == null
                ? _gm.SignExternalRivalGameEngine(studio, toolchain, duration, headroom) : null;
            if (p.EngineSlot >= 0) _gm.RecordEngineVendorSwitch(studio, p.EngineSlot);
            var middleware = fundedStartup || toolchain == null ? null : _gm.QuoteRivalMiddleware(studio,
                content + studio.MonthlyStaffCost * duration, (p.ModuleMask & DesignBlueprint.OnlineCoop) != 0, toolchain.Exports[0].SystemId,
                headroom);
            if (middleware != null && !_gm.TryBuyRivalMiddleware(studio, middleware)) middleware = null;
            if (middleware != null) content *= 1 - middleware.WorkReduction;
            var game = new AIStudio.AIGameRelease {
                Name = p.Name, Genre = p.Genre, Theme = p.Theme, WorkSerial = ReserveWorkSerial(studio), ProductionCost = 0,
                ModuleMask = p.ModuleMask, InfluenceCredit = p.Source == null ? null : new(p.Origin, p.Source, p.ModuleId),
                ReleaseMonth = month + duration - 1, EngineSlot = p.EngineSlot, RoyaltyRate = p.EngineRoyalty,
                Distribution = distribution, B02DesktopBuild = desktop, Score = p.Score + (external == null ? 0 : FixF07Economy.Rules.ExternalGameQualityBonus),
                ExternalEngine = external, SignedEngineGeneration = p.EngineGeneration, MiddlewareId = middleware?.Id,
                Production = new(work, LastMonth: month)
            };
            _gm.PayCompetitorTitle(studio, ref game, content);
            if (game.Distribution?.Model?.SystemId != null) game.B02DesktopBuild = null;
            if (!fundedStartup) _gm.SignRivalSoftwareImplementation(studio, ref game);
            game.F04Launch = fundedStartup ? new(month, game.ReleaseMonth, 0, FixF04GamePromotion.Audience(game.Genre), null) :
                _gm.FinanceAnnouncedGame(studio, game, month);
            // Queue ETA is bounded by the legacy save representation; RequiredWork retains the full project.
            UpcomingReleases.Add((studio, game, Math.Min(duration, 24 + F05PlatformEconomics.MaximumEngineeringMonths)));
            TraceRivalGame("started");
#if DEBUG
            if (RivalGameDecisionTraceEnabled)
                TraceRivalGameDecision(month, action.CompanyId, studio.Name, "started",
                    new { game.WorkSerial, game.ReleaseMonth, duration, game.ProductionCost, platform = distribution?.Model?.Maker });
#endif
            PushNews("🎮", Loc.TrF("news.announce_title", studio.Name),
                Loc.TrF("news.announce_detail", game.Name, game.Genre.Name(), game.Theme.Name(), NewsDate(game.ReleaseMonth, _gm.CampaignStartYear)) +
                (game.Distribution?.Model == null ? "" : "\n" + _gm.StudioPlatformSummary(game.Distribution)),
                studio.Strategy == AIStrategy.Aggressive ? new Color(1f, 0.4f, 0.3f) :
                studio.Strategy == AIStrategy.Copycat ? new Color(0.9f, 0.4f, 0.2f) : new Color(0.4f, 0.7f, 1f));
        }
        actions.RemoveAll(action => action.EffectiveMonth <= month);
    }
}
