using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

internal sealed record OpeningObservation(string Area, int Year, double Value, string Source);
internal sealed record OpeningUserFact(double Value, string Status, int? ReferenceYear, string Area, string MethodId,
    string[] Sources, string NoteEn, string NoteZh);
internal sealed record OpeningRegionalUsers(OpeningUserFact Population, OpeningUserFact InternetUsers,
    OpeningUserFact ComputerUsers);
internal sealed record OpeningAsset(string Id, int Year, int? Month, string Source);
internal sealed record OpeningMetric(double? Value, string Unit, string Status, string Area, int? Year,
    string[] Sources, string NoteEn, string NoteZh)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Estimated { get; init; }
    internal bool IsEstimate => Status == "estimate" || Estimated;
}
internal sealed record OpeningRegion(string Id, string StandardCash, double MarketMillions, double LaborIndex,
    double PiracyIndex, double GridIndex, double ChipCostFactor, int ExtraChipMonths, string Hemisphere,
    string Source, Dictionary<string, OpeningObservation> Observations, string[] Pending)
{
    // Schema 1 saves predate the data notes and keep the historical billing fallback.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, OpeningMetric> Data { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CommercialElectricityCny { get; init; }
}
internal sealed record WorldOpening(int Schema, int Year, string AsOf, bool Future, OpeningRegion[] Regions,
    string[] Technology, OpeningAsset[] Assets, bool ServicesOnly, string ServiceKey, float ServiceReward,
    int ServiceMonths, double RosterScale, string Source, string ServiceSource, string EconomicSource, string RosterSource, string[] Pending)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ServiceRewardBasisPoints { get; init; }

    internal float ServiceRewardFor(string foundingRegion)
    {
        if (ServiceRewardBasisPoints is not int share || !OpeningAmount.TryRead(Area(foundingRegion).StandardCash, out var standard))
            return ServiceReward;
        return standard.WholeShare(share, 10_000);
    }

    internal static readonly int[] Years = [1960, 1970, 1980, 1990, 2000, 2010, 2020, 2030];
    // Packaged and previously saved opening snapshots use the original five profiles.
    internal static readonly string[] RegionIds = EconomicRegionCatalog.LegacyIds.ToArray();
    internal const int CurrentSchema = 2;
    private static readonly string[] MetricKeys = ["Population", "Gdp", "Growth", "Inflation", "HouseholdAdoption",
        "MarketMillions", "GniAtlasPerCapita", "LaborIndex", "PiracyIndex", "ElectricityAccess", "ElectricityUse",
        "GridIndex", "CommercialElectricity", "CommercialElectricityCny", "ChipCostFactor", "ExtraChipMonths"];
    private static readonly string[] IntegratedMetricKeys = ["Internet", "FixedBroadband", "MobileCellular", "FixedTelephone", "LandPricePerM2"];
    private static readonly Dictionary<int, WorldOpening> snapshots = new();
    internal static WorldOpening For(int year)
    {
        if (!Years.Contains(year)) return null;
        if (snapshots.TryGetValue(year, out var snapshot)) return snapshot;
        snapshot = JsonSerializer.Deserialize<WorldOpening>(FileAccess.GetFileAsString($"res://scripts/world_start/{year}.json"));
        Validate(snapshot, year, requireIntegratedMetrics: true);
        if (snapshot.Schema != CurrentSchema) throw new JsonException($"Missing opening data for {year}");
        return snapshots[year] = snapshot;
    }
    internal static void Validate(WorldOpening snapshot, int year, bool requireIntegratedMetrics = false)
    {
        if (snapshot == null || snapshot.Schema is not (1 or CurrentSchema) || snapshot.Year != year || snapshot.AsOf != $"{year}-01-01" ||
            snapshot.Assets == null || snapshot.Assets.Any(a => a == null || string.IsNullOrWhiteSpace(a.Id) || string.IsNullOrWhiteSpace(a.Source)) ||
            snapshot.Technology == null || snapshot.ServiceKey is not ("calculation" or "batch" or "software") ||
            snapshot.Regions == null || snapshot.Regions.Any(r => r == null || r.Observations == null) ||
            !snapshot.Regions.Select(r => r.Id).SequenceEqual(RegionIds) || snapshot.Regions.Any(r =>
                !OpeningAmount.TryRead(r.StandardCash, out _) || r.MarketMillions <= 0 || r.ExtraChipMonths < 0 || r.ChipCostFactor < 1 ||
                r.Observations.Values.Any(v => v == null || v.Year >= year || string.IsNullOrWhiteSpace(v.Source))) ||
            !(snapshot.RosterScale > 0 && snapshot.RosterScale <= 1) || snapshot.ServiceMonths < 1 || snapshot.ServiceReward <= 0 || snapshot.ServiceRewardBasisPoints is < 1 or > 10_000)
            throw new JsonException($"Invalid world opening {year}");
        if (snapshot.Schema == CurrentSchema) ValidateData(snapshot, requireIntegratedMetrics);
    }

    private static void ValidateData(WorldOpening snapshot, bool requireIntegratedMetrics)
    {
        int year = snapshot.Year;
        if (snapshot.Future != (year == Years[^1]) || snapshot.Technology.Any(IsClimateTechnology) ||
            snapshot.Assets.Any(asset => IsClimateTechnology(asset.Id)))
            throw new JsonException($"Invalid world opening inventory {year}");
        foreach (var region in snapshot.Regions) {
            // Earlier schema 2 saves carry their original dictionary. Packaged snapshots carry the full source matrix.
            if (region.Data == null || MetricKeys.Any(key => !region.Data.ContainsKey(key)) ||
                requireIntegratedMetrics && IntegratedMetricKeys.Any(key => !region.Data.ContainsKey(key)))
                throw new JsonException($"Missing opening data {year}/{region.Id}");
            foreach (var (key, metric) in region.Data) {
                if (metric == null || metric.Status is not ("observed" or "derived" or "estimate" or "scenario") ||
                    (metric.Status == "scenario") != snapshot.Future ||
                    string.IsNullOrWhiteSpace(metric.Unit) || string.IsNullOrWhiteSpace(metric.Area) ||
                    string.IsNullOrWhiteSpace(metric.NoteEn) || string.IsNullOrWhiteSpace(metric.NoteZh) ||
                    metric.Sources == null || metric.Sources.Any(source => !IsSourceUrl(source)) ||
                    (!metric.IsEstimate && (metric.Value == null || metric.Year == null || metric.Sources.Length == 0)) ||
                    metric.Value is double value && !double.IsFinite(value) ||
                    (metric.Year >= year && !(key == "LaborIndex" && year == 1980 && region.Id == "NA" && metric.Year == year)))
                    throw new JsonException($"Invalid opening data {year}/{region.Id}/{key}");
                if (IntegratedMetricKeys.Contains(key) && (!IsValidIntegratedMetric(key, metric) ||
                    region.Pending?.Count(item => item == key) != (metric.IsEstimate ? 1 : 0)))
                    throw new JsonException($"Invalid opening source or pending marker {year}/{region.Id}/{key}");
            }
            var data = region.Data;
            if (data["MarketMillions"].Value != region.MarketMillions || data["LaborIndex"].Value != region.LaborIndex ||
                data["PiracyIndex"].Value != region.PiracyIndex || data["GridIndex"].Value != region.GridIndex ||
                data["ChipCostFactor"].Value != region.ChipCostFactor || data["ExtraChipMonths"].Value != region.ExtraChipMonths ||
                region.CommercialElectricityCny is not > 0 || data["CommercialElectricityCny"].Value != region.CommercialElectricityCny ||
                data["CommercialElectricityCny"].Unit != "CNY/kWh" ||
                data["CommercialElectricity"].Value is not > 0 || region.LaborIndex <= 0 || region.GridIndex <= 0 ||
                region.PiracyIndex is < 0 or > 1 || data["HouseholdAdoption"].Value is < 0 or > 100 ||
                data["ElectricityAccess"].Value is < 0 or > 100 || data["ElectricityUse"].Value < 0)
                throw new JsonException($"Opening data does not match snapshot {year}/{region.Id}");
        }
    }

    private static bool IsValidIntegratedMetric(string key, OpeningMetric metric)
    {
        if (metric.Value == null && (!metric.IsEstimate || metric.Year != null)) return false;
        if (metric.Value != null && (metric.Year is not > 0 || metric.Sources.Length == 0)) return false;
        return key switch {
            "Internet" => metric.Unit == "%" && metric.Value is not (< 0 or > 100),
            "FixedBroadband" or "MobileCellular" => metric.Unit == "subscriptions/100 people" && metric.Value is not < 0,
            "FixedTelephone" => (metric.Unit is "subscriptions/100 people" or "main stations/100 people") && metric.Value is not < 0,
            "LandPricePerM2" => metric.Value == null ? metric.Unit == "m²" && metric.Sources.Length == 0
                : metric.Value > 0 && metric.Unit.Length == 6 && metric.Unit.EndsWith("/m²", StringComparison.Ordinal) &&
                    metric.Unit.Take(3).All(ch => ch is >= 'A' and <= 'Z'),
            _ => false
        };
    }

    private static bool IsSourceUrl(string source) =>
        Uri.TryCreate(source, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps;

    internal static bool IsClimateTechnology(string id) => id?.StartsWith("climate.", StringComparison.Ordinal) == true;
    internal OpeningRegion Area(string id)
    {
        string profile = EconomicRegionCatalog.LegacyId(id);
        return Regions.First(r => r.Id == profile);
    }

    private static readonly Lazy<Dictionary<string, OpeningRegionalUsers[]>> AnnualUsers = new(LoadAnnualUsers);

    internal OpeningRegionalUsers ReadRegionalUsers(string regionId) => ReadRegionalUsers(Year, regionId);

    internal static OpeningRegionalUsers ReadRegionalUsers(int year, string regionId) =>
        year >= Years[0] && year <= Years[^1] && regionId != null && AnnualUsers.Value.TryGetValue(regionId, out var rows)
            ? rows[year - Years[0]] : null;

    private static Dictionary<string, OpeningRegionalUsers[]> LoadAnnualUsers()
    {
        var result = new Dictionary<string, OpeningRegionalUsers[]>(StringComparer.Ordinal);
        foreach (string id in EconomicRegionCatalog.ActiveIds.Append(EconomicRegionCatalog.LegacyEmergingId)) {
            var members = EconomicRegionCatalog.Economies(id);
            if (members.Count == 0) throw new JsonException($"Missing economies for {id}");
            var series = new OpeningRegionalUsers[Years[^1] - Years[0] + 1];
            for (int i = 0; i < series.Length; i++) {
                int year = Years[0] + i;
                var census = EmpireRegionalEconomyData.Annual(id, year);
                string status = year == 2030 ? "scenario" : "estimate";
                string en = $"Sum of annual model data for {members.Count} economies in this region.";
                string zh = $"按本地区 {members.Count} 个经济体的年度模型数据汇总。";
                OpeningUserFact Fact(long value, string method) => new(value, status, year, id, method, [], en, zh);
                series[i] = new(Fact(census.Population, "economy_population"), Fact(census.Internet, "economy_internet_users"),
                    Fact(census.Computers, "economy_computer_users"));
            }
            result.Add(id, series);
        }
        return result;
    }
}

internal sealed record CareerOpening(int Year, string Region, string Capital, string Standard)
{
    internal WorldOpening Snapshot { get; init; }
    public string[] PresetIds { get; init; }
    public string HeadquartersRegion { get; init; }
    public string HeadquartersEconomy { get; init; }
    public string Economy { get; init; }
    internal static bool ValidEconomy(string region, string code) =>
        code != null && EconomicRegionCatalog.ResolveRegion(region, code) != null;
    internal bool Custom => Capital != Standard;
    internal static CareerOpening Read(JsonElement root, SavedStudioClock clock, out OpeningAmount? balance)
    {
        balance = null;
        if (!root.TryGetProperty("opening", out var node)) return null;
        var choice = node.Deserialize<CareerOpening>();
        string region = EconomicRegionCatalog.ResolveRegion(choice?.Region, choice?.Economy);
        string headquarters = EconomicRegionCatalog.ResolveRegion(choice?.HeadquartersRegion ?? choice?.Region,
            choice?.HeadquartersEconomy ?? (choice?.HeadquartersRegion == null ? choice?.Economy : null));
        if (choice == null || !clock.Calendar.IsIndustry || choice.Year != clock.Calendar.StartYear ||
            !WorldOpening.Years.Contains(choice.Year) || region == null || headquarters == null ||
            !OpeningAmount.TryRead(choice.Capital, out var capital) || choice.Capital != capital.ToString() ||
            !OpeningAmount.TryRead(choice.Standard, out var standard) || choice.Standard != standard.ToString() ||
            !OpeningAmount.TryRead(node.GetProperty("Balance").GetString(), out var saved, true) ||
            saved.Projection != (root.TryGetProperty("meta", out var header) ? header : root).GetProperty("Money").GetSingle())
            throw new JsonException("Invalid opening or wallet");
        var snapshot = node.GetProperty("Snapshot").Deserialize<WorldOpening>();
        WorldOpening.Validate(snapshot, choice.Year);
        if (choice.Standard != snapshot.Area(region).StandardCash) throw new JsonException("Opening standard differs from snapshot");
        bool hasHeadquarters = choice.HeadquartersRegion != null || choice.HeadquartersEconomy != null;
        choice = choice with {
            Snapshot = snapshot, Region = region,
            Economy = EconomicRegionCatalog.CanonicalEconomy(choice.Economy) ?? EconomicRegionCatalog.DefaultEconomy(region),
            HeadquartersRegion = hasHeadquarters ? headquarters : null,
            HeadquartersEconomy = hasHeadquarters
                ? EconomicRegionCatalog.CanonicalEconomy(choice.HeadquartersEconomy) ?? EconomicRegionCatalog.DefaultEconomy(headquarters) : null
        };
        balance = saved;
        return choice;
    }
}

public partial class GameManager
{
    private CareerOpening _opening;
    internal string HomeRegion => Acquisition.Region switch
    {
        EconomicRegionCatalog.LegacyEmergingId => EconomicRegionCatalog.ResolveRegion(EconomicRegionCatalog.LegacyEmergingId,
            _opening?.HeadquartersEconomy ?? _opening?.Economy) ?? EconomicRegionCatalog.EmergingFallbackId,
        { } acquired => acquired,
        _ => _opening?.HeadquartersRegion ?? _opening?.Region ?? "NA"
    };
    internal string HomeEconomy
    {
        get
        {
            var region = HomeRegion;
            if (_opening?.HeadquartersEconomy is { } current && (_opening.HeadquartersRegion ?? _opening.Region) == region) return current;
            return _opening?.Region == region && _opening.Economy is { } founded ? founded : EconomicRegionCatalog.DefaultEconomy(region);
        }
    }
    internal WorldOpening OpeningSnapshot => _opening?.Snapshot;
    internal OpeningRegion OpeningArea => OpeningSnapshot?.Area(HomeRegion);
    internal void SetCareerOpening(int year, string region, string cash) => SetCareerOpening(year, region, cash, null);
    internal void SetCareerOpening(int year, string region, string cash, string economy)
    {
        var snapshot = WorldOpening.For(year);
        var operatingRegion = EconomicRegionCatalog.ResolveRegion(region, economy);
        if (_careerInitialized || snapshot == null || operatingRegion == null ||
            !OpeningAmount.TryReadStartingCash(cash, out var amount))
            throw new ArgumentException("Invalid career opening");
        _opening = new(year, operatingRegion, amount.ToString(), snapshot.Area(operatingRegion).StandardCash) {
            Snapshot = snapshot, Economy = EconomicRegionCatalog.CanonicalEconomy(economy) ?? EconomicRegionCatalog.DefaultEconomy(operatingRegion) };
        OpeningAchievementsAllowed = !_opening.Custom;
    }
    private OpeningRegion RivalOpeningSupply(IndustryRivalFirm firm) => PopulationCompany(firm.Name) is { } company
        ? OpeningSnapshot?.Area((company.RegisteredOffice ?? ResolveCompanyOffice(company)).Region) : null;
    partial void CollectOpeningPresets(List<string> ids);
    private void CaptureOpeningPresets()
    {
        if (_opening == null) return;
        var ids = new List<string>();
        CollectOpeningPresets(ids);
        _opening = _opening with { PresetIds = ids.ToArray() };
    }
    private void ApplyOpeningSnapshot()
    {
        var snapshot = OpeningSnapshot;
        int year = _calendar.StartYear;
        if (snapshot != null) {
            OpeningAmount.TryRead(_opening.Capital, out var capital);
            _res.RestoreOpeningWallet(capital);
            _campusRegion = HomeRegion;
            foreach (var item in snapshot.Assets) {
                if (!HistoricalOpening.Contains(year, item.Year, item.Month) || WorldOpening.IsClimateTechnology(item.Id) ||
                    WorldTechnology.IsAvailable(item.Id) || WorldTechCatalog.PrerequisitesFor(item.Id) == null) continue;
                WorldTechnology.Record(new(item.Id, null, WorldTechEvidenceKind.Snapshot, item.Source, 0,
                    FormattableString.Invariant($"world_start/{year}/{item.Id}")));
            }
        }
        var explicitStock = snapshot?.Technology.ToHashSet(StringComparer.Ordinal);
        foreach (var definition in WorldTechCatalog.BuiltIn.Definitions.OrderBy(d => d.Id, StringComparer.Ordinal)) {
            // Undated authored stock is a modeled opening premise. It cannot override a known date.
            if (!WorldOpening.IsClimateTechnology(definition.Id) && (KnownByOpening(definition, year) ||
                !definition.HistoricalYear.HasValue && explicitStock?.Contains(definition.Id) == true))
                RecordOpeningTechnology(WorldTechnology, definition, year);
        }
    }

    // An entry with only a year is included from the following January.
    private static bool KnownByOpening(WorldTechDefinition definition, int year) =>
        HistoricalOpening.Contains(year, definition?.HistoricalYear, definition?.HistoricalMonth);

    private static void RecordOpeningTechnology(WorldTechState state, WorldTechDefinition definition, int year)
    {
        if (!state.IsAvailable(definition.Id))
            state.Record(new(definition.Id, null, WorldTechEvidenceKind.Snapshot,
                definition.Source, 0, FormattableString.Invariant($"world_start/{year}/{definition.Id}")));
    }
}
