using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record FoundryPaidRevenueRow([property: JsonRequired] string Site,
    [property: JsonRequired] int EffectiveSiteUnits, [property: JsonRequired] decimal SupplierInvoiceLower,
    [property: JsonRequired] decimal SupplierInvoiceUpper);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record FoundryPaidRevenueSnapshot([property: JsonRequired] int ObservedMonth,
    [property: JsonRequired] ImmutableArray<FoundryPaidRevenueRow> Rows)
{
    // Half-open bands in main currency: [0, 1), [1, 2), [2, 4), and so on.
    internal static (decimal Lower, decimal Upper) InvoiceBand(decimal invoice)
    {
        decimal lower = 0, upper = 1;
        while (invoice >= upper && upper < decimal.MaxValue) {
            lower = upper;
            upper = upper < decimal.MaxValue / 2 ? upper * 2 : decimal.MaxValue;
        }
        return (lower, upper);
    }

    internal static void ValidateHistory(ImmutableArray<FoundryPaidRevenueSnapshot>? saved, Func<int, bool> isCommittedObservation)
    {
        if (saved is not { } history) return;
        if (history.IsDefault || history.Length is < 1 or > 2)
            throw new JsonException("Invalid foundry paid revenue history");

        int previousMonth = 0;
        foreach (var snapshot in history) {
            if (snapshot == null || snapshot.ObservedMonth <= previousMonth || !isCommittedObservation(snapshot.ObservedMonth) || snapshot.Rows.IsDefault)
                throw new JsonException("Invalid foundry paid revenue snapshot");
            previousMonth = snapshot.ObservedMonth;
            string previousSite = null;
            foreach (var row in snapshot.Rows) {
                if (row is not { EffectiveSiteUnits: > 0, SupplierInvoiceLower: >= 0 } ||
                    string.IsNullOrWhiteSpace(row.Site) || string.CompareOrdinal(previousSite, row.Site) >= 0 ||
                    !FoundryMarketRules.Config.Value.Offers.Any(offer => string.Equals(offer.Id, row.Site, StringComparison.Ordinal)) ||
                    InvoiceBand(row.SupplierInvoiceLower) != (row.SupplierInvoiceLower, row.SupplierInvoiceUpper))
                    throw new JsonException("Invalid, unsorted or duplicate foundry paid revenue row");
                previousSite = row.Site;
            }
        }
    }
}

public partial class GameManager
{
    private (IndustryHardwareDevelopmentState Owner, FoundryPaidRevenueSnapshot Snapshot,
        FoundryOperatorEvidenceSnapshot OperatorSnapshot) _dmPendingFoundryPaidRevenue;

    internal FoundryPaidRevenueRow ReadPriorDmFoundryPaidRevenue(int visibleMonth, string site)
    {
        if (!HasIndustryCampaign || visibleMonth != GameMonth || visibleMonth <= 1 ||
            Kernel.Month < visibleMonth - 1 || HardwareDevelopment.FoundryPaidRevenue is not { } history) return null;
        foreach (var snapshot in history)
            if (snapshot.ObservedMonth == visibleMonth - 1)
                return snapshot.Rows.FirstOrDefault(row => string.Equals(row.Site, site, StringComparison.Ordinal));
        return null;
    }

    private void SealDmFoundryPaidRevenue(int observedMonth)
    {
        if (!HasIndustryCampaign || observedMonth <= 0 || observedMonth != GameMonth || Kernel.InFlight != observedMonth ||
            Kernel.Interrupted) return;
        var development = HardwareDevelopment;
        if (development.FoundryPaidRevenue is { Length: > 0 } history && observedMonth <= history[^1].ObservedMonth ||
            _dmPendingFoundryPaidRevenue is { Snapshot: { } pending } &&
            ReferenceEquals(_dmPendingFoundryPaidRevenue.Owner, development) && observedMonth <= pending.ObservedMonth) return;

        var rows = ImmutableArray.CreateBuilder<FoundryPaidRevenueRow>();
        // The collector has already combined all process lanes and distinct companies per site.
        foreach (var sample in ReadDmFoundryPaidSpot(observedMonth)) {
            if (sample is not { SupplierInvoice: > 0, DistinctBuyers: >= 3, EffectiveSiteUnits: > 0 } ||
                sample.PaidBatches < sample.DistinctBuyers) continue;
            var (lower, upper) = FoundryPaidRevenueSnapshot.InvoiceBand(sample.SupplierInvoice);
            if (sample.SupplierInvoice >= upper) continue;
            rows.Add(new FoundryPaidRevenueRow(sample.Site, sample.EffectiveSiteUnits, lower, upper));
        }
        var published = new FoundryPaidRevenueSnapshot(observedMonth, rows.ToImmutable());
        var operatorSnapshot = new FoundryOperatorEvidenceSnapshot(observedMonth, ReadDmFoundryOwnSettlements(observedMonth)
            .OrderBy(row => row.Site, StringComparer.Ordinal).ThenBy(row => row.OperatorCompanyId).ToImmutableArray());
        operatorSnapshot.ValidateRows(published, Industry.CompanyRegister?.Companies.Count ?? 0);
        _dmPendingFoundryPaidRevenue = (development, published, operatorSnapshot);
    }

    private void CommitDmFoundryPaidRevenue(int observedMonth)
    {
        var (owner, snapshot, operatorSnapshot) = _dmPendingFoundryPaidRevenue;
        if (snapshot?.ObservedMonth != observedMonth || !HasIndustryCampaign || !ReferenceEquals(owner, HardwareDevelopment) ||
            GameMonth != observedMonth || Kernel.Month != observedMonth || Kernel.InFlight.HasValue || Kernel.Interrupted) return;
        owner.CommitFoundryPaidRevenue(snapshot, operatorSnapshot);
        DiscardDmFoundryPaidRevenue(observedMonth);
    }

    private void DiscardDmFoundryPaidRevenue(int observedMonth)
    {
        if (_dmPendingFoundryPaidRevenue.Snapshot?.ObservedMonth == observedMonth)
            _dmPendingFoundryPaidRevenue = default;
        ClearDmFoundryOwnSettlements(observedMonth);
        // Failed closes can be restored and retried on the same GameManager in the same month.
        if (_dmFoundryPaidSpotMonth == observedMonth) {
            _dmFoundryPaidSpot.Clear();
            _dmFoundryPaidSpotMonth = -1;
        }
    }
}
