using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal sealed record F07LicenseTerms(EngineBizModel Model, long Price, double Royalty, bool PerSeat = false)
{
    public long Fee(int seats) => Price * (PerSeat ? Math.Max(1, seats) : 1L);
}
internal sealed record F07EngineDeal(string OfferId, string Seller, F07LicenseTerms Terms, int PaidThrough)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int B07PaidSeats { get; init; }
}
internal sealed record F07EngineOffer(string Id, string Seller, string Version, F07LicenseTerms Terms,
    EngineTechnicalRelease Technical = null, int ReleasedMonth = 0, int? SupportEnds = null, decimal? Benchmark = null);
internal sealed record F07MiddlewareOffer(string Id, string Seller, string Capability, long Price, double WorkReduction,
    int FirstYear, string RequiredTech, long DevelopmentCost, int WorkMonths, string[] Systems = null,
    EngineExport[] Exports = null);
internal sealed record F07MiddlewareProduct(string Company, string Kind, int DueMonth,
    int? RemainingWork = null, int LastWorkMonth = -1, string TeamId = null, EngineExport[] Exports = null);
internal sealed record F07RivalEngine(string Studio, int StartMonth, int DueMonth, EngineTechnicalRelease Technical,
    int? RemainingWork = null, int LastWorkMonth = -1, decimal WorkCredit = 0m, decimal? Benchmark = null,
    decimal BenchmarkedWork = 0m, decimal WeightedBenchmark = 0m);
internal sealed record EngineVendorSwitch(string Seller, string Buyer, int Slot, int Month);

internal sealed class FixF07Economy
{
    private static readonly Lazy<FixF07Economy> Data = new(() => JsonSerializer.Deserialize<FixF07Economy>(
        Godot.FileAccess.GetFileAsString("res://data/fix_f07_economy.json")) ?? throw new JsonException("F07 economy"));
    internal static FixF07Economy Rules => Data.Value;
    public Dictionary<string, F07LicenseTerms> HistoricalEngines { get; init; }
    public Dictionary<string, string[]> HistoricalModules { get; init; }
    public double MigrationValidationShare { get; init; }
    public double MigrationChangedModuleShare { get; init; }
    public F07MiddlewareOffer[] Middleware { get; init; }
    public F07LicenseTerms RivalLicense { get; init; }
    public int SupportNoticeMonths { get; init; }
    public long EngineDevelopmentCost { get; init; }
    public int EngineWorkMonths { get; init; }
    public int ReferenceStaff { get; init; }
    public int DisplacementMonths { get; init; }
    public double ExternalGameLaborShare { get; init; }
    public float ExternalGameQualityBonus { get; init; }
    public double LocalMiddlewarePriceFactor { get; init; }
    public double MigrationRoyaltyHorizon { get; init; }
    public int PortWorkMonths(IEnumerable<string> modules, IReadOnlyList<EngineExport> exports, string target)
    {
        var catalog = TechHistoryCatalog.Current;
        string architecture = catalog.FindSystem(target)?.Architecture;
        double difference = exports.Any(e => e.SystemId == target) ? .2 : architecture != null && exports.Any(e =>
            catalog.FindSystem(e.SystemId)?.Architecture == architecture) ? .6 : 1;
        double integration = modules.Where(TechTreeData.AllTech.ContainsKey).Sum(id => TechTreeData.AllTech[id].RequiredManMonths);
        return Math.Max(1, (int)Math.Ceiling(GameEngine.DevelopmentMonths(integration, false) * .15 * (.5 + difference)));
    }
}

public partial class IndustryCampaignData
{
    [System.Text.Json.Serialization.JsonInclude]
    internal List<F07RivalEngine> F07RivalEngines { get; set; } = new();
    [System.Text.Json.Serialization.JsonInclude]
    internal List<F07MiddlewareProduct> F07Middleware { get; set; } = new();
    [System.Text.Json.Serialization.JsonInclude]
    internal List<EngineVendorSwitch> F07VendorSwitches { get; set; } = new();
}

public partial class GameProject
{
    internal F07EngineDeal ExternalEngine { get; set; }
    internal int EngineGeneration { get; set; }
    internal string[] MiddlewareIds { get; set; } = [];
}

public partial class GameManager
{
    internal sealed record EnginePurchaseQuote(F07EngineOffer Offer, long Upfront, long Monthly, string BlockKey)
    {
        public bool Allowed => BlockKey == null;
        public string Reason => BlockKey == null ? null : Loc.Tr(BlockKey);
    }
    internal sealed record MiddlewareQuote(long Upfront, double WorkMultiplier, string BlockKey)
    {
        public bool Allowed => BlockKey == null;
        public string Reason => BlockKey == null ? null : Loc.Tr(BlockKey);
    }

    internal IEnumerable<F07EngineOffer> ExternalEngineOffers()
    {
        foreach (var (version, terms) in FixF07Economy.Rules.HistoricalEngines)
            if (version != WizardTechnology.DirectAssemblyId && TechAvailability.IsOpeningEngineVersionAvailable(version))
                yield return new("history/" + version, "history/" + version, version, terms);
        if (!HasIndustryCampaign) yield break;
        foreach (var engine in Industry.F07RivalEngines)
        {
            if (engine.RemainingWork > 0 || engine.DueMonth > GameMonth || RivalStudio(engine.Studio)?.IsOperating != true) continue;
            string id = "f07/rival/" + RivalTechCompany(engine.Studio);
            yield return new(id, engine.Studio, id, FixF07Economy.Rules.RivalLicense, engine.Technical, engine.DueMonth, Benchmark: engine.Benchmark);
        }
    }

    internal bool IsExternalEngineId(string id) => id != null && (id.StartsWith("history/", StringComparison.Ordinal) ||
        id.StartsWith("f07/rival/", StringComparison.Ordinal));

    internal F07EngineOffer ResolveExternalEngine(string id) => id == null ? null : ExternalEngineOffers().FirstOrDefault(o => o.Id == id);

    internal EnginePurchaseQuote PreviewEnginePurchase(string id, int seats) => QuoteEnginePurchase(id, seats, null);

    private EnginePurchaseQuote QuoteEnginePurchase(string id, int seats, AIStudio buyer)
    {
        var offer = ResolveExternalEngine(id);
        if (offer == null || seats <= 0 || !ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem))
            return new(null, 0, 0, "fix.f07.engine_unavailable");
        if (offer.Terms.Price < 0 || offer.Terms.PerSeat && offer.Terms.Price > long.MaxValue / seats)
            return new(null, 0, 0, "fix.f07.engine_unavailable");
        long cost = offer.Terms.Fee(seats);
        string owner = offer.Seller.StartsWith("history/", StringComparison.Ordinal) ? offer.Seller : RivalTechCompany(offer.Seller);
        var product = new PressureProduct(owner, PressureProductKind.Engine, offer.Id, offer.Terms.Model == EngineBizModel.OpenSource);
        string customer = buyer == null ? PlayerTechCompany : RivalTechCompany(buyer.Name);
        decimal available = buyer == null ? (decimal)Math.Max(0, _res.Money) : RivalResearchAvailableCash(buyer);
        string block = offer.Seller == buyer?.Name ? "fix.f07.engine_unavailable" :
            !EnginePressureAllows(product, customer) ? "fix.f07.license_refused" :
            available < cost ? "fix.f07.insufficient_funds" : null;
        return new(offer, cost, offer.Terms.Model == EngineBizModel.Subscription ? cost : 0, block);
    }

    internal GameEngine EngineForSignedDependencies(F07EngineOffer offer, GameEngine owned, IReadOnlyCollection<string> middleware)
    {
        if (offer == null && (middleware == null || middleware.Count == 0)) return owned;
        var modules = offer == null ? owned?.AppliedTechs :
            FixF07Economy.Rules.HistoricalModules.GetValueOrDefault(offer.Version)?.ToList() ?? new() { "2d_v1" };
        var engine = new GameEngine { AppliedTechs = new(modules ?? []) };
        if (middleware != null)
        {
            var kinds = middleware.Select(id => id.StartsWith("f07/middleware/", StringComparison.Ordinal) ? id[(id.LastIndexOf('/') + 1)..] : id);
            engine.AppliedTechs.AddRange(FixF07Economy.Rules.Middleware.Where(p => kinds.Contains(p.Id)).Select(p => p.RequiredTech));
        }
        engine.UpdateCapabilities();
        return engine;
    }

    internal F07EngineDeal ConfirmEnginePurchase(EnginePurchaseQuote quote, string buyerName)
    {
        if (quote is not { Allowed: true, Offer: not null }) return null;
        CreditEngineVendor(quote.Offer.Seller, quote.Upfront, buyerName);
        int paidSeats = quote.Offer.Terms is { Model: EngineBizModel.Subscription, PerSeat: true, Price: > 0 } terms
            ? (int)(quote.Upfront / terms.Price) : 0;
        return new(quote.Offer.Id, quote.Offer.Seller, quote.Offer.Terms, GameMonth) { B07PaidSeats = paidSeats };
    }

    internal void CreditEngineVendor(string seller, float value, string reference)
    {
        if (value <= 0) return;
        if (seller == PlayerTechCompany) _res.EarnMoney(value, "engine_license", reference);
        else if (RivalStudio(seller) is { } studio)
        {
            decimal amount = (decimal)value;
            studio.OpenOperatingBooks(StudioPostingMonth);
            studio.PostCash((double)amount, StudioCashKind.Royalty, reference, exact: amount);
            RecordStudioGross(studio, (double)amount);
        }
    }

    internal float PayExternalEngineRoyalty(F07EngineDeal deal, float receipts, string reference)
    {
        if (deal == null || receipts <= 0 || deal.Terms.Model != EngineBizModel.Royalty) return 0;
        float fee = (float)(receipts * deal.Terms.Royalty);
        if (fee <= 0) return 0;
        CreditEngineVendor(deal.Seller, fee, reference);
        return fee;
    }

    internal long PaySoftwareEngineRoyalty(F07EngineDeal deal, long receipts, string reference)
    {
        if (deal?.Terms.Model != EngineBizModel.Royalty || receipts <= 0) return 0;
        long fee = (long)decimal.Floor(receipts * (decimal)deal.Terms.Royalty);
        CreditEngineVendor(deal.Seller, fee, reference);
        return fee;
    }

    internal MiddlewareQuote PreviewMiddleware(IReadOnlyCollection<string> ids) => QuoteMiddleware(ids, null);

    private static readonly object WizardMiddlewareOffersKey = new();
    private readonly record struct WizardMiddlewareSupportKey(F07MiddlewareOffer Offer, string System);

    internal MiddlewareQuote QuoteMiddleware(IReadOnlyCollection<string> ids, IReadOnlyCollection<string> systems,
        IReadOnlyList<F07MiddlewareOffer> catalog = null)
    {
        if (ids == null || ids.Count == 0) return new(0, 1, null);
        if (systems?.Count == 0) return new(0, 1, "fix.f07.middleware_unavailable");
        var capabilities = new HashSet<string>(StringComparer.Ordinal);
        int selected = 0;
        long price = 0;
        double work = 1;
        var preview = GameWizardPreview;
        foreach (var offer in catalog ?? MiddlewareOffers())
        {
            if (!ids.Contains(offer.Id)) continue;
            if (!capabilities.Add(offer.Capability)) return new(0, 1, "fix.f07.middleware_unavailable");
            if (systems != null)
                foreach (string system in systems)
                {
                    bool supported = preview?.Get(new WizardMiddlewareSupportKey(offer, system),
                        () => MiddlewareSupports(offer, system)) ?? MiddlewareSupports(offer, system);
                    if (!supported) return new(0, 1, "fix.f07.middleware_unavailable");
                }
            if (offer.Seller != PlayerTechCompany) price = checked(price + offer.Price);
            work *= 1 - offer.WorkReduction;
            selected++;
        }
        if (selected != ids.Count)
            return new(0, 1, "fix.f07.middleware_unavailable");
        return new(price, work, _res.Money < price ? "fix.f07.insufficient_funds" : null);
    }

    private bool MiddlewareSupports(F07MiddlewareOffer offer, string system)
    {
        int major = EngineSystemMajor(system);
        if (major < 0) return false;
        if (offer.Exports is not { } exports) return TechHistoryCatalog.Current.FindSystem(system) != null &&
            OsProjects.FindProduct(system) == null && offer.Systems?.Contains(system) == true;
        if (exports.Any(export => export.SystemId == system && export.SystemMajor == major)) return true;
        if (OsProjects.FindProduct(system) is { } product)
            return product.AbiVersions(major).Any(version => exports.Any(export => export.SystemId == system && export.SystemMajor == version.Major));
        return major == FindAnnualPlatform(system)?.Major && TechHistoryCatalog.Current.FindSystem(system) != null &&
            exports.Any(export => export.SystemId == system && export.SystemMajor == 0);
    }

    internal IReadOnlyList<F07MiddlewareOffer> MiddlewareOffers() =>
        GameWizardPreview?.Get(WizardMiddlewareOffersKey, ReadMiddlewareOffers) ?? ReadMiddlewareOffers();

    private IReadOnlyList<F07MiddlewareOffer> ReadMiddlewareOffers()
    {
        var rules = FixF07Economy.Rules.Middleware;
        var offers = rules.Where(o => HistoricalOpening.Contains(CalendarYearAt(0), o.FirstYear)).ToList();
        if (!HasIndustryCampaign) return offers.AsReadOnly();
        foreach (var product in Industry.F07Middleware)
        {
            if (product.RemainingWork > 0 || product.DueMonth > GameMonth || rules.FirstOrDefault(o => o.Id == product.Kind) is not { } terms) continue;
            if (product.Company != PlayerTechCompany && RivalStudio(product.Company)?.IsOperating != true) continue;
            var exports = product.Exports ?? DefaultEngineTechnicalRelease(product.Company == PlayerTechCompany ?
                PlayerTechCompany : RivalTechCompany(product.Company))?.Exports.ToArray();
            if (exports is { Length: > 0 })
                offers.Add(terms with { Id = MiddlewareProductId(product), Seller = product.Company, Exports = exports,
                    Price = (long)Math.Floor(terms.Price * FixF07Economy.Rules.LocalMiddlewarePriceFactor) });
        }
        return offers.AsReadOnly();
    }

    private static string MiddlewareProductId(F07MiddlewareProduct product) => "f07/middleware/" +
        Uri.EscapeDataString(product.Company) + "/" + product.Kind;

    internal sealed record MiddlewareDevelopmentQuote(long Cost, int Months, string BlockKey)
    {
        public bool Allowed => BlockKey == null;
        public string Reason => BlockKey == null ? null : Loc.Tr(BlockKey);
    }

    internal MiddlewareDevelopmentQuote PreviewMiddlewareDevelopment(string kind) => QuoteMiddlewareDevelopment(kind, null);

    internal MiddlewareDevelopmentQuote PreviewMiddlewareDevelopmentForTarget(string kind, string language, string system) =>
        QuoteMiddlewareDevelopment(kind, null, language, system);

    private EngineTechnicalRelease MiddlewareDevelopmentTarget(string owner, string language, string system)
    {
        if (language == null && system == null) return DefaultEngineTechnicalRelease(owner);
        return language != null && system != null && CanBuildEngineExport(language, system, owner) ?
            new(language, new() { new(system, EngineSystemMajor(system)) }) : null;
    }

    private MiddlewareDevelopmentQuote QuoteMiddlewareDevelopment(string kind, AIStudio studio, string language = null, string system = null)
    {
        string company = studio == null ? PlayerTechCompany : studio.Name;
        string owner = studio == null ? company : RivalTechCompany(company);
        var rules = FixF07Economy.Rules.Middleware.FirstOrDefault(o => o.Id == kind);
        if (!HasIndustryCampaign || ModDecisionReadOnly || rules == null ||
            Industry.F07Middleware.Any(p => p.Company == company && (p.Kind == kind || p.DueMonth > GameMonth || p.RemainingWork > 0)) ||
            MiddlewareDevelopmentTarget(owner, language, system) == null ||
            !WorldTechnology.CanUse(owner, rules.RequiredTech)) return new(0, 0, "fix.f07.middleware_unavailable");
        int staff = studio == null ? _teamMgr.Teams.Find(CanAssignEngineTeam)?.Members.Count ?? 0 : F07EngineStaff(studio);
        string block = staff <= 0 ? "dev.no_idle_team" :
            (studio == null ? (decimal)Math.Max(0, _res.Money) : RivalResearchAvailableCash(studio)) < rules.DevelopmentCost
                ? "fix.f07.insufficient_funds" : null;
        int remaining = rules.WorkMonths * FixF07Economy.Rules.ReferenceStaff;
        return new(rules.DevelopmentCost, staff <= 0 ? 0 : (int)Math.Ceiling((double)remaining / staff), block);
    }

    internal bool TryStartMiddlewareDevelopment(string kind) => !ModDecisionReadOnly && StartMiddlewareDevelopment(kind, null);

    internal bool TryStartMiddlewareDevelopmentForTarget(string kind, string language, string system) =>
        StartMiddlewareDevelopment(kind, null, language, system);

    private bool StartMiddlewareDevelopment(string kind, AIStudio studio, string language = null, string system = null)
    {
        var quote = QuoteMiddlewareDevelopment(kind, studio, language, system);
        if (!quote.Allowed) return false;
        if (!(studio == null ? _res.SpendMoney(quote.Cost, "engine_license", kind) : TrySpendRivalResearch(studio, quote.Cost, "middleware/" + kind)))
            return false;
        var team = studio == null ? _teamMgr.Teams.Find(CanAssignEngineTeam) : null;
        string owner = studio == null ? PlayerTechCompany : RivalTechCompany(studio.Name);
        var technical = MiddlewareDevelopmentTarget(owner, language, system);
        int work = FixF07Economy.Rules.Middleware.First(o => o.Id == kind).WorkMonths * FixF07Economy.Rules.ReferenceStaff;
        Industry.F07Middleware.Add(new(studio?.Name ?? PlayerTechCompany, kind, int.MaxValue,
            work, GameMonth, team?.DesktopId, technical.Exports.ToArray()));
        if (team != null) team.Task = TeamTask.DevelopEngine;
        return true;
    }

    internal void CreditMiddlewareVendors(IEnumerable<string> ids, string buyerName)
    {
        foreach (var offer in MiddlewareOffers().Where(o => ids.Contains(o.Id) && o.Seller != PlayerTechCompany))
            CreditEngineVendor(offer.Seller, offer.Price, buyerName);
    }

    internal F07MiddlewareOffer QuoteRivalMiddleware(AIStudio studio, double projectCost, bool online, string system, decimal budget)
    {
        return MiddlewareOffers().Where(offer => offer.Seller != studio.Name && MiddlewareSupports(offer, system) && (offer.Capability != "net" || online) &&
            offer.Price <= budget &&
            offer.Price <= Math.Min((double)RivalResearchAvailableCash(studio), projectCost * offer.WorkReduction))
            .OrderByDescending(offer => projectCost * offer.WorkReduction - offer.Price).FirstOrDefault();
    }

    internal bool TryBuyRivalMiddleware(AIStudio studio, F07MiddlewareOffer offer)
    {
        if (offer == null || !TrySpendRivalResearch(studio, offer.Price, "middleware-license/" + offer.Id)) return false;
        CreditEngineVendor(offer.Seller, offer.Price, studio.Name);
        return true;
    }

    internal EnginePurchaseQuote QuoteRivalEngine(AIStudio studio, string companyId, string system, string language, decimal budget, double? projectedReceipts = null) =>
        QuoteRivalEngine(studio, companyId, system, language, budget, projectedReceipts, 1);

    private EnginePurchaseQuote QuoteRivalEngine(AIStudio studio, string companyId, string system, string language, decimal budget, double? projectedReceipts, int subscriptionMonths)
    {
        if (!TechAvailability.IsLanguageDeployedBy(companyId, language) || !TechAvailability.IsSystemAvailable(system) ||
            !RivalSoftwareCanUse(companyId, system, language) || LanguageResearch.Supplement.QueryLanguageSystem(language,
                system, TechAvailability.CalendarYear, LanguageResearchSupplement.SystemProfile(language)) != TechSupportStatus.Supported) return null;
        int major = EngineSystemMajor(system);
        var catalog = TechHistoryCatalog.Current;
        return CompatibleRivalEngineOffers(ExternalEngineOffers(), system, major, language, offer =>
            catalog.Combinations.Any(edge => edge.LanguageId == language && edge.EngineVersionId == offer.Version &&
                edge.SystemId == system && edge.Status == TechSupportStatus.Supported && edge.Requirement != "licensed_sdk"))
            .Select(offer => QuoteEnginePurchase(offer.Id, studio.EmployeeCount, studio))
            .Where(quote => quote.Allowed && (decimal)quote.Upfront + (decimal)quote.Monthly * (subscriptionMonths - 1) <= budget)
            .OrderBy(quote => quote.Upfront + (double)quote.Monthly * (subscriptionMonths - 1) + (projectedReceipts ?? (double)budget) * quote.Offer.Terms.Royalty).FirstOrDefault();
    }

    private static IEnumerable<F07EngineOffer> CompatibleRivalEngineOffers(IEnumerable<F07EngineOffer> offers,
        string system, int engineMajor, string language, Func<F07EngineOffer, bool> historicalMatch) =>
        offers.Where(offer => offer.Technical is { } technical
            ? technical.UsesImplementation(language, system, engineMajor)
            : historicalMatch(offer));

    internal F07EngineDeal TryBuyRivalEngine(AIStudio buyer, EnginePurchaseQuote offer)
    {
        if (offer == null) return null;
        var live = QuoteEnginePurchase(offer.Offer.Id, buyer.EmployeeCount, buyer);
        return live.Allowed && offer.Upfront == live.Upfront && Equals(live.Offer.Terms, offer.Offer.Terms) &&
            TrySpendRivalResearch(buyer, live.Upfront, "engine-license/" + live.Offer.Id) ? ConfirmEnginePurchase(live, buyer.Name) : null;
    }

    internal bool TryFundRivalEngineMigration(AIStudio buyer, float fee, double validation, int slot) =>
        RivalResearchAvailableCash(buyer) >= (decimal)(fee + validation) &&
        TrySpendRivalResearch(buyer, (decimal)validation, "engine-migration/" + slot);

    internal EngineTechnicalRelease RivalGameToolchain(AIStudio studio) => DefaultEngineTechnicalRelease(RivalTechCompany(studio.Name));

    internal decimal F07TitleHeadroom(AIStudio studio, double content, int duration)
    {
        int months = _competitor.UpcomingReleases.Where(x => x.studio == studio).Select(x => x.monthsUntil).Append(duration).Max();
        var desk = Industry.Competitors.Firms.Find(d => d.Name == studio.Name);
        double available = CompetitorCashAfterOperations(FindRivalFirm(studio.Name), studio, months) - Outstanding(desk?.Project) - content;
        return Math.Max(0m, (decimal)available);
    }

    internal F07EngineDeal SignExternalRivalGameEngine(AIStudio studio, EngineTechnicalRelease toolchain, int duration, decimal headroom)
    {
        if (toolchain == null || _competitor == null) return null;
        decimal value = (decimal)(studio.MonthlyStaffCost * duration * FixF07Economy.Rules.ExternalGameLaborShare);
        double receipts = CompetitorAI.ExpectedEngineReceipts(studio);
        var quote = QuoteRivalEngine(studio, RivalTechCompany(studio.Name), toolchain.Exports[0].SystemId,
            toolchain.LanguageId, Math.Min(value, headroom), receipts, Math.Max(1, duration));
        if (quote == null) return null;
        return quote.Upfront + (double)quote.Monthly * Math.Max(0, duration - 1) + receipts * quote.Offer.Terms.Royalty < (double)value ? TryBuyRivalEngine(studio, quote) : null;
    }

    internal bool EngineVendorLostAdoption(string seller, int slot) => Industry.F07VendorSwitches.Any(s =>
        s.Seller == seller && s.Slot == slot && GameMonth - s.Month < FixF07Economy.Rules.DisplacementMonths);

    internal void RecordEngineVendorSwitch(AIStudio buyer, int slot)
    {
        var previous = buyer.Releases.Concat(_competitor.UpcomingReleases.Where(x => x.studio == buyer).Select(x => x.game))
            .OrderByDescending(game => game.WorkSerial).FirstOrDefault();
        if (previous.ExternalEngine is not { } contract || RivalStudio(contract.Seller)?.IsOperating != true) return;
        Industry.F07VendorSwitches.RemoveAll(s => s.Seller == contract.Seller && s.Buyer == buyer.Name && s.Slot == slot);
        Industry.F07VendorSwitches.Add(new(contract.Seller, buyer.Name, slot, GameMonth));
    }

    private int F07EngineStaff(AIStudio studio) => FindRivalFirm(studio.Name) is { } firm &&
        CompetitorOperatesDepartment(CompetitorCompanyId(studio.Name), EmpireKind.Engine) ? CompetitorDepartmentStaff(firm, EmpireKind.Engine) : 0;

    internal bool F07MiddlewareOccupies(Team team) => HasIndustryCampaign && Industry.F07Middleware.Any(p =>
        p.Company == PlayerTechCompany && p.RemainingWork > 0 && p.TeamId == team.DesktopId);

    private void AdvanceF07Middleware()
    {
        for (int i = 0; i < Industry.F07Middleware.Count; i++)
        {
            var product = Industry.F07Middleware[i];
            if (product.RemainingWork is not > 0 || product.LastWorkMonth >= GameMonth) continue;
            int staff;
            Team team = null;
            if (product.Company == PlayerTechCompany)
            {
                team = _teamMgr.Teams.Find(t => t.DesktopId == product.TeamId);
                if (team == null)
                {
                    team = _teamMgr.Teams.Find(CanAssignEngineTeam);
                    if (team != null) Industry.F07Middleware[i] = product = product with { TeamId = team.DesktopId };
                }
                if (team?.Task == TeamTask.None && team.CurrentProject == null && team.CurrentContract == null)
                    team.Task = TeamTask.DevelopEngine;
                staff = team?.Task == TeamTask.DevelopEngine ? team.Members.Count : 0;
            }
            else staff = RivalStudio(product.Company) is { IsOperating: true } studio && !CourtFrozen(studio.Name) ? F07EngineStaff(studio) : 0;
            if (staff <= 0) continue;
            int remaining = Math.Max(0, product.RemainingWork.Value - staff);
            Industry.F07Middleware[i] = product with { RemainingWork = remaining, LastWorkMonth = GameMonth,
                DueMonth = remaining == 0 ? GameMonth : int.MaxValue };
            if (remaining == 0 && team != null) team.Task = TeamTask.None;
        }
    }

    private void TickF07RivalEngines()
    {
        if (!HasIndustryCampaign || !ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem)) return;
        var rules = FixF07Economy.Rules;
        AdvanceF07Middleware();
        Industry.F07VendorSwitches.RemoveAll(s => GameMonth - s.Month >= rules.DisplacementMonths);
        var engines = Industry.F07RivalEngines.Select((engine, index) => (engine.Studio, index))
            .ToDictionary(row => row.Studio, row => row.index, StringComparer.Ordinal);
        var softwareBusy = _rivalProductResearch.Active.Where(project => project.Kind == RivalProductKind.Software)
            .Select(project => project.CompanyId).ToHashSet(StringComparer.Ordinal);
        foreach (var studio in _competitor.OperatingStudios)
        {
            int staff = F07EngineStaff(studio);
            if (staff <= 0 || CourtFrozen(studio.Name) || softwareBusy.Contains(CompetitorAI.IndustryStudioId(studio)) ||
                ControlsCorporateStudio(studio) || FindRivalFirm(studio.Name) is { Parent.Length: > 0 }) continue;
            int index = engines.GetValueOrDefault(studio.Name, -1);
            var engine = index < 0 ? null : Industry.F07RivalEngines[index];
            if (engine == null)
            {
                var technical = DefaultEngineTechnicalRelease(RivalTechCompany(studio.Name));
                if (technical != null && RivalResearchRoster(studio, TalentMarketDomain.Software).Length > 0 &&
                    RivalResearchAvailableCash(studio) >= rules.EngineDevelopmentCost &&
                    TrySpendRivalResearch(studio, rules.EngineDevelopmentCost, "engine-development"))
                    Industry.F07RivalEngines.Add(new(studio.Name, GameMonth, int.MaxValue, technical,
                        rules.EngineWorkMonths * rules.ReferenceStaff, GameMonth));
            }
            else if (engine.RemainingWork > 0)
            {
                if (engine.LastWorkMonth >= GameMonth) continue;
                string company = RivalTechCompany(studio.Name);
                if (!engine.Technical.Exports.Any(target => CanBuildEngineExport(engine.Technical.LanguageId, target.SystemId, company))) continue;
                var crew = RivalResearchRoster(studio, TalentMarketDomain.Software)
                    .OrderByDescending(person => F19RivalAbility(person, RivalProductKind.Software)).ThenBy(person => person.Id)
                    .Take(staff).ToArray();
                var input = new LanguageResearchMonth { TeamSize = crew.Length,
                    EffectivePersonMonths = F19RivalTeamWork(RivalProductKind.Software, crew, null),
                    WeightedMonthlyWage = crew.Length == 0 ? 0m : crew.Average(person => (decimal)person.Salary) };
                decimal work = LanguageResearchNumbers.MonthlyWork(input, engine.RemainingWork.Value - engine.WorkCredit);
                if (work <= 0m || !TryAttributeRivalResearchLabor(studio,
                    work * LanguageResearchNumbers.PersonMonthCost(input.WeightedMonthlyWage),
                    Math.Min(work * input.WeightedMonthlyWage, crew.Sum(person => (decimal)person.Salary)), "engine-development")) continue;
                decimal left = Math.Max(0m, engine.RemainingWork.Value - engine.WorkCredit - work);
                int remaining = (int)Math.Ceiling(left);
                decimal benchmarked = engine.BenchmarkedWork + work;
                decimal weighted = engine.WeightedBenchmark + work * EngineResearchBenchmark(engine.Technical.LanguageId,
                    input.EffectivePersonMonths, crew.Length);
                Industry.F07RivalEngines[index] = engine with { RemainingWork = remaining, WorkCredit = remaining - left,
                    LastWorkMonth = GameMonth, DueMonth = remaining == 0 ? GameMonth : int.MaxValue,
                    BenchmarkedWork = benchmarked, WeightedBenchmark = weighted,
                    Benchmark = remaining == 0 ? weighted / benchmarked : null };
            }
            else if (engine.DueMonth <= GameMonth)
            {
                foreach (var middleware in rules.Middleware)
                    if (StartMiddlewareDevelopment(middleware.Id, studio)) break;
            }
        }
    }
}
