using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public partial class GameDevManager
{
    // Shared with the legacy game path. Shelf allocation remains in OpenConsumerGameFrame.
    internal void OpenDmCohortFunding(int month)
    {
        var state = _gm.GameConsumers;
        if (month <= state.LastMonth) return;
        var prior = state.LastMonth == month - 1 ? state.Regions : null;
        var settlement = state.OpenSettlementMonth(month);
        state.Regions = new(StringComparer.Ordinal);
        state.LastMonth = month;
        state.CheckedOut.Clear();
        state.Catalog.Clear();
        state.MonthlyModifiers.Clear();
        int year = _gm.CalendarYearAt(month);
        if (state.Holdings.Remove(EconomicRegionCatalog.LegacyEmergingId, out var legacyHoldings))
        {
            var legacyUnits = ConsumerChoice.RecoverHoldings(legacyHoldings, month);
            foreach (string region in EconomicRegionCatalog.EmergingIds)
            {
                double share = EmpireRegionalEconomyData.MarketShare(region, year);
                var units = ConsumerChoice.RecoverHoldings(state.Holdings.GetValueOrDefault(region), month);
                for (int i = 0; i < units.Length; i++) units[i] += legacyUnits[i] * share;
                state.Holdings[region] = new(month, units);
            }
        }
        foreach (string region in RegionalMarket.Regions)
        {
            var (households, opportunities, mobile, _) = ConsumerGameCensus(region, month);
            var previous = prior?.GetValueOrDefault(region);
            if (previous == null && EconomicRegionCatalog.IsEmerging(region) &&
                prior?.GetValueOrDefault(EconomicRegionCatalog.LegacyEmergingId) is { } legacy)
            {
                double share = EmpireRegionalEconomyData.MarketShare(region, year);
                previous = new()
                {
                    Waiting = legacy.Waiting.Select(value => value * share).ToArray(),
                    CheckoutWaiting = legacy.CheckoutWaiting.Select(value => value * share).ToArray()
                };
            }
            var demand = ConsumerChoice.OpenRegion(region, year, households, opportunities, _gm.RegionalNominalPurchasingPower(region), mobile, previous);
            state.Regions.Add(region, demand);
            _gm.ApplyConsumerDemand(region, month, demand);
            for (int band = 0; band < ConsumerChoice.IncomeBands; band++)
            {
                var key = new ConsumerPoolKey(month, region, band);
                var funding = ConsumerSettlementLedger.OpeningFunding(demand, band);
#if DEBUG
                _gm.ConsumerOpeningObserved?.Invoke(key, funding);
#endif
                settlement.OpenPool(key, funding);
            }
        }
    }
}

public partial class GameManager
{
    private const int DmCohortMonthlyMinutes = 180;
    private const int DmCohortMonthlyAttention = 45;

    internal DmCohortCapacityPolicy DmCohortPolicy(string economyId)
    {
        long residents = DynamicMarket.Cohorts.Groups.Where(group => group.EconomyId == economyId).Sum(group => group.Count);
        return CohortPolicyForResidents(residents);
    }
    internal static DmCohortCapacityPolicy CohortPolicyForResidents(long residents) =>
        new(GroupLimit: 32, WorkLimit: residents >= 10_000_000 ? 256 : 128, ReservedBranches: 8);

    private void DmCohortCloseMonth()
    {
        if (DynamicMarketMonth is not { } active) return;
        DmCohortService.CompactMonth(DynamicMarket.Cohorts, active.Month);
    }

    private void DmCohortBeginMonth()
    {
        if (DynamicMarketMonth is not { } active) return;
        var cohorts = DynamicMarket.Cohorts;
        if (cohorts.LastOpenedMonth >= active.Month) return;
        DmCohortService.MaterializeSavings(cohorts);
        _devMgr.OpenDmCohortFunding(active.Month);
        ulong seed = ReplayStreams?.DomainSeed("dynamic-market") ?? unchecked((ulong)(uint)active.Seed);
        if (cohorts.OpeningHouseholdsVersion != 0)
            DmCohortService.AgeOpeningAssets(cohorts, active.Month, DmCohortOpeningSources(active.Month), seed);
        int year = CalendarYearAt(active.Month);
        var income = new Dictionary<string, DmUnitCashWallet>(StringComparer.Ordinal);
        var countryFundedGroups = new HashSet<DmCohortGroup>();
        var groupsByRegion = cohorts.Groups.ToLookup(DmCohortGroupRegion, StringComparer.Ordinal);
        foreach (string region in RegionalMarket.Regions.OrderBy(id => id, StringComparer.Ordinal))
        {
            cohorts.OpeningDeviceCoverage[region] = DmCohortOpeningDevices(region, active.Month);
            var groups = groupsByRegion[region].ToArray();
            if (groups.Length == 0)
            {
                groups = DmCohortSeedRegion(region, year).ToArray();
                cohorts.Groups.AddRange(groups);
            }
            var wallet = Industry.HouseholdBook?.Regions.GetValueOrDefault(region);
            if (wallet == null) continue;
            if (TryFundDmCountryOpening(region, groups, wallet, year, active.Month, seed, income))
            {
                countryFundedGroups.UnionWith(groups);
                continue;
            }
            var groupsByClass = groups.Where(group => !DmCountryUnits.IsOpeningPotentialPopulation(group))
                .ToLookup(group => group.ClassId, StringComparer.Ordinal);
            var bands = Enumerable.Range(0, ConsumerChoice.IncomeBands).Select(band => groupsByClass[band.ToString(CultureInfo.InvariantCulture)]
                .OrderBy(group => group.Id, StringComparer.Ordinal).ToArray()).ToArray();
            var weights = wallet.IncomeCents.Select((amount, band) => bands[band].Length == 0 ? 0 : amount).ToArray();
            var byUse = Enum.GetValues<DmUnitCashUse>().Select(use =>
                DmUnitCash.Partition(wallet.BaseFunding((HouseholdUse)use), weights)).ToArray();
            for (int band = 0; band < ConsumerChoice.IncomeBands; band++)
            {
                var rows = bands[band];
                long residents = rows.Sum(group => group.Count);
                if (residents == 0) continue;
                var units = byUse.Select(cash => cash[band] / residents).ToArray();
                var extras = byUse.Select(cash => cash[band] % residents).ToArray();
                foreach (var group in rows)
                {
                    var next = new List<DmCohortLayer>(group.Layers.Count);
                    foreach (var layer in group.Layers.OrderBy(layer => layer.Id, StringComparer.Ordinal))
                    {
                        var rest = layer;
                        int split = 0;
                        while (rest != null)
                        {
                            long count = rest.Count;
                            foreach (long extra in extras)
                                if (extra > 0) count = Math.Min(count, extra);
                            var funded = rest;
                            if (count == rest.Count) rest = null;
                            else
                            {
                                (funded, rest) = DmCohortService.Split(rest, count, seed, active.Month, "funding", split++, "rounding");
                            }
                            long Unit(int i) => units[i] + (extras[i] > 0 ? 1 : 0);
                            income.Add(funded.Id, new(Unit(0), Unit(1), Unit(2), Unit(3)));
                            for (int i = 0; i < extras.Length; i++) extras[i] = Math.Max(0, extras[i] - count);
                            next.Add(funded);
                        }
                    }
                    group.Layers = next;
                }
            }
        }
        var retained = cohorts.Groups.Where(group => !countryFundedGroups.Contains(group) && DmCountryUnits.IsOpeningPotentialPopulation(group))
            .SelectMany(group => group.Layers)
            .Where(layer => layer.AvailableMinor > 0).ToDictionary(layer => layer.Id,
                layer => layer.CashByUse ?? new DmUnitCashWallet(layer.AvailableMinor, 0, 0, 0), StringComparer.Ordinal);
        DmCohortService.OpenMonth(cohorts, active.Month, (group, layer) =>
            new(income.GetValueOrDefault(layer.Id).Plus(retained.GetValueOrDefault(layer.Id))
                .Plus(layer.OrdinaryRefundCarry ?? default).TotalMinor,
                DmCohortMonthlyMinutes, DmCohortMonthlyAttention, SavingsLimitMinor: 0));
        foreach (var group in cohorts.Groups)
        foreach (var layer in group.Layers)
        {
            layer.CashByUse = income.GetValueOrDefault(layer.Id).Plus(retained.GetValueOrDefault(layer.Id))
                .Plus(layer.OrdinaryRefundCarry ?? default);
            layer.OrdinaryRefundCarry = null;
            layer.HardwareSavingRoomMinor = DmUnitCash.Available(layer, DmUnitCashUse.Hardware);
            layer.HardwareSavingIntentMonth = -1;
            layer.HardwareSavingTargetId = null;
        }
    }

    private static IEnumerable<DmCohortGroup> DmCohortSeedRegion(string region, int year)
    {
        foreach (var economy in EconomicRegionCatalog.Economies(region).OrderBy(row => row.Code, StringComparer.Ordinal))
        {
            var census = EconomyData.Get(economy.Code, year);
            long present = Math.Clamp(Math.Max(census.Computers, census.Internet), 0, census.Population);
            long audience = present + (census.Population - present) * 15 / 1000;
            var tiers = DmCohortPartition(audience, [ (decimal)census.LowShare, (decimal)census.MiddleShare, (decimal)census.HighShare ]);
            for (int band = 0; band < tiers.Length; band++)
            {
                if (tiers[band] <= 0) continue;
                string classId = band.ToString(CultureInfo.InvariantCulture);
                string id = $"dm.cohort.opening:{economy.Code}:{classId}";
                yield return new()
                {
                    Id = id, EconomyId = economy.Code, ClassId = classId, PurposeId = "household", CurrencyId = "legacy-market-cent",
                    HardConstraintId = "opening-census", Layers = [new() { Id = id, Count = tiers[band], DevicesComplete = false }]
                };
            }
        }
    }

    private static long[] DmCohortPartition(long count, decimal[] weights)
    {
        decimal total = weights.Sum();
        if (total == 0) return new long[weights.Length];
        var exact = weights.Select(weight => count * (weight / total)).ToArray();
        var units = exact.Select(value => (long)decimal.Floor(value)).ToArray();
        foreach (int index in Enumerable.Range(0, weights.Length).OrderByDescending(i => exact[i] - units[i])
            .Take(checked((int)(count - units.Sum())))) units[index]++;
        return units;
    }

    // NA is both the North America market ID and Namibia's ISO alpha-2 code.
    internal static string DmCohortRegion(string locationId, bool countryCode = false)
    {
        if (!countryCode && EconomicRegionCatalog.IsActive(locationId)) return locationId;
        string economy = EconomicRegionCatalog.CanonicalEconomy(locationId);
        return economy == null ? null : EconomicRegionCatalog.ForEconomy(economy);
    }

    private static string DmCohortGroupRegion(DmCohortGroup group) =>
        DmCohortRegion(group.EconomyId, countryCode: group.HardConstraintId != "legacy-region");

    // Consult this at checkout and keep the existing ChargeHousehold as the sole cash posting.
    internal long DmCohortAvailableMinor(string economyId, int month, HouseholdUse use, bool countryCode = false) =>
        DmCohortRegion(economyId, countryCode) is { } region && HasIndustryCampaign ? HouseholdAvailableCents(region, month, use) : 0;

    // Observed installed units are useful for the existing single-platform route, but are not proof of a buyer's devices.
    internal long DmCohortOpeningDeviceUnits(string economyId, string platformId, string systemId = "", string hardwareId = "",
        int? systemMajor = null, bool countryCode = false, bool? ballyBasicReady = null)
    {
        string region = DmCohortRegion(economyId, countryCode);
        var state = DynamicMarket.Cohorts;
        if (region == null || !state.OpeningDeviceCoverage.TryGetValue(region, out var rows)) return 0;
        return DmCohortService.AnonymouslyInstalledUnits(state.Groups.Where(group => DmCohortGroupRegion(group) == region),
            rows, platformId, systemId, hardwareId, systemMajor, ballyBasicReady);
    }

    private List<DmCohortDeviceCoverage> DmCohortOpeningDevices(string region, int month)
    {
        var rows = DmCohortOpeningSources(region, month).Select(source => new DmCohortDeviceCoverage(source.PlatformId, source.SystemId,
            source.HardwareId, source.SystemMajor, source.Units, source.BallyBasicReady, source.Id)).ToList();
        static (string System, string Hardware, int Major, bool Basic) RuntimeKey(GameDeviceCohort device) =>
            (device.System ?? "", device.Hardware ?? "", device.Major, device.BallyBasicReady);
        foreach (var form in new[] { Platform.PC, Platform.Console, Platform.Mobile })
        {
            // The combined census already includes the opening stock. Isolate tracked shipments before rounding.
            var openings = B04OpeningGameDevices(region, form, month).GroupBy(RuntimeKey)
                .ToDictionary(group => group.Key, group => group.Sum(device => device.Units));
            // Institutional game seats do not represent household-owned devices.
            foreach (var group in GameDeviceCohortsCore(region, form, month, indexSales: false, annualInstitutional: false).GroupBy(RuntimeKey))
            {
                double tracked = group.Sum(device => device.Units) - openings.GetValueOrDefault(group.Key);
                long units = checked((long)Math.Floor(Math.Max(0, tracked)));
                if (units > 0) rows.Add(new(form.ToString(), group.Key.System, group.Key.Hardware, group.Key.Major, units, group.Key.Basic));
            }
        }
        return rows;
    }
}
