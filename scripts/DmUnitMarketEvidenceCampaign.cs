using System;
using System.Collections.Generic;
using System.Linq;

public static partial class DmCountryUnits
{
    // Intersect the activity with the same residence evidence used by the monthly census.
    internal static IEnumerable<DmCountryHouseholdSpan> VerifiedMarketHouseholds(DmCountryUnitState state,
        string economy, DmCountryHouseholdSpan span)
    {
        if (economy == null || !state.CohortsBySource.TryGetValue(span.SourceId, out var runs)) yield break;
        int low = 0;
        int high = runs.Count;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (runs[middle].Households.End <= span.Start) low = middle + 1;
            else high = middle;
        }
        for (int i = low; i < runs.Count && runs[i].Households.Start < span.End; i++)
        {
            var run = runs[i];
            if (run.EconomyId != economy) continue;
            long start = Math.Max(span.Start, run.Households.Start);
            long end = Math.Min(span.End, run.Households.End);
            yield return span with { Start = start, Count = end - start };
        }
    }

    internal static string MarketResidence(DmCohortGroup group) => group.PurposeId == "household" ? CohortEconomy(group) : null;
}

public partial class GameManager
{
    private static IReadOnlyList<DmUnitSurveyMarketEvent> ReadCheckoutRuns(DmCoreMonth active, DmSurveyContract contract,
        DmSurveyPeriod period, int expectedVersion, string recipient, string vendorId, int invitationLimit)
    {
        // The current signed terms authorize a market scope only. A caller cannot add a vendor restriction.
        if (invitationLimit <= 0 || vendorId != null || active is not { Retail.Closed: true } ||
            contract?.Periods == null || period == null || period.Version != expectedVersion ||
            period.Index < 0 || period.Index >= contract.Periods.Count ||
            !ReferenceEquals(contract.Periods[period.Index], period) ||
            period.Terms?.Scope?.Economies is not { Length: > 0 } economies ||
            !DmUnitSurveyConsent.CanCollect(contract, period, active.Month, recipient, economies[0])) return [];

        return active.UnitMarketEvidence.ReadCheckoutRuns(active.Month, economies,
            active.Retail.Offers.Values.Where(DmUnitCheckoutQuote));
    }

    private static bool DmUnitCheckoutQuote(DmRetailOffer offer) =>
        offer is { Kind: DmExposureProductKind.Hardware, PlatformId: nameof(Platform.PC),
            OnSale: true, HouseholdRetail: true, UnitMinor: > 0 } &&
        !string.IsNullOrWhiteSpace(offer.VendorId) && !string.IsNullOrWhiteSpace(offer.ProductId);

    private void RecordDmUnitWalletBlock(DmCoreMonth active, IReadOnlyList<DmRetailLayer> buyers,
        DmExposureOffer exposure, long offset, long count)
    {
        var quote = active.Retail.Offers[exposure.OfferId];
        string checkoutVendor = DmUnitCheckoutQuote(quote) ? quote.VendorId : null;
        foreach (var buyer in buyers)
        {
            if (offset >= buyer.Layer.Count)
            {
                offset -= buyer.Layer.Count;
                continue;
            }
            long length = Math.Min(count, buyer.Layer.Count - offset);
            string economy = DmCountryUnits.MarketResidence(buyer.Group);
            foreach (var span in DmUnitMarketSlice(buyer.Layer, offset, length))
                RecordDmUnitMarketSpan(active, new(economy, quote.Region, quote.ProductId, buyer.Group.CurrencyId, quote.UnitMinor),
                    DmUnitMarketOutcome.WalletBlocked, span, checkoutVendor);
            count -= length;
            if (count == 0) break;
            offset = 0;
        }
    }

    private void RecordDmUnitHardwarePurchase(DmCoreMonth active, DmRetailOffer offer, DmRetailReceipt receipt)
    {
        foreach (var payer in receipt.Payers)
            RecordDmUnitMarketSpan(active, new(EconomicRegionCatalog.CanonicalEconomy(payer.EconomyId),
                receipt.Region, offer.ProductId, payer.CurrencyId, receipt.UnitMinor, offer.VendorId), DmUnitMarketOutcome.Purchased, payer.Household);
    }

    // Called after inventory allocation and before any additional approvals. The stock
    // allowance is applied to the funded sequence in checkout order for this quote.
    internal void RecordDmUnitHardwareStockout(string region, string productId, long unitMinor, int fundedUnits, int inventoryCapableUnits)
    {
        if (DynamicMarketMonth is not { Retail: { Closed: false } } active || DynamicMarket.CountryUnits?.Month != active.Month ||
            inventoryCapableUnits < 0 || inventoryCapableUnits >= fundedUnits || unitMinor <= 0 || !DmRetailManaged(region, productId)) return;
        var funding = DmRetailHardwareFunding(region, productId, fundedUnits, unitMinor, includeSlices: true);
        if (funding.Units != fundedUnits) return;
        long covered = inventoryCapableUnits;
        foreach (var slice in funding.Slices)
        {
            long allocated = Math.Min(covered, slice.Units);
            covered -= allocated;
            var offer = slice.Intent.Offer;
            if (allocated == slice.Units || offer.Kind != DmExposureProductKind.Hardware || offer.PlatformId != nameof(Platform.PC)) continue;
            var group = slice.Intent.Buyer.Group;
            string economy = DmCountryUnits.MarketResidence(group);
            foreach (var span in DmUnitMarketSlice(slice.Layer, allocated, slice.Units - allocated))
                RecordDmUnitMarketSpan(active, new(economy, region, productId, group.CurrencyId, unitMinor, offer.VendorId),
                    DmUnitMarketOutcome.Stockout, span);
        }
    }

    private void RecordDmUnitMarketSpan(DmCoreMonth active, DmUnitMarketQuote quote, DmUnitMarketOutcome outcome,
        DmCountryHouseholdSpan span, string checkoutVendor = null)
    {
        var country = DynamicMarket.CountryUnits;
        if (country?.Month != active.Month) return;
        foreach (var verified in DmCountryUnits.VerifiedMarketHouseholds(country, quote.EconomyId, span))
        {
            active.UnitMarketEvidence.Record(quote, outcome, verified);
            if (checkoutVendor != null)
                active.UnitMarketEvidence.RecordCheckoutWalletBlock(quote with { VendorId = checkoutVendor }, verified);
        }
    }

    private static IEnumerable<DmCountryHouseholdSpan> DmUnitMarketSlice(DmCohortLayer layer, long offset, long count)
    {
        foreach (var span in DmCountryUnits.Households(layer))
        {
            if (offset >= span.Count)
            {
                offset -= span.Count;
                continue;
            }
            long length = Math.Min(count, span.Count - offset);
            yield return span with { Start = checked(span.Start + offset), Count = length };
            count -= length;
            if (count == 0) yield break;
            offset = 0;
        }
    }

    private DmUnitMarketStatistics BuildDmUnitMarketStatistics(DmCoreMonth active, long? savingsBandWidthMinor = null)
    {
        var country = DynamicMarket.CountryUnits;
        var savings = savingsBandWidthMinor is long width && width > 0 && country?.Month == active.Month
            ? DmUnitMarketSavings(country, DynamicMarket.Cohorts, width) : Array.Empty<DmUnitMarketSavingsBand>();
        return active.UnitMarketEvidence.Summarize(active.Month, Array.AsReadOnly(savings));
    }

    private static DmUnitMarketSavingsBand[] DmUnitMarketSavings(DmCountryUnitState country, DmCohortState cohorts, long width)
    {
        var bands = new Dictionary<(string Economy, string Currency, long Lower), long>();
        foreach (var group in cohorts.Groups)
        {
            string economy = DmCountryUnits.MarketResidence(group);
            if (economy == null || string.IsNullOrWhiteSpace(group.CurrencyId)) continue;
            var balances = group.SavingsBuckets == null
                ? group.Layers.SelectMany(layer => DmCountryUnits.Households(layer)
                    .Select(span => (Savings: layer.HardwareSavingsMinor, Span: span)))
                : group.SavingsBuckets.SelectMany(bucket => bucket.Cells)
                    .SelectMany(cell => cell.Runs.SelectMany(run => run.Households)
                        .Select(span => (Savings: cell.SavingsMinor, Span: span)));
            foreach (var (balance, span) in balances)
            {
                long verified = DmCountryUnits.VerifiedMarketHouseholds(country, economy, span).Sum(piece => piece.Count);
                if (verified == 0) continue;
                var key = (economy, group.CurrencyId, balance / width * width);
                bands[key] = checked(bands.GetValueOrDefault(key) + verified);
            }
        }
        return bands.OrderBy(row => row.Key.Economy, StringComparer.Ordinal).ThenBy(row => row.Key.Currency, StringComparer.Ordinal)
            .ThenBy(row => row.Key.Lower).Select(row =>
            {
                var (economy, currency, lower) = row.Key;
                Int128 upper = (Int128)lower + width;
                return new DmUnitMarketSavingsBand(economy, currency, new(lower, upper <= long.MaxValue ? (long?)upper : null, row.Value));
            }).ToArray();
    }
}
