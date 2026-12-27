using System;
using System.Collections.Generic;
using Godot;

public partial class GameManager
{
    private readonly struct StudioMonthHost(GameManager game) : IStudioMonthHost
    {
        bool IStudioMonthHost.MultiplayerCareerSaves => GlobalSettings.MultiplayerCareerSaves;
        bool IStudioMonthHost.MultiplayerCloseBlocked =>
            StudioMultiplayer.Instance is not { IsHost: true, State.Phase: StudioMatchPhase.Office } || game.OfficeNeedsSave;
        bool IStudioMonthHost.GameOver => game._gameOver;
        bool IStudioMonthHost.TerminalDefault => game.TerminalDefault;
        bool IStudioMonthHost.HasIndustryCampaign => game.HasIndustryCampaign;
        int IStudioMonthHost.GameMonth
        {
            get => game.GameMonth;
            set
            {
                game.GameMonth = value;
                game.ApplyCareerDifficultyAtMonthStart();
            }
        }
        float IStudioMonthHost.MonthProgress { set => game.MonthProgress = value; }
        StudioCalendar IStudioMonthHost.Calendar => game._calendar;
        int IStudioMonthHost.SettledBusinessDays => game._settledBusinessDays;
        void IStudioMonthHost.SaveInterruptedMonth() => game.DoMonthPhase(ModAPI.MonthlyPhase.AutoSave, game.MonthEndPhase_AutoSave);
        bool IStudioMonthHost.BeforeStudioMonth()
        {
            game.ClearObservationIfPaid();
            ModAPI.FireHooks(ModAPI.GameHook.BeforeMonthEnd, new() { ["month"] = game.GameMonth });
            return !ModAPI.IsCancelled(ModAPI.GameHook.BeforeMonthEnd);
        }
        void IStudioMonthHost.AdvanceBusinessThrough(int elapsedDays)
        {
#if DEBUG
            using var timing = new RivalCloseMeasurement("Clock.Days", game.GameMonth);
#endif
            game.AdvanceBusinessThrough(elapsedDays);
        }
        IndustryKernelMonthUndo IStudioMonthHost.CaptureMonth()
        {
#if DEBUG
            using var timing = new RivalCloseMeasurement("Clock.Snapshot", game.GameMonth);
#endif
            return IndustryKernelMonthUndo.BeginMonth(game);
        }
        void IStudioMonthHost.CloseStudioMonth() => game.CloseStudioMonth();
        void IStudioMonthHost.FinishResearchLabor() => game.FinishResearchLabor();
        void IStudioMonthHost.RestoreAfterFailure()
        {
            game.DynamicMarket.Enterprise?.Prefix?.ClearCashCursorsAfterRollback();
            game.ClearDmFirmRiskQueuesAfterRollback();
            game._devMgr.InvalidateConsumerGameFrame();
            game.Estate.GeometryChanged();
            game.CallCorporateDlc("restore_slot");
            game.RestoreExpansionProgress();
            game._modBridge?.RestoreExtensionSlots();
            game._hudNeedsFullRefresh = true;
        }
        void IStudioMonthHost.RequireMultiplayerSave() => game.OfficeNeedsSave = true;
        bool IStudioMonthHost.CanPublishCampusMonth => game.CanPublishStudioCampusMonth();
        void IStudioMonthHost.PublishCampusMonth() => game.PublishCampusMonth();
        void IStudioMonthHost.SaveAfterMonth() => game.SaveRecoveryAfterMonth();
    }

#if DEBUG
    internal System.Action<bool> RecoveryBoundaryProbe;
#endif
    // Snapshot and validate on the scene thread at the original post-commit boundary.
    private void SaveRecoveryAfterMonth()
    {
        string path = GlobalSettings.GetAutoSavePath();
        bool synchronous = IndustryHeadless;
#if DEBUG
        if (SteamManager.QaIsolationActive && OS.GetEnvironment("GDT_QUEUE_TEST") == "1") synchronous = false;
#endif
        if (GlobalSettings.MultiplayerCareerSaves || synchronous)
        {
#if DEBUG
            RecoveryBoundaryProbe?.Invoke(true);
#endif
            DrawMonthDetail("month.progress.saving");
            SaveGame(path);
#if DEBUG
            RecoveryBoundaryProbe?.Invoke(false);
#endif
            return;
        }
        if (_careerQuitting || _careerDeleteInProgress || _savingGame || _closingMonth || IsIronmanCareer) return;
        DrawMonthDetail("month.progress.saving");
        _savingGame = true;
        try
        {
            ModAPI.FireHooks(ModAPI.GameHook.OnSaveGame);
#if DEBUG
            long buildStart = StudioSaveLibrary.MeasureRecoverySave ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            void Capture(System.IO.Stream destination)
            {
                _measuringRecoveryBuild = buildStart != 0;
                try { WriteSaveJsonUtf8(destination); }
                finally
                {
                    _measuringRecoveryBuild = false;
                    if (buildStart != 0) StudioSaveLibrary.RecoveryBuildMs = System.Diagnostics.Stopwatch.GetElapsedTime(buildStart).TotalMilliseconds;
                }
            }
#else
            void Capture(System.IO.Stream destination) => WriteSaveJsonUtf8(destination);
#endif
            if (_careerQuitting || !IsInsideTree()) return;
            StudioSaveLibrary.QueueRecoveryWrite(path, Capture, () =>
            {
                // A settings change must not reinterpret an old recovery path as the new active file.
                if (StudioSaveLibrary.IsRecovery(path))
                {
                    if (StudioSaveLibrary.ActivePath == null) _careerLoadSource = path;
                    GlobalSettings.RememberPlayedSave(path);
                }
                GD.Print($"[SAVE] OK: {path}");
            });
            _monthWaitingForRecovery = _presentingIndustryMonthClose;
        }
        catch (Exception ex) { GD.PrintErr($"[SAVE] {path}: {ex.Message}"); }
        finally { _savingGame = false; }
    }

    private bool CanPublishStudioCampusMonth() => !IndustryHeadless && Alive(_campusView);
}

internal sealed partial class IndustryKernelMonthUndo
{
    private static readonly UndoBoundary Boundary = new(typeof(GameManager).Assembly,
        typeof(Control), typeof(GodotObject), typeof(RandomNumberGenerator),
        typeof(CareerOpening), typeof(Dictionary<int, CampusInterior>), typeof(IndustryCampaignData),
        typeof(Dictionary<string, CampusAwardEvidence>), CaptureRandom,
        Exclude: static type => type == typeof(IronmanWriter) || type == typeof(IronmanJournal),
        // Generated and loaded opening data is read-only after installation. The owning history,
        // including its replaceable MapArchive, and the live handoff ledger are still captured.
        FrozenPayload: static type => type == typeof(WorldOpening) || type == typeof(WorldAnnualSnapshot) ||
            type == typeof(WorldAnnualYear[]));

    internal static void WarmSceneMetadata() => StartWarmVisitors([
        typeof(GameManager), typeof(CardSystem), typeof(IndustryCompetitorPopulation), typeof(CampusBuildPlan),
        typeof(Dictionary<int, string>), typeof(GameDevManager), typeof(IndustryCampaignData), typeof(AutomationState),
        typeof(IndustryKernelState), typeof(WorldTechState), typeof(CompetitorAI), typeof(EmployeeManager),
        typeof(ResourceManager), typeof(TeamManager), typeof(RoomManager), typeof(TechManager)
    ]);

    internal static IndustryKernelMonthUndo BeginMonth(GameManager game)
    {
        // Never wait for a plan being compiled when automatic or manual settlement is due.
        System.Threading.Volatile.Write(ref warmingStopped, 1);
        SaveFileIO.PrepareLargeSnapshot();
        return Begin(game);
    }

    internal static IndustryKernelMonthUndo Begin(GameManager game) => Begin(new SceneUndoRoots(game));

    private readonly struct SceneUndoRoots(GameManager game) : IIndustryMonthUndoRoots
    {
        public object Owner => game;
        public void Capture(IndustryKernelMonthUndo journal)
        {
            journal.Visit(game);
            journal.Visit(GlobalSettings.CareerDifficultyState);
            int childCount = game.GetChildCount();
            for (int i = 0; i < childCount; i++) journal.Visit(game.GetChild(i));
            journal.Visit(IPManager.AllIPs);
            journal.Visit(BlackSwanManager.ActiveEvents);
            journal.Visit(BlackSwanManager.EventHistory);
        }
    }

    private static void CaptureRandom(IndustryKernelMonthUndo journal, int index, object value)
    {
        var rng = (RandomNumberGenerator)value;
        journal.Save(index, rng, (rng.Seed, rng.State), static (r, s) => { r.Seed = s.Item1; r.State = s.Item2; });
    }
}
