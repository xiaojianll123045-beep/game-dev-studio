using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class MonthControlsCareer : Node
{
    private const int ControlMonths = 60;
    private const int ScaleMonths = 600;
    private const int PressureStart = 241;
    private const int TargetCompanies = 300;
    private const ulong Seed = 42;
    private string output;
    private object controlResult, scaleResult;
    private readonly List<string> controlHashes = new();
    private readonly List<object> scaleMonths = new();
    private int scaleWarmupPeak;
    private bool acceptBeta1Performance;
    private int scaleExitCode;
    private bool failed;
    private string mode;
    private GameManager controlManual;

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            Require(args.Length == 2 || args.Length == 3 && args[2] == "accept-beta1-performance",
                "Usage: <output-directory> <all|controls|scale|campus-persistence> [accept-beta1-performance]");
            acceptBeta1Performance = args.Length == 3;
            output = args[0]; mode = args[1];
            Directory.CreateDirectory(output);
            if (mode is "all" or "controls" or "campus-persistence") {
                var game = await NewCareer(true);
                game.CheckCampusPersistence(output);
                await Release(game);
            }
            if (args[1] is "all" or "controls") {
                var campusGame=await NewCareer(true);
                campusGame.ControlBlueprintTransactions();await Release(campusGame);
                await RunTutorialClock();
                CheckClockRates();
                await RunContinuousClock();
                await RunPlayerLoadPause();
                GameManager.CheckedStep6Months = 0;
                GameManager.CheckSettledStep6Books = true;
                try { await RunControls(); }
                finally { GameManager.CheckSettledStep6Books = false; }
                Require(GameManager.CheckedStep6Months == 2 * ControlMonths, "Step 6 settled-book invariant missed a month");
                GD.Print($"CONTROL_STEP6_BOOKS_PASS months={GameManager.CheckedStep6Months}");
            }
            if (args[1] is "all" or "scale") await RunScale();
            scaleResult = args[1] == "controls" ? null : scaleResult;
            WriteResult();
            if (scaleExitCode != 0) { GD.PrintErr("MONTH_CONTROLS_BUDGET_FAIL total>100us or Step6>=10000us"); GetTree().Quit(scaleExitCode); return; }
            GD.Print("MONTH_CONTROLS_PASS");
            GetTree().Quit();
        }
        catch (Exception exception)
        {
            GD.PrintErr("MONTH_CONTROLS_FAIL "+exception);
            failed = true;
            if (mode == "controls") controlResult = new {passed=false,error=exception.ToString()};
            else scaleResult = new {passed=false,error=exception.ToString()};
            WriteResult(); GetTree().Quit(1);
        }
    }

    private void WriteResult()
    {
        var result = new {passed=!failed && scaleExitCode==0, controls=controlResult, scale=scaleResult};
        File.WriteAllText(Path.Combine(output,"result.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
    }

    private async Task<GameManager> NewCareer(bool headless)
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = 1;
        Loc.Init();
        GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
        GlobalSettings.LoadGame = false;
        GlobalSettings.CustomSavePath = "";
        StudioSaveLibrary.ActivePath = null;
        GlobalSettings.TutorialCompleted = true;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GD.Seed(Seed);
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        if (headless) game.EnableIndustryHeadless();
        game.SetIndustryReplaySeed(Seed);
        game.Founder.Name = "Month Controls Founder";
        game.Founder.HasCreated = true;
        game.Paused = true;
        await Frame();
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int i=0; i<180 && game.Engines.Count==0; i++) await Frame();
        Require(game.HasStudioClock && game.GameMonth==0 && game.Engines.Count>0 && game.ReplayStreams?.Seed==Seed,
            "New career did not initialize with the requested replay seed");
        // The fixture skips the founder screen, which normally saves the same name on the employee.
        game.GetNode<EmployeeManager>("EmployeeManager").Employees.Single(employee => employee.IsFounder).Name = game.Founder.Name;
        game.Paused = true;
        game.CloseAll();
        game.GetNode<TutorialManager>("TutorialManager").SkipAll();
        game.ControlDismissTutorial();
        game.ControlRefreshPresentation();
        game.CloseAll();
        Loc.SetLang(1);
        game.ResMgr.SetCashDuringPlay(100_000_000, "cash_adjustment");
        return game;
    }

    private async Task RunTutorialClock()
    {
        foreach (bool manual in new[] { false, true })
        {
            var game = await NewCareer(true);
            var tutorial = game.GetNode<TutorialManager>("TutorialManager");
            tutorial.ResetTutorial();
            Require(!game.AdvanceIndustryOneMonth() && !game.StartIndustryJump(IndustryMonthJump.Quarter),
                "Intro must prevent both manual settlement and calendar jumps");
            tutorial.FinishIntroStep(TutorialManager.Chapter.Resources);
            game.ControlChooseTutorialRate();
            Require(tutorial.Current == TutorialManager.Chapter.Pause && game.ControlClockSpeed == 2 && game.Paused,
                "Choosing a real taskbar speed must advance to pause practice");
            game.ControlToggleTutorialClock();
            game.ControlFrameClock(1);
            Require(!game.Paused && game.GameMonth == 0 && tutorial.Current == TutorialManager.Chapter.Pause,
                "The pause lesson must demonstrate the running state without settling a month");
            game.ControlToggleTutorialClock();
            Require(game.Paused && tutorial.Current == TutorialManager.Chapter.Contract && !game.AdvanceIndustryOneMonth(),
                "Clicking Pause must open the contract lesson and wait for a signed contract");

            game.ControlSignTutorialContract();
            Require(tutorial.Current == TutorialManager.Chapter.Contract && !tutorial.FirstContractDelivered,
                "The advance payment must not complete the contract lesson");
            if (manual) Require(game.AdvanceIndustryOneMonth(), "Next month could not settle the tutorial contract");
            else
            {
                game.ControlToggleTutorialClock();
                game.ControlFrameClock(5);
            }
            Require(tutorial.Current == TutorialManager.Chapter.Plan && tutorial.FirstContractDelivered && game.Paused && game.GameMonth == 1 &&
                game.ResMgr.Cashbook.Any(row => row.ReasonKey == "cashbook.tx.contract_final" && row.Detail == "Tutorial test contract"),
                "The first delivery must book the final payment, pause, and open the project lesson");
            game.ControlFrameClock(5);
            Require(game.GameMonth == 1 && !game.AdvanceIndustryOneMonth(),
                "The clock must wait while the player plans the first project");
            await Release(game);
        }
        GD.Print("CONTROL_TUTORIAL_CLOCK_PASS");
    }

    private async Task Release(GameManager game)
    {
        GetTree().CurrentScene = this;
        game.QueueFree();
        await Frame(); await Frame();
    }

    private static void CheckClockRates()
    {
        var clock = new IndustryMonthClock();
        double[] expected = [10, 10d / 3, 1];
        for (int speed = 1; speed <= expected.Length; speed++)
        {
            clock.SetSpeed(speed);
            Require(clock.Speed == speed && !clock.Due(expected[speed - 1] - .001) && clock.Due(.001) && !clock.Due(0),
                $"Wrong interval for industry speed {speed}");
        }
        clock.SetSpeed(1);
        Require(!clock.Due(5) && clock.MonthFraction == .5f, "Half-month progress missing");
        clock.SetSpeed(3);
        Require(clock.MonthFraction == .5f && !clock.Due(.499) && clock.Due(.001) && clock.MonthFraction == 0,
            "Speed change lost progress or rollover failed to reset it");
        Require(GameManager.StudioElapsedMonths(10, 1) == 1 && GameManager.StudioElapsedMonths(5, 2) == 1 &&
            GameManager.StudioElapsedMonths(10, .5f) == .5f, "Wrong legacy base or relative speed");
        clock.StartJump(IndustryMonthJump.Quarter, 0);
        Require(clock.Due(0) && !clock.Reached(2) && clock.Reached(3), "Jump depended on ordinary speed");
        GD.Print("CONTROL_CLOCK_RATE_PASS industry_seconds=10,10/3,1 legacy_seconds=10");
    }

    private async Task RunPlayerLoadPause()
    {
        var game = await NewCareer(false);
        try
        {
            string slot = Path.Combine(Path.GetFullPath(output), "player-load-pause.json");
            const float partialDay = .02f;
            game.MonthProgress = partialDay;
            int savedDay = game.SettledBusinessDays;
            Require(game.ControlWriteLoadFixture(slot), "Could not write partial-day slot");
            Require(game.StartIndustryJump(IndustryMonthJump.Quarter), "Could not set up running reload");
            Require(game.ControlReadLoadFixture(slot) && !game.Paused && game.ControlClockJumping,
                "Internal load changed live playback intent");
            Require(!game.ApplySaveSlot(slot + ".missing", false) && !game.Paused && game.ControlClockJumping,
                "Failed player load changed live playback intent");
            game.SetStudioMultiplier(1);
            game.ControlFrameClock(5);
            Require(game.StudioMonthFraction == .5f && game.ControlMonthMeterIs(.5f), "Displayed bar did not reach half month");
            game.SetStudioMultiplier(2);
            Require(game.StudioMonthFraction == .5f && game.ControlMonthMeterIs(.5f), "Displayed bar jumped when changing speed");
            game.ControlFrameClock(3.25 - 5d / 3);
            float beforePause = game.StudioMonthFraction;
            game.SetStudioClockPaused(true);
            game.ControlFrameClock(5);
            Require(beforePause > .95f && game.StudioMonthFraction == beforePause, "Manual pause did not freeze month progress");
            Require(game.ControlMonthMeterIs(beforePause), "Displayed bar changed while paused");
            game.SetStudioClockPaused(false);
            Require(game.GameMonth == 0 && !game.Paused, "Could not preload a partial wall-clock interval");
            Require(game.ApplySaveSlot(slot, false) && game.Paused && !game.ControlClockJumping && game.StudioTimeRate == 2,
                "Player load did not pause at the selected speed");
            await Frame(); await Frame();
            game.ControlFrameClock(5);
            Require(game.Paused && game.GameMonth == 0 && game.MonthProgress == partialDay && game.SettledBusinessDays == savedDay && game.StudioMonthFraction == 0,
                "Player load advanced the restored clock before resume");
            Require(game.ControlMonthMeterIs(0), "Displayed bar inherited old wall-clock progress");
            game.ControlToggleTutorialClock();
            Require(!game.Paused && game.StudioTimeRate == 2, "Resume did not preserve selected speed");
            game.ControlFrameClock(.08);
            Require(game.GameMonth == 0, "Resume inherited elapsed wall time from before the load");
            game.ControlFrameClock(10d / 3 - .08);
            Require(game.GameMonth == 1 && game.ScaleClosesAt(1) && game.ControlMonthMeterIs(0),
                "Resume did not advance from the loaded month or reset its bar");
            GD.Print("CONTROL_PLAYER_LOAD_PAUSE_PASS partial_day=true speed=2 internal=true failed=true");
        }
        finally { await Release(game); }
    }

    private async Task RunContinuousClock()
    {
        var game = await NewCareer(false);
        string oldPath = GlobalSettings.CustomSavePath;
        int oldInterval = GlobalSettings.AutoSaveIntervalMonths;
        bool oldAutoSave = GlobalSettings.AutoSaveEnabled;
        bool oldReportPopups = GlobalSettings.ReportPopupsEnabled;
        bool oldQuarterReports = game.ControlQuarterReportsEnabled;
        try
        {
            GlobalSettings.CustomSavePath = Path.Combine(Path.GetFullPath(output), $"continuous-clock-{Guid.NewGuid():N}.json");
            GlobalSettings.AutoSaveIntervalMonths = 3;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.ReportPopupsEnabled = true;
            game.ControlSetQuarterReports(true);
            string autosave = GlobalSettings.GetAutoSavePath();
            game.ControlSetSpeed(3);
            game.SetStudioClockPaused(false);
            Require(!game.Paused && !game.ControlClockJumping, "Could not start ordinary playback: " + game.ControlClockBlocker());
            for (int month = 1; month <= 13; month++)
            {
                if (month == 6) game.ControlSetQuarterReports(false);
                if (month == 9) game.ControlSetQuarterReports(true);
                game.ControlFrameClock(1);
                Require(game.GameMonth == month && game.ScaleClosesAt(month) && !game.Paused && !game.ControlClockJumping,
                    $"Ordinary playback did not continue at month {month}: {game.ControlClockBlocker()}");
                if (month % 3 == 0)
                {
                    Require(SaveFileIO.Inspect(autosave, out _, out _), $"Unreadable autosave at month {month}");
                    using var saved = SaveFileIO.Read(autosave);
                    Require(SavedStudioClock.Read(saved.RootElement).Month == month, $"Autosave is not for month {month}");
                }
            }

            Require(game.AdvanceIndustryOneMonth() && game.GameMonth == 14 && !game.Paused, "Single step lost the running intent");
            game.ControlFrameClock(1);
            Require(game.GameMonth == 15 && !game.Paused, "Playback did not continue after single step");
            game.SetStudioClockPaused(true);
            Require(game.AdvanceIndustryOneMonth() && game.GameMonth == 16 && game.Paused, "Single step lost the manual pause intent");
            game.ControlFrameClock(5);
            Require(game.GameMonth == 16, "Clock restarted after a paused single step");
            GD.Print("CONTROL_CONTINUOUS_CLOCK_PASS ordinary=13 quarter=3 year=12 autosave=3,6,9,12 step=running,paused");
        }
        finally
        {
            game.ControlSetQuarterReports(oldQuarterReports);
            GlobalSettings.ReportPopupsEnabled = oldReportPopups;
            GlobalSettings.AutoSaveEnabled = oldAutoSave;
            GlobalSettings.AutoSaveIntervalMonths = oldInterval;
            GlobalSettings.CustomSavePath = oldPath;
            await Release(game);
        }
    }

    private async Task RunControls()
    {
        var manual = await NewCareer(true); controlManual=manual;
        var manualHashes = new string[ControlMonths+1];
        manualHashes[0] = manual.IndustryWorldHash();
        for (int month=1; month<=ControlMonths; month++)
        {
            manual.CloseIndustryHeadlessMonth();
            Require(manual.ScaleClosesAt(month),$"Manual month {month} incomplete");
            ControlAcknowledge(manual);
            manual.ControlRefreshPresentation();
            manualHashes[month] = manual.IndustryWorldHash();
            if (month==3 || month==59) File.WriteAllBytes(Path.Combine(ProjectSettings.GlobalizePath("user://"),$"manual-{month}.world"),IndustryReplayWorld.Canonical(manual.ControlSaveJson()));
            if (month==59) File.WriteAllBytes(Path.Combine(ProjectSettings.GlobalizePath("user://"),"manual-3.world"),IndustryReplayWorld.Canonical(manual.ControlSaveJson()));
        }
        await Release(manual);

        var player = await NewCareer(false);
        Require(player.IndustryWorldHash()==manualHashes[0],"Different career origins");
        for (int year=0; year<5; year++)
        {
            Require(player.StartIndustryJump(IndustryMonthJump.Budget),$"Could not start Budget jump at {player.GameMonth}: {player.ControlClockBlocker()}");
            player.ControlSetSpeed(3);
            Require(player.ControlClockSpeed==3,"3x was not applied");
            for (int frame=0; frame<180 && player.GameMonth<(year+1)*12; frame++)
            {
                player.ControlFrameClock(.5);
                int month = player.GameMonth;
                Require(player.ScaleClosesAt(month),$"Clock month {month} incomplete");
                ControlAcknowledge(player);
                player.ControlRefreshPresentation();
                string hash = player.IndustryWorldHash();
                if (hash!=manualHashes[month]) { SaveControlDivergence(month,player,hash,manualHashes[month]); throw new InvalidOperationException($"CONTROL_DIVERGENCE month={month} manual={manualHashes[month]} clock={hash}"); }

                controlHashes.Add(hash);
                ControlAcknowledge(player);
                GD.Print($"CONTROL_MONTH {month} {hash}");
                if (month==(year+1)*12) { Require(player.Paused,"Clock did not stop at budget boundary"); break; }
                if (player.Paused) { ControlAcknowledge(player); Require(player.StartIndustryJump(IndustryMonthJump.Budget),$"Cannot resume after month {month}: {player.ControlClockBlocker()}"); player.ControlSetSpeed(3); }
            }
            Require(player.GameMonth==(year+1)*12,$"Clock stopped early at month {player.GameMonth}");
        }
        controlResult = new {passed=true,months=ControlMonths,mode="IndustryMonthClock 3x + Budget jump",hashes=controlHashes,equal=controlHashes.Count==ControlMonths};
        await Release(player);
    }

    private async Task RunScale()
    {
        var baseline = await MeasureScale(true,null);
        var measured = await MeasureScale(false,baseline);
        var pressure = measured.Where(m=>m.Month>=PressureStart).ToArray();
        var playerPressure = baseline.Where(m=>m.Month>=PressureStart).ToArray();
        long total = pressure.Sum(m=>m.CloseTicks), step = pressure.Sum(m=>m.StepTicks);
        int n = pressure.Length;
        double totalUs = total*1e6/Stopwatch.Frequency/n;
        double stepUs = step*1e6/Stopwatch.Frequency/n;
        bool hashesEqual=baseline.Select(m=>m.Hash).SequenceEqual(measured.Select(m=>m.Hash));
        object Summary(IReadOnlyCollection<ScaleSample> rows) => new {months=rows.Count,
            totalUs=rows.Sum(m=>m.CloseTicks)*1e6/Stopwatch.Frequency/rows.Count,
            step6Us=rows.Sum(m=>m.StepTicks)*1e6/Stopwatch.Frequency/rows.Count,
            minActive=rows.Min(m=>m.Active),peakActive=rows.Max(m=>m.Active),
            totalDuration=DurationStatistics(rows.Select(m=>m.CloseTicks)),
            step6Duration=DurationStatistics(rows.Select(m=>m.StepTicks)),
            totalAllocationBytes=rows.Average(m=>m.CloseAllocated),step6AllocationBytes=rows.Average(m=>m.StepAllocated)};
        object Monthly(IEnumerable<ScaleSample> rows) => rows.Select(m=>new{m.Month,
            closeUs=m.CloseTicks*1e6/Stopwatch.Frequency,step6Us=m.StepTicks*1e6/Stopwatch.Frequency,
            closeAllocatedBytes=m.CloseAllocated,step6AllocatedBytes=m.StepAllocated,m.Active,m.Admitted,m.Hash}).ToArray();
        bool meetsTimingTargets = totalUs <= 100 && (decimal)step * 1_000_000 < 10_000m * Stopwatch.Frequency * n;
        scaleMonths.Add(new {mode="headless-manual",acceptanceRange=$"{PressureStart}-{ScaleMonths}",months=n,
            totalUs,stepUs,pass=hashesEqual&&(meetsTimingTargets||acceptBeta1Performance),
            meetsTimingTargets,acceptBeta1Performance,allMonths=Summary(measured),pressureMonths=Summary(pressure),
            stopwatchFrequency=Stopwatch.Frequency,stages=ScaleMeter.Stages,monthsJson=Monthly(measured)});
        scaleMonths.Add(new {mode="player-3x-budget",months=baseline.Count,hashesEqual,
            allMonths=Summary(baseline),pressureMonths=Summary(playerPressure),monthsJson=Monthly(baseline)});
        scaleResult = scaleMonths;
        GD.Print(FormattableString.Invariant($"SCALE_RESULT range={PressureStart}-{ScaleMonths} months={n} active>={pressure.Min(m=>m.Active)} totalUs={totalUs:F3} step6Us={stepUs:F3} budgets=total<=100us,step6<10000us meetsTimingTargets={meetsTimingTargets} acceptBeta1Performance={acceptBeta1Performance}"));
        if (!meetsTimingTargets && !acceptBeta1Performance) scaleExitCode = 2;
    }

    private static object DurationStatistics(IEnumerable<long> ticks)
    {
        long[] samples = ticks.Order().ToArray();
        double Microseconds(double value) => value * 1e6 / Stopwatch.Frequency;
        double Percentile(double percentile) => Microseconds(samples[(int)Math.Ceiling(percentile * samples.Length) - 1]);
        double median = (samples[(samples.Length - 1) / 2] + samples[samples.Length / 2]) / 2.0;
        return new {medianUs=Microseconds(median),p95Us=Percentile(.95),p99Us=Percentile(.99),maxUs=Microseconds(samples[^1])};
    }

    private async Task<List<ScaleSample>> MeasureScale(bool player,List<ScaleSample> reference)
    {
        var game = await NewCareer(!player);
        var crew = game.GetNode<EmployeeManager>("EmployeeManager");
        var rows = new List<ScaleSample>(ScaleMonths);
        int serial = 0;
        for (int month=1; month<=ScaleMonths; month++)
        {
            if (month == 480) {
                game.CheckScaleCampusLayout(output, player, "before-hire");
                Require(crew.HireEmployee(crew.GenerateRecruit()), "Month 480 hire failed");
            }
            int admitted=0;
            if (month>=PressureStart)
            {
                game.EnsureCompetitorPopulation();
                admitted = game.AdmitScaleCompetitors(TargetCompanies-game.ScalePopulation().Active,ref serial);
                Require(game.ScalePopulation().Active>=TargetCompanies,$"Only {game.ScalePopulation().Active} active companies after admission");
                if (month==PressureStart) GD.Print($"SCALE_PROGRESS mode={(player?"player":"headless")} month={month} admitted={admitted} active={game.ScalePopulation().Active}");
            }
            if (player && !game.ControlClockJumping)
            {
                Require(game.StartIndustryJump(IndustryMonthJump.Budget),$"Player scale clock blocked before month {month}: {game.ControlClockBlocker()}");
                game.ControlSetSpeed(3);
            }
            ScaleMeter.Reset();
            long allocationStart = GC.GetAllocatedBytesForCurrentThread();
            long begin = Stopwatch.GetTimestamp();
            if (player) game.ControlFrameClock(.5);
            else game.CloseIndustryHeadlessMonth();
            long close = Stopwatch.GetTimestamp()-begin;
            long closeAllocated = GC.GetAllocatedBytesForCurrentThread() - allocationStart;
            long step = ScaleMeter.Elapsed;
            ScaleMeter.EndMonth();
            Require(step>0 && step<=close,$"Invalid Step 6 timing at {month}");
            Require(game.GameMonth==month && game.ScaleClosesAt(month),$"Month {month} not completed");
            ControlAcknowledge(game);
            int active = game.ScalePopulation().Active;
            if (month>=PressureStart)
            {
                // Hold the observed close at scale: deterministic refill after, never inside, the measured month.
                admitted += game.AdmitScaleCompetitors(TargetCompanies-active,ref serial);
                active = game.ScalePopulation().Active;
                Require(active>=TargetCompanies,$"Active population dropped to {active} at month {month}");
            }
            scaleWarmupPeak = Math.Max(scaleWarmupPeak,active);
            game.ControlRefreshPresentation();
            if(player && month==1) game.ControlCampusDecorations();
            if (month == 480) game.CheckScaleCampusLayout(output, player, "after-close");
            string hash = game.IndustryWorldHash();
            var row = new ScaleSample(month,close,step,closeAllocated,ScaleMeter.Allocated,active,hash,admitted);
            if (reference!=null && row.SimulationKey()!=reference[month-1].SimulationKey())
                throw new InvalidOperationException($"SCALE_DIVERGENCE month={month} expected={reference[month-1]} actual={row}");
            rows.Add(row);
            if (month%12==0) { game.CloseAll(); await Frame(); }
            if (month==PressureStart || month%120==0) GD.Print($"SCALE_PROGRESS mode={(player?"player":"headless")} month={month} active={active}");
        }
        await Release(game);
        return rows;
    }

    private static string FindDifference(JsonElement left,JsonElement right,string path="")
    {
        if (left.ValueKind!=right.ValueKind) return path;
        if (left.ValueKind==JsonValueKind.Object)
        {
            foreach (var property in left.EnumerateObject())
            {
                if (!right.TryGetProperty(property.Name,out var other)) return path+"/"+property.Name+" (missing)";
                string difference=FindDifference(property.Value,other,path+"/"+property.Name);
                if (difference!=null) return difference;
            }
            return left.EnumerateObject().Count()!=right.EnumerateObject().Count()?path+" (property count)":null;
        }
        if (left.ValueKind==JsonValueKind.Array)
        {
            var a=left.EnumerateArray().ToArray(); var b=right.EnumerateArray().ToArray();
            if (a.Length!=b.Length) return path+" (array count)";
            for (int i=0;i<a.Length;i++) { string difference=FindDifference(a[i],b[i],path+"/[]"); if (difference!=null) return difference; }
            return null;
        }
        return left.GetRawText()==right.GetRawText()?null:path;
    }
    private void SaveControlDivergence(int month,GameManager player,string actual,string expected)
    {
        string path = ProjectSettings.GlobalizePath("user://");
        Directory.CreateDirectory(path);
        File.WriteAllBytes(Path.Combine(path,$"clock-{month}.world"),IndustryReplayWorld.Canonical(player.ControlSaveJson()));
        string manualPath=Path.Combine(path,$"manual-{month}.world"),clockPath=Path.Combine(path,$"clock-{month}.world");
        if (!File.Exists(manualPath) && IsInstanceValid(controlManual)) File.WriteAllBytes(manualPath,IndustryReplayWorld.Canonical(controlManual.ControlSaveJson()));
        foreach (var item in player.ControlInboxDescription()) GD.Print("CONTROL_CLOCK_INBOX "+item);
        foreach (var item in controlManual.ControlInboxDescription()) GD.Print("CONTROL_MANUAL_INBOX "+item);
        if (File.Exists(manualPath))
        {
            using var a=JsonDocument.Parse(File.ReadAllBytes(manualPath)); using var b=JsonDocument.Parse(File.ReadAllBytes(clockPath));
            GD.Print("CONTROL_FIRST_DIFFERENCE "+FindDifference(a.RootElement,b.RootElement));
        }
        GD.Print($"CONTROL_DIVERGENCE_SNAPSHOT {clockPath} {actual} expected={expected}");
    }
    private static void ControlAcknowledge(GameManager game)
    {
        // Apply the same inbox policy to both deterministic replay paths.
        game.ControlAcknowledgeInbox();
        game.CloseAll();
    }
    private static void Require(bool condition,string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

internal sealed record ScaleSample(int Month,long CloseTicks,long StepTicks,long CloseAllocated,long StepAllocated,int Active,string Hash,int Admitted)
{
    internal string SimulationKey() => $"{Month}|{Active}|{Hash}|{Admitted}";
}

public partial class GameManager
{
    internal void CheckCampusPersistence(string directory)
    {
        static void Check(bool ok, string reason) { if (!ok) throw new InvalidOperationException("Campus persistence: " + reason); }
        const string campaign = "industryCampaign", sim = "campus_spatial_summary_sim", scene = "campus_3d_scene_layout_cosmetic";
        const string furnitureSlot = "Office/0/0";
        string slot = Path.Combine(directory, "campus-slot.json"), legacySlot = Path.Combine(directory, "campus-inline-beta1.json");
        CloseIndustryHeadlessMonth();
        int checkpointMonth = GameMonth;
        var floor = Estate.Open(CR, "NA", "Studio", GameMonth, 1, true, PayCampus);
        var labFloor = Estate.Open(CR, "NA", "Games", GameMonth, 1, true, PayCampus, floor);
        var polygon = new CampusRoom(CampusUse.Office, 0, 0, 8, 6, 6, true, [new(0,0), new(6,0), new(8,6), new(0,6)]);
        Check(Estate.Install(CR, floor, polygon, GameMonth, 1, PayCampus), "polygon office");
        Check(Estate.Install(CR, floor, new(CampusUse.Amenity, 0,8,6,6,3), GameMonth, 1, PayCampus), "second installation");
        Check(Estate.Install(CR, labFloor, new(CampusUse.Lab, 0,8,8,6,4) { FacilityId = "scope_lab" }, GameMonth, 1, PayCampus), "separate floor lab");
        var interior = new CampusInterior { Facade = "wood", WarmLight = true };
        interior.Walls.Add(new(18,1,21,3,2.75f));
        interior.Props.Add(new("plant",18,10,13));
        interior.MovedFurniture.Add(new(furnitureSlot,12,3,37.5f));
        interior.GalleryProps.Add(new("art",6,4,17));
        var legacyInteriors = JsonSerializer.SerializeToNode(new Dictionary<int, CampusInterior> { [floor.Id] = interior });
        Industry.CampusInteriors[floor.Id] = RoomLayout(floor, interior);
        Industry.CampusInteriors[labFloor.Id] = RoomLayout(labFloor, null);
        // Low-level installs in this fixture bypass the production commit notification.
        // Complete the transaction before checkpointing so a load does not allocate a room ID.
        CampusChanged();
        Check(floor.Rooms[0].WorkplaceRoomId > 0, "office workplace identity at checkpoint");
        CampusProp RestoredDesk() => Industry.CampusInteriors[floor.Id].GeneratedRooms
            .SelectMany(room => room.Pieces).SingleOrDefault(piece => piece.Kind == furnitureSlot);
        string floorKey = floor.Id.ToString(CultureInfo.InvariantCulture);
        string nativeEstate = JsonSerializer.Serialize(Estate), nativeScene = JsonSerializer.Serialize(Industry.CampusInteriors);
        var stats = Estate.Evaluate(CR,"Studio",8);
        double book = Estate.Book(CR,18);
        Check(SaveGame(slot) && SaveFileIO.Inspect(slot, out _, out _), "save and inspect");
        byte[] rawBytes = File.ReadAllBytes(slot);
        using var savedSlot = SaveFileIO.Read(slot);
        string raw = savedSlot.RootElement.GetRawText(), hash = IndustryReplayWorld.Hash(raw);
        var saved = JsonObject.Create(savedSlot.RootElement);
        JsonNode SimFloor(JsonNode root) => root[campaign][sim]["Floors"].AsArray().Single(f => (int)f["Id"] == floor.Id);
        JsonNode Room(JsonNode root) => SimFloor(root)["Rooms"][0]["Room"];
        JsonNode Shapes(JsonNode root) => root[campaign][scene]["Rooms"][floorKey];
        var room = Room(saved).AsObject();
        Check(room.Select(p => p.Key).ToHashSet().SetEquals(["Use","Units","Door","area"]) && (int)room["area"] == 42, "actual polygon area and simulation fields");
        Check(Shapes(saved)[0].AsObject().Select(p => p.Key).ToHashSet().SetEquals(["X","Z","Width","Depth","Outline"]) &&
            (int)saved[campaign][scene]["Version"] == 1 && !saved[campaign].AsObject().ContainsKey("custom_blueprint_package"), "footprint and exchange boundary");
        Check(hash == IndustryWorldHash(), "disk and running world hash");
        var inline = saved.DeepClone();
        inline[campaign][sim] = JsonNode.Parse(nativeEstate);
        inline[campaign][scene] = legacyInteriors.DeepClone();
        File.WriteAllText(legacySlot, inline.ToJsonString());
        Check(IndustryReplayWorld.Hash(inline.ToJsonString()) == hash, "inline beta1 and split projection");
        var inlineRelocated = inline.DeepClone();
        SimFloor(inlineRelocated)[nameof(CampusFloor.Parcel)] = 2;
        SimFloor(inlineRelocated)[nameof(CampusFloor.Corridors)] = JsonSerializer.SerializeToNode(new[] { new CampusCorridor(10, 0, 2, 6) });
        Check(IndustryReplayWorld.Hash(inlineRelocated.ToJsonString()) == hash, "inline parcel and corridor geometry are layout-only");
        SimFloor(inlineRelocated)[nameof(CampusFloor.PassageFitouts)] = JsonSerializer.SerializeToNode(new[] { new CampusCapitalWork(GameMonth, 1) });
        Check(IndustryReplayWorld.Hash(inlineRelocated.ToJsonString()) != hash, "inline passage investment affects hash");

        // An actual layout edit moves every polygon vertex as well as its bounding box.
        CloseIndustryHeadlessMonth();
        string uninterrupted = IndustryWorldHash();
        var shifted = saved.DeepClone();
        var footprint = Shapes(shifted)[0];
        footprint["X"] = 1;
        shifted[campaign][scene]["Rooms"][labFloor.Id.ToString(CultureInfo.InvariantCulture)][0]["FacilityId"] = "thermal_chamber";
        foreach (var point in footprint["Outline"].AsArray()) point["X"] = (double)point["X"] + 1;
        // Exercise furniture migration even when old overrides are inside a split-layout save.
        var style = legacyInteriors[floorKey].DeepClone();
        shifted[campaign][scene]["Interiors"][floorKey] = style;
        string labKey = labFloor.Id.ToString(CultureInfo.InvariantCulture);
        shifted[campaign][scene]["Interiors"].AsObject().Remove(labKey);
        style["Walls"][0]["Height"] = 3.25;
        style["MovedFurniture"][0]["Angle"] = 91;
        style["Props"][0]["X"] = 19;
        string movedSlot = Path.Combine(directory, "campus-shifted.json");
        File.WriteAllText(movedSlot, shifted.ToJsonString());
        Check(LoadGame(movedSlot) && Estate.Floors.Single(f => f.Id == floor.Id).Rooms[0].Room.X == 1 &&
            Estate.Floors.Single(f => f.Id == labFloor.Id).Rooms[0].Room.FacilityId == "thermal_chamber" &&
            Industry.CampusInteriors[floor.Id].Walls.Single().Height == 3.25f &&
            Industry.CampusInteriors[floor.Id].Props.Single().X == 19 &&
            RestoredDesk() is { X: 12, Z: 3, Angle: 91 }, "load edited coordinates and migrate furniture");
        if (IndustryWorldHash() != hash) {
            File.WriteAllBytes(Path.Combine(directory,"campus-before.world"), IndustryReplayWorld.Canonical(raw));
            File.WriteAllBytes(Path.Combine(directory,"campus-restored.world"), IndustryReplayWorld.Canonical(BuildSaveJson()));
        }
        Check(IndustryWorldHash() == hash, "layout-only world hash");
        Check(Estate.Evaluate(CR,"Studio",8) == stats, "layout-only economics");
        var moreSeats = saved.DeepClone();
        Room(moreSeats)["Units"] = 7;
        var repriced = saved.DeepClone();
        SimFloor(repriced)["Rooms"][0]["Fitout"] = (double)SimFloor(repriced)["Rooms"][0]["Fitout"] + 1;
        Check(IndustryReplayWorld.Hash(moreSeats.ToJsonString()) != hash && IndustryReplayWorld.Hash(repriced.ToJsonString()) != hash, "capacity and capital affect hash");
        var newWorkplaceId = saved.DeepClone();
        SimFloor(newWorkplaceId)["Rooms"][0][nameof(CampusInstallation.WorkplaceRoomId)] = floor.Rooms[0].WorkplaceRoomId + 1;
        var advancedWorkplaceCounter = saved.DeepClone();
        var workplace = advancedWorkplaceCounter["workplace"];
        workplace["NextRoom"] = (int)workplace["NextRoom"] + 1;
        Check(IndustryReplayWorld.Hash(newWorkplaceId.ToJsonString()) != hash &&
            IndustryReplayWorld.Hash(advancedWorkplaceCounter.ToJsonString()) != hash, "workplace identity and allocator affect hash");

        string currentHash = IndustryWorldHash();
        void Reject(string why, Action<JsonNode> corrupt)
        {
            var bad = saved.DeepClone(); corrupt(bad);
            using var doc = JsonDocument.Parse(bad.ToJsonString());
            try { SaveFileIO.LoadRoot(doc.RootElement, out _, out _); }
            catch (JsonException) { return; }
            throw new InvalidOperationException("Corrupt campus slot accepted: " + why);
        }
        Reject("missing shape", n => Shapes(n).AsArray().RemoveAt(0));
        Reject("overlapping rooms with valid areas", n => Shapes(n)[1]["Z"] = 0);
        Reject("orphan floor", n => n[campaign][scene]["Rooms"]["999"] = new JsonArray());
        Reject("different area", n => Room(n)["area"] = 48);
        Reject("duplicate geometry", n => Room(n)["X"] = 0);
        Reject("missing units", n => Room(n).AsObject().Remove("Units"));
        Reject("missing origin X", n => Shapes(n)[0].AsObject().Remove("X"));
        Reject("facility with another use", n => Shapes(n)[0]["FacilityId"] = "canteen");
        Reject("unknown layout version", n => n[campaign][scene]["Version"] = 2);
        var inconsistent = saved.DeepClone();
        Room(inconsistent)["area"] = 47;
        try { SaveFileIO.WriteAtomic(slot, inconsistent.ToJsonString()); }
        catch (JsonException) { }
        Check(File.ReadAllBytes(slot).SequenceEqual(rawBytes) && IndustryWorldHash() == currentHash, "bad area preserves disk slot and live world");

        var nextHashes = new List<string>();
        foreach (var path in new[]{slot,legacySlot,movedSlot}) {
            Check(LoadGame(path) && IndustryWorldHash() == hash, "world hash on load: " + Path.GetFileName(path));
            if (path != movedSlot) Check(JsonSerializer.Serialize(Estate) == nativeEstate && JsonSerializer.Serialize(Industry.CampusInteriors) == nativeScene &&
                Estate.Evaluate(CR,"Studio",8) == stats && Estate.Book(CR,18) == book, "runtime scene, operations and books round-trip");
            if (path == legacySlot) {
                Check(RestoredDesk() is { X: 12, Z: 3, Angle: 37.5f }, "migrate inline furniture coordinates and angle");
                string migrated = Path.Combine(directory,"campus-migrated.json");
                Check(SaveGame(migrated), "rewrite beta1");
                using var migratedSlot = SaveFileIO.Read(migrated);
                var rewritten = JsonObject.Create(migratedSlot.RootElement);
                Check(JsonNode.DeepEquals(rewritten[campaign][sim],saved[campaign][sim]) && JsonNode.DeepEquals(rewritten[campaign][scene],saved[campaign][scene]), "canonical migrated payloads");
            }
            CloseIndustryHeadlessMonth();
            Check(GameMonth == checkpointMonth + 1, "resume monthly simulation");
            nextHashes.Add(IndustryWorldHash());
        }
        Check(nextHashes.All(h => h == uninterrupted), "uninterrupted month versus normal, legacy and layout-only resumes");
        var repo = new DirectoryInfo(directory);
        const string fixture = "dev_tests/industry_beta1/IndustryFrontierOrigin.json";
        while (repo != null && !File.Exists(Path.Combine(repo.FullName,fixture))) repo = repo.Parent;
        Check(repo != null && LoadGame(Path.Combine(repo.FullName,fixture)) && Estate.Floors is [{Id:1, Rooms.Count:0}] && Industry.CampusInteriors.Count == 0,
            "archived pre-campus beta1 save initializes its garage");
        Check(SaveGame(Path.Combine(directory,"campus-upgraded-garage.json")), "resave archived beta1 garage");
        File.WriteAllText(Path.Combine(directory,"campus-evidence.json"), JsonSerializer.Serialize(new {
            checkpointMonth, hash, uninterrupted, resumed=nextHashes, polygonArea=42, boundingBoxArea=48,
            rejectionCases=9, atomicSlotPreserved=true, legacyFixture=fixture
        },new JsonSerializerOptions{WriteIndented=true}));
        GD.Print($"CAMPUS_PERSISTENCE_PASS hash={hash} next={nextHashes[0]}");
    }
    internal void ControlBlueprintTransactions()
    {
        void Check(bool value,string why){if(!value)throw new InvalidOperationException("Campus: "+why);}
        var home=Estate.Open(CR,"NA","Studio",GameMonth,1,true,PayCampus);
        var upper=Estate.Open(CR,"NA","Studio",GameMonth,1,true,PayCampus,home);
        Check(Estate.Install(CR,home,new(CampusUse.Office,0,0,6,6,6),GameMonth,1,PayCampus),"base room");
        Check(Estate.Install(CR,upper,new(CampusUse.Lab,0,8,8,6,4),GameMonth,1,PayCampus),"upper lab");
        _campusFloor=home.Id;
        for(int i=0;i<3;i++){
            _blueprintScope=i;var bp=MakeBlueprint(home);
            var dest=Estate.Open(CR,"NA","Studio",GameMonth,1,true,PayCampus);_campusFloor=dest.Id;
            float before=_res.Money;int floors=Estate.Floors.Count;
            Check(PlaceBlueprint(bp,dest,false,out double quote) && _res.Money==before && Estate.Floors.Count==floors,"preview must not mutate state");
            Check(PlaceBlueprint(bp,dest,true,out double charge) && quote==charge && Math.Abs(before-_res.Money-charge)<16,"one debit per blueprint");
            if(i==0) Check(PlaceBlueprint(bp,dest,true,out _) && dest.Rooms.Count==2 && !dest.Rooms[0].Room.Intersects(dest.Rooms[1].Room),"room edge snapping");
            if(i==1) Check(!PlaceBlueprint(bp,dest,true,out _),"occupied floor");
            if(i==2){var wrong=bp with {Floors=[bp.Floors[0],new([new(CampusUse.Lab,0,0,1000,40,7)],new())]};
                before=_res.Money;floors=Estate.Floors.Count;
                Check(!PlaceBlueprint(wrong,dest,true,out _) && before==_res.Money && Estate.Floors.Count==floors,"invalid last floor rolls back entire building");}
            _campusFloor=home.Id;
        }
        GD.Print("CAMPUS_BLUEPRINT_PASS room, floor, building, preview, snap, invalid final floor");
    }
    internal void ControlCampusDecorations()
    {
        var garage = Estate.Floors.Single(floor => floor.Id == 1);
        var style = CampusGalleryInterior(garage, edit: true);
        for (int n = 0; n < 50; n++)
            style.GalleryProps.Add(new("art", 1 + 2 * (n % 10), 1 + 2 * (n / 10), n * 7));
        var plant = new CampusProp("plant", 7, 1.5f, 0);
        var furniture = CampusFurniture(garage, style);
        var spaces = garage.Spaces();
        if (!CampusLayoutAccess.FitsPiece(CR, style, plant, furniture, rooms: spaces) ||
            !CampusLayoutAccess.Walkable(CR, spaces, style.Walls, furniture.Concat(style.Props).Append(plant)))
            throw new InvalidOperationException("Scale office decoration could not be placed by the normal build tool");
        style.Props.Add(plant);
        if (!CheckFreeGeometry(style)) throw new InvalidOperationException("Invalid scale cosmetic placement");
        GlobalSettings.CampusQuality = 0;
    }

    internal void CheckScaleCampusLayout(string directory, bool player, string phase)
    {
        using var saved = JsonDocument.Parse(CampusPersistence.WriteCampaign(Industry));
        var restored = CampusPersistence.ReadCampaign(saved.RootElement);
        var garage = restored.Campus.Floors.Single(floor => floor.Id == 1);
        var style = RoomLayout(garage, restored.CampusInteriors.GetValueOrDefault(garage.Id));
        if (style.GalleryProps.Count != (player ? 50 : 0) ||
            style.Props.Count(prop => prop.Kind == "plant" && prop.X == 7 && prop.Z == 1.5f) != (player ? 1 : 0) ||
            !CheckFittedInterior(garage, style))
            throw new InvalidOperationException($"Invalid scale campus layout {phase} (player={player})");
        var furniture = CampusFurniture(garage, style);
        var spaces = garage.Spaces();
        var routes = new CampusLayoutAccess.DeskRoutes(CR, garage.Id, spaces, style.Walls,
            furniture.Select(CampusPieces.WorkstationFootprint).Concat(style.Props));
        var computerSeats = OfficeSeats().Select(seat => seat.Id).ToHashSet(StringComparer.Ordinal);
        for (int index = 0; index < style.GeneratedRooms.Count; index++) {
            var room = style.GeneratedRooms[index];
            if (!room.ManagedOffice) continue;
            if (room.Pieces.Length != garage.Rooms[index].Room.Capacity(CR) ||
                room.Pieces.Where((desk, n) => desk.Kind != $"Office/{room.Slot}/{n}" ||
                    !computerSeats.Contains($"floor/{garage.Id}/{room.Slot}/{n}") ||
                    !routes.ChairApproach(CampusPieces.WorkstationFootprint(desk), out _)).Any())
                throw new InvalidOperationException($"Managed office {room.Slot} has a missing, blocked or unserviceable desk");
            if (room.Pieces.Length > 0 && CampusGeneratedLayout.Edit(style, room.Pieces[0], null))
                throw new InvalidOperationException("The furniture tool removed a functional desk from a managed office");
        }
        var floors = restored.Campus.Floors.Select(floor => new { floor.Id, floor.Tier, floor.Rent, floor.Rooms });
        string mode = player ? "player" : "headless";
        File.WriteAllText(Path.Combine(directory, $"scale-480-{mode}-{phase}-layout.json"),
            JsonSerializer.Serialize(new { GameMonth, floors, gallery = style.GalleryProps, decorations = style.Props, furniture },
                new JsonSerializerOptions { WriteIndented = true }));
    }

    internal string ControlClockBlocker() => !HasStudioClock ? "studio" : IndustryKernelHalted ? "kernel" :
        PauseMenuHoldsClock ? "pause-menu" : ImportantEventWaiting ? "important-event "+string.Join(";",_studioEvents.Where(e=>e.NeedsAttention).Select(e=>$"{e.Key}|{e.ShortTitle}|options={e.Options.Length}|industry={e.IndustrySource?.Kind}/{e.IndustrySource?.Detail}")) : ReadingPageTutorial ? "reading" :
        _tutorialOfferOpen || _tutorialOfferPending ? "tutorial-offer" :
        IsAnyModalOpen ? "modal" : IsExpandedSheet(_saveLoadPanel) ? "save" : OfficeBuilding ? "office" : TerminalDefault ? "terminal" : "none";
    internal void ControlRefreshPresentation() { if (IndustryHeadless) RefreshIndustryHeadlessInbox(); else UpdateStudioClockBar(); }
    internal string[] ControlInboxDescription() => _studioEvents.Select(e=>$"key={e.Key}; announced={e.Announced}; open={_openStudioEvent==e}; window={_studioEventDetail != null}; options={e.Options.Length}; tone={e.Tone}; kind={e.IndustrySource?.Kind}").ToArray();
    internal string ControlSaveJson() => BuildSaveJson();
    internal void ControlAcknowledgeInbox()
    {
        foreach (var item in _studioEvents.Where(e => e.NeedsAttention || ShouldPauseForStudioEvent(e)).ToArray())
        {
            if (!_studioEvents.Contains(item) || item.Valid?.Invoke() == false) continue;
            bool choose = ShouldPauseForStudioEvent(item) || item.Options.Length > 0 &&
                (item.Key?.StartsWith("black_swan:", StringComparison.Ordinal) == true ||
                 item.Key?.StartsWith("resignation:", StringComparison.Ordinal) == true ||
                 item.Key?.StartsWith("training-pay:", StringComparison.Ordinal) == true);
            if (choose)
            {
                // Use the same real option and business effects in headless and rendered replay.
                var option = item.Options.FirstOrDefault(o => o.Available?.Invoke() != false);
                if (option == null || option.Apply?.Invoke() != true)
                    throw new InvalidOperationException("Replay option unavailable: " + item.Key);
                _studioEvents.Remove(item);
                CloseStudioEventDetail();
                StudioMessagesChanged();
            }
            else
            {
                // Review the receipt, not the proposal: leave pending business facts untouched.
                item.Announced = true;
                if (_openStudioEvent == item) CloseStudioEventDetail();
            }
        }
    }
    internal void ControlDismissTutorial()
    {
        if (IsInstanceValid(_tutorialMask)) _tutorialMask.Hide();
        _tutorialOfferOpen = _tutorialOfferPending = false;
    }
    internal bool ControlMonthMeterIs(float fraction)
    {
        ControlRefreshPresentation();
        return IsInstanceValid(_monthMeter) && _monthMeter.IsVisibleInTree() &&
            Mathf.IsEqualApprox(_monthMeter.Size.X, StudioClockMeterWidth * fraction);
    }
    internal bool ControlWriteLoadFixture(string path) => SaveGame(path);
    internal bool ControlReadLoadFixture(string path) => LoadGame(path);
    internal void ControlFrameClock(double delta) => FrameIndustryClock(delta);
    internal void ControlToggleTutorialClock() => ToggleStudioClock();
    internal void ControlChooseTutorialRate() => ChooseStudioRate(1);
    internal void ControlSignTutorialContract() => _teamMgr.StartPrepaidContract(_teamMgr.Teams[0], new OutsourceContract
    {
        Name = "Tutorial test contract", Difficulty = OutsourceDifficulty.Easy, Payment = 20000,
        PrimarySkill = SkillType.Program, MinSkillLevel = 1, RequiredMonths = 1, PenaltyRate = .2f, ExpReward = 5
    });
    internal bool ControlClockJumping => _industryClock.Jumping;
    internal int ControlClockSpeed => _industryClock.Speed;
    internal void ControlSetSpeed(int speed) => _industryClock.SetSpeed(speed);
    internal bool ControlQuarterReportsEnabled => _monthEvents.IsAmberEnabled(IndustryMonthEventCategory.Quarter);
    internal void ControlSetQuarterReports(bool enabled) => _monthEvents.SetAmber(IndustryMonthEventCategory.Quarter, enabled);
}
