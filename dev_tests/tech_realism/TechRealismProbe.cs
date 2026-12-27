#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;

public partial class TechRealismProbe : Node
{
    private const ulong Seed = 701;
    private const string Scene = "res://dev_tests/tech_realism/TechRealismProbe.tscn";
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private sealed record Routes(string Primary, string Reserve, string Main, string Fallback, string[] Targets);

    public override async void _Ready()
    {
        var failures = new List<string>();
        string stage = "setup";
        try
        {
            Require(SceneFilePath == Scene && DisplayServer.GetName() == "headless" &&
                SteamManager.QaIsolationActive && !SteamManager.Initialized, "require isolated Windows Godot .NET Debug profile");
            string profile = Path.GetFullPath(OS.GetEnvironment("APPDATA"));
            string root = ProjectSettings.GlobalizePath("res://.godot/tech-realism-qa");
            Require(Guid.TryParseExact(Path.GetRelativePath(root, profile), "N", out _) &&
                StudioSaveLibrary.List().Count == 0, "require fresh tech-realism-qa GUID profile");
            string mode = OS.GetCmdlineUserArgs().SingleOrDefault() ?? "2010";
            if (mode == "language-ui")
            {
                GlobalSettings.EnsureLoaded(); Loc.Init();
                GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
                GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
                GameManager.PendingHistoricalOpening = true;
                var historical = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
                historical.EnableIndustryHeadless();
                historical.SetIndustryReplaySeed(Seed);
                historical.SetCareerOpening(2010, "NA", WorldOpening.For(2010).Area("NA").StandardCash, "USA");
                historical.Founder.HasCreated = true; historical.Founder.CompanyName = "QA Language";
                await Frame(); GetTree().Root.AddChild(historical); GetTree().CurrentScene = historical; await Frame();
                historical.SetProcess(false); historical.CloseAll();
                var tutorial = historical.GetNode<TutorialManager>("TutorialManager");
                var workflow = new NewGameWorkflow(historical, () => tutorial.GetAvailableGenres().ToArray(), () => tutorial.GetAvailableThemes().ToArray());
                var wizard = NewGameWizard.Create(workflow, () => { });
                AddChild(wizard); wizard.Size = new(940, 620); await Frame();
                var draft = (NewGameDraft)typeof(NewGameWizard).GetField("draft", PrivateInstance).GetValue(wizard);
                var next = Find<Button>(wizard, "WizardPrimary");
                draft.SystemIds.Clear();
                draft.TargetIsasBySystem.Clear();
                draft.RewriteIds.Clear();
                Press(next); await Frame();
                Require(Find<LineEdit>(wizard, "WizardSystemSearch").IsVisibleInTree(), "concept to market");
                Press(next); await Frame();
                var langs = workflow.Languages(draft).Where(x => x.Reason == null).Select(x => x.Id).ToArray();
                GD.Print("LANGUAGES " + string.Join(",",langs));
                CheckMissingSdk(historical, workflow, draft);
                Require(langs.Contains("CPP") && langs.Contains("C"), "historical C and C++");
                string initial = draft.LanguageId, chosen = initial == "CPP" ? "C" : "CPP";
                Press(Find<Button>(wizard,"Inspect_" + chosen));
                Require(draft.LanguageId == initial, "inspection only");
                Press(Find<Button>(wizard,"SetPrimaryLanguage"));
                Find<CheckBox>(wizard,"Reserve_ASM").ButtonPressed = true;
                Find<CheckButton>(wizard,"LanguageDetailMode").ButtonPressed = true;
                Press(Find<Button>(wizard,"LanguageOrder"));
                Search(wizard,"LanguageSearch",chosen); await Frame();
                Press(Find<Button>(wizard,"WizardBack")); await Frame(); Press(next); await Frame();
                Require(Find<LineEdit>(wizard,"LanguageSearch").Text == chosen && Find<CheckButton>(wizard,"LanguageDetailMode").ButtonPressed, "navigation state");
                Press(Find<Button>(wizard,"WizardBack")); await Frame();
                Require(Find<LineEdit>(wizard,"WizardSystemSearch").IsVisibleInTree(), "return to market");
                Press(next); await Frame();
                Require(draft.LanguageId == chosen && draft.ReserveLanguageIds.Contains("ASM") && Find<LineEdit>(wizard,"LanguageSearch").IsVisibleInTree(), "return from market");
                GD.Print("LANGUAGE_UI PASS"); GetTree().Quit(0); return;
            }
            if (mode is "rival-autonomy" or "rival-autonomy-1980")
            {
                stage = "rival-autonomy";
                int openingYear = mode == "rival-autonomy-1980" ? 1980 : 2010;
                GD.Print($"TECH_REALISM START mode={mode} year={openingYear} seed={Seed} mvid={typeof(GameManager).Module.ModuleVersionId}");
                var career = await OpenCareer(openingYear);
                career.RunRivalAutonomyRegression();
                GD.Print("TECH_REALISM CASE PASS rival-autonomy");
                GD.Print("TECH_REALISM PASS");
                GetTree().Quit(0); return;
            }
            if (mode == "wizard-perf-2010")
            {
                stage = mode;
                GD.Print($"WIZARD_PERF START year=2010 seed={Seed} mvid={typeof(GameManager).Module.ModuleVersionId}");
                await CheckWizardPerformance(await OpenCareer(2010));
                GD.Print("WIZARD_PERF PASS");
                GetTree().Quit(0); return;
            }
            bool saveOnly = mode == "isa-save-1980";
            bool v5 = mode is "isa-v5-1980" or "isa-v5-2010" or "isa-save-1980";
            int year = mode switch { "2010" or "isa-v5-2010" => 2010, "1980" or "isa-v5-1980" or "isa-save-1980" => 1980,
                _ => throw new ArgumentException("Use 2010, 1980, isa-v5-1980, or isa-v5-2010") };
            GD.Print($"TECH_REALISM START year={year} seed={Seed} mvid={typeof(GameManager).Module.ModuleVersionId}");
            Check("coverage-unit", TechCoverageCases.Run);
            Check("signed-architecture-pricing", CheckArchitecturePricing);
            Check("signed-architecture-runtime", CheckSignedRuntime);
            Check("asset-unit", TechnicalAssetRegression.Run);
            var game = await OpenCareer(year, v5 ? "annual-world/5" : "annual-world/3");
            var tech = new WizardTechnology(game);
            if (saveOnly) Check("signed-architecture-save", () => CheckArchitectureSave(game, tech));
            Check("signed-architecture-workflow", () => CheckArchitectureWorkflow(game, tech, requireMultiIsa: v5 && year == 2010));
            if (year == 1980)
                Check("bare-metal", () => CheckEarly(game, tech));
            else
            {
                Routes routes = null;
                Check("annual-2010", () =>
                {
                    var routeClock = System.Diagnostics.Stopwatch.StartNew();
                    GD.Print("TECH_REALISM WIZARD fixture-routes-start");
                    System.Console.Out.Flush();
                    routes = FindRoutes(game, tech);
                    GD.Print($"TECH_REALISM WIZARD fixture-routes-done ms={routeClock.ElapsedMilliseconds}");
                    System.Console.Out.Flush();
                });
                Check("rival", () => CheckRival(game));
                Check("os", () => CheckOs(game));
                Check("engine", () => CheckEngine(game));
                if (routes != null)
                {
                    Check("cost", () => CheckCost(game, tech, routes));
                    Check("software", () => CheckSoftware(game, routes));
                    stage = "wizard-ui-save";
                    await CheckWizardAndSaves(game, routes);
                    GD.Print("TECH_REALISM CASE PASS wizard-ui-save");
                }
            }
        }
        catch (Exception error)
        {
            failures.Add(stage);
            GD.PrintErr($"TECH_REALISM CASE FAIL {stage}: {error}");
        }
        GD.Print(failures.Count == 0 ? "TECH_REALISM PASS" : "TECH_REALISM FAIL " + string.Join(", ", failures));
        GetTree().Quit(failures.Count == 0 ? 0 : 1);

        void Check(string id, Action run)
        {
            try { run(); GD.Print("TECH_REALISM CASE PASS " + id); }
            catch (Exception error) { failures.Add(id); GD.PrintErr($"TECH_REALISM CASE FAIL {id}: {error}"); }
        }
    }

    private async Task<GameManager> OpenCareer(int year, string rulesVersion = "annual-world/3")
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = 1;
        Loc.Init();
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GlobalSettings.CustomSavePath = "";
        GD.Seed(Seed);
        var opening = WorldAnnualEngine.GenerateOpening(WorldAnnualEngine.Prepare(year, Seed, rulesVersion: rulesVersion));
        var history = WorldAnnualHistoryState.From(opening);
        GameManager.ValidateAnnualIndustryHandoff(history);
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.EnableIndustryHeadless();
        game.SetIndustryReplaySeed(Seed);
        const string economy = "USA";
        string region = EconomicRegionCatalog.ForEconomy(economy);
        game.SetCareerOpening(year, region, WorldOpening.For(year).Area(region).StandardCash, economy);
        typeof(GameManager).GetField("_preparedAnnualOpening", PrivateInstance).SetValue(game, history);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "QA Technology Realism";
        game.Paused = true;
        await Frame();
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int i = 0; i < 300 && game.AnnualHistory == null; i++) await Frame();
        Require(game.HasIndustryCampaign && game.GameMonth == 0 && game.IndustryYear == year &&
            game.AnnualHistory?.SnapshotHash == opening.SnapshotHash && opening.Cutoff.Year == year, "annual handoff identity at month zero");
        Require(game.AnnualPlatforms().All(platform => platform.ReleasedOn <= opening.Cutoff), "annual platform release must not exceed cutoff");
        Require(game.AnnualPlatforms().All(platform => game.AnnualLanguageRoute("ASM", platform.Id) != null), "each annual platform has an evidenced ASM compiler route");
        game.SetStudioClockPaused(true);
        game.SetProcess(false);
        game.CloseAll();
        GD.Print($"TECH_REALISM WORLD {opening.GenerationId} {opening.SnapshotHash}");
        return game;
    }

    private Task Frame() => WaitFrame();

    private static void CheckMissingSdk(GameManager game, NewGameWorkflow workflow, NewGameDraft source)
    {
        var draft = new NewGameDraft { LanguageId = "ASM", TeamId = source.TeamId, BaseMonths = source.BaseMonths, Scale = source.Scale };
        var technology = new WizardTechnology(game);
        using var scope = workflow.BeginPreview();
        string target = technology.GameTargetIds().Where(id => GameManager.HistoricalConsoleSdk(TechHistoryCatalog.Current.FindSystem(id)))
            .FirstOrDefault(id => workflow.ReadSystemLanguages(draft, id).Any(row => row.Language.Id == "ASM" &&
                row.Status == NewGameSupport.Full && row.CoveredUnits > 0 && row.LockReason == Loc.Tr(GameManager.SdkRequired)));
        Require(target != null, "historical mode supplies an installed console with technical ASM support and missing SDK");
        draft.SystemIds.Add(target);
        var locked = workflow.ReadSystemLanguages(draft, target).Single(row => row.Language.Id == "ASM");
        Require(locked.SupportedIsaIds.Count > 0 && locked.SignableUnits == 0 && locked.SignableIsaIds.Count == 0 &&
            workflow.Validate(draft, 3)?.Field == "systems" && workflow.Estimate(draft) == null,
            "technically supported console keeps its SDK-specific lock and cannot produce a signable quote");
        GD.Print($"TECH_REALISM BIDIR sdk={target} potential={locked.CoveredUnits:F1} signable={locked.SignableUnits:F1} reason={locked.LockReason}");
    }

    private async Task WaitFrame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void CheckEarly(GameManager game, WizardTechnology tech)
    {
        var rows = tech.Systems("ASM", null);
        var bare = rows.Where(row => row.Enabled &&
            (row.Id.StartsWith("isa-model/", StringComparison.Ordinal) ||
             TechHistoryCatalog.Current.FindSystem(row.Id)?.Kind == "bare_metal" ||
             game.FindAnnualPlatform(row.Id)?.BareMetal == true)).ToArray();
        Require(bare.Length > 0, "early annual handoff must offer a verified direct-to-hardware build");
        var isas = bare.SelectMany(row => tech.InstructionSetsFor(row.Id)).Distinct(StringComparer.Ordinal).ToArray();
        Require(isas.Length > 0, "bare-metal ASM is tied to a real ISA");
        var build = new IsaBuildProfile(isas[0], IsaExtension.None, IsaExtension.Vector, 1);
        Require(TechIsaRules.RuntimeMultiplier(build, isas[0], IsaExtension.None) == 1 &&
            TechIsaRules.RuntimeMultiplier(build, isas[0], IsaExtension.Vector) > 1 &&
            !TechIsaRules.CanRun(build with { RequiredExtensions = IsaExtension.Vector }, isas[0], IsaExtension.None),
            "ASM builds enforce extension requirements and preserve the baseline path when optional");
        if (isas.Length > 1) Require(!TechIsaRules.CanRun(build, isas[1], IsaExtension.None), "ASM build cannot run natively on another ISA");
        Require(!tech.System("ASM", null, "ANNUAL.999999").Enabled, "unknown annual platform must stay blocked");
        GD.Print("TECH_REALISM BARE " + string.Join(", ", bare.Take(6).Select(row => row.Id)));
    }

    private static Routes FindRoutes(GameManager game, WizardTechnology tech)
    {
        GD.Print("TECH_REALISM LANGUAGE " + string.Join(" | ", tech.Languages().Select(l => l.Id + "=" + (l.Reason ?? "ready"))));
        GD.Print("TECH_REALISM PRODUCTS " + string.Join(", ", game.AnnualHistory.Snapshot.Products.GroupBy(p => p.DevelopmentLanguageId).Select(g => g.Key + "=" + g.Count())));
        var languages = tech.Languages().Where(row => row.Enabled).Select(row => row.Id).ToArray();
        Require(languages.Contains("ASM") && languages.Count(id => id != "ASM") >= 2, "2010 language/toolchain handoff is still locked");
        Require(languages.All(id => TechHistoryCatalog.Current.FindLanguage(id)?.FirstYear is not > 2010),
            "2010 language picker must not surface post-cutoff implementations");
        using var scope = game.BeginGameWizardPreview();
        var majors = game.GameSystemMajors(tech.GameTargetIds().ToArray());
        var ready = tech.BuildIsaRouteReader(null, technicalOnly: false);
        var byLanguage = languages.ToDictionary(id => id, id => tech.Systems(id, null).Where(row =>
        {
            int? major = majors.TryGetValue(row.Id, out int value) ? value : null;
            var physical = tech.InstructionSetsFor(row.Id, major);
            var eligible = ready(id, row.Id, major).Isas;
            return row.Enabled && physical.Count > 0 && physical.All(isa => eligible.Contains(isa, StringComparer.Ordinal));
        })
            .Select(row => row.Id).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        var market = TechMarket.Capture(game);
        var installed = byLanguage.Values.SelectMany(x => x).Distinct(StringComparer.Ordinal)
            .ToDictionary(id => id, market.SystemUnits, StringComparer.Ordinal);
        Require(installed.Values.All(n => n >= 0 && double.IsFinite(n)), "active units must be finite and nonnegative");
        Require(installed.Keys.All(id => !id.StartsWith("ANNUAL.", StringComparison.OrdinalIgnoreCase)), "legacy numbered annual identifier leaked into routes");
        var liveSystems = installed.Where(pair => pair.Value > 0).OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key).ToArray();
        bool Mature(string id) => game.FindAnnualPlatform(id) is { BareMetal: false } || game.OsProjects.FindProduct(id) != null ||
            TechHistoryCatalog.Current.FindSystem(id) is { Kind: not "bare_metal" };
        Require(liveSystems.Any(Mature), "no usable installed mature OS in 2010");
        foreach (string primary in languages.Where(id => id != "ASM"))
        foreach (string reserve in languages.Where(id => id != primary))
        {
            string[] major = liveSystems.Where(id => byLanguage[primary].Contains(id)).OrderByDescending(Mature).ToArray();
            string fallback = liveSystems.FirstOrDefault(id => Mature(id) && !byLanguage[primary].Contains(id) && byLanguage[reserve].Contains(id));
            if (major.Length == 0 || fallback == null) continue;
            var result = new Routes(primary, reserve, major[0], fallback, major.Take(4).Append(fallback).ToArray());
            Require(TechMarket.SystemUnits(game, result.Main) == installed[result.Main], "public installed-base query agrees with captured market");
            GD.Print($"TECH_REALISM ROUTES {primary}:{result.Main} {reserve}:{fallback} units={installed[result.Main]:N0}/{installed[fallback]:N0}");
            return result;
        }
        throw new InvalidOperationException("no installed 2010 pair requiring a reserve language");
    }
}
#endif
