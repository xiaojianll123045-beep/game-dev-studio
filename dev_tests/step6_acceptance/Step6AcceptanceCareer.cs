using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class Step6AcceptanceCareer : Node
{
    private const int CaptureVersion = 1;
    private const ulong Seed = 42;
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Length != 4 || args[0] is not ("timing" or "audit" or "parity" or "campus") || args[1] is not ("full" or "smoke"))
                throw new InvalidOperationException("Expected <timing|audit|parity|campus> <full|smoke> <output-directory> <run-id>");
            if (args[0] == "campus") await RunCampus(args[2]);
            else await RunCareer(args[0], args[1] == "smoke", args[2], args[3]);
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("STEP6_ACCEPTANCE_ERROR " + error);
            GetTree().Quit(1);
        }
    }

    private async Task<GameManager> NewCareer(bool headless = true)
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = 1;
        Loc.Init();
        GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
        GlobalSettings.LoadGame = false;
        GlobalSettings.CustomSavePath = "";
        StudioSaveLibrary.ActivePath = null;
        GlobalSettings.TutorialCompleted = true;
        GlobalSettings.AutoSaveEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.WindowGuidesEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GD.Seed(Seed);
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        if (headless) game.EnableIndustryHeadless();
        else GlobalSettings.CampusQuality = 0;
        game.SetIndustryReplaySeed(Seed);
        game.Founder.HasCreated = true;
        game.Founder.Name = "Step 6 Founder";
        game.Paused = true;
        await Frame();
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await Frame();
        Require(game.HasStudioClock && game.HasIndustryCampaign && game.GameMonth == 0 && game.Engines.Count > 0 &&
            game.ReplayStreams?.Seed == Seed, "Production career failed to initialize at the expected origin");
        game.CloseAll();
        Loc.SetLang(1);
        game.ResMgr.SetCashDuringPlay(100_000_000, "cash_adjustment");
        return game;
    }

    private async Task RunCareer(string mode, bool smoke, string output, string runId)
    {
        bool audit = mode == "audit", parity = mode == "parity";
        GD.Print($"STEP6_ACCEPTANCE_START run={runId} mode={mode}");
        var game = await NewCareer();
        var checks = audit ? new Step6AcceptanceAudit() : null;
        game.AcceptanceAudit = checks;
        int totalMonths = smoke ? 9 : audit ? 72 : parity ? 345 : 600;
        int requiredActive = smoke || audit ? 0 : 300;
        int sampleStart = requiredActive == 0 ? 1 : 241;
        int serial = 0;

        // Every flushed line survives termination of the Godot process. Keep all journal I/O
        // after the whole-close stopwatch, and use only the original production probe ticks.
        using (var stream = new FileStream(Path.Combine(output, "months.jsonl"), FileMode.CreateNew,
                   System.IO.FileAccess.Write, FileShare.Read))
        using (var journal = new StreamWriter(stream) { AutoFlush = true, NewLine = "\n" })
        {
            journal.WriteLine(JsonSerializer.Serialize(new {
                captureVersion = CaptureVersion, runId, mode, smoke, seed = Seed, startYear = game.CampaignStartYear,
                stopwatchFrequency = Stopwatch.Frequency, totalMonths, sampleStart, requiredActive
            }));
            for (int month = 1; month <= totalMonths; month++)
            {
                int admitted = 0;
                if (requiredActive > 0 && month >= sampleStart)
                {
                    game.EnsureCompetitorPopulation();
                    admitted = game.AdmitScaleCompetitors(requiredActive - game.ScalePopulation().Active, ref serial);
                    Require(game.ScalePopulation().Active >= requiredActive, $"Month {month} failed 300-company setup");
                }
                game.AcceptancePlannerTicks?.Clear();
                game.AcceptancePhaseCount = 0;
                game.AcceptanceStepTicks = 0;
                game.AcceptancePhasePopulation = 0;
                long start = Stopwatch.GetTimestamp();
                game.CloseIndustryHeadlessMonth();
                long closeTicks = Stopwatch.GetTimestamp() - start;
                Require(game.GameMonth == month && game.ScaleClosesAt(month), $"Month {month} did not complete");
                Require(game.AcceptancePhaseCount == 1 && game.AcceptanceStepTicks > 0 && game.AcceptanceStepTicks <= closeTicks,
                    $"Invalid production phase sample at month {month}: count={game.AcceptancePhaseCount}, " +
                    $"Step 6={game.AcceptanceStepTicks} ticks, close={closeTicks} ticks");
                string world = parity && month >= 338 ? game.AcceptanceWorldDigest() : null;
                var row = new Step6AcceptanceMonth(month, game.AcceptanceStepTicks, closeTicks, game.AcceptancePhasePopulation, admitted, world, game.AcceptancePlannerTicks);
                journal.WriteLine(JsonSerializer.Serialize(row));
                if (month % 12 == 0)
                {
                    // Match the existing throughput driver and let deferred scene work drain with the clock paused.
                    game.CloseAll();
                    await Frame();
                }
            }
        }
        if (checks != null)
        {
            string auditPath = Path.Combine(output, "audit.json");
            File.WriteAllText(auditPath + ".tmp", JsonSerializer.Serialize(checks.Result(requireCoverage: !smoke)));
            File.Move(auditPath + ".tmp", auditPath);
        }
        GetTree().CurrentScene = this;
        game.QueueFree();
        await Frame();
        await Frame();
        GD.Print($"STEP6_ACCEPTANCE_CAPTURE run={runId} mode={mode} months={totalMonths}");
    }

    private async Task RunCampus(string output)
    {
        Require(DisplayServer.GetName() != "headless", "Campus probe requires a real rendering backend");
        var game = await NewCareer(headless: false);
        int serial = 0;
        for (int month = 1; month <= 241; month++) {
            if (month == 241)
                game.AdmitScaleCompetitors(300 - game.ScalePopulation().Active, ref serial);
            game.CloseIndustryHeadlessMonth();
            if (month % 12 == 0) {
                game.CloseAll();
                await Frame();
            }
        }
        int active = game.ScalePopulation().Active;
        Require(game.AcceptancePhasePopulation >= 300 && active >= 300, "Campus pressure close did not include 300 companies");
        game.CloseAll();
        var rows = new System.Collections.Generic.List<CampusFrame>();
        for (int quality = 1; quality <= 2; quality++) {
            var viewport = game.AcceptanceCampusView(quality);
            Require(viewport != null, "Production campus SubViewport was not attached");
            await Sample("desktop", quality, viewport);
            Require(game.AcceptanceOpenCampusPanel(), "Production campus panel did not open");
            await Sample("desktop-with-panel", quality, viewport);
            game.CloseAll();
        }
        File.WriteAllText(Path.Combine(output, "campus.json"), JsonSerializer.Serialize(new {
            passed = rows.All(row => row.visible3d > 0) && rows.All(row => row.visible3d + row.shadow3d <= 200),
            month = game.GameMonth, active, activeAtStep6 = game.AcceptancePhasePopulation,
            renderer = RenderingServer.GetCurrentRenderingMethod(), adapter = RenderingServer.GetVideoAdapterName(), rows
        }));
        GetTree().CurrentScene = this;
        game.QueueFree();
        await Frame();

        async Task Sample(string view, int quality, SubViewport viewport)
        {
            for (int frame = 1; frame <= 14; frame++) {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (frame < 5) continue;
                long Count(Viewport source, RenderingServer.ViewportRenderInfoType type, RenderingServer.ViewportRenderInfo item) =>
                    RenderingServer.ViewportGetRenderInfo(source.GetViewportRid(), type, item);
                const RenderingServer.ViewportRenderInfo draw = RenderingServer.ViewportRenderInfo.DrawCallsInFrame;
                rows.Add(new(quality, view, frame - 4,
                    Count(viewport, RenderingServer.ViewportRenderInfoType.Visible, draw),
                    Count(viewport, RenderingServer.ViewportRenderInfoType.Shadow, draw),
                    Count(viewport, RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.ObjectsInFrame),
                    Count(GetTree().Root, RenderingServer.ViewportRenderInfoType.Canvas, draw)));
            }
        }
    }

    private sealed record CampusFrame(int quality, string view, int frame, long visible3d, long shadow3d, long objects3d, long desktop2d);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private sealed record Step6AcceptanceMonth(int month, long stepTicks, long closeTicks, int activeAtStep6, int admitted, string world, System.Collections.Generic.Dictionary<string, long> plannerTicks);
}

public partial class GameManager
{
    internal System.Collections.Generic.Dictionary<string, long> AcceptancePlannerTicks;

    private void Step6AcceptanceProfile(string planner, Action action)
    {
        long start = Stopwatch.GetTimestamp();
        action();
        long ticks = Stopwatch.GetTimestamp() - start;
        (AcceptancePlannerTicks ??= new(StringComparer.Ordinal)).Add(planner, ticks);
    }

    internal string AcceptanceWorldDigest() => IndustryReplayWorld.Hash(BuildSaveJson());

    internal SubViewport AcceptanceCampusView(int quality)
    {
        GlobalSettings.CampusQuality = quality;
        RefreshCampusPresentation();
        return _campusView?.GetChild<SubViewport>(0);
    }

    internal bool AcceptanceOpenCampusPanel()
    {
        OpenCampusWindow("fab");
        return _openPanels.Any(panel => Alive(panel) && panel.Name == "CampusWafer" && panel.IsVisibleInTree());
    }
}
