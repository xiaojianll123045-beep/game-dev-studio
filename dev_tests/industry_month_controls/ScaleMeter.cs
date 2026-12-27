using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

internal static class ScaleMeter
{
    private static long elapsed, allocated;
    private static int depth, rivalPhases;
    private static readonly Dictionary<string,long> methods = new(StringComparer.Ordinal);
    internal static void Reset()
    {
        if (depth != 0) throw new InvalidOperationException("Nested Step 6 timer leaked across a month");
        elapsed = allocated = 0; rivalPhases = 0;
    }
    internal static void EndMonth()
    {
        if (depth != 0 || rivalPhases != 1) throw new InvalidOperationException($"Expected one DecideIndustryCompetitorActions phase, found {rivalPhases}");
    }
    internal static long Elapsed => elapsed;
    internal static long Allocated => allocated;
    internal static Scope Enter([System.Runtime.CompilerServices.CallerMemberName] string name = "")
    {
        if (name == "DecideIndustryCompetitorActions") rivalPhases++;
        bool outer = depth++ == 0;
        if (name != "DecideIndustryCompetitorActions" && outer) { depth--; return default; }
        return new(outer, name);
    }
    internal readonly struct Scope : IDisposable
    {
        private readonly bool outer;
        private readonly string name;
        private readonly long start;
        private readonly long allocationStart;
        internal Scope(bool outer, string name)
        {
            this.outer = outer;
            this.name = name;
            allocationStart = outer ? GC.GetAllocatedBytesForCurrentThread() : 0;
            start = Stopwatch.GetTimestamp();
        }
        public void Dispose()
        {
            if (name == null) return;
            long duration = Stopwatch.GetTimestamp() - start;
            if (--depth == 0 && outer)
            {
                elapsed += duration;
                allocated += GC.GetAllocatedBytesForCurrentThread() - allocationStart;
            }
            methods[name] = methods.GetValueOrDefault(name) + duration;
        }
    }
    internal static object Stages => methods.Select(pair => new {name=pair.Key, totalUs=pair.Value*1e6/Stopwatch.Frequency}).OrderByDescending(x=>x.totalUs).ToArray();
}
