#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using ResearchPortfolio;

public partial class CompilerReceiptCareer : Node
{
    public override async void _Ready()
    {
        try {
            string output = OS.GetCmdlineUserArgs().Single();
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GlobalSettings.CustomSavePath = "";
            StudioSaveLibrary.ActivePath = null;
            const ulong seed = 198001;
            GD.Seed(seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(seed);
            game.Founder.HasCreated = game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.CheckCompilerReceiptCareer(output);
            GetTree().CurrentScene = this;
            game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print("COMPILER_RECEIPT_PASS");
            GetTree().Quit();
        } catch (Exception error) { GD.PrintErr("COMPILER_RECEIPT_FAIL " + error); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    internal void CheckCompilerReceiptCareer(string output)
    {
        static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
            GD.Print("COMPILER_RECEIPT_CHECK " + reason);
        }
        _tutorialMgr.SkipAll();
        _res.Money = 5_000_000;
        OnMonthEnd();
        var tech = IndustryTech;
        string rival = RivalTechCompany(_competitor.Studios.First().Name);
        void Evidence(string id, WorldTechEvidenceKind kind = WorldTechEvidenceKind.Actual) =>
            WorldTechnology.Record(new(id, rival, kind, "fixture_research", GameMonth, $"fixture/{id}/{kind}"));
        Evidence("industry.wall.address");
        Evidence("compiler", WorldTechEvidenceKind.PartialProgress);
        Evidence("industry.wall.assembly", WorldTechEvidenceKind.PartialProgress);
        Evidence("risc");
        Evidence("disc");
        tech.AssemblyPercent = 50;
        var game = new GameProject { Name = "Compiler test", EstimatedMonths = 10, EngineName = "Fixture engine" };
        void Locked(string reason) => Check(!tech.CompilerAvailable && !PublishedCompilerAvailable && tech.AssemblyRatio == 1 &&
            tech.PreviewAssembly(0).AssemblyRatio == 1 && !ApplyIndustryBuildProfile(game, 50) && !ApplyIndustryBuildProfile(game, 0) &&
            game.EstimatedMonths == 10 && !tech.BuildProfiles.ContainsKey(game.DesktopId), reason);
        Check(GameMonth == 1 && tech.FoundingWallCount == 0 && !tech.Decisions.Any(), "early career without personal research");
        Locked("partial receipts, RISC and disc alone keep production at 100% assembly");
        string start = Path.Combine(output, "before-compiler.json");
        Check(SaveGame(start), "saved before either formal compiler receipt");

        GameMonth = 1500;
        tech.HistoryOffset = 600;
        tech.FoundingWallCount = 2;
        Locked("late date and inherited walls without a receipt");
        tech.FoundingWallCount = 0;
        foreach (var id in new[] { "risc", "disc", "compiler" }) {
            tech.Decisions.Add(new(TechRoadmap.ByRoute[id].Id, id, 0, 1));
            Locked("unprojected personal decision " + id);
            tech.Decisions.Clear();
        }
        tech.InitializeHistoricalStart(new StudioCalendar(0, 0, 2000));
        Locked("historical setup alone sets a preference without publishing a compiler");
        ProjectIndustryFoundingWalls(WorldTechnology, tech);
        Check(WorldTechnology.FirstEvidence("industry.wall.assembly") is { Kind: WorldTechEvidenceKind.Snapshot, Month: 0 } &&
            tech.CompilerAvailable && PublishedCompilerAvailable && tech.AssemblyRatio == 0, "opening snapshot activates the historical preference");
        Check(LoadGame(start), "restored early career");
        tech = IndustryTech;
        string Mix(int percent) {
            double ratio = percent / 100.0;
            return TechFormat("mix", ratio, 1 - (1 - ratio) * tech.CompilerLoss, tech.SpeedFor(ratio));
        }
        void Desk(Action<VBoxContainer> inspect) {
            var page = new VBoxContainer();
            AddChild(page);
            try { BuildIndustryTechnology(page); inspect(page); }
            finally { page.Free(); }
        }
        static Button[] Buttons(VBoxContainer page) => page.FindChildren("*", "Button", true, false).OfType<Button>().ToArray();
        void CheckDesk(bool trial) => Desk(page => {
            var labels = page.FindChildren("*", "Label", true, false).OfType<Label>().Select(l => l.Text).ToArray();
            Check(!Buttons(page).Any(b => b.Text == Mix(50)) && labels.Contains(Mix(50)) == trial &&
                labels.Any(t => t.Contains(TopologyText("await_result"))), $"desk has no production mix, prototype estimates={trial}");
        });
        var preview = tech.PreviewAssembly(50);
        CheckDesk(false);
        Engines.Add(new GameEngine { Name = game.EngineName, Generation = 1, DevEfficiency = 20 });
        _devMgr.Projects.Add(game);
        var before = new GameProject { Name = "Prior build", EstimatedMonths = 10, DevProgress = .25f, EngineName = game.EngineName };
        Check(ApplyIndustryBuildProfile(before, 100), "assembly-only production can sign before discovery");
        var signed = tech.BuildProfiles[before.DesktopId];
        float duration = before.EstimatedMonths;
        Evidence("compiler");
        Check(GameMonth == 1 && WorldTechnology.FirstEvidence("compiler") is { Month: 1 } first && first.CompanyId == rival &&
            !WorldTechnology.HasAcquired(PlayerTechCompany, "compiler") && !WorldTechnology.IsAvailable("industry.wall.assembly") &&
            !tech.Decisions.Any() && PublishedCompilerAvailable && tech.CompilerAvailable && tech.AssemblyRatio == .5 && preview.AssemblyRatio == .5,
            $"external compiler alone usable in receipt month {GameMonth}, company={rival}, previously opened quote updated");
        Desk(page => {
            var button = Buttons(page).Single(b => b.Text == Mix(0));
            Check(!button.Disabled, "global high-level mix enabled");
            button.EmitSignal(BaseButton.SignalName.Pressed);
            Check(tech.AssemblyPercent == 0, "desk applies global high-level mix");
            var expected = QuoteIndustryBuild(game, tech.PreviewAssembly(50), GameMonth);
            var option = Buttons(page).Single(b => b.Text == TechFormat("project_option", .5, expected.Speed, expected.ComplexityUsed, expected.ComplexityLimit));
            Check(!option.Disabled, "project mixed build enabled");
            option.EmitSignal(BaseButton.SignalName.Pressed);
            Check(tech.BuildProfiles[game.DesktopId] == expected && expected is { Month: 1, AssemblyPercent: 50, OwnToolchain: true } &&
                expected.Speed > signed.Speed && expected.PortLabor < signed.PortLabor && expected.BugRate < signed.BugRate,
                $"own-engine project signed at 50%, speed={expected.Speed:F4}, port={expected.PortLabor:F4}, bugs={expected.BugRate:F4}");
        });
        Check(!ApplyIndustryBuildProfile(before, 0) && tech.BuildProfiles[before.DesktopId] == signed && before.EstimatedMonths == duration &&
            before.DevProgress == .25f, "previous project duration, progress and signed assembly profile preserved");
        var port = new GameProject { PostRelease = PostReleaseType.Port, EstimatedMonths = 8 };
        _devMgr.Projects.Add(port);
        ResolveIndustryBuildProfiles();
        Check(tech.BuildProfiles[port.DesktopId].AssemblyPercent == 0, "automatic port signature uses the selected high-level default");

        Check(LoadGame(start), "restored independent wall receipt case");
        tech = IndustryTech;
        Evidence("industry.wall.assembly");
        Check(!WorldTechnology.IsAvailable("compiler") && tech.CompilerAvailable && PublishedCompilerAvailable && ApplyIndustryBuildProfile(game, 50),
            "formal assembly wall alone satisfies the existing OS and project contract");
        Check(LoadGame(start), "restored independent research case");
        tech = IndustryTech;
        tech.FoundingWallCount = 1;
        ProjectIndustryFoundingWalls(WorldTechnology, tech);
        tech.ArchitecturePerformance = tech.PerformanceCeiling;
        Check(tech.ActiveWallId == "assembly", "assembly wall reached");
        // Use a fresh unsigned game for the rejection checks.
        game = new GameProject { EstimatedMonths = 10 };
        Locked("reaching the wall does not sign a compiled project");
        CheckDesk(false);
        var compiler = TechRoadmap.Route("compiler");
        var disc = TechRoadmap.Route("disc");
        Check(tech.StartRoute(disc.Id, GameMonth, _ => true) && !tech.CompilerTrialActive, "another approved route is not a compiler trial");
        CheckDesk(false);
        tech.ActiveRouteId = "";
        double cash = _res.Money;
        AuthorizeIndustryRoute(compiler, GameMonth);
        int started = GameMonth;
        Check(tech.CompilerTrialActive && cash - _res.Money == compiler.Cost && tech.RemainingRouteMonths == compiler.Months,
            $"paid compiler prototype cost={compiler.Cost}, duration={compiler.Months}, start={started}");
        CheckDesk(true);
        Locked("paid prototype permits research estimates only");
        double maturity = tech.CompilerMaturity;
        double required = tech.RoutePortfolioWork.Value;
        OnMonthEnd();
        Check(GameMonth == started + 1 && tech.RoutePortfolioWork == required && tech.CompilerMaturity == maturity && !tech.CompilerAvailable,
            "unfunded prototype advances the calendar without consuming work or publishing");
        string active = Path.Combine(output, "in-research.json");
        maturity = tech.CompilerMaturity;
        var priorProfile = new IndustryBuildProfile(50, 1.28, .84, .91, started);
        tech.BuildProfiles[game.DesktopId] = priorProfile; // Pre-change signed mix during R&D.
        Check(SaveGame(active) && LoadGame(active), "active research and pre-change profile round trip");
        tech = IndustryTech;
        Check(tech.CompilerTrialActive && tech.RouteStartedMonth == started && tech.RemainingRouteMonths == compiler.Months - 1 &&
            tech.CompilerMaturity == maturity && tech.AssemblyPercent == 50 && tech.AssemblyRatio == 1 && tech.BuildProfiles[game.DesktopId] == priorProfile,
            "loaded research preserves progress, maturity, stored default and signed mixed build");
        var team = _teamMgr.Teams.First(t => t.Members.Count > 0);
        string domain = PortfolioRouteDomain(compiler);
        var policy = ReadCurrentPortfolio().Policy with { Mode = BudgetMode.Fixed, FixedBudget = 16000,
            Domains = [..ResearchRules.DomainIds.Select(id => new DomainShare(id, id == domain ? Ratio.One : Ratio.Zero))],
            Assignments = [new(PortfolioTeam(team), domain, Ratio.One)] };
        Check(TrySetResearchPortfolio(policy, GameMonth), "assigned compiler budget and initial team through research policy");
        for (int elapsed = 0; elapsed < 12 && tech.CompilerTrialActive; elapsed++) {
            double remainingWork = tech.RoutePortfolioWork.Value;
            int next = GameMonth + 1;
            Check(!tech.CompilerAvailable, $"no premature availability at month {GameMonth}");
            OnMonthEnd();
            var row = Industry.Portfolio.Closed.Last().Domains.Single(d => d.DomainId == domain);
            double applied = ResearchNumber(row.EffectiveInvestment);
            Check(GameMonth == next && row.PortfolioPaid == policy.FixedBudget && applied > 0 &&
                Math.Abs((tech.RoutePortfolioWork ?? 0) - Math.Max(0, remainingWork - applied)) < 1e-8,
                $"month {next} consumed posted compiler investment {applied:F2} from {remainingWork:F2}");
        }
        int due = GameMonth;
        Check(tech.CompilerAvailable && PublishedCompilerAvailable && !tech.CompilerTrialActive && tech.AssemblyRatio == 0 &&
            tech.Decisions.Single(d => d.RouteId == "compiler").CompletedMonth == due && tech.BuildProfiles[game.DesktopId] == priorProfile &&
            new[] { "compiler", "industry.wall.assembly" }.All(id => tech.World.HasAcquired(PlayerTechCompany,id) &&
                WorldTechnology.FirstEvidence(id) is { Kind: WorldTechEvidenceKind.Actual } r && r.Month == due && r.CompanyId == PlayerTechCompany),
            $"completed work publishes both player receipts and the high-level default at month {due}");
        string completed = Path.Combine(output, "qualified.json");
        Check(SaveGame(completed) && LoadGame(completed) && IndustryTech.CompilerAvailable && IndustryTech.BuildProfiles[game.DesktopId] == priorProfile,
            "qualification and original project profile survive reload");

        using var savedSlot = SaveFileIO.Read(active);
        var legacy = JsonObject.Create(savedSlot.RootElement);
        legacy.Remove("worldTech");
        legacy["industryCampaign"]["Technology"].AsObject().Remove("RoutePortfolioWork");
        var firms = legacy["replaySimulation"]["Market"]["Firms"].AsArray();
        foreach (var firm in firms) firm["Technology"] = new JsonObject();
        string oldSlot = Path.Combine(output, "legacy-research.json");
        SaveFileIO.WriteAtomic(oldSlot, legacy.ToJsonString());
        Check(LoadGame(oldSlot) && IndustryTech.CompilerTrialActive && !IndustryTech.CompilerAvailable &&
            IndustryTech.RouteStartedMonth == started && IndustryTech.CompilerMaturity == maturity && IndustryTech.BuildProfiles[game.DesktopId] == priorProfile,
            "legacy save without world ledger keeps unfinished prototype and signed project without publishing");
        tech = IndustryTech;
        int legacyDue = started + compiler.Months;
        while (GameMonth < legacyDue) {
            int previous = GameMonth;
            Check(tech.CompilerTrialActive && !tech.CompilerAvailable, $"legacy project still active at month {previous}");
            OnMonthEnd();
            Check(GameMonth == previous + 1, $"legacy calendar advanced to month {GameMonth}");
        }
        Check(tech.RoutePortfolioWork == null && tech.HasRoute("compiler") && tech.Decisions.Single(d => d.RouteId == "compiler").CompletedMonth == legacyDue,
            "pre-portfolio contract preserves the signed completion date");
        firms[0]["Technology"]["compiler"] = true;
        string oldRival = Path.Combine(output, "legacy-rival.json");
        SaveFileIO.WriteAtomic(oldRival, legacy.ToJsonString());
        Check(LoadGame(oldRival) && IndustryTech.CompilerTrialActive && IndustryTech.CompilerAvailable && IndustryTech.AssemblyRatio == .5 &&
            WorldTechnology.FirstEvidence("compiler") is { Kind: WorldTechEvidenceKind.Legacy, Month: null } origin && origin.CompanyId == rival &&
            !WorldTechnology.HasAcquired(PlayerTechCompany, "compiler"), "documented legacy rival compiler receipt enables the saved mix during local research");
    }
}
#endif
