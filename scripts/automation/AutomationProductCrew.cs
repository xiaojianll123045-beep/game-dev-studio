using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record ProductCrewDemand(string Id, string Name, TalentMarketDomain Domain, TalentAbility[] Roles,
    bool Maintenance = false, int? Due = null, decimal Invested = 0);

internal sealed record ProductCrewCandidate(int Id, bool Available, bool CanAutoAssign, int Experience, float Fatigue,
    Func<TalentAbility, int> Skill);

internal static class ProductCrewDispatch
{
    internal static Dictionary<int, string> Assign(IEnumerable<ProductCrewDemand> demands,
        IEnumerable<ProductCrewCandidate> candidates, IReadOnlyDictionary<int, string> pins,
        IReadOnlyDictionary<int, string> previous, bool automatic) => Assign(demands, candidates, pins, previous, automatic, null);

    internal static Dictionary<int, string> Assign(IEnumerable<ProductCrewDemand> demands,
        IEnumerable<ProductCrewCandidate> candidates, IReadOnlyDictionary<int, string> pins,
        IReadOnlyDictionary<int, string> previous, bool automatic, Func<int, string, double> workShare)
    {
        var assigned = new Dictionary<int, string>();
        if (!automatic) return assigned;
        var roster = candidates.Where(c => c.Available).ToArray();
        var idle = roster.Where(c => c.CanAutoAssign && !pins.ContainsKey(c.Id)).ToList();
        foreach (var demand in demands.OrderBy(d => !d.Due.HasValue).ThenBy(d => d.Due)
            .ThenBy(d => d.Maintenance).ThenByDescending(d => d.Invested).ThenBy(d => d.Id, StringComparer.Ordinal))
        {
            var pinned = roster.Where(c => pins.GetValueOrDefault(c.Id) == demand.Id).Select(c => c.Id).ToHashSet();
            var matches = new Dictionary<int, int>();
            var eligible = roster.Where(c => pinned.Contains(c.Id)).Concat(idle).ToArray();
            var ordered = demand.Roles.Distinct().ToDictionary(role => role, role => eligible
                .Where(c => c.Skill(role) > 0).OrderByDescending(c => pinned.Contains(c.Id))
                .ThenByDescending(c => c.Skill(role) * (workShare?.Invoke(c.Id, demand.Id) ?? 1))
                .ThenByDescending(c => previous.GetValueOrDefault(c.Id) == demand.Id)
                .ThenByDescending(c => c.Experience)
                .ThenBy(c => c.Fatigue).ThenBy(c => c.Id).ToArray());
            bool Match(int slot, HashSet<int> seen)
            {
                var role = demand.Roles[slot];
                foreach (var candidate in ordered[role])
                {
                    if (!seen.Add(candidate.Id) || matches.TryGetValue(candidate.Id, out int prior) &&
                        (demand.Roles[prior] == role || !Match(prior, seen))) continue;
                    matches[candidate.Id] = slot;
                    return true;
                }
                return false;
            }
            for (int slot = 0; slot < demand.Roles.Length; slot++) Match(slot, new());
            foreach (int id in matches.Keys.Where(id => !pinned.Contains(id))) assigned.Add(id, demand.Id);
            idle.RemoveAll(c => matches.ContainsKey(c.Id));
        }
        return assigned;
    }
}
