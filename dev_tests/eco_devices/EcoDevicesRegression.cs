#if DEBUG
using System;

internal static class EcoDevicesRegression
{
    internal static void Run()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("eco_devices: " + reason);
        }
        int first = GameManager.DeviceAffordableUnits(4, 100, 1000, 500);
        int second = GameManager.DeviceAffordableUnits(3, 200, 600, 500 - first * 100);
        Check(first == 2 && second == 1 && first * 100 + second * 200 <= 500, "shared regional wallet");
        Check(GameManager.DeviceAffordableUnits(1, 100, 100, 99) == 0, "no fractional devices");
        var term = GameManager.DeviceInstitutionNeed(1200, 0, 7);
        var regular = GameManager.DeviceInstitutionNeed(1200, 0, 8);
        Check(term.Business == regular.Business && term.Education > regular.Education, "term demand");
        Check(GameManager.DeviceInstitutionNeed(1200, 1200, 7) == (0d, 0d), "no vacant seats");
        Check(HardwareEntryEconomics.BatchUnits(50, 0, 40, 30) == 30, "cold start limited by supply");
        Check(HardwareEntryEconomics.BatchUnits(50, 50, 40, 30) == 0, "existing stock");
        Check(!HardwareEntryEconomics.Assess(10, 10, 1, 10, 5, 1, 1).Viable, "no unfunded entrant");
        var empty = SiliconSupplyRules.Project(null, 1, 100, 1);
        Check(SiliconSupplyRules.Project(empty, 3, 100, 1).Wafers == 0, "full outage");
        var recovered = SiliconSupplyRules.Project(empty, 3, 100, 0);
        Check(recovered.Wafers == 125 && recovered.IncomingWafers == 0, "restore input buffer");
        var used = SiliconSupplyRules.Consume(recovered, 50, 10, 30m);
        Check(SiliconSupplyRules.Project(used, 3, 100, 0).Wafers == 75, "same month idempotence");
        var line = new EcoFoundryLine(1, "na", 80, 5, 101, 44000m);
        Check(line.Capacity(4, 8) == 0 && line.Capacity(5, 0) == 0, "construction and idle");
        Check((line with { Paid = 0 }).Capacity(5, 8) == 0, "unpaid line");
        var acquired = line with { Owner = 2, Ready = 7, Paid = 26400m };
        Check(acquired.Capacity(6, 8) == 0 && acquired.Capacity(101, 8) == 0, "restart and retirement");
        var device = new IndustryHardwareProduct { Blueprint = new IndustryHardwareBlueprint() };
        IndustryHardwareFactory.QueuePaidLot(device, 7, 2, acquired.Capacity(7, 4), 10, supplierInvoice: 400m);
        IndustryHardwareFactory.Receive(device, 8);
        Check(device.Inventory == 0 && device.InTransit.Count == 1, "in transit");
        IndustryHardwareFactory.Receive(device, 9);
        IndustryHardwareFactory.Receive(device, 9);
        Check(device.Inventory == 40 && device.InTransit.Count == 0, "paid lot recovered once");
    }
}
#endif
