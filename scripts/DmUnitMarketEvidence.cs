using System;
using System.Collections.Generic;
using System.Linq;

// The evidence and its report live inside the simulation. A disclosure decision is required
// before any of these counts may be placed in DmUnitCountryPublication.
internal sealed record DmUnitMarketQuote(string EconomyId, string Region, string ProductId, string Currency, long UnitMinor,
    string VendorId = null);

// Counts describe observed managed retail activity only. A null field has no evidence.
internal sealed record DmUnitMarketCount(long? Purchased, long? Blocked, long? Stockout);

internal sealed record DmUnitMarketSavingsBand(string EconomyId, string Currency, DmUnitSpendingBand Band);

internal sealed record DmUnitMarketStatistics(int Month,
    IReadOnlyList<(string EconomyId, DmUnitMarketCount Counts)> Countries,
    IReadOnlyList<(DmUnitMarketQuote Quote, DmUnitMarketCount Counts)> Quotes,
    IReadOnlyList<DmUnitMarketSavingsBand> SavingsBands);

internal enum DmUnitMarketOutcome { Purchased, WalletBlocked, Stockout }

internal sealed partial class DmUnitMarketEvidence
{
    private readonly Dictionary<(DmUnitMarketQuote Quote, DmUnitMarketOutcome Outcome), List<DmCountryHouseholdSpan>> _observed = new();
    private Dictionary<DmUnitMarketQuote, List<DmCountryHouseholdSpan>> _checkoutWalletBlocks;
    private readonly Dictionary<string, List<(DmUnitMarketQuote Quote, DmUnitMarketOutcome Outcome, List<DmCountryHouseholdSpan> Spans)>>
        _hardwareByProduct = new(StringComparer.Ordinal);

    internal void Record(DmUnitMarketQuote quote, DmUnitMarketOutcome outcome, DmCountryHouseholdSpan households)
    {
        var key = (quote, outcome);
        if (!_observed.TryGetValue(key, out var spans))
        {
            _observed.Add(key, spans = []);
            if (quote.VendorId != null && outcome is (DmUnitMarketOutcome.Purchased or DmUnitMarketOutcome.Stockout))
            {
                if (!_hardwareByProduct.TryGetValue(quote.ProductId, out var entries))
                    _hardwareByProduct.Add(quote.ProductId, entries = []);
                entries.Add((quote, outcome, spans));
            }
        }
        spans.Add(households);
    }

    internal void RecordCheckoutWalletBlock(DmUnitMarketQuote quote, DmCountryHouseholdSpan household)
    {
        _checkoutWalletBlocks ??= new();
        if (!_checkoutWalletBlocks.TryGetValue(quote, out var spans))
            _checkoutWalletBlocks.Add(quote, spans = []);
        spans.Add(household);
    }

    internal IReadOnlyList<DmUnitSurveyMarketEvent> ReadCheckoutRuns(int month, string[] economies,
        IEnumerable<DmRetailOffer> verifiedOffers)
    {
        var allowed = economies.ToHashSet(StringComparer.Ordinal);
        var quotes = verifiedOffers.Select(offer => (offer.Region, offer.ProductId, offer.VendorId, offer.UnitMinor)).ToHashSet();
        bool Verified(DmUnitMarketQuote quote) => allowed.Contains(quote.EconomyId) &&
            EconomicRegionCatalog.ForEconomy(quote.EconomyId) == quote.Region &&
            !string.IsNullOrWhiteSpace(quote.Currency) && quotes.Contains((quote.Region, quote.ProductId, quote.VendorId, quote.UnitMinor));

        var evidence = _observed.Where(entry => entry.Key.Outcome is DmUnitMarketOutcome.Purchased or DmUnitMarketOutcome.Stockout &&
                Verified(entry.Key.Quote))
            .Select(entry => (entry.Key.Quote, entry.Key.Outcome, Spans: entry.Value));
        if (_checkoutWalletBlocks != null)
            evidence = evidence.Concat(_checkoutWalletBlocks.Where(entry => Verified(entry.Key))
                .Select(entry => (Quote: entry.Key, Outcome: DmUnitMarketOutcome.WalletBlocked, Spans: entry.Value)));

        var result = new List<DmUnitSurveyMarketEvent>();
        foreach (var scope in evidence.GroupBy(row => Demand(row.Quote))
            .OrderBy(group => group.Key.Country, StringComparer.Ordinal).ThenBy(group => group.Key.Region, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Product, StringComparer.Ordinal).ThenBy(group => group.Key.Currency, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Vendor, StringComparer.Ordinal))
        {
            var covered = Enumerable.Empty<DmCountryHouseholdSpan>().ToLookup(span => span.SourceId, StringComparer.Ordinal);
            foreach (var outcome in new[] { DmUnitMarketOutcome.Purchased, DmUnitMarketOutcome.Stockout, DmUnitMarketOutcome.WalletBlocked })
            {
                foreach (var row in scope.Where(row => row.Outcome == outcome).OrderBy(row => row.Quote.UnitMinor))
                {
                    var runs = Union(row.Spans).OrderBy(span => span.SourceId, StringComparer.Ordinal).ToArray();
                    foreach (var run in runs)
                        foreach (var uncovered in Unfulfilled(run, covered[run.SourceId]))
                            result.Add(new(row.Quote, outcome, uncovered, Month: month));
                    covered = Union(covered.SelectMany(group => group).Concat(runs))
                        .ToLookup(span => span.SourceId, StringComparer.Ordinal);
                }
            }
        }
        return result.AsReadOnly();
    }

    internal DmUnitMarketStatistics Summarize(int month, IReadOnlyList<DmUnitMarketSavingsBand> savings)
    {
        var scopes = _observed.Where(row => row.Key.Outcome == DmUnitMarketOutcome.Purchased)
            .SelectMany(row => row.Value.Select(span => (row.Key.Quote, Span: span)))
            .ToLookup(row => Demand(row.Quote), row => row.Span);
        var fulfilled = scopes.ToDictionary(scope => scope.Key, scope => Union(scope).ToLookup(span => span.SourceId));
        var quotes = _observed.GroupBy(row => row.Key.Quote)
            .OrderBy(group => group.Key.EconomyId, StringComparer.Ordinal).ThenBy(group => group.Key.Region, StringComparer.Ordinal)
            .ThenBy(group => group.Key.ProductId, StringComparer.Ordinal).ThenBy(group => group.Key.Currency, StringComparer.Ordinal)
            .ThenBy(group => group.Key.UnitMinor).ThenBy(group => group.Key.VendorId, StringComparer.Ordinal)
            .Select(group =>
            {
                var rows = group.ToDictionary(row => row.Key.Outcome, row => Union(row.Value).ToArray());
                if (rows.TryGetValue(DmUnitMarketOutcome.Stockout, out var shortages) &&
                    fulfilled.TryGetValue(Demand(group.Key), out var purchased))
                    rows[DmUnitMarketOutcome.Stockout] = shortages.SelectMany(span => Unfulfilled(span, purchased[span.SourceId])).ToArray();
                return (Quote: group.Key, Outcomes: rows);
            }).ToArray();
        return new(month,
            Array.AsReadOnly(quotes.GroupBy(row => row.Quote.EconomyId).Select(group =>
                (group.Key, Counts(group.SelectMany(row => row.Outcomes)))).ToArray()),
            Array.AsReadOnly(quotes.Select(row => (row.Quote, Counts(row.Outcomes))).ToArray()), savings);
    }

    // Month is the delivery window for these uncontracted retail orders. A later checkout
    // at a different price can satisfy the same demand but keeps its own paid price.
    private static (string Country, string Region, string Product, string Currency, string Vendor) Demand(DmUnitMarketQuote quote) =>
        (quote.EconomyId, quote.Region, quote.ProductId, quote.Currency, quote.VendorId);

    private static DmUnitMarketCount Counts(IEnumerable<KeyValuePair<DmUnitMarketOutcome, DmCountryHouseholdSpan[]>> rows)
    {
        var outcomes = rows.ToLookup(row => row.Key, row => row.Value);
        long? Count(DmUnitMarketOutcome outcome) => outcomes.Contains(outcome)
            ? Union(outcomes[outcome].SelectMany(spans => spans)).Sum(span => span.Count) : null;
        return new(Count(DmUnitMarketOutcome.Purchased), Count(DmUnitMarketOutcome.WalletBlocked), Count(DmUnitMarketOutcome.Stockout));
    }

    private static IEnumerable<DmCountryHouseholdSpan> Union(IEnumerable<DmCountryHouseholdSpan> spans)
    {
        foreach (var source in spans.GroupBy(span => span.SourceId, StringComparer.Ordinal))
        {
            DmCountryHouseholdSpan run = null;
            foreach (var span in source.OrderBy(span => span.Start))
            {
                if (run == null) run = span;
                else if (span.Start <= run.End) run = run with { Count = Math.Max(run.End, span.End) - run.Start };
                else
                {
                    yield return run;
                    run = span;
                }
            }
            if (run != null) yield return run;
        }
    }

    private static IEnumerable<DmCountryHouseholdSpan> Unfulfilled(DmCountryHouseholdSpan demand, IEnumerable<DmCountryHouseholdSpan> filled)
    {
        long cursor = demand.Start;
        foreach (var span in filled)
        {
            if (span.End <= cursor) continue;
            if (span.Start >= demand.End) break;
            if (span.Start > cursor) yield return demand with { Start = cursor, Count = span.Start - cursor };
            cursor = Math.Min(span.End, demand.End);
            if (cursor == demand.End) yield break;
        }
        if (cursor < demand.End) yield return demand with { Start = cursor, Count = demand.End - cursor };
    }
}
