using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class StudioFinanceMonth
{
    public int Month { get; set; }
    public decimal IncomeTax { get; set; }
    public decimal IncomeTaxPaid { get; set; }
    public decimal CustomsDuty { get; set; }
    public decimal EligibleResearch { get; set; }
    public FixF21DevelopmentPeriod Development { get; set; } = new();
    public FixF21TaxStatement TaxDetails { get; set; } = new();
    public double Income { get; set; }
    public double Cost { get; set; }
    public double Interest { get; set; }
    public double Recurring { get; set; }
    public double Borrowed { get; set; }
    public double PrincipalFlow { get; set; }
    public double EquityIssued { get; set; }
    public double EquityTrades { get; set; }
    public double FilingFees { get; set; }
    public double? OpeningInventory { get; set; }
    public double? ClosingInventory { get; set; }
    public double InventoryChange { get; set; }
    public double Depreciation { get; set; }
    public double WarehouseExpense { get; set; }
    public double WarehousePaid { get; set; }
    public double HardwareReceipts { get; set; }
    public double F13HardwareAccrual { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? B12OperatingCashReceipts { get; set; }
    public double F13HardwareExpense { get; set; }
    public double FactoryPaid { get; set; }
    // The legacy combined staff voucher identifies the rent bill, but does not split its cash payment.
    public double BundledRentExpense { get; set; }
    public double RentPayableChange { get; set; }
    public double FacilityCashPaid { get; set; }
    internal double OperatingCost => Cost - (Development?.Additions ?? 0) - InventoryChange + F13HardwareExpense + (ClosingInventory.HasValue ? WarehouseExpense - WarehousePaid : 0);
    internal double StatementCost => OperatingCost + Interest + Depreciation + (Development?.Amortization ?? 0) + (Development?.Impairment ?? 0);
    internal bool ValidStatement => (OpeningInventory == null || double.IsFinite(OpeningInventory.Value) && OpeningInventory >= 0) && (ClosingInventory == null || double.IsFinite(ClosingInventory.Value) && ClosingInventory >= 0) &&
        double.IsFinite(InventoryChange + Depreciation + WarehouseExpense + WarehousePaid + FacilityCashPaid + BundledRentExpense + RentPayableChange + HardwareReceipts + FactoryPaid) &&
        Depreciation >= 0 && WarehouseExpense >= 0 && WarehousePaid >= 0 && FacilityCashPaid >= 0 && BundledRentExpense >= 0 &&
        (!B12OperatingCashReceipts.HasValue || double.IsFinite(B12OperatingCashReceipts.Value) && B12OperatingCashReceipts.Value >= 0);
    internal void Post(StudioCashKind kind, string source, double delta)
    {
        if (kind == StudioCashKind.Hardware && delta > 0) HardwareReceipts += delta;
        if (kind == StudioCashKind.Expense && source is ("factory-invoice" or "factory-overhead")) FactoryPaid -= delta;
        switch (kind) {
            case StudioCashKind.Loan: Borrowed += delta; break;
            case StudioCashKind.Principal: PrincipalFlow += delta; break;
            case StudioCashKind.ShareIssue: EquityIssued += delta; break;
            case StudioCashKind.EquityTrade: EquityTrades += delta; break;
            case StudioCashKind.IssueFee: FilingFees -= delta; break;
            case StudioCashKind.Interest: Interest -= delta; break;
            case StudioCashKind.Expense when source.StartsWith("warehouse/", StringComparison.Ordinal):
                WarehousePaid -= delta;
                Cost -= delta;
                break;
            case StudioCashKind.Expense when source is "factory-overhead" or "rent":
                FacilityCashPaid -= delta;
                Cost -= delta;
                break;
            case StudioCashKind.Payroll:
            case StudioCashKind.Expense: Cost -= delta; break;
            case StudioCashKind.Sale: case StudioCashKind.Port: case StudioCashKind.Hardware:
            case StudioCashKind.PublishedSale: case StudioCashKind.Royalty: case StudioCashKind.Contract:
                if (delta > 0) Income += delta; else Cost -= delta;
                break;
            case StudioCashKind.Investment when source.StartsWith("production/", StringComparison.Ordinal): Cost -= delta; break;
        }
    }
}

public sealed class StudioFinanceBook
{
    // Only observed periods are stored. The opening legacy cash book is read as evidence,
    // never rewritten. Retain the current period and the 36 closes used by bank underwriting.
    public CorporateIncomeTaxAccount IncomeTaxAccount { get; set; }
    public FixF21VatAccount ImportVat { get; set; } = new();
    public FixF21ResearchTaxBook ResearchTax { get; set; } = new();
    public FixF21DevelopmentLedger Development { get; set; } = new();
    public List<StudioFinanceMonth> Months { get; set; } = new();
    public List<StudioPlacementReceipt> Placements { get; set; } = new();
    public int FirstObserved { get; set; }
    public int RetryDay { get; set; }
    public int LastIssueDay { get; set; }
    public int FollowOns { get; set; }
    public StudioOffering LegacyOffering { get; set; }
    public double PriorBankInterest { get; set; }
    public double? PriorRentDue { get; set; }
    public double PriorStaffDue { get; set; }
    internal StudioFinanceMonth Period(int month)
    {
        if (Months.Count > 0 && Months[^1].Month == month) return Months[^1];
        Months.RemoveAll(m => m.Month < month - 36);
        var row = new StudioFinanceMonth { Month = month };
        Months.Add(row);
        return row;
    }
    internal void Validate()
    {
        if (Placements == null || Placements.Count > 3 || Placements.Any(p => p == null || p.Day < 1 || p.Existing <= 0 || p.Issued <= 0 ||
            p.Founder < 0 || p.Founder > p.Existing || p.Cents <= 0 || p.Net <= 0 || p.Gross != p.Net+p.Fees || p.Fees < 0) || Months == null || Months.Count > 37 || FirstObserved < 0 || RetryDay < 0 || LastIssueDay < 0 || FollowOns is < 0 or > 2 ||
            (LegacyOffering is {} sale && (string.IsNullOrEmpty(sale.Company) || sale.BaseShares <= 0 || sale.DueDay < 1 || sale.OfferCents is < 0 or > 10000000)) ||
            !double.IsFinite(PriorBankInterest) || PriorBankInterest < 0 || (PriorRentDue.HasValue && (!double.IsFinite(PriorRentDue.Value) || PriorRentDue < 0)) || !double.IsFinite(PriorStaffDue) || PriorStaffDue < 0 || Months.Where((m,i) => m == null || !m.ValidStatement || m.Month < 1 || i > 0 && Months[i-1].Month >= m.Month ||
            !double.IsFinite(m.Income + m.Cost + m.Interest + m.Recurring + m.Borrowed + m.PrincipalFlow + m.EquityIssued + m.EquityTrades + m.FilingFees) || m.Income < 0).Any()) throw new JsonException("Invalid competitor accounts");
    }
}

public partial class AIStudio
{
    internal StudioFinanceBook FinanceBook { get; set; }
    internal void OpenOperatingBooks(int month)
    {
        if (month <= 0) return;
        FinanceBook ??= new() { FirstObserved = month, PriorStaffDue = StaffPayable, PriorRentDue = Payroll?.RentDue ?? 0 };
        FinanceBook.Period(month);
    }
}

public partial class GameManager
{
    internal int StudioPostingMonth => HasIndustryCampaign ? Math.Max(1, Math.Max(GameMonth, Kernel.Month + 1)) : Math.Max(1, GameMonth);

    private List<StudioFinanceMonth> ClosedStudioAccounts(AIStudio studio, int through)
    {
        var saved = studio.FinanceBook;
        var rows = saved?.Months.Where(m => m.Month <= through && m.Month > through - 36).ToList() ?? new();
        if (studio.CashCompany?.CashBook is not {} book) return rows;
        int last = Math.Min(through, (saved?.FirstObserved ?? (through + 1)) - 1);
        int first = Math.Max(1, Math.Max(through - 35, book.Month + 1));
        if (last < first) return rows;
        var prior = Enumerable.Range(first, last-first+1).Select(m => new StudioFinanceMonth { Month = m }).ToArray();
        for (int i = book.Vouchers.Count-1; i >= 0; i--) {
            var v = book.Vouchers[i];
            if (v.Month < first) break;
            if (v.Month <= last) prior[v.Month-first].Post(v.Kind, v.Source, v.Amount);
        }
        rows.InsertRange(0,prior);
        return rows;
    }

    private (double Cap,double Rate,double Credit,bool Stop,bool CoverageBreach) StudioCapitalQuote(AIStudio s, double draw, int through)
    {
        var balance = TierOneAssets(s);
        int id = CompetitorCompanyId(s.Name);
        var workout = Court.Companies.GetValueOrDefault(id);
        var loan = workout?.TermLoan;
        double rescue = CourtLoans(s.Name).Sum(l => l.Contract.KnightLoan);
        double oldBank = loan == null ? (double)(workout?.BankPrincipal ?? 0) : 0;
        var finance = new IndustryKernelFinance();
        foreach (var row in ClosedStudioAccounts(s, through)) {
            int slot = (row.Month-1) % 12;
            finance.RollingIncome[(row.Month-1) % 36] = row.Income;
            if (row.Month <= through - 12) continue;
            finance.RollingCoreProfit[slot] = row.Income - row.StatementCost - row.Recurring;
            finance.RollingRecurring[slot] = row.Recurring;
            finance.RollingEbitda[slot] = row.Income - row.OperatingCost;
        }
        double securities = StudioSecuritiesValue(s);
        return BusinessCapitalQuote(finance, Math.Max(0,through), balance.Nav - securities, s.Money + securities, balance.Debt,
            loan?.ContractInterestRemaining() ?? 0, rescue + oldBank, draw, F21LicensedCollateral(id, s) -
                B12DealerFinance.B12NetReceivables(FindRivalFirm(s.Name)?.Manufacturing?.Dealers));
    }

    internal void PostStudioStaffAccrual(AIStudio studio)
    {
        if (studio.FinanceBook is not {} book) return;
        var row = book.Period(StudioPostingMonth);
        row.Cost += studio.StaffPayable - book.PriorStaffDue;
        book.PriorStaffDue = studio.StaffPayable;
        double rentDue = studio.Payroll?.RentDue ?? 0;
        row.RentPayableChange += rentDue - (book.PriorRentDue ?? rentDue);
        book.PriorRentDue = rentDue;
    }
}
