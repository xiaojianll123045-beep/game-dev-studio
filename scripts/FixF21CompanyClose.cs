public sealed partial class EmpireState
{
    public FixF21ResearchTaxBook ResearchTax { get; set; } = new();
    public int TaxStatementMonth { get; set; }
    public FixF21TaxStatement LatestTaxDetails { get; set; }

    internal void ApplyClosedTax(IndustryKernelStatement close)
    {
        TaxStatementMonth = close.Month;
        LatestTaxDetails = close.TaxDetails;
        PendingCustomsDuty = 0;
        int index = Books.FindLastIndex(r => r.Month == close.Month);
        if (index >= 0) Books[index] = Books[index] with {
            IncomeTax = close.IncomeTax, IncomeTaxPaid = close.IncomeTaxPaid,
            CustomsDuty = close.CustomsDuty, TaxDetails = close.TaxDetails
        };
    }
}

public partial class GameManager
{
    private bool F21RivalOrdinaryBillsAllowed(AIStudio studio, IndustryRivalFirm firm)
    {
        Court.Companies.TryGetValue(CompetitorCompanyId(studio.Name), out var bank);
        return studio.SeniorPayrollDue <= 0 && bank?.TermLoan?.Due is not > 0 &&
            (firm?.Manufacturing == null || CourtTradeDue(firm.Manufacturing) <= 0);
    }
}
