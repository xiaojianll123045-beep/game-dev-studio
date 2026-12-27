#if DM_RETAIL_QUOTE_INDEX_PROBE
using System;
using System.Diagnostics;
using System.Linq;

internal static class QuoteIndexProbe
{
    private sealed record Quote(int Id, string Region, string Product, int Price, string? System, bool OnSale);
    private sealed record Check(string Region, string[] Products, int Price, string? System);

    public static void Main()
    {
        Run(18, 2_000);
        Run(356, 20_000);
        Run(3_560, 20_000);
    }

    private static void Run(int quoteCount, int checks)
    {
        string[] regions = ["NA", "EU", "SAF", "EA", "JP", "OC"];
        var quotes = Enumerable.Range(0, quoteCount).Select(i => new Quote(i, regions[(i / 4) % regions.Length],
            $"product/{i / 4}", 900 + i % 2, i % 8 < 4 ? null : "BALLY", i % 7 != 0)).ToArray();
        var frozen = quotes.ToDictionary(q => q.Id);
        var work = Enumerable.Range(0, checks).Select(i =>
        {
            var q = quotes[(i * 131) % quotes.Length];
            string[] products = [q.Product, "missing", q.Product.ToUpperInvariant(), quotes[(i * 47) % quotes.Length].Product];
            return new Check(q.Region, products, q.Price, q.System);
        }).ToArray();
        var index = frozen.Values.ToLookup(q => (q.Region, q.Product));

        foreach (var query in work.Take(Math.Min(checks, quoteCount * 2)))
        {
            var byProduct = frozen.Values.Where(q => q.Region == query.Region).ToLookup(q => q.Product, StringComparer.Ordinal);
            foreach (string product in query.Products)
                if (!ReferenceEquals(byProduct[product].FirstOrDefault(), index[(query.Region, product)].FirstOrDefault()))
                    throw new InvalidOperationException("First frozen representative changed");
            if (!Legacy(frozen.Values, query).SequenceEqual(Legacy(index[(query.Region, query.Products[0])], query)))
                throw new InvalidOperationException("Ordered legacy match or ambiguity changed");
        }

        long ScanDiagnostics() => work.Sum(query =>
        {
            var byProduct = frozen.Values.Where(q => q.Region == query.Region).ToLookup(q => q.Product, StringComparer.Ordinal);
            return query.Products.Sum(product => (long)(byProduct[product].FirstOrDefault()?.Id ?? -1));
        });
        long IndexDiagnostics()
        {
            var lookup = frozen.Values.ToLookup(q => (q.Region, q.Product));
            return work.Sum(query => query.Products.Sum(product => (long)(lookup[(query.Region, product)].FirstOrDefault()?.Id ?? -1)));
        }
        long ScanLegacy() => work.Sum(query => Legacy(frozen.Values, query).Sum(q => (long)q.Id + 1));
        long IndexLegacy()
        {
            var lookup = frozen.Values.ToLookup(q => (q.Region, q.Product));
            return work.Sum(query => Legacy(lookup[(query.Region, query.Products[0])], query).Sum(q => (long)q.Id + 1));
        }

        Console.WriteLine($"quotes={quoteCount} calls={checks}");
        Compare("diagnostics", ScanDiagnostics, IndexDiagnostics);
        Compare("legacy-attachment", ScanLegacy, IndexLegacy);
    }

    private static System.Collections.Generic.IEnumerable<Quote> Legacy(System.Collections.Generic.IEnumerable<Quote> quotes, Check query) =>
        quotes.Where(q => q.Region == query.Region && q.Product == query.Products[0] && q.OnSale &&
            q.Price == query.Price && q.System == query.System).Take(2);

    private static void Compare(string label, Func<long> scan, Func<long> indexed)
    {
        long expected = scan();
        if (indexed() != expected) throw new InvalidOperationException("Aggregate results differ");
        var before = new (double Ms, long Bytes)[5];
        var after = new (double Ms, long Bytes)[5];
        for (int i = 0; i < before.Length; i++)
        {
            if (i % 2 != 0) after[i] = Measure(indexed, expected);
            before[i] = Measure(scan, expected);
            if (i % 2 == 0) after[i] = Measure(indexed, expected);
        }
        Console.WriteLine(FormattableString.Invariant($"{label} scan_ms={Median(before.Select(x => x.Ms)):F2} index_ms={Median(after.Select(x => x.Ms)):F2} scan_bytes={Median(before.Select(x => x.Bytes))} index_bytes={Median(after.Select(x => x.Bytes))}"));
    }

    private static T Median<T>(System.Collections.Generic.IEnumerable<T> values) => values.Order().ElementAt(2);

    private static (double Ms, long Bytes) Measure(Func<long> action, long expected)
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        long value = action();
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (value != expected) throw new InvalidOperationException("Measured results differ");
        return (ms, allocated);
    }
}
#endif
