#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class FabEntryProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            Require(SceneFilePath == "res://dev_tests/fab_entry/FabEntryProbe.tscn" &&
                SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless",
                "requires the isolated headless Debug scene");
            Require(Guid.TryParse(OS.GetEnvironment("GDT_FAB_ENTRY_QA_MVID"), out var mvid) &&
                mvid == typeof(GameManager).Module.ModuleVersionId, "loaded assembly differs from the launcher lock");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            string[] args = OS.GetCmdlineUserArgs();
            bool coverage = args.Length == 4 && args[3] == "coverage";
            bool r34 = args.Length == 4 && args[3] == "r34";
            bool staffing = args.Length == 4 && args[3] == "staffing";
            bool revenue = args.Length == 4 && args[3] == "revenue";
            bool approval = args.Length == 4 && args[3] == "approval";
            Require(args.Length == 3 || coverage || r34 || staffing || revenue || approval, "expected -- <opening year> <seed> <months> [coverage|r34|staffing|revenue|approval]");
            int year = int.Parse(args[0]);
            ulong seed = ulong.Parse(args[1]);
            int months = int.Parse(args[2]);
            Require(WorldOpening.Years.Contains(year) && months >= (approval ? 9 : staffing ? 1 : revenue ? 4 : 5), "unsupported year or insufficient months");
            GD.Seed(seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(seed);
            string region = EconomicRegionCatalog.ForEconomy("USA");
            game.SetCareerOpening(year, region, WorldOpening.For(year).Area(region).StandardCash, "USA");
            game.Founder.HasCreated = true;
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 300 && (game.AnnualHistory == null || game.Engines.Count == 0); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Require(game.HasIndustryCampaign && game.HasStudioClock && game.Engines.Count > 0 && game.GameMonth == 0 &&
                game.Kernel.Month == 0 && game.ReplayStreams?.Seed == seed, "formal M0 career did not open");
            game.SetStudioClockPaused(true);
            game.SetProcess(false);
            game.CloseAll();
            string[] missing = approval ? game.ProbeFabEntryApproval() : revenue ? game.ProbeFabEntryRevenue() : staffing ? game.ProbeFabEntryStaffing() :
                coverage ? game.ProbeFabEntryCoverage(months) : game.ProbeFabEntryR34(months);
            string label = approval ? "FAB APPROVAL" : revenue ? "FAB REVENUE" : staffing ? "FAB STAFFING" : coverage ? "FAB ENTRY SAVE" : "FAB R34";
            GD.Print(missing.Length == 0 ? $"{label} PASS" : $"{label} INCOMPLETE {string.Join(",", missing)}");
            GetTree().Quit(missing.Length == 0 ? 0 : 2);
        }
        catch (Exception error)
        {
            GD.PrintErr($"FAB ENTRY FAIL {error}");
            GetTree().Quit(1);
        }
    }

    internal static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
#endif
