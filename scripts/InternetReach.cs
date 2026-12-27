using System;
using System.Collections.Generic;
using System.Linq;

public enum InternetUse { Interactive, Download, Web }
public sealed record InternetReachQuote(double InstalledDevices, int ReachableAccounts, double ConnectedDeviceShare,
    double PaidDeviceShare);
public readonly record struct InternetChannelSplit(int Physical, int Digital, int Unserved);

public static class InternetReach
{
    // Connection profiles, not unlock dates. A dial-up line can support lightweight play and downloads;
    // heavyweight products can pass a higher minimum. Web requires deployed interoperable service as well.
    public const double InteractiveMbps = .0144;
    public const double DownloadMbps = .0096;
    public const double WebMbps = .0144;
    internal const double SharedDevicesPerAccount = 1.4;
    internal const double PeoplePerHouseholdEquivalent = 2.5; // Balance proxy, not a historical household census.

    public static InternetReachQuote Quote(InternetEconomyMonth settled, string region, InternetUse use,
        double minimumLineMbps = 0, bool publicationAuthorized = true)
    {
        var area = settled?.FindRegion(region);
        if (area == null) return new(0, 0, 0, 0);
        if (!publicationAuthorized || area.InstalledDevices <= 0 || !double.IsFinite(minimumLineMbps) || minimumLineMbps < 0)
            return new(area.InstalledDevices, 0, 0, 0);
        double minimum = use switch
        {
            InternetUse.Interactive => InteractiveMbps,
            InternetUse.Download => DownloadMbps,
            InternetUse.Web => WebMbps,
            _ => double.PositiveInfinity
        };
        double threshold = Math.Max(minimum, minimumLineMbps);
        double effective = 0;
        foreach (var p in settled.Providers.Where(p => p.RegionId == region && p.Kind == InternetAccessKind.Internet &&
            p.RetailLineMbps >= threshold && (use != InternetUse.Web || p.WebReachable)))
        {
            var experience = settled.Network?.FindProvider(p.ProviderId);
            if (experience == null)
            {
                if (settled.Network == null) effective += p.Subscribers; // legacy settlement
                continue;
            }
            double quality = use == InternetUse.Download ? experience.DownloadQuality : experience.InteractiveQuality;
            if (use == InternetUse.Download || threshold >= 1)
                quality = Math.Min(quality, experience.DownloadMbps / threshold);
            effective += p.Subscribers * Math.Clamp(quality, 0, 1);
        }
        int connected = (int)Math.Floor(Math.Min(area.InternetAccounts, effective));
        // Random mixing across otherwise compatible terminal cohorts. It is a reach estimate, not one new user per device.
        double deviceShare = Math.Clamp(connected * SharedDevicesPerAccount / area.InstalledDevices, 0, 1);
        // External payment adoption is conditional on connectivity, not a second audience and not charged by ISP.
        return new(area.InstalledDevices, connected, deviceShare, deviceShare * area.ContentPaymentShare);
    }

    // One edition, one geographic/platform buyer pool. The channel weights are NOT independently sold pools.
    // The digital share is a cap on the total order pool, not a second discount on an already-clipped route.
    public static InternetChannelSplit SplitOrders(int orders, double preferredPhysical, double digitalReach,
        bool physicalApproved, bool digitalApproved, bool automatic)
    {
        int count = Math.Max(0, orders);
        static double Share(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
        int physicalWanted = (int)Math.Round(count * Share(preferredPhysical), MidpointRounding.AwayFromZero);
        int physical = physicalApproved ? physicalWanted : 0;
        int digitalCap = digitalApproved ? (int)Math.Floor(count * Share(digitalReach)) : 0;
        int digital = Math.Min(digitalCap, count - (automatic ? physical : physicalWanted));
        if (automatic && physicalApproved) physical = count - digital;
        return new(physical, digital, count - physical - digital);
    }
}

public partial class LiveOpsSystem
{
    internal IEnumerable<KeyValuePair<string, GameProject>> InternetTrafficCatalogue() => Catalogue();
}

public partial class GameManager
{
    internal IReadOnlyList<InternetRegionInput> InternetRegionInputs(int closingMonth)
    {
        int month = checked(closingMonth + 1); // Existing regional device books use the sales stamp.
        if (!HasIndustryCampaign) return Array.Empty<InternetRegionInput>();
        return RegionalMarket.Regions.Select(region =>
        {
            // Avoid double counting physical stock when it has an OEM system, and do not assume every console
            // can attach (target/SDK compatibility belongs to the platform/publishing market).
            double devices = GameDeviceCohorts(region, Platform.PC, month).Sum(c => c.Units) +
                GameDeviceCohorts(region, Platform.Mobile, month).Sum(c => c.Units);
            double population, openingShare;
            if (EconomicRegionCatalog.IsEmerging(region))
            {
                var census = EmpireRegionalEconomyData.Annual(region, CampaignStartYear);
                population = census.Population;
                openingShare = population > 0 ? Math.Clamp(census.Internet / population, 0, 1) : 0;
            }
            else
            {
                var opening = OpeningSnapshot?.Area(region);
                population = opening?.Data?.GetValueOrDefault("Population")?.Value ??
                    opening?.Observations.GetValueOrDefault("Population")?.Value ?? 0;
                openingShare = Math.Clamp((opening?.Data?.GetValueOrDefault("Internet")?.Value ?? 0) / 100, 0, 1);
            }
            double addressable = population > 0
                ? Math.Min(population / InternetReach.PeoplePerHouseholdEquivalent, devices / InternetReach.SharedDevicesPerAccount)
                : devices / InternetReach.SharedDevicesPerAccount;
            double power = RegionalMarket.PurchasingPower(region, CalendarYearAt(month));
            // Payment rails are world evidence; acquiring/authorizing a particular store stays in existing publication logic.
            double paid = WorldTechnology.IsAvailable("commerce.digital_payments") &&
                WorldTechnology.FirstEvidence("commerce.digital_payments") is { } payment && (payment.Month ?? 0) <= month
                ? Math.Clamp(.65 * power, 0, .90) : 0;
            // Opening user incidence is sampled as a fraction only; it cannot bypass measured terminal stock,
            // ISP subscription capacity, commercial rights or affordability, and is never reapplied later.
            return new InternetRegionInput(region, devices, addressable, power, paid, openingShare);
        }).ToArray();
    }

    internal InternetEconomyMonth PreviewInternetEconomy() => PreviewInternetEconomy(HasIndustryCampaign ? InternetWorld : null);

    private InternetEconomyMonth PreviewInternetEconomy(InternetState world)
    {
        if (!HasIndustryCampaign || world == null || InternetMarket is not { } market)
            return InternetEconomy.Snapshot(GameMonth, Array.Empty<InternetRegionMonth>(), Array.Empty<InternetProviderMonth>());
        // Upcoming retail adoption starts from the latest settled month. Last month's traffic remains the forecast input.
        return InternetEconomy.Preview(market, GameMonth, InternetRegionInputs(GameMonth - 1), InternetEvolution.GetAccessOffers(world),
            physical: world, content: InternetContentInputs(GameMonth));
    }

    internal InternetEconomyMonth PreviewInternetOrderEconomy(InternetOrder order)
    {
        var world = HasIndustryCampaign ? InternetWorld : null;
        if (world != null && order != null && InternetEvolution.Quote(world, order, InternetInputs()).Allowed)
            world = InternetEvolution.ProjectedState(world, order);
        return PreviewInternetEconomy(world);
    }

    internal NetworkInfrastructureMonth PreviewInternetInfrastructure(InternetOrder order = null) =>
        PreviewInternetOrderEconomy(order).Network ?? new(GameMonth,
            Array.Empty<NetworkProviderExperience>(), Array.Empty<NetworkRouteExperience>());

    // The previous sales stamp equals the current network closing stamp. Never read sales being settled now.
    internal IReadOnlyList<NetworkContentInput> InternetContentInputs(int closingMonth)
    {
        if (closingMonth <= 0 || !HasIndustryCampaign) return Array.Empty<NetworkContentInput>();
        var downloads = new Dictionary<string, double>(StringComparer.Ordinal);
        var live = new Dictionary<string, double>(StringComparer.Ordinal);
        void AddSales(GameSalesAccount account)
        {
            if (account == null || account.LastMonth != closingMonth) return;
            var trade = account.Receipts.LastOrDefault(r => r.Month == closingMonth)?.Trade;
            if (trade == null) return;
            foreach (var line in trade.Lines)
                if (line.Sku.Medium == IndustryMedium.Digital)
                    downloads[line.Region] = downloads.GetValueOrDefault(line.Region) + (double)line.Paid + line.Refunds;
        }
        foreach (var game in _devMgr.ReleasedGameSources()) AddSales(game.Market);
        void AddActivity(GameSalesAccount account, int active, string home)
        {
            if (active <= 0) return;
            var activity = account?.Receipts.LastOrDefault(r => r.Month <= closingMonth && r.RegionalTrades is { Count: > 0 })?.RegionalTrades;
            var regionUnits = activity?.Where(r => r.Units > 0 && InternetPolicy.IsRegion(r.Region))
                .GroupBy(r => r.Region).ToDictionary(g => g.Key, g => g.Sum(r => (double)r.Units), StringComparer.Ordinal);
            double total = regionUnits?.Values.Sum() ?? 0;
            if (total == 0) live[home] = live.GetValueOrDefault(home) + active;
            else foreach (var (region, units) in regionUnits)
                live[region] = live.GetValueOrDefault(region) + active * units / total;
        }
        if (_liveOpsSys != null)
            foreach (var (key, game) in _liveOpsSys.InternetTrafficCatalogue())
                if (game.OnlineServices && _liveOpsSys.GameMetrics.GetValueOrDefault(key) is { LastReceipt: { Funded: true } receipt } metrics &&
                    receipt.Month == closingMonth)
                    AddActivity(game.Market, metrics.ActivePlayers, HomeRegion);
        foreach (var studio in _competitor.OperatingStudios)
            foreach (var release in studio.Releases)
            {
                var sales = release.MarketSales;
                AddSales(sales?.Account);
                if (sales?.F18Operations is not { Active: > 0 } ops || ops.LastMonth != closingMonth) continue;
                AddActivity(sales.Account, ops.Active, StudioOfficeRegion(studio) ?? HomeRegion);
            }
        foreach (var release in _software.Library.Concat(RivalSoftwareReleases().Select(row => row.Release)).Distinct())
        {
            if (release.ProductLine == null || release.LastCloseMonth != closingMonth) continue;
            foreach (var (region, ledger) in release.ProductLine.Regions)
            {
                IEnumerable<SoftwareRegionLedger> accounts = ledger.Systems.Count == 0 ? [ledger] : ledger.Systems.Select(s => s.Account);
                foreach (var account in accounts)
                    foreach (var posting in account.LastChannelPostings)
                    {
                        if (posting.Month != closingMonth || posting.Units <= 0) continue;
                        if (posting.Kind is SoftwareChannelKind.Direct or SoftwareChannelKind.Store)
                            downloads[region] = downloads.GetValueOrDefault(region) + posting.Units;
                        else if (posting.Kind == SoftwareChannelKind.Hosted)
                            live[region] = live.GetValueOrDefault(region) + posting.Units;
                    }
            }
        }
        return InternetPolicy.Regions.Select(region => new NetworkContentInput(region,
            downloads.GetValueOrDefault(region), live.GetValueOrDefault(region))).ToArray();
    }

    internal bool TrySetInternetAccessPrice(string providerId, string regionId, long monthlyPrice)
    {
        if (!CanEditInternet || InternetWorld == null || string.IsNullOrWhiteSpace(providerId)) return false;
        var offers = InternetEvolution.GetAccessOffers(InternetWorld)
            .Where(o => o.ProviderId == providerId && o.RegionId == regionId).Take(2).ToArray();
        return offers.Length == 1 && offers[0].OwnerId == InternetPolicy.PlayerId &&
            TryEditInternetMarket(state => InternetEconomy.TrySetPrice(state, offers[0], monthlyPrice));
    }

    // Product close uses the existing GameMonth sales stamp, one ahead of the network accounting month.
    // Later UI reads cannot manufacture a paid audience from an uncommitted estimate or a failed close.
    internal InternetEconomyMonth InternetMarketForSales(int salesMonth) =>
        HasIndustryCampaign && Industry.InternetMarket?.LastSnapshot is { } snapshot && snapshot.Month == salesMonth - 1 ? snapshot : null;

    internal bool CommercialInternetAvailable(bool web = false) =>
        InternetMarketForSales(GameMonth)?.Regions.Any(r => web ? r.WebAccounts > 0 : r.InternetAccounts > 0) == true;

    private double InternetCommercialAccountLimit(int salesMonth, InternetUse use, bool paid, double minimum = 0)
    {
        var snapshot = InternetMarketForSales(salesMonth);
        return snapshot == null ? 0 : snapshot.Regions.Sum(r =>
            InternetReach.Quote(snapshot, r.RegionId, use, minimum).ReachableAccounts * (paid ? r.ContentPaymentShare : 1));
    }

    internal double InternetGameServiceReach(GameProject game, int salesMonth)
    {
        if (!HasIndustryCampaign) return 1;
        var snapshot = InternetMarketForSales(salesMonth);
        if (snapshot == null) return 0;
        double devices = snapshot.Regions.Sum(r => r.InstalledDevices);
        if (devices <= 0) return 0;
        double minimum = game.Genre is GameGenre.MMO or GameGenre.MOBA ? .056 : InternetReach.InteractiveMbps;
        // Use the title's latest observed regional sales mix where available; unreleased titles use the device census.
        var trade = game.Market?.Receipts.LastOrDefault(r => r.Month < salesMonth && r.RegionalTrades is { Count: > 0 })?.RegionalTrades;
        var weights = trade?.Where(r => r.Units > 0 && InternetPolicy.IsRegion(r.Region))
            .GroupBy(r => r.Region).ToDictionary(g => g.Key, g => g.Sum(r => (double)r.Units), StringComparer.Ordinal);
        double total = weights?.Values.Sum() ?? 0;
        return snapshot.Regions.Sum(r => (total > 0 ? weights.GetValueOrDefault(r.RegionId) / total : r.InstalledDevices / devices) *
            InternetReach.Quote(snapshot, r.RegionId, InternetUse.Interactive, minimum).ConnectedDeviceShare);
    }

    internal InternetReachQuote InternetProductReach(string region, int salesMonth, InternetUse use,
        double minimumLineMbps = 0, bool publicationAuthorized = true) =>
        InternetReach.Quote(InternetMarketForSales(salesMonth), region, use, minimumLineMbps, publicationAuthorized);
}
