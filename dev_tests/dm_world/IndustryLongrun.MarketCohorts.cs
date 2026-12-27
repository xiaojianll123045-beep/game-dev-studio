#if DEBUG
public partial class IndustryLongrun
{
    private readonly record struct CohortStorageSample(int FormatVersion, int UnitRulesVersion, int Groups, int PackedGroups,
        long LiveLayers, long PackedRuns, long JointBuckets, long BalanceRows, long Households,
        long HouseholdsWithOrdinaryBudget, long HouseholdsWithHardwareBudget, long HouseholdsWithAnyBudget,
        long HouseholdsWithGameBudget, long HouseholdsWithSoftwareBudget, long HouseholdsWithServicesBudget,
        int? CountryEconomies, long? CountryRepresentedPopulation, long? CountryClassifiedRepresentativeUnits,
        long? CountryUnclassifiedPopulation, long? RetailRepresentativesVisited)
    {
        internal static CohortStorageSample Read(DmCoreState state, int month)
        {
            int packed = 0;
            long layers = 0, runs = 0, buckets = 0, balances = 0, households = 0;
            long ordinary = 0, hardware = 0, any = 0, games = 0, software = 0, services = 0;
            foreach (var group in state.Cohorts.Groups)
            {
                if (group.SavingsBuckets is not { } stored)
                {
                    layers += group.Layers.Count;
                    foreach (var layer in group.Layers)
                        CountBudget(layer.Count, layer.AvailableMinor, layer.HardwareSavingsMinor, layer.CashByUse);
                    continue;
                }
                packed++;
                buckets += stored.Count;
                foreach (var bucket in stored)
                {
                    balances += bucket.Cells.Count;
                    foreach (var cell in bucket.Cells)
                    {
                        runs += cell.Runs.Count;
                        long people = 0;
                        foreach (var run in cell.Runs)
                        foreach (var span in run.Households)
                            people += span.Count;
                        CountBudget(people, cell.WalletMinor - cell.LockedMinor, cell.SavingsMinor, cell.CashByUse);
                    }
                }
            }

            var country = state.CountryUnits?.Month == month ? state.CountryUnits : null;
            long? population = null, representatives = null, unclassified = null;
            if (country != null)
            {
                population = representatives = unclassified = 0;
                foreach (var row in country.Economies.Values)
                {
                    population += row.RepresentedPopulation;
                    if (row.RepresentedUserUnits is { } users && row.RepresentedPotentialUnits is { } potential)
                        representatives += users.UnitCount + potential.UnitCount;
                    unclassified += row.RepresentedPopulation - row.VerifiedComputerUsers - row.VerifiedWithoutComputer;
                }
            }
            return new(state.Version, state.UnitRulesVersion, state.Cohorts.Groups.Count, packed, layers, runs, buckets, balances,
                households, ordinary, hardware, any, games, software, services, country?.Economies.Count, population,
                representatives, unclassified, RetailRepresentativesVisited: null);

            void CountBudget(long count, long available, long savings, DmUnitCashWallet? byUse)
            {
                households += count;
                bool gameBudget = available > 0 && (byUse?.Games ?? available) > 0;
                bool hardwareBudget = savings > 0 || (available > 0 && (byUse?.Hardware ?? available) > 0);
                bool softwareBudget = available > 0 && (byUse?.Software ?? available) > 0;
                bool serviceBudget = available > 0 && (byUse?.Services ?? available) > 0;
                if (available > 0) ordinary += count;
                if (hardwareBudget) hardware += count;
                if (gameBudget || hardwareBudget || softwareBudget || serviceBudget) any += count;
                if (gameBudget) games += count;
                if (softwareBudget) software += count;
                if (serviceBudget) services += count;
            }
        }
    }
}
#endif
