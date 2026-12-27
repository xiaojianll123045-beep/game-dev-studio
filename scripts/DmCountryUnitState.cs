using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public enum DmCountryComputerAccess { Unknown, WithoutComputer, User }

// Evidence can overlap at the household level. EconomyId is the effective residential jurisdiction.
public sealed record DmCountryPopulationEvidence(string EconomyId, DmCountryHouseholdSpan Households,
    DmCountryComputerAccess Access);

public sealed record DmCountryPopulationFrame(string EconomyId, long? Population, string Source);

public sealed record DmCountryUnitSnapshot(string EconomyId, string RegionId, long? Population, long? ComputerUsers,
    long VerifiedComputerUsers, long VerifiedWithoutComputer, long RepresentedPopulation, string Source, DmCountryUnitTier Tier)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DmCountryUnitTier PotentialTier { get; init; }
    [JsonIgnore] public long? PotentialPopulation => Population - ComputerUsers;
    [JsonIgnore] public DmCountryUnitPartition? UserUnits => ComputerUsers is long count && Tier.NominalSize is long size
        ? DmCountryUnits.Partition(count, size) : null;
    [JsonIgnore] public DmCountryUnitPartition? PotentialUnits => PotentialPopulation is long count && PotentialTier?.NominalSize is long size
        ? DmCountryUnits.Partition(count, size) : null;
    [JsonIgnore] public DmCountryUnitPartition? RepresentedUserUnits => Tier.EffectiveSize is long size
        ? DmCountryUnits.Partition(VerifiedComputerUsers, size) : null;
    [JsonIgnore] public DmCountryUnitPartition? RepresentedPotentialUnits => PotentialTier?.EffectiveSize is long size
        ? DmCountryUnits.Partition(VerifiedWithoutComputer, size) : null;

    internal long? PhysicalSize(DmCountryComputerAccess access) => access switch
    {
        DmCountryComputerAccess.User => Tier.EffectiveSize,
        DmCountryComputerAccess.WithoutComputer => PotentialTier?.EffectiveSize,
        _ => null
    };
}

public sealed record DmCountryRegionPopulation(string RegionId, long? Population, long? ComputerUsers,
    long PopulationOfCoveredEconomies, long ComputerUsersOfCoveredEconomies, int CoveredEconomies, int TotalEconomies)
{
    [JsonIgnore] public decimal? Penetration => Population is > 0 && ComputerUsers is long count ? count / (decimal)Population.Value : null;
}

public sealed record DmCountryCohortRun(string EconomyId, DmCountryComputerAccess Access, DmCountryHouseholdSpan Households,
    long RankStart, long? UnitSize)
{
    [JsonIgnore] public long? FirstUnit => RankStart / UnitSize;
    [JsonIgnore] public long? LastUnit => (RankStart + Households.Count - 1) / UnitSize;

    public long CountInUnit(long index)
    {
        if (UnitSize is not long size || index < FirstUnit || index > LastUnit) return 0;
        long start = checked(index * size);
        long end = RankStart + Households.Count;
        long overlapStart = Math.Max(start, RankStart);
        return Math.Min(end - overlapStart, size - (overlapStart - start));
    }

    public DmCountryHouseholdSpan HouseholdsInUnit(long index)
    {
        long count = CountInUnit(index);
        if (count == 0) return null;
        long offset = Math.Max(0, checked(index * UnitSize.Value) - RankStart);
        return new(Households.SourceId, checked(Households.Start + offset), count);
    }
}

public sealed class DmCountryUnitState
{
    public int Month { get; set; } = -1;
    public Dictionary<string, DmCountryUnitSnapshot> Economies { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<DmCountryCohortRun>> CohortsBySource { get; set; } = new(StringComparer.Ordinal);
    public long PendingJurisdictionPopulation { get; set; }

    public IEnumerable<DmCountryRegionPopulation> Regions()
    {
        foreach (string region in EconomicRegionCatalog.ActiveIds)
        {
            var members = EconomicRegionCatalog.Economies(region);
            var rows = members.Select(member => Economies.GetValueOrDefault(member.Code)).ToArray();
            var covered = rows.Where(row => row?.Population != null && row.ComputerUsers != null).ToArray();
            yield return new(region, rows.All(row => row?.Population != null) ? rows.Sum(row => row.Population.Value) : null,
                rows.All(row => row?.ComputerUsers != null) ? rows.Sum(row => row.ComputerUsers.Value) : null,
                covered.Sum(row => row.Population.Value), covered.Sum(row => row.ComputerUsers.Value), covered.Length, members.Count);
        }
    }
}
