using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record SoftwareShelfBid(string Owner, string Title, string Region, int Category, int Quarter, int Amount);
internal sealed record SoftwareShelfAward(SoftwareShelfBid Bid, string Dealer, string DealerName);
internal sealed record SoftwareShelfQuote(int Quarter, int Amount, int LeadingBid, string DealerName, double ReachMultiplier, int Term, string Block);
internal sealed record SoftwareHostedQuote(long Capacity, int CostPerCopy, double MaximumShare, string Block);
internal sealed record SoftwareHostedSale(long Units, long Cost);

public partial class GameManager
{
    private bool SoftwareMayTradeIn(SoftwareRelease release, string owner, string region, int month)
    {
        var studio = SoftwareTradingStudio(owner);
        string home = studio == null ? HomeRegion : StudioOfficeRegion(studio) ?? HomeRegion;
        return (owner == SoftwarePlayerOwner || studio != null) && !release.ProductLine.Retired &&
            (owner != SoftwarePlayerOwner || IndustryServiceLifeAcceptsOrders(release.Plan.DesktopId)) &&
            MarketChannelOpen(owner, MarketChannelKind.Software, region, month, home) &&
            (release.ProductLine.DistributionContract?.Terms is not { Deal: SoftwareDeal.Sponsored } sponsor ||
             sponsor.Region == region || _calendar.Start(month + 1) - release.Plan.LaunchDay + 1 > sponsor.Days);
    }

    private bool SoftwareHasBoxedRoute(SoftwareRelease release, string region, string owner) =>
        release.ProductLine.SupportedSystems.Any(system => PreviewSoftwareChannels(release.Plan, system, region, SoftwareYear, owner)
            .Any(channel => channel.Kind == SoftwareChannelKind.Boxed));

    private AIStudio SoftwareShelfDealer(EmpireRegion area) => ActiveRegionalPublisher(area) ?? _competitor.Studios
        .Where(studio => studio.IsOperating && MarketOwner(studio.Name) != null && (StudioOfficeRegion(studio) ?? HomeRegion) == area.Id)
        .OrderByDescending(studio => studio.Reputation).ThenBy(studio => studio.Name, StringComparer.Ordinal).FirstOrDefault();

    internal SoftwareShelfQuote PreviewSoftwareShelfBid(SoftwareRelease release, string region, int amount) =>
        PreviewSoftwareShelfBidFor(release, region, SoftwarePlayerOwner, amount);

    private SoftwareShelfQuote PreviewSoftwareShelfBidFor(SoftwareRelease release, string region, string owner, int amount)
    {
        int quarter = IndustryDistributionState.Deadline(GameMonth);
        var balance = FixF08SoftwareTerms.Balance;
        var market = _software.RegionalMarket;
        var area = OpeningRegionalRules.Regions.FirstOrDefault(r => r.Id == region);
        var dealer = HasIndustryCampaign && area != null ? SoftwareShelfDealer(area) : null;
        var competing = market.ShelfBids.Where(bid => bid.Region == region && bid.Category == release?.Plan.Genre && bid.Quarter == quarter).ToArray();
        int leading = competing.Where(bid => bid.Owner != owner).Select(bid => bid.Amount).DefaultIfEmpty(0).Max();
        string block = "";
        if (release?.ProductLine == null || dealer == null || MarketOwner(dealer.Name) is not { } dealerId || dealerId == owner ||
            !SoftwareMayTradeIn(release, owner, region, GameMonth) || !SoftwareHasBoxedRoute(release, region, owner) ||
            amount < balance.ShelfMinimumBid || amount > balance.ShelfMaximumBid ||
            competing.Any(bid => bid.Owner == owner && (bid.Title != release.Plan.DesktopId || bid.Amount >= amount)))
            block = Loc.Tr("fix.f08.channel");
        else if (amount + market.ShelfBids.Where(bid => bid.Owner == owner && !competing.Contains(bid)).Sum(bid => (decimal)bid.Amount) > SoftwareTradingCash(owner))
            block = Loc.Tr("fix.f08.funds");
        return new(quarter, amount, leading, dealer?.Name, 1 + balance.ShelfReachBonus,
            area == null ? 0 : IndustryDistributionState.DealerTerm(region), block);
    }

    internal bool TryBidSoftwareShelf(SoftwareRelease release, string region, int amount) =>
        !ModDecisionReadOnly && _software.Library.Contains(release) && PlaceSoftwareShelfBid(release, region, SoftwarePlayerOwner, amount);

    internal bool TryCancelSoftwareShelfBid(SoftwareRelease release, string region) =>
        !ModDecisionReadOnly && release != null && _software.Library.Contains(release) &&
        _software.RegionalMarket.ShelfBids.RemoveAll(bid => bid.Owner == SoftwarePlayerOwner && bid.Region == region &&
            bid.Title == release.Plan.DesktopId && bid.Quarter == IndustryDistributionState.Deadline(GameMonth)) > 0;

    private bool PlaceSoftwareShelfBid(SoftwareRelease release, string region, string owner, int amount)
    {
        var quote = PreviewSoftwareShelfBidFor(release, region, owner, amount);
        if (quote.Block.Length != 0) return false;
        var bids = _software.RegionalMarket.ShelfBids;
        var bid = new SoftwareShelfBid(owner, release.Plan.DesktopId, region, release.Plan.Genre, quote.Quarter, amount);
        bids.RemoveAll(prior => prior.Owner == owner && prior.Region == region && prior.Category == bid.Category && prior.Quarter == bid.Quarter);
        bids.Add(bid);
        return true;
    }

    private void CloseSoftwareShelfAuctions(int month)
    {
        var market = _software.RegionalMarket;
        if (month <= market.LastShelfClose) return;
        if (market.ShelfBids.Any(bid => bid.Quarter == month))
        {
            var catalog = SoftwareMarketCatalog().ToDictionary(row => (row.OwnerId, row.Release.Plan.DesktopId), row => row.Release);
            var groups = market.ShelfBids.Where(bid => bid.Quarter == month).GroupBy(bid => (bid.Region, bid.Category))
                .OrderBy(group => group.Key.Region, StringComparer.Ordinal).ThenBy(group => group.Key.Category);
            foreach (var group in groups)
            {
                var area = OpeningRegionalRules.Regions.First(r => r.Id == group.Key.Region);
                var dealer = SoftwareShelfDealer(area);
                if (dealer == null || MarketOwner(dealer.Name) is not { } dealerId) continue;
                foreach (var bid in group.OrderByDescending(bid => bid.Amount).ThenBy(bid => bid.Owner, StringComparer.Ordinal))
                {
                    if (bid.Owner == dealerId || !catalog.TryGetValue((bid.Owner, bid.Title), out var release) ||
                        !SoftwareMayTradeIn(release, bid.Owner, bid.Region, month) || !SoftwareHasBoxedRoute(release, bid.Region, bid.Owner) ||
                        !SpendSoftwareTradingCash(bid.Owner, bid.Amount, "software_shelf", release.Plan.Name)) continue;
                    CreditSoftwareTradingCash(dealerId, bid.Amount, "software_shelf", release.Plan.Name);
                    release.ProductLine.ShelfSpend += bid.Amount;
                    market.ShelfAwards.Add(new(bid, dealerId, dealer.Name));
                    break;
                }
            }
        }
        market.ShelfBids.RemoveAll(bid => bid.Quarter <= month);
        market.ShelfAwards.RemoveAll(award => month - award.Bid.Quarter >= 12);
        market.LastShelfClose = month;
    }

    private void PlanRivalSoftwareShelfBids(int month)
    {
        if (month != IndustryDistributionState.Deadline(month) - 1) return;
        var rules = FixF08SoftwareTerms.Balance;
        var catalog = SoftwareMarketCatalog().ToArray();
        var introductions = catalog.GroupBy(row => (SoftwareCategory)row.Release.Plan.Genre)
            .ToDictionary(group => group.Key, group => group.Min(row => _calendar.MonthOf(row.Release.Plan.LaunchDay)));
        foreach (var row in catalog.Where(row => row.OwnerId != SoftwarePlayerOwner && row.Release.Plan.Mode == SoftwareMode.Buyout)
                     .OrderByDescending(row => row.Release.Rating).ThenBy(row => row.Release.Plan.DesktopId, StringComparer.Ordinal))
        foreach (string region in RegionalMarket.Regions)
        {
            if (!SoftwareMayTradeIn(row.Release, row.OwnerId, region, month) || !SoftwareHasBoxedRoute(row.Release, region, row.OwnerId)) continue;
            double installed = row.Release.ProductLine.SupportedSystems.Sum(system =>
                ReadHardwareSystemMarket(system.SystemId, system.MajorVersion, region, month).ActiveUnits);
            var category = (SoftwareCategory)row.Release.Plan.Genre;
            double adoption = B04SoftwareAdoption(category, region, month, row.Release.Rating, introductions[category]);
            if (category == SoftwareCategory.Communications) adoption *= FixF10ConnectedShare(region, month);
            int budget = (int)Math.Min(rules.ShelfMaximumBid, installed * adoption / FixF10SoftwareBalance.Current.ReplacementMonths *
                row.Release.Plan.Price * rules.AiShelfBudgetShare);
            if (budget >= rules.ShelfMinimumBid) PlaceSoftwareShelfBid(row.Release, region, row.OwnerId, budget);
        }
    }

    private SoftwareShelfAward ActiveSoftwareShelf(string owner, string title, string region, int salesMonth) =>
        _software.RegionalMarket.ShelfAwards.LastOrDefault(award =>
            award.Bid.Owner == owner && award.Bid.Title == title && award.Bid.Region == region &&
            salesMonth >= award.Bid.Quarter && salesMonth < award.Bid.Quarter + 3 && SoftwareTradingStudio(award.Dealer) != null);

    internal SoftwareHostedQuote PreviewSoftwareHostedOutlet(SoftwareRelease release) =>
        QuoteSoftwareHostedOutlet(release, SoftwarePlayerOwner, GameMonth);

    internal bool TrySetSoftwareHostedOutlet(SoftwareRelease release, bool enabled)
    {
        if (ModDecisionReadOnly || !_software.Library.Contains(release) || release?.ProductLine == null ||
            enabled && PreviewSoftwareHostedOutlet(release).Block.Length != 0) return false;
        release.ProductLine.DisableHostedOutlet = !enabled;
        return true;
    }

    private SoftwareHostedQuote QuoteSoftwareHostedOutlet(SoftwareRelease release, string owner, int month)
    {
        var rules = FixF08SoftwareTerms.Balance;
        int deliveryCost = rules.HostedDownloadCost;
        double capacity = 0;
        if (HasIndustryCampaign && DigitalStoreAvailable && ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem))
        {
            if (owner == SoftwarePlayerOwner && OpenRegionalStore)
                capacity = CommerceCapacity;
            else if (SoftwareTradingStudio(owner) is { } studio && FindRivalFirm(studio.Name) is { EntrantCommerce: { } commerce } firm &&
                commerce.ServerPaidMonth >= Math.Max(0, month - 1) && commerce.Channels.Platform == "open" &&
                EntrantStoreOperating(commerce, commerce.ServerPaidMonth) && commerce.Channels.Trials["store"] is { Failed: < 0, Paused: false })
                capacity = EntrantCommerceMarket(firm, studio, ReadCommerceMarket(), Math.Max(0, month - 1),
                    ServerData.Data[commerce.Server].Capacity).Capacity;
        }
        long slots = (long)Math.Max(0, Math.Floor(capacity));
        string block = release?.ProductLine == null || release.ProductLine.Retired || release.Plan.Mode != SoftwareMode.Buyout ||
            release.Plan.Platform is not (0 or 2 or 4) || release.Plan.ProductLine.ChannelChoice == SoftwareChannelChoice.Boxed || slots == 0 ? Loc.Tr("fix.f08.channel") :
            SoftwareTradingCash(owner) < deliveryCost ? Loc.Tr("fix.f08.funds") : "";
        return new(slots, deliveryCost, rules.HostedDigitalShare, block);
    }

    private long SoftwareHostedUnits(string owner, int month) => _software.RegionalMarket is { HostedMonth: var closed } market && closed == month
        ? market.HostedUnits.GetValueOrDefault(owner) : 0;

    private SoftwareHostedSale AllocateSoftwareHostedCopies(SoftwareRelease release, string owner, int month, long offered)
    {
        if (offered <= 0 || release.ProductLine.DisableHostedOutlet) return new(0, 0);
        var quote = QuoteSoftwareHostedOutlet(release, owner, month);
        if (quote.Block.Length != 0) return new(0, 0);
        long units = Math.Min(quote.Capacity, Math.Min((long)(offered * quote.MaximumShare), (long)(SoftwareTradingCash(owner) / quote.CostPerCopy)));
        long cost = units * quote.CostPerCopy;
        if (units == 0 || !SpendSoftwareTradingCash(owner, cost, "software_hosting", release.Plan.Name)) return new(0, 0);
        var market = _software.RegionalMarket;
        if (market.HostedMonth != month)
        {
            market.HostedMonth = month;
            market.HostedUnits.Clear();
        }
        market.HostedUnits[owner] = SoftwareHostedUnits(owner, month) + units;
        return new(units, cost);
    }
}
