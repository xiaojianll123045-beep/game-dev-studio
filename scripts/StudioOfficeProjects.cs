using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed record OfficeProjectPlan(string Name, GameGenre Genre, GameTheme Theme, int Months)
{
    internal const int MinMonths = 1, MaxMonths = 6;
    internal bool Valid => StudioCareerPresence.DisplayText(Name) && !string.IsNullOrWhiteSpace(Name) &&
        Enum.IsDefined(Genre) && Enum.IsDefined(Theme) && Months is >= MinMonths and <= MaxMonths;
}

internal sealed record OfficeProject(string Id, string Owner, OfficeProjectPlan Plan, int Started, long Cost, float Scale)
{
    internal int Ready => Started + Plan.Months;
    internal int Score => 40 + Plan.Months * 5;
    internal string MarketId => Owner + "/game/" + Id;
    public string Publication { get; set; }
    public int? Released { get; set; }
    // Cash expenses outside receipt.Net, rounded once per actual payment.
    public long MediaPaid { get; set; }
    public GameTradeInventory LaunchStock { get; set; }
    public long DealerPaidFromCash { get; set; }
    public GameSalesAccount Market { get; set; }
}

internal sealed record OfficePlanning(GameGenre[] Genres, GameTheme[] Themes, int MinMonths, int MaxMonths, long MonthlyCost);
internal sealed record OfficeProjectView(string Id, string Owner, OfficeProjectPlan Plan, int Started, int Ready,
    long Cost, int Score, int? Released, int Units, long Revenue, GameSalesReceipt LastSale);

internal static class OfficeProjectAudience
{
    private static IEnumerable<OfficeProject> Publications(OfficeFirm firm) =>
        (firm.Projects?.Values.AsEnumerable() ?? []).Where(p => p.Market?.Receipts.Count > 0);
    internal static StudioAudience OfficeAudience(this OfficeFirm firm)
    {
        var titles = Publications(firm).ToArray();
        return new(titles.Length,titles.Sum(p => StudioAudience.Points(p.Score)));
    }
    internal static int OfficeGenreUses(this OfficeFirm firm, GameProject game, int month) => Publications(firm).Count(p =>
        p.MarketId != game.DesktopId && p.Plan.Genre == game.Genre && p.Plan.Theme == game.Theme &&
        p.Released is int release && GameDevManager.WithinSaturationWindow(release, month));
    internal static int OfficeFans(this OfficeFirm firm) => (int)Math.Min(int.MaxValue,
        Publications(firm).Sum(p => p.Market.Receipts.Sum(r => (long)r.Units)) / 50);
}

public partial class GameManager
{
    private long OfficeProjectMonthlyCost => IndustryOsArtBudget(DesignBlueprint.Rules.Starter);
    private bool OfficePcAvailable => EraPlatform(Platform.PC) &&
        (OpeningSnapshot?.ServicesOnly != true || WorldTechnology.IsAvailable("device.Desktop"));
    private OfficePlanning CaptureOfficePlanning() => new(OfficePcAvailable ? EraGenres() : [],
        OfficePcAvailable ? Enum.GetValues<GameTheme>().Where(t => GameInitialUnlocks.IsThemeUnlocked(t,WorldTechnology)).ToArray() : [],
        OfficeProjectPlan.MinMonths,OfficeProjectPlan.MaxMonths,OfficeProjectMonthlyCost);

    private static OfficeProjectView[] CaptureOfficeProjects(OfficeBook book) => book.Firms.Values
        .Where(f => f.Projects != null).SelectMany(f => f.Projects.Values.Select(p => new OfficeProjectView(
            p.Id,f.Id,p.Plan,p.Started,p.Ready,p.Cost,p.Score,p.Released,p.Market?.Receipts.Sum(r => r.Units) ?? 0,
            p.Market?.Receipts.Sum(r => (long)r.Net) ?? 0,p.Market?.Receipts.LastOrDefault()))).ToArray();

    internal IEnumerable<OfficeProject> OfficeMarketTitles() => OfficeLedger?.Firms.Values.Where(f => f.Projects != null)
        .SelectMany(f => f.Projects.Values).Where(p => p.Released.HasValue) ?? [];

    private bool StartOfficeProject(OfficeBook book, OfficeOrder order)
    {
        if (!book.Firms.TryGetValue(order.Actor,out var firm) || order.Request.Plan is not { } plan || !OfficePcAvailable ||
            !EraGenre(plan.Genre) || !GameInitialUnlocks.IsThemeUnlocked(plan.Theme,WorldTechnology) ||
            firm.Projects?.Values.Any(p => p.Released == null || string.Equals(p.Plan.Name,plan.Name,StringComparison.OrdinalIgnoreCase)) == true)
            return false;
        long cost = checked(OfficeProjectMonthlyCost * plan.Months);
        if (firm.Cash < cost) return false;
        var project = new OfficeProject(order.Request.Id,firm.Id,plan,GameMonth,cost,ProjectScopeRules.Settings.MinimumPercent / 100f);
        (firm.Projects ??= new(StringComparer.Ordinal)).Add(project.Id,project);
        firm.Cash -= cost;
        return true;
    }

    private bool PublishOfficeProject(OfficeBook book, OfficeOrder order)
    {
        if (!book.Firms.TryGetValue(order.Actor,out var firm) || firm.Projects?.GetValueOrDefault(order.Request.Item) is not { } project ||
            project.Released.HasValue || order.Signed < project.Ready) return false;
        project.Publication = order.Request.Id;
        project.Released = GameMonth;
        return true;
    }

    private void SettleOfficeProjectSales()
    {
        if (!OfficeExecuting) return;
        foreach (var firm in OfficeLedger.Firms.Values.Where(f => f.Projects != null))
        {
            B01PayOfficeDelivery(firm);
            foreach (var work in firm.Projects.Values.Where(p => !p.Released.HasValue && p.Ready <= GameMonth && p.LaunchStock == null))
                _devMgr.PrepareOfficeLaunch(firm, work);
            foreach (var project in firm.Projects.Values.Where(p => p.Released.HasValue))
                _devMgr.BookOfficeProjectSale(firm,project);
        }
    }

    private static Dictionary<string,long> ValidateOfficeProjects(OfficeBook book, int month)
    {
        var cash = book.Firms.Values.ToDictionary(f => f.Id,f => f.OpeningCash);
        var orders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var firm in book.Firms.Values.Where(f => f.Projects != null)) {
            long B01DeliveryCents = 0;
            foreach (var (id,project) in firm.Projects) {
                string start = OfficeBook.Key(firm.Id,id);
                if (project == null || id != project.Id || project.Owner != firm.Id || project.Plan?.Valid != true || project.Cost < 0 ||
                    !float.IsFinite(project.Scale) || project.Scale is <= 0 or > 1 || project.Started is < 1 || project.Started > month ||
                    !book.Results.TryGetValue(start,out var signed) || signed.Status != "applied" || signed.Month != project.Started ||
                    signed.Order.Request.Verb != OfficeVerb.StartProject || signed.Order.Request.Plan != project.Plan)
                    throw new JsonException("Invalid office project start");
                orders.Add(start);
                if (project.MediaPaid < 0 || project.DealerPaidFromCash < 0) throw new JsonException("Invalid office trade expenses");
                cash[firm.Id] = checked(cash[firm.Id] - project.Cost - project.MediaPaid - project.DealerPaidFromCash);
                if (project.Released is not int release) {
                    if (project.Publication != null || project.Market != null || project.DealerPaidFromCash != 0 ||
                        (project.MediaPaid > 0 && (project.LaunchStock == null || project.Ready > month)))
                        throw new JsonException("Unreleased office project has market data");
                    continue;
                }
                if (project.LaunchStock != null) throw new JsonException("Duplicate launch inventory");
                string publication = OfficeBook.Key(firm.Id,project.Publication);
                if (release < project.Ready || release > month || !book.Results.TryGetValue(publication,out var launch) ||
                    !orders.Add(publication) || launch.Status != "applied" || launch.Month != release ||
                    launch.Order.Request.Verb != OfficeVerb.PublishProject || launch.Order.Request.Item != id || launch.Order.Signed < project.Ready ||
                    project.Market is not { Receipts.Count: > 0 } market || market.LastMonth != market.Receipts[^1].Month ||
                    market.LastMonth > month || !double.IsFinite(market.Demand) || market.Demand < 0 ||
                    !double.IsFinite(market.UnitValue) || market.UnitValue <= 0)
                    throw new JsonException("Invalid office project publication");
                for (int i = 0; i < market.Receipts.Count; i++) {
                    var receipt = market.Receipts[i];
                    if (receipt == null || receipt.Age != i || receipt.Month != release + i || receipt.Units < 0 ||
                        !float.IsFinite(receipt.Net) || receipt.Net < 0 || !double.IsFinite(receipt.Gross) || receipt.Gross < 0)
                        throw new JsonException("Invalid office sales receipt");
                    cash[firm.Id] = checked(cash[firm.Id] + (long)receipt.Net);
                    B01DeliveryCents = checked(B01DeliveryCents + B01DeliveryShortfallCents(receipt.Trade));
                }
            }
            if (checked(firm.B01DeliveryPaid * 100 + firm.B01DeliveryPayableCents) != B01DeliveryCents)
                throw new JsonException("Office delivery expenses differ from sales receipts");
            cash[firm.Id] = checked(cash[firm.Id] - firm.B01DeliveryPaid);
        }
        if (book.Results.Any(r => r.Value.Status == "applied" &&
            r.Value.Order.Request.Verb is OfficeVerb.StartProject or OfficeVerb.PublishProject && !orders.Contains(r.Key)))
            throw new JsonException("Missing office project for applied decision");
        return cash;
    }
}

public partial class GameDevManager
{
    private static GameProject OfficeGameProduct(OfficeProject work)
    {
        float price = ProductPricing.GameRecommendation(work.Scale);
        var game = new GameProject {
            Name = work.Plan.Name, Genre = work.Plan.Genre, Theme = work.Plan.Theme, Platform = Platform.PC,
            DesktopId = work.MarketId, PlatformCatalogId = work.MarketId, Scale = work.Scale,
            OriginalReleaseMonth = work.Released ?? work.Ready + 1, IsReleased = work.Released.HasValue, Phase = DevPhase.Released,
            TradeInventoryBeforeRelease = work.LaunchStock,
            FinalScore = work.Score, GraphicsScore = work.Score, GameplayScore = work.Score, AudioScore = work.Score,
            StoryScore = work.Score, NetworkScore = work.Score, StabilityScore = work.Score,
            DevelopmentCost = work.Cost, SuggestedPrice = price, MonthsOnMarket = work.Market?.Receipts.Count ?? 0
        };
        game.Market = work.Market;
        game.SetBookedUnits(work.Market?.Receipts.Sum(r => r.Units) ?? 0);
        return game;
    }

    internal void PrepareOfficeLaunch(OfficeFirm firm, OfficeProject work)
    {
        work.LaunchStock = PrepareGameLaunchMedia(OfficeGameProduct(work), null, 1, firm);
    }

    internal void BookOfficeProjectSale(OfficeFirm firm, OfficeProject work)
    {
        int month = _gm.GameMonth;
        int age = month - work.Released.Value;
        if (work.Market?.LastMonth >= month) return;
        var game = OfficeGameProduct(work);
        if (age >= game.SalesLifetimeMonths)
        {
            _gm.SettleGameDealerBalances(game, work.Market?.TradeInventory, 0, office: firm);
            return;
        }
        var market = work.Market ??= LaunchAudience(game,0,null,_gm.GetNodeOrNull<MarketTrendManager>("MarketTrendManager"),
            FairPrice(game,work.Score),null,firm);
        game.Market = market;
        market.TradeInventory ??= work.LaunchStock;
        work.LaunchStock = null;
        var receipt = QuoteSalesMonth(game,market,age,month,office:firm);
        CommitGameTrade(game, receipt, null, firm);
        market.Receipts.Add(receipt);
        market.LastMonth = month;
        market.Gross += receipt.Gross;
        firm.Cash = checked(firm.Cash + (long)receipt.Net);
        GameManager.B01PayOfficeDelivery(firm);
        _gm.BookEconomicGameReceipt(game,receipt,null,firm.Id);
    }
}
