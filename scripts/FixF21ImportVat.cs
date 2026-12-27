using System;

public sealed class FixF21VatAccount
{
    public int Period { get; set; }
    public decimal InputVat { get; set; }
    public decimal Claim { get; set; }

    internal void Pay(int month, decimal amount)
    {
        Advance(month);
        InputVat += amount;
    }

    internal void Advance(int month)
    {
        if (month <= Period) return;
        Claim += InputVat;
        InputVat = 0;
        Period = month;
    }
}

public sealed partial class EmpireState
{
    public FixF21VatAccount ImportVat { get; set; } = new();
}

public partial class GameManager
{
    private decimal F21InputVat(string destination, string origin, decimal invoice, decimal duty)
    {
        var policy = F21TaxPolicy(destination, GameMonth);
        return origin != destination && policy.ValueAddedTax ? Math.Round((invoice + duty) * policy.RetailTax, 2) : 0;
    }

    private FixF21TaxStatement F21CloseInputVat(AIStudio studio, FixF21TaxStatement totals)
    {
        var account = studio == null ? Empire.ImportVat : studio.FinanceBook.ImportVat;
        account.Advance(GameMonth);
        decimal recovered = account.Claim;
        if (recovered > 0) {
            if (studio == null) _res.PostExactCorporateCash(recovered, "input_vat", "fix.f21.input_vat_refund");
            else studio.PostCash((double)recovered, StudioCashKind.CorporateTax, "input-vat", exact: recovered);
            account.Claim = 0;
        }
        return totals with { ImportVatPaid = account.InputVat, ImportVatRecovered = recovered, ImportVatReceivable = account.InputVat };
    }

    private bool F21PayPlayerImport(decimal procurement, decimal inputVat)
    {
        decimal total = procurement + inputVat;
        if (!_res.PostExactCorporateCash(-total, "industry_hardware", HardwarePrefix + "cash.production")) return false;
        if (inputVat > 0) {
            Empire.ImportVat.Pay(GameMonth, inputVat);
            Kernel.Finance.Pending.InputVatPaid += (double)inputVat;
        }
        return true;
    }
}
