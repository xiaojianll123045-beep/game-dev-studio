using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

// Stable save indices follow MarketModel, DistributionRules and StudioPortfolio (software only).
internal enum SoftwareMode { Free = 0, Ads = 1, Purchases = 2, Buyout = 3, Combined = 4, Subscription = 5 }
internal enum SoftwareDeal { Self, Guarantee, Joint, Sponsored }
internal enum SoftwareUpdate { None, Stability, Compatibility, Content, AdaptSystem, FormatCompatibility, HardwareOptimization }

internal sealed class SoftwareProject
{
    internal const int MaxTitleLength = 64;
    internal static bool ValidTitle(string title) => !string.IsNullOrWhiteSpace(title) &&
        title.EnumerateRunes().Take(MaxTitleLength + 1).Count() <= MaxTitleLength;
    internal static string SequelTitle(string predecessor)
    {
        const string suffix = " 2";
        var stem = string.Concat(predecessor.EnumerateRunes().Take(MaxTitleLength - suffix.Length));
        return stem.TrimEnd() + suffix;
    }

    private string desktopId;
    public string DesktopId { get => desktopId ??= IndustryReplay.Id("software").ToString("N"); set => desktopId = value; }
    public string Name { get; set; } = "";
    public int Genre { get; set; }
    public SoftwareLinePlan ProductLine { get; set; }
    public int Platform { get; set; }
    public int Year { get; set; } = StudioCalendar.LegacyStartYear;
    public bool Overseas { get; set; }
    public bool F02Direct { get; set; }
    public bool F02AutoPublish { get; set; }
    public string SoftwareLaunchPartner { get; set; }
    public int? F02DigitalRoute { get; set; }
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
    public SoftwareCustomOrder F09CustomOrder { get; set; }
    public SoftwareHostingModel F09Hosting { get; set; }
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

internal sealed partial class SoftwareRelease
{
    public SoftwareProject Plan { get; set; }
    public SoftwareLineRelease ProductLine { get; set; }
    public int Rating { get; set; }
    public int Bugs { get; set; }
    public double BaseAudience { get; set; }
    public double DistributionCapacity { get; set; }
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
    public SoftwareSupportTier F09Support { get; set; }
    public bool F09AcceptEnterprise { get; set; } = true;
    public bool F09AcceptSites { get; set; } = true;
    public bool F09ServiceEnded { get; set; }
    public long? F09AppliedLifecycleMigrations { get; set; }
    public int F09PriceChangedMonth { get; set; } = -1;
    public int F09PreviousMonthlyPrice { get; set; }
    public SoftwareOperatingChange F09PendingOperatingChange { get; set; }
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
    [JsonIgnore] public long Revenue => ProductLine == null ? B05RevenueBeforeDeductions : Paid + Pending;
    [JsonIgnore] internal long B05RevenueBeforeDeductions => LegacyReceipts + Gross - RefundAmount - PlatformFees - PublisherFees + Guarantee + (ProductLine?.ContractReceipts ?? 0) + (ProductLine?.UpgradeReceipts ?? 0) + (ProductLine?.PreinstallContracts.Sum(c => c.LicenseReceipts + c.ConversionReceipts) ?? 0);
    [JsonIgnore] public long OperatingResult => Revenue - ServiceCosts - Plan.MaterialsPaid - (ProductLine?.LaunchCost ?? 0) - (ProductLine?.ComplianceCost ?? 0) -
        (ProductLine?.ShelfSpend ?? 0) - (ProductLine?.HostingSpend ?? 0);
    [JsonIgnore] public long Overdue => ServiceCosts - ServicePaid - Period.Service;
    [JsonIgnore] public long Pending => ProductLine == null ? Revenue - Paid : B05RegionalReceivable;
}

internal sealed class SoftwareState
{
    [JsonRequired] public int Version { get; set; } = 2;
    // An unstarted plan belongs to this loaded session only.
    [JsonIgnore] public SoftwareProject Draft { get; set; }
    public SoftwareProject Current { get; set; }
    public SoftwareRegionalMarketState RegionalMarket { get; set; } = new();
    public SoftwareCustomOrder F09LastDeliveredCustomOrder { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SoftwareExpenditureJournal TerminalExpenditure { get; set; }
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
            Require(p != null && p.ModuleLeads != null && SoftwareProject.ValidTitle(p.Name) &&
                p.Genre >= 0 && p.Genre < (p.ProductLine == null ? 4 : SoftwareProductLine.CategoryCount) && p.Year >= (calendar?.StartYear ?? StudioCalendar.NewStartYear) && p.Platform is >= 0 and < 5 &&
                p.Scope is >= 0 and <= 2 && p.Features is >= 0 and <= 7 && p.Ai is >= 0 and <= 100 &&
                p.Effort is {Length:3} && p.Effort.All(i => i is >= 1 and <= 3) &&
                p.Leads is {Length:3} && p.Leads.All(i => i >= 1) && p.Allocation is {Length:4} &&
                p.Allocation.All(i => i is >= 0 and <= 100) && p.Allocation.Sum() == 100 &&
                p.Focus is >= 0 and <= 2 && p.Progress is >= 0 and <= 100 && p.Metrics is {Length:4} &&
                p.Metrics.All(q => q is >= 0 and <= 100) && p.Defects is >= 0 and <= 100 &&
                FixF09SoftwareBusiness.ValidCustomOrder(p.F09CustomOrder) && Enum.IsDefined(p.F09Hosting) && Enum.IsDefined(p.Mode) && p.HasValidPrices && p.MaterialsPaid >= 0 &&
                p.Ads is >= 0 and <= 5 && p.Purchases is >= 0 and <= 5 && p.AdStrength is >= 0 and <= 2 &&
                p.PurchaseStrength is >= 0 and <= 2 && Enum.IsDefined(p.Deal) &&
                p.LaunchDay >= 0 && (p.LaunchDay == 0 || p.Progress == 100));
            if (p.ProductLine != null) Require(SoftwareProductLine.ValidatePlan(p, p.Year) == null);
        }
        Require(state?.Version is 1 or 2 && state.Library != null && state.RegionalMarket?.F09AwardedCustomTenders != null &&
            FixF09SoftwareBusiness.ValidCustomOrder(state.F09LastDeliveredCustomOrder));
        var outlets = state.RegionalMarket;
        bool ValidBid(SoftwareShelfBid bid) => bid != null && !string.IsNullOrWhiteSpace(bid.Owner) &&
            !string.IsNullOrWhiteSpace(bid.Title) && global::RegionalMarket.Regions.Contains(bid.Region) &&
            bid.Category >= 0 && bid.Category < SoftwareProductLine.CategoryCount &&
            bid.Quarter >= 3 && bid.Quarter % 3 == 0 && bid.Amount is > 0 and <= 1_000_000;
        Require(outlets.LastShelfClose >= -1 && outlets.HostedMonth >= -1 &&
            outlets.ShelfBids != null && outlets.ShelfBids.All(bid => ValidBid(bid) && bid.Quarter > outlets.LastShelfClose) &&
            outlets.ShelfAwards != null && outlets.ShelfAwards.All(award => award != null && ValidBid(award.Bid) &&
                award.Bid.Quarter <= outlets.LastShelfClose && !string.IsNullOrWhiteSpace(award.Dealer)) &&
            outlets.HostedUnits != null && outlets.HostedUnits.All(row => !string.IsNullOrWhiteSpace(row.Key) && ValidAmounts(row.Value)));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (state.Current != null) { Project(state.Current); names.Add(state.Current.Name); }
        foreach (var r in state.Library)
        {
            Require(r != null);
            Project(r.Plan);
            Require((r.Plan.ProductLine == null) == (r.ProductLine == null));
            // Unsigned launch promises never vest. Keep cash already received.
            if (r.Plan.Deal is SoftwareDeal.Sponsored or SoftwareDeal.Guarantee && r.ProductLine?.DistributionContract == null &&
                (r.ProductLine == null ? r.LastCloseMonth <= (calendar ?? default).MonthOf(r.Plan.LaunchDay) : r.ProductLine.Regions?.Count == 0))
            {
                r.Guarantee = 0;
                if (r.ProductLine == null && r.Period != null) r.Period.Receipts = r.Pending;
            }
            if (r.ProductLine is { } line)
            {
                Require(line.SupportedSystems != null && line.SupportedSystems.All(system => SoftwareProductLine.ValidDevelopmentTarget(r.Plan.ProductLine, system)) &&
                    line.SupportedSystems.Distinct().Count() == line.SupportedSystems.Count &&
                    (line.Work?.System == null || SoftwareProductLine.ValidDevelopmentTarget(r.Plan.ProductLine, line.Work.System)) &&
                    line.CompatibleFormats != null && line.Contracts != null && line.Contracts.All(contract => contract?.B05ServiceCredits >= 0) && line.Regions != null &&
                    (r.Maintenance != SoftwareUpdate.AdaptSystem || line.Work?.System is { MajorVersion: >= 0 } port &&
                        !string.IsNullOrWhiteSpace(port.SystemId) && !line.Supports(port.SystemId, port.MajorVersion)) &&
                    line.Regions.All(entry => global::RegionalMarket.Regions.Contains(entry.Key) && entry.Value != null &&
                        entry.Value.Active >= 0 && entry.Value.Subscribers >= 0 && entry.Value.Subscribers <= entry.Value.Active &&
                        entry.Value.Invoices != null && entry.Value.Invoices.All(invoice => invoice != null && invoice.Amount > 0 && invoice.DueMonth > entry.Value.LastMonth)) &&
                    line.MajorVersion > 0 && line.MinorVersion >= 0 && line.ContentUpdates >= 0 &&
                    line.DemandRetention is >= 0 and <= 1 && line.RetiredDay >= 0 &&
                    line.RetailOrders >= 0 && line.PirateOrders >= 0 && line.RetailGross >= 0 &&
                    line.ActiveRetailUsers >= 0 && double.IsFinite(line.ActiveRetailUsers) &&
                    line.LaunchMonth >= 0 && line.RemainingUpgradeSeats >= 0 && line.UnpaidBreachCharges >= 0);
                Require(line.PreinstallContracts != null && line.ImportFormats != null && line.PreinstallContracts.All(c =>
                    c?.Terms?.System != null && c.StartMonth >= 0 && c.EndMonth > c.StartMonth && c.Covered >= 0 &&
                    c.LastObservedShipments >= 0 && c.LastCovered >= 0 && c.PaidLicenses >= 0 && c.TrialConversions >= 0 &&
                    c.PendingTrials >= 0 && ValidAmounts(c.LicenseReceipts, c.ConversionReceipts) &&
                    c.ConversionCarry is >= 0 and < 1 && global::RegionalMarket.Regions.Contains(c.Terms.Region)));
                foreach (var account in line.Regions.Values)
                {
                    Require(account.UsersBySystem != null && account.UpgradeCarry is >= 0 and < 1 &&
                        account.UsersBySystem.All(entry => entry.Value is { Active: >= 0, AcquisitionMonthTotal: >= 0 } &&
                            double.IsFinite(entry.Value.Active) && double.IsFinite(entry.Value.AcquisitionMonthTotal)));
                    if (r.Plan.Mode == SoftwareMode.Buyout) FixF10SoftwareUpgrades.Licenses(account, line.MajorVersion);
                    Require(account.PaidLicenses == null || account.PaidLicenses.All(entry => entry.Key > 0 &&
                        entry.Key <= line.MajorVersion && entry.Value >= 0));
                }
            }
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
            r.B05RepairPreinstallPeriod();
            Require(names.Add(r.Plan.Name) && r.Plan.LaunchDay > 0 && r.Rating is >= 0 and <= 100 && r.Bugs is >= 0 and <= 100 &&
                r.BaseAudience is >= 0 and <= SoftwareMarket.MaxAudience && double.IsFinite(r.DistributionCapacity) && r.DistributionCapacity >= 0 &&
                r.Audience is >= 0 and <= SoftwareMarket.MaxAudience && r.Demand is >= 0 and <= 100000 && r.Users >= 0 && r.Users <= r.Audience &&
                r.Orders >= 0 && r.Orders <= r.Audience && r.Refunds >= 0 && r.Refunds <= r.Orders &&
                r.Active >= 0 && r.Active <= r.Users + 1 && r.Reviews >= 0 &&
                (r.ProductLine != null || r.Reviews <= r.Users) && r.Positive >= 0 && r.Positive <= r.Reviews &&
                new[]{r.TrafficCarry,r.RefundCarry,r.ReviewCarry,r.PositiveCarry,r.AdCarry,r.PurchaseCarry,r.LossCarry,r.PlatformCarry,r.PublisherCarry,r.ServiceCarry}.All(x => x is >= 0 and < 1) &&
                ValidAmounts(r.SalesIncome, r.AdIncome, r.PurchaseIncome, r.Guarantee, r.SubscriptionIncome, r.PlatformFees,
                    r.PublisherFees, r.RefundAmount, r.ServiceCosts, r.ServicePaid, r.LegacySales, r.LegacyAds, r.LegacyPurchases) &&
                r.RefundAmount <= r.SalesIncome && r.PlatformFees + r.PublisherFees <= r.Gross - r.RefundAmount &&
                r.LastTradeDay >= r.Plan.LaunchDay && (loadedDay == null || r.LastTradeDay <= loadedDay) &&
                FixF09SoftwareBusiness.ValidOperatingState(r) && r.B05ValidHostingDebt() && r.LastCloseMonth >= 0 && r.LastCloseMonth <= (calendar?.MonthOf(r.LastTradeDay) ?? Math.Max((r.LastTradeDay - 1) / 30, default(StudioCalendar).MonthOf(r.LastTradeDay))) &&
                r.Period != null && r.LastClose != null && ValidPeriod(r.Period) && ValidPeriod(r.LastClose) &&
                (r.ProductLine != null || r.Period.Receipts == r.Pending) && r.ServicePaid <= r.ServiceCosts && r.Period.Service <= r.ServiceCosts - r.ServicePaid && r.Competition is >= 0 and < 1 && r.SeasonalDemand is > 0 and <= 2 &&
                (r.Plan.Mode == SoftwareMode.Subscription && r.ProductLine == null ? r.RenewalBuckets is {Length:30} &&
                    r.RenewalBuckets.All(n => n >= 0 && n <= r.Users) && r.RenewalBuckets.Sum() == r.Active : r.RenewalBuckets == null) &&
                r.Paid >= 0 && r.Paid <= r.B05RevenueBeforeDeductions && Enum.IsDefined(r.Maintenance) && Enum.IsDefined(r.LastUpdate) &&
                r.F06AutoRepairThreshold >= 0 && r.F06MaintenancePriority is >= 0 and <= 2 && (r.F06MaintenancePersonDays == null ||
                double.IsFinite(r.F06MaintenancePersonDays.Value) && r.F06MaintenancePersonDays >= 0 && r.MaintenanceDue > 0) &&
                r.MaintenanceDue >= 0 && (r.MaintenanceDue == 0) == (r.Maintenance == SoftwareUpdate.None) && r.UpdatedDay >= 0 && r.Updates >= 0);
        }
        state.Version = 2;
        return state;
    }
}
