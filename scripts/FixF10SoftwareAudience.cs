using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record FixF10DeviceSpecs(double Performance, double MemoryMb)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string B06HardwareId { get; init; }
}
internal sealed record FixF10SoftwareUsers(double Active, double AcquisitionMonthTotal)
{
    internal int MonthsUsed(int month) => Active > 0 ? Math.Max(0, (int)(month - AcquisitionMonthTotal / Active)) : 0;
}

public partial class GameManager
{
    private static string FixF10HardwareRoot(string id) => id.EndsWith("/cut", StringComparison.Ordinal) ? id[..^4] : id;

    private double FixF10SaleMemory(IndustryHardwareSystemSale sale)
    {
        if (sale.MemoryMb is double recorded) return recorded;
        string id = FixF10HardwareRoot(sale.HardwareId);
        var own = Hardware.Products.Find(p => RivalHardwareId(p) == id);
        if (own != null) return HardwareEngineeringStack.MemoryMb(own.Blueprint);
        foreach (var firm in MarketRivals.Firms)
            foreach (int quarter in firm.ShippedModels.Keys)
                if (RivalMarketModelId(firm.Name, quarter) == id)
                    return HardwareEngineeringStack.MemoryMb(RivalModelBlueprint(firm, quarter));
        return 0;
    }

    private bool FixF10MeetsHardware(SoftwareLinePlan plan, IndustryHardwareSystemSale sale) =>
        sale.Performance >= plan.MinimumPerformance && (plan.MinimumMemoryMb == 0 || FixF10SaleMemory(sale) >= plan.MinimumMemoryMb);

    internal double FixF10ConnectedShare(string region, int month)
    {
        if (HasIndustryCampaign) return InternetProductReach(region, month, InternetUse.Interactive).ConnectedDeviceShare;
        var data = OpeningSnapshot?.Area(region).Data;
        double opening = Math.Clamp((data?.GetValueOrDefault("Internet")?.Value ?? 0) / 100, 0, 1);
        if (!SoftwareCategoryReady(SoftwareCategory.Communications)) return 0;
        // The opening fixed-phone line count is only a capacity proxy, not a count of online devices.
        // A provisional 10% line-attachment ceiling models dial-up after usable modem/network evidence.
        double lines = Math.Clamp((data?.GetValueOrDefault("FixedTelephone")?.Value ?? 0) / 100, 0, 1);
        int? networkMonth = null;
        foreach (string tech in new[] { "computer.modem", "network.fixed_broadband" })
            if (WorldTechnology.IsAvailable(tech) && WorldTechnology.FirstEvidence(tech) is { } fact)
            {
                int usable = fact.Kind == WorldTechEvidenceKind.Snapshot ? 0 : fact.Month ?? 0;
                if (usable <= month) networkMonth = Math.Min(networkMonth ?? usable, usable);
            }
        double dialup = networkMonth is int first ? .10 * lines * (1 - Math.Exp(-(month - first + 1) / 36d)) : 0;
        return Math.Max(opening, dialup); // Shares overlap; never add two accounts for the same connected device.
    }

    internal (double Devices, double NewDevices, string BlockReason) PreviewSoftwareHardware(SoftwareProject plan,
        string region, double performance, double memoryMb)
    {
        if (plan?.ProductLine is not { } line || !RegionalMarket.Regions.Contains(region) ||
            !double.IsFinite(performance) || performance < 0 || !double.IsFinite(memoryMb) || memoryMb < 0)
            return (0, 0, Loc.Tr("software.line.invalid_plan"));
        var devices = B04RegionalSoftwareDevices(region, GameMonth, readMemory: memoryMb > 0).Where(row =>
            row.B04Performance >= performance && row.B04MemoryMb >= memoryMb &&
            line.Targets.Any(target => EcosystemDevelopmentCanReach(target, row, GameMonth))).ToArray();
        return (devices.Sum(row => row.B04Active), devices.Sum(row => row.B04New), null);
    }

    internal bool TrySetSoftwareHardware(SoftwareProject plan, double performance, double memoryMb)
    {
        if (plan?.LaunchDay != 0 || _software.Current == plan || _side.Shelf.Contains(plan) || _side.Jobs.Any(j => j.ProductPlan == plan) ||
            PreviewSoftwareHardware(plan, HomeRegion, performance, memoryMb).BlockReason != null) return false;
        plan.ProductLine.MinimumPerformance = performance;
        plan.ProductLine.MinimumMemoryMb = memoryMb;
        return true;
    }
}
