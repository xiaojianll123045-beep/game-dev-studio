#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class FrontierOwnershipCareer : Node
{
    public override async void _Ready()
    {
        try {
            var output = OS.GetCmdlineUserArgs().Single();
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
            const ulong seed = 198005;
            GD.Seed(seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(seed);
            game.SetCareerOpening(2030, "NA", WorldOpening.For(2030).Area("NA").StandardCash);
            game.Founder.HasCreated = game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.CheckFrontierOwnership(output);
            GetTree().CurrentScene = this;
            game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print("FRONTIER_OWNERSHIP_PASS");
            GetTree().Quit();
        } catch (Exception error) {
            GD.PrintErr("FRONTIER_OWNERSHIP_FAIL " + error);
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void CheckFrontierOwnership(string output)
    {
        static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }
        void CloseMonth()
        {
            int month = GameMonth + 1;
            OnMonthEnd();
            Check(GameMonth == month && Kernel.Month == month && Frontiers.LastMonth == month,
                $"Expected a complete production month {month}");
        }
        static string Snapshot<T>(T value) => JsonSerializer.Serialize(value);

        const string contested = "compiler";
        const string backup = "graphics";
        const string parked = "memory";
        _tutorialMgr.SkipAll();
        _res.Money = 50_000_000;
        var room = GetNode<RoomManager>("RoomManager");
        for (int y = 0; y < room.GridSize.Y && room.FreeWorkstations < 1; y++)
            for (int x = 0; x < room.GridSize.X && room.FreeWorkstations < 1; x++)
                room.PlaceFurniture(OfficeFurniture.WorkstationId, new(x, y), 0);
        for (int i = _empMgr.Employees.Count; i < 8; i++)
            _empMgr.Employees.Add(new Employee { Id = i + 20, Name = $"Frontier engineer {i}" });
        foreach (var employee in _empMgr.Employees) employee.SetSkill(SkillType.Program, 8);
        _serverMgr.CurrentTier = ServerTier.Standard;
        IndustryTech.ProcessMaturity = IndustryTech.CompilerMaturity = 99;
        IndustryTech.ToolchainFlagships = 8;
        Hardware.Lines.Add(new() { Process = 3 });
        Check(StartIndustryFrontier("pim"), $"Start funded reserve pilot. Ready={IndustryWallReadiness(parked)} team={FrontierTeamReady}");
        CloseMonth();
        Check(FrontierProject(parked).Proof > 0, "Reserve pilot bought month-one progress");
        SuspendIndustryFrontier();
        string parkedBefore = Snapshot(FrontierProject(parked));
        Check(StartIndustryFrontier("verified"), "Start funded contested pilot");
        CloseMonth();
        var playerBefore = FrontierProject(contested);
        double proof = playerBefore.Proof;
        float spent = playerBefore.Spent;
        string playerSnapshot = Snapshot(playerBefore);
        Check(proof > 0 && spent > FrontierSetup(playerBefore.Route, false), "Contested pilot already has paid progress");

        var firm = MarketRivals.Firms.First(f => IndependentRival(f) && BoardFor(CompetitorCompanyId(f.Name)) != null);
        string name = firm.Name;
        int company = CompetitorCompanyId(name);
        var board = BoardFor(company);
        board.PilotWall = contested;
        board.PilotRoute = "verified";
        board.ParallelRoute = "";
        board.WallPhase = 2;
        board.WallOrder = new(GameMonth, contested, backup);
        Industry.CompetitorBoardReviews.RemoveAll(r => r.CompanyId == company);
        // Seed pre-existing signed research and a defense so the test can distinguish retained history from a replacement race.
        string owner = RivalTechCompany(name);
        var evidence = new RivalFrontierStudy(owner, contested, "verified", 0, 1, 10_000, 1, 2, 20_000);
        var pending = new IndustryFrontierRace {
            Wall = contested, Studio = name, Deadline = GameMonth + 2, FundedResearch = evidence,
            Response = "poach", ProtectionUntil = GameMonth + 24
        };
        var historical = new IndustryFrontierRace { Wall = "silicon", Studio = name, Deadline = GameMonth + 5, Beaten = true };
        Frontiers.Races.Clear();
        Frontiers.Races.Add(historical);
        Frontiers.Races.Add(pending);
        string pendingBefore = Snapshot(pending);
        string historicalBefore = Snapshot(historical);
        string before = Path.Combine(output, "old-layout-before-reroute.json");
        Check(SaveGame(before) && LoadGame(before), "Existing save format loads with the pending order");
        Check(Frontiers.Active == contested && Snapshot(FrontierProject(contested)) == playerSnapshot &&
            Snapshot(FrontierProject(parked)) == parkedBefore && Frontiers.Races.Select(Snapshot).SequenceEqual([historicalBefore, pendingBefore]) &&
            BoardFor(company).WallOrder == new CompetitorWallOrder(GameMonth, contested, backup),
            "Save/load retains paid player work, the signed order, and both race records");
        GD.Print($"FRONTIER_OWNERSHIP_BEFORE month={GameMonth} proof={proof} spent={spent} deadline={pending.Deadline}");

        CloseMonth();
        board = BoardFor(company);
        Check(board.PilotWall == backup && board.WallPhase == 0 && board.WallOrder == null,
            "Signed AI reroute executed in the normal close");
        IndustryFrontierRace ContestedRace() => Frontiers.Races.Single(r => r.Studio == name && r.Wall == contested);
        Check(Snapshot(ContestedRace()) == pendingBefore, "Rerouting AI must not decide the earlier race or rewrite its defense and evidence");
        Check(Frontiers.Active == contested && FrontierProject(contested) is { Stage: IndustryFrontierStage.Pilot } current &&
            current.Proof > proof && current.Spent > spent && current.LastFundedMonth == GameMonth &&
            Snapshot(FrontierProject(parked)) == parkedBefore, "Player continues paying for progress and retains the parked pilot");
        Check(!WorldTechnology.HasAcquired(owner, "frontier.wall.compiler"), "Reroute did not publish race evidence early");
        GD.Print($"FRONTIER_OWNERSHIP_REROUTE month={GameMonth} proof={FrontierProject(contested).Proof} spent={FrontierProject(contested).Spent}");

        string mid = Path.Combine(output, "after-reroute.json");
        Check(SaveGame(mid) && LoadGame(mid) && Snapshot(ContestedRace()) == pendingBefore &&
            Snapshot(Frontiers.Races[0]) == historicalBefore && Snapshot(FrontierProject(parked)) == parkedBefore,
            "Still-active race and both ownership paths survive saving after the reroute");
        CloseMonth();
        Check(ContestedRace() is { Beaten: false } delivered && delivered.StrikeMonth == delivered.Deadline && delivered.StrikeMonth == GameMonth &&
            delivered.FundedResearch == evidence && delivered.Response == pending.Response && delivered.ProtectionUntil == pending.ProtectionUntil,
            "Shared settlement struck on the original deadline using the saved research and defense");
        Check(WorldTechnology.FirstEvidence("frontier.wall.compiler") is { } strike && strike.CompanyId == owner && strike.Month == GameMonth &&
            WorldTechnology.HasAcquired(owner, "verified") && !WorldTechnology.HasAcquired(PlayerTechCompany, "verified") &&
            FrontierProject(contested).Proof > proof && FrontierProject(contested).Spent > spent &&
            Snapshot(FrontierProject(parked)) == parkedBefore && Snapshot(Frontiers.Races[0]) == historicalBefore,
            "Shared research settlement preserves the player's paid work and assigns the discovery to its owner");
        GD.Print($"FRONTIER_OWNERSHIP_SETTLED month={GameMonth} strike={ContestedRace().StrikeMonth} owner={owner} proof={FrontierProject(contested).Proof} spent={FrontierProject(contested).Spent}");
        string after = Path.Combine(output, "settled.json");
        string settledRace = Snapshot(ContestedRace());
        string settledPlayer = Snapshot(FrontierProject(contested));
        Check(SaveGame(after) && LoadGame(after) && Snapshot(ContestedRace()) == settledRace &&
            Snapshot(FrontierProject(contested)) == settledPlayer && Snapshot(FrontierProject(parked)) == parkedBefore &&
            Snapshot(Frontiers.Races[0]) == historicalBefore && WorldTechnology.FirstEvidence("frontier.wall.compiler")?.Month == GameMonth,
            "Settled discovery, historical race and both paid projects round-trip");
    }
}
#endif
