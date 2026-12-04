using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// Stable save indices follow MarketModel, DistributionRules and StudioPortfolio (software only).
internal enum SoftwareMode { Free = 0, Ads = 1, Purchases = 2, Buyout = 3, Combined = 4, Subscription = 5 }
internal enum SoftwareDeal { Self, Guarantee, Joint, Sponsored }
internal enum SoftwareUpdate { None, Stability, Compatibility, Content }

internal sealed class SoftwareProject
{
    public string DesktopId { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public int Genre { get; set; }
    public int Platform { get; set; }
    public int Year { get; set; } = 2025;
    public bool Overseas { get; set; }
    public int Scope { get; set; }
    public int Features { get; set; }
    public int Ai { get; set; }
    public int[] Allocation { get; set; } = { 28, 28, 28, 16 };
    public ProjectLeads ModuleLeads { get; set; } = new();
    public int[] Leads { get; set; } = { 1, 1, 1 };
    public int[] Effort { get; set; } = { 2, 2, 2 };
    public int Focus { get; set; }
    public double Progress { get; set; }
    public double[] Metrics { get; set; } = new double[4];
    public double Defects { get; set; }
    public SoftwareMode Mode { get; set; } = SoftwareMode.Buyout;
    public int Price { get; set; } = 36;
    public int MonthlyPrice { get; set; } = 18;
    public int MaterialsPaid { get; set; }
    internal bool HasValidPrices => ProductPricing.Valid(Price) && ProductPricing.Valid(MonthlyPrice);
    internal SoftwareProject LaunchPreview(int day)
    {
        var copy = (SoftwareProject)MemberwiseClone();
        copy.LaunchDay = day;
        return copy;
    }
    public int Ads { get; set; } = 1;
    public int Purchases { get; set; } = 1;
    public int AdStrength { get; set; } = 1;
    public int PurchaseStrength { get; set; } = 1;
    public SoftwareDeal Deal { get; set; }
    public int LaunchDay { get; set; }

    [JsonIgnore] public int Stage => Math.Min(2, (int)(Progress * 3 / 100 + 1e-9));
    [JsonIgnore] public int Bugs => (int)Math.Ceiling(Defects);
    [JsonIgnore] public double Quality => Metrics.Average();
    [JsonIgnore] public bool HasAds => Mode is SoftwareMode.Ads or SoftwareMode.Combined;
    [JsonIgnore] public bool HasPurchases => Mode is SoftwareMode.Purchases or SoftwareMode.Combined;
}

internal sealed class SoftwarePeriod
{
    public long NewUsers { get; set; }
    public long Lost { get; set; }
    public long Renewals { get; set; }
    public long Service { get; set; }
    public long Receipts { get; set; }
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
    public int LastTradeDay { get; set; }
    public int LastCloseMonth { get; set; }
    public SoftwarePeriod Period { get; set; } = new();
    public SoftwarePeriod LastClose { get; set; } = new();
    public long[] RenewalBuckets { get; set; }
    public double LossCarry { get; set; }
    public double PlatformCarry { get; set; }
    public double PublisherCarry { get; set; }
    public double ServiceCarry { get; set; }
    public double Competition { get; set; }
    public double SeasonalDemand { get; set; } = 1;
    public long SubscriptionIncome { get; set; }
    public long RefundAmount { get; set; }
    public long PlatformFees { get; set; }
    public long PublisherFees { get; set; }
    public long ServiceCosts { get; set; }
    public long ServicePaid { get; set; }
    // V1 stored only net receipts. Keep them separate from new gross sales and fees.
    public long LegacySales { get; set; }
    public long LegacyAds { get; set; }
    public long LegacyPurchases { get; set; }
    [JsonIgnore] public long LegacyReceipts => LegacySales + LegacyAds + LegacyPurchases;
    [JsonIgnore] public long Gross => SalesIncome + AdIncome + PurchaseIncome + SubscriptionIncome;
    [JsonIgnore] public long Revenue => LegacyReceipts + Gross - RefundAmount - PlatformFees - PublisherFees + Guarantee;
    [JsonIgnore] public long OperatingResult => Revenue - ServiceCosts - Plan.MaterialsPaid;
    [JsonIgnore] public long Overdue => ServiceCosts - ServicePaid - Period.Service;
    [JsonIgnore] public long Pending => Revenue - Paid;
}

internal sealed class SoftwareState
{
    [JsonRequired] public int Version { get; set; } = 2;
    // An unstarted plan belongs to this loaded session only.
    [JsonIgnore] public SoftwareProject Draft { get; set; }
    public SoftwareProject Current { get; set; }
    [JsonRequired] public List<SoftwareRelease> Library { get; set; } = new();

    private static bool ValidAmounts(params long[] amounts) => amounts.All(n => n is >= 0 and <= 4_000_000_000_000_000);
    private static bool ValidPeriod(SoftwarePeriod p) => p.NewUsers >= 0 && p.Lost >= 0 && p.Renewals >= 0 && p.Service >= 0 && p.Receipts >= 0;

    internal static SoftwareState Parse(string json, int? loadedDay = null, StudioCalendar? calendar = null)
    {
        if (string.IsNullOrEmpty(json)) return new();
        var state = JsonSerializer.Deserialize<SoftwareState>(json);
        void Require(bool ok) { if (!ok) throw new JsonException("Invalid software studio save"); }
        void Project(SoftwareProject p)
        {
            Require(p != null && p.ModuleLeads != null && !string.IsNullOrWhiteSpace(p.Name) && p.Name.Length <= 64 &&
                p.Genre is >= 0 and < 4 && p.Year >= 2025 && p.Platform >= 0 && p.Platform < (p.Year >= 2026 ? 5 : 4) &&
                p.Scope is >= 0 and <= 2 && p.Features is >= 0 and <= 7 && p.Ai >= 0 && p.Ai <= (p.Year >= 2026 ? 100 : 0) &&
                p.Effort is {Length:3} && p.Effort.All(i => i is >= 1 and <= 3) &&
                p.Leads is {Length:3} && p.Leads.All(i => i >= 1) && p.Allocation is {Length:4} &&
                p.Allocation.All(i => i is >= 0 and <= 100) && p.Allocation.Sum() == 100 &&
                p.Focus is >= 0 and <= 2 && p.Progress is >= 0 and <= 100 && p.Metrics is {Length:4} &&
                p.Metrics.All(q => q is >= 0 and <= 100) && p.Defects is >= 0 and <= 100 &&
                Enum.IsDefined(p.Mode) && p.HasValidPrices && p.MaterialsPaid >= 0 &&
                p.Ads is >= 0 and <= 5 && p.Purchases is >= 0 and <= 5 && p.AdStrength is >= 0 and <= 2 &&
                p.PurchaseStrength is >= 0 and <= 2 && Enum.IsDefined(p.Deal) &&
                p.LaunchDay >= 0 && (p.LaunchDay == 0 || p.Progress == 100));
        }
        Require(state?.Version is 1 or 2 && state.Library != null);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (state.Current != null) { Project(state.Current); names.Add(state.Current.Name); }
        foreach (var r in state.Library)
        {
            Require(r != null);
            Project(r.Plan);
            if (state.Version == 1)
            {
                Require(r.Plan.Mode != SoftwareMode.Subscription && ValidAmounts(r.SalesIncome, r.AdIncome, r.PurchaseIncome) &&
                    r.AdCarry is >= 0 and < 1 && r.PurchaseCarry is >= 0 and < 1);
                (r.LegacySales, r.LegacyAds, r.LegacyPurchases) = (r.SalesIncome, r.AdIncome, r.PurchaseIncome);
                // V1 purchase carry measured fractions of a yuan, not fractions of an order.
                r.AdCarry = r.PurchaseCarry = 0;
                r.SalesIncome = r.AdIncome = r.PurchaseIncome = 0;
                r.LastTradeDay = loadedDay ?? r.Plan.LaunchDay;
                r.Active = Math.Floor(r.Active);
                r.Period = new SoftwarePeriod { Receipts = r.Pending };
            }
            Require(names.Add(r.Plan.Name) && r.Plan.LaunchDay > 0 && r.Rating is >= 0 and <= 100 && r.Bugs is >= 0 and <= 100 &&
                r.Audience is >= 0 and <= SoftwareMarket.MaxAudience && r.Demand is >= 0 and <= 100000 && r.Users >= 0 && r.Users <= r.Audience &&
                r.Orders >= 0 && r.Orders <= r.Audience && r.Refunds >= 0 && r.Refunds <= r.Orders &&
                r.Active >= 0 && r.Active <= r.Users + 1 && r.Reviews >= 0 && r.Reviews <= r.Users && r.Positive >= 0 && r.Positive <= r.Reviews &&
                new[]{r.TrafficCarry,r.RefundCarry,r.ReviewCarry,r.PositiveCarry,r.AdCarry,r.PurchaseCarry,r.LossCarry,r.PlatformCarry,r.PublisherCarry,r.ServiceCarry}.All(x => x is >= 0 and < 1) &&
                ValidAmounts(r.SalesIncome, r.AdIncome, r.PurchaseIncome, r.Guarantee, r.SubscriptionIncome, r.PlatformFees,
                    r.PublisherFees, r.RefundAmount, r.ServiceCosts, r.ServicePaid, r.LegacySales, r.LegacyAds, r.LegacyPurchases) &&
                r.RefundAmount <= r.SalesIncome && r.PlatformFees + r.PublisherFees <= r.Gross - r.RefundAmount &&
                r.LastTradeDay >= r.Plan.LaunchDay && (loadedDay == null || r.LastTradeDay <= loadedDay) &&
                r.LastCloseMonth >= 0 && r.LastCloseMonth <= (calendar?.MonthOf(r.LastTradeDay) ?? Math.Max((r.LastTradeDay - 1) / 30, default(StudioCalendar).MonthOf(r.LastTradeDay))) &&
                r.Period != null && r.LastClose != null && ValidPeriod(r.Period) && ValidPeriod(r.LastClose) &&
                r.Period.Receipts == r.Pending && r.ServicePaid <= r.ServiceCosts && r.Period.Service <= r.ServiceCosts - r.ServicePaid && r.Competition is >= 0 and < 1 && r.SeasonalDemand is > 0 and <= 2 &&
                (r.Plan.Mode == SoftwareMode.Subscription ? r.RenewalBuckets is {Length:30} &&
                    r.RenewalBuckets.All(n => n >= 0 && n <= r.Users) && r.RenewalBuckets.Sum() == r.Active : r.RenewalBuckets == null) &&
                r.Paid >= 0 && r.Paid <= r.Revenue && Enum.IsDefined(r.Maintenance) && Enum.IsDefined(r.LastUpdate) &&
                r.MaintenanceDue >= 0 && (r.MaintenanceDue == 0) == (r.Maintenance == SoftwareUpdate.None) && r.UpdatedDay >= 0 && r.Updates >= 0);
        }
        Require(state.Library.Count(x => x.MaintenanceDue != 0) <= 1);
        state.Version = 2;
        return state;
    }
}
