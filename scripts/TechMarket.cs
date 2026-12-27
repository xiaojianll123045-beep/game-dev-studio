using System;
using System.Collections.Generic;
using System.Linq;

// Capture once for a batch of candidates. IDs are stable simulation IDs, not display names.
public sealed record TechMarketTarget(string SystemId = null, string DeviceId = null, string IsaId = null, int? MajorVersion = null, double Compatibility = 1);
public sealed record TechMarketDevice(string RegionId, string DeviceId, MarketDeviceForm Form, string SystemId,
    int MajorVersion, string IsaId, string ManufacturerId, double ActiveUnits, double PurchasingPower,
    int Competitors, int? EndOfSupportMonth)
{
    public double AudienceUnits { get; init; }
    public bool IsBareMetal { get; init; }
    internal int SoftwareCompetitors { get; init; }
    internal double MonthlyGameDemand { get; init; }
}
public sealed record TechMarketCoverage(double InstalledUnits, double CoveredUnits, double EffectiveUnits, double Share, IReadOnlyList<string> Regions);
public sealed record TechMarketEstimate(double IncrementalEffectiveUnits, double EstimatedSales, double LowSales,
    double HighSales, double EstimatedRevenue, double ReturnOnInvestment, double Uncertainty)
{
    public bool HasRoi { get; init; }
}
public sealed record TechMarketTrend(string RegionId, int Month, double ConsoleShipments, double ComputerShipments, double MobileShipments);
public sealed record TechMarketLanguageUsage(string LanguageId, int OwnActiveProjects, int? PublishedPrimaryProjectObservations, int? ObservationMonth);

public sealed class TechMarketSnapshot
{
    private readonly record struct TargetKey(string System, string Device, string Isa, int? Major);
    private readonly Dictionary<string, double> _systems = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _isas = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Region, string System), double> _systemRegion = new();
    private readonly Lazy<ILookup<string, TechMarketDevice>> _systemDevices;
    private readonly Dictionary<string, TechMarketLanguageUsage> _languages;
    private readonly int _month;
    private readonly bool _audienceOnly;

    internal TechMarketSnapshot(int month, IEnumerable<TechMarketDevice> devices, IEnumerable<TechMarketLanguageUsage> languages,
        IEnumerable<TechMarketTrend> trends, IReadOnlyDictionary<string, double> developers, bool audienceOnly = false)
    {
        _month = month;
        _audienceOnly = audienceOnly;
        Devices = Array.AsReadOnly(devices.Where(d => d.ActiveUnits > 0 && double.IsFinite(d.ActiveUnits)).ToArray());
        LanguageUsage = Array.AsReadOnly(languages.ToArray());
        Trends = Array.AsReadOnly(trends.ToArray());
        DeveloperPools = developers;
        _languages = LanguageUsage.ToDictionary(row => row.LanguageId, StringComparer.Ordinal);
        // The optional reverse index uses only frozen rows, even after the simulation changes.
        _systemDevices = new(() => Devices.SelectMany(d => SystemKeys(d).Select(id => (Id: id, Device: d)))
            .ToLookup(row => row.Id, row => row.Device, StringComparer.Ordinal));
        if (audienceOnly) return;
        foreach (var d in Devices)
        {
            if (d.IsaId != null) _isas[d.IsaId] = _isas.GetValueOrDefault(d.IsaId) + d.ActiveUnits;
            if (d.SystemId != null) CountSystem(d, d.SystemId);
            if (ModelAlias(d.DeviceId) is { } alias && alias != d.SystemId) CountSystem(d, alias);
        }
    }
    public IReadOnlyList<TechMarketDevice> Devices { get; }
    public IReadOnlyList<TechMarketLanguageUsage> LanguageUsage { get; }
    public IReadOnlyList<TechMarketTrend> Trends { get; }
    // Regional labour-pool estimate, not number of individuals who use a specific language.
    public IReadOnlyDictionary<string, double> DeveloperPools { get; }
    public double SystemUnits(string id) => id == null ? 0 : _audienceOnly ? SystemDevices(id).Sum(d => d.ActiveUnits) : _systems.GetValueOrDefault(id);
    public double SystemUnits(string id, string region) => id == null || region == null ? 0 : _audienceOnly
        ? SystemDevices(id).Where(d => d.RegionId == region).Sum(d => d.ActiveUnits) : _systemRegion.GetValueOrDefault((region, id));
    public IEnumerable<TechMarketDevice> SystemDevices(string id) => _systemDevices.Value[id];
    public double IsaUnits(string id) => id == null ? 0 : _audienceOnly
        ? Devices.Where(d => d.IsaId == id).Sum(d => d.ActiveUnits) : _isas.GetValueOrDefault(id);
    public double LanguageProjects(string id) => id == null ? 0 : _languages.GetValueOrDefault(id)?.OwnActiveProjects ?? 0;

    private void CountSystem(TechMarketDevice device, string id)
    {
        _systems[id] = _systems.GetValueOrDefault(id) + device.ActiveUnits;
        var key = (device.RegionId, id);
        _systemRegion[key] = _systemRegion.GetValueOrDefault(key) + device.ActiveUnits;
    }
    private static IEnumerable<string> SystemKeys(TechMarketDevice device)
    {
        if (device.SystemId != null) yield return device.SystemId;
        if (ModelAlias(device.DeviceId) is { } alias && alias != device.SystemId) yield return alias;
    }

    internal static string ModelAlias(string id)
    {
        if (id?.StartsWith("hw/", StringComparison.Ordinal) != true) return null;
        int end = id.EndsWith("/cut", StringComparison.Ordinal) ? id.Length - 4 : id.Length;
        return end > 3 ? "isa-model/" + id[3..end] : null;
    }

    private static Dictionary<TargetKey, double> Index(IEnumerable<TechMarketTarget> targets)
    {
        var result = new Dictionary<TargetKey, double>();
        foreach (var t in targets ?? [])
        {
            if (t == null || !double.IsFinite(t.Compatibility) || t.Compatibility <= 0 || t.MajorVersion < 0) continue;
            string system = ValidId(t.SystemId), device = ValidId(t.DeviceId), isa = ValidId(t.IsaId);
            if (system == null && device == null && isa == null) continue;
            var key = new TargetKey(system, device, isa, t.MajorVersion);
            result[key] = Math.Max(result.GetValueOrDefault(key), Math.Min(1, t.Compatibility));
        }
        return result;
        static string ValidId(string id) => string.IsNullOrWhiteSpace(id) ? null : id;
    }

    private static double Match(Dictionary<TargetKey, double> index, TechMarketDevice d, string alias)
    {
        if (index.Count == 0) return 0;
        double best = 0;
        MatchSystem(null, d.DeviceId, d.IsaId);
        if (d.SystemId != null) MatchSystem(d.SystemId, d.DeviceId, d.IsaId);
        if (alias != null && alias != d.SystemId) MatchSystem(alias, d.DeviceId, d.IsaId);
        return best;

        void MatchSystem(string system, string device, string isa)
        {
            if (system != null || device != null) Test(system, device, null);
            if (isa != null) Test(system, device, isa);
            if (device == null) return;
            if (system != null) Test(system, null, null);
            if (isa != null) Test(system, null, isa);
        }
        void Test(string system, string device, string isa)
        {
            best = Math.Max(best, index.GetValueOrDefault(new(system, device, isa, null)));
            best = Math.Max(best, index.GetValueOrDefault(new(system, device, isa, d.MajorVersion)));
        }
    }

    private IEnumerable<TechMarketDevice> Filter(IEnumerable<string> regions, IEnumerable<MarketDeviceForm> forms)
    {
        var regionSet = regions?.ToHashSet(StringComparer.Ordinal);
        var formSet = forms?.ToHashSet();
        return Devices.Where(d => (regionSet == null || regionSet.Contains(d.RegionId)) && (formSet == null || formSet.Contains(d.Form)));
    }
    private double Support(TechMarketDevice d, bool software) => software ? MarketDeviceLife.UnsupportedSoftware(_month, d.EndOfSupportMonth) : 1;
    public TechMarketCoverage Coverage(IEnumerable<TechMarketTarget> targets, IEnumerable<string> regions = null,
        IEnumerable<MarketDeviceForm> forms = null, bool software = false)
    {
        var index = Index(targets);
        double installed = 0, covered = 0, effective = 0;
        var coveredRegions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in Filter(regions, forms))
        {
            installed += d.ActiveUnits;
            double best = Match(index, d, ModelAlias(d.DeviceId));
            if (best == 0) continue;
            coveredRegions.Add(d.RegionId);
            covered += d.ActiveUnits;
            effective += (software ? d.ActiveUnits : d.AudienceUnits) * best * Support(d, software);
        }
        return new(installed, covered, effective, installed > 0 ? Math.Clamp(covered / installed, 0, 1) : 0,
            Array.AsReadOnly(coveredRegions.Order(StringComparer.Ordinal).ToArray()));
    }

    // First-month incremental units; price is the title ticket, referencePrice is a comparable ticket.
    // Bounds bracket an outside-option sensitivity scenario, not a statistical confidence interval.
    public TechMarketEstimate Estimate(IEnumerable<TechMarketTarget> baseline, IEnumerable<TechMarketTarget> additions,
        double price, double referencePrice, double cost, IEnumerable<string> regions = null,
        IEnumerable<MarketDeviceForm> forms = null, bool software = false, GameGenre? genre = null, double contributionMargin = 1)
    {
        if (_audienceOnly) throw new InvalidOperationException("Market estimates require a full snapshot.");
        var prior = Index(baseline);
        var next = Index(additions);
        double reach = 0, expected = 0, low = 0, high = 0;
        bool hasPrice = double.IsFinite(price) && price >= 0;
        double margin = double.IsFinite(contributionMargin) ? Math.Clamp(contributionMargin, 0, 1) : 0;
        foreach (var d in Filter(regions, forms))
        {
            string alias = ModelAlias(d.DeviceId);
            double delta = Math.Max(0, Match(next, d, alias) - Match(prior, d, alias)) * Support(d, software);
            if (delta <= 0) continue;
            reach += (software ? d.ActiveUnits : d.AudienceUnits) * delta;
            double demand = software ? d.ActiveUnits / FixF10SoftwareBalance.Current.ReplacementMonths : d.MonthlyGameDemand;
            if (!software && genre is { } kind) demand = FixF04MarketRules.GameGenreBudget(kind, demand);
            double fit = !hasPrice || !double.IsFinite(referencePrice) || referencePrice <= 0 ? 1 :
                RegionalMarket.PriceCoefficient(price / (referencePrice * Math.Max(.01, d.PurchasingPower)));
            int rivals = software ? d.SoftwareCompetitors : d.Competitors;
            double possible = demand * delta;
            expected += possible * (fit / (fit + rivals + 1));
            low += possible * (fit / (fit + (rivals + 1) * 2d));
            high += possible * (fit / (fit + (rivals + 1) * .5));
        }
        bool hasRoi = hasPrice && double.IsFinite(cost) && cost > 0;
        double revenue = hasPrice ? expected * price : 0;
        return new(reach, expected, low, high, revenue, hasRoi ? (revenue * margin - cost) / cost : 0,
            expected > 0 ? (high - low) / (2 * expected) : 0) { HasRoi = hasRoi };
    }
}

public static class TechMarket
{
    // The wizard consumes frozen device identities and audience coverage. Estimates need Capture.
    internal static TechMarketSnapshot CaptureAudience(GameManager game) => game?.ReadTechMarketAudience() ?? Capture(null);
    public static TechMarketSnapshot Capture(GameManager game) => game == null ?
        new(0, [], [], [], new System.Collections.ObjectModel.ReadOnlyDictionary<string, double>(new Dictionary<string, double>())) : game.ReadTechMarket();
    public static double SystemUnits(GameManager game, string id) => game?.ReadTechMarketSystemUnits(id) ?? 0;
    public static double IsaUnits(GameManager game, string id) => game?.ReadTechMarketIsaUnits(id) ?? 0;
}
