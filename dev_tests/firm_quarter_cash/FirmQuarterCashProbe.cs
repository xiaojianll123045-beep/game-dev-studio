#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class FirmQuarterCashProbe : Node
{
    private const string Scene = "res://dev_tests/firm_quarter_cash/FirmQuarterCashProbe.tscn";
    private readonly Dictionary<(string Firm, int? Model), SpotEvidence> spots = new();
    private readonly HashSet<(string Firm, string Stage)> firmWindows = new();
    private readonly HashSet<(string Firm, StudioCashBook Book, int Index)> vouchers = new();
    private readonly HashSet<string> covered = new(StringComparer.Ordinal);
    private int observedAudited, observedWithoutVouchers;

    private sealed class SpotEvidence
    {
        internal readonly HashSet<string> PaidSuppliers = new(StringComparer.Ordinal);
        internal bool Audited = true;
        internal bool Ended;
        internal int Units;
    }

    public override async void _Ready()
    {
        try {
            Require(SceneFilePath == Scene && SteamManager.QaIsolationActive && !SteamManager.Initialized &&
                DisplayServer.GetName() == "headless", "requires the isolated headless Debug scene");
            Require(Guid.TryParse(OS.GetEnvironment("GDT_FIRM_QUARTER_CASH_QA_MVID"), out var mvid) &&
                mvid == typeof(GameManager).Module.ModuleVersionId, "loaded assembly differs from the launcher lock");
            string[] args = OS.GetCmdlineUserArgs();
            if (args.Length != 2 || !int.TryParse(args[0], out int year) ||
                !int.TryParse(args[1], out int through) || through < 1)
                throw new ArgumentException("Use <opening year> <months to close>");
            var game = await StartCareer(year);
            game.FactoryCashQaObserver = Observe;
            try {
                for (int month = 1; month <= through; month++) {
                    spots.Clear();
                    firmWindows.Clear();
                    vouchers.Clear();
                    Require(game.StepIndustryMonth() && game.GameMonth == month && game.Kernel.Month == month &&
                        game.Kernel.InFlight == null, $"month {month} did not commit");
                    Require(spots.Values.All(spot => spot.Ended), $"month {month} left an unfinished spot request");
                }
            } finally { game.FactoryCashQaObserver = null; }

            string[] required = ["sync", "no-device", "unqualified", "spot-batch", "spot-end", "split-spot", "zero-production", "retail", "quarter-close"];
            string[] missing = required.Where(name => !covered.Contains(name)).ToArray();
            GD.Print($"FIRM QUARTER CASH coverage={string.Join(",", covered.OrderBy(name => name, StringComparer.Ordinal))} " +
                $"auditedWindows={observedAudited} windowsWithoutVouchers={observedWithoutVouchers}");
            if (missing.Length > 0) {
                GD.Print($"FIRM QUARTER CASH INCOMPLETE missing={string.Join(",", missing)}");
                GetTree().Quit(2);
                return;
            }
            GD.Print("FIRM QUARTER CASH PASS");
            GetTree().Quit(0);
        } catch (Exception error) {
            GD.PrintErr($"FIRM QUARTER CASH FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private void Observe(GameManager.FactoryCashWindow window)
    {
        var before = window.Before;
        var after = window.After;
        string context = $"M{window.Month} {window.Firm}/{window.Model} {window.Stage} {window.Supplier}";
        double expected = before.QuarterCash + ((double)after.Wallet.Balance - before.Wallet.Balance);
        bool retail = window.Stage == "retail";
        bool closes = retail && before.Quarter < window.Month / 3;
        Require(after.QuarterCash == (closes ? 0 : expected) &&
            after.ClosedCash == (closes ? expected : before.ClosedCash) &&
            after.Quarter == (closes ? window.Month / 3 : before.Quarter), $"{context}: cash window does not reconcile");
        if (closes) Require(after.CloseMonth == window.Month, $"{context}: quarter close month");
        else if (!retail || before.CloseMonth.HasValue)
            Require(after.CloseMonth == before.CloseMonth, $"{context}: quarter close month changed");

        bool audited = window.Vouchers != null;
        Require(audited || before.Book == null && after.Book == null, $"{context}: voucher list replaced or shortened");
        if (audited) {
            observedAudited++;
            var wallet = before.Wallet;
            Require(window.Vouchers.Length == after.FirstVoucher - before.FirstVoucher, $"{context}: incomplete voucher range");
            for (int i = 0; i < window.Vouchers.Length; i++) {
                var voucher = window.Vouchers[i];
                Require(voucher.Month == window.Month && vouchers.Add((window.Firm, before.Book, before.FirstVoucher + i)),
                    $"{context}: voucher was reused or posted in a different month");
                wallet = wallet.Post(voucher.Amount, voucher.Round, voucher.ExactAmount);
            }
            Require(wallet == after.Wallet, $"{context}: vouchers do not reproduce wallet balance and remainder");
        } else observedWithoutVouchers++;

        if (window.Stage != "spot-batch")
            Require(firmWindows.Add((window.Firm, window.Stage)), $"{context}: repeated cash window");

        bool paid = audited && window.Vouchers.Any(v => (v.ExactAmount ?? (decimal)v.Amount) < 0);
        if (window.Stage is "spot-open" or "spot-batch" or "spot-end")
            ObserveSpot(window, audited, paid, context);
        if (!audited) return;
        if ((window.Stage is "sync" or "no-device" or "unqualified") && before.Wallet.Balance != after.Wallet.Balance)
            RecordCoverage(window.Stage, window);
        if (window.Stage == "sync" && window.Built == 0 && paid && before.Wallet.Balance != after.Wallet.Balance)
            RecordCoverage("zero-production", window);
        if (retail && before.Wallet.Balance != after.Wallet.Balance) {
            if (!closes) RecordCoverage("retail", window);
            else if (before.Quarter >= 0) RecordCoverage("quarter-close", window);
        }
    }

    private void ObserveSpot(GameManager.FactoryCashWindow window, bool audited, bool paid, string context)
    {
        var key = (window.Firm, window.Model);
        if (window.Stage == "spot-open") {
            Require(spots.TryAdd(key, new() { Audited = audited }), $"{context}: duplicate spot request");
            return;
        }
        Require(spots.TryGetValue(key, out var spot) && !spot.Ended, $"{context}: callback outside an open request");
        spot.Audited &= audited;
        if (window.Stage == "spot-batch") {
            spot.Units += window.PaidUnits;
            if (window.PaidUnits > 0 && audited) {
                Require(paid && spot.PaidSuppliers.Add(window.Supplier), $"{context}: missing debit or duplicate supplier");
                RecordCoverage("spot-batch", window);
            }
            return;
        }
        spot.Ended = true;
        Require(window.PaidUnits == spot.Units && window.Built >= spot.Units, $"{context}: termination omitted or repeated a batch");
        if (spot.Audited && spot.PaidSuppliers.Count >= 2) RecordCoverage("split-spot", window);
        if (spot.Audited && paid && window.Before.Wallet.Balance != window.After.Wallet.Balance) {
            RecordCoverage("spot-end", window);
        }
    }

    private void RecordCoverage(string name, GameManager.FactoryCashWindow window)
    {
        if (!covered.Add(name)) return;
        var before = window.Before;
        var after = window.After;
        GD.Print(FormattableString.Invariant($"FIRM QUARTER CASH SAMPLE {name} month={window.Month} firm={window.Firm} model={window.Model} supplier={window.Supplier} built={window.Built} paidUnits={window.PaidUnits} money={before.Wallet.Balance:R}/{after.Wallet.Balance:R} quarterCash={before.QuarterCash:R}/{after.QuarterCash:R} closedCash={before.ClosedCash:R}/{after.ClosedCash:R} vouchers=[{before.FirstVoucher},{after.FirstVoucher})"));
    }

    private async Task<GameManager> StartCareer(int year)
    {
        const ulong seed = 198001;
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = 1;
        Loc.Init();
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GD.Seed(seed);
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.EnableIndustryHeadless();
        game.SetIndustryReplaySeed(seed);
        string region = EconomicRegionCatalog.ForEconomy("USA");
        game.SetCareerOpening(year, region, WorldOpening.For(year).Area(region).StandardCash, "USA");
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "QA Firm Quarter Cash";
        game.Paused = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int frame = 0; frame < 300 && (game.AnnualHistory == null || game.Engines.Count == 0); frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Require(game.HasIndustryCampaign && game.HasStudioClock && game.AnnualHistory != null && game.Engines.Count > 0 &&
            game.GameMonth == 0 && game.Kernel.Month == 0 && game.ReplayStreams?.Seed == seed, "formal M0 career did not open");
        game.SetStudioClockPaused(true);
        game.SetProcess(false);
        game.CloseAll();
        return game;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
