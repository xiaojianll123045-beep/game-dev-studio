using System;
using System.Collections.Generic;
using System.Linq;

public sealed record GameLocalizationScope(string Region, string Language, bool Voice = false, bool Qa = true)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TranslationOwner Owner { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool OutsourceOverflow { get; init; }
}
internal sealed record GameLocalizationQuote(GameLocalizationScope Scope, int Words, int VoiceWords, int QaHours,
    long Fee, int Due, int Scheduled, double ConversionBoost, string DisabledReason)
{
    internal bool CanOrder => DisabledReason == null;
    internal int StaffHours { get; init; }
    internal int EligibleStaff { get; init; }
    internal int OutsourcedWords { get; init; }
    internal double RegionalLift { get; init; }
    internal long EstimatedUnits { get; init; }
    internal long EstimatedNet { get; init; }
    internal long StaffCost { get; init; }
    internal long BreakEvenUnits { get; init; } = -1;
}

public partial class GameManager
{
    private bool _orderingGameLocalization;

    internal static bool EcoLocalizationReady(CommissionOrder order) =>
        order.Service != CommissionService.Localization || order.Localization is not { Scope.Owner.TeamId: not null, StaffHours: > 0 } terms ||
        terms.CompletedHours >= terms.StaffHours;

    internal bool EcoHasDeliveredLanguage(GameProject game, string region) =>
        game?.Commissions.Any(o => o.Service == CommissionService.Localization && o.Delivered && EcoLocalizationReady(o) &&
            o.Localization?.Scope is { } scope && FixF04MarketRules.LanguageShare(region, scope.Language) > 0) == true;

    internal IReadOnlyList<string> GameLocalizationLanguages(string region) => FixF04MarketRules.Languages(region);

    private int GameLocalizationPreviousSlot(string language) => CommissionProjects().SelectMany(p => p.Commissions)
        .Concat(_competitor.UpcomingReleases.Select(item => item.game.F04Launch?.Localization).OfType<CommissionOrder>())
        .Where(order => order.B07AwaitingDelivery && order.F17Vendor == null && order.Localization?.Scope.Language == language)
        .Select(order => order.Scheduled).DefaultIfEmpty(-1).Max();

    internal GameLocalizationQuote PreviewGameLocalization(GameProject game, GameLocalizationScope scope)
    {
        if (!CommissionProjects().Contains(game) || !CommissionMarketOpen || _gameOver || ModDecisionReadOnly ||
            game.IsReleased || game.Phase != DevPhase.Developing || !GameDevManager.UsesFullProduction(game))
            return new(scope, 0, 0, 0, 0, 0, 0, 0, Loc.Tr("fix.f04.unavailable"));
        double audience = scope == null ? 0 : FixF04MarketRules.LanguageShare(scope.Region, scope.Language);
        if (audience <= 0) return new(scope, 0, 0, 0, 0, 0, 0, 0, Loc.Tr("fix.f04.localization.invalid"));
        var quote = QuoteGameLocalization(game, scope, GameMonth, GameLocalizationPreviousSlot(scope.Language));
        if (!TranslationOwnerAvailable(scope.Language, scope.Owner))
            return quote with { DisabledReason = Loc.Tr("fix.f17.unavailable") };
        if (scope.Owner?.Vendor is string vendor)
        {
            var named = F17SelectVendor(CommissionService.Localization, quote.Fee, quote.Due, quote.Scheduled, vendor);
            quote = quote with { Fee = named.Fee, Scheduled = named.Scheduled };
        }
        else if (scope.Owner?.TeamId != null)
        {
            var crew = _teamMgr.Teams.First(t => t.DesktopId == scope.Owner.TeamId).Members
                .Where(e => ServiceLanguages(e).Contains(scope.Language) && GameDevManager.WorkingThisMonth(e) && !IsActiveTalentSupervisor(e)).ToArray();
            if (crew.Length == 0) return quote with { DisabledReason = Loc.Tr("fix.f17.unavailable") };
            int days = Math.Max(1, WorkMonthDays);
            int capacity = days * 2 * crew.Length;
            int backlog = CommissionProjects().SelectMany(p => p.Commissions)
                .Where(o => o.B07AwaitingDelivery && o.Localization?.Scope.Owner?.TeamId == scope.Owner.TeamId)
                .Sum(o => Math.Max(0, o.Localization.StaffHours - o.Localization.CompletedHours));
            double rate = FixF04MarketRules.Value("localizationWordsPerMonth") / (8 * days);
            int words = scope.OutsourceOverflow ? Math.Min(quote.Words, (int)(Math.Max(0, capacity - backlog) * rate)) : quote.Words;
            int hours = (int)Math.Ceiling(words / rate);
            int external = quote.Words - words;
            long extras = (long)Math.Ceiling(quote.VoiceWords * FixF04MarketRules.Value("localizationVoiceWordPrice") +
                external * FixF04MarketRules.Value("localizationWordPrice") + quote.QaHours * FixF04MarketRules.Value("localizationQaHourPrice"));
            int finish = hours == 0 ? quote.Due : GameMonth + (int)Math.Ceiling((hours + backlog) / (double)capacity);
            quote = quote with { Fee = extras, StaffHours = hours, EligibleStaff = crew.Length, OutsourcedWords = external,
                StaffCost = (long)Math.Ceiling(crew.Average(e => (double)e.Salary) * hours / (8 * days)),
                Scheduled = Math.Max(finish, extras > 0 ? quote.Scheduled : quote.Due) };
        }
        string reason = game.Commissions.Any(o => o.Service == CommissionService.Localization && (o.Delivered || o.B07AwaitingDelivery) &&
            (o.Localization?.Scope.Language ?? DefaultGameLocalization().Language) == scope.Language) ? Loc.Tr("fix.f04.localization.duplicate") :
            _res.Money < quote.Fee ? Loc.Tr("fix.f04.funds") : null;
        if (reason != null) return quote with { DisabledReason = reason };
        return EcoTranslationReturn(game, quote, audience);
    }

    // Conservative launch-month estimate. Only the regional sales clearing process books revenue.
    private GameLocalizationQuote EcoTranslationReturn(GameProject game, GameLocalizationQuote quote, double audience)
    {
        string region = quote.Scope.Region;
        double lift = audience * quote.ConversionBoost;
        double opportunities = 0;
        if (GameRegionAccess("0", region, GameMonth))
        foreach (var form in new[] { Platform.PC, Platform.Console, Platform.Mobile })
        {
            if (game.Platform != Platform.All && game.Platform != form) continue;
            var pool = form == Platform.PC ? RegionalMarketPool.ComputerGame :
                form == Platform.Mobile ? RegionalMarketPool.Mobile : RegionalMarketPool.ConsoleGame;
            foreach (var cohort in GameDeviceCohorts(region, form, GameMonth))
            {
                if (!GameRunsInCohort(game, game.PlatformTarget, form, cohort, GameMonth)) continue;
                double purchases = FixF04MarketRules.GameMonthlyPurchases(pool, region, CalendarYearAt(GameMonth), GameMonth % 12 + 1,
                    cohort.Units, CalendarYearAt(cohort.LaunchMonth), (cohort.LaunchMonth % 12 + 12) % 12 + 1);
                opportunities += FixF04MarketRules.GameGenreBudget(game.Genre, Math.Clamp(purchases * GameRegionEconomy(region), 0, cohort.Units));
            }
        }
        int competitors = 1 + _devMgr.CompletedProjects.Count(p => p.IsReleased && p.Genre == game.Genre && p.MonthsOnMarket < p.SalesLifetimeMonths);
        long units = (long)Math.Floor(opportunities * lift / competitors);
        double netPrice = (game.PriceModel == PriceModel.Free ? GameReleasePricing.FreeUnitValue(game.AdIntensity) :
            Math.Max(0, game.OriginalListPrice)) * GameDevManager.StoreShare(game.Platform) * game.GarageStudioRevenueShare;
        long cost = quote.Fee + quote.StaffCost;
        return quote with { RegionalLift = lift, EstimatedUnits = units, EstimatedNet = (long)Math.Floor(units * netPrice) - cost,
            BreakEvenUnits = netPrice > 0 ? (long)Math.Ceiling(cost / netPrice) : -1 };
    }

    internal static GameLocalizationQuote QuoteGameLocalization(GameProject game, GameLocalizationScope scope, int month, int previousSlot)
    {
        double genreText = game.Genre is GameGenre.VIS or GameGenre.RPG or GameGenre.AVG or GameGenre.MOV ? 3 : 1;
        int words = (int)Math.Ceiling(FixF04MarketRules.Value("localizationWords") * Math.Clamp(game.Scale, .05, 1) * genreText);
        int voiceWords = scope.Voice ? (int)Math.Ceiling(words * FixF04MarketRules.Value("localizationVoiceFraction")) : 0;
        int qaHours = scope.Qa ? (int)Math.Ceiling(FixF04MarketRules.Value("localizationQaHours") * Math.Max(.25, game.Scale) * genreText) : 0;
        long fee = (long)Math.Ceiling(words * FixF04MarketRules.Value("localizationWordPrice") +
            voiceWords * FixF04MarketRules.Value("localizationVoiceWordPrice") + qaHours * FixF04MarketRules.Value("localizationQaHourPrice"));
        int months = Math.Max(1, (int)Math.Ceiling((words + voiceWords * 2) / FixF04MarketRules.Value("localizationWordsPerMonth")));
        int due = month + months;
        double boost = FixF04MarketRules.Value("localizationConversion") +
            (scope.Voice ? FixF04MarketRules.Value("localizationVoiceConversion") : 0) +
            (scope.Qa ? FixF04MarketRules.Value("localizationQaConversion") : 0);
        return new(scope, words, voiceWords, qaHours, fee, due, Math.Max(due, previousSlot + 1), boost, null) { OutsourcedWords = words };
    }

    internal bool OrderGameLocalization(GameProject game, GameLocalizationQuote quote)
    {
        if (quote?.CanOrder != true || PreviewGameLocalization(game, quote.Scope) != quote) return false;
        return PlaceCommission(game, LocalizationOrder(quote), localization: quote.Scope);
    }

    private CommissionOrder LocalizationOrder(GameLocalizationQuote quote) =>
        new(CommissionService.Localization, quote.Fee, GameMonth, quote.Due, quote.Scheduled)
        {
            F17Vendor = quote.Scope.Owner?.Vendor,
            F17Escrow = quote.Scope.Owner?.Vendor == null ? 0 : quote.Fee,
            Localization = new(quote.Scope, quote.Words, quote.VoiceWords, quote.QaHours, quote.ConversionBoost)
                { StaffHours = quote.StaffHours, OutsourcedWords = quote.OutsourcedWords }
        };

    private GameLocalizationScope DefaultGameLocalization() => new(HomeRegion, GameLocalizationLanguages(HomeRegion).First());

    internal IEnumerable<EcoCostOffer> EcoLanguageOffers(string business)
    {
        if (business != "language" || !HasIndustryCampaign || !CommissionMarketOpen) yield break;
        var policy = Industry.GroupPolicy ?? new ExecutivePolicy();
        var priorities = (policy.StrategicLanguages ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var scopes = RegionalMarket.Regions.SelectMany(region => GameLocalizationLanguages(region)
            .Where(code => priorities.Length == 0 || priorities.Contains(code))
            .Select(code => new GameLocalizationScope(region, code)))
            .GroupBy(x => x.Language).Select(g => g.OrderByDescending(x => FixF04MarketRules.LanguageShare(x.Region, x.Language)).First()).ToArray();
        var providers = CommissionMarketProviders();
        int index = 0;
        foreach (var game in _devMgr.Projects.Where(p => p.Phase == DevPhase.Developing && !p.IsReleased))
        {
            index++;
            foreach (var scope in scopes)
            {
                string code = scope.Language;
                var saved = SavedTranslationOwner(code);
                var team = _teamMgr.Teams.Where(t => t.Members.Any(e => ServiceLanguages(e).Contains(code)))
                    .OrderByDescending(t => t.DesktopId == saved?.TeamId).FirstOrDefault();
                var options = new List<(string mode, GameLocalizationScope scope)>();
                if (team != null)
                {
                    var own = scope with { Owner = new TranslationOwner(team.DesktopId) };
                    options.Add(("internal", own with { Qa = false }));
                    options.Add(("proof", own));
                    options.Add(("overflow", own with { OutsourceOverflow = true }));
                }
                string vendor = providers.FirstOrDefault(v => v == policy.PreferredVendor) ??
                    providers.FirstOrDefault(v => v == saved?.Vendor) ?? providers.FirstOrDefault();
                options.Add(("professional", scope with { Owner = vendor == null ? null : new TranslationOwner(Vendor: vendor) }));
                foreach (var option in options)
                {
                    var q = PreviewGameLocalization(game, option.scope);
                    if (!q.CanOrder || option.mode == "overflow" && (q.OutsourcedWords == 0 || q.StaffHours == 0)) continue;
                    int duration = Math.Max(1, q.Scheduled - GameMonth);
                    long qa = Math.Min(q.Fee, (long)Math.Ceiling(q.QaHours * FixF04MarketRules.Value("localizationQaHourPrice")));
                    yield return new EcoCostOffer($"language:{index}:{code}:{option.mode}", option.mode, game.Name, q.Fee, 0,
                        q.EstimatedNet + q.Fee + q.StaffCost, duration, () => OrderGameLocalization(game, q))
                    {
                        Payroll = q.StaffCost, Purchase = q.Fee - qa, Rework = qa, Units = q.EstimatedUnits, Work = q.StaffHours + q.QaHours,
                        Quality = (int)Math.Round(q.ConversionBoost * 100), Deadline = duration, Language = code,
                        Vendor = q.Scope.Owner?.Vendor ?? "", ReturnDelay = duration - 1
                    };
                }
            }
        }
    }

    internal static double GameSalesExposure(GameProject game) => Math.Max(0, game.MonthlySalesBonus) /
        Math.Pow(1.10f, game.Commissions.Count(o => o.Service == CommissionService.Localization && o.Delivered && o.Localization == null));

    internal double LocalizedGameConversion(GameProject game, string owner, string region)
    {
        if (!game.Commissions.Any(o => o.Service == CommissionService.Localization && o.Delivered)) return 1;
        string home = owner == "0" ? HomeRegion : _competitor?.Studios.Where(s => MarketOwner(s.Name) == owner)
            .Select(StudioOfficeRegion).FirstOrDefault() ?? HomeRegion;
        return 1 + game.Commissions.Where(o => o.Service == CommissionService.Localization && o.Delivered && EcoLocalizationReady(o))
            .GroupBy(o => o.Localization?.Scope.Language ?? FixF04MarketRules.Languages(home).First())
            .Sum(g => g.Max(o => o.Localization is { } terms
                ? FixF04MarketRules.LanguageShare(region, terms.Scope.Language) * terms.ConversionBoost
                : (region == home ? FixF04MarketRules.Value("localizationConversion") : 0)));
    }
}

public sealed record GameLocalizationTerms(GameLocalizationScope Scope, int Words, int VoiceWords, int QaHours, double ConversionBoost)
{
    public int StaffHours { get; init; }
    public int CompletedHours { get; set; }
    public int OutsourcedWords { get; init; }
}
