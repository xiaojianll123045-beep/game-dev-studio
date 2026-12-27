using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

public partial class GameManager
{
#if DEBUG
    private static readonly bool RivalToolPlanReference = Environment.GetEnvironmentVariable("ECO_RIVAL_TOOL_PLAN_REFERENCE") == "1";
    private static readonly bool RivalToolPlanTrace = Environment.GetEnvironmentVariable("ECO_RIVAL_TOOL_PLAN_TIMING") == "1";
    internal static Action<FormattableString> RivalToolPlanSample;
    private int _toolTimingMonth = -1, _toolTimingCompanies;
    private readonly Dictionary<string, (int Calls, long Ticks)> _toolTimingTotals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _toolAnnualCounts = new(StringComparer.Ordinal);
#endif
    private RivalToolPlanTiming RivalToolRouteTiming { get; set; }

#if DEBUG
    private void PublishRivalToolPlanTiming(int month, Dictionary<string, (int Calls, long Ticks)> totals,
        Dictionary<string, long> annualCounts)
    {
        if (_toolTimingMonth != month)
        {
            _toolTimingMonth = month;
            _toolTimingCompanies = 0;
            _toolTimingTotals.Clear();
            _toolAnnualCounts.Clear();
        }
        foreach (var (name, row) in totals)
        {
            var total = _toolTimingTotals.GetValueOrDefault(name);
            _toolTimingTotals[name] = (total.Calls + row.Calls, total.Ticks + row.Ticks);
            RivalCloseSample?.Invoke(month, "Rival.Research.SoftwareTools." + name,
                Stopwatch.GetElapsedTime(0, row.Ticks).TotalMilliseconds, 0);
        }
        foreach (var (name, count) in annualCounts)
            _toolAnnualCounts[name] = _toolAnnualCounts.GetValueOrDefault(name) + count;
        int companies = ++_toolTimingCompanies;
        if (companies != 1 && companies % 100 != 0) return;
        Godot.GD.Print(FormattableString.Invariant($"RIVAL_TOOL_PLAN_TIMING month={month} companies={companies} ") +
            string.Join(" ", System.Linq.Enumerable.Select(_toolTimingTotals, row => FormattableString.Invariant(
                $"{row.Key}={row.Value.Calls}/{Stopwatch.GetElapsedTime(0, row.Value.Ticks).TotalMilliseconds:F3}ms"))) + " " +
            string.Join(" ", System.Linq.Enumerable.Select(_toolAnnualCounts, row => $"{row.Key}={row.Value}")));
    }
#endif

    private static bool UseRivalToolPlanReference =>
#if DEBUG
        TechReferencePath || RivalToolPlanReference || MonthTiming.UseBaseline;
#else
        TechReferencePath;
#endif

    private RivalToolPlanLookups CreateRivalToolPlanLookups(AIStudio studio, string company, int year)
    {
        return UseRivalToolPlanReference ? null : new(this, studio, company, year);
    }

    private RivalToolPlanTiming BeginRivalToolPlanTiming()
    {
#if DEBUG
        if (RivalToolPlanTrace) return new(this, GameMonth);
#endif
        return null;
    }

    private sealed class RivalToolPlanTiming(GameManager game, int month) : IDisposable
    {
#if DEBUG
        private readonly Dictionary<string, (int Calls, long Ticks)> _totals = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _annualCounts = new(StringComparer.Ordinal);

        internal void Add(string name, long elapsed)
        {
            var row = _totals.GetValueOrDefault(name);
            _totals[name] = (row.Calls + 1, row.Ticks + elapsed);
        }
#endif

        internal void CountAnnualLookup(string name, int count)
        {
#if DEBUG
            _annualCounts[name] = _annualCounts.GetValueOrDefault(name) + count;
#endif
        }

        public void Dispose()
        {
#if DEBUG
            game.PublishRivalToolPlanTiming(month, _totals, _annualCounts);
#endif
        }
    }

    private readonly struct RivalToolPlanTimer(RivalToolPlanTiming timing, string name) : IDisposable
    {
#if DEBUG
        private readonly long _start = timing != null ? Stopwatch.GetTimestamp() : 0;
#endif
        public void Dispose()
        {
#if DEBUG
            if (timing != null) timing.Add(name, Stopwatch.GetTimestamp() - _start);
#endif
        }
    }

    private static T TimeRivalToolPlan<T>(RivalToolPlanTiming timing, string name, Func<T> read)
    {
        using var timer = new RivalToolPlanTimer(timing, name);
        return read();
    }

    private IEnumerable<SoftwareSystemSupport> RivalToolRoutes(RivalToolPlanTiming timing)
    {
        var routes = TechAvailability.AvailableSystemIds.OrderBy(id => id, StringComparer.Ordinal)
            .SelectMany(id => EcosystemDevelopmentRoutes(id, GameMonth));
        return timing == null ? routes : TimedRoutes();

        IEnumerable<SoftwareSystemSupport> TimedRoutes()
        {
            using var iterator = routes.GetEnumerator();
            while (true)
            {
                bool hasRoute;
                var previous = RivalToolRouteTiming;
                RivalToolRouteTiming = timing;
                try
                {
                    using (new RivalToolPlanTimer(timing, "RouteMoveNext"))
                        hasRoute = iterator.MoveNext();
                }
                finally { RivalToolRouteTiming = previous; }
                if (!hasRoute) yield break;
                yield return iterator.Current;
            }
        }
    }
}
