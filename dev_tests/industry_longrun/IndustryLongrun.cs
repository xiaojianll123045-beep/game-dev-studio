#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using WorldEconomy;

public partial class IndustryLongrun : Node
{
    private const string Slot = "user://industry-longrun.json";
    private const BindingFlags Access = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly DateOnly Epoch = new(1980, 1, 1);
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private GameManager game;
    private StreamWriter evidence;
    private ulong seed;
    private int last;
    private bool operated, collectDetails, contractFirst;
    private string gateFixture;
    private int detailFixtureInputs;
    private bool UsesIndieFixture => gateFixture is "indie-ignore" or "indie-no-form" or "indie-duplicate" or "indie-disabled";
    private bool indieOperator;
    private bool UsesDetailFixture => gateFixture is "detail-suffix" or "detail-stale" or "detail-obscured" or "detail-duplicate" or "detail-fake" or "detail-bad-suffix";
    private bool uiDiagnostic, uiOperator, retroOperator, reviewOperator, publicPlatform, publicToolchain, successionOperator;
    private bool UsesRealUi => UsesFixtureUi || uiDiagnostic || uiOperator;
    private bool UsesFixtureUi => UsesIndieFixture || UsesDetailFixture || gateFixture is "panel-and-urgent" or "ui-answer" or "ui-unknown-form";
    private IndustryCampaignData World => Read<IndustryCampaignData>("Industry");
    private CompetitorAI Rivals => game.GetNode<CompetitorAI>("CompetitorAI");

    private T Read<T>(string name) => typeof(GameManager).GetProperty(name, Access) is { } p ? (T)p.GetValue(game) :
        (T)typeof(GameManager).GetField(name, Access).GetValue(game);
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private static void Require(bool truth, string error)
    { if (!truth) throw new InvalidOperationException(error); }
    private void Emit(object record) => evidence.WriteLine(JsonSerializer.Serialize(record, Json));
    private static string Sha(string file) { using var stream = File.OpenRead(file); return Convert.ToHexString(SHA256.HashData(stream)); }

    // Use exactly the same production serialization and canonicalization as IndustryWorldHash.
    private byte[] CanonicalWorld()
    {
        var serialize = typeof(GameManager).GetMethod("SerializeSaveJson", Access, null, [typeof(bool)], null);
        string raw = (string)serialize.Invoke(game, [false]);
        return IndustryReplayWorld.Canonical(raw);
    }

    private void CaptureBoundary(string output, string file, string expected)
    {
        string path = Path.Combine(output, file);
        string written = OS.GetEnvironment("GDT_LONGRUN_REFERENCE_BOUNDARY") == "0"
            ? WriteStreamingBoundary(path) : WriteReferenceBoundary(path);
        Require(written == expected && game.IndustryWorldHash() == expected,
            "boundary capture changed or did not reproduce the live world digest");
    }

    private string WriteReferenceBoundary(string path)
    {
        byte[] bytes = CanonicalWorld();
        File.WriteAllBytes(path, bytes);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private string WriteStreamingBoundary(string path)
    {
        using var file = File.Create(path);
        using var hash = SHA256.Create();
        using var output = new CryptoStream(file, hash, CryptoStreamMode.Write, leaveOpen: true);
        IndustryReplayWorld.WriteCanonical(game.WriteReplayJsonUtf8, output);
        output.FlushFinalBlock();
        return Convert.ToHexString(hash.Hash);
    }

    public override async void _Ready()
    {
        int exit = 1;
        try
        {
            var args = OS.GetCmdlineUserArgs();
            int? checkpointYear = null;
            if (args.Length == 9 && args[7] == "market-checkpoint-v1") {
                int year = int.Parse(args[8], CultureInfo.InvariantCulture);
                Require(WorldOpening.Years.Contains(year), "unsupported career opening year");
                checkpointYear = year;
                args = args[..8];
            }
            string profile = OS.GetEnvironment("APPDATA");
            Require(Path.IsPathFullyQualified(profile), "isolated profile required");
            string relative = Path.GetRelativePath(profile, OS.GetUserDataDir());
            Require(!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless",
                "profile/Steam/display isolation");
            if (args.Length == 1 && args[0] == "game-trade-reconciliation") {
                DebugGameTradeReconciliation();
                GD.Print("GAME_TRADE_RECONCILIATION_PASS");
                GetTree().Quit(0);
                return;
            }
            if (args.Length == 9) {
                gateFixture = args[8];
                Require(args[4] == "-" && args[5] == "no-save" &&
                    (UsesIndieFixture ? args[7] == "operator-v9" : UsesDetailFixture ? args[7] == "operator-v8" : args[7] == IndustryLongrunOperator.NextId &&
                    gateFixture is "urgent" or "action-modal" or "panel-and-urgent" or "paused" or "ui-answer" or "ui-unknown-form"),
                    "invalid isolated clock fixture");
                args = args[..8];
            }
            Require(args.Length == 7 || (args.Length == 8 && (checkpointYear.HasValue || args[7] == "idle-v1" || IsMarketProfile(args[7]) || args[7] == IndustryLongrunOperator.Id || args[7] == IndustryLongrunOperator.NextId ||
                args[7] is "operator-v1-ui" or "operator-v2-ui" or "operator-v3" or "operator-v4" or "operator-v5" or "operator-v6" or "operator-v7" or "operator-v8" or "operator-v9")),
                "expected output, seed, from, through, input, save, run identity and optional policy");
            uiDiagnostic = args.Length == 8 && args[7] is "operator-v1-ui" or "operator-v2-ui";
            publicPlatform = args.Length == 8 && args[7] == "operator-v6";
            indieOperator = args.Length == 8 && args[7] == "operator-v9";
            successionOperator = indieOperator || args.Length == 8 && args[7] == "operator-v8";
            publicToolchain = successionOperator || args.Length == 8 && args[7] == "operator-v7";
            reviewOperator = publicToolchain || publicPlatform || args.Length == 8 && args[7] == "operator-v5";
            retroOperator = reviewOperator || args.Length == 8 && args[7] == "operator-v4";
            uiOperator = retroOperator || args.Length == 8 && args[7] == "operator-v3";
            contractFirst = uiOperator || args.Length == 8 && args[7] is IndustryLongrunOperator.NextId or "operator-v2-ui";
            operated = uiDiagnostic || contractFirst || args.Length == 8 && args[7] == IndustryLongrunOperator.Id;
            collectDetails = args.Length == 8;
            string output = args[0], input = args[4], identity = args[6];
            seed = ulong.Parse(args[1], CultureInfo.InvariantCulture);
            int from = int.Parse(args[2], CultureInfo.InvariantCulture), through = int.Parse(args[3], CultureInfo.InvariantCulture);
            bool resume = from != 0, save = args[5] == "save";
            bool marketProfile = args.Length == 8 && IsMarketProfile(args[7]);
            Require(!marketProfile || (!resume && args[5] == "no-save" && through <= MarketProfileLastMonth && gateFixture == null),
                $"market profile requires a fresh idle run, no-save and a maximum of {MarketProfileLastMonth} months");
            Require(gateFixture == null || (from == 0 && through == 1 && identity == "clock-gate-fixture:" + gateFixture),
                "clock fixture must use an isolated one-month identity");
            Require(!uiDiagnostic || (from == 0 && !save && identity.StartsWith("ui-diagnostic:", StringComparison.Ordinal)),
                "UI diagnostics require a fresh isolated opening without checkpoints");
            int maxMonth = checkpointYear is int openingYear ? Math.Min(601, (2031 - openingYear) * 12) : 552;
            Require(from >= 0 && through > from && through <= maxMonth && resume == (input != "-"), "invalid segment range");
            Require(!checkpointYear.HasValue || args[5] is "save" or "no-save", "invalid checkpoint action");
            var epoch = checkpointYear is int yearAtOpen ? new DateOnly(yearAtOpen, 1, 1) : Epoch;
            evidence = new(new FileStream(Path.Combine(output, "months.jsonl"), FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.Read)) { AutoFlush = true };
            string inputSha = resume ? Sha(input) : null;
            if (collectDetails)
                Emit(new { kind = "request", schema = 2, policy = args[7], identity, seed, from, through, inputSha, epoch = epoch.ToString("yyyy-MM", CultureInfo.InvariantCulture) });
            else
                Emit(new { kind = "request", schema = 1, identity, seed, from, through, inputSha, epoch = "1980-01" });
            string actualSlot = ProjectSettings.GlobalizePath(Slot);
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            if (resume) {
                Directory.CreateDirectory(Path.GetDirectoryName(actualSlot));
                File.Copy(input, actualSlot);
                if (checkpointYear.HasValue) SampleCheckpointLoadMemory(from, "load_inspection", "before");
                Require(SaveFileIO.Inspect(Slot, out _, out bool draft) && !draft, "input checkpoint not a validated career");
                if (checkpointYear.HasValue) SampleCheckpointLoadMemory(from, "load_inspection", "after");
            }
            GlobalSettings.NewGame = !resume;
            GlobalSettings.LoadGame = resume;
            GlobalSettings.SaveSlot = 1;
            GlobalSettings.CustomSavePath = resume ? Slot : "";
            StudioSaveLibrary.ActivePath = resume ? Slot : null;
            // Select the unguided standard opening; never accept a rescue or change gameplay state after founding.
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            if (!UsesRealUi) game.EnableIndustryHeadless();
            if (!resume) game.SetIndustryReplaySeed(seed);
            if (!resume && checkpointYear is int startYear)
                game.SetCareerOpening(startYear, "NA", WorldOpening.For(startYear).Area("NA").StandardCash);
            game.Founder.HasCreated = !resume;
            game.Paused = true;
            await Frame();
            if (resume && checkpointYear.HasValue) SampleCheckpointLoadMemory(from, "checkpoint_load", "before");
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++) await Frame();
            Require(game.Engines.Count > 0 && game.HasIndustryCampaign && game.GameMonth == from &&
                game.CalendarYearAt(0) == epoch.Year && game.Kernel.Month == from && game.ReplayStreams?.Seed == seed, "wrong or incomplete career opening/load");
            if (resume && checkpointYear.HasValue) SampleCheckpointLoadMemory(from, "checkpoint_load", "after");
            // A completed terminal checkpoint has no live clock by design. Only accept a
            // persisted terminal fact, never a missing clock or a pending acquisition alone.
            var liquidated = resume ? World.F22PlayerLiquidation : null;
            var financePhase = game.GetCompanyFinance().Phase;
            string restoredStop = null;
            if (resume && !game.HasStudioClock && !Read<bool>("IndustryKernelHalted") && World.LastMonth == from &&
                game.SettledBusinessDays == epoch.AddMonths(from).DayNumber - epoch.DayNumber) {
                if (World.Acquisition is { Ended: true }) restoredStop = "acquired";
                else if (financePhase == CompanyFinancePhase.Liquidation &&
                    liquidated is { Settled: true } && liquidated.EndsMonth <= from) restoredStop = "game_over";
            }
            Require(game.HasStudioClock || restoredStop != null, "wrong or incomplete career opening/load");
            if (!UsesRealUi) game.SetProcess(false);
            game.Paused = true;
            last = from;
            if (checkpointYear.HasValue) {
                exit = await RunMarketProfile(through, false, epoch, output, save, actualSlot);
                GetTree().Quit(exit);
                return;
            }
            if (marketProfile) {
                exit = await RunMarketProfile(through, args[7] == "market-profile-hash-v1");
                GetTree().Quit(exit);
                return;
            }
            string openedDigest = game.IndustryWorldHash();
            if (uiDiagnostic || uiOperator) {
                Require(!game.IndustryHeadless && game.IsProcessing() && game.UiLayer?.FindChild("ToggleTime", true, false) != null,
                    "UI diagnostic presentation not initialized");
                AssertPausedClock(from);
            }
            if (uiOperator) {
                await Frame();
                AssertPausedClock(from);
                Require(game.IndustryWorldHash() == openedDigest, "UI refresh changed the opening world");
            }
            if (resume) CaptureBoundary(output, "after-load.world.json", openedDigest);
            Emit(new { kind = "start", month = from, hash = openedDigest, cash = game.ResMgr.Money });
            EcoBaseTrace.Record(output, game, World, Rivals, seed, from, true, openedDigest, 0);
            if (restoredStop != null) {
                Emit(new { kind = "stop", month = last, attempted = (int?)null, reason = restoredStop,
                    financePhase = financePhase.ToString(), observedClock = game.GameMonth, kernelClock = game.Kernel.Month,
                    game.SettledBusinessDays, cash = game.ResMgr.Money, due = game.StudioDue, closeMs = 0d,
                    source = "loaded_checkpoint", liquidationOpenedMonth = liquidated?.OpenedMonth,
                    liquidationEndsMonth = liquidated?.EndsMonth, liquidationSettled = liquidated?.Settled,
                    acquisitionEnded = World.Acquisition is { Ended: true } });
                GetTree().Quit(3);
                return;
            }
            if (UsesIndieFixture || UsesDetailFixture) {
                if (UsesIndieFixture) await RunIndieFormFixture();
                else await RunDetailIdentityFixture();
                GetTree().Quit(0);
                return;
            }
            object uiFixture = null;
            if (UsesFixtureUi) {
                Require(!game.IndustryHeadless && game.IsProcessing() && game.UiLayer?.FindChild("ToggleTime", true, false) != null,
                    "fixture presentation not initialized");
                AssertUiFixtureClock();
                if (gateFixture == "panel-and-urgent") {
                    typeof(GameManager).GetMethod("TogglePauseMenu", Access).Invoke(game, null);
                    await FixtureFrame();
                    Require(Read<Panel>("_pausePanel") is { } panel && panel.IsVisibleInTree() &&
                        game.UiLayer.IsAncestorOf(panel) && ReadPlayerClockGate().PausePanel, "pause panel not visible and holding clock");
                } else uiFixture = await RunInboxFixture();
            }
            if (gateFixture is "urgent" or "panel-and-urgent")
                game.ShowImportantEvent("QA clock fixture", "A decision must be made in the inbox", Colors.White,
                    GameManager.StudioOption("Acknowledge fixture", () => { }));
            for (int month = from + 1; month <= through; month++) {
                if (UsesFixtureUi) await FixtureFrame(); else await Frame();
                if (uiDiagnostic || uiOperator) AssertPausedClock(last);
                float cashAtOpen = game.ResMgr.Money;
                var beforeActions = operated ? ReadPlayerClockGate() : null;
                var panels = operated ? CloseOrdinaryPanels(beforeActions) : null;
                if (UsesFixtureUi) await FixtureFrame();
                if ((uiDiagnostic || uiOperator) && panels.Length > 0) { await Frame(); AssertPausedClock(last); }
                var uiBefore = reviewOperator ? await ResolvePublicUi(last) : null;
                bool pendingUiDecision = !reviewOperator && uiOperator && Read<bool>("ImportantEventWaiting");
                var response = pendingUiDecision ? await TryKeepTeam(last) : null;
                Action afterCommand = gateFixture == "action-modal" ? () => game.IsAnyModalOpen = true : null;
                var gate = operated ? new ActionGate(ReadPlayerClockGate, afterCommand, reviewOperator ? () => ReviewOverlays().Length != 0 : null) : null;
                bool canAct = operated && !gate.Blocked && (!pendingUiDecision || response?.Accepted == true) && uiBefore?.Stop == null;
                var previouslyReleased = collectDetails ? game.GetNode<GameDevManager>("GameDevManager").ReleasedGameSources()
                    .Select(title => title.ExistingDesktopId).Where(id => id != null).ToHashSet(StringComparer.Ordinal) : null;
                var independentHardwareBefore = collectDetails ? IndependentHardwareSellers() : null;
                var before = Rivals.Studios.ToArray();
                var beforeSales = collectDetails ? CaptureGameSaleBooks(month) : null;
                var previousCash = collectDetails ? game.ResMgr.Cashbook.ToHashSet<ResourceManager.CashEntry>(ReferenceEqualityComparer.Instance) : null;
                var beforeActionSales = canAct ? CaptureGameSaleBooks(month - 1) : null;
                object[] actions = !canAct ? [] : gateFixture == "ui-answer"
                    ? [new { month, sequence = 0, command = "wait", result = "skipped", reason = "ui_fixture_only",
                        cashBefore = game.ResMgr.Money, cashAfter = game.ResMgr.Money, input = (object)null }]
                    : IndustryLongrunOperator.Decide(game, month, contractFirst, gate, publicPlatform, publicToolchain);
                // A player launch can book immediately on the open clock, before the next close.
                var actionTrades = canAct && game.GameMonth > 0 && game.GetNode<GameDevManager>("GameDevManager")
                    .ReleasedGameSources().Any(p => p.ExistingDesktopId != null && !previouslyReleased.Contains(p.ExistingDesktopId))
                    ? ObserveGameTrades(month - 1, beforeActionSales).Rows.Where(r => r.OwnerGroup == "player" &&
                        r.Source.StartsWith("trade:", StringComparison.Ordinal)).ToArray() : Array.Empty<ObservedGameTrade>();
                var uiAfter = reviewOperator && canAct ? await ResolvePublicUi(last, uiBefore) : null;
                var launchReach = reviewOperator ? ObserveLaunchReach(previouslyReleased) : null;
                var stopwatch = Stopwatch.StartNew();
                var beforeClose = operated ? ReadPlayerClockGate() : null;
                var controls = operated ? new { beforeActions, panels, gate.Initial, commands = gate.Commands,
                    beforeClose, actionBlocked = gate.SealedBlocked, entry = "AdvanceIndustryOneMonth", uiFixture, response,
                    uiTransitions = reviewOperator ? new { before = uiBefore, after = uiAfter } : null } : null;
                bool closed = operated
                    ? canAct && (reviewOperator ? uiAfter?.Stop == null && ReviewOverlays().Length == 0 : !gate.Blocked) && !beforeClose.Blocked && game.AdvanceIndustryOneMonth()
                    : game.StepIndustryMonth();
                if (!closed) {
                    stopwatch.Stop();
                    var phase = game.GetCompanyFinance().Phase;
                    string reason = Read<bool>("IndustryKernelHalted") ? "kernel_interrupted" :
                        Read<bool>("AcquisitionCareerStopped") ? "acquired" :
                        Read<bool>("TerminalDefault") ? "terminal_default" :
                        Read<bool>("_gameOver") ? "game_over" :
                        (uiBefore?.Stop ?? uiAfter?.Stop) != null ? "public_ui_stopped" :
                        response is { Accepted: false, Inputs: > 0 } ? "ui_response_unconfirmed" :
                        gate?.Blocked == true || beforeClose?.Blocked == true ? "player_controls_held" : "clock_refused";
                    var uiStop = ((uiDiagnostic || uiOperator) && reason == "player_controls_held" ||
                        retroOperator && reason == "ui_response_unconfirmed" || reviewOperator && reason == "public_ui_stopped") ? await CaptureUiStop(last) : null;
                    Emit(new { kind = "stop", month = last, attempted = month, reason, financePhase = phase.ToString(), actions, actionTrades, controls, uiStop,
                        observedClock = game.GameMonth, kernelClock = game.Kernel.Month, game.SettledBusinessDays,
                        cashAtOpen, cash = game.ResMgr.Money, due = game.StudioDue, closeMs = stopwatch.Elapsed.TotalMilliseconds,
                        gameOver = Read<bool>("_gameOver"), terminalDefault = Read<bool>("TerminalDefault"),
                        acquisitionStopped = Read<bool>("AcquisitionCareerStopped") });
                    exit = reason is "terminal_default" or "game_over" or "acquired" ? 3 : 1;
                    GetTree().Quit(exit);
                    return;
                }
                stopwatch.Stop();
                if (uiDiagnostic || uiOperator) AssertPausedClock(month);
                if (UsesFixtureUi) Require(Read<bool>("_playerPaused") && game.StudioMonthFraction == 0,
                    "UI fixture lost active pause after manual step");
                Require(game.GameMonth == month && game.Kernel.Month == month && World.LastMonth == month &&
                    game.SettledBusinessDays == Epoch.AddMonths(month).DayNumber - Epoch.DayNumber, $"incomplete or skipped production close {month}");
                var succession = successionOperator ? await ResolveSuccession(month, output) : null;
                if (succession != null && !succession.Accepted) {
                    last = month;
                    Emit(new { kind = "succession_stop", month, succession, actions });
                    GetTree().Quit(1);
                    return;
                }
                string monthDigest = Observe(month, stopwatch.Elapsed.TotalMilliseconds, before, actions, beforeSales, previousCash, previouslyReleased, independentHardwareBefore, actionTrades, controls, launchReach, succession);
                EcoBaseTrace.Record(output, game, World, Rivals, seed, month, false, monthDigest, stopwatch.Elapsed.TotalMilliseconds);
                if (OS.GetEnvironment("GDT_LONGRUN_TRACE_MONTHS") == "1")
                    CaptureBoundary(output, FormattableString.Invariant($"month-{month:D3}.world.json"), monthDigest);
                last = month;
            }
            string digest = game.IndustryWorldHash();
            string checkpointSha = null, postSaveHash = null;
            double? saveMs = null;
            if (save) {
                CaptureBoundary(output, "before-save.world.json", digest);
                var timer = Stopwatch.StartNew();
                var method = typeof(GameManager).GetMethod("SaveGame", Access, null, [typeof(string)], null);
                Require((bool)method.Invoke(game, [Slot]), "official SaveGame failed");
                timer.Stop();
                saveMs = timer.Elapsed.TotalMilliseconds;
                Require(SaveFileIO.Inspect(Slot, out _, out bool draft) && !draft, "saved checkpoint failed inspection");
                postSaveHash = game.IndustryWorldHash();
                Require(postSaveHash == digest, $"save/inspect changed the running state: {digest} -> {postSaveHash}");
                string checkpoint = Path.Combine(output, "checkpoint.json");
                File.Copy(actualSlot, checkpoint);
                checkpointSha = Sha(checkpoint);
            }
            Emit(new { kind = "end", month = last, hash = digest, checkpointSha, saveMs, postSaveHash });
            exit = 0;
        }
        catch (Exception ex)
        {
            EmitError(ex);
            GD.PrintErr("INDUSTRY_LONGRUN_ERROR " + ex);
        }
        finally { evidence?.Dispose(); }
        GetTree().Quit(exit);
    }

    internal sealed record PlayerClockGate(bool Blocked, bool ImportantEvent, bool Modal, bool ClockHeld,
        bool KernelHalted, bool TerminalDefault, bool DueAcquisition, bool PlayerPaused, bool OfficeBuilding,
        bool SavePanel, bool PausePanel, bool MultiplayerBlocked, bool IronmanBlocked);

    internal sealed class ActionGate(Func<PlayerClockGate> read, Action afterCommand, Func<bool> reviewOpen = null)
    {
        internal PlayerClockGate Initial { get; } = read();
        internal bool SealedBlocked => (Commands.Count == 0 ? Initial : Commands[^1].After ?? Commands[^1].Before).Blocked;
        internal bool Blocked => SealedBlocked ||
            reviewOpen?.Invoke() == true;
        internal List<CommandGate> Commands { get; } = new();
        internal bool Begin(int sequence)
        {
            if (Blocked) return false;
            var before = read();
            Commands.Add(new(sequence, before, null));
            return !before.Blocked;
        }
        internal void End()
        {
            afterCommand?.Invoke(); // Non-null only in the isolated regression for an action creating a modal.
            Commands[^1] = Commands[^1] with { After = read() };
        }
    }

    internal sealed record CommandGate(int Sequence, PlayerClockGate Before, PlayerClockGate After);
    private sealed record PanelClose(string Command, PlayerClockGate Before, PlayerClockGate After, float CashBefore, float CashAfter);

    private bool SavePanelHoldsClock() => (bool)typeof(GameManager)
        .GetMethod("IsExpandedSheet", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, [Read<Panel>("_saveLoadPanel")]);

    private PlayerClockGate ReadPlayerClockGate() => new(!game.HasIndustryCampaign || Read<bool>("IndustryClockBlocked"),
        Read<bool>("ImportantEventWaiting"), game.IsAnyModalOpen, Read<bool>("StudioClockHeld"),
        game.IndustryKernelHalted, Read<bool>("TerminalDefault"), Read<bool>("DuePlayerAcquisition"), Read<bool>("_playerPaused"),
        Read<bool>("OfficeBuilding"), SavePanelHoldsClock(), Read<bool>("PauseMenuHoldsClock"),
        Read<bool>("MultiplayerMonthCloseBlocked"), Read<bool>("IronmanClockBlocked"));

    private PanelClose[] CloseOrdinaryPanels(PlayerClockGate controls)
    {
        var closed = new List<PanelClose>();
        if (!game.HasStudioClock || controls.TerminalDefault || controls.DueAcquisition || controls.KernelHalted ||
            controls.OfficeBuilding || controls.Modal || controls.MultiplayerBlocked || controls.IronmanBlocked) return [];
        void Close(string command)
        {
            var before = ReadPlayerClockGate();
            float cash = game.ResMgr.Money;
            typeof(GameManager).GetMethod(command, Access).Invoke(game, null);
            closed.Add(new(command, before, ReadPlayerClockGate(), cash, game.ResMgr.Money));
        }
        if (controls.SavePanel) Close("CloseSaveLoad");
        if (Read<bool>("PauseMenuHoldsClock") && !game.IsAnyModalOpen) Close("ClosePauseMenu");
        return closed.ToArray();
    }

    private void AssertPausedClock(int month) => Require(Read<bool>("_playerPaused") &&
        game.GameMonth == month && game.Kernel.Month == month && World.LastMonth == month &&
        game.SettledBusinessDays == Epoch.AddMonths(month).DayNumber - Epoch.DayNumber && game.StudioMonthFraction == 0,
        "UI diagnostic clock moved outside manual step");

    private sealed record StaffWitness(int Id, bool Founder, float Salary, float Satisfaction);
    private sealed record ReplyWitness(PlayerClockGate Gate, int Month, int KernelMonth, int Days, float Cash,
        float Reputation, string Hash, StaffWitness[] Staff, IndustryReplaySwan[] Swans);
    private sealed record KeepReply(string Title, string Button, string Preview, int Inputs, bool Accepted,
        bool WindowClosed, ReplyWitness Before, ReplyWitness After,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        RetroEffect[] RetroEffects = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        IndieFormWitness IndieForm = null);
    private sealed record IndieFormWitness(string Description, string Selector, string OtherChoice, string OtherPreview,
        bool IgnoreEnabled, bool StayBigEnabled, bool GoIndieEnabled);
    private sealed record RetroEffect(string Work, bool Eligible, float SpeedBefore, float SpeedAfter, float SalesBefore, float SalesAfter);

    private bool BoundEventDetail(Panel panel)
    {
        if (panel is not DragPanel || Read<Panel>("_studioEventDetail") != panel) return false;
        const string prefix = "StudioEventDetail";
        string name = panel.Name.ToString();
        return name == prefix || name.StartsWith(prefix, StringComparison.Ordinal) && name.Length > prefix.Length &&
            name[prefix.Length..].All(c => c is >= '0' and <= '9');
    }

    private async Task<KeepReply> TryKeepTeam(int month, HashSet<string> answered = null)
    {
        const string recession = "interface.swan.economic_crisis";
        string title = Loc.Tr(recession + ".title"), label = Loc.Tr(recession + ".option_b");
        string preview = Loc.Tr(recession + ".detail_b");
        static string WithoutIcon(string text, string icon) => text.StartsWith(icon, StringComparison.Ordinal)
            ? text[icon.Length..].TrimStart((char)0xFE0F, ' ') : text;
        bool retro = false, indie = false, platform = false;
        IndieFormWitness indieForm = null;
        var staff = game.GetNode<EmployeeManager>("EmployeeManager");
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        ReplyWitness Witness() => new(ReadPlayerClockGate(), game.GameMonth, game.Kernel.Month, game.SettledBusinessDays,
            game.ResMgr.Money, dev.PublisherReputation, game.IndustryWorldHash(),
            staff.Employees.OrderBy(e => e.Id).Select(e => new StaffWitness(e.Id, e.IsFounder, e.Salary, e.Satisfaction)).ToArray(),
            BlackSwanManager.CaptureReplay());
        async Task Next() { await Frame(); AssertPausedClock(month); }
        Panel detail = null;
        bool Top() => GodotObject.IsInstanceValid(detail) && !detail.IsQueuedForDeletion() &&
            detail.IsVisibleInTree() && game.IsTopManagementPanel(detail);
        Button Match()
        {
            string titleIcon = platform ? "🚀" : retro ? "📈" : indie ? "🌱" : "💥";
            string optionIcon = platform ? "🧐" : retro ? "🎨" : "🛡";
            if (!Top() || (successionOperator ? !BoundEventDetail(detail) : detail.Name != "StudioEventDetail") ||
                detail.FindChild("WindowTitle", true, false) is not Label heading ||
                (heading.Text != title && heading.Text != WithoutIcon(title, titleIcon)) ||
                (retroOperator && !heading.IsVisibleInTree())) return null;
            var options = detail.FindChildren("*", "Button", true, false).OfType<Button>()
                .Where(b => (b.Text == label || !indie && b.Text == WithoutIcon(label, optionIcon)) &&
                    b.IsVisibleInTree() && !b.Disabled && !b.IsQueuedForDeletion()).ToArray();
            if (options.Length != 1) return null;
            if (indie) {
                var visible = detail.FindChildren("*", "Button", true, false).OfType<Button>()
                    .Where(b => b.IsVisibleInTree() && !b.IsQueuedForDeletion()).ToArray();
                var choices = visible.OfType<OptionButton>().ToArray();
                var go = visible.Where(b => b.Text == Loc.Tr("interface.swan.indie_spring.option_a")).ToArray();
                var stay = visible.Where(b => b.Text == Loc.Tr("interface.swan.indie_spring.option_b")).ToArray();
                var labels = detail.FindChildren("*", "Label", true, false).OfType<Label>().Where(l => l.IsVisibleInTree()).ToArray();
                string description = Loc.Tr("interface.swan.indie_spring.description");
                string otherPreview = Loc.Tr("interface.swan.indie_spring.detail_b");
                if (!visible.Contains(options[0]) || options[0] is OptionButton ||
                    labels.Count(l => l.Name == "WindowTitle" && l.Text == title) != 1 ||
                    visible.Count(b => b.Text == label) != 1 || choices.Length != 1 || choices[0].Disabled ||
                    choices[0].Selected != 0 || choices[0].Text != Loc.Tr("evt.teambuild_no") ||
                    go.Length != 1 || !go[0].Disabled || stay.Length != 1 || stay[0].Disabled ||
                    labels.Count(l => l.Text == description) != 1 ||
                    labels.Count(l => l.Text == Loc.Tr("interface.swan.indie_spring.detail_a")) != 1 ||
                    stay[0].GetParent().FindChildren("*", "Label", true, false).OfType<Label>()
                        .Count(l => l.IsVisibleInTree() && l.Text == otherPreview) != 1) return null;
                indieForm = new(description, choices[0].Text, stay[0].Text, otherPreview, true, true, false);
                return options[0];
            }
            int previews = options[0].GetParent().FindChildren("*", "Label", true, false).OfType<Label>()
                .Count(l => l.IsVisibleInTree() && l.Text == preview);
            return (retroOperator ? previews == 1 : previews > 0) ? options[0] : null;
        }
        for (int i = 0; i < 300; i++) {
            await Next();
            detail = Read<Panel>("_studioEventDetail");
            if (Top()) break;
        }
        string retroTitle = Loc.Tr("interface.swan.genre_revival.title");
        if (retroOperator && Top() && detail.FindChild("WindowTitle", true, false) is Label visibleTitle &&
            visibleTitle.IsVisibleInTree() && (visibleTitle.Text == retroTitle || visibleTitle.Text == WithoutIcon(retroTitle, "📈"))) {
            retro = true;
            title = retroTitle;
            label = Loc.Tr("interface.swan.genre_revival.option_a");
            preview = Loc.Tr("interface.swan.genre_revival.detail_a");
        }
        if (indieOperator && Top() && detail.FindChild("WindowTitle", true, false) is Label indieTitle &&
            indieTitle.IsVisibleInTree() && indieTitle.Text == Loc.Tr("interface.swan.indie_spring.title")) {
            indie = true;
            title = indieTitle.Text;
            label = Loc.Tr("popup.fan_ignore");
            preview = ""; // Native Ignore does not have its own preview row.
        }
        const string platformKey = "interface.swan.platform_boom";
        string platformTitle = Loc.Tr(platformKey + ".title");
        if (successionOperator && Top() && detail.FindChild("WindowTitle", true, false) is Label platformHeading &&
            platformHeading.IsVisibleInTree() &&
            (platformHeading.Text == platformTitle || platformHeading.Text == WithoutIcon(platformTitle, "🚀"))) {
            platform = true;
            title = platformTitle;
            label = Loc.Tr(platformKey + ".option_b");
            preview = Loc.Tr(platformKey + ".detail_b");
        }
        var button = Match();
        if (button == null || answered?.Contains(title) == true) return null;
        for (Node parent = button.GetParent(); parent != null; parent = parent.GetParent())
            if (parent is ScrollContainer scroll) { scroll.EnsureControlVisible(button); await Next(); }
        for (int i = 0; i < 20; i++) await Next();
        if (Match() != button || !Read<bool>("ImportantEventWaiting")) return null;
        var viewport = button.GetViewport();
        var point = button.GetGlobalTransformWithCanvas() * (button.Size / 2);
        if (!viewport.GetVisibleRect().HasPoint(point)) return null;
        viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
        var hovered = viewport.GuiGetHoveredControl();
        if (hovered != button && (hovered == null || !button.IsAncestorOf(hovered))) return null;
        if (retroOperator && Match() != button) return null;
        if (successionOperator && retro) GD.Print($"LONGRUN_RETRO_HIT month={month} name={detail.Name} id={detail.GetInstanceId()}");
        var before = Witness();
        var platformFatigue = platform ? staff.Employees.OrderBy(e => e.Id).Select(e => (e.Id, e.Fatigue)).ToArray() : null;
        var projects = retro ? dev.Projects.Concat(dev.ReleasedGameSources()).Distinct()
            .Where(p => !string.IsNullOrEmpty(p.ExistingDesktopId)).OrderBy(p => p.ExistingDesktopId, StringComparer.Ordinal)
            .Select(p => (Project: p, Speed: BlackSwanManager.ProductionSpeed(p), Sales: BlackSwanManager.GetSalesModifier(p))).ToArray() : null;
        foreach (bool down in new[] { true, false }) {
            if (UsesIndieFixture || UsesDetailFixture) detailFixtureInputs++;
            viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = point, GlobalPosition = point,
                ButtonMask = down ? MouseButtonMask.Left : 0, Pressed = down }, true);
            await Next();
        }
        for (int i = 0; i < 60 && GodotObject.IsInstanceValid(detail) && detail.IsInsideTree(); i++) await Next();
        await Next();
        bool closed = !GodotObject.IsInstanceValid(detail) || !detail.IsInsideTree();
        var after = Witness();
        // Inspect persistence only after the public UI has selected and submitted the answer.
        string eventId = platform ? "platform_boom" : indie ? "indie_spring" : retro ? "genre_revival" : "economic_crisis";
        var pending = before.Swans.Where(s => s.Id == eventId && !s.Historical && !s.Responded).ToArray();
        bool accepted = closed && pending.Length == 1 && before.Cash == after.Cash && before.Reputation == after.Reputation &&
            before.Staff.Select(s => platform || indie || retro || s.Founder ? s : s with { Satisfaction = Math.Min(100, s.Satisfaction + 10) }).SequenceEqual(after.Staff) &&
            JsonSerializer.Serialize(before.Swans.Select(s => s == pending[0] ? s with { Responded = true, Choice = indie ? 2 : retro ? 0 : 1 } : s), Json) ==
            JsonSerializer.Serialize(after.Swans, Json);
        if (platform && !platformFatigue.SequenceEqual(staff.Employees.OrderBy(e => e.Id).Select(e => (e.Id, e.Fatigue))))
            accepted = false;
        var effects = projects?.Select(p => new RetroEffect(p.Project.ExistingDesktopId,
            p.Project.EquippedComponents?.Contains("pixel_art") == true, p.Speed, BlackSwanManager.ProductionSpeed(p.Project),
            p.Sales, BlackSwanManager.GetSalesModifier(p.Project))).ToArray();
        if (retro && !effects.All(p => NearFactor(p.SpeedBefore, p.SpeedAfter, p.Eligible ? 1f / .70f : 1f) &&
            NearFactor(p.SalesBefore, p.SalesAfter, p.Eligible ? 1.40f / 1.50f : 1f))) accepted = false;
        return new(title, label, preview, 2, accepted, closed, before, after, effects, indieForm);
    }

    private sealed record UiBatch(List<UiTransition> Steps, string Stop);
    private sealed record UiTransition(ReviewClose Review, KeepReply Reply);
    private sealed record ReviewClose(string Title, string Work, string Button, int Inputs, bool Closed, bool Accepted,
        ReviewWitness Before, ReviewWitness After);
    private sealed record ReviewWitness(PlayerClockGate Gate, int Month, int KernelMonth, int WorldMonth, int Days,
        double Fraction, float Cash, string Ledger, string Hash);

    private Control[] ReviewOverlays() => game.UiLayer.FindChildren("ReleaseReviewOverlay", "Control", true, false)
        .OfType<Control>().Where(c => c.IsVisibleInTree() && !c.IsQueuedForDeletion()).ToArray();

    private async Task<UiBatch> ResolvePublicUi(int month, UiBatch older = null)
    {
        var steps = new List<UiTransition>();
        var answered = (older?.Steps ?? []).Where(s => s.Reply?.Accepted == true)
            .Select(s => s.Reply.Title).ToHashSet(StringComparer.Ordinal);
        for (int i = 0; i <= 8; i++) {
            await Frame();
            AssertPausedClock(month);
            var overlays = ReviewOverlays();
            bool urgent = Read<bool>("ImportantEventWaiting");
            if (overlays.Length == 0 && !urgent) return new(steps, ReadPlayerClockGate().Blocked ? "other_gate" : null);
            if (i == 8) return new(steps, "ui_transition_limit");
            if (overlays.Length != 0) {
                if (overlays.Length != 1) return new(steps, "ambiguous_review");
                var review = await TryCloseReview(month, overlays[0]);
                if (review == null) return new(steps, "unmatched_or_obscured_review");
                steps.Add(new(review, null));
                if (!review.Accepted) return new(steps, "review_unconfirmed");
            } else {
                var reply = await TryKeepTeam(month, answered);
                if (reply == null) return new(steps, "unmatched_or_duplicate_urgent");
                steps.Add(new(null, reply));
                if (!reply.Accepted) return new(steps, "urgent_unconfirmed");
                answered.Add(reply.Title);
            }
        }
        return new(steps, "ui_transition_limit");
    }

    private sealed record SuccessionReceipt(string Title, string Button, string Control, bool Hit, int Wheels,
        int Inputs, bool Closed, bool Accepted, string Marker, ReviewWitness Before, ReviewWitness After, string Stop);

    private async Task<SuccessionReceipt> ResolveSuccession(int month, string output)
    {
        await Frame();
        AssertPausedClock(month);
        if (!game.IsAnyModalOpen) return null;
        string expectedTitle = Loc.Tr("legacy.succession_title"), expectedLabel = Loc.Tr("sim.succession.next_year");
        string plainTitle = expectedTitle.StartsWith("👑", StringComparison.Ordinal)
            ? expectedTitle["👑".Length..].TrimStart((char)0xFE0F, ' ') : expectedTitle;
        bool TitleMatches(Label node) => node.IsVisibleInTree() && (node.Text == expectedTitle || node.Text == plainTitle);
        string title = null, label = null;
        ReviewWitness Witness() => new(ReadPlayerClockGate(), game.GameMonth, game.Kernel.Month, World.LastMonth,
            game.SettledBusinessDays, game.StudioMonthFraction, game.ResMgr.Money,
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(game.ResMgr.Cashbook.ToArray(), Json))), game.IndustryWorldHash());
        var before = Witness();
        int wheels = 0, inputs = 0;
        string control = null;
        bool hit = false;
        SuccessionReceipt Stop(string reason) => new(title, label, control, hit, wheels, inputs, false, false, null, before, Witness(), reason);
        Button[] Matches() => game.UiLayer.FindChildren("DeferSuccession", "Button", true, false).OfType<Button>()
            .Where(b => b.IsVisibleInTree() && !b.Disabled && !b.IsQueuedForDeletion() && b.Text == expectedLabel &&
                b.GetParent() is VBoxContainer body && body.GetParent() is ScrollContainer scroll &&
                scroll.GetParent() is Panel panel && panel.GetParent() == game.UiLayer && !panel.IsQueuedForDeletion() &&
                body.GetChildren().OfType<Label>().Count(TitleMatches) == 1).ToArray();
        var targets = Matches();
        if (targets.Length != 1) return Stop("missing_or_ambiguous_succession");
        var button = targets[0];
        control = button.Name.ToString();
        label = button.Text;
        title = button.GetParent().GetChildren().OfType<Label>().Single(TitleMatches).Text;
        var container = (ScrollContainer)button.GetParent().GetParent();
        var window = (Panel)container.GetParent();
        var viewport = button.GetViewport();
        var bounds = container.GetGlobalRect().Intersection(window.GetGlobalRect()).Intersection(viewport.GetVisibleRect());
        bool Hover(Control target, Vector2 point)
        {
            viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
            var hovered = viewport.GuiGetHoveredControl();
            return hovered == target || hovered != null && target.IsAncestorOf(hovered);
        }
        bool Stable() => Witness() == before;
        bool SameTarget() => Matches() is { Length: 1 } matches && matches[0] == button;
        void Mouse(MouseButton index, Vector2 point, bool down) => viewport.PushInput(new InputEventMouseButton {
            ButtonIndex = index, Position = point, GlobalPosition = point,
            ButtonMask = index == MouseButton.Left && down ? MouseButtonMask.Left : 0, Pressed = down }, true);
        Vector2 Center() => button.GetGlobalTransformWithCanvas() * (button.Size / 2);
        while (wheels < 24 && !bounds.HasPoint(Center())) {
            if (!SameTarget() || !Stable() || !bounds.HasArea() || !Hover(container, bounds.GetCenter()))
                return Stop("succession_scroll_obscured");
            int old = container.ScrollVertical;
            Mouse(MouseButton.WheelDown, bounds.GetCenter(), true);
            Mouse(MouseButton.WheelDown, bounds.GetCenter(), false);
            wheels++;
            await Frame();
            AssertPausedClock(month);
            if (container.ScrollVertical <= old) return Stop("succession_scroll_unchanged");
        }
        var point = Center();
        hit = bounds.HasPoint(point) && Hover(button, point);
        if (!hit || !SameTarget() || !Stable()) return Stop("succession_button_obscured");
        byte[] oldBytes = CanonicalWorld();
        using var oldWorld = JsonDocument.Parse(oldBytes);
        Mouse(MouseButton.Left, point, true);
        inputs++;
        Mouse(MouseButton.Left, point, false);
        inputs++;
        for (int i = 0; i < 60 && GodotObject.IsInstanceValid(window) && window.IsInsideTree(); i++) await Frame();
        AssertPausedClock(month);
        bool closed = !GodotObject.IsInstanceValid(window) || !window.IsInsideTree();
        var after = Witness();
        byte[] newBytes = CanonicalWorld();
        using var newWorld = JsonDocument.Parse(newBytes);
        string prefix = FormattableString.Invariant($"succession-{month:D3}");
        File.WriteAllBytes(Path.Combine(output, prefix + "-before.world.json"), oldBytes);
        File.WriteAllBytes(Path.Combine(output, prefix + "-after.world.json"), newBytes);
        var original = oldWorld.RootElement;
        var updated = newWorld.RootElement;
        string[] Events(JsonElement root) => root.GetProperty("triggeredEvents").EnumerateArray().Select(x => x.GetString()).ToArray();
        var oldEvents = Events(original);
        var newEvents = Events(updated);
        var additions = newEvents.Except(oldEvents, StringComparer.Ordinal).ToArray();
        var history = original.GetProperty("founderSuccession");
        int terms = history.GetProperty("EarlierTerms").GetInt32() + history.GetProperty("Elections").GetArrayLength();
        string marker = FormattableString.Invariant($"founder-succession/deferred/{terms}/{game.GameYear}");
        bool onlyMarker = additions.SequenceEqual(new[] { marker }) && newEvents.Length == oldEvents.Length + 1 &&
            oldEvents.All(x => newEvents.Contains(x, StringComparer.Ordinal)) &&
            original.EnumerateObject().Count() == updated.EnumerateObject().Count() &&
            original.EnumerateObject().Where(p => p.Name != "triggeredEvents").All(p =>
                updated.TryGetProperty(p.Name, out var value) && p.Value.GetRawText() == value.GetRawText());
        bool accepted = closed && before.Gate.Modal && !after.Gate.Modal && onlyMarker &&
            before.Cash == after.Cash && before.Ledger == after.Ledger && before.Month == after.Month &&
            before.KernelMonth == after.KernelMonth && before.WorldMonth == after.WorldMonth &&
            before.Days == after.Days && before.Fraction == after.Fraction && before.Hash != after.Hash;
        return new(title, label, control, hit, wheels, inputs, closed, accepted, marker, before, after,
            accepted ? null : "succession_unconfirmed");
    }

    private async Task<ReviewClose> TryCloseReview(int month, Control overlay)
    {
        var ledger = game.ResMgr.Cashbook.ToArray();
        string ledgerHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(ledger, Json)));
        float cash = game.ResMgr.Money;
        bool Stable() => cash == game.ResMgr.Money && ledger.SequenceEqual(game.ResMgr.Cashbook) &&
            ledgerHash == Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(game.ResMgr.Cashbook.ToArray(), Json)));
        ReviewWitness Witness() => new(ReadPlayerClockGate(), game.GameMonth, game.Kernel.Month, World.LastMonth,
            game.SettledBusinessDays, game.StudioMonthFraction, game.ResMgr.Money,
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(game.ResMgr.Cashbook.ToArray(), Json))), game.IndustryWorldHash());
        Label heading = null;
        Button Match()
        {
            var all = ReviewOverlays();
            if (all.Length != 1 || all[0] != overlay || overlay.GetNodeOrNull<Panel>("ReleaseReview") is not { } panel ||
                !panel.IsVisibleInTree()) return null;
            var titles = panel.GetChildren().OfType<Label>().Where(l => l.IsVisibleInTree() &&
                !string.IsNullOrWhiteSpace(l.TooltipText) && l.Text == Loc.TrF("dev.review_title", l.TooltipText)).ToArray();
            if (titles.Length != 1) return null;
            heading = titles[0];
            var buttons = panel.GetChildren().OfType<Button>().Where(b => b.Name == "CloseReleaseReview" &&
                b.IsVisibleInTree() && !b.Disabled && b.Text == Loc.Tr("ui.got_it")).ToArray();
            return buttons.Length == 1 ? buttons[0] : null;
        }
        Button button = null;
        for (int frame = 0; frame < 600; frame++) {
            AssertPausedClock(month);
            if (!Stable() || !GodotObject.IsInstanceValid(overlay) || overlay.IsQueuedForDeletion()) return null;
            button = Match();
            if (button != null) break;
            await Frame();
        }
        if (button == null) return null;
        var vp = button.GetViewport();
        var point = button.GetGlobalTransformWithCanvas() * (button.Size / 2);
        if (!vp.GetVisibleRect().HasPoint(point)) return null;
        vp.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
        var hit = vp.GuiGetHoveredControl();
        if (Match() != button || !Stable() || hit != button && (hit == null || !button.IsAncestorOf(hit))) return null;
        string title = heading.Text, work = heading.TooltipText, label = button.Text;
        var before = Witness();
        bool stable = true;
        foreach (bool down in new[] { true, false }) {
            vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = point, GlobalPosition = point,
                ButtonMask = down ? MouseButtonMask.Left : 0, Pressed = down }, true);
            await Frame();
            AssertPausedClock(month);
            stable &= Stable();
        }
        for (int frame = 0; frame < 60 && GodotObject.IsInstanceValid(overlay) && overlay.IsInsideTree(); frame++) {
            await Frame();
            AssertPausedClock(month);
            stable &= Stable();
        }
        bool closed = !GodotObject.IsInstanceValid(overlay) || !overlay.IsInsideTree();
        return new(title, work, label, 2, closed, closed && stable, before, Witness());
    }

    private Dictionary<string, object> ObserveLaunchReach(HashSet<string> previous) => game.GetNode<GameDevManager>("GameDevManager")
        .ReleasedGameSources().Where(t => t.ExistingDesktopId != null && !previous.Contains(t.ExistingDesktopId))
        .ToDictionary(t => t.ExistingDesktopId, t => (object)new { sampledMonth = game.GameMonth,
            regions = RegionalMarket.Regions.Select(region => new { region,
                compatible = game.PreviewGameReach(t, region, t.Platform, game.GameMonth),
                channelOpen = game.FixF02PreviewGameChannel(region, true).Open }).ToArray() }, StringComparer.Ordinal);

    private object ObservePlatformOutcomes(GameProject[] titles, int month, HashSet<string> previouslyReleased,
        Dictionary<string, object> launchReach) =>
        titles.Where(t => t.ExistingDesktopId != null).OrderBy(t => t.ExistingDesktopId, StringComparer.Ordinal).Select(t => {
            var market = t.Market;
            var inventory = market?.TradeInventory;
            bool launch = !previouslyReleased.Contains(t.ExistingDesktopId);
            var receipts = market?.Receipts.Where(r => r.Month == month || (launch && r.Age == 0)).ToArray();
            return new { work = t.ExistingDesktopId, t.Name, systems = t.WizardPlan?.SystemIds, launch,
                launchReachSample = launchReach.GetValueOrDefault(t.ExistingDesktopId),
                receipts = receipts?.Select(r => new { r.Month, r.Age, orders = r.Audit?.Orders,
                    lines = r.Trade?.Lines.Select(l => new { l.Region, l.Sku, l.Route, l.Paid, l.Pirated,
                        l.Refunds, l.Stockout, l.Gross, l.Net }).ToArray() }).ToArray(),
                stock = inventory?.Stock.ToArray(), dealers = inventory?.Dealers.ToArray(),
                pipeline = inventory?.Orders.Where(b => b.Arrives > (market?.LastMonth ?? -1)).ToArray() };
        }).ToArray();

    private static bool NearFactor(float before, float after, float ratio) =>
        float.IsFinite(before) && float.IsFinite(after) && Math.Abs(after - before * ratio) <= 0.00001f * Math.Max(1, Math.Abs(after));

    private object ObserveBlockedDesk(Panel top)
    {
        var ui = game.UiLayer;
        Control Find(string name) => ui?.FindChild(name, true, false) as Control;
        bool Visible(Control c) => GodotObject.IsInstanceValid(c) && c.IsVisibleInTree();
        Rect2 Bounds(Control c) => new(c.GetGlobalTransformWithCanvas().Origin, c.Size * c.GetGlobalTransformWithCanvas().Scale.Abs());
        object ButtonEvidence(Button b) {
            var point = b.GetGlobalTransformWithCanvas() * (b.Size / 2);
            bool within = b.GetViewport().GetVisibleRect().HasPoint(point);
            for (Node p = b.GetParent(); within && p != null; p = p.GetParent())
                if (p is Control clip && clip.ClipContents) within = Bounds(clip).HasPoint(point);
            var review = Find("ReleaseReviewOverlay");
            return new { b.Text, b.TooltipText, enabled = !b.Disabled, centerWithinClips = within,
                centerCoveredByTop = Visible(top) && !top.IsAncestorOf(b) && Bounds(top).HasPoint(point),
                centerCoveredByReview = Visible(review) && !review.IsAncestorOf(b) && Bounds(review).HasPoint(point) };
        }
        object[] Rows(Control c) => !Visible(c) ? [] : c.FindChildren("*", "Button", true, false).OfType<Button>()
            .Where(Visible).Select(ButtonEvidence).ToArray();
        var entry = Find("DesktopInboxButton") as Button;
        var effective = typeof(GameManager).GetMethod("ShouldPauseForStudioEvent", Access);
        // Private evidence explains a stop only; it is never an input to Match().
        var sources = Read<System.Collections.IEnumerable>("_studioEvents").Cast<object>()
            .Where(item => (bool)effective.Invoke(game, [item])).Select(item => {
                object Property(string key) => item.GetType().GetProperty(key, Access)?.GetValue(item);
                var source = Property("IndustrySource");
                return new { key = Property("Key"), title = Property("Title"), createdMonth = Property("CreatedMonth"),
                    kind = source?.GetType().GetProperty("Kind", Access)?.GetValue(source), reportType = Property("ReportType"),
                    hasForm = Property("BuildForm") != null };
            }).ToArray();
        return new { entry = Visible(entry) ? ButtonEvidence(entry) : null,
            deskMessages = Rows(Find("StudioMessages")), inboxRows = Rows(Find("DesktopInbox")),
            topButtons = Rows(top), reviewOverlay = Visible(Find("ReleaseReviewOverlay")),
            canUseDesk = Read<bool>("CanUseDeskWindows"), sources };
    }

    private async Task<object> CaptureUiStop(int month)
    {
        object Witness() => new { gate = ReadPlayerClockGate(), cash = game.ResMgr.Money,
            observedClock = game.GameMonth, kernelClock = game.Kernel.Month, game.SettledBusinessDays,
            monthFraction = game.StudioMonthFraction, hash = game.IndustryWorldHash() };
        AssertPausedClock(month);
        var before = Witness();
        float cash = game.ResMgr.Money;
        Panel TopPanel() => Read<Stack<Panel>>("_openPanels").FirstOrDefault(p => GodotObject.IsInstanceValid(p) &&
            !p.IsQueuedForDeletion() && p.IsVisibleInTree() && game.IsTopManagementPanel(p));
        Panel top = null;
        for (int frame = 0; frame < 300; frame++) {
            await Frame();
            AssertPausedClock(month);
            Require(game.ResMgr.Money == cash, "cash changed while observing blocked UI");
            top = TopPanel();
            if (top != null && (!Read<bool>("ImportantEventWaiting") ||
                (successionOperator ? BoundEventDetail(top) : top.Name == "StudioEventDetail"))) break;
        }
        var controls = top?.FindChildren("*", "Control", true, false).OfType<Control>()
            .Where(c => c.IsVisibleInTree()).ToArray() ?? Array.Empty<Control>();
        var window = top == null ? null : new {
            name = top.Name.ToString(),
            title = controls.OfType<Label>().FirstOrDefault(l => l.Name == "WindowTitle")?.Text,
            text = controls.Select(c => c switch { Label l when l.Name != "WindowTitle" => l.Text,
                RichTextLabel r => r.GetParsedText(), _ => null }).Where(s => !string.IsNullOrWhiteSpace(s)).ToArray(),
            buttons = controls.OfType<Button>().Select(b => new { name = b.Name.ToString(), b.Text,
                enabled = !b.Disabled, b.TooltipText }).ToArray()
        };
        if (retroOperator) return new { before, after = Witness(), window, inputs = 0, desk = ObserveBlockedDesk(top) };
        return new { before, after = Witness(), window, inputs = 0 };
    }

    private void AssertUiFixtureClock() => Require(Read<bool>("_playerPaused") && game.GameMonth == 0 &&
        game.Kernel.Month == 0 && World.LastMonth == 0 && game.SettledBusinessDays == 0 && game.StudioMonthFraction == 0,
        "UI fixture moved time before manual step");

    private async Task FixtureFrame()
    {
        await Frame();
        AssertUiFixtureClock();
    }

    private async Task RunIndieFormFixture()
    {
        AssertUiFixtureClock();
        BlackSwanManager.RestoreReplay(game, [new("indie_spring", 6, 6, false, 0, new(), false, 6)]);
        Panel detail = null;
        for (int i = 0; i < 300; i++) {
            await FixtureFrame();
            detail = Read<Panel>("_studioEventDetail");
            if (GodotObject.IsInstanceValid(detail) && game.IsTopManagementPanel(detail)) break;
        }
        Require(GodotObject.IsInstanceValid(detail) && BoundEventDetail(detail) && game.IsTopManagementPanel(detail),
            "indie fixture did not open the native form");
        var chooser = detail.FindChildren("*", "OptionButton", true, false).OfType<OptionButton>().Single();
        var button = detail.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == Loc.Tr("popup.fan_ignore"));
        if (gateFixture == "indie-no-form") chooser.Hide();
        if (gateFixture == "indie-duplicate") button.GetParent().AddChild(new Button { Text = button.Text });
        if (gateFixture == "indie-disabled") button.Disabled = true;
        string before = game.IndustryWorldHash();
        var reply = await TryKeepTeam(0);
        bool positive = gateFixture == "indie-ignore";
        Require(positive ? reply is { Accepted: true, WindowClosed: true, Inputs: 2, IndieForm: not null } && detailFixtureInputs == 2 :
            reply == null && detailFixtureInputs == 0 && before == game.IndustryWorldHash(), "indie UI fixture mismatch");
        Emit(new { kind = "indie_fixture", mode = gateFixture, inputs = detailFixtureInputs,
            accepted = reply?.Accepted ?? false, before, after = game.IndustryWorldHash() });
        GD.Print($"LONGRUN_INDIE_FORM_PASS mode={gateFixture} inputs={detailFixtureInputs}");
    }

    private async Task RunDetailIdentityFixture()
    {
        AssertUiFixtureClock();
        // Same parent as a native management window. Let Godot allocate its unique suffix.
        var occupied = game.MakeWorkspaceWindow("QA occupied name", new(320, 200), new(320, 180));
        occupied.Name = "StudioEventDetail";
        BlackSwanManager.RestoreReplay(game,
            [new("genre_revival", 8, 8, false, 0, new() { ["genre_bonus_retro"] = 1.5f }, false, 3)]);
        DragPanel detail = null;
        for (int i = 0; i < 300; i++) {
            await FixtureFrame();
            detail = Read<Panel>("_studioEventDetail") as DragPanel;
            if (GodotObject.IsInstanceValid(detail) && game.IsTopManagementPanel(detail)) break;
        }
        Require(GodotObject.IsInstanceValid(detail) && game.IsTopManagementPanel(detail) &&
            detail.GetParent() == occupied.GetParent() && detail.Name == "StudioEventDetail2" && BoundEventDetail(detail),
            "fixture did not create the actual suffixed retro window");
        string realName = detail.Name.ToString();
        string buttonText = Loc.Tr("interface.swan.genre_revival.option_a");
        var option = detail.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == buttonText);
        if (gateFixture == "detail-duplicate") option.GetParent().AddChild(new Button { Text = buttonText });
        if (gateFixture == "detail-bad-suffix") detail.Name = "StudioEventDetail2X";
        if (gateFixture == "detail-obscured") {
            var cover = new Control { MouseFilter = Control.MouseFilterEnum.Stop, ZIndex = 100 };
            game.UiLayer.AddChild(cover);
            cover.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            cover.Size = game.GetViewport().GetVisibleRect().Size;
        }
        if (gateFixture == "detail-fake" || gateFixture == "detail-stale") {
            if (gateFixture == "detail-stale") {
                detail.QueueFree();
                Require(!game.IsTopManagementPanel(detail) || detail.IsQueuedForDeletion(), "detail did not become stale");
            }
            var fake = game.MakeWorkspaceWindow("QA lookalike", new(360, 230), new(320, 180));
            fake.Name = "StudioEventDetail3";
            if (fake.FindChild("WindowTitle", true, false) is Label heading)
                heading.Text = Loc.Tr("interface.swan.genre_revival.title");
            fake.AddChild(new Button { Text = buttonText });
            // Probe the formal type/name alone cannot authorize a different or stale instance.
            Require(!BoundEventDetail(fake), "unbound lookalike matched the production detail");
        }
        string before = game.IndustryWorldHash();
        var reply = await TryKeepTeam(0);
        bool positive = gateFixture == "detail-suffix";
        Require(positive ? reply is { Accepted: true, WindowClosed: true, Inputs: 2 } && detailFixtureInputs == 2 :
            reply == null && detailFixtureInputs == 0 && before == game.IndustryWorldHash(), "detail identity input regression");
        Emit(new { kind = "detail_identity_fixture", mode = gateFixture, name = realName, inputs = detailFixtureInputs,
            accepted = reply?.Accepted ?? false, before, after = game.IndustryWorldHash() });
        GD.Print($"LONGRUN_DETAIL_IDENTITY_PASS mode={gateFixture} inputs={detailFixtureInputs}");
    }

    private async Task<object> RunInboxFixture()
    {
        const string label = "Acknowledge QA clock fixture";
        bool unknown = gateFixture == "ui-unknown-form";
        int applied = 0;
        float cashBefore = game.ResMgr.Money;
        if (unknown)
            game.AddStudioEvent(null, null, "QA unknown form", "No supported option", Colors.White, [],
                important: true, buildForm: box => box.AddChild(new LineEdit { Name = "QaUnknownForm" }), urgentDecision: true);
        else
            game.ShowImportantEvent("QA known decision", "Choose the supported response", Colors.White,
                new GameManager.StudioEventOption(label, () => { applied++; return true; }, () => applied == 0));
        Panel detail = null;
        Button[] Options() => detail?.FindChildren("*", "Button", true, false).OfType<Button>()
            .Where(b => b.Text == label && b.IsVisibleInTree() && !b.Disabled).ToArray() ?? [];
        bool IsTop() => GodotObject.IsInstanceValid(detail) && detail.IsVisibleInTree() && game.IsTopManagementPanel(detail);
        bool Ready() => IsTop() && (unknown
            ? detail.FindChild("QaUnknownForm", true, false) is Control form && form.IsVisibleInTree()
            : Options().Length == 1);
        for (int i = 0; i < 300; i++) {
            await FixtureFrame();
            detail = Read<Panel>("_studioEventDetail");
            if (Ready()) break;
        }
        Require(Ready() && detail.Name == "StudioEventDetail" && game.UiLayer.IsAncestorOf(detail), "expected top inbox detail not ready");
        var blocked = ReadPlayerClockGate();
        Require(blocked.Blocked && blocked.ImportantEvent, "inbox didn't hold manual clock");
        int inputs = 0;
        if (!unknown) {
            var button = Options().Single();
            for (Node parent = button.GetParent(); parent != null; parent = parent.GetParent())
                if (parent is ScrollContainer scroll) { scroll.EnsureControlVisible(button); await FixtureFrame(); }
            for (int i = 0; i < 20; i++) await FixtureFrame(); // Settle normal detail/layout animation.
            Require(IsTop() && Options().SingleOrDefault() == button && applied == 0, "inbox option changed before click");
            var viewport = button.GetViewport();
            Vector2 point = button.GetGlobalTransformWithCanvas() * (button.Size / 2);
            Require(viewport.GetVisibleRect().HasPoint(point), "inbox answer outside viewport");
            viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
            var hovered = viewport.GuiGetHoveredControl();
            Require(hovered == button || hovered != null && button.IsAncestorOf(hovered), "inbox answer is occluded");
            foreach (bool down in new[] { true, false }) {
                viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = point, GlobalPosition = point,
                    ButtonMask = down ? MouseButtonMask.Left : 0, Pressed = down }, true);
                inputs++;
                await FixtureFrame();
            }
            for (int i = 0; i < 300 && (IsTop() || ReadPlayerClockGate().Blocked || applied != 1); i++) await FixtureFrame();
            await FixtureFrame();
        }
        var after = ReadPlayerClockGate();
        bool detailClosed = !GodotObject.IsInstanceValid(detail) || !detail.IsInsideTree();
        Require(unknown ? Ready() && after.ImportantEvent && after.Blocked && applied == 0 :
            detailClosed && !after.Blocked && applied == 1, "inbox fixture outcome not confirmed");
        return new { mode = gateFixture, topDetail = true, option = unknown ? null : label, inputs, applied, detailClosed,
            before = blocked, after, cashBefore, cashAfter = game.ResMgr.Money, observedClock = game.GameMonth,
            kernelClock = game.Kernel.Month, game.SettledBusinessDays, monthFraction = game.StudioMonthFraction };
    }

    private void EmitError(Exception ex)
    { if (evidence != null) Emit(new { kind = "error", month = last, error = ex.ToString() }); }

    private static (long Units, double Gross) Booked(GameSalesAccount book, int month)
    {
        var normal = book?.Receipts.LastOrDefault();
        var regional = book?.RegionalReceipts.LastOrDefault();
        return ((normal?.Month == month ? (long)normal.Units : 0) + (regional?.Month == month ? regional.Units : 0),
            (normal?.Month == month ? normal.Gross : 0) + (regional?.Month == month ? regional.Gross : 0));
    }

    private HashSet<string> IndependentHardwareSellers()
    {
        var method = typeof(GameManager).GetMethod("IndependentRival", Access);
        return World.Rivals.Firms.Where(f => f.Manufacturing != null && !f.AcquiredPlayerHardware && (bool)method.Invoke(game, [f]))
            .Select(f => IndustryReplay.StudioKey(f.Name)).ToHashSet(StringComparer.Ordinal);
    }

    private string Observe(int month, double closeMs, AIStudio[] before, object[] actions, SaleBook[] beforeSales,
        HashSet<ResourceManager.CashEntry> previousCash, HashSet<string> previouslyReleased, HashSet<string> independentHardwareBefore, ObservedGameTrade[] actionTrades, object controls, Dictionary<string, object> launchReach, SuccessionReceipt succession)
    {
        var timer = Stopwatch.StartNew();
        var world = World;
        var rivals = Rivals.Studios.ToDictionary(s => s.Name, StringComparer.Ordinal);
        var firms = world.Population.Active.Where(c => c.Id != 0).OrderBy(c => c.Id).ToArray();
        // Follow legal control (not the title's display name) for concentration. Use the booked month's owner.
        var parents = firms.ToDictionary(c => c.Id, c => c.ParentId);
        int Owner(int id) {
            var seen = new HashSet<int>();
            while (parents.TryGetValue(id, out int parent) && parent >= 0 && parents.ContainsKey(parent)) {
                Require(seen.Add(id), "cyclic legal control"); id = parent;
            }
            return parents.GetValueOrDefault(id, -1) == 0 ? 0 : id;
        }
        var byName = firms.ToDictionary(c => c.Name, c => c.Id, StringComparer.Ordinal);
        var archived = world.Population.Archive.Where(c => c.Closed == month).OrderBy(c => c.Id).ToArray();
        foreach (var row in world.Population.Archive) {
            byName.TryAdd(row.Name, row.Id);
            parents.TryAdd(row.Id, row.ParentId);
        }
        var closedStudios = before.Where(s => !rivals.ContainsKey(s.Name)).ToDictionary(s => s.Name, StringComparer.Ordinal);
        var sales = new List<object>();
        var archivedBooks = (world.ArchivedOriginalSales?.Values.AsEnumerable() ?? Enumerable.Empty<ArchivedOriginalSale>())
            .ToLookup(s => s.Publisher, s => s.Terms.Account, StringComparer.Ordinal);
        var studios = rivals.Values.Concat(closedStudios.Values).ToDictionary(s => s.Name, StringComparer.Ordinal);
        foreach (string name in studios.Keys.Concat(archivedBooks.Select(g => g.Key)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)) {
            var studio = studios.GetValueOrDefault(name);
            var accounts = (studio?.Releases.Select(r => r.MarketSales?.Account).Concat(studio.DelistedSales.Values.Select(r => r.Sales?.Account))
                ?? Enumerable.Empty<GameSalesAccount>()).Concat(archivedBooks[name]);
            var booked = accounts.Where(a => a != null).Distinct().Select(a => Booked(a, month)).ToArray();
            long units = booked.Sum(x => x.Units);
            double gross = booked.Sum(x => x.Gross);
            int releases = studio?.Releases.Count(r => r.ReleaseMonth == month) ?? archived.FirstOrDefault(c => c.Name == name)?.Works.Count(w => w.Month == month) ?? 0;
            if (releases != 0 || units != 0 || gross != 0) {
                int? id = byName.TryGetValue(name, out int legal) ? legal : null;
                sales.Add(new { studio = IndustryReplay.StudioKey(name), id, owner = id.HasValue ? Owner(id.Value) : (int?)null, releases, units, gross });
            }
        }
        var playerTitles = game.GetNode<GameDevManager>("GameDevManager").ReleasedGameSources().ToArray();
        Require(operated || playerTitles.Length == 0, "unexpected player release in zero-command career");
        var companies = firms.Select(c => {
            rivals.TryGetValue(c.Name, out var studio);
            return new { c.Id, c.Founded, tier = c.Tier.ToString(), operating = studio?.IsOperating,
                c.InRestructuring, phase = world.CompanyFinance.GetValueOrDefault(c.Id)?.Phase.ToString(),
                employees = studio?.EmployeeCount, contractWages = (studio?.IsOperating == true ? studio.ContractWages() : (float?)null) };
        }).ToArray();
        var finance = game.KernelLastStatement;
        Require(finance?.Month == month && game.KernelPreviousWorld?.Month == month, "missing published finance/world close");
        var audited = firms.Where(c => c.Tier == CompetitorTier.Full).Select(c => {
            Require(c.CashBook != null && rivals.ContainsKey(c.Name), $"missing audited wallet {c.Id}");
            var book = c.CashBook;
            var studio = rivals[c.Name];
            // Full replay at each December close; month-to-month comparison against the live voucher fold otherwise.
            var expected = month % 12 == 0 ? book.ReplayWallet() : book.ExpectedWallet;
            var terms = book.Vouchers.AsEnumerable().Reverse().TakeWhile(v => v.Month >= month).Where(v => v.Month == month)
                .GroupBy(v => v.Kind).OrderBy(group => group.Key)
                .ToDictionary(g => g.Key.ToString(), g => g.Sum(v => v.Amount));
            return new { c.Id, wallet = studio.Money, remainder = studio.CashRemainder.ToString("G29", CultureInfo.InvariantCulture),
                vouched = expected.Balance, vouchedRemainder = expected.Remainder.ToString("G29", CultureInfo.InvariantCulture), cashByKind = terms, vouchers = book.Vouchers.Count,
                eligibleResearch = c.AuditedOperatingBook?.Months.LastOrDefault(r => r.Month == month)?.EligibleResearch };
        }).ToArray();
        var macro = world.Economy?.Published;
        Require(macro?.Next.Closed == month, "missing sealed regional close");
        var markets = macro.Regions.OrderBy(r => r.Next.Area).Select(r => new {
            region = r.Next.Area.ToString(), basket = r.Next.Basket, r.Inflation, r.Next.WageMultiplier, r.Next.Employed, r.Unemployment,
            r.NominalConsumption, r.RealConsumption, r.Drawn, r.Repaid, r.WrittenOff,
            sectors = r.Markets.Select(x => new { product = x.Next.Product.ToString(), x.Next.Stock, x.Next.Stocked, x.Opening, x.Made, x.Arrived,
                x.Scrapped, x.BoundaryIn, x.BoundaryOut, x.Sold, x.Orders, x.Gross, x.Unfilled })
        }).ToArray();
        var matchedMacro = markets.Select(r => game.RegionalMacro(r.region)).ToArray();
        // The public UI deliberately redacts competitor installed-device facts.
        var ecosystem = game.ReadPlatformEcosystemFacts();
        var osAdoptions = game.OsProjects.RegionalMarketMonths.Values.Where(r => r.Month == month).ToArray();
        var models = world.Rivals.Firms.SelectMany(f => f.ShippedModels.Select(m => new { firm = IndustryReplay.StudioKey(f.Name), model = m.Key,
            m.Value.Players, shipped = m.Value.TotalShipped, m.Value.FirstShipment })).ToArray();
        var research = game.WorldTechnology.Snapshot().Where(r => r.Month == month && r.Kind == WorldTechEvidenceKind.Actual)
            .Select(r => new { r.TechId, r.CompanyId, r.Source, r.EvidenceId }).ToArray();
        // These observations are never passed into the player policy.
        object details = null;
        if (collectDetails) {
            string Group(int id) => id == 0 ? "player" : Owner(id) == 0 ? "affiliated" : "independent";
            var hardwareRows = macro.Applied.Where(v => v.Id.Close == month && v.Id.Business == "sale" &&
                    v.Entry is Sale { Product: Product.Devices, Intermediate: false, Units: > 0, Gross: > 0 })
                .OrderBy(v => v.Id.Actor, StringComparer.Ordinal).ThenBy(v => v.Id.Document, StringComparer.Ordinal)
                .ThenBy(v => v.Id.Line).ToArray();
            Require(hardwareRows.Select(v => v.Id).Distinct().Count() == hardwareRows.Length, "duplicate hardware sale voucher");
            var independentHardwareAfter = IndependentHardwareSellers();
            var modelKey = typeof(GameManager).GetMethod("RivalRegionalModel", BindingFlags.Static | BindingFlags.NonPublic);
            var retail = world.Rivals.Firms.Where(f => f.Manufacturing != null).Select(f => {
                string actor = IndustryReplay.StudioKey(f.Name);
                bool isIndependent = independentHardwareBefore.Contains(actor) && independentHardwareAfter.Contains(actor);
                var documents = f.Manufacturing.Models.Select(p => (string)modelKey.Invoke(null, [f, p]))
                    .SelectMany(model => new[] { model, model + "/cut" }).ToHashSet(StringComparer.Ordinal);
                var rows = hardwareRows.Where(v => v.Id.Actor == actor && documents.Contains(v.Id.Document)).ToArray();
                var close = f.Manufacturing.RecentRetail.SingleOrDefault(r => r.Month == month);
                long units = rows.Sum(v => ((Sale)v.Entry).Units);
                return new { actor, f.AcquiredPlayerHardware, ownerGroup = isIndependent ? "independent" :
                        byName.TryGetValue(f.Name, out int id) && Group(id) == "affiliated" ? "affiliated" : "unknown",
                    units, retailBookUnits = close?.Products.Sum(p => (long)p.Units),
                    rows = rows.Select(v => new { v.Id, area = v.Area.ToString(), ((Sale)v.Entry).Units, ((Sale)v.Entry).Gross }).ToArray() };
            }).Where(x => x.units > 0 || x.retailBookUnits.HasValue).ToArray();
            var employees = game.GetNode<EmployeeManager>("EmployeeManager").Employees;
            var paidContracts = game.ResMgr.Cashbook.Where(entry => !previousCash.Contains(entry) &&
                entry.Category == "outsource" && entry.ReasonKey == "cashbook.tx.contract_delivery" && entry.Amount > 0)
                .Select(entry => new { entry.AccountingMonth, entry.Day, entry.Detail, entry.Amount, entry.Balance }).ToArray();
            details = new {
                playerContractReceipts = paidContracts, playerActionWindowTrades = actionTrades,
                succession,
                playerWorkspace = operated ? new {
                    controls,
                    projects = game.GetNode<GameDevManager>("GameDevManager").Projects.Where(p => !p.IsReleased)
                        .Select(p => new { id = p.ExistingDesktopId, p.Name, phase = p.Phase.ToString(), p.DevProgress,
                            stage = p.StagePlan?.Target.ToString(), stageWork = p.StagePlan?.WorkDone,
                            prototype = p.Blueprint?.Prototype?.Phase.ToString() }).ToArray(),
                    teams = game.GetNode<TeamManager>("TeamManager").Teams.Select(t => new { id = t.DesktopId,
                        t.Name, task = t.Task.ToString(), members = t.Members.Count, project = t.CurrentProject?.ExistingDesktopId,
                        t.OutsourceMonthsRemaining }).ToArray()
                } : null,
                actions, gameTrades = ObserveGameTrades(month, beforeSales),
                playerPlatformOutcomes = reviewOperator ? ObservePlatformOutcomes(playerTitles, month, previouslyReleased, launchReach) : null,
                playerGameReleases = playerTitles.Where(p => p.ExistingDesktopId != null && !previouslyReleased.Contains(p.ExistingDesktopId))
                    .Select(p => new { work = p.ExistingDesktopId, p.Name, p.Platform }).OrderBy(p => p.work, StringComparer.Ordinal).ToArray(),
                playerEmployees = employees.Count, playerContractWages = employees.Sum(e => (double)e.Salary),
                talentApplicants = Read<TalentMarket>("_recruitment")?.Applicants.GroupBy(person => person.Domain)
                    .OrderBy(g => g.Key).Select(g => new { domain = g.Key.ToString(), count = g.Count() }).ToArray(),
                companies = firms.Select(c => new { c.Id, ownerGroup = Group(c.Id), employees = rivals.GetValueOrDefault(c.Name)?.EmployeeCount }).ToArray(),
                independentAiGameReleases = studios.Values.Where(s => byName.TryGetValue(s.Name, out int id) && Group(id) == "independent")
                    .Sum(s => s.Releases.Count(r => r.ReleaseMonth == month)),
                hardwareInstallBatches = game.HardwareDevelopment.HardwareSystemSales
                    .Where(s => s.Month == month || s.OsInstallMonth == month).ToArray(),
                hardwareRetail = retail,
                unclassifiedHardwareSales = hardwareRows.Where(v => !retail.Any(f => f.rows.Any(r => r.Id == v.Id)))
                    .Select(v => new { v.Id, ownerGroup = v.Id.Actor == "player" ? "player" : "unknown", area = v.Area.ToString(), ((Sale)v.Entry).Units, ((Sale)v.Entry).Gross }).ToArray(),
                osProjects = game.OsProjects.Projects.Select(p => new { p.Id, p.CompanyId, p.Status, p.CompletedPersonYears }).ToArray(),
                hardwarePaidExternal = (long?)null,
                hardwareLimitations = new[] { "No complete per-seller terminal net paid/return ledger.",
                    "Rival independence is checked at the opening and closing boundaries; intra-close ownership is unproven.",
                    "Shipment and OS batches are separately reported." }
            };
        }
        string hash = game.IndustryWorldHash();
        timer.Stop();
        Emit(new { kind = "month", seed, month, date = Epoch.AddMonths(month - 1).ToString("yyyy-MM", CultureInfo.InvariantCulture),
            hash, closeMs, observeMs = timer.Elapsed.TotalMilliseconds, game.SettledBusinessDays, sales, companies,
            closures = archived.Select(c => new { c.Id, c.Closed, c.UnpaidDebt, bankrupt = studios.GetValueOrDefault(c.Name)?.MarketRecord.Bankrupt,
                phase = world.CompanyFinance.GetValueOrDefault(c.Id)?.Phase.ToString() }),
            research, models, ecosystem, osAdoptions, matchedMacro, markets, audited, finance, pendingGames = Rivals.UpcomingReleases.Count,
            playerFinancePhase = game.GetCompanyFinance().Phase.ToString(), rivalShipments = game.KernelPreviousWorld.RivalShipments,
            details });
        return hash;
    }
}
#endif
