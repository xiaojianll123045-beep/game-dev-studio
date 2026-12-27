using System;

internal enum IndustryMonthJump { None, Quarter, Budget, Event, Executive }

internal sealed class IndustryMonthClock
{
    internal const int SafetyMonths = 24;
    // Real seconds per simulated month; keep the existing relative pace of the three presets.
    internal const double BaseMonthSeconds = 10;
    private static readonly double[] Intervals = [BaseMonthSeconds, BaseMonthSeconds / 3, BaseMonthSeconds / 10];
    private double _elapsed;
    private int _target;
    private int _start;
    internal int Speed { get; private set; } = 1;
    internal IndustryMonthJump Jump { get; private set; }
    internal bool Jumping => Jump != IndustryMonthJump.None;
    internal float Progress(int month) => Jumping ? Math.Clamp((month - _start) / (float)(_target - _start), 0, 1) : 0;
    internal float MonthFraction => Jumping ? 0 : (float)Math.Clamp(_elapsed / Intervals[Speed - 1], 0, 1);
    internal void SetSpeed(int speed)
    {
        int next = Math.Clamp(speed, 1, Intervals.Length);
        if (next == Speed) return;
        _elapsed *= Intervals[next - 1] / Intervals[Speed - 1];
        Speed = next;
    }
    internal void Stop() { Jump = IndustryMonthJump.None; _elapsed = 0; }
    internal void RestoreFraction(double fraction)
    {
        Stop();
        if (double.IsFinite(fraction)) _elapsed = Math.Clamp(fraction, 0, 1) * Intervals[Speed - 1];
    }

    internal void StartJump(IndustryMonthJump jump, int month)
    {
        Jump = jump;
        _start = month;
        _target = month + (jump switch {
            IndustryMonthJump.Quarter => 3 - month % 3,
            IndustryMonthJump.Budget => 12 - month % 12,
            _ => SafetyMonths
        });
        _elapsed = 0;
    }

    // Each frame may ask for one atomic settlement. Wall time cannot change a career field.
    internal bool Due(double delta)
    {
        if (Jumping) return true;
        double interval = Intervals[Speed - 1];
        _elapsed = Math.Min(2 * interval, _elapsed + Math.Max(0, delta));
        if (_elapsed + 1e-9 < interval) return false;
        _elapsed = Math.Max(0, _elapsed - interval);
        return true;
    }

    internal bool Reached(int month) => Jumping && month >= _target;
}

public partial class GameManager
{
    private readonly IndustryMonthClock _industryClock = new();
    private event Action IndustryMonthPresentation;
    private bool _presentingIndustryMonthClose;
    private bool _monthWaitingForRecovery;
    internal float StudioMonthFraction => HasIndustryCampaign ? _industryClock.MonthFraction : Math.Clamp(MonthProgress, 0, 1);

    private bool IndustryClockBlocked => !HasStudioClock || DuePlayerAcquisition || IndustryKernelHalted ||
        TerminalDefault || MultiplayerMonthCloseBlocked || StudioClockHeld;

    // Only real business / modal holds gate time, never the current lesson.
    private bool IndustryClockHeld => IndustryClockBlocked;

    internal bool StepIndustryMonth() => !IronmanClockBlocked && !MultiplayerMonthCloseBlocked &&
        !AcquisitionCareerStopped && !DuePlayerAcquisition && IndustryMonthSettlement.Step(new IndustryMonthHost(this));

    internal bool AdvanceIndustryOneMonth()
    {
        if (_presentingIndustryMonthClose || !HasIndustryCampaign || IndustryClockHeld) return false;
        _industryClock.Stop();
        return RunPresentedIndustryMonth(false);
    }

    private bool RunPresentedIndustryMonth(bool automatic)
    {
        if (_presentingIndustryMonthClose) return false;
        if (IndustryHeadless || Godot.DisplayServer.GetName() == "headless") return RunIndustryMonthAndPresentResult(automatic);

        _presentingIndustryMonthClose = true;
        try
        {
            ShowIndustryMonthCloseIndicator();
            return RunIndustryMonthAndPresentResult(automatic);
        }
        finally
        {
            FinishMonthPresentationIfReady();
        }
    }

    private void FinishMonthPresentationIfReady()
    {
        if (_monthWaitingForRecovery && StudioSaveLibrary.RecoveryWritePending) return;
        _monthWaitingForRecovery = false;
        _presentingIndustryMonthClose = false;
        HideIndustryMonthCloseIndicator();
    }

    private bool RunIndustryMonthAndPresentResult(bool automatic)
    {
        int before = GameMonth;
        try
        {
            if (!StepIndustryMonth())
            {
                if (IndustryClockBlocked) return false; // Retry after a checkpoint or other hold clears.
                if (GameMonth != before) PauseIndustryClock();
                else _industryClock.Stop(); // Recheck a veto at ordinary cadence.
                return false;
            }
        }
        catch (Exception error)
        {
            PauseIndustryClock();
            Godot.GD.PrintErr($"[MonthClose] Month {before + 1} failed ({(automatic ? "automatic" : "manual")}); current month: {GameMonth}. {error}");
            throw;
        }
        ApplyIndustryMonthEvents(automatic);
        StopIndustryJumpAtDestination();
        IndustryMonthPresentation?.Invoke();
        _hudNeedsFullRefresh = true;
        UpdateStudioClockBar();
        return true;
    }

    private void StopIndustryJumpAtDestination()
    {
        if (_industryClock.Jump == IndustryMonthJump.Executive) { CheckExecutiveSkip(); return; }
        if (_industryClock.Reached(GameMonth) || _industryClock.Jump == IndustryMonthJump.Event &&
            ImportantEventWaiting)
            PauseIndustryClock();
    }

    private void PauseIndustryClock(bool keepMonthFraction = false)
    {
        if (!keepMonthFraction || _industryClock.Jumping) _industryClock.Stop();
        Paused = true;
    }

    internal bool StartIndustryJump(IndustryMonthJump jump)
    {
        if (_presentingIndustryMonthClose || !HasIndustryCampaign || IndustryClockHeld || jump == IndustryMonthJump.None) return false;
        _industryClock.StartJump(jump, GameMonth);
        Paused = false;
        UpdateStudioClockBar();
        return true;
    }

    private (Godot.Button Button, Godot.Key Primary, Godot.Key Alternate, int Language) _lastMonthHint;
    internal int PolishClockDay => _calendar.Start(GameMonth) +
        (int)Math.Floor(_industryClock.MonthFraction * _calendar.MonthLength(GameMonth) + 1e-6);

    private void FrameIndustryClock(double delta)
    {
        var primary = DeskShortcuts.Bindings[DeskShortcuts.Month];
        var alternate = DeskShortcuts.Bindings[DeskShortcuts.AlternateMonth];
        if (Alive(_nextMonthBtn) && _lastMonthHint != (_nextMonthBtn, primary, alternate, Loc.CurrentLang))
        {
            string keys = string.Join(" / ", System.Array.ConvertAll(System.Array.FindAll(new[] { primary, alternate }, key => key != Godot.Key.None), Godot.OS.GetKeycodeString));
            _nextMonthBtn.TooltipText = Loc.Tr("interface.month.step") + (keys.Length > 0 ? $" ({keys})" : "");
            _lastMonthHint = (_nextMonthBtn, primary, alternate, Loc.CurrentLang);
        }
        if (Paused || _presentingIndustryMonthClose) return;
        int before = PolishClockDay;
        if (_industryClock.Due(delta)) RunPresentedIndustryMonth(true);
        else if (!GlobalSettings.MultiplayerCareerSaves)
        {
            int through = PolishClockDay;
            for (int day = before + 1; day <= through; day++)
                _devMgr.AdvanceStagePlanningDay(day);
        }
    }
}
