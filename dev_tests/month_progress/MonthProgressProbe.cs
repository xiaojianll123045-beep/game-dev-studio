#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class MonthProgressProbe : Node
{
    private const string Scene = "res://dev_tests/month_progress/month_progress.tscn";
    private const ulong Seed = 198001;
    private const string Production = "month.progress.production";
    private const string Economy = "month.progress.economy";
    private const string Saving = "month.progress.saving";

    public override async void _Ready()
    {
        try
        {
            CheckIsolation();
            var game = await StartCareer();
            VerifyMonthProgress(game);
            GD.Print("MONTH_PROGRESS PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"MONTH_PROGRESS FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private void CheckIsolation()
    {
        Check(SceneFilePath == Scene && DisplayServer.GetName() == "headless" &&
            SteamManager.QaIsolationActive && !SteamManager.Initialized, "start via the isolated Debug launcher");
        Check(Guid.TryParse(OS.GetEnvironment("GDT_MONTH_PROGRESS_MVID"), out var mvid) &&
            mvid == typeof(GameManager).Module.ModuleVersionId, "loaded assembly matches launcher MVID");
        string root = StudioSaveLibrary.FullPath("res://.godot/month-progress-qa");
        string profile = Path.GetFullPath(OS.GetEnvironment("APPDATA"));
        string userData = Path.GetFullPath(OS.GetUserDataDir());
        Check(Guid.TryParseExact(Path.GetRelativePath(root, profile), "N", out _) &&
            userData.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
            $"user data must resolve inside a new month-progress profile: {userData}");
        Check(StudioSaveLibrary.List().Count == 0 && !File.Exists(StudioSaveLibrary.FullPath("user://settings_dev.json")),
            "isolated profile has no prior saves or settings");
    }

    private async Task<GameManager> StartCareer()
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
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.EnableIndustryHeadless();
        game.SetIndustryReplaySeed(Seed);
        const string economy = "USA";
        const int year = 1980;
        string region = EconomicRegionCatalog.ForEconomy(economy);
        game.SetCareerOpening(year, region, WorldOpening.For(year).Area(region).StandardCash, economy);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "QA Month Progress";
        game.Paused = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int frame = 0; frame < 300 && (game.AnnualHistory == null || game.Engines.Count == 0); frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(game.IndustryHeadless && game.HasIndustryCampaign && game.HasStudioClock &&
            game.AnnualHistory != null && game.Engines.Count > 0 && game.ReplayStreams?.Seed == Seed &&
            !game.IsIronmanCareer && game.GameMonth == 0 && game.Kernel.Month == 0, "ordinary headless career at M0");
        game.SetStudioClockPaused(true);
        game.SetProcess(false);
        game.CloseAll();
        return game;
    }

    private static void VerifyMonthProgress(GameManager game)
    {
        string[] ring = StudioSaveLibrary.RecoveryPaths();
        Check(ring.Length == 3 && ring[0] == GlobalSettings.GetAutoSavePath() &&
            ring.All(path => path.StartsWith("user://", StringComparison.Ordinal)), "three recovery slots under user://");
        var targets = ring.Select(StudioSaveLibrary.FullPath).ToArray();
        Check(!targets.Any(File.Exists) && StudioSaveLibrary.List().Count == 0, "no saves at M0");
        var details = new List<string>();
        game.MonthDetailProbe = details.Add;
        try
        {
            // M1 would be due at interval 1 if the enable switch were ignored.
            GlobalSettings.AutoSaveIntervalMonths = 1;
            GlobalSettings.AutoSaveEnabled = false;
            CloseAndCheckProgress(game, details, 1, expectedSaves: 0);
            Check(!targets.Any(File.Exists) && StudioSaveLibrary.List().Count == 0, "disabled automatic save leaves M1 empty");

            GlobalSettings.AutoSaveIntervalMonths = 3;
            GlobalSettings.AutoSaveEnabled = true;
            CloseAndCheckProgress(game, details, 2, expectedSaves: 0);
            Check(!targets.Any(File.Exists) && StudioSaveLibrary.List().Count == 0, "three-month interval leaves M2 empty");

            CloseAndCheckProgress(game, details, 3, expectedSaves: 1);
            Check(File.Exists(targets[0]) && !targets.Skip(1).Any(File.Exists),
                "M3 commits the first recovery save with both rotation slots empty");
            var entries = StudioSaveLibrary.List();
            Check(entries.Count == 1 && entries[0] is { Valid: true, Draft: false, Slot: 0 } &&
                StudioSaveLibrary.SamePath(entries[0].Path, ring[0]), "the save library sees exactly one playable automatic save");
            using var save = SaveFileIO.Read(ring[0]);
            Check(!save.RootElement.TryGetProperty("uiPreviousRecoverySlot", out _), "first recovery save has no predecessor");
            SaveFileIO.LoadRoot(save.RootElement, out var clock, out var industry);
            Check(clock.Calendar.IsIndustry && clock.Month == 3 &&
                industry?.Kernel is { Month: 3, Interrupted: false, InFlight: null } && industry.Replay?.Seed == Seed,
                "production reader restores the settled M3 clock, industry kernel, and career seed");
            GD.Print($"MONTH_PROGRESS RECOVERY {ring[0]} month={clock.Month} bytes={new FileInfo(targets[0]).Length}");
        }
        finally { game.MonthDetailProbe = null; }
    }

    private static void CloseAndCheckProgress(GameManager game, List<string> details, int month, int expectedSaves)
    {
        details.Clear();
        game.CloseIndustryHeadlessMonth();
        StudioSaveLibrary.DrainRecoveryWrites();
        string evidence = $"M{month} autosave={GlobalSettings.AutoSaveEnabled} interval={GlobalSettings.AutoSaveIntervalMonths} " +
            $"events=[{string.Join(", ", details.GroupBy(k => k).Select(g => g.Key + "=" + g.Count()))}]";
        GD.Print("MONTH_PROGRESS SAMPLE " + evidence);
        Check(game.GameMonth == month && game.Kernel.Month == month, $"settled career and kernel months: {evidence}");
        int production = details.LastIndexOf(Production);
        int economy = details.LastIndexOf(Economy);
        Check(production >= 0 && economy >= 0, $"headless close emits both phase details: {evidence}");
        Check(details.Count(key => key == Saving) == expectedSaves, $"save progress count is {expectedSaves}: {evidence}");
        if (expectedSaves > 0)
            Check(details.IndexOf(Saving) > Math.Max(production, economy), $"saving follows production and economy: {evidence}");
        GD.Print($"MONTH_PROGRESS {evidence}");
    }

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
#endif
