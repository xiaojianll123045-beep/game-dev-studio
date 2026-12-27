using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal static class FixF04MarketRules
{
    private static readonly Lazy<JsonElement> Data = new(() =>
    {
#if GAME_LOOSE_DATA
        using var document = JsonDocument.Parse(LooseData.ReadText("fix_f04_market.json"));
#else // Standalone rule probes embed their fixture without Godot.
        using var stream = typeof(FixF04MarketRules).Assembly.GetManifestResourceStream("fix_f04_market.json");
        using var document = JsonDocument.Parse(stream ?? throw new InvalidOperationException("Missing F04 market balance"));
#endif
        return document.RootElement.Clone();
    });

    internal static double Value(string key) => Data.Value.GetProperty(key).GetDouble();

    private static bool TryProfile(JsonElement profiles, string region, out JsonElement profile)
    {
        profile = default;
        return region != null && (profiles.TryGetProperty(region, out profile) ||
            EconomicRegionCatalog.IsEmerging(region) && profiles.TryGetProperty(EconomicRegionCatalog.LegacyEmergingId, out profile));
    }

    internal static double Adoption(RegionalMarketPool pool, string region, int year, int monthOfYear,
        int launchYear, int launchMonthOfYear)
    {
        if (pool is RegionalMarketPool.Hardware or RegionalMarketPool.OperatingSystem) return 1;
        var profile = Data.Value.GetProperty("pools").GetProperty(pool.ToString());
        int start = profile.GetProperty("start").GetInt32();
        int firstMonth = 1;
        if (pool == RegionalMarketPool.ConsoleGame)
        {
            if (launchYear == 0) return 0;
            start = launchYear;
            firstMonth = launchMonthOfYear;
        }
        else if (profile.TryGetProperty("regions", out var regions) && TryProfile(regions, region, out var regionalStart))
            start = regionalStart.GetInt32();
        double elapsed = year - (double)start + (monthOfYear - firstMonth) / 12d;
        if (elapsed < 0) return 0;
        double initial = profile.GetProperty("initial").GetDouble();
        double growth = profile.GetProperty("growth").GetDouble();
        return 1 / (1 + (1 / initial - 1) * Math.Exp(-growth * elapsed));
    }

    internal static double GameMonthlyPurchases(RegionalMarketPool pool, string region, int year, int monthOfYear,
        double devices, int launchYear, int launchMonthOfYear = 1)
    {
        double annual = pool switch
        {
            RegionalMarketPool.ConsoleGame => Value("consoleAnnualPurchases"),
            RegionalMarketPool.Mobile => Value("mobileAnnualAcquisitions"),
            _ => Value("pcAnnualPurchases")
        };
        // These are purchase opportunities per active device, not assigned sales. Begin diffusion at
        // this cohort's recorded launch, not at a historical category date from the calibration file.
        var profile = Data.Value.GetProperty("pools").GetProperty(pool.ToString());
        double months = (year - (double)launchYear) * 12 + monthOfYear - launchMonthOfYear;
        if (months < 0 || devices <= 0) return 0;
        double initial = profile.GetProperty("initial").GetDouble();
        double growth = profile.GetProperty("growth").GetDouble();
        return devices * annual / 12 / (1 + (1 / initial - 1) * Math.Exp(-growth * months / 12));
    }

    private static readonly int GameGenreCount = Enum.GetValues<GameGenre>().Length;
    // No cross-era genre share series is available in the project. Use a neutral equal prior;
    // actual within-genre conversion still depends on catalog, price, quality and distribution.
    internal static double GameGenreBudget(GameGenre genre, double monthlyPlatformPurchases) =>
        (uint)genre < (uint)GameGenreCount ? monthlyPlatformPurchases / GameGenreCount : 0;

    internal static double OpeningDevices(string region, int form, int year)
    {
        string parent = EconomicRegionCatalog.LegacyId(region);
        int regionIndex = parent switch
        {
            "NA" => 0, "EU" => 1, "EA" => 2, "EM" => 3, "AU" => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(region))
        };
        double share = EmpireRegionalEconomyData.MarketShare(region, year);
        var anchors = Data.Value.GetProperty("openingDevicesMillions").EnumerateObject().ToArray();
        double Count(JsonProperty anchor) => anchor.Value[regionIndex][form].GetDouble() * 1_000_000 * share;
        for (int index = 1; index < anchors.Length; index++)
        {
            int last = int.Parse(anchors[index].Name, System.Globalization.CultureInfo.InvariantCulture);
            if (year > last) continue;
            int first = int.Parse(anchors[index - 1].Name, System.Globalization.CultureInfo.InvariantCulture);
            double progress = Math.Clamp((year - first) / (double)(last - first), 0, 1);
            return Count(anchors[index - 1]) * (1 - progress) + Count(anchors[index]) * progress;
        }
        return Count(anchors[^1]);
    }

    internal static int SystemLaunch(string system, string region, int fallback) =>
        Data.Value.GetProperty("historicalRegionalLaunch").TryGetProperty(system, out var launches) &&
        launches.TryGetProperty(HistoricalConsoleProfile(system, region), out var year) ? year.GetInt32() : fallback;

    internal static int B02SystemLaunchMonth(string system, string region, int fallback) =>
        Data.Value.GetProperty("b02HistoricalRegionalFirstMonth").TryGetProperty(system, out var launches) &&
        launches.TryGetProperty(HistoricalConsoleProfile(system, region), out var month) ? month.GetInt32() : fallback;

    // A country anchor carries historical launch evidence to its region without granting distribution rights.
    private static string HistoricalConsoleProfile(string system, string region) =>
        EconomicRegionCatalog.IsEmerging(region) &&
        Data.Value.GetProperty("b02HistoricalEmergingConsoleOrigins").TryGetProperty(system, out var origin) &&
        EconomicRegionCatalog.ForEconomy(origin.GetProperty("economy").GetString()) == region
            ? EconomicRegionCatalog.LegacyEmergingId : region;

    // Explicit regional footprints prevent missing entries from silently importing launch-day supply.
    internal static bool B02HistoricalConsoleRegion(string system, string region) =>
        EconomicRegionCatalog.LegacyId(region) != null &&
        (!Data.Value.GetProperty("b02HistoricalConsoleRegions").TryGetProperty(system, out var regions) ||
            regions.EnumerateArray().Any(entry => entry.GetString() == HistoricalConsoleProfile(system, region)));

    // Calendars are YYYYMM, inclusive last retail shipment. Regional dates override family estimates.
    internal static int? B02HistoricalConsoleLastSale(string system, string region) =>
        Data.Value.GetProperty("b02HistoricalConsoleLastSale").TryGetProperty(system, out var dates) &&
        (dates.TryGetProperty(HistoricalConsoleProfile(system, region), out var date) || dates.TryGetProperty("*", out date)) ? date.GetInt32() : null;

    private static readonly Lazy<(string Region, (int Month, double Users)[] Anchors)> BallyBasicAudience = new(() =>
    {
        var profile = Data.Value.GetProperty("ballyBasicAudienceProxy");
        return (profile.GetProperty("region").GetString(), profile.GetProperty("anchors").EnumerateArray()
            .Select(row => (row[0].GetInt32(), row[1].GetDouble())).ToArray());
    });

    internal static (string Region, (int Month, double Users)[] Anchors) B02BallyBasicAudience => BallyBasicAudience.Value;

    internal sealed record HistoricalMicrocomputer(string Id, string Name, string Maker, int First, int Last, string System);

    private static readonly Lazy<HistoricalMicrocomputer[]> Microcomputers = new(() => Data.Value.GetProperty("historicalMicrocomputers")
        .EnumerateArray().Select(row => new HistoricalMicrocomputer(row.GetProperty("id").GetString(), row.GetProperty("name").GetString(),
            row.GetProperty("maker").GetString(), row.GetProperty("first").GetInt32(), row.GetProperty("last").GetInt32(),
            row.GetProperty("system").GetString())).ToArray());

    internal static IReadOnlyList<HistoricalMicrocomputer> HistoricalMicrocomputers => Microcomputers.Value;

    internal static string[] Languages(string region) => TryProfile(Data.Value.GetProperty("languages"), region, out var profile)
        ? profile.EnumerateObject().Select(language => language.Name).ToArray() : Array.Empty<string>();

    internal static double LanguageShare(string region, string language) => region != null && language != null &&
        TryProfile(Data.Value.GetProperty("languages"), region, out var profile) && profile.TryGetProperty(language, out var share)
        ? share.GetDouble() : 0;

    internal static double ImportShare(double destination, double origin, double friction, double connectivity, bool locked) =>
        locked || origin * (1 + friction) >= destination ? 0 :
        Math.Min(Value("physicalImportsMaxShare"), (1 - origin * (1 + friction) / destination) * connectivity);

    internal static double CatalogValue(System.Collections.Generic.IEnumerable<double> quality) =>
        Value("catalogScale") * Math.Log(1 + quality.Sum(score => Math.Clamp(score, 0, 1)));
}
