using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static string EquipmentRecipient(HardwareEquipmentBid bid) => bid.Recipient;

    private HardwareEquipmentBid LatestFactoryReceipt(List<IndustryHardwareLine> lines) => lines.Count == 0 ? null :
        Engineering.EquipmentAuctions.SelectMany(a => a.Bids).Where(b => b.InstalledLineId > 0 &&
            lines.Any(l => l.CapitalId == b.InstalledLineId)).MaxBy(b => b.Installed);

    // Packaging can extend a line at the contract site. A second wafer tool always adds physical capacity.
    private IndustryHardwareLine EquipmentInstallationLine(List<IndustryHardwareLine> lines, HardwareEquipmentBid bid)
    {
        if (bid.Tier == 3) {
            var localIds = Engineering.EquipmentAuctions.SelectMany(a => a.Bids).Where(b => b.InstalledLineId > 0 && b.Region == bid.Region)
                .Select(b => b.InstalledLineId).ToHashSet();
            var line = lines.Where(l => l.Process < 8 && localIds.Contains(l.CapitalId)).MaxBy(l => l.Process);
            if (line != null) return line;
        }
        return new() { CapitalId = checked(Kernel.Finance.LastLineId + 1), Process = HardwareLimits.Process, PreAuctionRivalCharge = 0 };
    }

    private void InstallOnFactoryLine(List<IndustryHardwareLine> lines, IndustryHardwareLine line, HardwareEquipmentBid bid)
    {
        if (lines.Contains(line)) {
            line.PreAuctionRivalCharge ??= line.Depreciation;
            line.Process = Math.Min(8, Math.Max(HardwareLimits.Process, line.Process + 1));
        } else {
            Kernel.Finance.LastLineId = line.CapitalId;
            lines.Add(line);
        }
        bid.InstalledLineId = line.CapitalId;
    }

    private bool CommissionPlayerEquipment(HardwareEquipmentBid bid)
    {
        if (bid.DivisionOrder || bid.Result != EquipmentBidResult.Delivered || EquipmentRecipient(bid) != RivalPlayer ||
            EquipmentDeliveryBlocked(bid) || !OpenEquipmentOrders(RivalPlayer).Contains(bid)) return false;
        double cost = HardwareEngineeringBalance.At("capex", bid.Tier);
        float before = _res.Money;
        if (before - (float)cost >= before) return false;
        // Player-originated upgrades use the existing fab tier. Extra tools and acquired contracts have a physical line.
        var line = bid.Buyer != RivalPlayer || bid.Tier <= Engineering.InstalledTier ? EquipmentInstallationLine(Hardware.Lines, bid) : null;
        if (!SpendEquipment(cost, line?.CapitalId ?? -bid.Tier, bid.Tier == 3 ? IndustryKernelAssetKind.Packaging : IndustryKernelAssetKind.Equipment)) return false;
        if (line != null) InstallOnFactoryLine(Hardware.Lines, line, bid);
        if (bid.Buyer != RivalPlayer) bid.Successor = RivalPlayer;
        Engineering.InstalledTier = Math.Max(Engineering.InstalledTier, bid.Tier);
        FinishEquipmentInstallation(bid, (double)before - _res.Money);
        IndustryMonthlyDepreciation = (float)IndustryHardwareMonthlyDepreciation;
        return true;
    }
}
