using System;
using System.Linq;

public enum GameAdAudience { Automatic, Broad, Core, Casual, Narrative, Social }

internal sealed record F04RivalLaunch(int AnnouncedMonth, int ReleaseMonth, double AdBudget,
    GameAdAudience Audience, CommissionOrder Localization);
internal sealed record GameAdQuote(GameAdAudience Audience, int Month, long Fee, double EffectiveBudget, string DisabledReason)
{
    internal bool CanOrder => DisabledReason == null;
}

public partial class GameProject
{
    public GameAdAudience F04AdAudience { get; set; }
}

internal static class FixF04GamePromotion
{
    internal static GameAdAudience Audience(GameGenre genre) => genre switch
    {
        GameGenre.RPG or GameGenre.AVG or GameGenre.VIS or GameGenre.MOV => GameAdAudience.Narrative,
        GameGenre.MMO or GameGenre.MOBA or GameGenre.ETC or GameGenre.SPO => GameAdAudience.Social,
        GameGenre.PZL or GameGenre.MUS or GameGenre.RAC => GameAdAudience.Casual,
        _ => GameAdAudience.Core
    };

    internal static double Match(GameAdAudience audience, GameGenre genre, MarketBuyer buyer)
    {
        if (audience == GameAdAudience.Automatic) audience = Audience(genre);
        if (audience == GameAdAudience.Broad) return FixF04MarketRules.Value("adPartialMatch");
        var expected = buyer switch
        {
            MarketBuyer.CorePlayer => GameAdAudience.Core,
            MarketBuyer.CasualPlayer => GameAdAudience.Casual,
            MarketBuyer.NarrativePlayer => GameAdAudience.Narrative,
            _ => GameAdAudience.Social
        };
        return FixF04MarketRules.Value(audience == expected ? "adFullMatch" : "adMismatch");
    }
}

public partial class GameManager
{
    internal double GameAdvertisingCostFactor(int month) => IndustryOsPromotionCostFactor *
        (_calSys?.GetSlot(month).MarketingCostMultiplier ?? 1);

    internal double GameAdvertisingCostFactor(int month, GameGenre genre, GameAdAudience audience = GameAdAudience.Automatic) =>
        GameAdvertisingCostFactor(month) * AdMarketAt(month, genre, audience).CostFactor;

    internal (int Price, float Efficiency) QuoteMarketingAction(GameProject game, int month, MarketingAction action)
    {
        double factor = GameAdvertisingCostFactor(month);
        if (!action.BuysAdSlots) return (action.Price(factor), 1f);
        var market = AdMarketAt(month, game.Genre, game.F04AdAudience, AdUnits(action.Cost));
        return (action.Price(factor * market.CostFactor), (float)market.Efficiency);
    }

    internal GameAdQuote PreviewGameAdvertising(GameProject game, GameAdAudience audience, long fee)
    {
        int start = GameMonth + (game?.IsReleased == true ? 1 : 0);
        string reason = game == null || !_devMgr.Projects.Contains(game) || ModDecisionReadOnly || _gameOver ||
            !Enum.IsDefined(audience) || (game.IsReleased ? fee <= 0 : fee != 0) ||
            game.IsReleased && (game.Market == null || game.MonthsOnMarket >= game.SalesLifetimeMonths)
            ? Loc.Tr("fix.f04.unavailable") : fee > _res.Money ? Loc.Tr("fix.f04.funds") :
            game.IsReleased && game.Market.RegionAdPlans.Any(plan => plan.Month == start) ? Loc.Tr("fix.f04.ad.scheduled") : null;
        double budget = 0;
        if (game != null && fee > 0)
        {
            budget = GameAdvertisingBudget(game.Genre, audience, start, fee, out double efficiency) * efficiency / 100_000d;
        }
        return new(audience, start, fee, budget, reason);
    }

    private double GameAdvertisingBudget(GameGenre genre, GameAdAudience audience, int month, long fee, out double efficiency)
    {
        double baseBudget = (float)fee / GameAdvertisingCostFactor(month);
        double availableBudget = baseBudget / AdMarketAt(month, genre, audience).CostFactor;
        efficiency = AdMarketAt(month, genre, audience, AdUnits(availableBudget)).Efficiency;
        return availableBudget;
    }

    internal bool OrderGameAdvertising(GameProject game, GameAdQuote quote)
    {
        if (quote?.CanOrder != true || PreviewGameAdvertising(game, quote.Audience, quote.Fee) != quote) return false;
        if (!game.IsReleased)
        {
            game.F04AdAudience = quote.Audience;
            return true;
        }
        var plan = new GameRegionalAdPlan(quote.Month, quote.EffectiveBudget, quote.Audience);
        int paidMonth = GameMonth;
        double bookedBudget = GameAdvertisingBudget(game.Genre, quote.Audience, quote.Month, quote.Fee, out _);
        game.Market.RegionAdPlans.Add(plan);
        if (_res.SpendMoney(quote.Fee, "marketing", game.Name))
        {
            RecordAdPurchase(paidMonth, quote.Month, game.Genre, quote.Audience, (decimal)(double)(float)quote.Fee, bookedBudget);
            return true;
        }
        game.Market.RegionAdPlans.Remove(plan);
        return false;
    }

    internal F04RivalLaunch FinanceAnnouncedGame(AIStudio studio, AIStudio.AIGameRelease game, int month)
    {
        double budget = 0;
        var audience = FixF04GamePromotion.Audience(game.Genre);
        CommissionOrder localization = null;
        if (HasIndustryCampaign)
        {
            var firm = MarketRivals.Firms.Find(f => f.Name == studio.Name);
            double funds = Math.Max(0, Math.Min(studio.Money, CompetitorCashAfterOperations(firm, studio, Math.Max(1, game.ReleaseMonth - month))));
            var ad = MarketingAction.Choices[0];
            var market = AdMarketAt(month, game.Genre, audience, AdUnits(ad.Cost));
            int fee = ad.Price(GameAdvertisingCostFactor(month) * market.CostFactor);
            if (game.Score >= 65 && funds >= fee * 4d)
            {
                studio.PostCash(-fee, StudioCashKind.Expense, "advertising/" + game.WorkSerial, exact: -fee);
                RecordAdPurchase(month, month, game.Genre, audience, fee, ad.Cost);
                budget = ad.Cost * market.Efficiency / 100_000d;
                funds -= fee;
            }
            string home = StudioOfficeRegion(studio) ?? HomeRegion;
            string native = GameLocalizationLanguages(home).First();
            var language = RegionalMarket.Regions.Where(region => region != home && GameRegionAccess(GameRegionRivalOwner(studio.Name), region, month))
                .SelectMany(region => GameLocalizationLanguages(region).Where(code => code != native)
                    .Select(code => new GameLocalizationScope(region, code)))
                .OrderByDescending(scope => FixF04MarketRules.LanguageShare(scope.Region, scope.Language)).FirstOrDefault();
            if (language != null)
            {
                var product = new GameProject { Genre = game.Genre };
                var quote = QuoteGameLocalization(product, language, month, GameLocalizationPreviousSlot(language.Language));
                if (quote.Scheduled <= game.ReleaseMonth && funds >= quote.Fee * 4d)
                {
                    studio.PostCash(-quote.Fee, StudioCashKind.Expense, "localization/" + game.WorkSerial);
                    localization = LocalizationOrder(quote);
                }
            }
        }
        return new(month, game.ReleaseMonth, budget, audience, localization);
    }
}
