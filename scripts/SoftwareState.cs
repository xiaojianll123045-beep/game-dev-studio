using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// Stable save indices follow MarketModel, DistributionRules and StudioPortfolio (software only).
internal enum SoftwareMode { Free, Ads, Purchases, Buyout, Combined }
internal enum SoftwareDeal { Self, Guarantee, Joint, Sponsored }
internal enum SoftwareUpdate { None, Stability, Compatibility, Content }

internal sealed class SoftwareProject
{
    public string Name { get; set; } = "";
    public int Genre { get; set; }
    public int Platform { get; set; }
    public int Year { get; set; } = 2025;
    public bool Overseas { get; set; }
    public int Scope { get; set; }
    public int Features { get; set; }
    public int Ai { get; set; }
    public int[] Allocation { get; set; } = { 28, 28, 28, 16 };
    public int[] Leads { get; set; } = { 1, 1, 1 };
    public int[] Effort { get; set; } = { 2, 2, 2 };
    public int Focus { get; set; }
    public double Progress { get; set; }
    public double[] Metrics { get; set; } = new double[4];
    public double Defects { get; set; }
    public int CopyrightDue { get; set; }
    public int LicenseDue { get; set; }
    public SoftwareMode Mode { get; set; } = SoftwareMode.Buyout;
    public int Price { get; set; } = 36;
    public int Ads { get; set; } = 1;
    public int Purchases { get; set; } = 1;
    public int AdStrength { get; set; } = 1;
    public int PurchaseStrength { get; set; } = 1;
    public SoftwareDeal Deal { get; set; }
    public int Delay { get; set; }
    public int LaunchDay { get; set; }

    [JsonIgnore] public int Stage => Math.Min(2, (int)(Progress * 3 / 100 + 1e-9));
    [JsonIgnore] public int Bugs => (int)Math.Ceiling(Defects);
    [JsonIgnore] public double Quality => Metrics.Average();
    [JsonIgnore] public bool HasAds => Mode is SoftwareMode.Ads or SoftwareMode.Combined;
    [JsonIgnore] public bool HasPurchases => Mode is SoftwareMode.Purchases or SoftwareMode.Combined;
}

internal sealed class SoftwareRelease
{
    public SoftwareProject Plan { get; set; }
    public int Rating { get; set; }
    public int Bugs { get; set; }
    public long Audience { get; set; }
    public double Demand { get; set; }
    public long Users { get; set; }
    public long Orders { get; set; }
    public long Refunds { get; set; }
    public double Active { get; set; }
    public long Reviews { get; set; }
    public long Positive { get; set; }
    public double TrafficCarry { get; set; }
    public double RefundCarry { get; set; }
    public double ReviewCarry { get; set; }
    public double PositiveCarry { get; set; }
    public double AdCarry { get; set; }
    public double PurchaseCarry { get; set; }
    public long SalesIncome { get; set; }
    public long AdIncome { get; set; }
    public long PurchaseIncome { get; set; }
    public long Guarantee { get; set; }
    public long Paid { get; set; }
    public SoftwareUpdate Maintenance { get; set; }
    public int MaintenanceDue { get; set; }
    public SoftwareUpdate LastUpdate { get; set; }
    public int UpdatedDay { get; set; }
    public int Updates { get; set; }
    [JsonIgnore] public long Revenue => SalesIncome + AdIncome + PurchaseIncome + Guarantee;
    [JsonIgnore] public long Pending => Revenue - Paid;
}

internal sealed class SoftwareState
{
    [JsonRequired] public int Version { get; set; } = 1;
    // An unstarted plan belongs to this loaded session only.
    [JsonIgnore] public SoftwareProject Draft { get; set; }
    public SoftwareProject Current { get; set; }
    [JsonRequired] public List<SoftwareRelease> Library { get; set; } = new();

    internal static SoftwareState Parse(string json)
    {
        if (string.IsNullOrEmpty(json)) return new();
        var state = JsonSerializer.Deserialize<SoftwareState>(json);
        void Require(bool ok) { if (!ok) throw new JsonException("Invalid software studio save"); }
        void Project(SoftwareProject p)
        {
            Require(p != null && !string.IsNullOrWhiteSpace(p.Name) && p.Name.Length <= 64 &&
                p.Genre is >= 0 and < 4 && p.Year >= 2025 && p.Platform >= 0 && p.Platform < (p.Year >= 2026 ? 5 : 4) &&
                p.Scope is >= 0 and <= 2 && p.Features is >= 0 and <= 7 && p.Ai >= 0 && p.Ai <= (p.Year >= 2026 ? 100 : 0) &&
                p.Effort is {Length:3} && p.Effort.All(i => i is >= 1 and <= 3) &&
                p.Leads is {Length:3} && p.Leads.All(i => i >= 1) && p.Allocation is {Length:4} &&
                p.Allocation.All(i => i is >= 0 and <= 100) && p.Allocation.Sum() == 100 &&
                p.Focus is >= 0 and <= 2 && p.Progress is >= 0 and <= 100 && p.Metrics is {Length:4} &&
                p.Metrics.All(q => q is >= 0 and <= 100) && p.Defects is >= 0 and <= 100 && p.CopyrightDue >= -1 &&
                p.LicenseDue >= -1 && Enum.IsDefined(p.Mode) && p.Price is >= 1 and <= 1000000 &&
                p.Ads is >= 0 and <= 5 && p.Purchases is >= 0 and <= 5 && p.AdStrength is >= 0 and <= 2 &&
                p.PurchaseStrength is >= 0 and <= 2 && Enum.IsDefined(p.Deal) && p.Delay is >= 0 and <= 30 &&
                p.LaunchDay >= 0 && (p.LaunchDay == 0 || p.Progress == 100));
        }
        Require(state?.Version == 1 && state.Library != null);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (state.Current != null) { Project(state.Current); names.Add(state.Current.Name); }
        foreach (var r in state.Library)
        {
            Require(r != null);
            Project(r.Plan);
            Require(names.Add(r.Plan.Name) && r.Plan.LaunchDay > 0 && r.Rating is >= 0 and <= 100 && r.Bugs is >= 0 and <= 100 &&
                r.Audience is > 0 and <= 4_000_000_000 && r.Demand is >= 0 and <= 100000 && r.Users >= 0 && r.Users <= r.Audience &&
                r.Orders >= 0 && r.Orders <= r.Audience && r.Refunds >= 0 && r.Refunds <= r.Orders &&
                r.Active >= 0 && r.Active <= r.Users + 1 && r.Reviews >= 0 && r.Reviews <= r.Users && r.Positive >= 0 && r.Positive <= r.Reviews &&
                new[]{r.TrafficCarry,r.RefundCarry,r.ReviewCarry,r.PositiveCarry,r.AdCarry,r.PurchaseCarry}.All(x => x is >= 0 and < 1) &&
                new[]{r.SalesIncome,r.AdIncome,r.PurchaseIncome,r.Guarantee}.All(x => x is >= 0 and <= 4_000_000_000_000_000) &&
                r.Paid >= 0 && r.Paid <= r.Revenue && Enum.IsDefined(r.Maintenance) && Enum.IsDefined(r.LastUpdate) &&
                r.MaintenanceDue >= 0 && (r.MaintenanceDue == 0) == (r.Maintenance == SoftwareUpdate.None) && r.UpdatedDay >= 0 && r.Updates >= 0);
        }
        Require(state.Library.Count(x => x.MaintenanceDue != 0) <= 1);
        return state;
    }
}
