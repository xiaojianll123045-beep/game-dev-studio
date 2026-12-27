using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static string PlayerHardwareShipmentReceiptId(int productId) =>
        FormattableString.Invariant($"hardware.shipment/{productId}");

    // The same qualified installed features, medium and form are evidence for either seller.
    // Iterate in dependency order so one shipment can establish several related technologies.
    private static IEnumerable<string> ShippedHardwareTechnologies(IndustryHardwareBlueprint board)
    {
        var installed = HardwareEngineeringStack.Supported(board, board.Plugins);
        foreach (var node in HardwareEngineeringBalance.Nodes.Value)
            if (installed.HasFlag(node.Flag)) yield return "os." + node.Id;
        if (board.Risc) yield return "risc";
        if (board.Asic) yield return "asic";
        if (board.Chiplet) {
            var die = HardwareEngineeringPhysics.Areas(board);
            double area = die.Fixed + die.Repairable * (1 + .05 * board.SpareGroups);
            if (HardwareEngineeringPhysics.RequiredTiles(area) > 1) yield return "chiplets";
        }
        yield return "media." + board.Medium;
        yield return "device." + board.Form;
    }

    private const string HardwareShipmentSource = "shipped_product";

    private static void RecordShippedHardwareEvidence(WorldTechState state, IndustryHardwareBlueprint board,
        string company, int month, string receipt, double? productionGrade = null)
    {
        foreach (var tech in ShippedHardwareTechnologies(board)) {
            if (state.Receipt(tech, receipt) != null) continue;
            var definition = WorldTechCatalog.BuiltIn.Find(tech);
            if (definition == null || !definition.Prerequisites.All(id => state.IsAvailable(id) &&
                (state.FirstEvidence(id)?.Month is not int discovered || discovered <= month))) continue;
            state.Record(new(tech, company, WorldTechEvidenceKind.Actual, HardwareShipmentSource, month, receipt,
                RestorationGrade: productionGrade is < 1 ? productionGrade : null));
        }
    }

    private static void RecordPlayerFirstHardwareShipmentEvidence(WorldTechState state, IndustryHardwareProduct product, int month) =>
        RecordShippedHardwareEvidence(state, product.Blueprint, PlayerTechCompany, month,
            PlayerHardwareShipmentReceiptId(product.Id), product.TechRestorationGrade);

    private static void RestorePlayerHardwareShipmentEvidence(IndustryCampaignData data, WorldTechState state, int month)
    {
        foreach (var product in data.Hardware.Products.OrderBy(p => p.FirstSale?.Month).ThenBy(p => p.Id)) {
            if (product.FirstSale is not { Units: > 0, Month: >= 0 } sale || sale.Month < product.LaunchMonth ||
                sale.Month > month || sale.Units > product.ShippedUnits) continue;

            var board = product.Blueprint;
            if (data.Archive.Devices.TryGetValue(product.Id, out var archived)) {
                // The archive captures the sold mask. A mismatched receipt cannot prove this first sale.
                if (archived.Month != sale.Month || archived.Units != sale.Units || archived.Name != product.Name) continue;
                board = archived.Design;
            }
            if (!ValidHardwareBlueprint(board)) continue;
            RecordShippedHardwareEvidence(state, board, PlayerTechCompany, sale.Month,
                PlayerHardwareShipmentReceiptId(product.Id), product.TechRestorationGrade);
        }
    }
}
