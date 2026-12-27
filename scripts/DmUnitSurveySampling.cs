using System;
using System.Collections.Generic;
using System.Linq;

internal readonly record struct DmUnitSurveyHousehold(string Source, long Slot);
internal readonly record struct DmUnitSurveyCheckout(string Economy, string Region, string Vendor, string Product, string Currency);

internal static class DmUnitSurveySampling
{
    internal static string Key(params string[] parts) => string.Concat(parts.Select(p => FormattableString.Invariant($"{p?.Length ?? -1}:{p}")));

    internal static Random Stream(ulong seed, string lane, string wave, DmUnitSurveyHousehold household) =>
        new IndustryReplayState { Seed = seed }.Get(Key(lane, wave, household.Source, FormattableString.Invariant($"{household.Slot}")));

    internal static DmUnitSurveyHousehold[] Draw(IReadOnlyList<DmUnitSurveyMarketEvent> rows, ulong seed, string wave, int skip, int limit,
        IEnumerable<DmUnitSurveyHousehold> excluded = null)
    {
        if (limit <= 0 || skip < 0) return [];
        var ordered = rows.Select(r => r.Households).OrderBy(s => s.SourceId, StringComparer.Ordinal).ThenBy(s => s.Start);
        var runs = new List<DmCountryHouseholdSpan>();
        foreach (var span in ordered)
        {
            if (runs.Count > 0 && runs[^1] is { } last && last.SourceId == span.SourceId && span.Start <= last.End)
                runs[^1] = last with { Count = Math.Max(last.End, span.End) - last.Start };
            else runs.Add(span);
        }
        if (excluded != null) runs = Exclude(runs, excluded);
        var ends = new long[runs.Count];
        long total = 0;
        for (int i = 0; i < runs.Count; i++) ends[i] = total = checked(total + runs[i].Count);
        if (skip >= total) return [];
        int count = (int)Math.Min(limit, total - skip);
        var result = new DmUnitSurveyHousehold[count];
        var swaps = new Dictionary<long, long>();
        var random = Stream(seed, "checkout-invitations", wave, default);
        for (long i = 0; i < (long)skip + count; i++)
        {
            long end = total - i - 1;
            long slot = random.NextInt64(end + 1);
            long rank = swaps.GetValueOrDefault(slot, slot);
            if (slot != end) swaps[slot] = swaps.GetValueOrDefault(end, end);
            swaps.Remove(end);
            if (i < skip) continue;
            int index = Array.BinarySearch(ends, rank + 1);
            if (index < 0) index = ~index;
            var span = runs[index];
            result[(int)(i - skip)] = new(span.SourceId, span.Start + (rank - (index == 0 ? 0 : ends[index - 1])));
        }
        return result;
    }

    private static List<DmCountryHouseholdSpan> Exclude(List<DmCountryHouseholdSpan> runs, IEnumerable<DmUnitSurveyHousehold> households)
    {
        var blocked = households.OrderBy(h => h.Source, StringComparer.Ordinal).ThenBy(h => h.Slot).Distinct()
            .ToLookup(h => h.Source, h => h.Slot, StringComparer.Ordinal);
        var result = new List<DmCountryHouseholdSpan>(runs.Count);
        foreach (var source in runs.GroupBy(run => run.SourceId, StringComparer.Ordinal))
        {
            using var slots = blocked[source.Key].GetEnumerator();
            bool hasSlot = slots.MoveNext();
            foreach (var run in source)
            {
                long start = run.Start;
                while (hasSlot && slots.Current < run.End)
                {
                    long slot = slots.Current;
                    if (slot >= start)
                    {
                        if (slot > start) result.Add(run with { Start = start, Count = slot - start });
                        start = slot + 1;
                    }
                    hasSlot = slots.MoveNext();
                }
                if (start < run.End) result.Add(run with { Start = start, Count = run.End - start });
            }
        }
        return result;
    }

    // Sweep sorted spans only for selected households. Normalize repeated offers and prices before choosing a checkout.
    internal static Dictionary<DmUnitSurveyHousehold, DmUnitSurveyMarketEvent[]> Match(
        IReadOnlyList<DmUnitSurveyMarketEvent> rows, DmUnitSurveyHousehold[] households)
    {
        var bySource = rows.ToLookup(row => row.Households.SourceId, StringComparer.Ordinal);
        var result = new Dictionary<DmUnitSurveyHousehold, DmUnitSurveyMarketEvent[]>(households.Length);
        foreach (var group in households.GroupBy(h => h.Source, StringComparer.Ordinal))
        {
            var spans = bySource[group.Key].OrderBy(row => row.Households.Start).ToArray();
            var live = new List<DmUnitSurveyMarketEvent>();
            int next = 0;
            foreach (var household in group.OrderBy(h => h.Slot))
            {
                while (next < spans.Length && spans[next].Households.Start <= household.Slot) live.Add(spans[next++]);
                live.RemoveAll(row => row.Households.End <= household.Slot);
                result.Add(household, live.GroupBy(row => Checkout(row.Quote))
                    .OrderBy(g => g.Key.Economy, StringComparer.Ordinal).ThenBy(g => g.Key.Region, StringComparer.Ordinal)
                    .ThenBy(g => g.Key.Vendor, StringComparer.Ordinal).ThenBy(g => g.Key.Product, StringComparer.Ordinal)
                    .ThenBy(g => g.Key.Currency, StringComparer.Ordinal)
                    .Select(g => g.OrderBy(row => Rank(row.Outcome)).First()).ToArray());
            }
        }
        return result;
    }

    private static int Rank(DmUnitMarketOutcome outcome) => outcome switch
    {
        DmUnitMarketOutcome.Purchased => 0,
        DmUnitMarketOutcome.Stockout => 1,
        _ => 2
    };

    private static DmUnitSurveyCheckout Checkout(DmUnitMarketQuote quote) =>
        new(quote.EconomyId, quote.Region, quote.VendorId, quote.ProductId, quote.Currency);
}
