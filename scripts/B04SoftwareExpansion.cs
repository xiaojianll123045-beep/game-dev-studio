using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private string B04SoftwareChannelOwner(AIStudio studio) => studio == null ? SoftwarePlayerOwner : MarketOwner(studio.Name);

    private void B04PlanSoftwareChannels()
    {
        if (_competitor == null) return;
        int month = GameMonth;
        int year = CalendarYearAt(month);
        var catalog = SoftwareMarketCatalog().Where(row => row.Release.Plan.LaunchDay <= _calendar.Start(month) &&
            !row.Release.F09ServiceEnded && !row.Release.ProductLine.Retired).ToArray();
        if (!catalog.Any(row => row.OwnerId != SoftwarePlayerOwner) && !MarketLifecycle.Channels.Accounts.Any(account =>
            account.Kind == MarketChannelKind.Software && account.OwnerId != SoftwarePlayerOwner && account.Enabled)) return;
        var devices = RegionalMarket.Regions.ToDictionary(region => region,
            region => B04RegionalSoftwareDevices(region, month, catalog.Any(row => row.Release.Plan.ProductLine.MinimumMemoryMb > 0))
                .Where(batch => batch.B04System.SystemId != null && batch.B04Active > 0).ToArray());
        var owned = catalog.ToLookup(row => row.OwnerId, row => row.Release, StringComparer.Ordinal);
        var introductions = catalog.GroupBy(row => row.Release.Plan.Genre)
            .ToDictionary(group => group.Key, group => group.Min(row => _calendar.MonthOf(row.Release.Plan.LaunchDay)));
        var connected = RegionalMarket.Regions.ToDictionary(region => region, region => FixF10ConnectedShare(region, month));
        var rules = B04SoftwareBalance.B04Current;
        var fee = MarketChannelState.Quote(MarketChannelKind.Software, 1m);
        DmFirmExpansionMarket firmMarket = null;
        foreach (var studio in _competitor.Studios.Where(s => s.IsOperating))
        {
            string owner = B04SoftwareChannelOwner(studio);
            if (owner == null) continue;
            string home = StudioOfficeRegion(studio) ?? HomeRegion;
            var releases = owned[owner].ToArray();
            var accounts = MarketLifecycle.Channels.Accounts.Where(a => a.OwnerId == owner && a.Kind == MarketChannelKind.Software)
                .ToDictionary(a => a.RegionId, StringComparer.Ordinal);
            if ((releases.Length == 0 && accounts.Count == 0) || accounts.Values.Any(account => account.LastAttemptMonth == month)) continue;
            string company = CompetitorAI.IndustryStudioId(studio);
            bool sellsOs = OsProjects.Products.Any(product => product.CompanyId == company &&
                product.License.Policy != OsLicensePolicy.OpenSource && product.License.UnitFee > 0 &&
                product.Versions.Any(version => version.OnSale && version.ReleasedMonth <= month));
            var firmMargin = IsSoftwareSpecialist(studio) && releases.Length != 0 && GameMonth > 0
                ? (firmMarket ??= new(this, month)).Estimator(studio, owner) : null;
            var estimates = RegionalMarket.Regions.Where(region => region != home).Select(region =>
                (Region: region, Revenue: firmMargin == null
                    ? releases.Sum(release => B04RegionalSoftwareMargin(release, owner, region, year, devices[region], catalog, introductions[release.Plan.Genre], connected[region]))
                    : releases.Sum(release => firmMargin(release, region)),
                 Account: accounts.GetValueOrDefault(region))).OrderByDescending(row => row.Revenue).ThenBy(row => row.Region, StringComparer.Ordinal);
            decimal remaining = RivalResearchAvailableCash(studio);
            foreach (var (region, revenue, account) in estimates)
            {
                decimal initial = account?.EnteredMonth == null ? fee.Entry : 0;
                decimal horizonCost = initial + rules.B04ChannelHorizon * fee.Monthly;
                double threshold = account?.Enabled == true && initial == 0 ? 1 : rules.B04ChannelEntryMargin;
                bool enter = B04ChannelProfitable(remaining, initial + fee.Monthly, revenue, horizonCost, rules.B04ChannelHorizon, threshold);
                if (account?.Enabled == true && sellsOs && !enter)
                {
                    remaining -= Math.Min(remaining, initial + fee.Monthly);
                    continue;
                }
                B04SetSoftwareChannelStrategy(owner, region, enter, account, firmMarket);
                if (enter) remaining -= initial + fee.Monthly;
            }
        }
    }

    private void B04SetSoftwareChannelStrategy(string owner, string region, bool enabled, MarketChannelAccount account,
        DmFirmExpansionMarket market)
    {
        // A new account has no PaidThrough. Only toggling a paid account can change
        // observed shelf visibility before the next studio is evaluated in this pass.
        bool previouslyVisible = account is { Enabled: true } && account.PaidThrough == GameMonth - 1;
        SetMarketChannelStrategy(owner, MarketChannelKind.Software, region, enabled);
        bool nowVisible = account is { Enabled: true } && account.PaidThrough == GameMonth - 1;
        if (previouslyVisible != nowVisible) market?.InvalidateShelves(region);
    }

    internal static bool B04ChannelProfitable(decimal cash, decimal firstCharge, double monthlyMargin, decimal horizonCost,
        int horizon, double marginThreshold) => cash >= firstCharge && monthlyMargin * horizon > (double)horizonCost * marginThreshold;

    private double B04RegionalSoftwareMargin(SoftwareRelease release, string owner, string region, int year,
        IEnumerable<B04SoftwareDevice> devices, (string OwnerId, SoftwareRelease Release)[] catalog, int introduction, double connectedShare)
    {
        var plan = release.Plan;
        var line = plan.ProductLine;
        var category = (SoftwareCategory)plan.Genre;
        int month = GameMonth;
        if (release.ProductLine.DistributionContract?.Terms is { Deal: SoftwareDeal.Sponsored } sponsor && sponsor.Region != region &&
            _calendar.Start(month) - plan.LaunchDay + 1 <= sponsor.Days) return 0;
        var systems = SoftwareRuntimeTargets(release).ToHashSet();
        double margin = 0;
        foreach (var batches in devices.Where(batch => systems.Contains(batch.B04System) && batch.B04Performance >= line.MinimumPerformance &&
            batch.B04MemoryMb >= line.MinimumMemoryMb && (batch.B06HardwareId == null ||
                B06SoftwareCanRunOnHardware(release, batch.B04System, batch.B06HardwareId))).GroupBy(batch => (batch.B04System, batch.B04Form)))
        {
            var (system, form) = batches.Key;
            int salesMonth = Math.Max(0, month - 1);
            var channels = SettlementSoftwareChannels(release, system, region, salesMonth, owner, form);
            if (!FixF02SoftwareOrders(release, SoftwareTradingStudio(owner))) channels = channels.Where(channel => channel.Kind == SoftwareChannelKind.Boxed).ToArray();
            double share = channels.Sum(c => c.Share * FixF08SoftwareTerms.Discovery(c.Kind) * c.ReachMultiplier * (1 - c.Rate));
            if (share <= 0) continue;
            int competitors = catalog.Count(row => row.Release != release && row.Release.Plan.Genre == plan.Genre &&
                MarketChannelOpen(row.OwnerId, MarketChannelKind.Software, region, month - 1,
                    row.OwnerId == SoftwarePlayerOwner ? HomeRegion : StudioOfficeRegion(SoftwareTradingStudio(row.OwnerId)) ?? HomeRegion) &&
                SoftwareCanRunOn(row.Release, system));
            double active = batches.Sum(batch => batch.B04Active);
            if (category == SoftwareCategory.DeveloperTools)
                active *= B04DeveloperLanguages(region, system.SystemId, year).Where(row => B04SoftwareTools.B04Supports(line, row.Language)).Sum(row => row.Share);
            if (category == SoftwareCategory.Communications) active *= connectedShare;
            double adoption = B04SoftwareAdoption(category, region, month, release.Rating, introduction);
            double leads = active * adoption / FixF10SoftwareBalance.Current.ReplacementMonths;
            double nextCustomers = leads * FixF23DecisionRules.Current.SoftwareCaptureShare / (1 + competitors);
            double opening = release.ProductLine.Regions.GetValueOrDefault(region)?.Systems
                .Where(row => row.System == system && row.Form == form).Sum(row => row.Account.Subscribers) ?? 0;
            double price = RegionalMarket.RegionalPrice(plan.Mode == SoftwareMode.Subscription ? plan.MonthlyPrice : plan.Price, line.RegionalPrice);
            double retention = plan.Mode == SoftwareMode.Subscription ? 1 - SoftwareMarket.SubscriptionCancelRate(release, SoftwareMarket.CustomerApproval(release)) : 0;
            int horizon = B04SoftwareBalance.B04Current.B04ChannelHorizon;
            double remainingOpening = retention * (1 - Math.Pow(retention, horizon)) / (1 - retention) / horizon;
            double billed = opening * remainingOpening + nextCustomers * (1 - remainingOpening) / (1 - retention);
            double revenue = plan.Mode switch
            {
                SoftwareMode.Subscription => billed * price,
                SoftwareMode.Buyout => nextCustomers * price * (1 - SoftwareMarket.RefundRate(release, SoftwareMarket.CustomerApproval(release))),
                _ => 0
            };
            double costs = FixF09SoftwareBusiness.Service(release, release.F09Support,
                billed * _calendar.MonthLength(month), (long)Math.Floor(nextCustomers), 0, 0, _calendar.MonthLength(month)).Total;
            margin += share * revenue - costs;
        }
        return margin;
    }
}
