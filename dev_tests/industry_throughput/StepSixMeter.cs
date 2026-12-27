#if INDUSTRY_STEP6
using System;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

internal static partial class StepSixMeter
{
    private static readonly long[] ticks, bytes, calls;
    private static int depth, allocatedMonths, allocatedFullMonths, months;
    private static long totalTicks, totalBytes, fullBytes, maxMonthBytes, maxFullBytes, monthStartBytes;
    private static bool measuring;

    static StepSixMeter()
    {
        ticks = new long[Names.Length];
        bytes = new long[Names.Length];
        calls = new long[Names.Length];
    }

    internal static void Reset()
    {
        Array.Clear(ticks); Array.Clear(bytes); Array.Clear(calls);
        depth = allocatedMonths = allocatedFullMonths = months = 0;
        totalTicks = totalBytes = fullBytes = maxMonthBytes = maxFullBytes = 0;
        measuring = false;
    }

    internal static void BeginMonth()
    {
        monthStartBytes = totalBytes;
        measuring = true;
    }

    internal static void EndMonth(long allocated)
    {
        measuring = false;
        if (depth != 0) throw new InvalidOperationException("Unclosed Step 6 scope");
        months++;
        long step = totalBytes - monthStartBytes;
        if (step != 0) allocatedMonths++;
        if (allocated != 0) allocatedFullMonths++;
        fullBytes += allocated;
        maxMonthBytes = Math.Max(maxMonthBytes, step);
        maxFullBytes = Math.Max(maxFullBytes, allocated);
    }

    internal static Sample Enter(int index) => measuring ? new Sample(index) : default;

    internal readonly struct Sample : IDisposable
    {
        private readonly int slot;
        private readonly long startTicks, startBytes;
        internal Sample(int index)
        {
            slot = index + 1;
            depth++;
            startBytes = GC.GetAllocatedBytesForCurrentThread();
            startTicks = Stopwatch.GetTimestamp();
        }
        public void Dispose()
        {
            if (slot == 0) return;
            long duration = Stopwatch.GetTimestamp() - startTicks;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - startBytes;
            ticks[slot-1] += duration;
            bytes[slot-1] += allocated;
            calls[slot-1]++;
            if (--depth == 0) { totalTicks += duration; totalBytes += allocated; }
        }
    }

    internal static object Snapshot(byte[] canonical, ulong seed, int peakRelations, int peakFirms, bool playerBid)
    {
        if (months != 600) throw new InvalidOperationException("Incomplete Step 6 sample");
        using var doc = JsonDocument.Parse(canonical);
        var root = doc.RootElement;
        var campaign = root.GetProperty("industryCampaign");
        var rivals = campaign.GetProperty("Rivals");
        var strategies = campaign.GetProperty("Competitors");
        if (strategies.GetProperty("Month").GetInt32() != months) throw new InvalidOperationException("AI did not settle month 600");
        var auctions = campaign.GetProperty("Hardware").GetProperty("Engineering").GetProperty("EquipmentAuctions");
        var wars = campaign.GetProperty("Crisis").GetProperty("Standards");
        var firms = root.GetProperty("competitors");
        var pipeline = root.GetProperty("rivalPipeline");
        // Fields already have the production canonical key and array order.
        var diplomacy = campaign.GetProperty("Diplomacy");
        var court = campaign.GetProperty("Liquidation");
        var lots = court.GetProperty("Auctions");
        var population = campaign.GetProperty("Population");
        var competitorState = new[] { firms, pipeline, rivals, strategies, auctions, wars, campaign.GetProperty("Empire").GetProperty("Cases"),
            population, diplomacy, court, campaign.GetProperty("Intelligence"), campaign.GetProperty("CompetitorBoards"), campaign.GetProperty("CompanyRegister") };
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(competitorState)));
        return new { seed, competitorHash=hash, months, stepUs=totalTicks*1e6/Stopwatch.Frequency/months,
            totalBytes, allocatedMonths, maxMonthBytes, fullBytes, allocatedFullMonths, maxFullBytes,
            studios=firms.GetArrayLength(), strategyFirms=strategies.GetProperty("Firms").GetArrayLength(),
            diplomacyQuarter=diplomacy.GetProperty("Quarter").GetInt32(), populationMonth=population.GetProperty("Month").GetInt32(),
            relationSlots=diplomacy.GetProperty("Relations").GetArrayLength(),
            activeRelations=diplomacy.GetProperty("Relations").EnumerateArray().Count(r=>r.ValueKind==JsonValueKind.Object),
            peakRelations, peakFirms, playerBid,
            courtMonth=court.GetProperty("Month").GetInt32(), courtLots=lots.GetArrayLength(),
            courtSold=lots.EnumerateArray().Count(a=>a.GetProperty("Result").GetInt32()==(int)CompetitorLotResult.Sold),
            courtBids=lots.EnumerateArray().Sum(a=>a.GetProperty("Bids").EnumerateObject().Count()),
            equipmentCleared=auctions.EnumerateArray().Count(a=>a.GetProperty("Cleared").GetInt32()>=0),
            equipmentBids=auctions.EnumerateArray().Sum(a=>a.GetProperty("Bids").GetArrayLength()),
            standardsOpened=wars.GetArrayLength(), standardsDecided=wars.EnumerateArray().Count(w=>w.GetProperty("Result").GetString().Length>0),
            stages=Names.Select((name,i)=>new {name, us=ticks[i]*1e6/Stopwatch.Frequency/months, bytes=bytes[i], calls=calls[i]}).ToArray() };
    }
}
// Compile this access only in the isolated measured build. All property reads occur outside timed scopes.
public partial class GameManager
{
    internal (int Relations, int Firms) StepSixCoverage()
    {
        int pairs = 0;
        foreach (var relation in Industry.Diplomacy.Relations) if (relation != null) pairs++;
        return (pairs, Industry.Competitors.Firms.Count);
    }
    internal bool StepSixEquipmentBid() => SubmitEquipmentBid(EquipmentReserve);
}
#endif
