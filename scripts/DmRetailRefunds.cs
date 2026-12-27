using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal void DmRetailRefund(string originalReceiptId, string refundId, long creditedMinor, bool revoke)
    {
        if (!HasIndustryCampaign || creditedMinor <= 0 || string.IsNullOrWhiteSpace(refundId)) return;
        var book = DynamicMarket.Retail;
        if (!book.Receipts.TryGetValue(originalReceiptId, out var receipt)) return;
        if (book.Refunds.TryGetValue(refundId, out var processed))
        {
            if (processed.ReceiptId != originalReceiptId || processed.Minor != creditedMinor || processed.Revokes != revoke)
                throw new InvalidOperationException("Conflicting original household refund");
            return;
        }
        long original = checked(receipt.Units * receipt.UnitMinor);
        long cumulative = checked(receipt.RefundedMinor + creditedMinor);
        if (cumulative > original) throw new InvalidOperationException("Household refund exceeds original paid amount");
        long revocableMinor = checked(receipt.RevocableMinor + (revoke ? creditedMinor : 0));
        long through = receipt.UnitMinor == 0 ? 0 : revocableMinor / receipt.UnitMinor;
        if (receipt.Payers is { Count: > 0 })
        {
            int month = DynamicMarketMonth?.Month ?? Math.Max(Kernel.Month + 1, GameMonth);
            ApplyDmExactRefund(receipt, refundId, cumulative, through, month);
            FinishDmRetailRefund(book, receipt, refundId, creditedMinor, revoke, original, cumulative, revocableMinor, through, month);
            return;
        }
        var state = DynamicMarket.Cohorts;
        bool archived = state.Groups.Any(group => group.SavingsBuckets != null);
        DmCohortService.MaterializeSavings(state);
        try
        {
            int rightsMonth = DynamicMarketMonth?.Month ?? Kernel.Month;
            long revoked = RevokeDmHistoricRetailRights(receipt, refundId, through, rightsMonth);
            FinishDmRetailRefund(book, receipt, refundId, creditedMinor, revoke, original, cumulative, revocableMinor, revoked, GameMonth);
        }
        finally
        {
            if (archived) DmCohortService.PackSavings(state);
        }
    }

    private long RevokeDmHistoricRetailRights(DmRetailReceipt receipt, string refundId, long through, int rightsMonth)
    {
        long remaining = through - receipt.RevokedUnits;
        if (remaining <= 0) return receipt.RevokedUnits;
        ulong seed = ReplayStreams?.DomainSeed("dynamic-market-retail-refund") ?? 0;
        foreach (var group in DynamicMarket.Cohorts.Groups.OrderBy(g => g.Id, DmRetailOrdinal))
        foreach (var layer in group.Layers.OrderBy(l => l.Id, DmRetailOrdinal).ToArray())
        {
            if (remaining == 0) break;
            var right = layer.Entitlements.Values.FirstOrDefault(x => receipt.RenewalLicenseId != null
                ? x.LicenseId == receipt.RenewalLicenseId && x.RenewalTerms.ContainsKey(receipt.Id)
                : x.OrderId == receipt.Id && !x.RevokedMonth.HasValue);
            if (right == null) continue;
            long take = Math.Min(remaining, layer.Count);
            var (returned, rest) = DmCohortService.Split(layer, take, seed, rightsMonth, "retail-refund", 0, refundId);
            RevokeDmRetailRefundRights(returned, receipt, rightsMonth);
            ReplaceDmRetailLayer(new(group, layer), returned, rest);
            if (DynamicMarketMonth?.Retail is { Closed: false } retail && receipt.Content)
                retail.Trades.Add(new(DmExposurePools.Key(refundId, layer.Id), group.EconomyId, receipt.CategoryId, 0, take));
            remaining -= take;
        }
        return through - remaining;
    }

    private void FinishDmRetailRefund(DmRetailState book, DmRetailReceipt receipt, string refundId, long creditedMinor, bool revoke,
        long original, long cumulative, long revocableMinor, long revoked, int month)
    {
        receipt.RevokedUnits = revoked;
        receipt.RefundedMinor = cumulative;
        receipt.RevocableMinor = revocableMinor;
        book.Refunds.Add(refundId, new(receipt.Id, creditedMinor, revoke, month));
        if (receipt.Audiences.Count == 1)
        {
            var source = receipt.Audiences[0];
            RecordDmTrustRefund(refundId, receipt.ProductId, receipt.CategoryId, receipt.VendorId, source.EconomyId, source.ClassId, creditedMinor, original);
        }
    }
}
