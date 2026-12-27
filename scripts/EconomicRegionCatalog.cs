using System;
using System.Collections.Generic;
using System.Linq;

internal static class EconomicRegionCatalog
{
    internal const string LegacyEmergingId = "EM";
    internal const string EmergingFallbackId = "SAS";

    internal static IReadOnlyList<string> LegacyIds { get; } = Array.AsReadOnly(new[] { "NA", "EU", "EA", LegacyEmergingId, "AU" });

    private static readonly IReadOnlyDictionary<string, string> EmergingDefaults = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["CAM"] = "MEX", ["CAR"] = "CUB", ["SAM"] = "BRA",
        ["SEA"] = "IDN", [EmergingFallbackId] = "IND", ["CAS"] = "KAZ", ["WAS"] = "TUR",
        ["NAF"] = "EGY", ["EAF"] = "KEN", ["WAF"] = "NGA", ["MAF"] = "COD", ["SAF"] = "ZAF"
    };

    internal static IReadOnlyList<string> EmergingIds { get; } =
        Array.AsReadOnly(WorldAtlas.Markets.Where(IsEmerging).ToArray());

    internal static IReadOnlyList<string> ActiveIds { get; } = Array.AsReadOnly(
        LegacyIds.SelectMany(id => id == LegacyEmergingId ? EmergingIds : new[] { id }).ToArray());

    private static readonly Lazy<IReadOnlyDictionary<string, EconomyInfo>> ByIso2 = new(() =>
        EconomyData.All.ToDictionary(e => e.Iso2, StringComparer.OrdinalIgnoreCase));

    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<EconomyInfo>>> Members = new(() =>
        EconomyData.All.GroupBy(RegionOf, StringComparer.Ordinal).ToDictionary(
            group => group.Key, group => (IReadOnlyList<EconomyInfo>)Array.AsReadOnly(group.ToArray()), StringComparer.Ordinal));

    internal static bool IsActive(string regionId) => regionId != LegacyEmergingId && LegacyId(regionId) != null;

    internal static bool IsEmerging(string regionId) => regionId != null && EmergingDefaults.ContainsKey(regionId);

    internal static string LegacyId(string regionId) => IsEmerging(regionId) ? LegacyEmergingId :
        LegacyIds.Contains(regionId) ? regionId : null;

    private static EconomyInfo FindEconomy(string economyCode)
    {
        if (economyCode == null) return null;
        if (EconomyData.ByCode.TryGetValue(economyCode, out var economy)) return economy.Playable ? economy : null;
        return economyCode.Length == 2 && ByIso2.Value.TryGetValue(economyCode, out economy) ? economy : null;
    }

    internal static string CanonicalEconomy(string economyCode) => FindEconomy(economyCode)?.Code;

    private static string RegionOf(EconomyInfo economy) => economy.Region == LegacyEmergingId ? economy.Market : economy.Region;

    internal static string ForEconomy(string economyCode) =>
        FindEconomy(economyCode) is { } economy ? RegionOf(economy) : null;

    internal static string ResolveRegion(string regionId, string economyCode = null)
    {
        if (LegacyId(regionId) == null) return null;
        if (economyCode == null) return regionId == LegacyEmergingId ? EmergingFallbackId : regionId;
        string actual = ForEconomy(economyCode);
        return regionId == actual || regionId == LegacyEmergingId && IsEmerging(actual) ? actual : null;
    }

    internal static string DefaultEconomy(string regionId) => IsEmerging(regionId) ? EmergingDefaults[regionId] :
        LegacyIds.Contains(regionId) ? EconomyData.Default(regionId) : null;

    internal static void ValidateAtlas(IReadOnlyDictionary<string, EconomyInfo> playable)
    {
        if (EmergingIds.Count != EmergingDefaults.Count || playable.Values.Any(e => !IsActive(RegionOf(e))))
            throw new FormatException("Invalid economic regions in world atlas");
        foreach (string id in ActiveIds)
            if (!playable.TryGetValue(DefaultEconomy(id), out var representative) || RegionOf(representative) != id)
                throw new FormatException("Missing representative economy for " + id);
    }

    internal static IReadOnlyList<EconomyInfo> Economies(string regionId) => regionId == LegacyEmergingId
        ? LegacyEmergingMembers.Value
        : IsActive(regionId) && Members.Value.TryGetValue(regionId, out var members) ? members : Array.Empty<EconomyInfo>();

    private static readonly Lazy<IReadOnlyList<EconomyInfo>> LegacyEmergingMembers = new(() =>
        Array.AsReadOnly(EconomyData.All.Where(e => e.Region == LegacyEmergingId).ToArray()));

    internal static string Label(string regionId) => LegacyIds.Contains(regionId) ? Loc.Tr("opening.area." + regionId) : WorldAtlas.Label(regionId);
}
