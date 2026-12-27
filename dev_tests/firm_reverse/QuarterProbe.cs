#if DEBUG
using System;
using Godot;

public partial class QuarterProbe : Node
{
    public override async void _Ready()
    {
        var tree = GetTree();
        try {
            if (!SteamManager.QaIsolationActive || SteamManager.Initialized || DisplayServer.GetName() != "headless" ||
                OS.GetEnvironment("GDT_QA_REVERSE_ENGINEERING_FIXTURE") != "1")
                throw new InvalidOperationException("Isolated headless Debug process required");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.CustomSavePath = "";
            StudioSaveLibrary.ActivePath = null;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.Paused = true;
            GD.Seed(701);
            game.SetIndustryReplaySeed(701);
            game.SetCareerOpening(1980, EconomicRegionCatalog.ForEconomy("USA"), "10000000", "USA");
            game.Founder.HasCreated = true;
            game.Founder.CompanyName = "Reverse QA";
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            tree.Root.AddChild(game);
            tree.CurrentScene = game;
            for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++)
                await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (!game.HasIndustryCampaign || game.Engines.Count == 0) throw new InvalidOperationException("Career did not initialize");
            game.SetProcess(false);
            GD.Print("REVERSE QA RECEIPT " + game.QaReverseEngineeringQuarter(OS.GetEnvironment("GDT_QA_REVERSE_ENGINEERING_BASELINE") == "1"));
            tree.Quit(0);
        } catch (Exception error) {
            GD.PrintErr($"REVERSE QA FAIL {error}");
            tree.Quit(2);
        }
    }
}
#endif
