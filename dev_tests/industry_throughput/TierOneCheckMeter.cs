#if INDUSTRY_TIER1_ASSERT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

internal sealed class TierOneCheckMeter
{
    private int monthlyCalls, terminalCalls, occupiedMonths, terminalCompanies;
    private long companyMonths, terminalVouchers, monthlyTicks, terminalTicks, monthlyBytes, terminalBytes;

    internal void Check(GameManager game, ulong seed, string output, bool terminal = false)
    {
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        List<TierOneInvariant> rows;
        try
        {
            rows = terminal ? game.AssertTierOneInvariants(true) : game.AssertTierOneInvariants();
        }
        catch (Exception error)
        {
            var failure = new { seed, month = game.GameMonth, terminal, error = error.ToString(),
                elapsedUs = Microseconds(Stopwatch.GetTimestamp() - start), bytes = GC.GetAllocatedBytesForCurrentThread() - allocated,
                completed = Snapshot() };
            File.WriteAllText(Path.Combine(output, "tier1-failure.json"), JsonSerializer.Serialize(failure));
            throw new InvalidOperationException($"T1 assertion failed at seed {seed}, month {game.GameMonth}, terminal={terminal}", error);
        }
        long ticks = Stopwatch.GetTimestamp() - start;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (terminal)
        {
            terminalCalls++;
            terminalTicks += ticks;
            terminalBytes += bytes;
            terminalCompanies = rows.Count;
            foreach (var row in rows) terminalVouchers += row.Vouchers;
        }
        else
        {
            monthlyCalls++;
            monthlyTicks += ticks;
            monthlyBytes += bytes;
            companyMonths += rows.Count;
            if (rows.Count > 0) occupiedMonths++;
        }
    }

    private static double Microseconds(long ticks) => ticks * 1e6 / Stopwatch.Frequency;
    internal object Snapshot() => new { monthlyCalls, companyMonths, occupiedMonths,
        monthlyUs = Microseconds(monthlyTicks), monthlyBytes, terminalCalls, terminalCompanies,
        terminalVouchers, terminalUs = Microseconds(terminalTicks), terminalBytes };
}
#endif
