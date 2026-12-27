using System.Linq;

public partial class GameManager
{
    private bool BaseStationTechnologyReady(int architecture) => WorldTechnology.IsAvailable("device.BaseStation") || EraOnline ||
        architecture >= 2 && WorldTechnology.IsAvailable("wide");

    private bool BaseStationInfrastructureReady(IndustryHardwareBlueprint blueprint) =>
        blueprint.Form != IndustryDevice.BaseStation || BaseStationTechnologyReady(blueprint.Architecture);

    private bool IndustryCommercialEdition(IndustryHardwareBlueprint blueprint) =>
        HasIndustryCampaign && (blueprint.Workstation || blueprint.Form == IndustryDevice.BaseStation);

    private IndustryHardwareQuote IndustryCommercialQuote(IndustryHardwareBlueprint blueprint, IndustryHardwareQuote quote)
    {
        if (!IndustryCommercialEdition(blueprint)) return quote;
        // Commercial buyers pay the existing novelty premium until the market has a comparable product.
        bool earlyNetwork = blueprint.Form == IndustryDevice.BaseStation && EraOnline &&
            !WorldTechnology.IsAvailable("device.BaseStation");
        bool earlyChip = blueprint.Architecture > 1 && !MarketRivals.Firms.Any(firm =>
            firm.ShippedModels.Any(pair => pair.Value is { Players: > 0, FirstShipment: >= 0 } sale &&
                sale.FirstShipment <= GameMonth && firm.ModelBlueprints.TryGetValue(pair.Key, out var shipped) &&
                shipped.Architecture >= blueprint.Architecture));
        return earlyNetwork || earlyChip ? quote with { Retail = quote.Retail * 1.25 } : quote;
    }
}
