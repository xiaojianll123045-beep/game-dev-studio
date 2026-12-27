using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record B04SoftwareDevice(string B04Region, SoftwareSystemSupport B04System, MarketDeviceForm B04Form,
    double B04Active, long B04New, double B04Performance, double B04MemoryMb)
{
    internal string B06HardwareId { get; init; }
}

public partial class GameManager
{
    private IEnumerable<B04SoftwareDevice> B04OpeningSoftwareDevices(string region, int month)
    {
        var annualOs = WorldAnnualOsQueries.For(AnnualHistory?.Snapshot);
        foreach (var platform in new[] { Platform.PC, Platform.Console, Platform.Mobile })
        foreach (var cohort in B04OpeningGameDevices(region, platform, month, b04SplitVintages: true))
        {
            if (cohort.System == null || !TechAvailability.IsSystemAvailable(cohort.System)) continue;
            var form = GameDeviceForm(platform);
            int vintage = _calendar.HistoryMonth(cohort.B04PurchaseMonth ?? cohort.LaunchMonth);
            int generation = Math.Clamp(1 + IndustryTechnologyState.HistoricalWallCount(vintage), 1, 8);
            double performance = IndustryTechnologyState.HistoryAt(vintage);
            if (form == MarketDeviceForm.Console && FixF01SdkBalance.Settings.HistoricalModels.TryGetValue(cohort.System, out var model))
                performance = model.Compute;
            yield return new(region, new(cohort.System, cohort.Major), form, cohort.Units, 0, performance,
                IndustryTechnologyState.GenerationMemoryKB(generation) / 1024)
            { B06HardwareId = annualOs?.FindComputer(cohort.Hardware)?.Id };
        }
    }

    private B04SoftwareDevice B04TrackedSoftwareDevice(IndustryHardwareSystemSale sale, int month, bool readMemory)
    {
        var install = sale.InstallAt(month);
        var form = MarketForm(sale.Form);
        double active = sale.Units * MarketDeviceLife.Retention(form, 0, month - sale.Month);
        long added = install.Month == month ? Math.Min(sale.Units, (long)Math.Ceiling(active)) : 0;
        return new(sale.Region, new(install.SystemId, install.MajorVersion), form, active, added,
            sale.Performance, readMemory ? FixF10SaleMemory(sale) : 0)
        { B06HardwareId = FixF10HardwareRoot(sale.HardwareId) };
    }

    private IEnumerable<B04SoftwareDevice> B04RegionalSoftwareDevices(string region, int month, bool readMemory) =>
        B04OpeningSoftwareDevices(region, month).Concat(HardwareDevelopment.HardwareSystemSales
            .Where(sale => sale.Region == region && sale.Month <= month).Select(sale => B04TrackedSoftwareDevice(sale, month, readMemory)));
}
