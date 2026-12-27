using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record SoftwareMarketProduct(SoftwareRelease Release, double FairPrice, double Catalog,
    double PlayerRating, double PeerRating, double VendorSurvival, double Support, double AdBudget, int AdMonths,
    double AdMatch, RegionalPriceTier PriceTier, bool CanSell = true, bool HasImporter = false,
    IReadOnlySet<string> OpenRegions = null,
    Func<SoftwareSystemSupport, string, MarketDeviceForm?, IReadOnlyList<SoftwareChannel>> Channels = null,
    SoftwareDealTerms Deal = null, int FirstSalesDay = 0, int LastSalesDay = 0)
{
    internal Func<SoftwareSystemSupport, string, bool> B06HardwareCompatibility { get; init; }
    internal Func<SoftwareSystemSupport, string, double, double, OsRuntimeResult> B06Runtime { get; init; }
}
internal sealed record SoftwareMarketSegment(string Region, SoftwareCategory Category, MarketBuyer Buyer,
    SoftwareSystemSupport System, int FeatureBreadth, int PriceBand, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MarketDeviceForm? Form = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public FixF10DeviceSpecs Device { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string PreviousProduct { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public B04ToolLanguage B04ClientLanguage { get; init; }
}
internal sealed record SoftwareRegionalDemand(SoftwareMarketSegment Segment, double InstalledDevices, double NewDevices,
    double AdoptionRate, double ReplacementDemand, double OrganizationDemand, double MainHardwarePerformance,
    int MonthsSinceSystemSupportEnded = 0, string PreviousProductId = null, int MonthsUsed = 0)
{
    public string PreviousFormat { get; init; }
    internal bool UsesObservedAdoption { get; init; }
}
internal sealed record SoftwareDemandSources(double Installed, double NewDevices, double Replacement, double Organization);
internal sealed record SoftwareFormatStandard(int Category, string ProductId, string FormatId, double Share);
internal sealed record SoftwareRegionalSalesPolicy(int RetiredRatingCap, double RetiredDemandRetention, double HardwareRatingPenalty);
internal sealed record SoftwareRetailReceipt(SoftwareRelease Release, string Region, RegionalMarketOrder Order,
    IReadOnlyList<SoftwareChannel> Channels = null, MarketDeviceForm? Form = null)
{
    public SoftwareSystemSupport System { get; init; }
    public string B04PreviousProduct { get; init; }
}
internal sealed record SoftwareOrganizationInterest(SoftwareRelease Release, SoftwareMarketSegment Segment, double Seats,
    SoftwareProcurementRequest Request = null, RegionalPriceTier PriceTier = RegionalPriceTier.Parity);
internal sealed record SoftwareMarketMonth(IReadOnlyList<SoftwareRetailReceipt> Retail, IReadOnlyList<SoftwareFormatStandard> Standards,
    IReadOnlyList<SoftwareOrganizationInterest> Organizations = null);

internal sealed class SoftwareRegionalMarketState
{
    // Persist with the software library. Each key gets one observation per month.
    public List<SoftwareShelfBid> ShelfBids { get; set; } = new();
    public List<SoftwareShelfAward> ShelfAwards { get; set; } = new();
    public int LastShelfClose { get; set; } = -1;
    public Dictionary<string, long> HostedUnits { get; set; } = new(StringComparer.Ordinal);
    public int HostedMonth { get; set; } = -1;

    public int LastSettledMonth { get; set; } = -1;
    public Dictionary<string, RegionalMarketWaitState> Waiting { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<int, double> CategoryRatings { get; set; } = new();
    public Dictionary<string, int> F09AwardedCustomTenders { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<int, Dictionary<string, double>> FormatFootprints { get; set; } = new();
    public List<SoftwareFormatStandard> Standards { get; set; } = new();
}

internal static class SoftwareRegionalSales
{
    internal static SoftwareDemandSources Demand(SoftwareRegionalDemand input, int year, int monthOfYear)
    {
        var segment = input.Segment;
        bool network = segment.Category == SoftwareCategory.Communications;
        double adoption = Math.Clamp(input.AdoptionRate, 0, 1);
        // Numeric §5.1: network software ceiling is 30% of connected devices.
        if (network) adoption = Math.Min(.30, adoption);
        var pool = network ? RegionalMarketPool.NetworkSoftware : RegionalMarketPool.ComputerSoftware;
        double installed = input.InstalledDevices * adoption;
        if (!input.UsesObservedAdoption)
            installed = RegionalMarket.PoolSize(pool, segment.Region, year, monthOfYear, installed);
        // Numeric §5.9: demand on an OS after support ends falls 10% a month.
        double retention = Math.Pow(.90, Math.Max(0, input.MonthsSinceSystemSupportEnded));
        if (!input.UsesObservedAdoption && RegionalMarket.PoolSize(pool, segment.Region, year, monthOfYear, 1) == 0) return new(0, 0, 0,
            SoftwareProductLine.InstitutionalCategory(segment.Category) ? input.OrganizationDemand * retention : 0);
        return new(installed * retention, input.NewDevices * retention,
            input.ReplacementDemand * retention, input.OrganizationDemand * retention);
    }

    internal static SoftwareMarketMonth Close(SoftwareRegionalMarketState state, int year, int monthOfYear, int serialMonth,
        IEnumerable<SoftwareRegionalDemand> demand, IEnumerable<SoftwareMarketProduct> products, SoftwareRegionalSalesPolicy policy, Func<SoftwareRelease, SoftwareSystemSupport, bool> canRun = null)
    {
        return B04Close(state, year, monthOfYear, serialMonth, demand, products, policy, canRun, updateStandards: true);
    }

    internal static SoftwareMarketMonth B04Close(SoftwareRegionalMarketState state, int year, int monthOfYear, int serialMonth,
        IEnumerable<SoftwareRegionalDemand> demand, IEnumerable<SoftwareMarketProduct> products, SoftwareRegionalSalesPolicy policy,
        Func<SoftwareRelease, SoftwareSystemSupport, bool> canRun, bool updateStandards,
        Func<string, SoftwareRelease, bool> householdManaged = null)
    {
        if (serialMonth <= state.LastSettledMonth) return new(Array.Empty<SoftwareRetailReceipt>(), state.Standards, Array.Empty<SoftwareOrganizationInterest>());
        var waiting = new Dictionary<string, RegionalMarketWaitState>(state.Waiting, StringComparer.Ordinal);
        var segments = demand.ToArray();
        if (segments.Select(x => x.Segment).Distinct().Count() != segments.Length)
            throw new ArgumentException("Duplicate software market segment", nameof(demand));
        var candidates = products.Where(x => x.Release.ProductLine != null).OrderBy(x => x.Release.Plan.DesktopId, StringComparer.Ordinal).ToArray();
        if (candidates.Select(x => x.Release.Plan.DesktopId).Distinct(StringComparer.Ordinal).Count() != candidates.Length)
            throw new ArgumentException("Duplicate software market product", nameof(products));
        var receipts = new List<SoftwareRetailReceipt>();
        var organizations = new List<SoftwareOrganizationInterest>();
        foreach (var input in segments)
        {
            var key = input.Segment;
            var totals = Demand(input, year, monthOfYear);
            bool organization = FixF09SoftwareBusiness.IsOrganization(key.Buyer);
            var standard = state.Standards.FirstOrDefault(s => s.Category == (int)key.Category)?.FormatId;
            var request = organization ? FixF09SoftwareBusiness.Request(key, year, serialMonth, standard) : null;
            var available = candidates.Where(p => (organization || householdManaged?.Invoke(key.Region, p.Release) != true) &&
                Eligible(p, key, canRun) && (!organization ||
                p.VendorSurvival > 0 &&
                (key.Category != SoftwareCategory.BusinessManagement || FixF08SoftwareTerms.Compliant(p.Release.Plan.ProductLine, key.Region, serialMonth)) &&
                FixF09SoftwareBusiness.B05CanBid(p.Release, request, p.PriceTier, serialMonth))).ToArray();
            string waitKey = JsonSerializer.Serialize(key);
            if (!waiting.TryGetValue(waitKey, out var prior) && key.Form != null)
            {
                string legacyKey = JsonSerializer.Serialize(key with { Form = null });
                waiting.Remove(legacyKey, out prior);
            }
            if (available.Length == 0 && prior == null) continue;
            var wait = prior == null ? new RegionalMarketWaitState() : new RegionalMarketWaitState
            { LastMonth = prior.LastMonth, Stockout = prior.Stockout, Products = new(prior.Products, StringComparer.Ordinal) };
            if (!organization && householdManaged != null)
                foreach (var product in candidates.Where(p => householdManaged(key.Region, p.Release)))
                    wait.Products.Remove(product.Release.Plan.DesktopId);
            waiting[waitKey] = wait;
            var offers = available.Select(p =>
            {
                var offer = Offer(p, input, serialMonth, policy);
                return !organization ? offer : offer with
                {
                    Price = (double)FixF09SoftwareBusiness.Bid(p.Release, request, p.PriceTier),
                    FairPrice = (double)request.AnnualBudget,
                    ComparablePrice = null, // The enterprise bid and budget already cover the same term.
                    PriceTier = RegionalPriceTier.Parity,
                    Piratable = false
                };
            }).ToArray();
            var result = RegionalMarket.Settle(key.Region, year, serialMonth, key.Buyer,
                organization ? totals.Organization : totals.Installed + totals.NewDevices + totals.Replacement, offers, wait);
            foreach (var product in available)
            {
                if (!result.Orders.TryGetValue(product.Release.Plan.DesktopId, out var order) || order.Units <= 0) continue;
                if (organization) organizations.Add(new(product.Release, key, order.Units, request, product.PriceTier));
                else receipts.Add(new(product.Release, key.Region, order, product.Channels?.Invoke(key.System, key.Region, key.Form), key.Form)
                { System = key.System, B04PreviousProduct = input.PreviousProductId ?? key.PreviousProduct });
            }
        }
        state.Waiting = waiting;
        if (updateStandards) state.Standards = FixF10SoftwareAudience.Standards(state, receipts, candidates, serialMonth);
        state.LastSettledMonth = serialMonth;
        return new(receipts, state.Standards, organizations);
    }

    internal static bool Eligible(SoftwareMarketProduct product, SoftwareMarketSegment segment, Func<SoftwareRelease, SoftwareSystemSupport, bool> canRun = null)
    {
        var release = product.Release;
        if (product.Deal is { Deal: SoftwareDeal.Sponsored } sponsor && segment.Region != sponsor.Region &&
            product.LastSalesDay - release.Plan.LaunchDay + 1 <= sponsor.Days) return false;
        return product.CanSell && product.VendorSurvival > 0 && !release.F09ServiceEnded &&
            (release.B05HostingCapacity > 0 || FixF09SoftwareBusiness.HostingWeight(release.Plan) <= 0) && (product.OpenRegions == null || product.OpenRegions.Contains(segment.Region)) && release.ProductLine != null && release.Plan.Genre == (int)segment.Category &&
            (canRun?.Invoke(release, segment.System) ?? release.ProductLine.Supports(segment.System.SystemId, segment.System.MajorVersion)) &&
            (segment.Device == null || segment.Device.Performance >= release.Plan.ProductLine.MinimumPerformance &&
                segment.Device.MemoryMb >= release.Plan.ProductLine.MinimumMemoryMb &&
                (product.B06Runtime?.Invoke(segment.System, segment.Device.B06HardwareId, segment.Device.Performance, segment.Device.MemoryMb).CanRun ??
                    (segment.Device.B06HardwareId == null || product.B06HardwareCompatibility?.Invoke(segment.System, segment.Device.B06HardwareId) != false))) &&
            Math.Abs(SoftwareMarket.Count(release.Plan.Features) - segment.FeatureBreadth) <= 1 &&
            Math.Abs(release.Plan.ProductLine.PriceBand - segment.PriceBand) <= 1 &&
            (segment.Buyer != MarketBuyer.Developer || segment.Category == SoftwareCategory.DeveloperTools) &&
            (segment.Category != SoftwareCategory.DeveloperTools || B04SoftwareTools.B04Supports(release.Plan.ProductLine, segment.B04ClientLanguage)) &&
            // Existing customers cannot buy the same listing again. Major upgrades have their own entitlement ledger.
            segment.PreviousProduct != release.Plan.DesktopId &&
            product.Channels?.Invoke(segment.System, segment.Region, segment.Form).Count != 0;
    }

    internal static RegionalMarketOffer Offer(SoftwareMarketProduct product, SoftwareRegionalDemand input,
        int serialMonth, SoftwareRegionalSalesPolicy policy)
    {
        var release = product.Release;
        var line = release.ProductLine;
        double rating = release.Rating;
        if (SoftwareProductLine.HardwareOutdated(line, input.MainHardwarePerformance)) rating -= policy.HardwareRatingPenalty;
        if (line.Retired) rating = Math.Min(rating, policy.RetiredRatingCap);
        double price = release.Plan.Mode switch
        {
            SoftwareMode.Buyout => release.Plan.Price,
            SoftwareMode.Subscription => release.Plan.MonthlyPrice,
            _ => 0
        };
        int first = Math.Max(product.FirstSalesDay, release.Plan.LaunchDay);
        int days = Math.Max(1, product.LastSalesDay - first + 1);
        var deal = product.Deal;
        double partnerReach = deal?.Region == null || deal.Region == input.Segment.Region
            ? FixF08SoftwareTerms.Reach(deal, first - release.Plan.LaunchDay, days)
            : deal.Deal == SoftwareDeal.Sponsored ? 1 - FixF08SoftwareTerms.ContractDays(first - release.Plan.LaunchDay, days, deal.Days) / (double)days : 1;
        bool organization = input.Segment.Buyer is MarketBuyer.SmallBusiness or MarketBuyer.LargeBusiness or MarketBuyer.Institution;
        var channels = organization && release.Plan.Platform != 2 ? null :
            product.Channels?.Invoke(input.Segment.System, input.Segment.Region, input.Segment.Form);
        double channelReach = channels?.Sum(channel => channel.Share * FixF08SoftwareTerms.Discovery(channel.Kind) * channel.ReachMultiplier) ?? 1;
        var device = input.Segment.Device;
        double runtimeWeight = product.B06Runtime?.Invoke(input.Segment.System, device?.B06HardwareId,
            device?.Performance ?? double.PositiveInfinity, device?.MemoryMb ?? double.PositiveInfinity).MarketWeight ?? 1;
        return new(release.Plan.DesktopId, Math.Max(1, rating) / 50, price, product.FairPrice,
            product.Catalog, Math.Clamp(rating, 0, 100), product.PlayerRating, product.PeerRating,
            Math.Max(0, serialMonth - line.LaunchMonth))
        {
            ComparablePrice = SoftwareMarket.ComparableCustomerPrice(release.Plan.Mode, price),
            Support = line.Retired ? 0 : product.Support,
            SwitchingCost = input.PreviousProductId != null && input.PreviousProductId != release.Plan.DesktopId
                ? MarketConversion.Software(input.MonthsUsed, input.PreviousFormat != null && line.ImportFormats.Contains(input.PreviousFormat)) : 0,
            VendorSurvival = product.VendorSurvival,
            ReachLimit = Math.Clamp(channels?.Sum(channel => channel.Share * Math.Min(1, channel.ReachMultiplier)) ?? 1, 0, 1),
            Reach = line.DemandRetention * (line.Retired ? policy.RetiredDemandRetention : 1) * partnerReach * channelReach * FixF08SoftwareTerms.Balance.BaseReach * runtimeWeight,
            AdBudget = product.AdBudget,
            AdMonths = product.AdMonths,
            AdMatch = product.AdMatch,
            PriceTier = product.PriceTier,
            FreeDiscovery = B05SoftwareMonetization.B05Discovery(release.Plan.Mode),
            ZeroPriceUtility = B05SoftwareMonetization.B05ZeroPrice(release.Plan.Mode),
            Installed = line.ActiveRetailUsers,
            MajorVersion = serialMonth == line.LastMajorMonth && release.Rating >= line.LastMajorRating,
            Piratable = release.Plan.Mode == SoftwareMode.Buyout && input.Segment.Buyer is MarketBuyer.SoftwarePersonal or MarketBuyer.Developer
        };
    }

}
