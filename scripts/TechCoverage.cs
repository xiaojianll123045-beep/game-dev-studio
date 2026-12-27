using System;
using System.Collections.Generic;
using System.Linq;

public static class TechCoverage
{
    private sealed record Reserve(string Language, List<int> Targets);

    /// <summary>
    /// Locks targets supported by the primary language, then assigns each remaining target
    /// to the first selected reserve that supports it. Unsupported targets are omitted.
    /// </summary>
    /// <remarks>
    /// Reserve priority is remaining target count, then the sum of those targets’ active units,
    /// then ascending ordinal language ID. The compatibility callback receives the language
    /// ID first and the target ID second and should include all availability checks.
    /// </remarks>
    public static Dictionary<string, string> Assign(string primary, IEnumerable<string> reserves,
        IEnumerable<string> targets, Func<string, string, bool> supports, Func<string, double> units)
    {
        ArgumentNullException.ThrowIfNull(supports);
        ArgumentNullException.ThrowIfNull(units);

        var assignments = new Dictionary<string, string>(StringComparer.Ordinal);
        var remaining = new List<string>();
        bool hasPrimary = !string.IsNullOrWhiteSpace(primary);
        foreach (string target in OrderedIds(targets))
        {
            if (hasPrimary && supports(primary, target))
                assignments.Add(target, primary);
            else
                remaining.Add(target);
        }
        if (remaining.Count == 0) return assignments;

        var priorities = Comparer<(int Count, double Units, string Language)>.Create((left, right) =>
        {
            int countOrder = right.Count.CompareTo(left.Count);
            if (countOrder != 0) return countOrder;
            int unitsOrder = right.Units.CompareTo(left.Units);
            return unitsOrder != 0 ? unitsOrder : StringComparer.Ordinal.Compare(left.Language, right.Language);
        });
        var queue = new PriorityQueue<Reserve, (int Count, double Units, string Language)>(priorities);
        var marketUnits = new double?[remaining.Count];
        var assigned = new bool[remaining.Count];
        int unassignedSupported = 0;

        foreach (string language in OrderedIds(reserves))
        {
            if (StringComparer.Ordinal.Equals(language, primary)) continue;

            var supported = new List<int>();
            for (int index = 0; index < remaining.Count; index++)
            {
                if (supports(language, remaining[index])) supported.Add(index);
            }
            if (supported.Count != 0) Enqueue(new Reserve(language, supported));
        }

        while (unassignedSupported > 0 && queue.TryDequeue(out var reserve, out var priority))
        {
            // The cached priority is an upper bound because a round only removes targets.
            // Refresh the queue head before selecting it, using the cached compatibility.
            reserve.Targets.RemoveAll(index => assigned[index]);
            if (reserve.Targets.Count == 0) continue;
            if (reserve.Targets.Count != priority.Count)
            {
                Enqueue(reserve);
                continue;
            }

            foreach (int index in reserve.Targets)
            {
                assigned[index] = true;
                assignments.Add(remaining[index], reserve.Language);
            }
            unassignedSupported -= reserve.Targets.Count;
        }

        return assignments;

        void Enqueue(Reserve reserve)
        {
            double total = 0;
            foreach (int index in reserve.Targets)
            {
                if (!marketUnits[index].HasValue)
                {
                    double active = units(remaining[index]);
                    marketUnits[index] = double.IsFinite(active) && active > 0 ? active : 0;
                    unassignedSupported++;
                }
                total += marketUnits[index].GetValueOrDefault();
            }
            queue.Enqueue(reserve, (reserve.Targets.Count, total, reserve.Language));
        }
    }

    private static IEnumerable<string> OrderedIds(IEnumerable<string> ids) =>
        (ids ?? Enumerable.Empty<string>()).Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
}
