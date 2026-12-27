using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

// Snapshot and commit belong to the caller on the simulation thread. A failed batch never publishes its array.
internal static class EcoMonthBatch
{
    internal static TResult[] Map<TInput,TResult>(string stage, TInput[] snapshot, Func<TInput,TResult> compute, int minimum = 64)
    {
        int count = snapshot.Length;
        if (count == 0) return Array.Empty<TResult>();
        int limit = Math.Min(Environment.ProcessorCount, 8);
        if (int.TryParse(Environment.GetEnvironmentVariable("ECO_BATCH_WORKERS"), out int requested))
            limit = Math.Clamp(requested, 1, limit);
        if (count < Math.Max(2, minimum) || Environment.GetEnvironmentVariable("ECO_SINGLE_THREAD") == "1") limit = 1;
        int workers = Math.Min(count, limit);
        var result = new TResult[count];
        bool trace = Environment.GetEnvironmentVariable("ECO_BATCH_TRACE") == "1";
        long start = trace ? Stopwatch.GetTimestamp() : 0;
        int active = 0, peak = 0;
        void Run(int part)
        {
            int lo = (int)((long)count * part / workers);
            int hi = (int)((long)count * (part + 1) / workers);
            if (trace) {
                int current = Interlocked.Increment(ref active);
                int prior;
                while (current > (prior = Volatile.Read(ref peak)) && Interlocked.CompareExchange(ref peak, current, prior) != prior) { }
            }
            try { for (int i = lo; i < hi; i++) result[i] = compute(snapshot[i]); }
            finally { if (trace) Interlocked.Decrement(ref active); }
        }
        if (workers == 1) Run(0);
        else Parallel.For(0, workers, new ParallelOptions { MaxDegreeOfParallelism = workers, TaskScheduler = TaskScheduler.Default }, Run);
        if (trace) Godot.GD.Print(FormattableString.Invariant($"ECO_BATCH stage={stage} count={count} workers={workers} peak={peak} ms={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F3}"));
        return result;
    }
}
