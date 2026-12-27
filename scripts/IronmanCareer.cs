using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class GameManager
{
    private sealed class IronmanClick(Task<bool> write, long started)
    {
        internal readonly Task<bool> Write = write;
        internal readonly long Started = started;
        internal bool TimedOut;
    }

    private readonly List<IronmanClick> _ironmanClicks = new();
    private readonly List<Button> _ironmanSaveButtons = new();
    private bool _ironmanRecoveryNotice;
    private string IronmanCompanyCaption => IsIronmanCareer ? Loc.TrF("ironman.entry", Founder.CompanyName) : Founder.CompanyName;
    private readonly IronmanSaveCadence _ironmanCadence = new();
    private IronmanWriter _ironmanWriter;
    private IronmanJournal.Recovery _ironmanRecovery;
    private long _ironmanTick, _ironmanLastSave;
    private string _ironmanValidatedJson;
    private bool _ironmanRemembered, _ironmanLeaving;
    internal bool IsIronmanCareer { get; private set; }
    internal bool IsIronmanLocked => IsIronmanCareer;
    private bool CanCheckpointIronman => IsIronmanCareer && _careerInitialized && Founder.HasCreated &&
        !_closingMonth && !_savingGame && !_careerDeleteInProgress && StudioSaveLibrary.IsIronmanPath(StudioSaveLibrary.ActivePath);
    private bool CanClickIronmanSave => CanCheckpointIronman && !_ironmanLeaving &&
        !_ironmanClicks.Any(click => !click.TimedOut);

    private bool EnableIronmanOpening()
    {
        if (_careerInitialized || GlobalSettings.LoadGame || GlobalSettings.MultiplayerCareerSaves) return false;
        try
        {
            StudioSaveLibrary.ActivePath = StudioSaveLibrary.CreateIronman(StudioSaveLibrary.ActivePath);
            IsIronmanCareer = true;
            GlobalSettings.InitializeCareerDifficulty(GlobalSettings.Difficulty.Hard);
            return true;
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        {
            GD.PushWarning($"[IRONMAN] Opening: {error.Message}");
            return false;
        }
    }

    private void RestoreIronmanCareer(string path, JsonElement root, IronmanJournal.Recovery recovery)
    {
        if (!IronmanJournal.HasMarker(root)) return;
        if (GlobalSettings.MultiplayerCareerSaves) throw new System.IO.InvalidDataException("Ironman is a single-player career");
        if (!StudioSaveLibrary.IsIronmanPath(path)) throw new System.IO.InvalidDataException("Open the ironman career directory");
        IsIronmanCareer = true;
        _ironmanRecovery = recovery;
        _ironmanRecoveryNotice = recovery?.Interrupted == true;
        _ironmanTick = recovery?.Tick ?? 0;
        _ironmanHealth.Restore(_ironmanTick, recovery?.SavedAt);
        RestoreIronmanAwards(root);
        GlobalSettings.InitializeCareerDifficulty(GlobalSettings.Difficulty.Hard);
    }

    private Task<bool> QueueIronmanSave(bool force)
    {
        if (!CanCheckpointIronman) return Task.FromResult(false);
        _savingGame = true;
        long tick = ++_ironmanTick;
        try
        {
            var timer = Stopwatch.StartNew();
            ModAPI.FireHooks(ModAPI.GameHook.OnSaveGame);
            string json = BuildSaveJson();
            using var data = JsonDocument.Parse(json);
            if (json != _ironmanValidatedJson)
            {
                ValidateIronmanSnapshot(data.RootElement);
                _ironmanValidatedJson = json;
            }
            var sections = IronmanJournal.Split(data.RootElement);
            string mods = JsonSerializer.Serialize(ModManager.LoadedMods.Where(ModManager.IsEnabled)
                .Select(m => (m.Id, m.Version)).OrderBy(m => m.Id, StringComparer.Ordinal)
                .Select(m => new { m.Id, m.Version }));
            if (_ironmanWriter == null)
            {
                var journal = new IronmanJournal(StudioSaveLibrary.FullPath(StudioSaveLibrary.ActivePath), null);
                if (_ironmanRecovery != null) journal.Resume(_ironmanRecovery);
                _ironmanRecovery = null;
                _ironmanWriter = new IronmanWriter(journal);
            }
            _ironmanLastSave = Stopwatch.GetTimestamp();
            _ironmanPendingSince ??= _ironmanLastSave;
            return _ironmanWriter.Submit(new IronmanJournal.Snapshot(sections, tick, mods, timer.Elapsed.TotalMilliseconds), force);
        }
        catch (Exception error)
        {
            GD.PushWarning($"[IRONMAN] Snapshot: {error.Message}");
            _ironmanHealth.Record(tick, false);
            RefreshIronmanHealth();
            _ironmanLastSave = Stopwatch.GetTimestamp();
            return Task.FromResult(false);
        }
        finally { _savingGame = false; }
    }

    private void UpdateIronmanSaves()
    {
        if (!IsIronmanCareer) return;
        DrainIronmanResults();
        long now = Stopwatch.GetTimestamp();
        bool finishedManual = false;
        for (int i = _ironmanClicks.Count - 1; i >= 0; i--)
        {
            var click = _ironmanClicks[i];
            if (click.Write.IsCompleted)
            {
                bool ok = click.Write.Result;
                if (ok || !click.TimedOut) ShowIronmanSaveResult(ok);
                _ironmanClicks.RemoveAt(i);
                finishedManual = true;
            }
            else if (!click.TimedOut && Stopwatch.GetElapsedTime(click.Started, now).TotalSeconds >= 5) // 数值稿 §9.1
            {
                click.TimedOut = true;
                ShowIronmanSaveResult(false);
            }
        }
        if (finishedManual) _ironmanLastSave = now;
        RefreshIronmanButtons();
        if (!CanCheckpointIronman || _ironmanLeaving || _ironmanClicks.Count != 0 || _ironmanWriter?.Busy == true) return;
        if (_ironmanLastSave == 0 || Stopwatch.GetElapsedTime(_ironmanLastSave, now).TotalSeconds >= _ironmanCadence.Interval)
            _ = QueueIronmanSave(force: _ironmanMonthWaiting || _ironmanPrecloseSaveFailed);
    }

    private void RememberIronmanSave()
    {
        if (_ironmanRemembered || _careerDeleteInProgress) return;
        _ironmanRemembered = true;
        GlobalSettings.RememberPlayedSave(StudioSaveLibrary.ActivePath);
    }

    private void ClickIronmanSave()
    {
        if (CanClickIronmanSave)
        {
            long started = Stopwatch.GetTimestamp();
            _ironmanClicks.Add(new IronmanClick(QueueIronmanSave(force: true), started));
        }
        RefreshIronmanButtons();
    }

    private void RefreshIronmanButtons()
    {
        U07RefreshSave();
        _ironmanSaveButtons.RemoveAll(button => !IsInstanceValid(button) || button.IsQueuedForDeletion());
        foreach (var button in _ironmanSaveButtons) button.Disabled = !CanClickIronmanSave;
    }

    private void ShowIronmanSaveResult(bool success) => ShowToast(Loc.Tr("interface.save.quick"),
        Loc.Tr(success ? "ironman.saved" : "save.write_failed"), success ? DeskTeal : DeskGold);

    private bool FlushIronman(bool force)
    {
        // These boundary callers must remain in the same scene and must not advance the simulation until committed.
        bool ok = QueueIronmanSave(force).GetAwaiter().GetResult();
        DrainIronmanResults();
        return ok;
    }

    private async void LeaveIronman(Action leave)
    {
        if (_careerDeleteInProgress) return;
        if (!IsIronmanCareer || !Founder.HasCreated) { leave(); return; }
        if (_ironmanLeaving || !CanCheckpointIronman) return;
        _ironmanLeaving = true;
        bool saved;
        try { saved = await QueueIronmanSave(force: true); }
        finally { _ironmanLeaving = false; }
        if (!IsInsideTree()) return;
        if (saved)
        {
            DrainIronmanResults();
            leave();
        }
        else ShowIronmanSaveResult(false);
    }

    private async void SaveIronmanOnFocusExit()
    {
        if (!CanCheckpointIronman || _ironmanLeaving) return;
        bool ok = await QueueIronmanSave(force: true);
        if (ok && IsInsideTree()) RememberIronmanSave();
    }

    private void BindIronmanFocusSave()
    {
        var window = GetTree().Root;
        window.FocusExited += SaveIronmanOnFocusExit;
        TreeExiting += () => window.FocusExited -= SaveIronmanOnFocusExit;
    }
}
