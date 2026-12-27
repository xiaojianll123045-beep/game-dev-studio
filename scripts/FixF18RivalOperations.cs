using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class FixF18RivalOperations
{
    public int LastMonth { get; set; } = -1;
    public int ObservedSales { get; set; }
    public float Dau { get; set; }
    public float Mau { get; set; }
    public int Active { get; set; }
    public int DdosCooldownUntil { get; set; }
    public bool DdosProtected { get; set; }
    public FixF18PassBook Passes { get; set; } = new();
}

public partial class GameManager
{
    internal bool F18RivalOnlineReady(AIStudio studio) => F18NetworkGamesAvailable &&
        ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem) && FindRivalFirm(studio.Name)?.EntrantCommerce is
            { Server: not ServerTier.None, F18ServerArrears: 0 } commerce && commerce.ServerPaidMonth >= GameMonth - 1;

    internal static bool F18CompetitiveGenre(GameGenre genre) => genre is
        GameGenre.FPS or GameGenre.MOBA or GameGenre.FTG or GameGenre.RTS or GameGenre.RAC or GameGenre.SPO;

    private (AIStudio.AIGameRelease Release, GameProject Game)[] F18EntrantProducts(AIStudio studio, int closed) =>
        studio.Releases.Where(r => r.ReleaseMonth <= closed && r.MarketSales?.Account != null && !r.MarketSales.AwaitingMarketOpen)
            .Select(r => (r, new StudioGameSeller(this, _competitor, studio, r).Product())).ToArray();

    private void CloseF18LegacyRival(IndustryRivalFirm firm, AIStudio studio)
    {
        var products = F18EntrantProducts(studio, GameMonth - 1).Where(p => p.Game.OnlineServices || p.Release.MarketSales.FreeToPlay).ToArray();
        var accounts = firm.F18LegacyServices;
        if (products.Length == 0 && firm.DistributionAccounts <= 0 && accounts == null &&
            !OsProjects.Products.Any(product => product.CompanyId == CompetitorAI.IndustryStudioId(studio) && product.InstallsByHardware.Count > 0) &&
            B05RivalSoftwarePrivacy(studio).ByRegion.Values.All(count => count <= 0)) return;
        accounts ??= firm.F18LegacyServices = new();
        if (accounts.LastMonth >= GameMonth) return;
        accounts.LastMonth = GameMonth;
        CloseF18RivalGames(firm, studio, accounts, products, new Dictionary<GameProject, int>(), 0, 0);
        CloseF18RivalPrivacy(firm, studio, accounts);
    }

    private void CloseF18RivalPrivacy(IndustryRivalFirm firm, AIStudio studio, CompetitorEntrantCommerce commerce)
    {
        var book = commerce.F18Privacy;
        if (book.LastMonth >= GameMonth) return;
        book.LastMonth = GameMonth;
        string home = StudioOfficeRegion(studio) ?? HomeRegion;
        var products = F18EntrantProducts(studio, GameMonth - 1);
        var games = new Dictionary<string, double>();
        foreach (var (release, game) in products.Where(row => row.Game.OnlineServices))
        {
            var ops = release.MarketSales.F18Operations;
            if (ops?.LastMonth != GameMonth) continue;
            FixF18Rules.B09DistributeAccounts(games, ops.Active, FixF18Rules.B09GameRegions(game, home));
        }
        var store = commerce.Channels;
        FixF18Rules.Exposure[] exposures = [
            new(FixF18DataService.Game, home, games),
            FixF18Rules.B09StoreExposure(home, store.Platform == "closed", Math.Max(store.Accounts, firm.DistributionAccounts),
                B09OpenStoreRegions(studio, store, home, products.Select(row => row.Game))),
            B09OsExposure(CompetitorAI.IndustryStudioId(studio), home),
            FixF18Rules.B09CloudExposure(home, commerce.Enterprise?.CloudRegion, commerce.Enterprise?.CloudClients ?? 0,
                store.Trials.GetValueOrDefault("cloud")?.Customers ?? 0),
            B05RivalSoftwarePrivacy(studio)
        ];
        foreach (var exposure in exposures)
        {
            var receipt = FixF18Rules.SettlePrivacy(book, exposure, IndustryYear, GameMonth,
                WorldTechnology.IsAvailable("os.Ring") ? .002 : .015,
                EmpireState.Draw(MarketRivals.Seed, GameMonth, 82 + (int)exposure.Service * 100 + CompetitorCompanyId(studio.Name) * 17));
            commerce.F18PrivacyArrears += receipt.Governance + receipt.Notice + receipt.Remediation;
            if (receipt.Breach) studio.Reputation = Math.Max(0, studio.Reputation - 5);
        }
        if (commerce.F18PrivacyArrears > 0 && PayEntrantCommerce(firm, studio, commerce.F18PrivacyArrears, "commerce/privacy"))
            commerce.F18PrivacyArrears = 0;
    }

    private void CloseF18RivalGames(IndustryRivalFirm firm, AIStudio studio, CompetitorEntrantCommerce commerce,
        (AIStudio.AIGameRelease Release, GameProject Game)[] products, IReadOnlyDictionary<GameProject, int> requests,
        int totalDemand, int served)
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.LiveOpsSystem)) return;
        int closed = GameMonth - 1;
        foreach (var (release, game) in products)
        {
            var terms = release.MarketSales;
            var ops = terms.F18Operations ??= new() { ObservedSales = game.Sales, Dau = game.Sales * .3f, Mau = game.Sales * .6f };
            if (ops.LastMonth >= GameMonth) continue;
            ops.LastMonth = GameMonth;
            int requested = requests.GetValueOrDefault(game);
            int allocated = FixF18Rules.Share(requested, totalDemand, served);
            var pricing = GameReleasePricing.PlanAt(game, game.Market, closed);
            var (dau, mau) = FixF18Rules.ProjectActivity(ops.Dau, ops.Mau, Math.Max(0, game.Sales - ops.ObservedSales));
            ops.ObservedSales = game.Sales;
            float retainedDau = dau, retainedMau = mau;
            bool retail = game.MonthsOnMarket <= terms.Lifetime &&
                (game.MonthsOnMarket < terms.Lifetime || game.Market.LastMonth >= closed);
            bool competitive = FixF18Rules.Competitive(game);
            double availability = game.OnlineServices ? FixF18Rules.ConnectionFraction(requested, allocated,
                commerce.ServerPaidMonth == GameMonth) : 1;
            if (game.OnlineServices)
                availability = Math.Min(FixF18Rules.LimitActivity(availability, allocated, mau), InternetGameServiceReach(game, GameMonth));
            double loss = game.OnlineServices ? FixF18Rules.RetentionLoss(availability, competitive, 100) : 0;
            ops.Active = 0;
            bool funded = false;
            if (retail && availability > 0 && (game.OnlineServices || pricing.Model == PriceModel.Free))
            {
                dau *= (float)availability;
                mau *= (float)availability;
                long support = FixF18Rules.SupportBudget(mau, F18GameRegions(game).Length);
                long antiCheat = competitive ? FixF18Rules.FairPlayBudget(mau, 100) : 0;
                long baseCost = FixF18Rules.BaseOperatingCost(game.Scale);
                long cost = baseCost + support + antiCheat + (ops.DdosProtected ? ServerData.Balance.DdosProtectionOperatingCost : 0);
                long ads = pricing.Model == PriceModel.Free ? FixF18Rules.AdvertisingIncome(dau,
                    ServerData.Balance.OperatingDefaultArpu, pricing.MonetizationIntensity) : 0;
                // A studio can fund operations against this period's advertising receipts.
                if (cost <= ads + CompetitorOperatingWallet(firm, studio) && (decimal)(cost - ads) <= studio.Wallet.Available)
                {
                    PostEntrantCommerceIncome(studio, "liveops/ads", ads);
                    funded = cost == 0 || (decimal)cost <= studio.Wallet.Available;
                    if (funded && cost > 0) studio.PostCash(-cost, StudioCashKind.Expense, "commerce/liveops", exact: -cost);
                    ops.Active = funded ? (int)mau : 0;
                }
                if (funded && EraOnline && F18NetworkGamesAvailable && game.OnlineServices && allocated > 0 &&
                    dau >= FixF18Rules.Rules.DdosDailyPlayers && GameMonth >= ops.DdosCooldownUntil &&
                    IndustryReplay.For("f18-rival-crisis").NextDouble() < FixF18Rules.DdosProbability(FixF18Rules.Rules.DdosProbability, ops.DdosProtected))
                {
                    ops.DdosCooldownUntil = GameMonth + FixF18Rules.Rules.DdosCooldownMonths;
                    if (!ops.DdosProtected && PayEntrantCommerce(firm, studio, FixF18Rules.Rules.DdosSetupCost, "commerce/liveops/protection"))
                        ops.DdosProtected = true;
                    else loss += FixF18Rules.Rules.DdosUnmitigatedLoss;
                }
            }
            ops.Dau = retainedDau * (float)(1 - loss);
            ops.Mau = retainedMau * (float)(1 - loss);
            foreach (var kind in Enum.GetValues<FixF18PassKind>())
            {
                bool progress = kind == FixF18PassKind.Progress;
                var rules = FixF18Rules.Rules;
                var pass = ops.Passes.Get(kind);
                double audience = progress ? ops.Active : Math.Max(ops.Mau, game.Sales * .25);
                FixF18Rules.ClosePass(pass, kind, GameMonth, funded && game.OnlineServices, audience,
                    cost => PayEntrantCommerce(firm, studio, cost, "commerce/pass/production"),
                    income => PostEntrantCommerceIncome(studio, "pass", income), manager: this, game: game);
                if (pass != null || !retail || !F18SeasonPassReady(progress) || progress && (!funded || !game.OnlineServices)) continue;
                int price = progress ? rules.ProgressPassPrice : rules.ContentPassPrice;
                int cost = progress ? rules.ProgressBudget : rules.ContentBudget;
                if (audience * rules.PassTakeRate * price >= cost && CompetitorOperatingWallet(firm, studio) >= cost)
                    ops.Passes.Put(kind, new FixF18Pass { StartMonth = GameMonth, Price = price, Budget = cost,
                        Season = new SeasonDefinition { GameName = game.Name, SeasonNumber = 1, IsActive = true, F18Managed = true,
                            DurationMonths = progress ? rules.ProgressPassMonths : rules.ContentPassMonths, InvestAmount = cost } });
            }
        }
    }
}

public sealed partial class IndustryRivalFirm
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CompetitorEntrantCommerce F18LegacyServices { get; set; }
}
