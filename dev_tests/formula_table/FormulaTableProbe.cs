#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;

public partial class FormulaTableProbe : Node
{
    private const int WarmupPairs = 4;
    private const int SamplePairs = 9;
    private const int CampaignCopies = 32;
    private readonly record struct Query(string Region, int Year);
    private readonly record struct Sample(long Ticks, long Bytes, long Digest);

    public override void _Ready()
    {
        try
        {
            if (DisplayServer.GetName() != "headless" || !SteamManager.QaIsolationActive || SteamManager.Initialized)
                throw new InvalidOperationException("Run the probe in a headless Windows editor with an isolated Steam QA profile.");
            Run();
            GD.Print("FORMULA_TABLE PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"FORMULA_TABLE FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private static void Run()
    {
        string[] regions = RegionalMarket.Regions.ToArray();
        string[] allRegions = [.. regions, EconomicRegionCatalog.LegacyEmergingId];
        // Both paths depend on the same process-wide atlas initialization.
        int memberVisitsPerMonth = regions.Sum(region => EconomicRegionCatalog.Economies(region).Count);
        int playableCountries = EconomyData.All.Count;
        var table = RegionalIncomeTable.Build();
        int exactRows = 0;
        foreach (string region in allRegions)
        {
            for (int year = RegionalIncomeTable.FirstYear; year <= RegionalIncomeTable.LastYear; year++)
                Verify(table, region, year);
            Verify(table, region, int.MinValue);
            Verify(table, region, int.MaxValue);
            exactRows += RegionalIncomeTable.YearCount + 2;
        }
        if (table.TryGet(null, 1980, out _) || table.TryGet("", 1980, out _) || table.TryGet("na", 1980, out _))
            throw new InvalidOperationException("Unexpected table hit outside the canonical region domain.");
        if (!table.TryGet("NA", 1980, out var before))
            throw new InvalidOperationException("Missing canonical NA row.");
        var first = before.Copy();
        first.Shares[0] = double.NaN;
        first.Ability[0] = double.NaN;
        Verify(table, "NA", 1980);
        GD.Print($"FORMULA_TABLE EXACT rows={exactRows} doubles={exactRows * 6} playableCountries={playableCountries} activeRegions={regions.Length} activeCensusMembers={memberVisitsPerMonth} baselineMemberVisitsPerMonth={2 * memberVisitsPerMonth} payloadBytes={allRegions.Length * RegionalIncomeTable.YearCount * 6 * sizeof(double)}");

        // OpenDmCohortFunding traverses this same region order once per month.
        // Preserve the twelve repeated lookups within each calendar year.
        Query[] campaign = (from year in Enumerable.Range(1980, 30)
            from month in Enumerable.Range(1, 12)
            from region in regions
            select new Query(region, year)).ToArray();
        (double[] Shares, double[] Ability) Baseline(Query key) => ConsumerChoice.IncomeMix(key.Region, key.Year);
        (double[] Shares, double[] Ability) Preset(Query key) => table.Get(key.Region, key.Year).Copy();

        for (int i = 0; i < WarmupPairs; i++)
        {
            Compare(Measure(campaign, 1, Baseline), Measure(campaign, 1, Preset));
            GC.KeepAlive(RegionalIncomeTable.Build());
        }

        var baseline = new Sample[SamplePairs];
        var preset = new Sample[SamplePairs];
        var build = new Sample[SamplePairs];
        for (int i = 0; i < SamplePairs; i++)
        {
            if (i % 2 == 0)
            {
                baseline[i] = Measure(campaign, CampaignCopies, Baseline);
                preset[i] = Measure(campaign, CampaignCopies, Preset);
            }
            else
            {
                preset[i] = Measure(campaign, CampaignCopies, Preset);
                baseline[i] = Measure(campaign, CampaignCopies, Baseline);
            }
            Compare(baseline[i], preset[i]);
            build[i] = MeasureBuild();
        }
        long calls = (long)campaign.Length * CampaignCopies;
        double baselineTicks = Median(baseline.Select(sample => sample.Ticks));
        double presetTicks = Median(preset.Select(sample => sample.Ticks));
        double buildTicks = Median(build.Select(sample => sample.Ticks));
        double savedTicks = Median(baseline.Zip(preset, (original, lookup) => original.Ticks - lookup.Ticks));
        double paybackMonths = savedTicks > 0 ? buildTicks / (savedTicks / calls * regions.Length) : double.PositiveInfinity;
        GD.Print(FormattableString.Invariant($"FORMULA_TABLE BENCH pairs={SamplePairs} callsPerSample={calls} baselineNsPerCall={Nanoseconds(baselineTicks) / calls:F2} tableNsPerCall={Nanoseconds(presetTicks) / calls:F2} baselineBytesPerCall={Median(baseline.Select(sample => sample.Bytes)) / calls:F2} tableBytesPerCall={Median(preset.Select(sample => sample.Bytes)) / calls:F2} buildMs={Nanoseconds(buildTicks) / 1_000_000:F3} buildBytes={Median(build.Select(sample => sample.Bytes)):F0} paybackSimulationMonths={paybackMonths:F2} digest={baseline[0].Digest:X16}"));
        for (int i = 0; i < SamplePairs; i++)
            GD.Print(FormattableString.Invariant($"FORMULA_TABLE SAMPLE index={i + 1} baselineMs={Nanoseconds(baseline[i].Ticks) / 1_000_000:F3} tableMs={Nanoseconds(preset[i].Ticks) / 1_000_000:F3} buildMs={Nanoseconds(build[i].Ticks) / 1_000_000:F3}"));
    }

    private static void Verify(RegionalIncomeTable table, string region, int year)
    {
        var (originalShares, originalAbility) = ConsumerChoice.IncomeMix(region, year);
        var (tableShares, tableAbility) = table.Get(region, year).Copy();
        for (int band = 0; band < ConsumerChoice.IncomeBands; band++)
        {
            SameBits(originalShares[band], tableShares[band], region, year, band, "share");
            SameBits(originalAbility[band], tableAbility[band], region, year, band, "ability");
        }
    }

    private static void SameBits(double expected, double actual, string region, int year, int band, string field)
    {
        long left = BitConverter.DoubleToInt64Bits(expected), right = BitConverter.DoubleToInt64Bits(actual);
        if (left != right)
            throw new InvalidOperationException($"{region} {year} band {band} {field}: expected {left:X16}, got {right:X16}");
    }

    private static Sample Measure(Query[] campaign, int repetitions, Func<Query, (double[] Shares, double[] Ability)> calculate)
    {
        long digest = 0;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int repetition = 0; repetition < repetitions; repetition++)
        {
            foreach (var key in campaign)
            {
                var (shares, ability) = calculate(key);
                for (int band = 0; band < ConsumerChoice.IncomeBands; band++)
                {
                    digest = unchecked(digest * 31 + BitConverter.DoubleToInt64Bits(shares[band]));
                    digest = unchecked(digest * 31 + BitConverter.DoubleToInt64Bits(ability[band]));
                }
            }
        }
        return new(Stopwatch.GetTimestamp() - start, GC.GetAllocatedBytesForCurrentThread() - bytes, digest);
    }

    private static Sample MeasureBuild()
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        var table = RegionalIncomeTable.Build();
        var sample = new Sample(Stopwatch.GetTimestamp() - start, GC.GetAllocatedBytesForCurrentThread() - bytes, 0);
        GC.KeepAlive(table);
        return sample;
    }

    private static void Compare(Sample baseline, Sample preset)
    {
        if (baseline.Digest != preset.Digest)
            throw new InvalidOperationException($"Timed result diverged: {baseline.Digest:X16} versus {preset.Digest:X16}");
    }

    private static double Median(IEnumerable<long> values)
    {
        var sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    private static double Nanoseconds(double ticks) => ticks * (1_000_000_000d / Stopwatch.Frequency);
}

internal sealed class RegionalIncomeTable
{
    internal const int FirstYear = 1960, LastYear = 2030, YearCount = LastYear - FirstYear + 1;

    internal readonly record struct Row(double LowShare, double MiddleShare, double HighShare,
        double LowAbility, double MiddleAbility, double HighAbility)
    {
        internal (double[] Shares, double[] Ability) Copy() =>
            ([LowShare, MiddleShare, HighShare], [LowAbility, MiddleAbility, HighAbility]);
    }

    private readonly Dictionary<string, Row[]> _regions;

    private RegionalIncomeTable(Dictionary<string, Row[]> regions) => _regions = regions;

    internal static RegionalIncomeTable Build()
    {
        var regions = new Dictionary<string, Row[]>(StringComparer.Ordinal);
        foreach (string region in RegionalMarket.Regions.Append(EconomicRegionCatalog.LegacyEmergingId))
        {
            var series = new Row[YearCount];
            for (int index = 0; index < series.Length; index++)
            {
                var (shares, ability) = ConsumerChoice.IncomeMix(region, FirstYear + index);
                series[index] = new(shares[0], shares[1], shares[2], ability[0], ability[1], ability[2]);
            }
            regions.Add(region, series);
        }
        return new(regions);
    }

    internal bool TryGet(string region, int year, out Row row)
    {
        if (region != null && _regions.TryGetValue(region, out var series))
        {
            row = series[Math.Clamp(year, FirstYear, LastYear) - FirstYear];
            return true;
        }
        row = default;
        return false;
    }

    internal Row Get(string region, int year) => TryGet(region, year, out var row) ? row :
        throw new KeyNotFoundException($"Region outside the income table: {region}");
}
#endif
