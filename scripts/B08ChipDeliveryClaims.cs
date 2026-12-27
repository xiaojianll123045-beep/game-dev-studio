using System;
using System.Linq;

public partial class GameManager
{
    private void B08CloseChipDeliveryClaims(IndustryChipOrder[] orders, int firstSale)
    {
        var receipts = HardwareDevelopment.LastSupply.ToDictionary(r => r.OrderId, StringComparer.Ordinal);
        var covers = HardwareDevelopment.ChipSales.Skip(firstSale).ToDictionary(s => s.OrderId, StringComparer.Ordinal);
        var spotOrders = orders.Where(order => order.Priority != IndustryChipAllocationPriority.Contract && covers.ContainsKey(order.Id)).ToArray();
        var remaining = covers.ToDictionary(pair => pair.Key, pair => pair.Value.Units, StringComparer.Ordinal);
        foreach (var order in orders) {
            if (order.Priority != IndustryChipAllocationPriority.Contract || !receipts.TryGetValue(order.Id, out var receipt) ||
                receipt.SupplierId == null || receipt.SupplierId == order.BuyerId ||
                receipt.Status is not (IndustryChipSupplyStatus.CapacityCut or IndustryChipSupplyStatus.Unavailable)) continue;
            int missing = Math.Min(order.ContractUnits, order.Units) - receipt.Delivered;
            if (missing <= 0) continue;
            var terms = HardwareDevelopment.ChipAgreements.Find(a => a.ChipId == order.ChipId && a.BuyerId == order.BuyerId &&
                a.StartMonth <= order.DeliveryMonth && order.DeliveryMonth < a.EndMonth);
            double credit = missing * order.UnitPrice * Math.Clamp(terms?.B08ShortfallCreditShare ?? 0, 0, 1);
            string allocation = order.AllocationId ?? order.Id;
            double loss = 0;
            foreach (var spot in spotOrders.Where(spot => spot.BuyerId == order.BuyerId && spot.ChipId == order.ChipId && !spot.B08CutChip &&
                (spot.AllocationId ?? spot.Id) == allocation)) {
                if (missing <= 0) break;
                int covered = Math.Min(missing, remaining[spot.Id]);
                loss += B08CoverDamages(covered, order.UnitPrice, covers[spot.Id].Revenue / covers[spot.Id].Units);
                remaining[spot.Id] -= covered;
                missing -= covered;
            }
            double claim = Math.Max(credit, loss);
            if (claim > 0) RecordFoundryDeliveryClaim(order.BuyerId, receipt.SupplierId, $"chip/{order.Id}", claim);
        }
    }

    private static double B08CoverDamages(int units, double agreed, double paid) => units * Math.Max(0, paid - agreed);
}
