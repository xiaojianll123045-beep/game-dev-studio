using System;
using System.Linq;

public enum FixF13DealerPlan { Standard, Immediate }
public sealed record FixF13Wholesale(int Month, int Device, string Region, double Revenue, double Basis);
public sealed record FixF13DealerLoss(int Month, string Region, double Amount);

internal static class FixF13DealerTerms
{
    internal static double Commission(FixF13DealerPlan plan) => HardwareEngineeringBalance.Get(
        plan == FixF13DealerPlan.Immediate ? "f13DealerImmediateCommission" : "f13DealerStandardCommission");
    internal static int Months(string region, FixF13DealerPlan plan) => plan == FixF13DealerPlan.Immediate ? 0 : IndustryDistributionState.DealerTerm(region);
    internal static double OverdueShare(string region, double excessCover)
    {
        double regional = HardwareEngineeringBalance.Get(EconomicRegionCatalog.LegacyId(region) == "EM"
            ? "f13DealerEmergingOverdue" : "f13DealerStandardOverdue");
        return Math.Clamp(regional + Math.Max(0, excessCover - 1) * HardwareEngineeringBalance.Get("f13DealerOverstockRisk"), 0, .8);
    }
}

public partial class GameManager
{
    internal (bool Allowed, double Cost, double Commission, int Months, string Reason) PreviewHardwareDistributionBid(
        string region, string item, int offer, FixF13DealerPlan plan, int? maximum = null)
    {
        var listing = HardwareChannelItems().FirstOrDefault(p => p.Id == item && !p.Device.Retired);
        if (!HasIndustryCampaign || !IndustryDistributionState.Regions.Contains(region) || listing == null || !Enum.IsDefined(plan) ||
            offer is < 1 or > 1_000_000 || maximum < offer || maximum > 1_000_000 ||
            Channels.Bids.Any(b => b.Region == region && b.Category == listing.Category))
            return (false, 0, 0, 0, Loc.Tr("fix.f13.invalid"));
        return (_res.Money >= Channels.Bids.Sum(b => (double)b.Budget) + offer, offer,
            FixF13DealerTerms.Commission(plan), FixF13DealerTerms.Months(region, plan),
            _res.Money >= Channels.Bids.Sum(b => (double)b.Budget) + offer ? "" : Loc.Tr("fix.f13.cash"));
    }

    internal bool PlaceHardwareDistributionBid(string region, string item, int offer, FixF13DealerPlan plan, bool renew = true, int? maximum = null) =>
        PreviewHardwareDistributionBid(region, item, offer, plan, maximum).Allowed && BidDistribution(region, item, offer, renew, maximum, plan);
}
