using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

public enum PlatformSdkTargetKind { System, PlayerModel, RivalModel, GenericConsole }

// System versions are OS major versions. For hardware, Version is the model ID, model quarter,
// or (only for the existing abstract console market) the generation.
public sealed record PlatformSdkTarget(PlatformSdkTargetKind Kind, string Id, int Version = 0);
public sealed record PlatformSdkTerms(int KitPrice, int ProgramFee, bool AcceptingDevelopers = true)
{
    public long Total => (long)KitPrice + ProgramFee;
    public int B02ProgramMonths { get; init; }
    public int B02KitMonths { get; init; }
    public int B02RentalPrice { get; init; }
    public bool B02LoanOffered { get; init; }
}
public sealed record PlatformSdkQuote(PlatformSdkTarget Target, string Name, string Buyer, string Seller, int Month,
    PlatformSdkTerms Terms, bool HasAccess, string BlockKey)
{
    public B02SdkMode B02Mode { get; init; }
    public int? B02KitExpiresMonth { get; init; }
    public int? B02ProgramExpiresMonth { get; init; }
    public long Due => HasAccess ? 0 : Terms?.Total ?? 0;
    public string Reason => BlockKey == null ? null : Loc.Tr(BlockKey);
    public bool CanBuy => BlockKey == null && !HasAccess;
}
public sealed record PlatformSdkOfferChange(PlatformSdkTarget Target, string Seller, int Month,
    PlatformSdkTerms Previous, PlatformSdkTerms Proposed, string BlockKey)
{
    public string Reason => BlockKey == null ? null : Loc.Tr(BlockKey);
    public bool CanApply => BlockKey == null;
}
public sealed record PlatformSdkReceipt(PlatformSdkTarget Target, string Buyer, string Seller, int Month,
    int KitPrice, int ProgramFee)
{
    public int? B02KitExpiresMonth { get; init; }
    public int? B02ProgramExpiresMonth { get; init; }
}
internal sealed record PlatformSdkOffer(PlatformSdkTarget Target, string Seller, PlatformSdkTerms Terms);

internal sealed record FixF01HistoricalModel(string Maker, double Tools, int Compute, double AudienceWeight)
{
    public bool B02Disc { get; init; }
    public int B02DigitalFrom { get; init; }
    public double B02Royalty { get; init; }
    public double B02MediaLicense { get; init; }
}

internal sealed record FixF01SdkBalance(PlatformSdkTerms HistoricalConsole, PlatformSdkTerms Model,
    PlatformSdkTerms OperatingSystem, Dictionary<string, PlatformSdkTerms> HistoricalOverrides, int MaxComponentPrice, double AiPlatformFeeScale,
    Dictionary<string, FixF01HistoricalModel> HistoricalModels, int HistoricalLaunchRampMonths, double HistoricalConsoleAudienceShare)
{
    private static FixF01SdkBalance _settings;
    internal static readonly PlatformSdkTerms Free = new(0, 0);
    internal static FixF01SdkBalance Settings => _settings ??= Read();

    private static FixF01SdkBalance Read()
    {
        const string path = "res://data/fix_f01_platform_sdk.json";
        using var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
        var settings = file == null ? null : JsonSerializer.Deserialize<FixF01SdkBalance>(file.GetAsText());
        if (settings == null || settings.MaxComponentPrice <= 0 || !double.IsFinite(settings.AiPlatformFeeScale) ||
            settings.AiPlatformFeeScale <= 0 || !settings.Valid(settings.HistoricalConsole) ||
            !settings.Valid(settings.Model) || !settings.Valid(settings.OperatingSystem) ||
            settings.HistoricalOverrides == null || settings.HistoricalOverrides.Values.Any(terms => !settings.Valid(terms)) ||
            settings.HistoricalLaunchRampMonths <= 0 || !(settings.HistoricalConsoleAudienceShare is > 0 and <= 1) ||
            settings.HistoricalModels == null || settings.HistoricalModels.Any(row =>
                !GameManager.HistoricalConsoleSdk(TechHistoryCatalog.Current.FindSystem(row.Key)) || row.Value == null ||
                string.IsNullOrWhiteSpace(row.Value.Maker) || !(row.Value.Tools is > 0 and <= 1) || row.Value.Compute <= 0 ||
                !double.IsFinite(row.Value.AudienceWeight) || row.Value.AudienceWeight <= 0))
            throw new InvalidDataException(path);
        return settings;
    }

    internal bool Valid(PlatformSdkTerms terms) => terms != null && terms.KitPrice >= 0 &&
        terms.ProgramFee >= 0 && terms.KitPrice <= MaxComponentPrice && terms.ProgramFee <= MaxComponentPrice &&
        terms.B02ProgramMonths is >= 0 and <= 120 && terms.B02KitMonths is >= 0 and <= 120 &&
        terms.B02RentalPrice is >= 0 && terms.B02RentalPrice <= MaxComponentPrice &&
        (terms.B02KitMonths > 0 || terms.B02RentalPrice == 0 && !terms.B02LoanOffered);
}

public sealed partial class TechAvailabilityState
{
    private readonly Dictionary<(PlatformSdkTarget, string), PlatformSdkReceipt> _sdkRights = new();
    private readonly Dictionary<PlatformSdkTarget, PlatformSdkOffer> _sdkOffers = new();

    internal bool HoldsSdk(PlatformSdkTarget target, string buyer) => _sdkRights.ContainsKey((target, buyer));
    internal PlatformSdkTerms SdkTerms(PlatformSdkTarget target, string seller, PlatformSdkTerms defaults) =>
        _sdkOffers.TryGetValue(target, out var offer) && offer.Seller == seller ? offer.Terms : defaults;
    internal void SetSdkOffer(PlatformSdkOffer offer) => _sdkOffers[offer.Target] = offer;
    internal bool AddSdkReceipt(PlatformSdkReceipt receipt) => _sdkRights.TryAdd((receipt.Target, receipt.Buyer), receipt);
    internal PlatformSdkReceipt[] SdkReceipts(string company) => _sdkRights.Values.Where(receipt =>
        receipt.Buyer == company || receipt.Seller == company).ToArray();

    private void RestoreSdk(TechAvailabilitySave save)
    {
        foreach (var receipt in save.SdkReceipts ?? [])
            if (receipt == null || !ValidSdkTarget(receipt.Target) || !ValidId(receipt.Buyer) ||
                receipt.Seller != null && (!ValidId(receipt.Seller) || receipt.Buyer == receipt.Seller) ||
                receipt.Month < 0 || receipt.Month > Month || receipt.KitPrice < 0 || receipt.ProgramFee < 0 ||
                receipt.B02KitExpiresMonth < 0 || receipt.B02ProgramExpiresMonth < 0 ||
                !AddSdkReceipt(receipt)) throw TechAvailabilitySave.Invalid();
        foreach (var offer in save.SdkOffers ?? [])
            if (offer == null || !ValidSdkTarget(offer.Target) || !ValidId(offer.Seller) ||
                offer.Terms == null || offer.Terms.KitPrice < 0 || offer.Terms.ProgramFee < 0 ||
                !_sdkOffers.TryAdd(offer.Target, offer)) throw TechAvailabilitySave.Invalid();
    }

    private static bool ValidSdkTarget(PlatformSdkTarget target) => target != null && Enum.IsDefined(target.Kind) &&
        target.Version >= 0 && (target.Kind switch {
            PlatformSdkTargetKind.System or PlatformSdkTargetKind.RivalModel => ValidId(target.Id),
            PlatformSdkTargetKind.PlayerModel or PlatformSdkTargetKind.GenericConsole => target.Id == "" && target.Version > 0,
            _ => false
        });
}

public partial class GameManager
{
    internal const string SdkRequired = "fix.f01.access_required";
    private const string SdkUnavailable = "fix.f01.unavailable";
    private const string SdkCash = "fix.f01.cash";
    private const string SdkClosed = "fix.f01.closed";
    private const string SdkInvalidTerms = "fix.f01.invalid_terms";
    private sealed record SdkListing(PlatformSdkTarget Target, string Name, string Seller, PlatformSdkTerms Terms,
        OsProduct System = null, bool SalesEnded = false);
    private bool _settlingPlatformSdk;

    public PlatformSdkTarget SystemSdkTarget(string id, int? major = null)
        => SystemSdkTarget(id, major, null);

    private PlatformSdkTarget SystemSdkTarget(string id, int? major, SoftwareQuoteLookups lookups)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var system = lookups == null ? OsProjects.FindProduct(id) : lookups.Product(id);
        var annual = system == null ? FindAnnualPlatform(id) : null;
        return new(PlatformSdkTargetKind.System, system?.Id ?? annual?.Id ?? TechHistoryCatalog.Current.FindSystem(id.ToUpperInvariant())?.Id ?? id,
            major ?? system?.LatestVersion?.Major ?? annual?.Major ?? 0);
    }

    public static PlatformSdkTarget ModelSdkTarget(IndustryPlatformTarget target) => target == null ? null :
        target.SystemId is { } system ? new(PlatformSdkTargetKind.System, system, target.SystemMajor) : target.Own
        ? new(PlatformSdkTargetKind.PlayerModel, "", target.ProductId)
        : new(PlatformSdkTargetKind.RivalModel, target.Maker, target.ModelQuarter);

    public PlatformSdkTarget ConsoleSdkTarget(bool next = false) => new(PlatformSdkTargetKind.GenericConsole, "",
        next ? _nextConsoleGen : _currentConsoleGen);

    public IReadOnlyList<PlatformSdkTarget> ListPlatformSdkTargets() => TechAvailability.AvailableSystemIds
        .SelectMany(id => OsProjects.FindProduct(id) is { } os
            ? os.Versions.Select(version => SystemSdkTarget(id, version.Major)) : [SystemSdkTarget(id)])
        .Concat(AnnualPlatforms().Where(platform => platform.SdkRequired).Select(platform => SystemSdkTarget(platform.Id, platform.Major)))
        .Concat(DesignTargets.Where(p => !p.Retired && IndustryHardwareDesign.IsPlatform(p.Blueprint.Form) &&
            !IndustryCommercialEdition(p.Blueprint)).Select(p => ModelSdkTarget(SignOwnTarget(p))))
        .Concat(RivalTargets().Select(ModelSdkTarget))
        .Where(target => FindSdkListing(target) != null).Distinct().ToArray();

    internal static bool HistoricalConsoleSdk(TechHistorySystem system) =>
        system?.Architecture is "cartridge" or "console_runtime" or "console_system";

    internal static bool HistoricalSystemNeedsSdk(string id)
    {
        var history = TechHistoryCatalog.Current;
        return HistoricalConsoleSdk(history.FindSystem(id)) ||
            history.LanguageSystemEdges.Any(e => e.SystemId == id && e.Requirement == "licensed_sdk") ||
            history.EngineSystemEdges.Any(e => e.SystemId == id && e.Requirement == "licensed_sdk") ||
            history.Combinations.Any(e => e.SystemId == id && e.Requirement == "licensed_sdk");
    }

    private SdkListing FindSdkListing(PlatformSdkTarget target, SoftwareQuoteLookups lookups = null)
    {
        if (target == null) return null;
        var balance = FixF01SdkBalance.Settings;
        switch (target.Kind)
        {
            case PlatformSdkTargetKind.System:
                if (!TechAvailability.IsSystemAvailable(target.Id)) return null;
                var product = lookups == null ? OsProjects.FindProduct(target.Id) : lookups.Product(target.Id);
                if (product != null)
                {
                    var version = product.FindVersion(target.Version);
                    if (version == null || version.ReleasedMonth > GameMonth) return null;
                    var defaults = product.OfferFor(version).OpenSource ? FixF01SdkBalance.Free : balance.OperatingSystem;
                    return new(target, $"{product.Name} {version.Number}", product.CompanyId, defaults, product,
                        version.SupportEndedMonth <= GameMonth);
                }
                if (FindAnnualPlatform(target.Id) is { SdkRequired: true } annual && target.Version == annual.Major)
                    return new(target, annual.Name, annual.CompanyId == null ? null : (annual.CompanyId.StartsWith("studio/", StringComparison.Ordinal) ? annual.CompanyId : "studio/" + annual.CompanyId), annual.Platform == Platform.Console ? balance.HistoricalConsole : balance.OperatingSystem);
                if (target.Version != 0 || TechHistoryCatalog.Current.FindSystem(target.Id) is not { } historical) return null;
                var terms = balance.HistoricalOverrides.GetValueOrDefault(historical.Id) ??
                    ((lookups?.HistoricalNeedsSdk(historical.Id) ?? HistoricalSystemNeedsSdk(historical.Id))
                         ? balance.HistoricalConsole : FixF01SdkBalance.Free);
                // Historical bare-metal/firmware targets remain readable for existing receipts.
                // They are not a currently offered console operating-system kit.
                bool historicalKitNotOnSale = HasIndustryCampaign && HistoricalConsoleSdk(historical) && !ConsoleHistoricalOnSale(historical.Id);
                bool bally = historical.Id == BallySystemId;
                return new(target, Loc.Tr(bally ? "development.console_kit.bally_tool" : historical.NameKey),
                    bally ? null : TechAvailability.GetSystemPublisher(target.Id), terms, SalesEnded: historicalKitNotOnSale);
            case PlatformSdkTargetKind.PlayerModel:
                if (!HasIndustryCampaign || target.Id != "" || Hardware.Products.Find(p => p.Id == target.Version &&
                    IndustryHardwareDesign.HasPlayerInstallBase(p.Blueprint.Form)) is not { } own) return null;
                return ConsoleDevice(own.Blueprint.Form) ? null : new(target, own.Name, PlayerTechCompany, balance.Model);
            case PlatformSdkTargetKind.RivalModel:
                if (!HasIndustryCampaign || string.IsNullOrEmpty(target.Id) ||
                    MarketRivals.Firms.Find(f => f.Name == target.Id) is not { } firm ||
                    RivalTarget(firm, target.Version) is not { } rival) return null;
                if (IsConsoleKitModel(rival)) return null;
                int holder = CourtPlatformOwner(rival.Maker, rival.ModelQuarter);
                string seller = holder == 0 ? PlayerTechCompany : RivalTechCompany(holder < 0 ? rival.Maker : CourtName(holder) ?? rival.Maker);
                return new(target, rival.Name, seller, balance.Model);
            case PlatformSdkTargetKind.GenericConsole:
                return null; // Legacy receipt kind is still deserializable, but is no longer sold or accepted.
            default:
                return null;
        }
    }

    private bool IsLegacySdkAccess(SdkListing listing, string buyer, PlatformSdkTerms terms) => listing.Target.Kind switch
    {
        PlatformSdkTargetKind.GenericConsole => buyer == PlayerTechCompany &&
            (listing.Target.Version == _currentConsoleGen && _hasDevKitCurrent || listing.Target.Version == _nextConsoleGen && _hasDevKitNext),
        PlatformSdkTargetKind.System => listing.System == null && listing.Seller == null && terms.Total == 0 &&
            TechAvailability.IsSystemDeployedBy(buyer, listing.Target.Id),
        _ => false
    };

    private bool SdkLicenseAllowed(SdkListing listing, string buyer) => listing.Target.Kind != PlatformSdkTargetKind.System ||
        (listing.System != null ? B06OsLicenseAllowed(listing.System, listing.System.FindVersion(listing.Target.Version), buyer, GameMonth, null) :
            RivalResearchLicenseAllowed(listing.Seller, PressureProductKind.System, listing.Target.Id, buyer));

    private AIStudio SdkStudio(string company) => company == null || company == PlayerTechCompany ? null :
        _competitor?.OperatingStudios.FirstOrDefault(studio => RivalTechCompany(studio.Name) == company ||
            CompetitorAI.IndustryStudioId(studio) == company);

    private bool CanPaySdk(string buyer, AIStudio studio, long due) => due == 0 || (buyer == PlayerTechCompany
        ? _res != null && _res.AvailableForBank(due) >= due
        : studio != null && studio.Wallet.Available >= due);

    public PlatformSdkQuote PreviewPlatformSdk(string buyer, PlatformSdkTarget target) => QuotePlatformSdk(buyer, target);

    private PlatformSdkQuote QuotePlatformSdk(string buyer, PlatformSdkTarget target, AIStudio studio = null) =>
        B02QuoteSdk(buyer, target, B02SdkMode.Buy, studio);

    public bool TryBuyPlatformSdk(PlatformSdkQuote quote) => TryBuyPlatformSdk(quote, null);

    private bool TryBuyPlatformSdk(PlatformSdkQuote quote, AIStudio studio)
    {
        if (_settlingPlatformSdk || quote?.CanBuy != true || quote != B02QuoteSdk(quote.Buyer, quote.Target, quote.B02Mode, studio)) return false;
        _settlingPlatformSdk = true;
        try
        {
            studio ??= SdkStudio(quote.Buyer);
            var seller = SdkStudio(quote.Seller);
            if (quote.Due > 0)
            {
                if (quote.Buyer == PlayerTechCompany)
                {
                    if (!_res.PostPlatformSdkCash(-quote.Due, quote.Name)) return false;
                }
                else
                {
                    studio.OpenOperatingBooks(StudioPostingMonth);
                    studio.PostCash(-quote.Due, StudioCashKind.Expense, SdkPostingSource(quote.Target), exact: -quote.Due);
                }
                if (quote.Seller == PlayerTechCompany) _res.PostPlatformSdkCash(quote.Due, quote.Name);
                else if (seller != null)
                {
                    seller.OpenOperatingBooks(StudioPostingMonth);
                    seller.PostCash(quote.Due, StudioCashKind.Royalty, SdkPostingSource(quote.Target), exact: quote.Due);
                    RecordStudioGross(seller, quote.Due);
                }
            }
            var previous = TechAvailability.B02SdkReceipt(quote.Target, quote.Buyer);
            TechAvailability.B02SetSdkReceipt(new(quote.Target, quote.Buyer, quote.Seller, GameMonth,
                quote.Terms.KitPrice == 0 ? previous?.KitPrice ?? 0 : quote.Terms.KitPrice,
                quote.Terms.ProgramFee == 0 ? previous?.ProgramFee ?? 0 : quote.Terms.ProgramFee)
            {
                B02KitExpiresMonth = quote.B02KitExpiresMonth,
                B02ProgramExpiresMonth = quote.B02ProgramExpiresMonth
            });
            return true;
        }
        finally { _settlingPlatformSdk = false; }
    }

    private static string SdkPostingSource(PlatformSdkTarget target) =>
        FormattableString.Invariant($"dev_kit/{target.Kind}/{target.Id}/{target.Version}");

    public PlatformSdkOfferChange PreviewPlatformSdkOffer(string seller, PlatformSdkTarget target, PlatformSdkTerms proposed)
    {
        var listing = FindSdkListing(target);
        if (listing == null || listing.SalesEnded || listing.Seller == null || seller != listing.Seller)
            return new(target, seller, GameMonth, null, proposed, SdkUnavailable);
        var previous = TechAvailability.SdkTerms(target, seller, listing.Terms);
        string reason = FixF01SdkBalance.Settings.Valid(proposed) ? null : SdkInvalidTerms;
        if (listing.System?.FindVersion(target.Version) is { } version && listing.System.OfferFor(version).OpenSource && proposed is { } openOffer && (!openOffer.AcceptingDevelopers || openOffer.Total != 0)) reason = SdkInvalidTerms;
        return new(target, seller, GameMonth, previous, proposed, reason);
    }

    public bool TrySetPlatformSdkOffer(PlatformSdkOfferChange change)
    {
        if (_settlingPlatformSdk || change?.CanApply != true || change != PreviewPlatformSdkOffer(change.Seller, change.Target, change.Proposed)) return false;
        TechAvailability.SetSdkOffer(new(change.Target, change.Seller, change.Proposed));
        return true;
    }

    public IReadOnlyList<PlatformSdkReceipt> PlatformSdkReceipts(string company) => TechAvailability.SdkReceipts(company);

    internal bool HasPlatformSdk(string buyer, PlatformSdkTarget target) => HasPlatformSdk(buyer, target, null);

    private bool HasPlatformSdk(string buyer, PlatformSdkTarget target, SoftwareQuoteLookups lookups)
    {
        // Fast access checks on the adaptation matrix need neither a cash quote nor a buyer lookup.
        var listing = FindSdkListing(target, lookups);
        if (string.IsNullOrWhiteSpace(buyer) || listing == null || !SdkLicenseAllowed(listing, buyer)) return false;
        var receipt = TechAvailability.B02SdkReceipt(target, buyer);
        var terms = B02SdkTerms(listing);
        return listing.Seller == buyer || B02SdkKitActive(listing, buyer, receipt, terms) &&
            B02SdkProgramActive(receipt, terms, GameMonth);
    }

    private PlatformSdkQuote SoftwareSdkQuote(string company, SoftwareSystemSupport route, AIStudio studio, SoftwareQuoteLookups lookups = null) =>
        B02QuoteSdk(company, SystemSdkTarget(route.SystemId, route.MajorVersion, lookups), B02SdkMode.Buy, studio, lookups);

    private bool HasSoftwarePlatformSdk(string company, SoftwareSystemSupport route) =>
        !HistoricalSystemNeedsSdk(route.SystemId) && OsProjects.FindProduct(route.SystemId) == null && FindAnnualPlatform(route.SystemId)?.SdkRequired != true ||
        HasPlatformSdk(company, SystemSdkTarget(route.SystemId, route.MajorVersion));

    internal StudioPlatformOffer[] StudioSdkOffers(AIStudio studio, StudioPlatformOffer[] offers, int? atMonth = null)
    {
        string buyer = RivalTechCompany(studio.Name);
        int year = CalendarYearAt(atMonth ?? GameMonth);
        var eligible = new List<StudioPlatformOffer>();
        foreach (var offer in offers)
        {
            string language = null;
            PlatformSdkTarget target;
            if (offer.SystemId is { } system)
            {
                // Studio offers do not carry a cassette/BASIC build specification.
                if (system == BallySystemId || HistoricalStudioTarget(system, atMonth ?? GameMonth) == null) continue;
                language = HistoricalStudioLanguage(buyer, system, year);
                if (language == null) continue;
                target = SystemSdkTarget(system, offer.SystemMajor);
            }
            else target = CurrentModelSdkTarget(offer.Target);
            var quote = B02BestStudioSdkQuote(studio, target);
            if (quote.HasAccess || quote.CanBuy && RivalResearchAvailableCash(studio) >= quote.Due)
                eligible.Add(offer with { SdkDue = quote.Due, LanguageId = language });
        }
        return eligible.ToArray();
    }

    internal bool EnsureStudioPlatformSdk(AIStudio studio, PlatformSdkTarget target)
    {
        var quote = B02BestStudioSdkQuote(studio, target);
        return quote.HasAccess || TryBuyPlatformSdk(quote, studio);
    }

    internal IndustryStudioDistribution SignStudioPlatformSdk(AIStudio studio, IndustryStudioDistribution distribution)
    {
        if (distribution?.Model == null) return distribution;
        var target = StudioSalesTarget(distribution.Model);
        if (target?.SystemId is { } system)
        {
            string company = RivalTechCompany(studio.Name), language = distribution.Model.LanguageId;
            if (!F11LanguageEntitled(company, language) ||
                !HistoricalStudioLanguageAllowed(company, language, system, CalendarYearAt(GameMonth))) return null;
        }
        if (target != null && EnsureStudioPlatformSdk(studio, CurrentModelSdkTarget(target))) return distribution;
        return null; // Keep the title on the existing general PC market if platform access fell through.
    }

    private static bool TryWizardModelId(string id, out int productId)
    {
        productId = 0;
        return id.StartsWith("isa-model/", StringComparison.Ordinal) && int.TryParse(id.AsSpan(10), out productId);
    }

    internal PlatformSdkTarget[] WizardSdkTargets(IEnumerable<string> ids) => ids.Select(id =>
    {
        if (TryWizardModelId(id, out int productId))
            return CurrentModelSdkTarget(ResolveOwnTarget(productId));
        return OsProjects.FindProduct(id) != null || HistoricalSystemNeedsSdk(id) || FindAnnualPlatform(id)?.SdkRequired == true
            ? SystemSdkTarget(id) : null;
        }).Where(target => target != null).Distinct().ToArray();

    private void MigrateConsoleSdk()
    {
        if (_hasDevKitCurrent && _currentConsoleGen > 0)
            TechAvailability.AddSdkReceipt(new(ConsoleSdkTarget(), PlayerTechCompany, null, GameMonth, 0, 0));
        if (_hasDevKitNext && _nextConsoleGen > 0)
            TechAvailability.AddSdkReceipt(new(ConsoleSdkTarget(next: true), PlayerTechCompany, null, GameMonth, 0, 0));
    }

    internal bool HasGamePlatformSdk(GameProject project) => HasGamePlatformSdk(project.Platform, project.PlatformTarget,
        project.WizardPlan, project.ConsoleDesignedGeneration, project.InheritedSdkTargets);

    internal bool HasGamePlatformSdk(Platform platform, IndustryPlatformTarget model, WizardProjectPlan wizard = null,
        int generation = 0, PlatformSdkTarget[] inherited = null)
    {
        if ((model?.SystemId == BallySystemId || wizard?.SystemIds?.Contains(BallySystemId) == true) &&
            (wizard == null || !wizard.SystemIds.Contains(BallySystemId) || !AllowsBallyBuild(wizard.LanguageForSystem(BallySystemId), wizard.EngineId) ||
                !HasPlatformSdk(PlayerTechCompany, SystemSdkTarget(BallySystemId, 0)))) return false;
        if (model != null && !HasPlatformSdk(PlayerTechCompany, CurrentModelSdkTarget(model))) return false;
        if (wizard?.SystemIds is { Length: > 0 } ids)
        {
            // Keep signed versions of explicit OS selections. A physical model, however, must
            // still have its current OS kit; an old model receipt or a different system cannot qualify.
            var explicitIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ids)
            {
                if (TryWizardModelId(id, out int productId))
                {
                    if (!HasPlatformSdk(PlayerTechCompany, CurrentModelSdkTarget(ResolveOwnTarget(productId)))) return false;
                }
                else explicitIds.Add(id);
            }
            return (inherited ?? wizard.PlatformSdkTargets ?? WizardSdkTargets(ids))
                .Where(target => target.Kind == PlatformSdkTargetKind.System && explicitIds.Contains(target.Id))
                .All(target => HasPlatformSdk(PlayerTechCompany, target));
        }
        if (inherited != null && !inherited.Where(target => target.Kind != PlatformSdkTargetKind.GenericConsole &&
            (!IsConsoleKitModel(model) || target.Kind != PlatformSdkTargetKind.PlayerModel || target.Version != model.ProductId))
            .All(target => HasPlatformSdk(PlayerTechCompany, target))) return false;
        if (model != null || !HasIndustryCampaign || platform != Platform.Console) return true;
        return HasConsoleGenerationSupport(generation > 0 ? generation : _currentConsoleGen);
    }
}

public partial class GameProject
{
    internal PlatformSdkTarget[] InheritedSdkTargets { get; set; }
}

public partial class ResourceManager
{
    internal bool PostPlatformSdkCash(long amount, string platform)
    {
        if (amount == 0) return true;
        if (amount < 0 && AvailableForBank(-amount) < -amount) return false;
        if (!_wallet.HasValue) RestoreOpeningWallet(OpeningAmount.FromFloat(Money));
        OpenMonthlyLedger();
        RecordCashChange(Money + amount, "dev_kit", detail: platform, posting: amount, exactPosting: amount);
        if (amount < 0) MonthlyExpense -= amount;
        else
        {
            MonthlyIncome += amount;
            TotalRevenue += amount;
        }
        return true;
    }
}
