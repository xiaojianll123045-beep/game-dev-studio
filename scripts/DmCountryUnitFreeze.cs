using System;
using System.Collections.Generic;
using System.Linq;

public static partial class DmCountryUnits
{
    public static DmCountryUnitState Freeze(DmCountryUnitState previous, int month,
        IEnumerable<DmCountryPopulationFrame> frames, IEnumerable<DmCountryPopulationEvidence> evidence)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(month);
        if (previous != null && month == previous.Month) return previous;
        if (previous != null && month < previous.Month) throw new InvalidOperationException("Country unit month already sealed");

        var population = new Dictionary<string, DmCountryPopulationFrame>(StringComparer.Ordinal);
        foreach (var frame in frames)
        {
            ArgumentNullException.ThrowIfNull(frame);
            string economy = EconomicRegionCatalog.CanonicalEconomy(frame.EconomyId);
            if (economy == null || frame.Population < 0 || string.IsNullOrWhiteSpace(frame.Source))
                throw new ArgumentException("Invalid country population frame");
            var canonical = frame with { EconomyId = economy };
            if (!population.TryAdd(economy, canonical) && population[economy] != canonical)
                throw new ArgumentException("Conflicting country population frames");
        }

        var residents = UnionEvidence(evidence).ToLookup(row => row.EconomyId, StringComparer.Ordinal);
        var state = new DmCountryUnitState { Month = month, PendingJurisdictionPopulation = residents[null].Sum(row => row.Households.Count) };
        var economies = population.Keys.Concat(residents.Select(rows => rows.Key).Where(id => id != null))
            .Concat(previous?.Economies.Keys.AsEnumerable() ?? Enumerable.Empty<string>())
            .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal);
        foreach (string economy in economies)
        {
            var rows = residents[economy].ToLookup(row => row.Access);
            long users = rows[DmCountryComputerAccess.User].Sum(row => row.Households.Count);
            long noComputer = rows[DmCountryComputerAccess.WithoutComputer].Sum(row => row.Households.Count);
            long verified = checked(users + noComputer);
            long represented = checked(verified + rows[DmCountryComputerAccess.Unknown].Sum(row => row.Households.Count));
            var frame = population.GetValueOrDefault(economy);
            if (frame?.Population < represented) throw new InvalidOperationException($"Country population exceeds its frame: {economy}");
            long? exactUsers = frame?.Population == verified ? users : null;
            var prior = previous?.Economies.GetValueOrDefault(economy);
            var tier = AdvanceTier(prior?.Tier, month, exactUsers);
            var potentialTier = AdvanceTier(prior?.PotentialTier, month, exactUsers.HasValue ? noComputer : null);
            var snapshot = new DmCountryUnitSnapshot(economy, EconomicRegionCatalog.ForEconomy(economy), frame?.Population, exactUsers,
                users, noComputer, represented, frame?.Source ?? "missing-country-population", tier) { PotentialTier = potentialTier };
            state.Economies.Add(economy, snapshot);
            foreach (var group in rows)
            {
                long rank = 0;
                long? size = snapshot.PhysicalSize(group.Key);
                foreach (var row in group)
                {
                    var span = row.Households;
                    if (!state.CohortsBySource.TryGetValue(span.SourceId, out var intervals))
                        state.CohortsBySource.Add(span.SourceId, intervals = new());
                    intervals.Add(new(economy, group.Key, span, rank, size));
                    rank = checked(rank + span.Count);
                }
            }
        }
        foreach (var intervals in state.CohortsBySource.Values) intervals.Sort((a, b) => a.Households.Start.CompareTo(b.Households.Start));
        return state;
    }

    private sealed record EvidenceBoundary(long Position, string EconomyId, DmCountryComputerAccess Access, int Delta);

    private static IEnumerable<DmCountryPopulationEvidence> UnionEvidence(IEnumerable<DmCountryPopulationEvidence> evidence)
    {
        var input = evidence.Select(row =>
        {
            if (row == null || !ValidSpan(row.Households) || !Enum.IsDefined(row.Access))
                throw new ArgumentException("Invalid household population evidence");
            string economy = EconomicRegionCatalog.CanonicalEconomy(row.EconomyId);
            return row with { EconomyId = economy };
        });
        foreach (var source in input.GroupBy(row => row.Households.SourceId, StringComparer.Ordinal).OrderBy(rows => rows.Key, StringComparer.Ordinal))
        {
            if (source.Count() == 1)
            {
                var only = source.First();
                yield return only.EconomyId == null ? only with { Access = DmCountryComputerAccess.Unknown } : only;
                continue;
            }
            var boundaries = source.SelectMany(row => new EvidenceBoundary[]
            {
                new(row.Households.Start, row.EconomyId, row.Access, 1),
                new(row.Households.End, row.EconomyId, row.Access, -1)
            }).OrderBy(row => row.Position).GroupBy(row => row.Position);
            var active = new Dictionary<(string Economy, DmCountryComputerAccess Access), int>();
            long prior = 0;
            DmCountryPopulationEvidence pending = null;
            foreach (var point in boundaries)
            {
                if (point.Key > prior && active.Count != 0)
                {
                    string economy = null;
                    var access = DmCountryComputerAccess.Unknown;
                    foreach (var key in active.Keys)
                    {
                        if ((int)key.Access > (int)access) access = key.Access;
                        if (key.Economy == null) continue;
                        if (economy != null && economy != key.Economy)
                            throw new InvalidOperationException($"Conflicting residential jurisdiction for {source.Key} at {prior}");
                        economy = key.Economy;
                    }
                    if (economy == null) access = DmCountryComputerAccess.Unknown;
                    if (pending != null && pending.Households.End == prior && pending.EconomyId == economy && pending.Access == access)
                        pending = pending with { Households = pending.Households with { Count = point.Key - pending.Households.Start } };
                    else
                    {
                        if (pending != null) yield return pending;
                        pending = new(economy, new(source.Key, prior, point.Key - prior), access);
                    }
                }
                foreach (var boundary in point)
                {
                    var key = (boundary.EconomyId, boundary.Access);
                    int count = checked(active.GetValueOrDefault(key) + boundary.Delta);
                    if (count == 0) active.Remove(key);
                    else active[key] = count;
                }
                prior = point.Key;
            }
            if (pending != null) yield return pending;
        }
    }
}
