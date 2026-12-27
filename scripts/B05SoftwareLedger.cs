using System;
using System.Linq;
using System.Text.Json.Serialization;

internal sealed partial class SoftwareRelease
{
    [JsonIgnore] internal long B05SalesTax => ProductLine?.Regions.Values.Sum(account => account.SalesTax) ?? 0;

    [JsonIgnore] internal long B05RegionalReceivable => ProductLine == null ? 0 :
        ProductLine.Regions.Values.Sum(account => account.Invoices.Sum(invoice => invoice.Amount) +
            account.Systems.Sum(row => row.Account.Invoices.Sum(invoice => invoice.Amount))) +
        (Plan.Deal == SoftwareDeal.Guarantee && ProductLine.Regions.Values.All(account => account.LastMonth < 0) ? Guarantee : 0);

    // Historical royalty payments can be recovered from reconciled cash, invoices, and tax.
    [JsonIgnore] internal long B05EngineRoyalties => ProductLine != null && Plan.ProductLine?.F07EngineDeal?.Terms.Model == EngineBizModel.Royalty
        ? Math.Max(0, B05RevenueBeforeDeductions - B05SalesTax - B05RegionalReceivable - Paid) : 0;

    internal void B05RepairPreinstallPeriod()
    {
        if (Period is not { Receipts: < 0 } || LastClose == null || Period.Receipts < -LastClose.Receipts ||
            Plan.ProductLine?.F07EngineDeal?.Terms.Model != EngineBizModel.Royalty ||
            ProductLine?.PreinstallContracts.Any(contract => contract.LastMonth == LastCloseMonth) != true) return;
        LastClose.Receipts += Period.Receipts;
        Period.Receipts = 0;
    }
}
