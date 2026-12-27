using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    public IndustryEconomicHistory EconomicHistory { get; set; } = new();
}

public sealed record EconomicRelease(string Id, string Title, string CompanyId, double? DevelopmentCost);
public sealed record EconomicCompanyRevenue(string Id, string Name, double Receipts)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double EnjoinableReceipts { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double NonOperatingReceipts { get; init; }
}
public sealed record EconomicYear(int ThroughMonth, int ObservedMonths, int Releases, int CostSamples, int PlayerSamples,
    double? AverageDevelopmentCost, EconomicCompanyRevenue[] Companies)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? OperatingReceipts { get; init; }
}

public sealed partial class EconomicMonth
{
    public int Month { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool PatentRevenueTracked { get; set; }
    public Dictionary<string,EconomicRelease> Titles { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string,EconomicCompanyRevenue> Companies { get; set; } = new(StringComparer.Ordinal);

    internal void Credit(string id, string name, double amount, double enjoinableShare = 0, double operatingShare = 1)
    {
        Companies.TryGetValue(id, out var prior);
        Companies[id] = new(id, name, (prior?.Receipts ?? 0) + amount) {
            EnjoinableReceipts = (prior?.EnjoinableReceipts ?? 0) + amount * operatingShare * enjoinableShare,
            NonOperatingReceipts = (prior?.NonOperatingReceipts ?? 0) + amount * (1 - operatingShare)
        };
    }
}

// One bucket per real close. Annual receipts survive a firm's exit or rename.
public sealed class IndustryEconomicHistory
{
    internal const string Player = "player";
    public List<EconomicMonth> Closed { get; set; } = new();
    public EconomicMonth Pending { get; set; }
    public List<EconomicYear> Years { get; set; } = new();

    internal EconomicMonth Open(int month)
    {
        // A migrated clock may skip unobserved periods. Never carry their receipts into a later year.
        if (Pending != null && Pending.Month < month) Pending = null;
        Pending ??= new() { Month = month };
        if (Pending.Month != month) throw new InvalidOperationException("Economic postings span an unclosed month");
        return Pending;
    }

    internal void Close(int month)
    {
        Closed.RemoveAll(m => m.Month <= month - 12);
        var close = Open(month);
        close.PatentRevenueTracked = true;
        close.ResearchDebits ??= new();
        Closed.Add(close);
        Pending = null;
        if (month % 12 == 0) Years.Add(Rolling());
    }

    internal PatentRevenueWindow PatentRevenue(string id, int month, int months)
    {
        double total = 0, enjoinable = 0;
        for (int i = Closed.Count - 1; i >= 0 && Closed[i].Month > month - months; i--)
            Add(Closed[i]);
        if (Pending != null && Pending.Month > month - months) Add(Pending);
        return new(total, Math.Min(total, enjoinable));

        void Add(EconomicMonth book)
        {
            if (book.Month > month || !book.Companies.TryGetValue(id, out var row)) return;
            total += Math.Max(0, row.Receipts - row.NonOperatingReceipts);
            enjoinable += row.EnjoinableReceipts;
        }
    }

    internal EconomicYear Rolling()
    {
        var titles = Closed.SelectMany(m => m.Titles.Values).ToArray();
        var known = titles.Where(t => t.DevelopmentCost.HasValue).ToArray();
        var companies = Closed.SelectMany(m => m.Companies.Values).GroupBy(c => c.Id,StringComparer.Ordinal)
            .Select(g => g.Last() with { Receipts = g.Sum(c => c.Receipts), EnjoinableReceipts = 0, NonOperatingReceipts = 0 })
            .OrderByDescending(c => c.Receipts).ThenBy(c => c.Id,StringComparer.Ordinal).ToArray();
        return new(Closed.LastOrDefault()?.Month ?? 0, Closed.Count, titles.Length, known.Length,
            known.Count(t => t.CompanyId == Player), known.Select(t => t.DevelopmentCost).Average(), companies) {
            OperatingReceipts = Closed.Sum(FixF21IndustryRevenue.OperatingReceipts)
        };
    }

    internal void Validate(int month)
    {
        static bool Amount(double n) => double.IsFinite(n) && n >= 0;
        static bool ValidCompany(EconomicCompanyRevenue c) => c != null && !string.IsNullOrEmpty(c.Id) && c.Name != null && Amount(c.Receipts) &&
            Amount(c.EnjoinableReceipts) && c.EnjoinableReceipts <= c.Receipts &&
            Amount(c.NonOperatingReceipts) && c.NonOperatingReceipts <= c.Receipts;
        static bool ValidBucket(EconomicMonth m) => m?.Titles != null && m.Companies != null &&
            m.Companies.All(p => ValidCompany(p.Value) && p.Value.Id == p.Key) &&
            m.Titles.All(p => p.Value is {} t && p.Key == t.Id && !string.IsNullOrEmpty(t.Id) && !string.IsNullOrEmpty(t.CompanyId) &&
                t.Title != null && (!t.DevelopmentCost.HasValue || Amount(t.DevelopmentCost.Value)));
        if (Closed == null || Closed.Count > 12 || Closed.Where((m,i) => !ValidBucket(m) || m.Month <= month - 12 || m.Month > month || m.Month < 1 || i > 0 && Closed[i-1].Month >= m.Month).Any() ||
            Pending != null && (!ValidBucket(Pending) || Pending.Month != month + 1) || Years == null ||
            Years.Where((y,i) => y == null || y.ThroughMonth <= 0 || y.ThroughMonth > month || y.ThroughMonth % 12 != 0 || i > 0 && Years[i-1].ThroughMonth >= y.ThroughMonth ||
                y.ObservedMonths is < 1 or > 12 || y.PlayerSamples < 0 || y.CostSamples < y.PlayerSamples || y.Releases < y.CostSamples ||
                (y.CostSamples == 0) != (y.AverageDevelopmentCost == null) || y.AverageDevelopmentCost is double avg && !Amount(avg) || y.OperatingReceipts is double operating && !Amount(operating) || y.Companies == null || y.Companies.Any(c => !ValidCompany(c))).Any())
            throw new JsonException("Invalid EconomicHistory month, release cost or company receipts");
    }
}
