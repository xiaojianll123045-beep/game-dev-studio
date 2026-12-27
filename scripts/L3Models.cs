using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    public L3World Background { get; set; } = new();
}

public sealed record L3Segment(long First, long Count, int Month, string Source);

public sealed partial class L3Bucket
{
    public string Sector { get; set; }
    public bool IsIndividual { get; set; }
    public long Count { get; set; }
    public long Staff { get; set; }
    public decimal Cash { get; set; }
    public decimal Revenue { get; set; }
    public decimal Payroll { get; set; }
    public decimal Purchases { get; set; }
    public decimal Capacity { get; set; }
    public List<L3Segment> Segments { get; set; } = new();
}

public sealed class L3Region
{
    public string Id { get; set; }
    public long FreeWorkers { get; set; }
    public decimal Savings { get; set; }
    public decimal Capital { get; set; }
    public decimal Wallet { get; set; }
    public decimal Wage { get; set; }
    public decimal MonthlyDemand { get; set; }
    public long HouseholdComputers { get; set; }
    public long HouseholdConsoles { get; set; }
    public long HouseholdMobiles { get; set; }
    public List<L3Bucket> Buckets { get; set; } = new();
}

public sealed partial class L3World
{
    public ulong Seed { get; set; }
    public int ForecastEpoch { get; set; }
    public int Month { get; set; }
    public long NextId { get; set; } = 1;
    public List<L3Region> Regions { get; set; } = new();
    [JsonIgnore] public long ActiveCount => Regions.Sum(r => r.Buckets.Sum(b => b.Count));

    internal void Advance(int month)
    {
        while (Month < month)
        {
            int next = checked(Month + 1);
            foreach (var region in Regions)
            {
                var before = Balances(region);
                SettleRegion(region, next);
                if (Balances(region) != before) throw new InvalidOperationException($"L3 ledger mismatch: {region.Id}/{next}");
            }
            Month = next;
        }
        Evict(Month);
    }

    private static (long Workers, decimal Cash) Balances(L3Region r) =>
        (checked(r.FreeWorkers + r.Buckets.Sum(b => b.Staff)), r.Savings + r.Capital + r.Wallet + r.Buckets.Sum(b => b.Cash));

    internal void ValidateLedger(int month)
    {
        if (Month > month || Month < 0 || NextId < 1 || Regions == null) throw new JsonException("Invalid L3 world");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var ranges = new List<L3Segment>();
        foreach (var region in Regions)
        {
            if (region == null || string.IsNullOrWhiteSpace(region.Id) || !keys.Add(region.Id) || region.FreeWorkers < 0 ||
                region.HouseholdConsoles < 0 || region.HouseholdMobiles < 0 ||
                region.Savings < 0 || region.Capital < 0 || region.Wallet < 0 || region.MonthlyDemand < 0 || region.HouseholdComputers < 0 || region.Wage < 0 || region.Buckets == null)
                throw new JsonException("Invalid L3 region");
            var sectors = new HashSet<string>(StringComparer.Ordinal);
            foreach (var b in region.Buckets)
            {
                if (b == null || string.IsNullOrWhiteSpace(b.Sector) || b.Count < 0 || b.Staff < 0 || b.Cash < 0 || b.Capacity < 0 ||
                    (b.IsIndividual ? b.Count != 1 : !sectors.Add(b.Sector)) || b.Segments == null)
                    throw new JsonException("Invalid L3 bucket");
                long remaining = b.Count;
                long bucketEnd = 1;
                foreach (var seg in b.Segments)
                {
                    if (seg == null || seg.Count <= 0 || seg.Count > remaining || seg.Month > Month || seg.First <= 0 ||
                        seg.First > NextId - seg.Count || string.IsNullOrEmpty(seg.Source)) throw new JsonException("Invalid L3 segment");
                    if (seg.First < bucketEnd) throw new JsonException("Unordered L3 identities");
                    bucketEnd = checked(seg.First + seg.Count);
                    remaining -= seg.Count;
                    ranges.Add(seg);
                }
                if (remaining != 0) throw new JsonException("Incomplete L3 segment");
            }
        }
        long end = 1;
        foreach (var seg in ranges.OrderBy(x => x.First))
        {
            if (seg.First < end) throw new JsonException("Overlapping L3 identities");
            end = seg.First + seg.Count;
        }
    }
}
