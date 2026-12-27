#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal enum TechnicalAssetAcquisition { Research, License }

internal sealed record TechnicalAssetDefinition(string Id, long PrototypeCost, int PersonMonths,
    double ResearchGain, string? MiddlewareKind = null, string? RequiredTechnology = null)
{
    public string NameKey => "tech.assets.capability." + Id;
}

internal sealed record TechnicalAssetQuote(string Id, TechnicalAssetAcquisition Mode, decimal Cost, int Months,
    double CurrentLevel, double ProjectedLevel, string? BlockReasonKey, string? OfferId = null, string? SellerId = null)
{
    public bool Allowed => BlockReasonKey == null;
}

internal sealed record TechnicalAssetResearch(string TeamId, int StartedMonth, int StartedDay, int LastWorkMonth,
    double TotalWork, double RemainingWork, double Gain, long Paid);

internal sealed record TechnicalAssetLicense(string OfferId, string SellerId, int Month, long Paid,
    double Level, string[] Systems);

internal sealed class TechnicalAssetState
{
    public double Owned { get; set; }
    public Dictionary<string, double> VerifiedRoutes { get; set; } = new(StringComparer.Ordinal);
    public TechnicalAssetResearch? Research { get; set; }
    public List<TechnicalAssetLicense> Licenses { get; set; } = new();
}

// Project experience and internal tools belong to the studio. Purchased code stays licensed and
// only contributes on the vendor's validated systems; it cannot bootstrap a compiler or OS port.
internal sealed class TechnicalAssetPortfolio
{
    internal const string Owner = "player";
    internal const string Rendering = "rendering", Input = "input", Audio = "audio", Assets = "assets",
        Testing = "testing", Build = "build", Network = "network", Portability = "portability";

    internal static IReadOnlyList<TechnicalAssetDefinition> Catalog { get; } = Array.AsReadOnly<TechnicalAssetDefinition>([
        new(Rendering, 42000, 10, .27),
        new(Input, 14000, 5, .31, "interface"),
        new(Audio, 22000, 7, .29, "audio"),
        new(Assets, 25000, 8, .29),
        new(Testing, 18000, 7, .29),
        new(Build, 24000, 8, .31),
        new(Network, 38000, 11, .26, "network", "net_v1"),
        new(Portability, 33000, 10, .30)
    ]);
    private static readonly Dictionary<string, TechnicalAssetDefinition> Definitions = Catalog.ToDictionary(d => d.Id, StringComparer.Ordinal);
    internal static TechnicalAssetDefinition? Find(string id) => id == null ? null : Definitions.GetValueOrDefault(id);

    [JsonInclude] internal Dictionary<string, TechnicalAssetState> Capabilities { get; private set; } = new(StringComparer.Ordinal);
    [JsonInclude] internal HashSet<string> DeliveryReceipts { get; private set; } = new(StringComparer.Ordinal);
    private TechnicalAssetState Get(string id) => Capabilities.GetValueOrDefault(id) ?? (Capabilities[id] = new());
    internal TechnicalAssetResearch? Pending(string id) => Find(id) == null ? null : Capabilities.GetValueOrDefault(id)?.Research;
    internal double LicensedLevel(string id, string? systemId = null) => Find(id) == null ||
        !Capabilities.TryGetValue(id, out var state) ? 0 : LicensedLevel(state, systemId);
    private static double LicensedLevel(TechnicalAssetState state, string? systemId) => state.Licenses
        .Where(license => systemId == null || license.Systems.Contains(systemId, StringComparer.Ordinal))
        .Select(license => license.Level).DefaultIfEmpty().Max();
    internal double OwnedLevel(string id) => Find(id) == null ? 0 : Capabilities.GetValueOrDefault(id)?.Owned ?? 0;
    internal double Level(string id) => Math.Max(OwnedLevel(id), LicensedLevel(id));

    internal double Reuse(string id, string? languageId, string? systemId, string? companyId = null)
    {
        if ((companyId != null && companyId != Owner) || Find(id) == null ||
            !Capabilities.TryGetValue(id, out var state)) return 0;
        if (string.IsNullOrEmpty(systemId)) return state.Owned;
        double exact = string.IsNullOrEmpty(languageId) ? 0 : state.VerifiedRoutes.GetValueOrDefault(Route(languageId, systemId));
        double sameSystem = state.VerifiedRoutes.GetValueOrDefault(Route("", systemId));
        double known = Blend(state.Owned * .65, Math.Max(exact, sameSystem * .45) * .65);
        return Math.Max(known, LicensedLevel(state, systemId));
    }

    private static double Blend(double current, double contribution) => Math.Clamp(current + (1 - current) * contribution, 0, 1);
    internal static double AfterResearch(double current, double gain) => Math.Min(1, current + gain * (1 - current * .55));
    private static string Route(string language, string system) => FormattableString.Invariant($"{language.Length}:{language}{system}");
    internal void Start(string id, TechnicalAssetResearch research) => Get(id).Research = research;
    internal void GrantLicense(string id, TechnicalAssetLicense license) => Get(id).Licenses.Add(license);

    // The month watermark is updated even with zero work. Replaying a month cannot earn twice.
    internal bool Progress(string id, int month, double staffWork, string teamId)
    {
        if (Pending(id) is not { } order || month < order.StartedMonth || month <= order.LastWorkMonth ||
            !double.IsFinite(staffWork) || staffWork < 0) return false;
        var state = Get(id);
        double remaining = order.RemainingWork - staffWork;
        if (remaining > 1e-8)
        {
            state.Research = order with { TeamId = teamId, RemainingWork = remaining, LastWorkMonth = month };
            return false;
        }
        state.Owned = AfterResearch(state.Owned, order.Gain);
        state.Research = null;
        return true;
    }

    internal bool RecordDelivery(string receipt, IReadOnlyDictionary<string, double> skills)
    {
        if (skills.Count == 0 || !DeliveryReceipts.Add(receipt)) return false;
        foreach (var (id, contribution) in skills)
            if (Find(id) != null && double.IsFinite(contribution) && contribution > 0)
            {
                var state = Get(id);
                state.Owned = Blend(state.Owned, contribution);
            }
        return true;
    }

    internal bool RecordVerifiedRoute(string release, string language, string system, IReadOnlyDictionary<string, double> skills)
    {
        if (skills.Count == 0 || string.IsNullOrWhiteSpace(system) || string.IsNullOrWhiteSpace(language) ||
            !DeliveryReceipts.Add("route/" + Route(release, system))) return false;
        foreach (var (id, contribution) in skills)
            if (Find(id) != null && double.IsFinite(contribution) && contribution > 0)
            {
                var routes = Get(id).VerifiedRoutes;
                string exact = Route(language, system), sameSystem = Route("", system);
                routes[exact] = Blend(routes.GetValueOrDefault(exact), contribution * 1.4);
                routes[sameSystem] = Blend(routes.GetValueOrDefault(sameSystem), contribution);
            }
        return true;
    }

    internal void Validate(int month)
    {
        static bool Id(string? id) => !string.IsNullOrWhiteSpace(id);
        static bool LevelValid(double level) => double.IsFinite(level) && level is >= 0 and <= 1;
        if (Capabilities == null || DeliveryReceipts == null || DeliveryReceipts.Any(r => !Id(r)))
            throw new JsonException("Invalid technical asset portfolio");
        var teams = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, state) in Capabilities)
        {
            if (Find(id) == null || state == null || !LevelValid(state.Owned) || state.VerifiedRoutes == null ||
                state.VerifiedRoutes.Any(r => !Id(r.Key) || !LevelValid(r.Value)))
                throw new JsonException("Invalid technical asset evidence");
            if (state.Research is { } order && (!Id(order.TeamId) || !teams.Add(order.TeamId) || order.StartedMonth < 0 ||
                order.StartedMonth > month || order.StartedDay <= 0 ||
                order.LastWorkMonth < order.StartedMonth - 1 || order.LastWorkMonth >= month ||
                !double.IsFinite(order.TotalWork) || !double.IsFinite(order.RemainingWork) ||
                order.RemainingWork <= 0 || order.RemainingWork > order.TotalWork || !LevelValid(order.Gain) ||
                order.Gain == 0 || order.Paid <= 0))
                throw new JsonException("Invalid technical asset research order");
            if (state.Licenses == null || state.Licenses.Any(license => license == null || !Id(license.OfferId) || !Id(license.SellerId) ||
                license.Month < 0 || license.Month > month || license.Paid <= 0 || !LevelValid(license.Level) || license.Level == 0 ||
                license.Systems == null || license.Systems.Length == 0 || license.Systems.Any(s => !Id(s)) ||
                license.Systems.Distinct(StringComparer.Ordinal).Count() != license.Systems.Length))
                throw new JsonException("Invalid technical asset license");
        }
    }
}

public partial class IndustryCampaignData
{
    [JsonInclude] internal TechnicalAssetPortfolio TechnicalAssets { get; set; } = new();
}
