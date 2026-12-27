using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record PlatformNetworkPolicy
{
    public int SubsidyLevel { get; init; }
    public int ToolLevel { get; init; }
    public int CompilerLevel { get; init; }
    public int RoyaltyPercent { get; init; }
    public bool OpenSource { get; init; }
    public int ExclusiveMonths { get; init; }
    public int CompatibilityMonths { get; init; }
    public string AcquisitionId { get; init; }
}

public sealed record PlatformNetworkAcquisition(string Id, string Name, decimal Cost);
public sealed record PlatformNetworkQuote(decimal UpfrontCost, decimal MonthlyCost, string Reason,
    double DeveloperMultiplier, int ExclusiveUntilMonth, int CompatibilityUntilMonth)
{
    public bool Available => Reason == null;
}

public sealed record PlatformNetworkRow(string SystemId, string Name, double InstalledUnits, double DeveloperSupport,
    int SoftwareTitles, double ConsumerMultiplier, double OemMultiplier, PlatformNetworkPolicy Policy,
    decimal LastMonthlyCost, decimal LastRoyaltyRevenue, PlatformNetworkAcquisition[] AcquisitionCandidates,
    int ExclusiveUntilMonth, int CompatibilityUntilMonth, bool FundingInterrupted);

internal sealed record PlatformNetworkState
{
    public PlatformNetworkPolicy Policy { get; init; } = new();
    public string Owner { get; init; }
    public int PolicyMonth { get; init; } = -1;
    public int FundedToolLevel { get; init; }
    public int CompatibilityUntilMonth { get; init; } = -1;
    public int ExclusiveUntilMonth { get; init; } = -1;
    public string ExclusiveApplication { get; init; }
    public decimal LastMonthlyCost { get; init; }
    public decimal LastRoyaltyRevenue { get; init; }
    public bool FundingInterrupted { get; init; }
    public double Units { get; init; }
    public int Titles { get; init; }
    public double DeveloperDepth { get; init; }
    public double Supply { get; init; }
    public double CompilerProgress { get; init; }
    public bool Supported { get; init; } = true;
}

public sealed partial class OsProjectState
{
    [JsonInclude] internal Dictionary<string, PlatformNetworkState> Network { get; private set; } = new(StringComparer.Ordinal);
    [JsonInclude] internal int LastNetworkMonth { get; set; } = -1;

    internal bool NetworkHonorsCompatibility(string systemId, int endMonth) =>
        !Network.TryGetValue(systemId, out var state) || state.CompatibilityUntilMonth <= endMonth;
}

internal static class PlatformNetworkEconomics
{
    internal static double InstalledReach(double units) => Math.Clamp(Math.Log10(1 + Math.Max(0, units) / 2_000) / 3, 0, 1);

    internal static double CatalogSupply(double quality) => 1 - Math.Exp(-Math.Max(0, quality) / 5);

    internal static double Developer(PlatformNetworkState state, int month)
    {
        if (!state.Supported) return .55;
        double incentives = InstalledReach(state.Units) * .50 + state.DeveloperDepth * .20;
        incentives += state.FundedToolLevel * .065 + state.CompilerProgress * .12;
        incentives += state.Policy.OpenSource ? .10 : 0;
        incentives += state.CompatibilityUntilMonth > month ? .10 : 0;
        incentives += state.PolicyMonth >= 0 ? (.20 - state.Policy.RoyaltyPercent / 100d) * .6 : 0;
        return Math.Clamp(.78 + incentives, .55, 1.85);
    }

    internal static double Consumer(PlatformNetworkState state, int month) => Math.Clamp(
        (state.Supported ? .90 : .66) + .36 * state.Supply +
        (state.CompatibilityUntilMonth > month ? .08 : 0), .55, 1.30);

    internal static double Oem(PlatformNetworkState state, int month) => Math.Clamp(
        Consumer(state, month) * (.90 + .20 * InstalledReach(state.Units)), .50, 1.37);
}

public partial class GameManager
{
    private sealed record NetworkAsset(RivalSoftwareProduct Product, AIStudio Seller, decimal Price);
    private static readonly PlatformNetworkState NetworkOpening = new();

    private PlatformNetworkState NetworkState(string id) => HasIndustryCampaign && id != null &&
        OsProjects.Network.TryGetValue(id, out var state) ? state : null;

    internal double PlatformNetworkDeveloperMultiplier(string systemId, string companyId) =>
        NetworkState(systemId) is { } state ? PlatformNetworkEconomics.Developer(state, GameMonth) : 1;

    internal double PlatformNetworkConsumerMultiplier(string systemId) =>
        NetworkState(systemId) is { } state ? PlatformNetworkEconomics.Consumer(state, GameMonth) : 1;

    internal double PlatformNetworkOemMultiplier(string systemId) =>
        NetworkState(systemId) is { } state ? PlatformNetworkEconomics.Oem(state, GameMonth) : 1;

    private int PlatformNetworkTools(string systemId, string owner) =>
        NetworkState(systemId) is { } state && state.Owner == owner ? state.FundedToolLevel : 0;

    private double? PlatformNetworkCommission(string systemId, string owner, int salesMonth) =>
        NetworkState(systemId) is { PolicyMonth: >= 0 } state && state.Owner == owner && state.PolicyMonth <= salesMonth
            ? state.Policy.RoyaltyPercent / 100d : null;

    private bool PlatformNetworkAllowsSoftwarePort(SoftwareRelease release, string targetSystem, int month) =>
        !HasIndustryCampaign || !OsProjects.Network.Any(row => row.Value.ExclusiveUntilMonth > month &&
            row.Value.ExclusiveApplication == release?.Plan.DesktopId && row.Key != targetSystem);

    private decimal NetworkLabor => Math.Max(1m, LanguageResearchNumbers.PersonMonthCost(PlayerResearchWage()));

    private decimal NetworkMonthlyCost(PlatformNetworkPolicy policy) =>
        decimal.Ceiling(NetworkLabor * (policy.ToolLevel * .3m + policy.CompilerLevel * .5m + (policy.OpenSource ? .15m : 0)));

    private IEnumerable<NetworkAsset> NetworkAcquisitionCandidates(OsProduct platform, bool exclusive)
    {
        foreach (var product in _rivalProductResearch.SoftwareLibrary)
        {
            var release = product.Release;
            var plan = release.Plan;
            var line = release.ProductLine;
            if (line is not { Retired: false, DistributionContract: null, Work: null, UnpaidBreachCharges: 0 } ||
                line.Contracts.Count != 0 || line.PreinstallContracts.Count != 0 || plan.Mode != SoftwareMode.Buyout ||
                release.F09ServiceEnded || release.Pending != 0 || release.ServicePaid < release.ServiceCosts ||
                release.MaintenanceDue != 0 || plan.ProductLine?.IndependentPorts.Count != 0 ||
                line.SupportedSystems.Count == 0 || !line.SupportedSystems.Any(route => route.SystemId == platform.Id) ||
                exclusive && line.SupportedSystems.Any(route => route.SystemId != platform.Id) ||
                _software.Library.Any(item => item.Plan.DesktopId == plan.DesktopId)) continue;
            var seller = RivalSoftwareOwner(release);
            if (seller is not { IsOperating: true } || CourtFrozen(seller.Name)) continue;
            double trust = DipPair(seller.Name, RivalSoftwarePublisherName(ProductResearchCompany))?.Trust ?? 0;
            if (trust < -.5) continue;
            decimal development = NetworkLabor * (plan.Scope + 1) * 12;
            decimal commercial = Math.Max(0m, release.LastClose?.Receipts ?? 0) * 18;
            yield return new(product, seller, decimal.Ceiling((development + commercial) * (exclusive ? 1.3m : 1.1m)));
        }
    }

    private LanguageToolResearchPlan NetworkCompilerPlan(string systemId, out decimal effort)
    {
        int year = CalendarYearAt(GameMonth);
        foreach (string language in TechAvailability.AvailableLanguageIds.OrderBy(id => id, StringComparer.Ordinal))
        {
            if (language == "ASM" || !F11LanguageEntitled(ProductResearchCompany, language)) continue;
            var plan = new LanguageToolResearchPlan { LanguageId = language, Component = LanguageToolComponent.PortBackend,
                TargetSystemId = systemId, Difference = LanguageBackendDifference.NewArchitecture };
            if (LanguageResearch.TryQuoteTool(plan, ProductResearchCompany, year, GameMonth % 12 + 1, out var quoted, out effort))
                return quoted;
        }
        effort = 0;
        return null;
    }

    private PlatformNetworkQuote NetworkQuote(string systemId, PlatformNetworkPolicy policy, out OsProduct product,
        out NetworkAsset asset, out LanguageToolResearchPlan compiler)
    {
        product = HasIndustryCampaign ? OsProjects.FindProduct(systemId) : null;
        asset = null;
        compiler = null;
        var state = NetworkState(systemId) ?? NetworkOpening;
        PlatformNetworkQuote Block(string reason) => new(0, 0, reason,
            PlatformNetworkEconomics.Developer(state, GameMonth), state.ExclusiveUntilMonth, state.CompatibilityUntilMonth);
        if (!CanStartPlayerProductResearch || product?.CompanyId != ProductResearchCompany || !product.LatestVersion.OnSale)
            return Block("fix.f12.unavailable");
        if (policy == null || policy.SubsidyLevel is < 0 or > 3 || policy.ToolLevel is < 0 or > 3 ||
            policy.CompilerLevel is < 0 or > 3 || policy.RoyaltyPercent is < 0 or > 30 ||
            policy.RoyaltyPercent / 100d > FixF12OsRules.Balance.StoreMaximumCommission || policy.ExclusiveMonths is not (0 or 6 or 12) ||
            policy.CompatibilityMonths is not (0 or 12 or 24 or 36) || (state.Policy.OpenSource && !policy.OpenSource) ||
            policy.ExclusiveMonths > 0 && (policy.AcquisitionId == null || state.ExclusiveUntilMonth > GameMonth))
            return Block("fix.f12.invalid_offer");
        int compatibleThrough = Math.Max(state.CompatibilityUntilMonth, policy.CompatibilityMonths == 0 ? -1 : GameMonth + policy.CompatibilityMonths);
        if (policy.CompatibilityMonths > 0 && (OsProjects.FollowUps.Any(work => work.ProductId == systemId &&
                work.Version?.StartsNewAbi == true) || product.Versions.Any(version => version.ScheduledSupportEndMonth is int stop && stop < compatibleThrough)))
            return Block("fix.f12.unavailable");
        if (policy.AcquisitionId != null)
        {
            asset = NetworkAcquisitionCandidates(product, policy.ExclusiveMonths > 0)
                .FirstOrDefault(candidate => candidate.Product.Release.Plan.DesktopId == policy.AcquisitionId);
            if (asset == null) return Block("fix.f05.target");
        }
        decimal compilerCost = 0;
        if (policy.CompilerLevel > 0 && state.Policy.CompilerLevel == 0)
        {
            compiler = NetworkCompilerPlan(systemId, out decimal effort);
            if (compiler == null) return Block("fix.f12.unavailable");
            compilerCost = decimal.Ceiling(NetworkLabor * Math.Min(12m, effort * 12m) * .15m);
        }
        decimal monthly = NetworkMonthlyCost(policy);
        decimal subsidyCeiling = NetworkLabor * 48 * policy.SubsidyLevel;
        decimal upfront = (asset?.Price ?? 0) + compilerCost + NetworkLabor *
            (Math.Max(0, compatibleThrough - Math.Max(GameMonth, state.CompatibilityUntilMonth)) / 12m +
                (policy.OpenSource && !state.Policy.OpenSource ? 2m : 0m));
        upfront = decimal.Ceiling(upfront);
        string reason = _res.AvailableForBank(upfront + monthly + subsidyCeiling) < upfront + monthly + subsidyCeiling ? "fix.f08.funds" : null;
        int exclusiveThrough = policy.ExclusiveMonths == 0 ? state.ExclusiveUntilMonth : GameMonth + policy.ExclusiveMonths;
        double forecast = PlatformNetworkEconomics.Developer(state with { Policy = policy, PolicyMonth = GameMonth,
            FundedToolLevel = policy.ToolLevel, CompatibilityUntilMonth = compatibleThrough }, GameMonth);
        return new(upfront, monthly, reason, forecast, exclusiveThrough, compatibleThrough);
    }

    public PlatformNetworkQuote QuotePlatformNetwork(string systemId, PlatformNetworkPolicy policy) =>
        NetworkQuote(systemId, policy, out _, out _, out _);

    public bool TrySetPlatformNetwork(string systemId, PlatformNetworkPolicy policy)
    {
        var quote = NetworkQuote(systemId, policy, out var product, out var asset, out var compiler);
        if (!quote.Available || compiler != null && !TryStartPlayerLanguageTool(compiler, out _)) return false;
        if (!_res.PostExactCorporateCash(-quote.UpfrontCost, "software_production", "industry.tech.toolchain", detail: product.Name))
            return false;
        var former = NetworkState(systemId) ?? NetworkOpening;
        if (policy.OpenSource)
        {
            foreach (var version in product.Versions.Where(version => !version.SupportEndedMonth.HasValue))
                version.CommercialOffer = new(product.OfferFor(version).FirstParty, null, null, null, null, OpenSource: true);
        }
        if (asset != null)
        {
            var release = asset.Product.Release;
            _rivalProductResearch.SoftwareLibrary.Remove(asset.Product);
            _software.Library.Add(release);
            asset.Seller.OpenOperatingBooks(StudioPostingMonth);
            asset.Seller.PostCash((double)asset.Price, StudioCashKind.Acquisition, release.Plan.DesktopId, exact: asset.Price);
        }
        OsProjects.Network[systemId] = former with
        {
            Owner = product.CompanyId, Policy = policy with { AcquisitionId = null, ExclusiveMonths = 0, CompatibilityMonths = 0 },
            PolicyMonth = former.PolicyMonth >= 0 && former.Policy.RoyaltyPercent == policy.RoyaltyPercent ? former.PolicyMonth : GameMonth,
            ExclusiveUntilMonth = quote.ExclusiveUntilMonth, CompatibilityUntilMonth = quote.CompatibilityUntilMonth,
            ExclusiveApplication = policy.ExclusiveMonths > 0 ? policy.AcquisitionId : former.ExclusiveApplication,
            FundedToolLevel = Math.Min(former.FundedToolLevel, policy.ToolLevel)
        };
        return true;
    }

    public IReadOnlyList<PlatformNetworkRow> ReadPlatformNetwork()
    {
        if (!HasIndustryCampaign) return Array.Empty<PlatformNetworkRow>();
        return OsProjects.Products.Where(product => product.CompanyId == ProductResearchCompany && product.LatestVersion?.OnSale == true)
            .OrderBy(product => product.Name, StringComparer.Ordinal).ThenBy(product => product.Id, StringComparer.Ordinal).Select(product =>
            {
                var state = NetworkState(product.Id) ?? NetworkOpening;
                var candidates = NetworkAcquisitionCandidates(product, exclusive: false).OrderBy(asset => asset.Price)
                    .ThenBy(asset => asset.Product.Release.Plan.DesktopId, StringComparer.Ordinal)
                    .Select(asset => new PlatformNetworkAcquisition(asset.Product.Release.Plan.DesktopId, asset.Product.Release.Plan.Name, asset.Price)).ToArray();
                return new PlatformNetworkRow(product.Id, product.Name, state.Units, PlatformNetworkDeveloperMultiplier(product.Id, product.CompanyId),
                    state.Titles, PlatformNetworkConsumerMultiplier(product.Id), PlatformNetworkOemMultiplier(product.Id), state.Policy,
                    state.LastMonthlyCost, state.LastRoyaltyRevenue, candidates, state.ExclusiveUntilMonth, state.CompatibilityUntilMonth, state.FundingInterrupted);
            }).ToArray();
    }

    private decimal FundNetworkSoftware(OsProduct product, int level)
    {
        if (level <= 0) return 0;
        decimal budget = NetworkLabor * 48 * level;
        var version = product.LatestVersion;
        foreach (var release in F05SoftwarePortCandidates().OrderByDescending(release => release.Rating)
            .ThenBy(release => release.Plan.DesktopId, StringComparer.Ordinal))
        {
            string id = release.Plan.DesktopId;
            var quote = PreviewF05SoftwarePort(product.Id, version.Major, id);
            if (quote.CanSign && quote.Contract.Cost <= budget && TrySignF05SoftwarePort(product.Id, version.Major, id, quote.Contract))
                return quote.Contract.Cost;
        }
        return 0;
    }

    private void SettlePlatformNetwork(int month)
    {
        if (!HasIndustryCampaign || OsProjects.LastNetworkMonth >= month || OsProjects.Products.Count == 0) return;
        var installs = ReadEcosystemInstallBase(month).GroupBy(row => row.Key.System, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Value), StringComparer.Ordinal);
        int observed = Math.Max(0, month - 1);
        int day = _calendar.Start(observed);
        var software = SoftwareMarketCatalog().Where(row => row.Release.ProductLine is { Retired: false } &&
            !row.Release.F09ServiceEnded && row.Release.Plan.LaunchDay <= day && B07SoftwareDistributionAllowed(row.Release, observed))
            .SelectMany(row => row.Release.ProductLine.SupportedSystems.DistinctBy(route => route.SystemId)
                .Select(route => (route.SystemId, row.OwnerId, Id: row.Release.Plan.DesktopId, Quality: row.Release.Rating / 100d)))
            .ToLookup(row => row.SystemId, StringComparer.Ordinal);
        var royalties = OsProjects.LastAppStoreReceipts.GroupBy(receipt => receipt.SystemId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(receipt => (decimal)receipt.Commission), StringComparer.Ordinal);
        foreach (var product in OsProjects.Products.OrderBy(product => product.Id, StringComparer.Ordinal))
        {
            var state = NetworkState(product.Id) ?? NetworkOpening;
            bool supported = product.Versions.Any(version => version.ReleasedMonth <= month && !(version.SupportEndedMonth <= month));
            var titles = software[product.Id].DistinctBy(title => title.Id).ToArray();
            int developers = titles.Select(title => title.OwnerId).Distinct(StringComparer.Ordinal).Count();
            double supply = PlatformNetworkEconomics.CatalogSupply(titles.Sum(title => title.Quality));
            decimal paid = 0;
            bool interrupted = false;
            int fundedTools = 0;
            if (supported && state.PolicyMonth >= 0 && state.Owner == product.CompanyId && product.CompanyId == ProductResearchCompany)
            {
                decimal recurring = NetworkMonthlyCost(state.Policy);
                interrupted = !_res.PostExactCorporateCash(-recurring, "software_production", "industry.tech.toolchain", detail: product.Name);
                if (!interrupted)
                {
                    fundedTools = state.Policy.ToolLevel;
                    paid = recurring + FundNetworkSoftware(product, state.Policy.SubsidyLevel);
                }
            }
            double compiler = state.CompilerProgress;
            if (state.Policy.CompilerLevel > 0)
            {
                var backends = LanguageResearch.Projects.Where(project => project.ToolPlan?.TargetSystemId == product.Id &&
                    project.CompanyId == product.CompanyId && project.State != LanguageResearchState.Aborted);
                compiler = Math.Min(1, backends.Count(project => project.State == LanguageResearchState.Completed) / 3d);
            }
            OsProjects.Network[product.Id] = state with
            {
                Units = installs.GetValueOrDefault(product.Id), Titles = titles.Length, Supported = supported,
                DeveloperDepth = Math.Clamp(Math.Log(1 + developers) / Math.Log(12), 0, 1),
                Supply = OsProjects.LastNetworkMonth < 0 ? supply : state.Supply * .65 + supply * .35, CompilerProgress = compiler,
                FundedToolLevel = fundedTools, FundingInterrupted = interrupted, LastMonthlyCost = paid,
                LastRoyaltyRevenue = royalties.GetValueOrDefault(product.Id)
            };
        }
        OsProjects.LastNetworkMonth = month;
    }
}
