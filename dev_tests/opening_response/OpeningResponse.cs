#if DEBUG
using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

// Launch under the editor QA profile (GDT_QA_NO_STEAM=1). Keep an external
// process timeout as well: a permanently blocked main thread cannot report frames.
public partial class OpeningResponse : Node
{
    private const int Year = 2010;
    private const ulong Seed = 701;
    private readonly Stopwatch _watch = new();
    private string _phase = "boot";
    private double _lastFrame, _lastReport, _phaseStart, _maxGap, _phaseMax;
    private int _frames, _phaseFrame;
    private double Now => _watch.Elapsed.TotalMilliseconds;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private void Report(string kind)
    {
        using var process = Process.GetCurrentProcess();
        double now = Now;
        _lastReport = now;
        GD.Print(FormattableString.Invariant($"OPENING_RESPONSE {kind} year={Year} seed={Seed} phase={_phase} elapsed_ms={now:F2} phase_ms={now-_phaseStart:F2} frames={_frames} phase_frames={_frames-_phaseFrame} max_gap_ms={_maxGap:F2} phase_max_gap_ms={_phaseMax:F2} peak_working_set_bytes={process.PeakWorkingSet64} working_set_bytes={process.WorkingSet64} managed_bytes={GC.GetTotalMemory(false)}"));
    }

    private void Begin(string phase)
    {
        Report("END");
        _phase = phase;
        _phaseStart = Now;
        _phaseFrame = _frames;
        _phaseMax = 0;
        Report("BEGIN");
    }

    private async Task Frame()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        double now = Now, gap = now - _lastFrame;
        _lastFrame = now;
        _frames++;
        _phaseMax = Math.Max(_phaseMax, gap);
        _maxGap = Math.Max(_maxGap, gap);
        if (now - _lastReport >= 1000) Report("HEARTBEAT");
        if (now - _phaseStart > (_phase == "annual" ? 600000 : 60000))
            throw new TimeoutException(_phase);
    }

    private async Task<T> WaitFor<T>(string name) where T : Node
    {
        while (true)
        {
            await Frame();
            if (GetTree().Root.FindChild(name, true, false) is not T node || node.IsQueuedForDeletion()) continue;
            if (node is Window window && !window.Visible) continue;
            if (node is Control control && !control.IsVisibleInTree()) continue;
            if (node is Button button && button.Disabled) continue;
            return node;
        }
    }

    private void Press(Button button)
    {
        Require(button.IsVisibleInTree() && !button.Disabled, $"Unavailable button in {_phase}");
        double start = Now;
        button.EmitSignal(Button.SignalName.Pressed);
        GD.Print(FormattableString.Invariant($"OPENING_RESPONSE PRESS phase={_phase} dispatch_ms={Now-start:F2}"));
    }

    public override async void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        _watch.Start();
        try
        {
            Require(SteamManager.QaIsolationActive && !SteamManager.Initialized, "Isolated QA profile required");
            GD.Print($"OPENING_RESPONSE PROFILE user={OS.GetUserDataDir()}");
            await Frame();
            GlobalSettings.EnsureLoaded();
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.TutorialCompleted = false;
            Loc.Init();
            Loc.SetLang(0);
            Begin("scene");
            GD.Seed(Seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetIndustryReplaySeed(Seed);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            var opening = await WaitFor<ConfirmationDialog>("CareerOpening");
            var year = await WaitFor<OptionButton>("OpeningYear");
            int index = year.GetItemIndex(Year);
            Require(index >= 0 && !year.IsItemDisabled(index), "2010 unavailable");
            year.Select(index);
            year.EmitSignal(OptionButton.SignalName.ItemSelected, index);
            await Frame();
            Require(year.GetSelectedId() == Year, "Year selection rejected");

            Begin("annual");
            double clicked = Now;
            Press(opening.GetOkButton());
            var progress = await WaitFor<Window>("WorldAnnualProgress");
            Report("PROGRESS");
            var start = await WaitFor<Button>("FounderStart");
            Require(!IsInstanceValid(progress) || !progress.Visible, "History dialog still visible");
            Require(_frames - _phaseFrame >= 2, "Missing history frame heartbeat");

            Begin("founder");
            Press(start);
            var unused = await WaitFor<ConfirmationDialog>("FounderUnusedPointsConfirm");
            Begin("confirm");
            Press(unused.GetOkButton());
            var skip = await WaitFor<Button>("DeclineTutorial");
            Require(game.Founder.HasCreated && game.HasIndustryCampaign && game.CalendarYearAt(0) == Year, "Wrong career");
            Require(game.ReplayStreams?.Seed == Seed, "Replay seed changed");

            Begin("tutorial");
            Press(skip);
            var toggle = await WaitFor<Button>("ToggleTime");
            Require(!IsInstanceValid(skip) || !skip.IsVisibleInTree(), "Tutorial still open");
            Require(game.HasStudioClock, "No operating clock");
            double ready = Now;
            Begin("clock");
            if (!game.Paused)
            {
                Press(toggle);
                await Frame();
                Require(game.Paused, "Pause ignored");
            }
            int month = game.GameMonth;
            float fraction = game.StudioMonthFraction;
            Press(toggle);
            await Frame();
            Require(!game.Paused, "Resume ignored");
            while (game.GameMonth == month && game.StudioMonthFraction <= fraction) await Frame();
            Press(toggle);
            await Frame();
            Require(game.HasStudioClock && game.Paused, "Clock did not pause after advancing");
            GD.Print(FormattableString.Invariant($"OPENING_RESPONSE INTERACTIVE click_to_ready_ms={ready-clicked:F2} click_to_verified_ms={Now-clicked:F2} month={game.GameMonth} fraction={game.StudioMonthFraction:R}"));
            GetTree().CurrentScene = this;
            game.QueueFree();
            for (int i=0; i<12; i++) await Frame();
            Report("PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"OPENING_RESPONSE ERROR phase={_phase} {error}");
            try { Report("FAIL"); }
            finally { GetTree().Quit(1); }
        }
    }
}
#endif

