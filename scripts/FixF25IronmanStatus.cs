using System;
using System.Collections.Generic;
using System.Diagnostics;

internal sealed record IronmanSaveStatus(DateTimeOffset? LastCheckpoint, int ConsecutiveFailures, bool Pending,
    bool MonthPending, string Message, string RetryBlock)
{
    internal decimal RetryCost => 0m;
}

internal sealed class IronmanSaveHealth
{
    internal const int PauseAfterFailures = 3;
    internal const int SlowWriteSeconds = 5;
    internal DateTimeOffset? LastCheckpoint { get; private set; }
    internal int Failures { get; private set; }
    internal long CommittedTick { get; private set; } = -1;
    private long _observedTick = -1;

    internal void Restore(long tick, long? savedAt)
    {
        CommittedTick = _observedTick = tick;
        if (savedAt is > 0) LastCheckpoint = DateTimeOffset.FromUnixTimeMilliseconds(savedAt.Value);
    }

    internal void Record(long tick, bool ok, long savedAt = 0)
    {
        if (ok && savedAt > 0 && tick > CommittedTick)
        {
            LastCheckpoint = DateTimeOffset.FromUnixTimeMilliseconds(savedAt);
            CommittedTick = tick;
        }
        if (tick < _observedTick) return;
        _observedTick = tick;
        Failures = ok ? 0 : Failures + 1;
    }
}

public partial class GameManager
{
    private readonly IronmanSaveHealth _ironmanHealth = new();
    private bool _ironmanWarning;
    private long? _ironmanPendingSince;
    private long? _ironmanMonthSaveTick;
    private bool _ironmanMonthWaiting;
    private bool _ironmanPrecloseSaveFailed;
    private List<Action> _ironmanMonthEffects;

    private bool IronmanWriteDelayed => _ironmanPendingSince is long start && _ironmanWriter?.Busy == true &&
        Stopwatch.GetElapsedTime(start).TotalSeconds >= IronmanSaveHealth.SlowWriteSeconds;
    private bool IronmanAutosaveBlocked => _ironmanHealth.Failures >= IronmanSaveHealth.PauseAfterFailures || IronmanWriteDelayed;
    private bool IronmanClockBlocked => IsIronmanCareer &&
        (_ironmanLeaving || _ironmanPrecloseSaveFailed || _ironmanMonthWaiting || IronmanAutosaveBlocked);

    internal IronmanSaveStatus ReadIronmanSaveStatus()
    {
        bool pending = _ironmanWriter?.Busy == true;
        string message = _ironmanHealth.Failures > 0 ? Loc.Tr("fix.f25.save_failed") :
            IronmanWriteDelayed ? Loc.Tr("fix.f25.save_delayed") : null;
        return new(_ironmanHealth.LastCheckpoint, _ironmanHealth.Failures, pending, _ironmanMonthWaiting,
            message, CanClickIronmanSave ? null : Loc.Tr("fix.f25.save_unavailable"));
    }

    internal bool RetryIronmanCheckpoint()
    {
        if (!CanClickIronmanSave) return false;
        ClickIronmanSave();
        return true;
    }

    private void RefreshIronmanHealth()
    {
        if (_ironmanWriter?.Busy != true) _ironmanPendingSince = null;
        bool warning = IronmanAutosaveBlocked || _ironmanMonthWaiting && _ironmanHealth.Failures > 0;
        if (!warning) { _ironmanWarning = false; return; }
        if (_ironmanWarning) return;
        _ironmanWarning = true;
        var status = ReadIronmanSaveStatus();
        if (!IndustryHeadless) ShowToast(Loc.Tr("ironman.mode"), status.Message, DeskGold);
    }

    private void DrainIronmanResults()
    {
        if (_ironmanWriter != null)
            foreach (var result in _ironmanWriter.TakeResults())
            {
                if (result.Error != null) Godot.GD.PushWarning($"[IRONMAN] Save: {result.Error}");
                _ironmanHealth.Record(result.Tick, result.Ok, result.SavedAt);
                if (result.Ok) _ironmanPrecloseSaveFailed = false;
                if (result.Wrote) RememberIronmanSave();
                if (result.Ok && !result.Wrote) _ironmanCadence.NoteIdle();
                _ironmanCadence.Record(result, Stopwatch.GetTimestamp());
            }
        RefreshIronmanHealth();
        if (_ironmanMonthSaveTick is long tick && _ironmanHealth.CommittedTick >= tick)
        {
            var effects = _ironmanMonthEffects;
            _ironmanMonthWaiting = false;
            _ironmanMonthSaveTick = null;
            _ironmanMonthEffects = null;
            if (effects != null) foreach (var effect in effects) effect();
            if (_industryClock.Jumping) StopIndustryJumpAtDestination();
        }
        PublishDurableIronmanAwards();
    }
}
