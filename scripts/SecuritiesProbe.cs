using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

internal static class SecuritiesProbe
{
    private static long start, allocation;
    internal static ulong? RngState;
    internal static long roster, market, commitments, investors, decision;
    private static readonly StreamWriter Output = new(Environment.GetEnvironmentVariable("SECURITIES_PROBE_PATH")) { AutoFlush = true };

    internal static void Begin()
    {
        RngState = null;
        roster = market = commitments = investors = decision = 0;
        allocation = GC.GetAllocatedBytesForCurrentThread();
        start = Stopwatch.GetTimestamp();
    }

    internal static void End(int month, IndustryStudioSecuritiesOrders orders)
    {
        long elapsed = Stopwatch.GetTimestamp() - start;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocation;
        Output.WriteLine(JsonSerializer.Serialize(new { month, elapsed, bytes, rng = RngState, orders,
            roster, market, commitments, investors, decision, frequency = Stopwatch.Frequency }));
    }
}
