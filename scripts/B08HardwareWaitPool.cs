using System;
using System.Collections.Generic;

public sealed record B08HardwareStockouts(int Month, int Units);

public partial class IndustryCampaignData
{
    public Dictionary<int, B08HardwareStockouts> B08HardwareWaitPool { get; set; } = new();
    public Dictionary<int, B08HardwareStockouts> B08PeripheralWaitPool { get; set; } = new();
}

public partial class GameManager
{
    private void B08RecordHardwareStockout(int segment, int units, IndustryHardwareBlueprint board)
    {
        if (segment == 0 || units <= 0) return;
        var pool = segment == 4 ? Industry.B08PeripheralWaitPool : Industry.B08HardwareWaitPool;
        int key = segment == 4 ? board.F13PeripheralTarget : segment;
        int current = pool.GetValueOrDefault(key) is { } last && last.Month == GameMonth ? last.Units : 0;
        pool[key] = new(GameMonth, (int)Math.Min(int.MaxValue, (long)current + units));
    }

    private int B08RetainedStockouts(B08HardwareStockouts row) => row?.Month == GameMonth - 1
        ? (int)(row.Units * HardwareEngineeringBalance.Get("f13StockoutReturn")) : 0;

    private IndustryHardwareMarket B08ReturnHardwareStockouts(int segment, IndustryHardwareMarket market)
    {
        if (segment is 0 or 4) return market;
        int buyers = B08RetainedStockouts(Industry.B08HardwareWaitPool.GetValueOrDefault(segment));
        if (buyers == 0) return market;
        long pool = (long)market.PerformancePool + market.ExperiencePool;
        int performance = pool == 0 ? buyers / 2 : (int)((double)buyers * market.PerformancePool / pool);
        return market with {
            PerformancePool = (int)Math.Min(int.MaxValue, (long)market.PerformancePool + performance),
            ExperiencePool = (int)Math.Min(int.MaxValue, (long)market.ExperiencePool + buyers - performance)
        };
    }
}
