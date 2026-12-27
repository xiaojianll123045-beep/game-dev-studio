#if DEBUG
using System;

// Use the former hot paths in the same diagnostic binary and career scene.
internal static class MonthTiming
{
    internal static readonly bool UseBaseline = Environment.GetEnvironmentVariable("DSH_MONTH_TIMING_BASELINE") == "1";
}
#endif
