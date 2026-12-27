using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public static partial class DmCountryUnits
{
    internal static void Validate(DmCountryUnitState state, int kernelMonth)
    {
        if (state == null || state.Month < -1 || state.Month > kernelMonth || state.Economies == null || state.CohortsBySource == null ||
            state.PendingJurisdictionPopulation < 0 || (state.Month == -1 &&
                (state.Economies.Count != 0 || state.CohortsBySource.Count != 0 || state.PendingJurisdictionPopulation != 0)))
            throw new JsonException("Invalid country unit state");

        foreach (var (id, row) in state.Economies)
        {
            if (!ValidSnapshot(id, row, state.Month)) throw new JsonException($"Invalid country population snapshot: {id}");
        }

        var totals = new Dictionary<(string, DmCountryComputerAccess), long>();
        foreach (var (source, intervals) in state.CohortsBySource.OrderBy(row => row.Key, StringComparer.Ordinal))
        {
            if (intervals is not { Count: > 0 }) throw new JsonException($"Invalid country unit intervals: {source}");
            long end = 0;
            foreach (var run in intervals)
            {
                if (run == null || !ValidSpan(run.Households) || run.Households.SourceId != source || run.Households.Start < end ||
                    !Enum.IsDefined(run.Access) || run.EconomyId == null || !state.Economies.TryGetValue(run.EconomyId, out var row) ||
                    run.UnitSize != StoredPhysicalSize(row, run.Access))
                    throw new JsonException($"Invalid country unit interval: {source}");
                var key = (run.EconomyId, run.Access);
                long rank = totals.GetValueOrDefault(key);
                if (run.RankStart != rank || rank > long.MaxValue - run.Households.Count)
                    throw new JsonException($"Invalid country unit rank: {source}");
                totals[key] = rank + run.Households.Count;
                end = run.Households.End;
            }
        }

        foreach (var (id, row) in state.Economies)
        {
            if (totals.GetValueOrDefault((id, DmCountryComputerAccess.User)) != row.VerifiedComputerUsers ||
                totals.GetValueOrDefault((id, DmCountryComputerAccess.WithoutComputer)) != row.VerifiedWithoutComputer ||
                totals.GetValueOrDefault((id, DmCountryComputerAccess.Unknown)) != row.RepresentedPopulation - row.VerifiedComputerUsers - row.VerifiedWithoutComputer)
                throw new JsonException($"Country unit counts do not reconcile: {id}");
        }
    }

    private static bool ValidSnapshot(string id, DmCountryUnitSnapshot row, int month)
    {
        if (row == null || row.EconomyId != id || EconomicRegionCatalog.CanonicalEconomy(id) != id ||
            row.RegionId != EconomicRegionCatalog.ForEconomy(id) || string.IsNullOrWhiteSpace(row.Source) ||
            row.VerifiedComputerUsers < 0 || row.VerifiedWithoutComputer < 0 || row.RepresentedPopulation < row.VerifiedWithoutComputer ||
            row.RepresentedPopulation - row.VerifiedWithoutComputer < row.VerifiedComputerUsers || row.Population < row.RepresentedPopulation ||
            row.Tier == null) return false;
        long verified = row.VerifiedComputerUsers + row.VerifiedWithoutComputer;
        long? expected = row.Population == verified ? row.VerifiedComputerUsers : null;
        return row.ComputerUsers == expected && ValidTier(row.Tier, month, expected) &&
            (row.PotentialTier == null || ValidTier(row.PotentialTier, month, row.PotentialPopulation));
    }

    // Old snapshots used the users' physical tier in stored potential runs. Accept those on load,
    // then begin independent potential observations at the next open without carrying that tier forward.
    private static long? StoredPhysicalSize(DmCountryUnitSnapshot row, DmCountryComputerAccess access) =>
        row.PotentialTier == null && access == DmCountryComputerAccess.WithoutComputer
            ? row.Tier.EffectiveSize : row.PhysicalSize(access);

    private static bool ValidTier(DmCountryUnitTier tier, int month, long? population)
    {
        if (tier.Month != month || tier.NominalSize != (population is long count ? NominalSize(count) : null) ||
            tier.EffectiveSize is long size && !IsTierSize(size) || tier.NominalSize != null && tier.EffectiveSize == null) return false;
        long? candidate = tier.NominalSize == tier.EffectiveSize ? null : tier.NominalSize;
        return tier.CandidateSize == candidate && tier.CandidateMonths == (candidate == null ? 0 : 1);
    }
}
