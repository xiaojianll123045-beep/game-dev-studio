using System;
using System.Collections.Generic;
using System.Linq;

// A permanent identity names a position inside an original household interval.
public sealed record DmCountryHouseholdSpan(string SourceId, long Start, long Count)
{
    internal long End => checked(Start + Count);
}

public static partial class DmCountryUnits
{
    // Unmapped legacy layers receive their current stable ID at their first committed freeze.
    internal static IReadOnlyList<DmCountryHouseholdSpan> Households(DmCohortLayer layer) =>
        layer.HouseholdSpans is { Count: > 0 } ? layer.HouseholdSpans : [new(layer.Id, 0, layer.Count)];

    internal static void SplitHouseholds(DmCohortLayer layer, DmCohortLayer selected, DmCohortLayer remaining)
    {
        var spans = Households(layer);
        if (selected == null || remaining == null)
        {
            (selected ?? remaining).HouseholdSpans = new(spans);
            return;
        }
        var split = DmExposureDecision.HouseholdCut;
        if (split != null && spans.Count > 0)
        {
            int n = spans.Count;
            Span<long> sizes = n <= 128 ? stackalloc long[n] : new long[n];
            for (int j = 0; j < n; j++) sizes[j] = spans[j].Count;
            int pivot = split(ref sizes[0], n, selected.Count, remaining.Count, out long take);
            if ((uint)pivot >= (uint)n || take <= 0 || take > spans[pivot].Count)
                throw new InvalidOperationException("Household split lost stable slots");
            var a = selected.HouseholdSpans; var b = remaining.HouseholdSpans;
            var mid = spans[pivot];
            a.Capacity = pivot + 1; b.Capacity = n - pivot - (take == mid.Count ? 1 : 0);
            for (int j = 0; j < pivot; j++) a.Add(spans[j]);
            a.Add(take == mid.Count ? mid : mid with { Count = take });
            if (take < mid.Count) b.Add(mid with { Start = checked(mid.Start + take), Count = mid.Count - take });
            for (int j = pivot + 1; j < n; j++) b.Add(spans[j]);
            if (!DmExposureDecision.VerifySlices) return;
        }
        var first = new List<DmCountryHouseholdSpan>();
        var rest = new List<DmCountryHouseholdSpan>();
        long left = selected.Count;
        foreach (var span in spans)
        {
            long count = Math.Min(left, span.Count);
            if (count > 0) first.Add(count == span.Count ? span : span with { Count = count });
            if (count < span.Count) rest.Add(count == 0 ? span : span with { Start = span.Start + count, Count = span.Count - count });
            left -= count;
        }
        if (left != 0 || rest.Sum(span => span.Count) != remaining.Count)
            throw new InvalidOperationException("Household split lost stable slots");
        if (split != null && (!selected.HouseholdSpans.SequenceEqual(first) || !remaining.HouseholdSpans.SequenceEqual(rest)))
            throw new InvalidOperationException("Native household identity mismatch");
        selected.HouseholdSpans = first;
        remaining.HouseholdSpans = rest;
    }

    internal static bool ValidHouseholds(DmCohortLayer layer)
    {
        if (layer.HouseholdSpans == null) return false;
        long previousEnd = 0;
        string previousSource = null;
        long left = layer.Count;
        foreach (var span in layer.HouseholdSpans)
        {
            if (!ValidSpan(span) || span.Count > left) return false;
            int order = StringComparer.Ordinal.Compare(previousSource, span.SourceId);
            if (order > 0 || order == 0 && span.Start < previousEnd) return false;
            previousEnd = span.End;
            previousSource = span.SourceId;
            left -= span.Count;
        }
        return left == 0 || layer.HouseholdSpans.Count == 0;
    }

    private static bool ValidSpan(DmCountryHouseholdSpan span) => span != null &&
        !string.IsNullOrWhiteSpace(span.SourceId) && span.Start >= 0 && span.Count > 0 && span.Start <= long.MaxValue - span.Count;
}
