using System;
using System.Linq;

public sealed record F24EquipmentExportQuote(string Source, string Destination, int Tier, bool Available,
    string Reason, decimal PermitFee, int PermitMonths, int CustomsMonths);

public partial class GameManager
{
    public F24EquipmentExportQuote PreviewEquipmentExport(string source, string destination, int tier)
    {
        if (!HasIndustryCampaign || EquipmentRuleForRegion(source) == null ||
            EquipmentRuleForRegion(destination) == null || tier is < 1 or > 3)
            return new(source, destination, tier, false, Loc.Tr("world_economy.pressure.Invalid"), 0, 0, 0);
        return QuoteEquipmentExport(source, destination, tier, IndustryYear, EngineeringTradeRisk(destination));
    }

    private static F24EquipmentExportQuote QuoteEquipmentExport(string source, string destination, int tier, int year, double customsRisk)
    {
        string sourcePolicy = EconomicRegionCatalog.LegacyId(source);
        string destinationPolicy = EconomicRegionCatalog.LegacyId(destination);
        // Inherit the applicable legacy controls while keeping the actual locations on the route.
        var policy = source == destination ? null : FixF24Regulation.Rules.EquipmentSourceControls
            .Where(r => (r.Source == source || r.Source == sourcePolicy) &&
                (r.Destination == destination || r.Destination == destinationPolicy) && tier >= r.MinimumTier && year >= r.From)
            .OrderByDescending(r => r.From).ThenByDescending(r => r.Source == source)
            .ThenByDescending(r => r.Destination == destination).FirstOrDefault();
        bool available = policy?.Denied != true;
        int customs = source == destination ? 0 : (int)Math.Round(ToolRules.CustomsMonthsAtBlock *
            Math.Max(0, customsRisk - ToolRules.ReferenceRisk) / (ToolRules.BlockRisk - ToolRules.ReferenceRisk));
        return new(source, destination, tier, available, available ? "" : Loc.Tr("fix.f24.export.denied"),
            available ? policy?.PermitCost ?? 0 : 0, available ? policy?.PermitMonths ?? 0 : 0, customs);
    }

    private F24EquipmentExportQuote BestEquipmentRoute(string region, int tier) => EquipmentSources(tier)
        .Select(source => PreviewEquipmentExport(source, region, tier)).OrderByDescending(q => q.Available)
        .ThenBy(q => q.PermitMonths + q.CustomsMonths).ThenBy(q => q.PermitFee).First();

    private static string[] EquipmentSources(int tier) => tier == 3 ? new[] { "NA", "EU" } : new[] { "NA", "EU", "EA" };

    private F24EquipmentExportQuote EquipmentRoute(HardwareEquipmentBid bid) =>
        PreviewEquipmentExport(bid.SourceRegion ?? "NA", bid.Region, bid.Tier);

    private bool EquipmentDeliveryBlocked(HardwareEquipmentBid bid)
    {
        if (bid.Result != EquipmentBidResult.InTransit) return false;
        var quote = EquipmentRoute(bid);
        return !quote.Available || quote.PermitMonths > 0 && !bid.ExportPermit;
    }

    private bool BuyEquipmentPermit(HardwareEquipmentBid bid, F24EquipmentExportQuote quote)
    {
        if (quote.PermitFee > 0 && !PayF24CorporateCost(bid.Buyer, quote.PermitFee, "equipment_export_permit")) return false;
        bid.ExportPermit = quote.PermitMonths > 0;
        return true;
    }

    public bool TrySubmitEquipmentWithExportRoute(decimal price, string source, int divisionTier = 0)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || price < 0 || divisionTier is < 0 or > 3) return false;
        int tier = divisionTier > 0 ? divisionTier : Math.Max(1, Engineering.InstalledTier + 1);
        if (!EquipmentSources(tier).Contains(source) || !PreviewEquipmentExport(source, EngineeringFabRegion, tier).Available) return false;
        return SubmitEquipmentBid((double)price, divisionTier, source);
    }

    private bool PayF24CorporateCost(string company, decimal amount, string reason)
    {
        if (amount == 0) return true;
        if (PlayerPressureId(company)) return _res.PostExactCorporateCash(-amount, "corporate_investment", reason);
        var studio = PressureStudio(company);
        if (studio == null || studio.Wallet.Available < amount) return false;
        studio.PostCash(-(double)amount, StudioCashKind.Expense, reason, exact: -amount);
        return true;
    }
}
