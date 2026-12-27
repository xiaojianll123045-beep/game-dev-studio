#if DEBUG
using System;
using System.Globalization;
using System.Linq;

// This policy only queries the player's own workspace and the same quotes/commands
// used by the contract board and new-game wizard. Do not pass observation data here.
internal static class IndustryLongrunOperator
{
    internal const string Id = "operator-v1";
    internal const string NextId = "operator-v2";
    private const float ContractFirstCash = 550000;
    // Ordinary cash already on hand; this is a policy threshold, not a grant.
    private const float GameReserve = 250000;

    private sealed record RegionQuote(string Region, bool Open, long Monthly, double Installed);
    private sealed record ToolchainQuote(string Language, string Engine, string System, string Sdk, long? SdkDue,
        string Block, string UpfrontText, string TotalText, decimal? Upfront, decimal? Total, double Installed, RegionQuote[] Regions);

    private static decimal? DisplayedMoney(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.StartsWith("¥", StringComparison.Ordinal) ||
            !decimal.TryParse(text[1..], NumberStyles.AllowThousands, U01Numbers.Culture, out decimal amount) || amount < 0 ||
            string.Format(U01Numbers.Culture, Loc.Tr("ui.money"), amount) != text) return null;
        return amount;
    }

    private static bool Eligible(ToolchainQuote q, float cash) => q.Block == null && q.Installed > 0 &&
        q.Sdk is "held" or "exempt" && q.Upfront.HasValue && q.Total.HasValue &&
        Math.Max(q.Upfront.Value, q.Total.Value) <= (decimal)cash - (decimal)GameReserve;

    private static ToolchainQuote[] PublicToolchains(GameManager game, NewGameWorkflow wizard, NewGameDraft draft)
    {
        var tech = new WizardTechnology(game);
        var channels = RegionalMarket.Regions.Select(r => game.FixF02PreviewGameChannel(r, true)).ToArray();
        var quotes = new System.Collections.Generic.List<ToolchainQuote>();
        foreach (var language in wizard.Languages(draft).Where(l => l.Reason == null).OrderBy(l => l.Id, StringComparer.Ordinal).ToArray()) {
            draft.LanguageId = language.Id;
            draft.EngineId = null;
            var engines = wizard.Engines(draft).Where(e => e.Reason == null).Select(e => e.Id).Append(null)
                .Distinct(StringComparer.Ordinal).OrderBy(e => e, StringComparer.Ordinal).ToArray();
            foreach (var engine in engines) {
                draft.EngineId = engine;
                foreach (var system in wizard.Systems(draft).OrderBy(s => s.Target.SystemId, StringComparer.Ordinal).ToArray()) {
                    string id = system.Target.SystemId;
                    if (string.IsNullOrEmpty(id)) continue;
                    draft.SystemIds.Add(id);
                    try {
                        var target = game.WizardSdkTargets([id]).SingleOrDefault();
                        var sdk = target == null ? null : game.PreviewPlatformSdk(GameManager.PlayerTechCompany, target);
                        string status = sdk?.HasAccess == true ? "held" : sdk?.Terms != null ? "quoted" :
                            target == null && !id.StartsWith("isa-model/", StringComparison.Ordinal) &&
                            TechHistoryCatalog.Current.FindSystem(id) != null && !GameManager.HistoricalSystemNeedsSdk(id) ? "exempt" : "unknown";
                        long? due = status is "held" or "exempt" ? 0L : sdk?.Terms != null ? sdk.Due : null;
                        var issue = wizard.Validate(draft, 1) ?? wizard.Validate(draft, 2) ?? wizard.Validate(draft, 3);
                        string block = system.LockedReason ?? issue?.Message;
                        NewGameQuote quote = null;
                        RegionQuote[] regions = [];
                        if (block == null) {
                            var estimate = tech.EvaluateForCommit(draft, wizard.ProjectSize(draft), wizard.Systems(draft));
                            quote = wizard.Quote(draft, estimate);
                            if (estimate == null) block = "adaptation_unverified";
                            var plan = new WizardProjectPlan { LanguageId = language.Id, EngineId = engine, SystemIds = [id] };
                            regions = channels.Select(q => new RegionQuote(q.Region, q.Open, q.Monthly,
                                Math.Round(game.PreviewWizardGameReach(plan, q.Region, tech.PlatformFor(id), game.GameMonth)))).ToArray();
                        }
                        quotes.Add(new(language.Id, engine, id, status, due, block, quote?.Upfront, quote?.Cost,
                            DisplayedMoney(quote?.Upfront), DisplayedMoney(quote?.Cost), regions.Where(r => r.Open).Sum(r => r.Installed), regions));
                    } finally { draft.SystemIds.Clear(); }
                }
            }
        }
        draft.LanguageId = null;
        draft.EngineId = null;
        return quotes.ToArray();
    }


    internal static object[] Decide(GameManager game, int month, bool contractFirst, IndustryLongrun.ActionGate gate, bool publicPlatform = false, bool publicToolchain = false)
    {
        var actions = new System.Collections.Generic.List<object>();
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        var staffing = game.GetNode<TeamManager>("TeamManager");
        bool Ready() => gate.Begin(actions.Count);
        void Record(string command, string result, string reason, float cashBefore, object input)
        {
            actions.Add(new { month, sequence = actions.Count, command, result, reason, cashBefore,
                cashAfter = game.ResMgr.Money, input });
            if (command != "wait") gate.End();
        }
        if (!game.HasStudioClock) {
            Record("wait", "skipped", "no_player_clock", game.ResMgr.Money, null);
            return actions.ToArray();
        }

        foreach (var project in dev.Projects.Where(p => !p.IsReleased).OrderBy(p => p.Name, StringComparer.Ordinal).ToArray()) {
            if (project.Blueprint?.Prototype is { Phase: PrototypePhase.Review } prototype) {
                float cash = game.ResMgr.Money;
                long cost = Math.Max(0, prototype.Remainder - prototype.ProductionPaid);
                if (!Ready()) return actions.ToArray();
                bool ok = cost <= Math.Max(0, cash - GameReserve) && dev.ResolvePrototype(project, PrototypeChoice.Commit);
                Record("commit_prototype", ok ? "accepted" : "rejected", ok ? null : "prototype_fee_or_gate", cash,
                    new { project = project.Name, cost });
                if (gate.Blocked) return actions.ToArray();
            }
            if (project.Blueprint?.Prototype?.Phase != PrototypePhase.Review &&
                project.StagePlan is { PlannerId: 0 } stage && game.ResMgr.Money >= GameReserve) {
                float cash = game.ResMgr.Money;
                int fee = GameDevManager.PlanningFee(project);
                if (!Ready()) return actions.ToArray();
                bool ok = fee <= cash - GameReserve && dev.AssignStagePlanner(project, stage, null);
                Record("stage_plan", ok ? "accepted" : "rejected", ok ? null : "planning_fee_or_gate", cash,
                    new { project = project.Name, stage = stage.Target.ToString(), fee });
                if (gate.Blocked) return actions.ToArray();
            }
            if (GameDevManager.NeedsPlaytestReview(project)) {
                float cash = game.ResMgr.Money;
                if (!Ready()) return actions.ToArray();
                bool ok = dev.TryApplyPlaytest(project, PlaytestChoice.Keep);
                Record("playtest", ok ? "accepted" : "rejected", ok ? null : "playtest_rejected", cash,
                    new { project = project.Name, choice = "keep" });
                if (gate.Blocked) return actions.ToArray();
            }
            if (!GameDevManager.IsReleaseCandidate(project)) continue;
            float before = game.ResMgr.Money;
            if (!Ready()) return actions.ToArray();
            string reason = dev.TryLaunchProject(project);
            Record("release", reason == null ? "accepted" : "rejected", reason, before, new { project = project.Name });
        }

        // Reserve extra runway with short work when possible, then prefer an original game.
        bool prioritizeContract = contractFirst && game.ResMgr.Money < ContractFirstCash;
        bool signed = prioritizeContract && TryShortContract();
        if (gate.Blocked) return actions.ToArray();
        bool considerGame = contractFirst ? !signed && staffing.Teams.Any(dev.CanTakeProject) : (month - 1) % 12 == 0;
        // One monthly planning pass. In v1 a game is considered at most once per year,
        // with no active title and enough ordinary cash to reserve for overhead.
        if (considerGame && !dev.Projects.Any(p => !p.IsReleased) && game.ResMgr.Money >= GameReserve) {
            var tutor = game.GetNode<TutorialManager>("TutorialManager");
            var genres = GameInitialUnlocks.StartGenres.Concat(Enum.GetValues<GameGenre>()).Distinct()
                .Where(g => tutor.GetAvailableGenres().Contains(g) && GameInitialUnlocks.IsGenreUnlocked(g, game.WorldTechnology)).ToArray();
            var themes = GameInitialUnlocks.StartThemes.Concat(Enum.GetValues<GameTheme>()).Distinct()
                .Where(t => tutor.GetAvailableThemes().Contains(t) && GameInitialUnlocks.IsThemeUnlocked(t, game.WorldTechnology)).ToArray();
            var wizard = new NewGameWorkflow(game, () => genres, () => themes);
            // Set the user's draft directly, rather than asking the UI to generate a random title.
            var draft = new NewGameDraft { Name = "Ledger " + month.ToString("D3", CultureInfo.InvariantCulture),
                Genre = genres.FirstOrDefault(), Theme = themes.FirstOrDefault(), BaseMonths = 6,
                Philosophy = DesignPhilosophy.Balanced, MarketingBudget = 0 };
            draft.TeamId = wizard.Teams(draft).FirstOrDefault(row => row.Reason == null)?.Id;
            var team = staffing.Teams.FirstOrDefault(t => t.DesktopId == draft.TeamId);
            if (publicToolchain) {
                draft.Scale = dev.QuoteProjectScope(.15f, 0, draft.BaseMonths, team: team).MinPercent / 100f;
                float before = game.ResMgr.Money;
                var choices = PublicToolchains(game, wizard, draft);
                var selected = choices.Where(r => Eligible(r, before)).OrderByDescending(r => r.Installed)
                    .ThenBy(r => r.Total).ThenBy(r => r.Upfront).ThenBy(r => r.Language, StringComparer.Ordinal)
                    .ThenBy(r => r.Engine ?? "", StringComparer.Ordinal).ThenBy(r => r.System, StringComparer.Ordinal).FirstOrDefault();
                var input = new { basis = "public_toolchain_v1", project = draft.Name, candidates = choices, selected };
                if (selected == null) Record("wait", "skipped", "no_affordable_positive_reach", before, input);
                else {
                    draft.LanguageId = selected.Language;
                    draft.EngineId = selected.Engine;
                    draft.SystemIds.Add(selected.System);
                    if (!Ready()) return actions.ToArray();
                    var issue = wizard.Submit(draft);
                    Record("create_game", issue == null ? "accepted" : "rejected", issue?.Message, before, input);
                }
            } else {
            draft.LanguageId = wizard.Languages(draft).Where(x => x.Reason == null)
                .OrderByDescending(x => x.Id == "ASM").ThenBy(x => x.Id, StringComparer.Ordinal).FirstOrDefault()?.Id;
            draft.EngineId = wizard.Engines(draft).FirstOrDefault(x => x.Id == "asm_direct" && x.Reason == null)?.Id;
            object platformQuote = null;
            if (draft.LanguageId != null) {
                var systems = wizard.Systems(draft).Where(x => x.LockedReason == null &&
                    ProjectAdaptationRules.Classify(draft.LanguageId, draft.EngineId, x.Target).CanSelect)
                    .OrderByDescending(x => x.Target.SystemId == "PDP").ThenBy(x => x.Target.SystemId, StringComparer.Ordinal).ToArray();
                var system = systems.FirstOrDefault();
                if (publicPlatform) {
                    var technology = new WizardTechnology(game);
                    var channels = RegionalMarket.Regions.Select(region => game.FixF02PreviewGameChannel(region, true))
                        .Select(q => new { q.Region, q.Open, q.Entry, q.Monthly, q.DueNow }).ToArray();
                    var candidates = systems.Select(row => {
                        string id = row.Target.SystemId;
                        var plan = new WizardProjectPlan { LanguageId = draft.LanguageId, EngineId = draft.EngineId, SystemIds = [id] };
                        var reach = channels.Select(q => new { q.Region, q.Open, q.Entry, q.Monthly, q.DueNow,
                            installed = Math.Round(game.PreviewWizardGameReach(plan, q.Region, technology.PlatformFor(id), game.GameMonth)) }).ToArray();
                        var target = game.WizardSdkTargets([id]).SingleOrDefault();
                        var sdk = target == null ? null : game.PreviewPlatformSdk(GameManager.PlayerTechCompany, target);
                        long? sdkCost = sdk?.Terms == null ? null : sdk.HasAccess ? 0 : sdk.Due;
                        return new { id, sdkCost, installed = reach.Where(r => r.Open).Sum(r => r.installed),
                            channelMonthly = reach.Where(r => r.Open && r.installed > 0).Select(r => r.Monthly).DefaultIfEmpty().Min(), reach };
                    }).ToArray();
                    var chosen = candidates.Where(r => r.installed > 0 && r.sdkCost.HasValue)
                        .OrderByDescending(r => r.installed).ThenBy(r => r.sdkCost).ThenBy(r => r.channelMonthly)
                        .ThenBy(r => r.id, StringComparer.Ordinal).FirstOrDefault();
                    platformQuote = new { basis = "wizard_reach_sdk_regional_channels", baseline = system?.Target.SystemId,
                        selected = chosen?.id ?? system?.Target.SystemId, fallback = chosen == null, candidates };
                    if (chosen != null) system = systems.Single(r => r.Target.SystemId == chosen.id);
                }
                if (system != null) draft.SystemIds.Add(system.Target.SystemId);
            }
            var scope = dev.QuoteProjectScope(.15f, 0, draft.BaseMonths, team: team);
            draft.Scale = scope.MinPercent / 100f;
            float before = game.ResMgr.Money;
            if (!Ready()) return actions.ToArray();
            var issue = team == null ? new NewGameIssue("team", "no_idle_team") :
                draft.LanguageId == null ? new NewGameIssue("language", "no_available_language") : wizard.Submit(draft);
            if (publicPlatform) Record("create_game", issue == null ? "accepted" : "rejected", issue?.Message, before,
                new { project = draft.Name, team = draft.TeamId, genre = draft.Genre.ToString(), theme = draft.Theme.ToString(),
                    language = draft.LanguageId, engine = draft.EngineId, systems = draft.SystemIds.ToArray(),
                    baseMonths = draft.BaseMonths, scale = draft.Scale, budget = draft.MarketingBudget, cashReserve = GameReserve, platformQuote });
            else Record("create_game", issue == null ? "accepted" : "rejected", issue?.Message, before,
                new { project = draft.Name, team = draft.TeamId, genre = draft.Genre.ToString(), theme = draft.Theme.ToString(),
                    language = draft.LanguageId, engine = draft.EngineId, systems = draft.SystemIds.ToArray(),
                    baseMonths = draft.BaseMonths, scale = draft.Scale, budget = draft.MarketingBudget, cashReserve = GameReserve });
            }
        }

        if (gate.Blocked) return actions.ToArray();
        if (contractFirst) {
            if (!prioritizeContract) TryShortContract();
            if (actions.Count == 0) Record("wait", "skipped", "no_eligible_action", game.ResMgr.Money, null);
            return actions.ToArray();
        }

        // This policy uses the routine board. The tutorial's first-delivery flow
        // and the group board's collapsed offers are outside this policy.
        var tutorial = game.GetNode<TutorialManager>("TutorialManager");
        bool boardAvailable = ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem) && !game.IndustryGroupActive &&
            !(tutorial.Active && tutorial.Current == TutorialManager.Chapter.Contract);
        if (!boardAvailable) {
            Record("wait", "skipped", "routine_contract_board_unavailable", game.ResMgr.Money, null);
            return actions.ToArray();
        }

        // Use the same expiration and cap as the rendered board. Only consider
        // existing offers. The regular monthly settlement generates supply.
        if (gate.Blocked) return actions.ToArray();
        game.TrimOutsourceOffers();
        foreach (var task in Enumerable.Reverse(game.OutsourceTaskPool).Where(t => !t.Accepted)
            .OrderByDescending(t => t.Reward / Math.Max(1, t.Duration))
            .ThenBy(t => GameManager.ContractOfferTitle(t), StringComparer.Ordinal).ThenBy(t => t.Duration)
            .ThenBy(t => t.RequiredSkill).ThenBy(t => t.RequiredLevel).ToArray()) {
            bool Eligible(Team team) => staffing.CanTakeContract(team, task.RequiredSkill, task.RequiredLevel);
            var team = staffing.OrderByDefaultTeams(DefaultTeamWorkKind.Outsource, game.Automation,
                staffing.Teams.Where(t => t.Members.Count > 0), Eligible).FirstOrDefault(Eligible);
            var quote = game.PreviewOutsourceDelivery(team, task);
            float before = game.ResMgr.Money;
            string reason = string.Equals(GameManager.ContractOfferTitle(task), Loc.Tr("popup.emergency_done"), StringComparison.Ordinal)
                ? "rescue_excluded" :
                team == null ? "no_eligible_team" : quote.DisabledReason;
            if (!Ready()) return actions.ToArray();
            bool ok = reason == null && game.SignOutsourceDelivery(team, task, quote);
            Record("sign_contract", ok ? "accepted" : "rejected", ok ? null : reason ?? "quote_rejected", before,
                new { title = GameManager.ContractOfferTitle(task), team = team?.DesktopId, quote.Client, quote.Work,
                    quote.Payment, quote.Duration, skill = task.RequiredSkill.ToString(), skillLevel = task.RequiredLevel,
                    offerMonth = task.F17OfferMonth, signedMonth = ok && task.F17SignedMonth >= 0 ? task.F17SignedMonth : (int?)null });
            if (ok || gate.Blocked) break;
        }
        if (actions.Count == 0) Record("wait", "skipped", "no_eligible_action", game.ResMgr.Money, null);
        return actions.ToArray();

        bool TryShortContract()
        {
            var lesson = game.GetNode<TutorialManager>("TutorialManager");
            if (!ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem) || game.IndustryGroupActive ||
                (lesson.Active && lesson.Current == TutorialManager.Chapter.Contract)) {
                Record("wait", "skipped", "routine_contract_board_unavailable", game.ResMgr.Money, null);
                return false;
            }
            var crews = staffing.Teams.Where(t => t.Members.Count > 0 && t.Task == TeamTask.None).ToArray();
            if (crews.Length == 0) {
                Record("wait", "skipped", "no_idle_team", game.ResMgr.Money, null);
                return false;
            }
            if (gate.Blocked) return false;
            game.TrimOutsourceOffers();
            var candidates = Enumerable.Reverse(game.OutsourceTaskPool).Where(t => !t.Accepted && t.Duration == 1 &&
                !string.Equals(GameManager.ContractOfferTitle(t), Loc.Tr("popup.emergency_done"), StringComparison.Ordinal))
                .OrderByDescending(t => t.Reward).ThenBy(GameManager.ContractOfferTitle, StringComparer.Ordinal).ToArray();
            foreach (var task in candidates) {
                bool Eligible(Team candidate) => staffing.CanTakeContract(candidate, task.RequiredSkill, task.RequiredLevel);
                var crew = staffing.OrderByDefaultTeams(DefaultTeamWorkKind.Outsource, game.Automation, crews, Eligible)
                    .FirstOrDefault(Eligible);
                if (crew == null) continue;
                var quote = game.PreviewOutsourceDelivery(crew, task);
                // Contract pay and payroll are visible. This is a payroll hurdle, not a delivery guarantee.
                double payroll = crew.Members.Sum(member => (double)member.Salary) * quote.Duration;
                if (quote.Payment <= payroll) continue;
                float cash = game.ResMgr.Money;
                if (!Ready()) return false;
                bool accepted = quote.DisabledReason == null && game.SignOutsourceDelivery(crew, task, quote);
                Record("sign_contract", accepted ? "accepted" : "rejected", accepted ? null : quote.DisabledReason ?? "quote_rejected", cash,
                    new { title = GameManager.ContractOfferTitle(task), team = crew.DesktopId, quote.Client, quote.Work,
                        quote.Payment, quote.Duration, payroll, skill = task.RequiredSkill.ToString(), skillLevel = task.RequiredLevel,
                        offerMonth = task.F17OfferMonth, signedMonth = accepted && task.F17SignedMonth >= 0 ? task.F17SignedMonth : (int?)null });
                if (accepted) return true;
                if (gate.Blocked) return false;
            }
            Record("wait", "skipped", "no_eligible_short_offer_above_payroll", game.ResMgr.Money, null);
            return false;
        }
    }
}
#endif
