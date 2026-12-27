using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal enum SoftwareContractPricing { Seats, Sites }
internal enum SoftwareSupportTier { Standard, Business, Critical }
internal enum SoftwareHostingModel { Automatic, OnPremises, Managed }

internal sealed record SoftwareBuyerRules(int Years, decimal Discount, decimal Penalty, SoftwareSupportTier MinimumSupport,
    double SiteShare, int SeatsPerSite, decimal AnnualBudget, bool Compliance, int FeatureBreadth, int PriceBand);
internal sealed record SoftwareBuyerExtension(int Year, string Id);
internal sealed record SoftwareSupportRules(double Target, double Resilience, double SupportCost);
internal sealed partial record SoftwareBusinessRules(Dictionary<MarketBuyer, SoftwareBuyerRules> Buyers,
    Dictionary<string, decimal> RegionBudget, SoftwareBuyerExtension[] Extensions, double ExtensionShare,
    int EnterpriseReplacementMonths, int HostingStartYear, double[] HostingByCategory, double HostedBackupWeight, double ManagedHostingFloor,
    double HostedUserDay, double EnterpriseSupportSeatMonth, double EnterpriseDeploymentSeat, SoftwareSupportRules[] SupportTiers,
    double IncidentFloor, double DefectDowntime, double LoadDowntime, double LoadReferenceUsers, double SlaImpact,
    double PriceChurn, double TechnologyChurn, decimal SiteDiscount, int CustomMonths, long[] CustomBaseFees,
    decimal[] CustomStageShares, decimal[] CustomDeliveryCosts, int CustomMinimumQuality, int CustomMaximumBugs, decimal CustomPenalty);

internal sealed record SoftwareProcurementRequest(MarketBuyer Buyer, string Region, SoftwareSystemSupport System,
    SoftwareContractPricing Pricing, int Years, int SeatsPerSite, decimal AnnualBudget, decimal Discount,
    decimal PenaltyRate, string ExtensionLanguage, string RequiredFormat, bool RequiresCompliance, SoftwareSupportTier MinimumSupport);
internal sealed record SoftwareOperatingTerms(int MonthlyPrice, SoftwareSupportTier Support, bool AcceptEnterprise, bool AcceptSites);
internal sealed record SoftwareOperatingChange(SoftwareOperatingTerms Terms, int EffectiveMonth);
internal sealed record SoftwareServiceForecast(double SupportCost, double HostingCost, double DeploymentCost,
    double TargetAvailability, double ActualAvailability, double SlaLoss)
{
    internal double Total => SupportCost + HostingCost + DeploymentCost;
}

internal static partial class FixF09SoftwareBusiness
{
    private static readonly Lazy<SoftwareBusinessRules> Configuration = new(() =>
        JsonSerializer.Deserialize<SoftwareBusinessRules>(Godot.FileAccess.GetFileAsString("res://data/fix_f09_software_business.json"))
        ?? throw new JsonException("Missing software business rules."));
    internal static SoftwareBusinessRules Rules => Configuration.Value;
    internal static bool IsOrganization(MarketBuyer buyer) => buyer is MarketBuyer.SmallBusiness or MarketBuyer.LargeBusiness or MarketBuyer.Institution;

    private static decimal RegionBudgetFactor(string region) => Rules.RegionBudget.TryGetValue(region, out var factor)
        ? factor : Rules.RegionBudget[EconomicRegionCatalog.LegacyId(region) ?? region];

    internal static SoftwareProcurementRequest Request(SoftwareMarketSegment segment, int year, int month, string format)
    {
        var buyer = Rules.Buyers[segment.Buyer];
        int region = Array.IndexOf(RegionalMarket.Regions.ToArray(), segment.Region);
        // Rotate cohorts independently of the participating vendors and of the runtime hash seed.
        int rotation = (int)(((long)month * 17 + region * 23 + (int)segment.Category * 11 +
            segment.System.MajorVersion * 7L + segment.FeatureBreadth * 13 + segment.PriceBand * 19) % 100);
        bool site = rotation < buyer.SiteShare * 100;
        bool integration = segment.Category is SoftwareCategory.Office or SoftwareCategory.BusinessManagement or SoftwareCategory.DeveloperTools;
        string extension = integration && (rotation + 41) % 100 < Rules.ExtensionShare * 100
            ? Rules.Extensions.LastOrDefault(language => language.Year <= year)?.Id : null;
        return new(segment.Buyer, segment.Region, segment.System, site ? SoftwareContractPricing.Sites : SoftwareContractPricing.Seats,
            buyer.Years, buyer.SeatsPerSite, buyer.AnnualBudget * RegionBudgetFactor(segment.Region), buyer.Discount,
            buyer.Penalty, extension, format, buyer.Compliance || segment.Category == SoftwareCategory.BusinessManagement, buyer.MinimumSupport);
    }

    internal static decimal ContractValue(SoftwareBatchTerms terms) =>
        (terms.Pricing == SoftwareContractPricing.Sites ? terms.Sites : terms.Seats) * terms.ListUnitPrice * (1 - terms.Discount);

    internal static bool PaidEnterpriseProduct(SoftwareProject plan) => TermSeatPrice(plan, 1) > 0;

    private static decimal TermSeatPrice(SoftwareProject plan, int years) => plan.Mode switch
    {
        SoftwareMode.Buyout => plan.Price,
        SoftwareMode.Subscription => plan.MonthlyPrice * 12m * years,
        _ => 0
    };

    internal static bool CanBid(SoftwareRelease release, SoftwareProcurementRequest request, RegionalPriceTier priceTier) =>
        B05CanBid(release, request, priceTier, 0);

    internal static bool B05CanBid(SoftwareRelease release, SoftwareProcurementRequest request, RegionalPriceTier priceTier, int month)
    {
        if (release.ProductLine == null || release.F09ServiceEnded || !release.F09AcceptEnterprise ||
            (request.Pricing == SoftwareContractPricing.Sites && !release.F09AcceptSites)) return false;
        decimal bid = Bid(release, request, priceTier);
        return bid > 0 && bid <= request.AnnualBudget && SoftwareBatchContracts.Qualifies(release,
            new("bid", request.Region, 1, request.Years, 1, 0, request.System, request.ExtensionLanguage,
                request.RequiresCompliance, 0, Buyer: request.Buyer, MinimumSupport: request.MinimumSupport), request.RequiredFormat, month: month);
    }

    internal static decimal Bid(SoftwareRelease release, SoftwareProcurementRequest request, RegionalPriceTier tier) =>
        (decimal)RegionalMarket.RegionalPrice((double)TermSeatPrice(release.Plan, request.Years), tier) *
        (1 - request.Discount) * (request.Pricing == SoftwareContractPricing.Sites ? 1 - Rules.SiteDiscount : 1) / request.Years;

    internal static SoftwareBatchTerms Terms(SoftwareRelease release, SoftwareProcurementRequest request, RegionalPriceTier tier,
        string id, long seats)
    {
        bool site = request.Pricing == SoftwareContractPricing.Sites;
        // Each site has an agreed seat band, and invoices depend on the number of deployments.
        // Use a smaller first site for a small tender so a partial buyer cohort can still procure.
        int siteSeats = site ? (int)Math.Min(seats, request.SeatsPerSite) : 0;
        long sites = site ? 1 + (seats - 1) / siteSeats : 0;
        decimal unitPrice = (decimal)RegionalMarket.RegionalPrice((double)TermSeatPrice(release.Plan, request.Years), tier);
        if (site) unitPrice *= siteSeats * (1 - Rules.SiteDiscount);
        var terms = new SoftwareBatchTerms(id, request.Region, seats, request.Years, unitPrice, request.Discount,
            request.System, request.ExtensionLanguage, request.RequiresCompliance, 0, request.Pricing, sites,
            siteSeats, request.Buyer, request.RequiredFormat, request.MinimumSupport);
        return terms with { BreachCharge = (long)Math.Min(long.MaxValue, decimal.Floor(ContractValue(terms) * request.PenaltyRate)) };
    }

    internal static double UncoveredSeats(double installed, double buyerShare, MarketBuyer buyer, string region,
        SoftwareSystemSupport system, IEnumerable<SoftwareBatchContract> contracts, int month, MarketDeviceForm? form = null, double legacyShare = 1)
    {
        double covered = contracts.Where(c => c.Status == SoftwareContractStatus.Active && c.EndMonth > month &&
            c.Terms.Region == region && c.Terms.RequiredSystem == system &&
            (form == null || c.Terms.Form == null || c.Terms.Form == form))
            .Sum(c => (form != null && c.Terms.Form == null ? legacyShare : 1) *
                (c.Terms.Buyer == null ? c.Terms.Seats * buyerShare : c.Terms.Buyer == buyer ? c.Terms.Seats : 0));
        return Math.Max(0, installed * buyerShare - covered);
    }

    internal static double HostingWeight(SoftwareProject plan)
    {
        return HostingWeight(plan, plan.F09Hosting);
    }

    internal static double HostingWeight(SoftwareProject plan, SoftwareHostingModel model)
    {
        if (plan.Year < Rules.HostingStartYear || model == SoftwareHostingModel.OnPremises) return 0;
        bool backup = (plan.Features & 2) != 0;
        double category = Rules.HostingByCategory[plan.Genre];
        if (model == SoftwareHostingModel.Managed)
            return Math.Max(category, Rules.ManagedHostingFloor) * (backup ? 1 + Rules.HostedBackupWeight : 1);
        if (plan.ProductLine != null && plan.Genre == (int)SoftwareCategory.Communications) return category;
        return plan.Mode == SoftwareMode.Subscription && backup ? category * (1 + Rules.HostedBackupWeight) : 0;
    }

    internal static double LifecycleBandwidth(SoftwareProject plan) => HostingWeight(plan) * (plan.Platform == 2 ? 140 : 40);

    internal static SoftwareServiceForecast Service(SoftwareRelease release, SoftwareSupportTier tier, double userDays,
        long entrants, double enterpriseSeats, double deployedSeats, int days, bool? retired = null, SoftwareHostingModel? hostingModel = null)
    {
        var rules = Rules;
        var support = rules.SupportTiers[(int)tier];
        double hosting = HostingWeight(release.Plan, hostingModel ?? release.Plan.F09Hosting);
        double defects = release.Bugs * rules.DefectDowntime;
        double load = Math.Log(1 + (userDays / Math.Max(1, days) + enterpriseSeats) / rules.LoadReferenceUsers);
        bool maintenanceStopped = retired ?? (release.ProductLine?.Retired == true);
        double incident = (rules.IncidentFloor + defects + load * rules.LoadDowntime) /
            (maintenanceStopped ? 1 : support.Resilience);
        double capacity = hosting > 0 ? release.B05HostingCapacity : 1;
        double availability = hosting > 0 ? capacity * (1 - Math.Clamp(incident * hosting, 0, 1)) : 1;
        return new((SoftwareMarket.ServiceCost(release.Plan, userDays, entrants) +
            enterpriseSeats * rules.EnterpriseSupportSeatMonth) * support.SupportCost,
            (userDays + enterpriseSeats * days) * hosting * capacity * rules.HostedUserDay * support.SupportCost,
            deployedSeats * rules.EnterpriseDeploymentSeat, support.Target, availability,
            hosting > 0 ? Math.Max(0, support.Target - availability) * rules.SlaImpact : 0);
    }

    internal static double TechnologyGap(SoftwareRelease release, IEnumerable<SoftwareMarketProduct> products, string region)
    {
        double quality = TechnicalQuality(release);
        double competing = products.Where(p => p.Release != release && p.CanSell && p.VendorSurvival > 0 &&
            !p.Release.F09ServiceEnded && !p.Release.ProductLine.Retired && p.Release.Plan.Genre == release.Plan.Genre &&
            (p.OpenRegions == null || p.OpenRegions.Contains(region)) &&
            p.Release.ProductLine.SupportedSystems.Any(release.ProductLine.SupportedSystems.Contains))
            .Select(p => TechnicalQuality(p.Release)).DefaultIfEmpty(quality).Max();
        return Math.Max(0, competing - quality) / 100;
    }

    private static double TechnicalQuality(SoftwareRelease release) =>
        Math.Clamp((release.Plan.Metrics[0] + release.Plan.Metrics[1]) / 2 - release.Bugs, 0, 100);

    internal static double CancelRate(SoftwareRelease release, double approval, double hike, double slaLoss, double techGap,
        bool retired, double retiredRetention)
    {
        double ordinary = SoftwareMarket.SubscriptionCancelRate(release, approval);
        double baseline = retired ? Math.Max(ordinary, 1 - retiredRetention) : ordinary;
        return Math.Clamp(baseline + Rules.PriceChurn * Math.Max(0, hike) + Math.Max(0, slaLoss) +
            Rules.TechnologyChurn * Math.Max(0, techGap), 0, 1);
    }

    internal static bool ValidOperatingState(SoftwareRelease release) => Enum.IsDefined(release.F09Support) &&
        release.F09PriceChangedMonth >= -1 && ProductPricing.Valid((double)release.F09PreviousMonthlyPrice) &&
        release.F09AppliedLifecycleMigrations is null or >= 0 &&
        (release.F09PendingOperatingChange == null || release.F09PendingOperatingChange is { EffectiveMonth: >= 0, Terms: { } terms } &&
            Enum.IsDefined(terms.Support) && ProductPricing.Valid((double)terms.MonthlyPrice));

    internal static void ApplyOperatingChange(SoftwareRelease release, int month)
    {
        if (release.F09PendingOperatingChange is not { } pending || pending.EffectiveMonth > month) return;
        release.F09PreviousMonthlyPrice = release.Plan.MonthlyPrice;
        release.F09PriceChangedMonth = pending.EffectiveMonth;
        release.Plan.MonthlyPrice = pending.Terms.MonthlyPrice;
        release.F09Support = pending.Terms.Support;
        release.F09AcceptEnterprise = pending.Terms.AcceptEnterprise;
        release.F09AcceptSites = pending.Terms.AcceptSites;
        release.F09PendingOperatingChange = null;
    }

    internal static long ExportRegionalAccounts(SoftwareRelease release, long request, bool recordLoss = true)
    {
        var line = release.ProductLine;
        long left = Math.Max(0, request), removed = 0;
        // Keep all region ledgers consistent and migrate proportionally to their opening populations.
        long population = line.Regions.Values.Sum(a => a.Active);
        left = Math.Min(left, population);
        foreach (var region in line.Regions.Values) region.InitializeSystems(release);
        foreach (var account in line.Regions.OrderBy(row => row.Key, StringComparer.Ordinal).SelectMany(row => row.Value.Systems).Select(row => row.Account))
        {
            long active = account.Active;
            if (active <= 0) continue;
            long count = population == active ? left : (long)decimal.Floor(left * (decimal)active / population);
            B04SoftwareAudience.B04Remove(account, count);
            population -= active;
            left -= count;
            removed += count;
        }
        foreach (var region in line.Regions.Values) region.SumBalances();
        release.Active = line.ActiveRetailUsers = line.Regions.Values.Sum(a => (double)a.Active);
        if (recordLoss) release.Period.Lost += removed;
        return removed;
    }
}
