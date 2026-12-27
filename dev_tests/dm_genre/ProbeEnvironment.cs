#if DM_GENRE_PROBE
using System.Collections.Generic;

// Replace host-only inputs, leaving all five genre files and their rules linked directly.
public partial class GameManager
{
    internal DmCoreState DynamicMarket { get; } = new();
    internal DmCoreMonth DynamicMarketMonth { get; set; }
    internal bool HasIndustryCampaign { get; set; } = true;
    internal int Year { get; set; } = 1996;
    internal bool Online { get; set; }
    internal int CalendarYearAt(int month) => Year;
    internal bool CommercialInternetAvailable() => Online;
}

public sealed class DmCoreState
{
    public DmGenreState Genre { get; set; } = new();
#if DM_GENRE_PAGE_PROBE
    public object CountryUnits { get; set; }
    public DmEnterpriseState Enterprise { get; set; }
    public object UnitMigration { get; set; }
#endif
}

#if DM_GENRE_PAGE_PROBE
public sealed class DmEnterpriseState
{
    public object Migration { get; set; }
}

internal static class DmUnitIntegrationMigration
{
    internal const string MarketPath = "/industryCampaign/Kernel/DynamicMarket";
}
#endif

internal sealed record DmCoreMonth(int Month, int Seed)
{
    internal DmRetailMonth Retail { get; set; }
}

internal sealed class DmRetailMonth
{
    internal HashSet<(string Region, string Product)> Managed { get; } = [];
}

internal sealed record GameProject(string ExistingDesktopId, ProbeGenre Genre);
internal enum ProbeGenre { PZL }

internal static class EconomicRegionCatalog
{
    internal static string CanonicalEconomy(string economyId) => ForEconomy(economyId) != null ? economyId : null;
    internal static string ForEconomy(string economyId) => economyId switch
    {
        "USA" => "NA",
        "JPN" => "EA",
        "DEU" => "EU",
        _ => null
    };
}

internal static class EconomyData
{
    internal sealed record ProbeEconomy(long Population, long Computers, long Internet);
    internal static ProbeEconomy Get(string economyId, int year) =>
        new(10_000, 1_000, year >= 1990 ? 1_000 : 0);
}
#endif
