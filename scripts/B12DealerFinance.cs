using System;
using System.Linq;

internal static class B12DealerFinance
{
    internal static double B12DefaultLoss(DistributionInvoice invoice) =>
        (invoice.Overdue ? invoice.Amount : invoice.Amount * invoice.OverdueShare) *
        HardwareEngineeringBalance.Get("f13DealerDefaultShare");

    internal static double B12NetReceivables(IndustryDistributionState dealer) =>
        dealer?.Invoices.Sum(invoice => invoice.Amount - B12DefaultLoss(invoice)) ?? 0;

    internal static double B12CreditCollections(IndustryDistributionState dealer, int month) =>
        dealer?.Payments.Where(p => p.Month == month && !p.B12PaidAtShipment).Sum(p => p.Amount) ?? 0;

    internal static double B12PlayerOperatingReceipts(IndustryKernelStatement row, IndustryDistributionState dealer)
    {
        double accruedCollectionsAtBookValue = dealer.Payments.Where(p => p.Month == row.Month && p.Accrued)
            .Sum(p => p.Amount - (double)p.ForeignExchangeGain);
        return Math.Max(0, row.Income - row.WholesaleRevenue + accruedCollectionsAtBookValue - B12CreditCollections(dealer, row.Month));
    }

    internal static void B12ScheduleCollections(IndustryDistributionState dealer, int through, double[] receipts,
        Func<DistributionInvoice, int, decimal> exchangeRate)
    {
        if (dealer == null) return;
        foreach (var invoice in dealer.Invoices) {
            int slot = Math.Max(0, invoice.Due - through - 1);
            if (slot >= receipts.Length) continue;
            double deferred = invoice.Overdue ? 0 : invoice.Amount * invoice.OverdueShare;
            double loss = B12DefaultLoss(invoice);
            double conversion = invoice.Foreign is { } foreign ? (double)(exchangeRate(invoice, through) / foreign.BookingRate) : 1;
            receipts[slot] += (invoice.Amount - (invoice.Overdue ? loss : deferred)) * conversion;
            if (!invoice.Overdue && slot + 1 < receipts.Length)
                receipts[slot + 1] += (deferred - loss) * conversion;
        }
    }
}
