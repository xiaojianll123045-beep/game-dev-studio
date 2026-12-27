#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Godot;

public partial class TechRealismProbe
{
    private static readonly JsonSerializerOptions PerfJson = new()
    { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    private async Task CheckWizardPerformance(GameManager game)
    {
        var tutorial = game.GetNode<TutorialManager>("TutorialManager");
        var workflow = new NewGameWorkflow(game,
            () => tutorial.GetAvailableGenres().Where(g => GameInitialUnlocks.IsGenreUnlocked(g, game.WorldTechnology)).ToArray(),
            () => tutorial.GetAvailableThemes().Where(t => GameInitialUnlocks.IsThemeUnlocked(t, game.WorldTechnology)).ToArray());
        var technology = new WizardTechnology(game);
        var openPreview = typeof(NewGameWorkflow).GetMethod("BeginPreview", PrivateInstance)?.CreateDelegate<Func<IDisposable>>(workflow);
        var wizard = Perf("Open", () =>
        {
            using var scope = openPreview?.Invoke();
            var view = NewGameWizard.Create(workflow, () => { });
            AddChild(view);
            return view;
        });
        await Frame();
        var draft = (NewGameDraft)typeof(NewGameWizard).GetField("draft", PrivateInstance).GetValue(wizard);
        var market = Perf("TechMarket.Capture", () => TechMarket.Capture(game), 3);
        Snap("TechMarket.Capture", market);
        var captureAudience = typeof(TechMarket).GetMethod("CaptureAudience", BindingFlags.NonPublic | BindingFlags.Static)?
            .CreateDelegate<Func<GameManager, TechMarketSnapshot>>();
        if (captureAudience != null)
        {
            var audience = Perf("TechMarket.CaptureAudience", () => captureAudience(game), 3);
            var targets = draft.SystemIds.Select(id => new TechMarketTarget(SystemId: id)).ToArray();
            Require(market.Devices.Select(AudienceRow).SequenceEqual(audience.Devices.Select(AudienceRow)) &&
                JsonSerializer.Serialize(market.Coverage(targets), PerfJson) == JsonSerializer.Serialize(audience.Coverage(targets), PerfJson),
                "audience capture preserves ordered devices and coverage");
            GD.Print("WIZARD_PERF CASE PASS market-audience-parity");
        }

        static object AudienceRow(TechMarketDevice row) => new
        {
            row.RegionId, row.DeviceId, row.Form, row.SystemId, row.MajorVersion, row.IsaId, row.ManufacturerId,
            ActiveUnits = BitConverter.DoubleToInt64Bits(row.ActiveUnits), AudienceUnits = BitConverter.DoubleToInt64Bits(row.AudienceUnits),
            row.EndOfSupportMonth, row.IsBareMetal
        };
        Snap("Appeal", Perf("Appeal", () => game.PreviewConsumerAppeal(game.HomeRegion, draft.Genre, draft.Theme, null), 3));
        draft.EngineId = null;
        draft.SystemIds.Clear();
        draft.TargetIsasBySystem.Clear();
        draft.ReserveLanguageIds.Clear();
        draft.RewriteIds.Clear();
        Perf("Next.concept", () => { Press(Find<Button>(wizard, "WizardPrimary")); return true; });
        await Frame();
        Perf("Next.market", () => { Press(Find<Button>(wizard, "WizardPrimary")); return true; });
        await Frame();
        // This deterministic annual-world/3 fixture needs the reserve language for the second target.
        var routes = FindRoutes(game, technology);
        if (draft.LanguageId != routes.Primary)
        {
            Press(Find<Button>(wizard, "Inspect_" + routes.Primary));
            Perf("Change.primary", () => { Press(Find<Button>(wizard, "SetPrimaryLanguage")); return draft.LanguageId; });
            await Frame();
        }
        string reserveLabel = workflow.Languages(draft).Single(row => row.Id == routes.Reserve).Label;
        Perf("Change.language-search", () => { Search(wizard, "LanguageSearch", reserveLabel); return true; });
        await Frame();
        var reserve = Find<CheckBox>(wizard, "Reserve_" + routes.Reserve);
        Perf("Change.reserve", () => { reserve.ButtonPressed = true; return reserve.ButtonPressed; });
        await Frame();
        Perf("Bidir.OpenTargets", () => { Press(Find<Button>(wizard, "EditSystemIsa")); return true; });
        await Frame();
        Search(wizard, "WizardSystemSearch", routes.Main);
        await Frame();
        Row(wizard, "WizardSystemSearchRow", routes.Main).ButtonPressed = true;
        await Frame();
        Search(wizard, "WizardSystemSearch", routes.Fallback);
        await Frame();
        var fallback = Row(wizard, "WizardSystemSearchRow", routes.Fallback);
        Perf("Change.system", () => { fallback.ButtonPressed = true; return fallback.ButtonPressed; });
        await Frame();
        Require(draft.SystemIds.SequenceEqual(new[] { routes.Main, routes.Fallback }), "performance fixture targets");
        typeof(TechRealismProbe).GetMethod("CheckWizardSystemStages", BindingFlags.NonPublic | BindingFlags.Static)?
            .CreateDelegate<Action<GameManager, WizardTechnology, NewGameDraft>>()(game, technology, draft);
        var systems = Perf("Systems", () => workflow.Systems(draft), 3);
        Require(systems.Single(row => row.Target.SystemId == routes.Main).AssignedLanguageId == routes.Primary &&
            systems.Single(row => row.Target.SystemId == routes.Fallback).AssignedLanguageId == routes.Reserve, "fixture automatic primary and reserve assignments");
        Snap("Systems", systems);
        var readSelected = typeof(NewGameWorkflow).GetMethod("PreviewSelectedSystems", PrivateInstance)?
            .CreateDelegate<Func<NewGameDraft, IReadOnlyList<NewGameSystem>>>(workflow);
        if (readSelected != null)
        {
            var selected = Perf("Systems.selected", () => readSelected(draft), 3);
            Require(JsonSerializer.Serialize(systems.Where(row => row.Target.Selected).ToArray(), PerfJson) ==
                JsonSerializer.Serialize(selected, PerfJson), "selected preview preserves ordered full rows");
            GD.Print("WIZARD_PERF CASE PASS selected-systems-parity");
        }
        var directoryReader = typeof(NewGameWorkflow).GetMethod("PreviewSystemDirectory", PrivateInstance)?
            .CreateDelegate<Func<NewGameDraft, IReadOnlyList<WizardSystemDirectoryEntry>>>(workflow);
        var detailsReader = typeof(NewGameWorkflow).GetMethod("PreviewSystemDetails", PrivateInstance)?
            .CreateDelegate<Func<NewGameDraft, IEnumerable<string>, IReadOnlyList<NewGameSystem>>>(workflow);
        if (directoryReader != null && detailsReader != null)
        {
            var directory = Perf("Systems.directory", () => directoryReader(draft), 3);
            var expected = systems.Select(row => (Id: row.Target.SystemId, Units: row.ActiveUnits, Selected: row.Target.Selected));
            Require(expected.SequenceEqual(directory.Select(row => (row.Id, row.Units, row.Selected))) &&
                directory.All(row => row.CanSelect) && directory.Where(row => row.Selected).All(row =>
                    systems.Single(full => full.Target.SystemId == row.Id).AssignedLanguageId == row.AssignedLanguageId),
                "unrestricted directory retains row order, market totals, selection and live selected assignments");
            var ids = new[] { routes.Fallback, systems.First().Target.SystemId, "QA-unknown-target", routes.Main, routes.Fallback, systems.Last().Target.SystemId };
            var byId = systems.ToDictionary(row => row.Target.SystemId, StringComparer.Ordinal);
            var details = Perf("Systems.details", () => detailsReader(draft, ids), 3);
            var known = ids.Distinct(StringComparer.Ordinal).Where(byId.ContainsKey).ToArray();
            Require(known.SequenceEqual(details.Select(row => row.Target.SystemId)) &&
                details.All(row => byId.ContainsKey(row.Target.SystemId) && (!row.Target.Selected ||
                    JsonSerializer.Serialize(row, PerfJson) == JsonSerializer.Serialize(byId[row.Target.SystemId], PerfJson))),
                "detail slice preserves known IDs and selected row details");
            foreach (var id in known) Require(JsonSerializer.Serialize(detailsReader(draft, [id]), PerfJson) ==
                JsonSerializer.Serialize(details.Where(row => row.Target.SystemId == id), PerfJson), "single detail matches mixed slice: " + id);
            var reversed = ids.Reverse().ToArray();
            var reverseDetails = detailsReader(draft, reversed);
            foreach (var id in known) Require(JsonSerializer.Serialize(detailsReader(draft, [id]), PerfJson) ==
                JsonSerializer.Serialize(reverseDetails.Where(row => row.Target.SystemId == id), PerfJson), "single detail matches reverse slice: " + id);
            if (openPreview != null)
                for (int i = 0; i < 3; i++)
                {
                    using var scope = openPreview();
                    Perf("Systems.scoped-directory", () => directoryReader(draft));
                    var scopedDetails = Perf("Systems.scoped-details", () => detailsReader(draft, ids));
                    Require(JsonSerializer.Serialize(details, PerfJson) == JsonSerializer.Serialize(scopedDetails, PerfJson),
                        "details match after directory in the same operation");
                }
            GD.Print("WIZARD_PERF CASE PASS system-directory-and-details-parity");
        }
        var estimate = Perf("Estimate", () => workflow.Estimate(draft, systems), 3);
        Require(estimate?.TotalPersonMonths > 0, "performance fixture estimate");
        Snap("Estimate", estimate);
        Snap("Validate", Perf("Validate", () => Enumerable.Range(1, 4).Select(page => workflow.Validate(draft, page)).ToArray(), 3));
        Snap("Quote", Perf("Quote", () => workflow.Quote(draft, estimate), 3));
        Snap("Engine", Perf("Engine", () => workflow.Engines(draft), 3));
        Snap("Middleware", Perf("Middleware", () => game.QuoteMiddleware(draft.MiddlewareIds, draft.SystemIds), 3));
        if (openPreview != null) CheckPreviewScope(game, workflow, draft, routes.Main, estimate, openPreview);
        var majors = game.GameSystemMajors(draft.SystemIds);
        Snap("TechnicalAuthorization", Perf("TechnicalAuthorization", () => TechnicalAuthorization.Coverage(game, draft.SystemIds, majors), 3));
        var proposal = typeof(NewGameWorkflow).GetMethod("QuoteTechnology", PrivateInstance)
            .CreateDelegate<Func<NewGameDraft, TechProposalKind, TechAuthorizationPolicy, TechAuthorizationProposal>>(workflow);
        var policy = new TechAuthorizationPolicy();
        Snap("Proposal", Perf("Proposal", () => proposal(draft, TechProposalKind.Balanced, policy), 3));
        var plan = (WizardProjectPlan)typeof(NewGameWorkflow).GetMethod("Plan", PrivateInstance, null, [typeof(NewGameDraft)], null).Invoke(workflow, [draft]);
        var device = technology.PlatformFor(routes.Fallback);
        var toggle = Descendants(wizard).OfType<CheckButton>().Single(row => row.Text == Loc.Tr("r2.u01.reach"));
        Perf("U01Reach", () => { toggle.ButtonPressed = true; return toggle.ButtonPressed; });
        var without = plan with { SystemIds = plan.SystemIds.Where(id => id != routes.Fallback).ToArray() };
        var reference = RegionalMarket.Regions.Select(region => (Region: region,
            Before: BitConverter.DoubleToInt64Bits(game.PreviewWizardGameReach(without, region, device, game.GameMonth)),
            After: BitConverter.DoubleToInt64Bits(game.PreviewWizardGameReach(plan, region, device, game.GameMonth)))).ToArray();
        var batchReach = typeof(GameManager).GetMethod("PreviewWizardReachDelta", PrivateInstance, null,
            [typeof(WizardProjectPlan), typeof(string), typeof(Platform), typeof(int)], null)?
            .CreateDelegate<Func<WizardProjectPlan, string, Platform, int, IReadOnlyList<(string Region, double Before, double After)>>>(game);
        if (batchReach != null)
        {
            void CheckReach(WizardProjectPlan input, string target)
            {
                var platform = technology.PlatformFor(target);
                var other = input with { SystemIds = input.SystemIds.Where(id => id != target).ToArray() };
                var next = other with { SystemIds = other.SystemIds.Append(target).ToArray() };
                var expected = RegionalMarket.Regions.Select(region => (region,
                    Before: BitConverter.DoubleToInt64Bits(other.SystemIds.Length == 0 ? 0 : game.PreviewWizardGameReach(other, region, platform, game.GameMonth)),
                    After: BitConverter.DoubleToInt64Bits(game.PreviewWizardGameReach(next, region, platform, game.GameMonth))));
                var actual = batchReach(input, target, platform, game.GameMonth).Select(row => (row.Region,
                    Before: BitConverter.DoubleToInt64Bits(row.Before), After: BitConverter.DoubleToInt64Bits(row.After)));
                Require(expected.SequenceEqual(actual), "batch reach differs from single-region reference for " + target);
            }
            CheckReach(plan, routes.Fallback);
            CheckReach(plan, routes.Main);
            CheckReach(plan with { SystemIds = [routes.Main] }, routes.Main);
            CheckReach(plan with { SystemMajors = game.GameSystemMajors(plan.SystemIds) }, routes.Main);
            GD.Print("WIZARD_PERF CASE PASS reach-batch-parity");
        }
        Snap("Reach", reference.Select(row => new
        {
            row.Region, row.Before, row.After
        }).ToArray());
        Perf("Next.technology", () => { Press(Find<Button>(wizard, "WizardPrimary")); return true; });
        await Frame();
        Snap("OS.targets", Perf("OS.targets", () => game.PlayerOsHardwareTargets()));
        wizard.QueueFree();
        await Frame();
    }

    private static T Perf<T>(string name, Func<T> operation, int repeats = 1)
    {
        T result = default;
        for (int i = 0; i < repeats; i++)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            result = operation();
            long elapsed = Stopwatch.GetTimestamp() - start;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            GD.Print(FormattableString.Invariant($"WIZARD_PERF METRIC {name} sample={i + 1} ms={1000d * elapsed / Stopwatch.Frequency:F3} bytes={bytes}"));
        }
        return result;
    }

    private static void CheckPreviewScope(GameManager game, NewGameWorkflow workflow, NewGameDraft draft, string systemId,
        AdaptationEstimate estimate, Func<IDisposable> openPreview)
    {
        using (openPreview())
        {
            var readUnits = typeof(GameManager).GetMethod("CreateTechMarketSystemUnitsReader", PrivateInstance)?
                .CreateDelegate<Func<Func<string, double>>>(game);
            if (readUnits != null)
            {
                double units = Perf("Market.system-units.cold", () => readUnits()(systemId));
                Require(Perf("Market.system-units.reused", () => readUnits()(systemId)) == units &&
                    TechMarket.Capture(game).SystemUnits(systemId) == units, "scoped system index agrees with full capture");
            }
        }
        Perf("Preview.combined", () =>
        {
            using var scope = openPreview();
            var rows = workflow.Systems(draft);
            var work = workflow.Estimate(draft, rows);
            return (workflow.Validate(draft, 3), workflow.Quote(draft, work));
        }, 3);
        NewGameQuote Quote() { using var scope = openPreview(); return workflow.Quote(draft, estimate); }
        var original = Quote();
        var wallet = game.ResMgr
            .GetType().GetField("_wallet", PrivateInstance);
        var savedWallet = wallet.GetValue(game.ResMgr);
        float cash = game.ResMgr.Money;
        try
        {
            game.ResMgr.Money = cash + 1000000;
            Require(Quote().Funds != original.Funds, "fresh scope observes cash change");
            long budget = draft.MarketingBudget;
            try
            {
                using var scope = openPreview();
                var before = workflow.Quote(draft, estimate);
                draft.MarketingBudget = -1;
                Require(workflow.Quote(draft, estimate) == new NewGameQuote(Funds: before.Funds), "scope key observes draft budget change");
            }
            finally { draft.MarketingBudget = budget; }
        }
        finally
        {
            game.ResMgr.Money = cash;
            wallet.SetValue(game.ResMgr, savedWallet);
        }
        var team = workflow.SuggestedTeam(draft);
        var members = team.Members.ToArray();
        try
        {
            team.Members.Clear();
            using var scope = openPreview();
            Require(workflow.Estimate(draft) == null && workflow.Validate(draft, 4)?.Field == "team", "fresh scope observes changed crew");
        }
        finally { team.Members.AddRange(members); }
        int month = game.GameMonth;
        using (openPreview())
        {
            var current = TechMarket.Capture(game);
            Require(ReferenceEquals(current, TechMarket.Capture(game)), "within-event market capture is shared");
            try
            {
                game.GameMonth++;
                Require(!ReferenceEquals(current, TechMarket.Capture(game)), "month advance invalidates the prior market snapshot");
            }
            finally { game.GameMonth = month; }
        }
        Require(Quote() == original, "restored inputs reproduce the original quote");
        GD.Print("WIZARD_PERF CASE PASS preview-scope-freshness");
    }

    private static void Snap<T>(string name, T result) =>
        GD.Print($"WIZARD_PERF SNAP {name} {JsonSerializer.Serialize(result, PerfJson)}");
}
#endif
