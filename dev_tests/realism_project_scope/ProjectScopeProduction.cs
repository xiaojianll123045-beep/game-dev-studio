#if DEBUG
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using Godot;

public partial class ProjectScopeProduction : Node
{
    private const float BaseMonths = 12f;
    private const int Marketing = 2_500;
    private const float FlushCash = 50_000_000;
    private const BindingFlags HiddenInstance = BindingFlags.NonPublic | BindingFlags.Instance;
    private GameManager _game;
    private GameDevManager _dev;
    private ResourceManager _cash;
    private DesignBlueprint _design;
    private GameGenre _genre;

    public override async void _Ready()
    {
        try
        {
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = true;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.MultiplayerCareerSaves = false;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GlobalSettings.CustomSavePath = "";
            StudioSaveLibrary.ActivePath = null;

            const ulong seed = 20261209;
            GD.Seed(seed);
            _game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            _game.EnableIndustryHeadless();
            _game.SetIndustryReplaySeed(seed);
            _game.SetCareerOpening(1980, "NA", WorldOpening.For(1980).Area("NA").StandardCash);
            _game.Founder.HasCreated = _game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(_game);
            GetTree().CurrentScene = _game;
            for (int i = 0; i < 180 && _game.Engines.Count == 0; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            Check(_game.HasIndustryCampaign && _game.HasStudioClock && _game.Engines.Count != 0, "career did not start");
            _dev = Services.GameDevManager;
            _cash = _game.ResMgr;
            _genre = _game.EraGenres().First();
            // Keep additional art time out of the duration case while retaining a real prototype contract.
            _design = new DesignBlueprint { Engineering = DesignBlueprint.Rules.Starter with { Assets = 0 } };
            Check(_design.Quote(Platform.PC).Fits, "starter design does not fit the test platform");
            Check(_game.StudioDue == 0, "fresh studio already owes bills");

            int failures = 0;
            void Run(string name, Action test)
            {
                try
                {
                    ResetProjects();
                    test();
                    GD.Print($"PROJECT_SCOPE_CASE_PASS {name}");
                }
                catch (Exception error)
                {
                    failures++;
                    GD.PrintErr($"PROJECT_SCOPE_CASE_FAIL {name} {error}");
                }
            }

            Run("history-60-100", HistoryLimits);
            Run("available-cash", CashLimits);
            Run("combined-team-capacity", CombinedCapacity);
            Run("signed-team-duration", SignedDuration);
            Run("prototype-deposit", PrototypeDeposit);
            Run("direct-sequel-deposit", DirectSequelDeposit);
            Run("pre-scope-save", LegacyProject);

            GetTree().CurrentScene = this;
            _game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (failures == 0) GD.Print("PROJECT_SCOPE_PRODUCTION_PASS");
            else GD.PrintErr($"PROJECT_SCOPE_PRODUCTION_FAIL {failures} case(s)");
            GetTree().Quit(failures == 0 ? 0 : 1);
        }
        catch (Exception error)
        {
            GD.PrintErr($"PROJECT_SCOPE_PRODUCTION_FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private void ResetProjects()
    {
        _dev.Projects.Clear();
        _dev.CompletedProjects.Clear();
        Services.TeamManager.Teams.Clear();
        _cash.Money = FlushCash;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static float Scale(int percent) => percent / 100f;

    private ProjectScopeQuote Quote(int percent, int marketing = Marketing) =>
        _dev.QuoteProjectScope(Scale(percent), marketing, BaseMonths, null, _design);

    private GameProject Sign(string name, int percent, int marketing = Marketing, long? quotedDevelopment = null) =>
        _dev.CreateProject(true, name, _genre, GameTheme.Modern, Platform.PC, BaseMonths,
            MarketingStrategy.LowKey, marketing, Scale(percent), blueprint: _design, quotedDevelopment: quotedDevelopment);

    private (int Projects, int CashbookRevision, string Cash) Snapshot() =>
        (_dev.Projects.Count, _cash.CashbookRevision, _cash.ExactCash);

    private void RejectWithoutCharge(string name, int percent, int marketing = Marketing, long? quotedDevelopment = null)
    {
        var before = Snapshot();
        Check(Sign(name, percent, marketing, quotedDevelopment) == null, $"{name}: production accepted {percent}%");
        Check(Snapshot() == before, $"{name}: rejection changed the project list, wallet, or cashbook");
    }

    private void SetExactCash(decimal amount)
    {
        Check(OpeningAmount.TryRead(amount.ToString(CultureInfo.InvariantCulture), out var wallet), "invalid fixture cash");
        _cash.RestoreOpeningWallet(wallet);
    }

    private void CheckExactCash(decimal expected)
    {
        Check(decimal.TryParse(_cash.ExactCash, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal actual) && actual == expected,
            $"wallet is {_cash.ExactCash}, expected {expected.ToString(CultureInfo.InvariantCulture)}");
    }

    private GameProject RecordHistory(int review, bool released = true, PostReleaseType kind = PostReleaseType.None)
    {
        var project = new GameProject
        {
            Name = "Release history fixture", Genre = _genre, Theme = GameTheme.Modern, Platform = Platform.PC,
            Phase = released ? DevPhase.Released : DevPhase.Developing, IsReleased = released,
            PublishedReviewScore = review, PostRelease = kind
        };
        if (released) _dev.CompletedProjects.Add(project);
        else _dev.Projects.Add(project);
        return project;
    }

    private void HistoryLimits()
    {
        AddTeam("First development team", 801);
        var quote = Quote(60);
        Check(_game.GameYear == 1 && quote is { HistoryMaxPercent: 60, MaxPercent: 60, CanStart: true, CashLimited: false },
            $"first-year studio could not quote 60%: {quote}");
        Check(!Quote(61).CanStart, "first project quoted 61%");
        RejectWithoutCharge("first project above history cap", 61);
        Check(Sign("First game", 60, quotedDevelopment: quote.Economics.ContractValue) is { Scale: .6f },
            "production rejected 60% on year one");

        int month = _game.GameMonth;
        try
        {
            _game.GameMonth = 72;
            Check(Quote(60) is { HistoryMaxPercent: 60, MaxPercent: 60, CanStart: true },
                "studio age changed the cap without a release");
            RejectWithoutCharge("older studio above history cap", 61);
        }
        finally { _game.GameMonth = month; }

        int threshold = ProjectScopeRules.Settings.QualifyingReviewScore;
        RecordHistory(threshold, released: false);
        RecordHistory(threshold, kind: PostReleaseType.Expansion);
        var firstRelease = RecordHistory(threshold - 1);
        firstRelease.FinalScore = 100;
        Check(Quote(100) is { HistoryMaxPercent: 60, CanStart: false },
            "an unfinished game, expansion, or below-bar published review unlocked 100%");
        RejectWithoutCharge("unqualified release does not unlock 100%", 100);

        firstRelease.PublishedReviewScore = threshold;
        quote = Quote(100);
        Check(quote is { HistoryMaxPercent: 100, MaxPercent: 100, CanStart: true, CashLimited: false },
            $"first qualifying release did not unlock 100%: {quote}");
        Check(Sign("Full scope game", 100, quotedDevelopment: quote.Economics.ContractValue) is { Scale: 1f },
            "production rejected 100% after the qualifying release");
    }

    private void CashLimits()
    {
        RecordHistory(100);
        const int publicity = 10_000_000; // One cent is smaller than the float wallet projection's step here.
        const int wages = 2_000;
        var victory = _game.Endings;
        victory.WagesDue = wages;
        try
        {
            var full = Quote(100, publicity);
            long contract = full.Economics.ContractValue;
            int below = 99;
            Check(Quote(below, publicity).Economics.ContractValue < contract && _game.StudioDue == wages,
                "cash fixture did not create a positive marginal cost and outstanding wages");
            decimal required = contract + publicity + wages;
            SetExactCash(required);
            float projected = _cash.Money;
            Check(Quote(100, publicity) is { MaxPercent: 100, CanStart: true, CashLimited: false },
                "exact cash equality did not cover the contract, marketing, and obligations");

            SetExactCash(required - .01m);
            Check(_cash.Money == projected, "cash fixture does not exercise the exact wallet at equal float projections");
            var shortQuote = Quote(100, publicity);
            Check(shortQuote is { HistoryMaxPercent: 100, MaxPercent: 99, CashLimited: true, CanStart: false } &&
                Quote(below, publicity).CanStart, $"one-cent shortfall did not reduce the maximum to 99%: {shortQuote}");
            RejectWithoutCharge("quote stale after cash fell one cent", 100, publicity, contract);

            SetExactCash(required);
            Check(Sign("Exact cash boundary", 100, publicity, contract) != null, "production rejected exact cash equality");
            CheckExactCash(required - full.Economics.SigningFee - publicity);

            SetExactCash(publicity - 1);
            var none = Quote(60, publicity);
            Check(none is { MaxPercent: 0, CashLimited: true, CanStart: false }, $"unaffordable marketing left a selectable scale: {none}");
            RejectWithoutCharge("no affordable scale", none.MinPercent, publicity);
        }
        finally { victory.WagesDue = 0; }
    }

    private static Team AddTeam(string name, int employeeId)
    {
        var team = new Team { Members = new() { new Employee { Id = employeeId, Name = name + " member" } }, Name = name };
        Services.TeamManager.Teams.Add(team);
        return team;
    }

    private void CombinedCapacity()
    {
        AddTeam("Small team A", 811);
        var oneTeam = Quote(60);
        AddTeam("Small team B", 812);
        var twoTeams = Quote(60);
        Check(oneTeam is { MaxPercent: 60, CanStart: true } && twoTeams is { MaxPercent: 60, CanStart: true },
            "small teams imposed a scope ceiling");
        Check(oneTeam.EstimatedMonths > oneTeam.BaseMonths && twoTeams.BaseMonths == oneTeam.BaseMonths,
            $"crew capacity changed baseline work or failed to extend a short-staffed schedule: {oneTeam} -> {twoTeams}");
        float expected = MathF.Max(oneTeam.BaseMonths, oneTeam.EstimatedMonths / 2f);
        Check(Mathf.IsEqualApprox(twoTeams.EstimatedMonths, expected),
            $"doubling equal idle capacity should halve the forecast down to the baseline: {oneTeam} -> {twoTeams}, expected {expected:R}");
    }

    private void SignedDuration()
    {
        AddTeam("Small signing crew", 821);
        var quote = Quote(60);
        Check(quote.EstimatedMonths > quote.BaseMonths, $"fixture did not expose the team delay: {quote}");
        var project = Sign("Capacity constrained project", 60, quotedDevelopment: quote.Economics.ContractValue);
        Check(project != null && Mathf.IsEqualApprox(project.EstimatedMonths, quote.EstimatedMonths),
            $"production did not store the forecast from the same raw duration: signed {project?.EstimatedMonths:R}, quote {quote.EstimatedMonths:R}");
    }

    private void PrototypeDeposit()
    {
        var quote = Quote(60);
        long total = quote.Economics.ContractValue;
        long deposit = quote.Economics.SigningFee;
        Check(total > deposit && deposit > 0, $"fixture did not quote a staged prototype contract: {quote.Economics}");

        SetExactCash(deposit + Marketing);
        Check(!Quote(60).CanStart, "deposit plus marketing was mistaken for affordability of the full contract");
        RejectWithoutCharge("only the deposit is funded", 60, quotedDevelopment: total);

        SetExactCash(total + Marketing);
        RejectWithoutCharge("development quote mismatches contract", 60, quotedDevelopment: deposit);
        var before = Snapshot();
        int cashbookCount = _cash.Cashbook.Count;
        var project = Sign("Prototype deposit", 60, quotedDevelopment: total);
        Check(project?.Blueprint?.Prototype is { } receipt && receipt.TotalBudget == total && receipt.PrototypeFee == deposit &&
            receipt.ProductionPaid == 0 && receipt.Remainder == total - deposit && project.DevelopmentCost == deposit,
            "signed project failed to record the prototype deposit and deferred remainder");
        CheckExactCash(total - deposit);
        var postings = _cash.Cashbook.Skip(cashbookCount).ToArray();
        Check(_dev.Projects.Count == before.Projects + 1 && postings.Length == 2 &&
            postings.Count(p => p.Category == "project_development" && p.Amount == -deposit) == 1 &&
            postings.Count(p => p.Category == "project_marketing" && p.Amount == -Marketing) == 1,
            "signing should post the deposit and marketing exactly once in separate categories");
    }

    private void DirectSequelDeposit()
    {
        // Governance can order a sequel through this production path without opening the wizard.
        var source = RecordHistory(100);
        source.Scale = .6f;
        source.EstimatedMonths = BaseMonths;
        source.DevelopmentCost = 30_000;
        Check(GameDevManager.CanCreatePostRelease(PostReleaseType.Sequel, source), "fixture sequel is ineligible");
        var starter = new DesignBlueprint { Engineering = DesignBlueprint.Rules.Starter };
        Check(starter.Quote(Platform.PC).Fits, "fixture sequel design does not fit");
        var quote = _dev.QuoteProjectScope(source.Scale, 0, BaseMonths, source);
        long total = quote.Economics.ContractValue;
        long deposit = quote.Economics.SigningFee;
        Check(total > deposit && deposit > 0, "fixture sequel has no deferred production cost");

        SetExactCash(deposit);
        var before = Snapshot();
        Check(!_dev.QuoteProjectScope(source.Scale, 0, BaseMonths, source).CanStart,
            "quote allowed a sequel with insufficient cash for the full contract");
        Check(_dev.CreatePostReleaseContent(source, PostReleaseType.Sequel) == null && Snapshot() == before,
            "direct sequel ordering bypassed the full-contract check or charged on rejection");

        SetExactCash(total);
        var project = _dev.CreatePostReleaseContent(source, PostReleaseType.Sequel);
        Check(project?.BaseProject == source && project.Blueprint?.Prototype?.PrototypeFee == deposit,
            "fully funded direct sequel failed to sign at its quoted deposit");
        CheckExactCash(total - deposit);
    }

    private void LegacyProject()
    {
        // Embed the pre-scope project shape in a real save envelope and invoke the same loader as the slot UI.
        const float scale = .85f, months = 7.375f, progress = .3125f, spent = 2.5f;
        const int bookedDevelopment = 19_750;
        const string name = "Existing 85% project";
        var build = typeof(GameManager).GetMethod("BuildSaveJson", HiddenInstance);
        var load = typeof(GameManager).GetMethod("LoadGame", HiddenInstance, null, new[] { typeof(string) }, null);
        Check(build != null && load != null, "career save or load entry not found");
        var save = JsonNode.Parse((string)build.Invoke(_game, null)).AsObject();
        var row = new JsonObject
        {
            ["name"] = name, ["genre"] = (int)_genre, ["theme"] = (int)GameTheme.Modern,
            ["platform"] = (int)Platform.PC, ["phase"] = (int)DevPhase.Developing,
            ["graphics"] = 30, ["gameplay"] = 42, ["audio"] = 20, ["story"] = 15, ["network"] = 10, ["ai"] = 0, ["stability"] = 30,
            ["progress"] = progress, ["estimated"] = months, ["spent"] = spent, ["bugs"] = 3,
            ["marketing"] = (int)MarketingStrategy.LowKey, ["mBudget"] = Marketing, ["scale"] = scale,
            ["priceModel"] = (int)PriceModel.BuyToPlay, ["adIntensity"] = 0, ["price"] = 20,
            ["originMonth"] = 0, ["monthsOnMarket"] = 0, ["brandPower"] = 0, ["hasModKit"] = false, ["isLongTail"] = false,
            ["postRelease"] = (int)PostReleaseType.None, ["postReleaseCount"] = 0, ["fanSatisfaction"] = 50,
            ["expected"] = 0, ["final"] = 0, ["sales"] = 0, ["revenue"] = 0, ["released"] = false, ["compat"] = .5f,
            ["modProgCore"] = progress, ["modProgVisual"] = 0, ["modProgAudio"] = 0,
            ["modProgStory"] = 0, ["modProgStability"] = 0, ["modProgOnline"] = 0,
            ["budgetGraphics"] = .33f, ["budgetAudio"] = .33f, ["budgetGameplay"] = .34f,
            ["engine"] = "", ["predecessorScore"] = 0, ["ipName"] = "", ["log"] = new JsonArray(),
            ["continuation"] = new JsonObject { ["DevelopmentCost"] = bookedDevelopment, ["ReviewCardBonus"] = 0 }
        };
        save["projects"].AsArray().Add(row);
        save.Remove("projectLinks");
        string output = ProjectSettings.GlobalizePath("res://dev_tests/realism_project_scope/.godot");
        Directory.CreateDirectory(output);
        string path = Path.Combine(output, $"legacy-scope-{Guid.NewGuid():N}.json");
        try
        {
            SaveFileIO.WriteAtomic(path, save.ToJsonString());
            float cashBefore = _cash.Money;
            Check((bool)load.Invoke(_game, new object[] { path }), "production loader rejected the pre-scope slot");
            var project = _dev.Projects.Single(p => p.Name == name);
            Check(project.Scale == scale && project.EstimatedMonths == months && project.DevProgress == progress &&
                project.MonthsSpent == spent && project.DevelopmentCost == bookedDevelopment && project.Phase == DevPhase.Developing &&
                _cash.Money == cashBefore, "loading repriced or recalculated an in-flight project");
            Check(Quote(85) is { HistoryMaxPercent: 60, CanStart: false }, "legacy in-flight project raised the cap for new projects");
            RejectWithoutCharge("new project on old slot", 85);
        }
        finally { File.Delete(path); }
    }
}
#endif
