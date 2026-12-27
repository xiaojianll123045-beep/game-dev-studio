using System;
using System.Linq;
using System.Text.Json;

public sealed record IndustryRivalEquipmentOffer(int CompanyId, string Company, string Region, int Tier, double Price);
public sealed record IndustryRivalWaferBid(string Company, int Weight);
public sealed record IndustryRivalResourceOrders(int EffectiveMonth, int AuctionYear,
    IndustryRivalEquipmentOffer[] Equipment, IndustryRivalWaferBid[] Wafers);

public partial class IndustryCampaignData
{
    public IndustryRivalResourceOrders RivalResourceOrders { get; set; }
}

public partial class GameManager
{
    private void PlanIndustryRivalResourceOrders()
    {
        int nextMonth = GameMonth + 1;
        var auction = CurrentEquipmentAuction;
        var equipment = auction is { Cleared: < 0 } && nextMonth <= auction.Close
            ? ReadRivalEquipmentBids(auction).ToArray() : Array.Empty<IndustryRivalEquipmentOffer>();
        var wafers = nextMonth % 3 == 0 && FrontierWaferSupplyAvailable
            ? ReadRivalWaferBids() : Array.Empty<IndustryRivalWaferBid>();
        if (equipment.Length != 0 || wafers.Length != 0)
            Industry.RivalResourceOrders = new(nextMonth, equipment.Length == 0 ? -1 : auction.Year, equipment, wafers);
    }

    private void ApplyIndustryRivalResourceOrders()
    {
        if (Industry.RivalResourceOrders is not {} orders || orders.EffectiveMonth > GameMonth) return;
        Industry.RivalResourceOrders = null;
        if (orders.EffectiveMonth != GameMonth) return;
        if (orders.Equipment.Length != 0 && CurrentEquipmentAuction is { Cleared: < 0 } auction &&
            auction.Year == orders.AuctionYear && GameMonth <= auction.Close)
            foreach (var offer in orders.Equipment) SubmitRivalEquipmentBid(auction, offer);
        if (orders.Wafers.Length != 0) AwardIndustryWafers(RivalQuarter, orders.Wafers);
    }

    private static void ValidateIndustryRivalResourceOrders(IndustryCampaignData state)
    {
        if (state.RivalResourceOrders is not {} orders) return;
        if (orders.EffectiveMonth != state.LastMonth + 1 || orders.Equipment == null || orders.Wafers == null ||
            (orders.Equipment.Length == 0 ? orders.AuctionYear != -1 : orders.AuctionYear < 0) ||
            orders.Equipment.Any(b => b == null || b.CompanyId < 1 || string.IsNullOrEmpty(b.Company) ||
                EquipmentRuleForRegion(b.Region) == null || b.Tier is < 1 or > 3 || !double.IsFinite(b.Price) || b.Price <= 0) ||
            orders.Equipment.Select(b => b.CompanyId).Distinct().Count() != orders.Equipment.Length ||
            orders.Wafers.Any(b => b == null || string.IsNullOrEmpty(b.Company) || b.Weight is < 0 or > 5) ||
            orders.Wafers.Select(b => b.Company).Distinct(StringComparer.Ordinal).Count() != orders.Wafers.Length ||
            orders.Wafers.Length != 0 && (orders.EffectiveMonth % 3 != 0 || !orders.Wafers.Any(b => b.Company == RivalPlayer)))
            throw new JsonException("Invalid queued competitor resource orders");
    }
}
