#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Text.Json;

public partial class UnitFirmProductionProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            string profile = System.Environment.GetEnvironmentVariable("DM_UNIT_FIRM_PROFILE");
            string directory = System.IO.Path.GetFullPath(OS.GetUserDataDir());
            if (string.IsNullOrEmpty(profile) || !directory.StartsWith(System.IO.Path.GetFullPath(profile) +
                System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Use an isolated workspace profile via DM_UNIT_FIRM_PROFILE");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.TutorialCompleted = true;
            GD.Seed(198001);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(198001);
            game.Founder.HasCreated = true;
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print($"UNIT FIRM PRODUCTION START mvid={typeof(GameManager).Assembly.ManifestModule.ModuleVersionId} user={directory}");
            game.CheckUnitFirmProduction();
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void CheckUnitFirmProduction()
    {
        static void Check(bool okay, string reason)
        {
            if (!okay) throw new InvalidOperationException(reason);
        }
        const long q = DmFirmPrefixState.Denominator;
        var isolated = new DmFirmPrefixState();
        var one = new DmFirmPrefixVector(1, 1, 1);
        var group = new DmFirmPrefixCurve("group/1", 0, new(2 * q, 360, -3 * q));
        var shortExposure = one with { Profit = -1 };
        string a = DmFirmPrefixState.StreamId(1, "SIM", "fixture"), b = DmFirmPrefixState.StreamId(2, "SIM", "fixture");
        Check(isolated.TryClose(a, group, 0, 1, one, out var gain) &&
            gain.Amount == new DmFirmPrefixVector(2, 1, -3) && isolated.Positions[a].Profit.Tail == 60, "first firm has gain and independent signed cash");
        Check(isolated.TryClose(b, group, 0, 1, shortExposure, out var loss) &&
            loss.Amount == new DmFirmPrefixVector(2, -1, -3) && isolated.Positions[b].Profit.Tail == -60, "same group keeps negative tail on second company");
        var next = new DmFirmPrefixCurve("group/2", 1, new(0, -150, 0));
        Check(isolated.TryClose(a, next, 1, 2, one, out var moved) &&
            moved.Amount.Profit == -1 && isolated.Positions[a].Profit == new DmFirmPrefixAnchor(0, 210) &&
            isolated.Positions[b].Profit == new DmFirmPrefixAnchor(-1, -60), "group switch carries mixed-sign exact anchor and leaves other firm untouched");
        var restored = JsonSerializer.Deserialize<DmFirmPrefixState>(JsonSerializer.Serialize(isolated));
        restored.Validate(2);
        Check(!restored.TryClose(a, group, 0, 1, one, out var replayed) && replayed == gain && restored.Receipts.Count == 3,
            "old group receipt replays after save without moving the current anchor");

        var journal = new StudioCashBook { Month = 1, Opening = 10 };
        journal.Vouchers.Add(new(1, StudioCashKind.Expense, "opening-month", -3, StudioCashRounding.Nearest) { ExactAmount = -3m });
        journal.Vouchers.Add(new(2, StudioCashKind.Expense, "second-month", -2, StudioCashRounding.Nearest) { ExactAmount = -2m });
        journal.Vouchers.Add(new(3, StudioCashKind.Sale, "third-month", 4, StudioCashRounding.Nearest) { ExactAmount = 4m });
        Check(restored.ClosedCash(journal, 1) == null && restored.ClosedCash(journal, 2) == -2m &&
            restored.ClosedCash(journal, 3) == 4m, "cash reconstructs the authoritative voucher boundaries and hides a partial opening month");
        var retried = new DmFirmPrefixState();
        var uninterrupted = new DmFirmPrefixState();
        var retryJournal = new StudioCashBook { Month = 1, Opening = 10 };
        retryJournal.Vouchers.Add(journal.Vouchers[0]);
        retryJournal.Vouchers.Add(journal.Vouchers[1]);
        Check(retried.ClosedCash(retryJournal, 2) == -2m, "failed close populates the derived cash cursor");
        // Restore the voucher list in place, retaining the same cash-book identity.
        retryJournal.Vouchers.RemoveAt(1);
        retried.ClearCashCursorsAfterRollback();
        retried.ClearCashCursorsAfterRollback();
        retryJournal.Vouchers.Add(new(2, StudioCashKind.Expense, "retry-month", -1, StudioCashRounding.Nearest) { ExactAmount = -1m });
        retryJournal.Vouchers.Add(new(2, StudioCashKind.Sale, "retry-receipt", 6, StudioCashRounding.Nearest) { ExactAmount = 6m });
        retryJournal.Vouchers.Add(journal.Vouchers[2]);
        var cleanJournal = new StudioCashBook { Month = 1, Opening = 10, Vouchers = retryJournal.Vouchers.ToList() };
        foreach (int month in new[] { 2, 3 })
        {
            decimal expectedCash = month == 2 ? 5m : 4m;
            decimal? retriedCash = retried.ClosedCash(retryJournal, month);
            decimal? cleanCash = uninterrupted.ClosedCash(cleanJournal, month);
            Check(retriedCash == expectedCash && retriedCash == cleanCash, $"retry cash matches uninterrupted close in month {month}");
            retried.RecordClosedMonth(month, [new(1, "group/1", null, null, (long)(retriedCash.Value * 100m))]);
            uninterrupted.RecordClosedMonth(month, [new(1, "group/1", null, null, (long)(cleanCash.Value * 100m))]);
        }
        Check(JsonSerializer.Serialize(retried) == JsonSerializer.Serialize(uninterrupted),
            "retry and uninterrupted runs produce equal cash projections, anchors and receipts");
        restored.RecordClosedMonth(2, [new(1, "group/1", 10, 7, -200), new(2, "group/1", 5, -7, null)]);
        var groupTotal = restored.ClosedAccounts[2].Groups.Single();
        Check(groupTotal == new DmFirmClosedTotals("group/1", 2, 15, 7, 7, -200, 2, 2, 1),
            "sealed group keeps gains, losses and missing cash coverage separate");
        restored.ValidateIncremental(2, 1);
        restored.Validate(2);

        Check(HasIndustryCampaign, "industry opening initialized");
        DynamicMarket.Enterprise = null; // Explicit legacy fixture, independent of the new-career opening policy.
        _devMgr.IsListed = true;
        GameMonth = 1;
        decimal oldDue = OperatingCompany.AdministrativeDue;
        CloseCompanyAdministrativeCosts();
        Check(OperatingCompany.AdministrativeDue > oldDue && DynamicMarket.Enterprise == null, "missing enterprise block follows the original payable path");

        GameMonth = 2;
        var enterprise = new DmEnterpriseState { EffectiveMonth = 2, LastCommittedMonth = 1 };
        DynamicMarket.Enterprise = enterprise;
        _res.Money = 1_000_000;
        decimal PlayerCash() => _res.AvailableForBank(decimal.MaxValue);
        decimal beforePlayerCash = PlayerCash();
        int vouchers = _res.Cashbook.Count;
        oldDue = OperatingCompany.AdministrativeDue;
        CloseCompanyAdministrativeCosts();
        decimal bill = OperatingCompany.AdministrativeDue - oldDue;
        CloseCompanyAdministrativeCosts();
        Check(bill > 0 && OperatingCompany.AdministrativeDue == oldDue + bill && PlayerCash() == beforePlayerCash &&
            _res.Cashbook.Count == vouchers, "player accrual posts once without a cash voucher");
        var player = enterprise.Prefix.Receipts.Values.Single();
        Check(player.From == 1 && player.Through == 2 && player.Amount == new DmFirmPrefixVector(0, -(long)(bill * 100m), 0),
            "first player receipt anchors at activation without backfilling the old fee");
        PayCompanyAdministrativeCosts();
        PayCompanyAdministrativeCosts();
        var playerPayment = _res.Cashbook.Skip(vouchers).Single(row => row.Category == "company_administration");
        Check(playerPayment.ExactPosting == -(oldDue + bill) && OperatingCompany.AdministrativeDue == 0 &&
            beforePlayerCash - PlayerCash() == oldDue + bill && enterprise.Prefix.Receipts.Count == 1,
            "player pays the payable once without duplicating the prefix expense");

        var studio = _competitor.OperatingStudios.First();
        studio.IsListed = true;
        int company = CompetitorCompanyId(studio.Name);
        string rivalStream = DmFirmPrefixState.StreamId(company, "SIM", "company-administration");
        decimal oldRivalDue = studio.Payroll?.AdministrationDue ?? 0m;
        studio.OpenOperatingBooks(StudioPostingMonth);
        decimal quote = RivalCompanyAdministration(studio);
        Check(quote > 0 && enterprise.Prefix.Receipts.Count == 1, "rival forecast is read-only");
        studio.BillStaff(GameMonth);
        studio.BillStaff(GameMonth);
        var rival = enterprise.Prefix.Receipts.Values.Single(row => row.Stream == rivalStream);
        Check(studio.Payroll.AdministrationDue == oldRivalDue + quote &&
            rival.Amount == new DmFirmPrefixVector(0, -(long)(quote * 100m), 0), "AI payroll bills the same quote once on its own payable");
        // Billing may already pay senior payroll, rent and insurance. Baseline after those payments.
        decimal beforeRivalCash = studio.Wallet.Available;
        double beforeRivalCost = studio.FinanceBook.Period(StudioPostingMonth).Cost;
        decimal expected = Math.Min(beforeRivalCash, oldRivalDue + quote);
        studio.PayStudioAdministration();
        studio.PayStudioAdministration();
        double afterRivalCost = studio.FinanceBook.Period(StudioPostingMonth).Cost;
        Check(beforeRivalCash - studio.Wallet.Available == expected && studio.Payroll.AdministrationDue == oldRivalDue + quote - expected &&
            Math.Abs(afterRivalCost - beforeRivalCost - (double)expected) < .001 && enterprise.Prefix.Receipts.Count == 2,
            "AI payment clears its own payable and records its cash expense once without a second prefix receipt");
        enterprise.Begin(GameMonth, GameMonth - 1);
        enterprise.Units.Month = GameMonth;
        enterprise.Units.Independent = [new(company, DmFirmUnitLevel.PendingCountry, null, -1)];
        Kernel.Finance.Statements.Add(new(GameMonth, 100, 104, 13, 9, 0, 0, 0, 0, 8, -2, 0, 0, 0, 0, false));
        RecordDmFirmClosedAccounts(GameMonth);
        RecordDmFirmClosedAccounts(GameMonth);
        var observed = enterprise.Prefix.ClosedAccounts[GameMonth].Rows;
        Check(observed.Length == 2 && observed[0] == new DmFirmClosedRow(0, "company/0", 800, -200, 400) &&
            observed[1].Company == company && observed[1].Profit.HasValue && enterprise.Prefix.Receipts.Count == 4 &&
            OperatingCompany.AdministrativeDue == 0 && _res.Cashbook.Count == vouchers + 1,
            "production close projects sealed rows without reissuing administrative payables or cash");
        var finance = Kernel.Finance;
        // Seal the current posting bucket, then issue a real creditor-category wallet voucher
        // on that same game day, as a completed workout sale does.
        finance.Pending = new();
        const decimal latePayment = 7m;
        int nextBookMonth = KernelNextBookMonth;
        Check(nextBookMonth == GameMonth + 1 && _res.PostExactCorporateCash(-latePayment, "corporate_investment",
            "reference.workout.creditors") && finance.Pending.Payments == (double)latePayment,
            "after statement close a same-day payment goes to the next journal");
        RecordDmFirmClosedAccounts(GameMonth);
        Check(enterprise.Prefix.ClosedAccounts[GameMonth].Rows[0] == observed[0] &&
            finance.Statements[^1].Payments == 9, "late debit does not revise the sealed month");
        enterprise.Prefix.ValidateIncremental(GameMonth, 2);
        enterprise.Prefix.Validate(GameMonth);
        var nextRow = finance.Close(KernelRules, nextBookMonth, _res.Money, 0, 0);
        var lateVoucher = _res.Cashbook.Single(row => row.ReasonKey == "reference.workout.creditors");
        Check(nextRow.Payments == (double)latePayment && finance.Pending.Payments == 0 &&
            lateVoucher.ExactPosting == -latePayment,
            "the following statement consumes the late payment exactly once");
        var subsequent = finance.Close(KernelRules, nextBookMonth + 1, _res.Money, 0, 0);
        Check(subsequent.Payments == 0, "a later statement cannot count the earlier creditor voucher again");
        GD.Print($"UNIT FIRM PRODUCTION PASS player_cents={bill * 100m} rival_cents={quote * 100m} prefix_receipts={enterprise.Prefix.Receipts.Count}");
    }
}
#endif
