#if DEBUG
using System;
using Godot;

public partial class F13ComponentKitProbe : Node
{
    private const string Scene = "res://dev_tests/f13_component_kit/f13_component_kit.tscn";

    public override async void _Ready()
    {
        try
        {
            if (SceneFilePath != Scene || !SteamManager.QaIsolationActive || DisplayServer.GetName() != "headless")
                throw new InvalidOperationException("Launch the isolated Debug headless F13 scene");
            if (!Guid.TryParse(OS.GetEnvironment("GDT_F13_COMPONENT_KIT_QA_MVID"), out var expected) ||
                expected != typeof(GameManager).Module.ModuleVersionId)
                throw new InvalidOperationException("Loaded assembly does not match the F13 launcher lock");

            GlobalSettings.EnsureLoaded();
            Loc.Init();
            GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;

            const int year = 1980;
            const ulong seed = 198010;
            GD.Seed(seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(seed);
            game.SetCareerOpening(year, "NA", WorldOpening.For(year).Area("NA").StandardCash, "USA");
            game.Founder.HasCreated = game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 300 && (game.Engines.Count == 0 || !game.HasStudioClock || game.AnnualHistory == null); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!game.HasIndustryCampaign || !game.HasStudioClock || game.Engines.Count == 0 || game.AnnualHistory == null ||
                game.GameMonth != 0 || game.CampaignStartYear != year || game.ReplayStreams?.Seed != seed)
                throw new InvalidOperationException("F13 requires a completed production M0 opening");
            game.SetStudioClockPaused(true);
            game.SetProcess(false);

            game.VerifyF13ComponentKitRegression();
            game.VerifyF13RivalConsignmentRegression();
            GD.Print("F13_COMPONENT_KIT PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"F13_COMPONENT_KIT FAIL {error}");
            GetTree().Quit(1);
        }
    }
}
#endif
