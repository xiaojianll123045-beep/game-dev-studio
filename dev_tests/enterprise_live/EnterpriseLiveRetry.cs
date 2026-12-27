#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    private const string EnterpriseQaFailedExpense = "qa-retry-aborted-expense";
    private const decimal EnterpriseQaFailedExpenseAmount = -123_456.78m;

    private sealed class EnterpriseQaInjectedFailure : Exception { }

    internal long EnterpriseQaFailAfterClosedAccounts(int id)
    {
        int opening = GameMonth;
        int target = opening + 1;
        var prefix = DynamicMarket.Enterprise.Prefix;
        var studio = RivalStudio(PopulationById(id).Name);
        var journal = studio.CashCompany.CashBook;
        int voucherCount = journal.Vouchers.Count;
        var openingWallet = studio.Wallet;
        long? seenCash = null;
        bool caught = false;
        EnterpriseLiveProbe.Check(KernelAfterFirmClosedAccountsProbe == null, "fault hook starts unoccupied");
        StudioMonthPhaseCompleted += AddFailedExpense;
        KernelAfterFirmClosedAccountsProbe = Inject;
        try
        {
            StepIndustryMonth();
        }
        catch (EnterpriseQaInjectedFailure)
        {
            caught = true;
        }
        finally
        {
            KernelAfterFirmClosedAccountsProbe = null;
            StudioMonthPhaseCompleted -= AddFailedExpense;
        }

        EnterpriseLiveProbe.Check(caught && seenCash.HasValue, "production month command propagated the injected failure");
        EnterpriseLiveProbe.Check(GameMonth == opening && Kernel.Month == opening && !Kernel.InFlight.HasValue &&
            !Kernel.Interrupted && DynamicMarket.Enterprise.OpenMonth == null &&
            DynamicMarket.Enterprise.LastCommittedMonth == opening, "formal month undo restores the committed clock and watermarks");
        EnterpriseLiveProbe.Check(ReferenceEquals(prefix, DynamicMarket.Enterprise.Prefix) &&
            ReferenceEquals(journal, RivalStudio(PopulationById(id).Name).CashCompany.CashBook),
            "rollback retains the same prefix and journal objects, exercising the original cash cursor key on retry");
        EnterpriseLiveProbe.Check(!prefix.ClosedAccounts.ContainsKey(target) && journal.Vouchers.Count == voucherCount &&
            !journal.Vouchers.Any(row => row.Source == EnterpriseQaFailedExpense) &&
            studio.Wallet == openingWallet && journal.ReplayWallet() == openingWallet,
            "rollback discards partial closed accounts, the failed voucher and the wallet change");
        return seenCash.Value;

        void AddFailedExpense(MonthClosePhase phase)
        {
            if (phase != MonthClosePhase.AdministrativeCosts) return;
            studio.PostCash((double)EnterpriseQaFailedExpenseAmount, StudioCashKind.Expense, EnterpriseQaFailedExpense,
                exact: EnterpriseQaFailedExpenseAmount);
        }

        void Inject(GameManager game)
        {
            EnterpriseLiveProbe.Check(ReferenceEquals(game, this) && KernelAfterFirmClosedAccountsProbe == null,
                "one-shot fault hook runs for the isolated career and is cleared before invocation");
            var enterprise = DynamicMarket.Enterprise;
            EnterpriseLiveProbe.Check(GameMonth == target && enterprise.OpenMonth == target &&
                enterprise.LastCommittedMonth == opening, "fault lands after accounts and before enterprise commit");
            var marked = journal.Vouchers.Where(row => row.Source == EnterpriseQaFailedExpense).ToArray();
            EnterpriseLiveProbe.Check(marked.Length == 1 && marked[0].Month == target &&
                marked[0].Kind == StudioCashKind.Expense && marked[0].ExactAmount == EnterpriseQaFailedExpenseAmount &&
                journal.Vouchers.Skip(voucherCount).Any(row => ReferenceEquals(row, marked[0])),
                "failed branch appended exactly one marked expense of -123456.78");
            seenCash = EnterpriseQaReadRetryCash(id);
            GD.Print($"ENTERPRISE_LIVE RETRY INJECT month={target} company={id} cash={seenCash} vouchers={journal.Vouchers.Count}");
            throw new EnterpriseQaInjectedFailure();
        }
    }

    internal long EnterpriseQaReadRetryCash(int id)
    {
        var rows = DynamicMarket.Enterprise.Prefix.ClosedAccounts[GameMonth].Rows;
        return rows.Single(row => row.Company == id).Cash ?? throw new InvalidOperationException("Retry company needs a fully covered cash month");
    }

    internal string EnterpriseQaCaptureRetryJournals(int[] pair) => JsonSerializer.Serialize(new
    {
        Player = _res.Cashbook.ToArray(),
        Companies = pair.Select(id => new { Id = id, Book = RivalStudio(PopulationById(id).Name).CashCompany.CashBook }).ToArray()
    });
}
#endif
