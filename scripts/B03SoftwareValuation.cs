using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private long B03SoftwareDistributionCost(IReadOnlyList<SoftwareChannel> channels, int platform,
        int year, AIStudio studio, SoftwareRelease existing = null)
    {
        string owner = MarketOwner(studio.Name);
        string accountOwner = F02Owner(studio);
        string work = existing?.Plan.DesktopId;
        // A new preview has at most one store route for the requested system/version.
#if DEBUG
        if (existing == null && !MonthTiming.UseBaseline)
#else
        if (existing == null)
#endif
        {
            long cost = 0;
            for (int i = 0; i < channels.Count; i++)
            {
                var channel = channels[i];
                cost += channel.LaunchCost;
                if (B03StoreReviewPath(channel, platform, year, owner) is { } path)
                    cost += (F02.Enrolled(accountOwner, path.Route, GameMonth) ? 0 : path.Contract.Annual) +
                        path.Contract.Listing + path.Contract.Certification;
            }
            return cost;
        }
        var prior = existing == null ? Enumerable.Empty<SoftwareChannel>() : existing.ProductLine.SupportedSystems.SelectMany(target =>
            SettlementSoftwareChannels(existing, target, StudioOfficeRegion(studio) ?? HomeRegion, GameMonth, owner, null));
        var listedChannels = prior.Select(B03SoftwareChannelKey).ToHashSet();
        long setup = channels.Where(channel => !listedChannels.Contains(B03SoftwareChannelKey(channel))).Sum(channel => (long)channel.LaunchCost);
        return setup + B03StoreReviewPaths(channels.Select(channel => new B03SoftwareStoreChannel(channel, platform)), year, owner)
            .Sum(route => (F02.Enrolled(accountOwner, route.Route, GameMonth) ? 0 : route.Contract.Annual) +
                (work != null && F02.Listed(accountOwner, work, route.Route) ? 0 : route.Contract.Listing) + route.Contract.Certification);
    }

    private static (SoftwareChannelKind Kind, string Recipient, string Vendor, string System) B03SoftwareChannelKey(SoftwareChannel channel) =>
        (channel.Kind, channel.Recipient, channel.ExternalVendor, channel.B03SystemId);

    private static double B03SoftwareChannelProceeds(SoftwareProject plan, IReadOnlyList<SoftwareChannel> channels, string owner, double cycles)
    {
        var terms = FixF08SoftwareTerms.Balance;
        double firstPrice = plan.Mode == SoftwareMode.Subscription ? plan.MonthlyPrice : plan.Price;
        double renewals = plan.Mode == SoftwareMode.Subscription ? Math.Max(0, cycles - 1) * firstPrice : 0;
        return channels.Sum(channel =>
        {
            bool own = channel.Recipient != null && channel.Recipient == owner;
            double proceeds = firstPrice * (1 - (own ? 0 : channel.Rate)) + renewals * (1 - (own ? 0 : channel.RenewalRate));
            return proceeds * channel.Share * channel.ReachMultiplier * FixF08SoftwareTerms.Discovery(channel.Kind) /
                (1 + terms.AiWorkingCapitalDiscount * channel.Term);
        });
    }

    private double B03RivalSoftwareNetValue(AIStudio studio, SoftwareProject plan, SoftwareSystemSupport system, int year,
        SoftwareChannelChoice choice, double buyers, int competitors, double trust, double unitFee, decimal budget,
        decimal cash, SoftwareRelease existing = null)
    {
        string owner = MarketOwner(studio.Name);
        string home = StudioOfficeRegion(studio) ?? HomeRegion;
        var quote = B03QuoteRivalSoftwareChannel(studio, plan, system, year, choice, owner, home, existing);
        return quote.Value(plan, buyers, competitors, trust, unitFee, budget, cash);
    }

    private readonly record struct B03RivalSoftwareChannel(long Cost, double Reach, double FirstShare, double RenewalShare, bool ReadsWorkId)
    {
        internal double Value(SoftwareProject plan, double buyers, int competitors, double trust, double unitFee,
            decimal budget, decimal cash) => Reach <= 0 || budget + Cost > cash ? double.NegativeInfinity :
            B05SoftwareMonetization.B05ChannelValue(plan, buyers, competitors, trust, unitFee, budget + Cost, Reach, FirstShare, RenewalShare);
    }

    private B03RivalSoftwareChannel B03QuoteRivalSoftwareChannel(AIStudio studio, SoftwareProject plan, SoftwareSystemSupport system,
        int year, SoftwareChannelChoice choice, string owner, string home, SoftwareRelease existing = null)
    {
        var routes = PreviewSoftwareChannels(plan, system, home, year, owner, choice,
            allowOsStore: existing?.ProductLine.AllowOsStore != false);
        if (routes.Count == 0) return default;
        long fixedCost = B03SoftwareDistributionCost(routes, plan.Platform, year, studio, existing);
        var terms = FixF08SoftwareTerms.Balance;
        double reach = 0, firstNet = 0, renewalNet = 0;
        bool boxed = false;
        foreach (var route in routes)
        {
            boxed |= route.Kind == SoftwareChannelKind.Boxed;
            bool own = route.Recipient != null && route.Recipient == owner;
            double audience = route.Share * route.ReachMultiplier * FixF08SoftwareTerms.Discovery(route.Kind);
            double discounted = audience / (1 + terms.AiWorkingCapitalDiscount * route.Term);
            reach += audience;
            firstNet += discounted * (1 - (own ? 0 : route.Rate));
            renewalNet += discounted * (1 - (own ? 0 : route.RenewalRate));
        }
        return reach <= 0 ? new(fixedCost, 0, 0, 0, boxed) :
            new(fixedCost, reach, firstNet / reach, renewalNet / reach, boxed);
    }
}
