using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using WorldEconomy;

public partial class GameManager
{
    private WorldOpening _regionalOpening;
    private int _regionalOpeningYear;
    private EmpireScenario _regionalScenario;
    private EmpireScenario _regionalRules;

    internal EmpireScenario OpeningRegionalRules
    {
        get {
            var scenario = EmpireRules.Value;
            var snapshot = OpeningSnapshot;
            int openingYear = _calendar.StartYear;
            if (openingYear == _regionalOpeningYear && ReferenceEquals(snapshot, _regionalOpening) &&
                ReferenceEquals(scenario, _regionalScenario)) return _regionalRules;
            int decade = Math.Clamp((openingYear - 1960) / 10, 0, 7);
            int legacyIndex = openingYear >= 2030 ? 2 : openingYear >= 2000 ? 1 : 0;
            var regions = EconomicRegionCatalog.ActiveIds.Select(id => {
                string legacy = EconomicRegionCatalog.LegacyId(id);
                bool split = id != legacy;
                var region = scenario.Regions.FirstOrDefault(r => r.Id == id) ?? scenario.Regions.First(r => r.Id == legacy);
                var opening = snapshot?.Regions.FirstOrDefault(row => row.Id == id);
                var legacyOpening = split ? snapshot?.Regions.FirstOrDefault(row => row.Id == legacy) : null;
                double Share(int year) => region.Id == id ? 1 : EmpireRegionalEconomyData.MarketShare(id, year);
                double income = region.Id == id ? 1 : EmpireRegionalEconomyData.IncomeFactor(id, openingYear);
                double market = opening?.MarketMillions ??
                    (legacyOpening?.MarketMillions ?? region.DecadeMarkets?[decade] ?? region.Tam[legacyIndex]) * Share(openingYear);
                return region with { Id = id, Zh = split ? EconomicRegionCatalog.Label(id) : region.Zh,
                    En = split ? EconomicRegionCatalog.Label(id) : region.En, Power = region.Power * income,
                    Tam = split ? region.Tam.Select((n, i) => n * Share(i == 0 ? 1980 : i == 1 ? 2000 : 2030)).ToArray() : region.Tam,
                    DecadeMarkets = split ? region.DecadeMarkets?.Select((n, i) => n * Share(1960 + i * 10)).ToArray() : region.DecadeMarkets,
                    Labor = opening?.LaborIndex ?? (legacyOpening?.LaborIndex ?? region.Labor) * Math.Sqrt(income),
                    Piracy = opening?.PiracyIndex ?? legacyOpening?.PiracyIndex ?? region.Piracy, OpeningMarketUnits = 1e6 * market };
            }).ToArray();
            _regionalOpening = snapshot;
            _regionalOpeningYear = openingYear;
            _regionalScenario = scenario;
            return _regionalRules = scenario with { Regions = regions };
        }
    }

    private decimal? _legacyEmergingIncome;
    private WorldOpening _legacyEmergingIncomeSnapshot;
    private int _legacyEmergingIncomeYear;

    private decimal LegacyEmergingIncome
    {
        get {
            var snapshot = OpeningSnapshot;
            int year = _calendar.StartYear;
            if (_legacyEmergingIncome is decimal cached && _legacyEmergingIncomeYear == year &&
                ReferenceEquals(_legacyEmergingIncomeSnapshot, snapshot)) return cached;
            decimal value = OpeningMacroSeed("EM").IncomeIndex;
            _legacyEmergingIncome = value;
            _legacyEmergingIncomeYear = year;
            _legacyEmergingIncomeSnapshot = snapshot;
            return value;
        }
    }

    private RegionalMacroSeed OpeningMacroSeed(string region)
    {
        var scenarioRegion = OpeningRegionalRules.Regions.FirstOrDefault(r => r.Id == region);
        var snapshot = OpeningSnapshot;
        OpeningMetric Observation(string id, string key, string unit)
        {
            var data = snapshot?.Regions.FirstOrDefault(row => row.Id == id)?.Data;
            return data != null && data.TryGetValue(key, out var metric) && metric.Unit == unit &&
                RegionalEconometrics.PredatesOpening(metric.Year, _calendar.StartYear) && metric.Value is > 0
                ? metric : null;
        }
        bool split = EconomicRegionCatalog.IsEmerging(region);
        string basis = split ? "EM" : region;
        double? population = split ? EmpireRegionalEconomyData.Annual(region, _calendar.StartYear).Population
            : Observation(region, "Population", "people")?.Value;
        var local = Observation(basis, "GniAtlasPerCapita", "USD/person");
        var reference = Observation("NA", "GniAtlasPerCapita", "USD/person");
        // The underlying values are current dollars. Quotients need a shared observation year.
        decimal income = RegionalEconometrics.OpeningIncome(local?.Year == reference?.Year ? local?.Value : null,
            reference?.Value, RegionalMarket.PurchasingPower(basis), RegionalMarket.PurchasingPower("NA"));
        if (split) income = Math.Clamp(income * (decimal)EmpireRegionalEconomyData.IncomeFactor(region, _calendar.StartYear), .35m, 1.35m);
        return new(population is double measured && measured < long.MaxValue ? (long)Math.Round(measured) : null,
            scenarioRegion?.OpeningMarketUnits ?? 1e6 * (snapshot?.Area("EM").MarketMillions ??
                OpeningRegionalRules.Regions.Where(r => EconomicRegionCatalog.IsEmerging(r.Id)).Sum(r => r.OpeningMarketUnits ?? 0) / 1e6), income);
    }

    private void InstallOpeningEconomy()
    {
        if (GameMonth != 0 || EBook.Founding != null) return;
        var book = EBook;
        int openingYear = _calendar.StartYear;
        // Built-in history is only used to establish opening context. Explicit custom scenario events stay opt-in.
        book.ScenarioEvents = economyScenarioEvents.Where(row => row.Fact.Effective.Year >= openingYear).ToImmutableArray();
        foreach (var row in EconomyHistoryRegistry.Where(row => HistoricalOpening.Contains(openingYear,
            row.Fact.Effective.Year, row.Fact.Effective.Month)).OrderBy(row => row.Fact.Effective)) {
            if (book.News.Any(item => item.Month == 0 && item.Id == row.Fact.Id)) continue;
            var fact = row.Fact;
            book.News.Add(new(0, null, fact.Id, "historical", null) { Origin = fact.Origin, Effective = fact.Effective });
        }
        if (!HasIndustryCampaign) return;
        var census = EconomicCensus(); var stocks = EconomicStock();
        var regions = ImmutableArray.CreateBuilder<Region>();
        var jobseekers = F21RegionalJobseekers();
        foreach (var area in ActiveEconomyAreas) {
            var local = census[area];
            var sectors = Enum.GetValues<Product>().Select(product => {
                decimal price = product switch { Product.Chips => EconomyRules.ChipBase,
                    Product.Games => EconomyRules.GameBase, _ => EconomyRules.DeviceBase };
                return new Sector(product, price, price, product != Product.Games, product != Product.Chips,
                    stocks.GetValueOrDefault((area, product)));
            }).ToImmutableArray();
            // The measured national GDP series describes a different population from the game's firms.
            // The first observed industry period establishes its output basket in the normal close.
            regions.Add(new(area, sectors, local.Employed + jobseekers[area], local.Employed, local.Firms,
                area == EconomyHome ? (decimal)Loan.Principal : 0, local.Floor, local.Occupied, 1, 1,
                null, null, null, null, Enum.GetValues<Imbalance>().Select(k => new Pressure(k)).ToImmutableArray()) {
                    Jobseekers = jobseekers[area], OpeningUnemployment = EconomyClose.Ratio(jobseekers[area], local.Employed + jobseekers[area]),
                    MacroSeed = OpeningMacroSeed(area.ToString())
                });
        }
        EBook.CompanyAreas = Population.Active.Where(c => c.Id != 0).ToDictionary(c => c.Id, FirmArea);
        book.Founding = new(openingYear, 0, Industry.Replay?.Seed ?? (ulong)(uint)MarketRivals.Seed, regions.ToImmutable());
    }
}
