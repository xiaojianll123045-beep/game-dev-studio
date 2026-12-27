using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record DmRivalPayrollOpening(int CompanyId, AIStudio Studio, DmFirmCashEvidence Cash, int VoucherCount);

    private DmRivalPayrollOpening[] CaptureDmRivalPayroll()
    {
        if (DmFirmRiskOpen == null) return [];
        IndexDmFirmRiskStudios();
        return Population.Active.Where(company => company.Id > 0 && company.CashBook != null)
            .Select(company => (Company: company, Studio: DmFirmRiskStudio(company.Name)))
            .Where(row => row.Studio is { IsOperating: true })
            .Select(row => new DmRivalPayrollOpening(row.Company.Id, row.Studio, DmFirmRivalCash(row.Studio), row.Company.CashBook.Vouchers.Count))
            .ToArray();
    }

    private void RecordDmRivalPayroll(DmRivalPayrollOpening[] opening)
    {
        foreach (var row in opening)
        {
            if (row.Studio.Payroll is not { } payroll || payroll.BilledMonth != GameMonth) continue;
            var book = row.Studio.CashCompany?.CashBook;
            if (book == null) continue;
            decimal wages = 0, rent = 0, insurance = 0;
            for (int i = row.VoucherCount; i < book.Vouchers.Count; i++)
            {
                var voucher = book.Vouchers[i];
                if (voucher.Month != GameMonth || voucher.ExactAmount is not < 0m) continue;
                decimal paid = -voucher.ExactAmount.Value;
                if (voucher.Kind == StudioCashKind.Payroll && voucher.Source == "salary") wages += paid;
                else if (voucher.Kind == StudioCashKind.Expense && voucher.Source == "rent") rent += paid;
                else if (voucher.Kind == StudioCashKind.Expense && voucher.Source == "salary") insurance += paid;
            }
            RecordDmSettledDue(row.CompanyId, "rival-payroll", row.Cash, wages + rent + insurance,
                payroll.WageBalance + payroll.RentBalance + payroll.F19SocialInsuranceDue);
        }
    }

    private sealed record DmTaxLiquidityOpening(int CompanyId, DmFirmCashEvidence Cash);

    private sealed record DmRivalBankOpening(int CompanyId, AIStudio Studio, StudioCashBook Book,
        int VoucherCount, DmFirmCashEvidence Cash, long ContractGeneration);

    private DmRivalBankOpening[] CaptureDmRivalBank()
    {
        if (DmFirmRiskOpen == null) return [];
        var result = new List<DmRivalBankOpening>();
        foreach (var company in Population.Active)
            if (company.Id > 0 && company.CashBook is { } book && DmFirmRiskStudio(company.Name) is { } studio &&
                Court.Companies.GetValueOrDefault(company.Id) is { TermLoan: not null } workout)
                result.Add(new(company.Id, studio, book, book.Vouchers.Count, DmFirmRivalCash(studio), workout.BankContractGeneration));
        return result.ToArray();
    }

    private void RecordDmRivalBank(DmRivalBankOpening[] opening)
    {
        RetireSkippedDmRivalBankDues();
        foreach (var row in opening)
        {
            var bank = Court.Companies.GetValueOrDefault(row.CompanyId);
            if (bank?.LastBankBill != GameMonth || !row.Studio.IsOperating) continue;
            decimal paid = 0;
            for (int i = row.VoucherCount; i < row.Book.Vouchers.Count; i++)
            {
                var voucher = row.Book.Vouchers[i];
                if (voucher.Month == GameMonth && voucher.Source == "bank" &&
                    (voucher.Kind is StudioCashKind.Principal or StudioCashKind.Interest) && voucher.ExactAmount is < 0m)
                    paid -= voucher.ExactAmount.Value;
            }
            decimal unpaid = bank.TermLoan?.Installments.Sum(item => item.Total) ?? 0m;
            if (DmFirmRiskOpen?.Receipts.GetValueOrDefault(DmRivalBankId(row.CompanyId, row.ContractGeneration, GameMonth)) is { } scheduled)
            {
                paid -= (scheduled.Due.Amount - scheduled.Unpaid) / 100m;
                unpaid -= scheduled.Unpaid / 100m;
            }
            RecordDmSettledDue(row.CompanyId, "rival-bank-installment", row.Cash, paid, unpaid);
        }
    }

    private DmTaxLiquidityOpening[] CaptureDmTaxLiquidity()
    {
        return DmFirmRiskOpen == null ? [] : [new(0, DmFirmPlayerCash())];
    }

    private void RecordDmTaxLiquidity(DmTaxLiquidityOpening[] opening)
    {
        if (KernelLastStatement is not { } player || player.Month != GameMonth) return;
        foreach (var row in opening)
            RecordDmSettledDue(row.CompanyId, "income-tax", row.Cash, Math.Max(0, player.IncomeTaxPaid), B12PlayerIncomeTaxDue);
    }

    private int CaptureDmProcurementLedger() => DmFirmRiskOpen == null ? -1 : DynamicMarket.Business.Ledger.Count;

    private void RecordDmProcurementDue(int first)
    {
        if (first < 0 || DmFirmRiskOpen is not { } risk) return;
        var business = DynamicMarket.Business;
        var at = new DmFirmRiskPoint(GameMonth, _dmFirmRiskPhase);
        for (int i = first; i < business.Ledger.Count; i++)
        {
            var row = business.Ledger[i];
            if (row.Month != GameMonth || row.Cents <= 0 ||
                row.Outcome is not (DmBusinessOutcome.ServicePaid or DmBusinessOutcome.Refunded or DmBusinessOutcome.RefundHeld) ||
                business.Institutions.ContainsKey(row.BuyerId)) continue;
            int companyId = row.BuyerId == PlayerTechCompany ? 0 : row.BuyerId.StartsWith("studio/", StringComparison.Ordinal)
                ? Industry.CompanyRegister.Find(row.BuyerId[7..]) : -1;
            if (companyId < 0) continue;
            var account = new DmFirmRiskAccount(companyId, DmFirmRiskCurrency);
            var cash = new DmFirmCashEvidence(row.Cents, row.Cents, "contract-specific-escrow");
            string source = row.Outcome == DmBusinessOutcome.ServicePaid ? "procurement-milestone" : "procurement-refund";
            var due = risk.QueueDue("procurement/" + row.Id, account, at, row.Cents, source);
            risk.ResolveDue(due, at, cash, () => row.Outcome == DmBusinessOutcome.RefundHeld ? row.Cents : 0m);
        }
    }

    // External fiscal and rival payroll owners have posted these amounts to their own books.
    // Imported receipts audit the resulting obligation without charging a second time.
    private void RecordDmSettledDue(int companyId, string source, DmFirmCashEvidence cash, decimal paid, decimal unpaid)
    {
        decimal amount = paid + unpaid;
        if (DmFirmRiskOpen is not { } risk || amount <= 0) return;
        var at = new DmFirmRiskPoint(GameMonth, _dmFirmRiskPhase);
        var account = new DmFirmRiskAccount(companyId, DmFirmRiskCurrency);
        string key = FormattableString.Invariant($"{GameMonth}/{at.Phase}/{companyId}/{source}");
        var due = risk.QueueDue(key, account, at, DmFirmMinor(amount), source);
        risk.ResolveDue(due, at, cash, () => DmFirmMinor(unpaid),
            laterPhaseSource: source == "rival-payroll" ? DmRivalBankSource : null);
    }
}
