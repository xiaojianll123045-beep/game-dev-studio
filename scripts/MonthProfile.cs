using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

internal static class MonthProfile
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetThreadTimes(IntPtr thread, out long created, out long exited, out long kernel, out long user);

    internal readonly struct Sample : IDisposable
    {
        private readonly int index;
        private readonly long ticks, bytes, cpu;
        internal Sample(int index)
        {
            this.index = index;
            ticks = Stopwatch.GetTimestamp();
            cpu = ThreadTime();
            bytes = GC.GetAllocatedBytesForCurrentThread();
        }
        public void Dispose()
        {
            allocated[index] += GC.GetAllocatedBytesForCurrentThread() - bytes;
            processor[index] += ThreadTime() - cpu;
            elapsed[index] += Stopwatch.GetTimestamp() - ticks;
        }
    }
    private static long ThreadTime()
    {
        if (!GetThreadTimes(new IntPtr(-2), out _, out _, out long kernel, out long user))
            throw new System.ComponentModel.Win32Exception();
        return kernel + user;
    }
    private static readonly string[] names = { "close", "undo", "businessDays", "industry", "macro", "production", "market", "finance", "organization", "rivals", "chronicle" };
    private static readonly long[] elapsed = new long[names.Length], allocated = new long[names.Length], processor = new long[names.Length];
    internal static Sample Measure(int index) => new(index);
    internal static void Write(TextWriter output, int month)
    {
        for (int i=0; i<names.Length; ++i)
            output.WriteLine(FormattableString.Invariant($"{month}\t{names[i]}\t{elapsed[i]*1e6/Stopwatch.Frequency:F2}\t{processor[i]/10d:F1}\t{allocated[i]}"));
        Array.Clear(elapsed); Array.Clear(processor); Array.Clear(allocated);
    }
}
