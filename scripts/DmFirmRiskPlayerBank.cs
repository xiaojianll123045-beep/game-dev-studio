using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private const string DmBankSource = "scheduled-player-bank-installment";
    private const string DmBankRetrySource = "player-bank-retry";
    private const int DmBankPhase = (int)MonthClosePhase.DebtService + 1;
    private bool _dmPlayerBankPaying;

    private static string DmBankId(long contract, int sequence) => FormattableString.Invariant($"player-bank/{contract}/{sequence}");

    private void ClearDmFirmRiskQueuesAfterRollback() => DynamicMarket.Enterprise?.Risk?.RebuildQueues();

    private void ScheduleDmPlayerBankDue()
    {
        if (!HasIndustryCampaign || DynamicMarket.Enterprise is not { } enterprise) return;
        var risk = enterprise.Risk;
        bool enabled = !_gameOver && !TerminalDefault && !PlayerFinanceFrozen && ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem);
        var bill = enabled ? Loan.PreviewNextBankBill() : null;
        string id = null;
        if (bill is { Total: > 0 })
        {
            Loan.StartBankSchedule();
            id = DmBankId(Loan.BankIdentity.Contract, Loan.NextBankSequence);
        }
        var at = new DmFirmRiskPoint(checked(GameMonth + 1), DmBankPhase);
        foreach (var existing in risk.Pending.Values.Where(row => row.Source == DmBankSource && row.Id != id &&
            (enterprise.OpenMonth != GameMonth || row.At.Month > GameMonth)).ToArray()) risk.ClearDue(existing);
        if (id != null) risk.QueueDue(id, DmFirmPlayerAccount, at, DmFirmMinor(bill.Total), DmBankSource);
    }

    // Run after mortgages and ordinary billing. Only the billed row confirms the amount.
    private void PrepareDmPlayerBankDue()
    {
        if (DmFirmRiskOpen is not { } risk || _dmFirmRiskPhase != DmBankPhase) return;
        bool enabled = !_gameOver && !TerminalDefault && !PlayerFinanceFrozen && ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem);
        var at = new DmFirmRiskPoint(GameMonth, DmBankPhase);
        var actual = Loan.Installments.LastOrDefault(row => row.BankDueMonth == GameMonth);
        string id = enabled && actual != null ? DmBankId(Loan.BankIdentity.Contract, actual.BankSequence) : null;
        foreach (var pending in risk.Pending.Values.Where(row => row.Source == DmBankSource && row.At == at).ToArray())
        {
            if (pending.Id != id) risk.ClearDue(pending);
        }
        if (id != null && !risk.Receipts.ContainsKey(id))
            risk.QueueDue(id, DmFirmPlayerAccount, at, DmFirmMinor(actual.Total), DmBankSource);
    }

    private DmFirmHardDue DmPlayerBankDueNow() => DmFirmRiskOpen?.Pending.Values.FirstOrDefault(row =>
        row.Source == DmBankSource && row.At.Month == GameMonth && row.At.Phase == _dmFirmRiskPhase);

    private decimal PayDmPlayerBankInstallment(decimal due)
    {
        _dmPlayerBankPaying = true;
        try
        {
            var payment = Loan.QuotePayment(_res.AvailableForBank(due));
            if (!_res.SpendBankPayment(payment, "loan_payment")) return due;
            Loan.ApplyPayment(payment, player: true);
            if (HasIndustryCampaign && payment.Capital > 0)
                PostPlayerPrincipal("loan_payment", WorldEconomy.Credit.Book(repaid: payment.Capital));
            return due - payment.Total;
        }
        finally { _dmPlayerBankPaying = false; }
    }

    private decimal ResolveDmPlayerBankDue(DmFirmHardDue due, bool blocked)
    {
        var bill = Loan.Installments.FirstOrDefault(row => row.BankSequence > 0 &&
            DmBankId(Loan.BankIdentity.Contract, row.BankSequence) == due.Id);
        if (bill == null) throw new InvalidOperationException("Bank due has no confirmed installment");
        bool first = ReferenceEquals(Loan.Installments[0], bill);
        return DmFirmRiskOpen.ResolveDue(due, due.At, DmFirmPlayerCash(), () => blocked || !first
            ? DmFirmMinor(bill.Total) : DmFirmMinor(PayDmPlayerBankInstallment(bill.Total))).Unpaid / 100m;
    }

    private decimal RetryDmPlayerBankInstallment(LoanSystem.Installment bill)
    {
        var enterprise = HasIndustryCampaign ? DynamicMarket.Enterprise : null;
        if (bill.BankSequence == 0 || enterprise == null || Loan.BankIdentity == null)
            return SettleDmPlayerHardDue("bank-installment", bill.Total, () => PayDmPlayerBankInstallment(bill.Total));
        var risk = enterprise.Risk;
        string original = DmBankId(Loan.BankIdentity.Contract, bill.BankSequence);
        if (!risk.Receipts.ContainsKey(original)) return PayDmPlayerBankInstallment(bill.Total);
        if (_res.AvailableForBank(bill.Total) <= 0) return bill.Total;
        var at = new DmFirmRiskPoint(GameMonth, DmFirmRiskOpen != null ? _dmFirmRiskPhase : DmFirmRiskBusinessDayOffset);
        // A successful retry reduces the exact outstanding amount. Replaying the same balance
        // therefore addresses the same attempt, even if its UI trigger differs.
        string id = FormattableString.Invariant($"{original}/retry/{bill.Total:G29}");
        if (risk.Receipts.TryGetValue(id, out var prior)) return prior.Unpaid / 100m;
        var due = risk.QueueDue(id, DmFirmPlayerAccount, at, DmFirmMinor(bill.Total), DmBankRetrySource);
        return risk.ResolveDue(due, at, DmFirmPlayerCash(), () => DmFirmMinor(PayDmPlayerBankInstallment(bill.Total)),
            earlierOwnedSource: DmBankSource).Unpaid / 100m;
    }

    private static void ValidateDmPlayerBankSave(LoanSystem loan, DmFirmRiskState risk, int savedMonth)
    {
        loan.ValidateBankBillDates(savedMonth);
        if (risk == null) return;

        var identity = loan.BankIdentity;
        var originals = new Dictionary<(long Contract, int Sequence), DmFirmHardReceipt>();
        var retries = new Dictionary<(long Contract, int Sequence), List<DmFirmHardReceipt>>();
        bool pendingFound = false;
        foreach (var (id, due) in risk.Pending)
        {
            if (!IsBankEvidence(id, due.Source)) continue;
            if (pendingFound || identity == null || loan.PreviewNextBankBill() == null ||
                due.Source != DmBankSource || due.Account != DmFirmPlayerAccount || due.At.Phase != DmBankPhase ||
                due.At.Month != (long)savedMonth + 1 || identity.LastBilled == int.MaxValue ||
                id != DmBankId(identity.Contract, identity.LastBilled + 1))
                throw new JsonException("Bank pending instruction does not match the next unbilled installment");
            // Its amount is a forecast. Payments and floating-rate resets may change it before billing.
            pendingFound = true;
        }

        foreach (var (id, receipt) in risk.Receipts)
        {
            var due = receipt.Due;
            if (!IsBankEvidence(id, due.Source)) continue;
            var parts = id.Split('/');
            if (identity == null || (parts.Length != 3 && parts.Length != 5) ||
                !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long contract) ||
                !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int sequence) ||
                contract <= 0 || contract > identity.Contract || sequence <= 0 ||
                contract == identity.Contract && sequence > identity.LastBilled || due.Account != DmFirmPlayerAccount)
                throw new JsonException("Bank receipt does not match an issued installment identity");
            string original = DmBankId(contract, sequence);
            var key = (contract, sequence);
            if (parts.Length == 3)
            {
                if (id != original || due.Source != DmBankSource || due.At.Phase != DmBankPhase || !originals.TryAdd(key, receipt))
                    throw new JsonException("Invalid original bank receipt");
            }
            else
            {
                string expected = FormattableString.Invariant($"{original}/retry/{due.Amount / 100m:G29}");
                if (id != expected || due.Source != DmBankRetrySource)
                    throw new JsonException("Bank retry identity does not match its outstanding amount");
                if (!retries.TryGetValue(key, out var attempts)) retries.Add(key, attempts = new());
                attempts.Add(receipt);
            }
        }

        var balances = new Dictionary<(long Contract, int Sequence), decimal>();
        foreach (var (key, attempts) in retries)
        {
            if (!originals.TryGetValue(key, out var prior)) throw new JsonException("Bank retry lacks its original receipt");
            foreach (var attempt in attempts.OrderByDescending(row => row.Due.Amount))
            {
                if (attempt.SettledAt.CompareTo(prior.SettledAt) < 0 || attempt.Due.Amount > prior.Unpaid)
                    throw new JsonException("Bank retry exceeds the preceding unpaid balance or predates it");
                prior = attempt;
            }
            balances.Add(key, prior.Unpaid);
        }

        foreach (var bill in loan.Installments.Where(row => row.BankSequence > 0))
        {
            var key = (identity.Contract, bill.BankSequence);
            // Old/frozen paths may lack a receipt and workout payments may reduce the recorded balance.
            if (originals.TryGetValue(key, out var receipt) &&
                (receipt.Due.At.Month != bill.BankDueMonth || bill.Total > balances.GetValueOrDefault(key, receipt.Unpaid) / 100m))
                throw new JsonException("Outstanding installment disagrees with bank receipts");
        }
    }

    private static bool IsBankEvidence(string id, string source) => source is DmBankSource or DmBankRetrySource ||
        id.StartsWith("player-bank/", StringComparison.Ordinal);
}
