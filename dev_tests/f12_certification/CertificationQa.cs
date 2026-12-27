#if DEBUG
using System;
using System.IO;
using System.Threading.Tasks;
using Godot;

public partial class CertificationQa : Node
{
    public override async void _Ready()
    {
        int exitCode = 1;
        try
        {
            Require(DisplayServer.GetName() == "headless" && SteamManager.QaIsolationActive && !SteamManager.Initialized,
                "headless Steam QA isolation required");
            string profile = OS.GetEnvironment("APPDATA");
            string relative = Path.GetRelativePath(profile, OS.GetUserDataDir());
            Require(Path.IsPathFullyQualified(profile) && !Path.IsPathRooted(relative) && relative != "." && relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal), "user:// escaped the QA profile");
            GD.Print($"F12_QA START mvid={typeof(GameManager).Module.ModuleVersionId} userDir={OS.GetUserDataDir()}");
            var game = await OpenCareer();
            CertificationPaymentCases.Run(game);
            exitCode = 0;
        }
        catch (Exception error)
        {
            GD.PrintErr($"F12_QA FAIL {error}");
        }
        GetTree().Quit(exitCode);
    }

    private async Task<GameManager> OpenCareer()
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = Array.IndexOf(Loc.LangNames, "en");
        GlobalSettings.FirstLaunchEaNoticeSeen = true;
        GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        Loc.Init();
        GlobalSettings.NewGame = true;
        GlobalSettings.LoadGame = false;
        GlobalSettings.SaveSlot = 1;
        GlobalSettings.CustomSavePath = "";
        StudioSaveLibrary.ActivePath = null;

        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.EnableIndustryHeadless();
        game.SetIndustryReplaySeed(701);
        game.Founder.HasCreated = true;
        game.Paused = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Require(game.Engines.Count > 0 && game.HasIndustryCampaign && game.GameMonth == 0 && game.Kernel.Month == 0 &&
            game.ReplayStreams?.Seed == 701, "fresh seed 701 career did not boot");
        game.SetProcess(false);
        game.Paused = true;
        return game;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
