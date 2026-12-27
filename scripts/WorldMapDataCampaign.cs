using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class WorldMapData
{
    internal static WorldMapArchive FromOpening(WorldAnnualCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        int year = candidate.Cutoff.Year;
        return WorldMapArchive.Create(year, candidate.Years.Select(row => FromAnnual(WorldMapPeriod.YearEnd(row.Year), row.Regions)),
            FromAnnual(WorldMapPeriod.Opening(year), candidate.Snapshot.Regions));
    }

    private static WorldMapPeriodSnapshot FromAnnual(WorldMapPeriod period, IReadOnlyList<WorldAnnualRegion> regions)
    {
        var observations = new List<WorldMapObservation>();
        var precision = period.Kind == WorldMapPeriodKind.Opening ? WorldMapPrecision.Day : WorldMapPrecision.Year;
        foreach (var row in regions)
        {
            var source = Array.AsReadOnly(new[] { "annual-world/public-regional-observations" });
            var macroSources = Array.AsReadOnly(new[] { row.MacroSource });
            observations.Add(new(row.RegionId, WorldMapMetricId.ComputerAdoption, WorldMapMetrics.Adoption(row.ComputerUsers,
                row.Population, row.Population, WorldMapStatus.Estimate, period.Date, row.AdoptionMethod, source, precision)));
            Add(WorldMapMetricId.Population, row.Population, row.MacroSource, WorldMapStatus.Estimate, macroSources);
            Add(WorldMapMetricId.PurchasingPower, (double)row.IncomePerConsumer, row.MacroSource, WorldMapStatus.Estimate, macroSources);
            Add(WorldMapMetricId.ComputerUsers, row.ComputerUsers, row.AdoptionMethod, WorldMapStatus.Estimate);
            Add(WorldMapMetricId.InternetUsers, row.InternetUsers, row.AdoptionMethod, WorldMapStatus.Estimate);
            Add(WorldMapMetricId.InstalledComputers, row.InstalledComputers, "annual-world/installed-computers/v1");
            Add(WorldMapMetricId.ActiveCompanies, row.ActiveFirms, "annual-world/registered-headquarters/v1");
            if (period.Kind == WorldMapPeriodKind.YearEnd)
            {
                Add(WorldMapMetricId.HardwareSales, row.HardwareSales, "annual-world/completed-hardware-sales/v1");
                Add(WorldMapMetricId.GameReleases, row.GameReleases, "annual-world/game-releases-by-publisher-region/v1");
                Add(WorldMapMetricId.GameSales, row.GameSales, "annual-world/completed-game-sales/v1");
            }

            void Add(WorldMapMetricId metric, double value, string method, WorldMapStatus status = WorldMapStatus.Derived,
                IReadOnlyList<string> sources = null) => observations.Add(new(row.RegionId, metric,
                new(value, status, 1, period.Date, null, null, sources ?? source, method, precision)));
        }
        return new(period, observations);
    }
}

public partial class GameManager
{
    internal MapFrame ReadWorldMap(WorldMapQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        bool guest = GlobalSettings.MultiplayerCareerSaves && StudioMultiplayer.Instance is not { IsHost: true };
        var archive = HasIndustryCampaign && !guest ? AnnualHistory?.MapArchive : null;
        int year = Math.Clamp(CalendarYearAt(GameMonth), WorldOpening.Years[0], DateOnly.MaxValue.Year);
        int day = Math.Min(_calendar.DayIndex(GameMonth, MonthProgress) + 1, DateTime.DaysInMonth(year, MonthInYear));
        var date = new DateOnly(year, MonthInYear, day);
        WorldMapPeriodSnapshot current = null;
        if (!guest && query.SourceMode == WorldMapSourceMode.Career)
        {
            int closed = HasIndustryCampaign ? Math.Min(GameMonth, Industry.LastMonth) : GameMonth;
            if (closed > 0)
            {
                int throughYear = Math.Clamp(CalendarYearAt(closed - 1), WorldOpening.Years[0], DateOnly.MaxValue.Year);
                int throughMonth = (closed - 1) % 12 + 1;
                if (throughMonth != 12 || archive?.ClosedYears.LastOrDefault()?.Period.Year != throughYear)
                    current = CaptureWorldMapPeriod(WorldMapPeriod.ThroughMonth(throughYear, throughMonth), closed, includeLiveRegistry: false);
            }
            else if (archive == null && HasStudioClock)
                current = CaptureWorldMapPeriod(WorldMapPeriod.Opening(year), closed, includeLiveRegistry: false);
        }
        return WorldMapData.Read(query, archive, current, asOf: date);
    }

    internal WorldMapPeriodSnapshot CaptureWorldMapPeriod(WorldMapPeriod period) =>
        CaptureWorldMapPeriod(period, GameMonth, includeLiveRegistry: true);

    private WorldMapPeriodSnapshot CaptureWorldMapPeriod(WorldMapPeriod period, int closed, bool includeLiveRegistry)
    {
        var observations = new List<WorldMapObservation>();
        var precision = period.Kind switch
        {
            WorldMapPeriodKind.Opening => WorldMapPrecision.Day,
            WorldMapPeriodKind.YearEnd => WorldMapPrecision.Year,
            _ => WorldMapPrecision.Month
        };
        var industry = HasIndustryCampaign ? Industry : null;
        var installed = closed > 0 ? ReadWorldMapInstalledComputers(industry, closed) : null;
        var companies = includeLiveRegistry ? industry?.Population?.Active : null;
        Dictionary<string, int> byHeadquarters = null;
        if (companies is { Count: > 0 })
        {
            var headquarters = companies.GroupBy(company => company.Id).Select(group => group.First()).Select(company =>
                company.Id == 0 ? HomeRegion : company.RegisteredOffice?.Region).ToArray();
            if (headquarters.All(EconomicRegionCatalog.IsActive))
                byHeadquarters = headquarters.GroupBy(region => region, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        }

        foreach (string region in EconomicRegionCatalog.ActiveIds)
        {
            var census = WorldOpening.ReadRegionalUsers(period.Year, region);
            if (census != null)
            {
                var population = census.Population;
                Add(WorldMapMetricId.Population, population.Value, population.MethodId, "data/economy/atlas.json",
                    population.Status == "scenario" ? WorldMapStatus.Scenario : WorldMapStatus.Estimate);
                int evidenceYear = Math.Max(WorldOpening.Years[0], period.Year - 1);
                Add(WorldMapMetricId.PurchasingPower, EmpireRegionalEconomyData.Annual(region, evidenceYear).IncomePerConsumer,
                    "economy-atlas/lagged-household-income/v1", "data/economy/source/02_经济体用户规模与三阶层付费能力_1960-2030.csv",
                    WorldMapStatus.Estimate, "lagged_income_per_consumer");
            }
            if (byHeadquarters != null)
                Add(WorldMapMetricId.ActiveCompanies, byHeadquarters.GetValueOrDefault(region), "registry-headquarters/v1", "career/company-register");
            if (closed > 0)
            {
                bool covered = installed.TryGetValue(region, out double stock);
                observations.Add(new(region, WorldMapMetricId.InstalledComputers, new(covered ? stock : null,
                    covered ? WorldMapStatus.Estimate : WorldMapStatus.Missing, null, period.Date, null, null,
                    covered ? InstalledComputerSources : [], "career/retained-computer-stock/v1", precision,
                    covered ? "tracked_installed_computers" : "incomplete_installed_computer_stock")));
            }
            if (closed > 0 && industry?.Empire?.Markets?.GetValueOrDefault(region) is { } market &&
                market.Books.LastOrDefault()?.Month == closed)
            {
                var books = market.Books.Where(book => book.Month > closed - period.Month && book.Month <= closed).ToArray();
                if (books.Length == period.Month)
                    Add(WorldMapMetricId.HardwareSales, books.Sum(book => (long)book.Sales[1]), "career-pc-sell-through/v1",
                        "career/regional-hardware-book", note: "tracked_household_devices");
            }

            void Add(WorldMapMetricId metric, double value, string method, string source,
                WorldMapStatus status = WorldMapStatus.Derived, string note = null) => observations.Add(new(region, metric,
                    new(value, status, null, period.Date, null, null, [source], method, precision, note)));
        }
        return new(period, observations);
    }
}
