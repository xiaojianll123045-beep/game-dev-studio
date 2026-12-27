using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public partial class GameManager
{
    private sealed record DmFundingRun(DmCohortGroup Group, DmCohortLayer Layer, DmCountryHouseholdSpan Span, long Offset);
    private sealed record DmFundingCountry(decimal Weight, DmFundingRun[] Runs);
    private sealed record DmFundingCredit(long Offset, long Count, DmUnitCashWallet Wallet);

    internal static bool TryFundDmCountryOpening(string region, DmCohortGroup[] groups, HouseholdWallet wallet,
        int year, int month, ulong seed, Dictionary<string, DmUnitCashWallet> income)
    {
        var economies = EconomicRegionCatalog.Economies(region).OrderBy(row => row.Code, StringComparer.Ordinal).ToArray();
        if (groups.Length == 0 || economies.Length == 0 || groups.Any(group => !DmCountryUnits.HasOpeningPopulation(group))) return false;
        var countries = groups.ToLookup(group => EconomicRegionCatalog.CanonicalEconomy(group.EconomyId), StringComparer.Ordinal);
        if (countries.Count != economies.Length || economies.Any(economy => !countries.Contains(economy.Code))) return false;

        var uses = Enum.GetValues<DmUnitCashUse>();
        var available = uses.Select(use => wallet.BaseFunding((HouseholdUse)use)).ToArray();
        if (available.All(cents => cents == 0)) return true;

        var bands = Enumerable.Range(0, ConsumerChoice.IncomeBands).Select(_ => new List<DmFundingCountry>()).ToArray();
        foreach (var economy in economies)
        {
            var census = EconomyData.Get(economy.Code, year);
            long active = Math.Clamp(Math.Max(census.Computers, census.Internet), 0, census.Population);
            decimal potential = (census.Population - active) * .015m;
            decimal[] shares = [(decimal)census.LowShare, (decimal)census.MiddleShare, (decimal)census.HighShare];
            decimal[] power = [(decimal)census.Low, (decimal)census.Middle, (decimal)census.High];
            var current = DmCohortPartition(active, shares);
            var firstPurchasers = DmCohortPartition((long)potential, shares);
            var byClass = countries[economy.Code].ToLookup(group => group.ClassId, StringComparer.Ordinal);
            for (int band = 0; band < bands.Length; band++)
            {
                var stratum = byClass[band.ToString(CultureInfo.InvariantCulture)];
                var runs = DmFundedCountryRuns(stratum, current[band], firstPurchasers[band], month);
                if (runs.Length == 0) continue;
                decimal weight = (active + potential) * shares[band] * power[band];
                bands[band].Add(new(weight, runs));
            }
        }

        var weights = wallet.IncomeCents.Select((amount, band) => bands[band].Count == 0 ? 0 : amount).ToArray();
        if (weights.All(weight => weight == 0)) return false;
        var byUse = available.Select(cents => DmUnitCash.Partition(cents, weights)).ToArray();
        var credits = new Dictionary<DmCohortLayer, List<DmFundingCredit>>();
        for (int band = 0; band < bands.Length; band++)
        {
            var stratum = bands[band];
            if (stratum.Count == 0) continue;
            var countryWeights = stratum.Select(row => row.Weight).ToArray();
            if (countryWeights.All(weight => weight == 0))
                countryWeights = stratum.Select(row => (decimal)row.Runs.Sum(run => run.Span.Count)).ToArray();
            var byCountry = byUse.Select(parts => DmUnitCash.Partition(parts[band], countryWeights)).ToArray();
            for (int index = 0; index < stratum.Count; index++)
                AddDmFundingCredits(stratum[index].Runs, byCountry.Select(parts => parts[index]).ToArray(), credits);
        }
        for (int i = 0; i < uses.Length; i++)
            if (credits.Values.SelectMany(rows => rows).Sum(row => checked(row.Count * row.Wallet.For(uses[i]))) != available[i])
                throw new InvalidOperationException("Country opening funding does not reconcile with the regional wallet");

        var opening = new Dictionary<string, DmUnitCashWallet>(StringComparer.Ordinal);
        var updates = groups.Select(group => (Group: group, Layers: group.Layers
            .SelectMany(layer => ApplyDmFundingCredits(layer, credits.GetValueOrDefault(layer), opening, month, seed)).ToList())).ToArray();
        if (opening.Keys.Any(income.ContainsKey)) throw new InvalidOperationException("Duplicate country opening funding recipient");
        foreach (var (id, allocation) in opening) income.Add(id, allocation);
        foreach (var (group, layers) in updates) group.Layers = layers;
        return true;
    }

    private static DmFundingRun[] DmFundedCountryRuns(IEnumerable<DmCohortGroup> groups, long active, long potential, int month)
    {
        var all = groups.SelectMany(group => group.Layers.SelectMany(layer => DmFundingRuns(group, layer)))
            .OrderBy(row => row.Span.SourceId, StringComparer.Ordinal).ThenBy(row => row.Span.Start).ToArray();
        var equipped = all.Where(row => row.Layer.Devices.Count != 0).ToArray();
        var customary = all.Where(row => !DmCountryUnits.IsOpeningPotentialPopulation(row.Group) &&
            !row.Layer.DevicesComplete && row.Layer.Devices.Count == 0);
        long baseSeats = Math.Max(0, active - equipped.Sum(row => row.Span.Count));
        var funded = new List<DmFundingRun>(equipped);
        var occupied = DmFundingWindow(customary, 0, baseSeats).ToArray();
        funded.AddRange(occupied);

        // Fill any remaining ordinary sample slots with proven device-free households. Those same
        // slots cover the existing potential allowance before any extra first-purchase slots are added.
        long seats = Math.Max(baseSeats - occupied.Sum(row => row.Span.Count), potential);
        if (seats == 0) return funded.ToArray();
        var eligible = all.Where(row => row.Layer.DevicesComplete && row.Layer.Devices.Count == 0).ToArray();
        // Continue actual deposits. A purchase or a stopped deposit releases this priority.
        var continuing = eligible.Where(row => DmFirstPurchaseSaving(row.Layer, month)).ToArray();
        long reserved = Math.Min(seats, continuing.Sum(row => row.Span.Count));
        funded.AddRange(DmRotatingFundingWindow(continuing, reserved, month));
        funded.AddRange(DmRotatingFundingWindow(eligible.Where(row => !DmFirstPurchaseSaving(row.Layer, month)).ToArray(),
            seats - reserved, month));
        return funded.ToArray();
    }

    private static bool DmFirstPurchaseSaving(DmCohortLayer layer, int month) =>
        month > 0 && layer.HardwareSavingIntentMonth == month - 1 && layer.HardwareSavingsPendingMinor > 0;

    private static IEnumerable<DmFundingRun> DmFundingRuns(DmCohortGroup group, DmCohortLayer layer)
    {
        long offset = 0;
        foreach (var span in DmCountryUnits.Households(layer))
        {
            yield return new(group, layer, span, offset);
            offset = checked(offset + span.Count);
        }
    }

    private static DmFundingRun DmSliceFundingRun(DmFundingRun row, long offset, long count) =>
        row with { Span = row.Span with { Start = row.Span.Start + offset, Count = count }, Offset = row.Offset + offset };

    private static IEnumerable<DmFundingRun> DmRotatingFundingWindow(DmFundingRun[] rows, long count, int month)
    {
        long total = rows.Sum(row => row.Span.Count);
        if (total == 0 || count == 0) yield break;
        // Advance in stable slot order by the current number of available places.
        long width = Math.Min(count, total);
        long skip = width == total ? 0 : (long)((Int128)month * width % total);
        long first = Math.Min(width, total - skip);
        foreach (var row in DmFundingWindow(rows, skip, first)) yield return row;
        foreach (var row in DmFundingWindow(rows, 0, width - first)) yield return row;
    }

    private static IEnumerable<DmFundingRun> DmFundingWindow(IEnumerable<DmFundingRun> rows, long skip, long count)
    {
        foreach (var row in rows)
        {
            if (count == 0) yield break;
            if (skip >= row.Span.Count) { skip -= row.Span.Count; continue; }
            long take = Math.Min(count, row.Span.Count - skip);
            yield return DmSliceFundingRun(row, skip, take);
            count -= take;
            skip = 0;
        }
    }

    private static void AddDmFundingCredits(DmFundingRun[] rows, long[] byUse,
        Dictionary<DmCohortLayer, List<DmFundingCredit>> credits)
    {
        long residents = rows.Sum(row => row.Span.Count);
        var units = byUse.Select(cents => cents / residents).ToArray();
        var extras = byUse.Select(cents => cents % residents).ToArray();
        foreach (var row in rows.OrderBy(row => row.Span.SourceId, StringComparer.Ordinal).ThenBy(row => row.Span.Start))
        {
            long offset = 0;
            while (offset < row.Span.Count)
            {
                long count = row.Span.Count - offset;
                foreach (long extra in extras)
                    if (extra > 0) count = Math.Min(count, extra);
                long Unit(int i) => units[i] + (extras[i] > 0 ? 1 : 0);
                var wallet = new DmUnitCashWallet(Unit(0), Unit(1), Unit(2), Unit(3));
                if (wallet != default)
                {
                    if (!credits.TryGetValue(row.Layer, out var list)) credits.Add(row.Layer, list = new());
                    list.Add(new(row.Offset + offset, count, wallet));
                }
                offset += count;
                for (int i = 0; i < extras.Length; i++) extras[i] = Math.Max(0, extras[i] - count);
            }
        }
    }

    private static IEnumerable<DmCohortLayer> ApplyDmFundingCredits(DmCohortLayer layer, List<DmFundingCredit> credits,
        Dictionary<string, DmUnitCashWallet> income, int month, ulong seed)
    {
        var rest = layer;
        long offset = 0;
        int ordinal = 0;
        foreach (var credit in (credits ?? []).OrderBy(row => row.Offset))
        {
            if (credit.Offset < offset || credit.Offset + credit.Count > layer.Count)
                throw new InvalidOperationException("Country opening funding overlaps household slots");
            if (credit.Offset > offset) yield return Cut(credit.Offset - offset);
            var funded = Cut(credit.Count);
            income.Add(funded.Id, credit.Wallet);
            yield return funded;
        }
        if (rest != null) yield return rest;

        DmCohortLayer Cut(long count)
        {
            var selected = rest;
            if (rest.Count == count) rest = null;
            else (selected, rest) = DmCohortService.Split(rest, count, seed, month, "country-funding", ordinal++, "allocation");
            offset += count;
            return selected;
        }
    }
}

public static partial class DmCountryUnits
{
    internal static bool HasOpeningPopulation(DmCohortGroup group) =>
        group.HardConstraintId is OpeningPopulation or SimulatedPopulation;
}
