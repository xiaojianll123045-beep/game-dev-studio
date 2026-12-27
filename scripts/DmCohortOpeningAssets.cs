using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal sealed record DmCohortOpeningSource(string Region, string PlatformId, string SystemId, string HardwareId,
    int SystemMajor, int PurchaseMonth, bool BallyBasicReady, long Units)
{
    internal string Id => DmCohortService.OpeningSourceId(this);
}

public static partial class DmCohortService
{
    internal static string OpeningSourceId(DmCohortOpeningSource source) => StableId(Key("dm.opening.source.v1",
        source.Region, source.PlatformId, source.SystemId, source.HardwareId, source.SystemMajor.ToString(CultureInfo.InvariantCulture),
        source.PurchaseMonth.ToString(CultureInfo.InvariantCulture), source.BallyBasicReady ? "1" : "0"));

    private static string OpeningRank(ulong seed, string source, string layer) =>
        StableId(Key("dm.opening.choose.v1", seed.ToString(CultureInfo.InvariantCulture), source, layer));

    internal static void SeedOpeningAssets(DmCohortState state, IEnumerable<DmCohortGroup> groups,
        Func<DmCohortGroup, string> region, IEnumerable<DmCohortOpeningSource> sources, ulong seed)
    {
        if (state.OpeningHouseholdsVersion != 0 || state.LastOpenedMonth >= 0 || state.Groups.Count != 0) return;
        var opening = groups.OrderBy(group => group.Id, Ordinal).ToList();
        var regional = opening.ToLookup(region, Ordinal);
        var allocations = new Dictionary<string, DmCohortOpeningAllocation>(Ordinal);
        var residentsByRegion = new Dictionary<string, List<(DmCohortGroup Group, DmCohortLayer Layer)>>(Ordinal);
        var orderedSources = sources.Select(source => (Source: source, Id: source.Id))
            .OrderBy(row => OpeningRank(seed, row.Id, "source"), Ordinal).ThenBy(row => row.Id, Ordinal);
        foreach (var (source, sourceId) in orderedSources)
        {
            long remaining = source.Units;
            if (remaining <= 0) continue;
            if (!residentsByRegion.TryGetValue(source.Region, out var residents))
            {
                residents = regional[source.Region].SelectMany(group => group.Layers.Where(layer => layer.Devices.Count == 0)
                    .Select(layer => (Group: group, Layer: layer))).ToList();
                residentsByRegion.Add(source.Region, residents);
            }
            if (residents.Count == 0) continue;
            var orderedResidents = residents.Select((row, index) => (row.Group, row.Layer, Index: index))
                .OrderBy(row => OpeningRank(seed, sourceId, row.Layer.Id), Ordinal).ThenBy(row => row.Layer.Id, Ordinal).ToArray();
            foreach (var (group, layer, index) in orderedResidents)
            {
                if (remaining <= 0) break;
                long take = Math.Min(remaining, layer.Count);
                var (selected, rest) = Split(layer, take, seed, 0, "opening-device", 0, sourceId);
                var device = new DmCohortDevice(sourceId, source.PlatformId, source.SystemId, source.HardwareId, source.SystemMajor)
                {
                    OpeningSourceId = sourceId, OpeningPurchaseMonth = source.PurchaseMonth, BallyBasicReady = source.BallyBasicReady
                };
                selected.Devices.Add(device.Id, device);
                ReplaceOpeningLayer(group, layer, selected, rest);
                residents[index] = (group, rest);
                remaining -= take;
            }
            // Keep the group and layer order used to break ties between identical rank keys.
            residents.RemoveAll(row => row.Layer == null);
            if (remaining < source.Units) allocations.Add(sourceId, new(source.Units, source.Units - remaining));
        }
        state.Groups = opening;
        state.OpeningAllocations = allocations;
        state.OpeningDevicesAsOfMonth = 0;
        state.OpeningHouseholdsVersion = DmCohortState.OpeningHouseholdsCurrentVersion;
    }

    private static void ReplaceOpeningLayer(DmCohortGroup group, DmCohortLayer original, DmCohortLayer selected, DmCohortLayer rest)
    {
        int index = group.Layers.IndexOf(original);
        group.Layers[index] = selected;
        if (rest != null) group.Layers.Insert(index + 1, rest);
    }

    internal static void AgeOpeningAssets(DmCohortState state, int month, IEnumerable<DmCohortOpeningSource> sources, ulong seed)
    {
        if (state.OpeningHouseholdsVersion == 0 || month <= state.OpeningDevicesAsOfMonth) return;
        var current = sources.ToDictionary(source => source.Id, source => source.Units, Ordinal);
        var holders = state.Groups.SelectMany(group => group.Layers.SelectMany(layer => layer.Devices.Values
            .Where(device => HasId(device.OpeningSourceId)).Select(device => (Group: group, Layer: layer, Device: device))))
            .ToLookup(row => row.Device.OpeningSourceId, Ordinal);
        foreach (var source in holders.OrderBy(row => row.Key, Ordinal))
        {
            var initial = state.OpeningAllocations[source.Key];
            long sourceUnits = Math.Min(initial.SourceUnits, current.GetValueOrDefault(source.Key));
            long survivors = (long)((UInt128)(ulong)initial.AssignedUnits * (ulong)sourceUnits / (ulong)initial.SourceUnits);
            long retire = source.Sum(row => row.Layer.Count) - survivors;
            foreach (var (group, layer, device) in source.OrderBy(row => OpeningRank(seed, source.Key, row.Layer.Id), Ordinal)
                .ThenBy(row => row.Layer.Id, Ordinal))
            {
                if (retire <= 0) break;
                long count = Math.Min(retire, layer.Count);
                var (retired, active) = Split(layer, count, seed, month, "opening-device-retire", 0, source.Key);
                retired.Devices.Remove(device.Id);
                ReplaceOpeningLayer(group, layer, retired, active);
                retire -= count;
            }
        }
        state.OpeningDevicesAsOfMonth = month;
    }

    internal static long AnonymouslyInstalledUnits(IEnumerable<DmCohortGroup> groups, IEnumerable<DmCohortDeviceCoverage> rows,
        string platformId, string systemId, string hardwareId, int? systemMajor, bool? ballyBasicReady = null)
    {
        var population = groups.ToArray();
        var devices = population.SelectMany(group => group.Layers).SelectMany(layer => layer.Devices.Values
            .Where(device => device.PlatformId == platformId).Select(device => (Device: device, layer.Count))).ToArray();
        var origin = devices.Where(row => row.Device.OpeningSourceId != null)
            .GroupBy(row => row.Device.OpeningSourceId, Ordinal).ToDictionary(group => group.Key, group => group.Sum(row => row.Count), Ordinal);
        var tracked = devices.Where(row => row.Device.OpeningSourceId == null && !string.IsNullOrEmpty(row.Device.HardwareId))
            .GroupBy(row => (row.Device.HardwareId, SystemId: row.Device.SystemId ?? "", row.Device.SystemMajor, row.Device.BallyBasicReady))
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Count));
        long units = rows.Where(row => row.PlatformId == platformId && (string.IsNullOrEmpty(systemId) || row.SystemId == systemId) &&
                (string.IsNullOrEmpty(hardwareId) || row.HardwareId == hardwareId) && (systemMajor == null || row.SystemMajor == systemMajor) &&
                (ballyBasicReady == null || row.BallyBasicReady == ballyBasicReady))
            .Sum(row => Math.Max(0, row.Units - (row.OpeningSourceId is { } sourceId ? origin.GetValueOrDefault(sourceId) :
                tracked.GetValueOrDefault((row.HardwareId, row.SystemId, row.SystemMajor, row.BallyBasicReady)))));
        return Math.Min(units, population.Sum(group => group.Count));
    }
}
