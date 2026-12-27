using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

// Stored alongside the stable work serial. Released games without these terms are closed historical sales.
internal sealed class StudioTitleSales
{
    public GameSalesAccount Account { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public F04RivalLaunch F04Launch { get; set; }
    public long DevelopmentCost { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long F17Promotion { get; set; }
    public int Modules { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OpenWorld { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FreeToPlay { get; set; }
    public bool? F18Online { get; set; }
    public FixF18RivalOperations F18Operations { get; set; }
    public EngineeringAxes Position { get; set; }
    public IndustryPlatformTarget Target { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public EngineExport B02DesktopBuild { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool B02RecordedBuild { get; set; }
    public F05BuildCertificate F05Certificate { get; set; }
    public int EngineSlot { get; set; }
    public F07EngineDeal ExternalEngine { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int B07ShippedDefects { get; set; }
    public int SignedEngineGeneration { get; set; }
    public string MiddlewareId { get; set; }
    public float RoyaltyRate { get; set; }
    public float Quality { get; set; }
    public float Review { get; set; }
    public float Paid { get; set; }
    public int Lifetime { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StudioDirectPriceReview DirectPriceReview { get; set; }
    // A signed title may still ship during a workout. Its first market booking waits for recovery.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AwaitingMarketOpen { get; set; }
    internal bool Finished(IndustryStudioDistribution deal) => !AwaitingMarketOpen && Account != null && Account.Receipts.Count >= Lifetime &&
        Pending.Count == 0 && Account.TradeInventory?.DealerBalances.Count is not > 0 && deal is not { Deferred: > 0, PortMonth: < 0 };
    public List<StudioGamePayment> Pending { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int, float> F17TitleDeductions { get; set; }
    internal double F17Deductions(int from, int through) => F17TitleDeductions?.Where(row => row.Key > from && row.Key <= through)
        .Sum(row => (double)row.Value) ?? 0;
}

internal sealed record DelistedStudioTitle(string Name, int Month, double? ProductionCost, StudioTitleSales Sales);

public partial class AIStudio
{
    // Only the historical settlement factory creates this temporary beneficiary.
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool HistoricalSalesBeneficiary { get; init; }
    internal Dictionary<long, DelistedStudioTitle> DelistedSales { get; set; } = new();
    internal bool HasPendingTitlePayments() => Releases.Any(r => r.MarketSales?.Pending.Count > 0) ||
        DelistedSales.Values.Any(r => r.Sales.Pending.Count > 0);
    internal double DelistedNet(int from, int through) => DelistedSales.Values.Sum(work =>
        work.Sales.Account.Receipts.Where(r => r.Month > from && r.Month <= through).Sum(r => (double)r.Net) +
        work.Sales.Account.RegionalReceipts.Where(r => r.Month > from && r.Month <= through).Sum(r => (double)r.Net) - work.Sales.F17Deductions(from, through));
}

internal sealed record StudioGamePayment(int Earned, int Due, float Amount);
internal sealed record StudioDirectPriceOutlet(string Region, GameTradeSku Sku);
internal sealed record StudioDirectPriceReview(int Month, StudioDirectPriceOutlet[] EmptyOutlets, bool Finished);
internal sealed record StudioChannelOrder(int Model, int Generic, int Deferred, bool Port, double Rate, float Fee = 0);

internal sealed class StudioGameSeller
{
    private readonly GameManager manager;
    private readonly CompetitorAI competitors;
    internal readonly ILookup<GameGenre, CompetitorAI.StudioShelfEntry> Shelf;
    internal readonly AIStudio Owner;
    internal AIStudio.AIGameRelease Game;
    private StudioTitleSales Terms => Game.MarketSales;
    internal long Promotion => Terms.F17Promotion;
    private GameProject project;
    private readonly int releaseIndex;

    internal StudioGameSeller(GameManager manager, CompetitorAI competitors, AIStudio owner, AIStudio.AIGameRelease game,
        ILookup<GameGenre, CompetitorAI.StudioShelfEntry> shelf = null, int releaseIndex = -1)
    {
        this.releaseIndex = releaseIndex;
        Shelf = shelf;
        this.manager = manager;
        this.competitors = competitors;
        Owner = owner;
        Game = game;
    }

    internal WorldAnnualGameClassification Classification => manager.ResolveGameClassification(Owner, Game);

    internal int GenreUses()
    {
        var classification = Classification;
        if (!classification.Genre.HasValue || !classification.Theme.HasValue) return 0;
        return Owner.Releases.Count(release => MatchesClassification(release, classification));
    }

    private bool MatchesClassification(AIStudio.AIGameRelease release, WorldAnnualGameClassification classification)
    {
        var previous = manager.ResolveGameClassification(Owner, release);
        return previous.Genre == classification.Genre && previous.Theme == classification.Theme;
    }

    internal int RecentGenreUses(int month)
    {
        var classification = Classification;
        if (!classification.Genre.HasValue || !classification.Theme.HasValue) return 0;
        int count = 0;
        for (int i = 0; i < Owner.Releases.Count; i++)
        {
            // Identify the release by its list position even when the seller updates its struct copy.
            if (i == releaseIndex) continue;
            var release = Owner.Releases[i];
            if (GameDevManager.WithinSaturationWindow(release.ReleaseMonth, month) &&
                MatchesClassification(release, classification)) count++;
        }
        return count;
    }
    internal StudioAudience Audience() => new(Owner.Releases.Count, Owner.Releases.Sum(r => StudioAudience.Points((int)MathF.Round(r.Score))));

    internal GameProject Product(bool preparing = false)
    {
        string id = CompetitorAI.GetRivalWorkId(Owner, Game);
        float score = Terms.Quality;
        var p = new GameProject {
            Name = Game.Name, Genre = Game.Genre, Theme = Game.Theme, DesktopId = id, PlatformCatalogId = id,
            Platform = Terms.Target?.Platform ?? Platform.PC, OriginalReleaseMonth = Game.ReleaseMonth,
            GraphicsScore = score, GameplayScore = score, AudioScore = score, StoryScore = score,
            NetworkScore = score, StabilityScore = score, FinalScore = Terms.Review, DevelopmentCost = Terms.DevelopmentCost,
            Blueprint = Terms.Modules == 0 ? null : new DesignBlueprint { ModuleMask = Terms.Modules, Engineering = Terms.Position },
            F02RivalTarget = Terms.Target,
            BugCount = Game.Production?.B07DefectCount ?? (preparing ? Math.Max(0, (int)Math.Ceiling((70 - Game.Score) / 2)) : Terms.B07ShippedDefects),
            Market = Terms.Account, F05Certificate = Terms.F05Certificate, TradeInventoryBeforeRelease = Game.TradeBeforeRelease, MonthsOnMarket = Terms.Account?.Receipts.Count ?? 0,
            F04AdAudience = Terms.F04Launch?.Audience ?? GameAdAudience.Automatic,
            Revenue = Terms.Paid, IsReleased = Terms.Account != null, Phase = Terms.Account == null ? DevPhase.Developing : DevPhase.Released
        };
        if (manager.HasIndustryCampaign && (Terms.Target == null || !ExclusiveIn(manager.GameMonth)))
        {
            p.B02RequiresExplicitSystems = Terms.Target == null;
            var desktop = Terms.B02DesktopBuild;
            if (desktop == null && !Terms.B02RecordedBuild && Terms.Target == null && Terms.Account != null)
                desktop = manager.B02LegacyDesktopBuild(Game.ReleaseMonth);
            if (desktop != null)
                p.WizardPlan = GameManager.RivalDesktopWizardPlan(desktop);
        }
        if (Terms.F04Launch?.Localization is { } localization && localization.Scheduled <= manager.GameMonth)
            p.Commissions.Add(localization with { Received = localization.Scheduled });
        p.SetBookedUnits(Game.Sales);
        p.OnlineServices = Terms.F18Online ?? Terms.FreeToPlay;
        if (Terms.FreeToPlay) {
            p.PriceModel = PriceModel.Free;
            p.AdIntensity = (float)FixF18Rules.Rules.RivalAdIntensity;
        } else {
            p.SuggestedPrice = Terms.Account == null ? ProductPricing.GameRecommendation(p.Scale) : (float)Terms.Account.UnitValue;
        }
        return p;
    }

    internal static bool PlansFreeTitle(GameManager manager, AIStudio owner, AIStudio.AIGameRelease game) =>
        manager.EntrantCanLaunchFreeTitle(owner) && game.Score < (owner.Strategy == AIStrategy.Aggressive ? 82 : 72);

    internal void Open(bool legacySigned = false)
    {
        if (!legacySigned) manager.FixF02RecordGamePublication(Product());
        if (manager.CourtFrozen(Owner.Name)) {
            Terms.AwaitingMarketOpen = true;
            Terms.Account = new() { TradeInventory = Game.TradeBeforeRelease };
            return;
        }
        if (Game.Distribution?.Model != null && (Terms.Target == null ||
            !manager.EnsureStudioPlatformSdk(Owner, manager.CurrentModelSdkTarget(Terms.Target))))
        {
            Terms.Target = null;
            Game.Distribution = null;
        }
        // Each new title chooses its own model from its expected audience and quality.
        Terms.FreeToPlay = PlansFreeTitle(manager, Owner, Game);
        Terms.F18Online = manager.F18RivalOnlineReady(Owner) && GameManager.F18CompetitiveGenre(Game.Genre);
        Terms.Quality = Terms.Review = Game.Score;
        project = Product();
        int review = project.ReleaseReviewScore;
        double reference = GameDevManager.FairPrice(project, review);
        int adjustment = Terms.FreeToPlay ? 0 : GameDevManager.PriceReviewAdjustment(review, project.SuggestedPrice, reference);
        if (adjustment != 0) project.FinalScore = review + adjustment;
        Terms.Review = Game.Score = project.FinalScore;
        var dev = manager.GetNode<GameDevManager>("GameDevManager");
        var classification = Classification;
        int novelty = classification.Genre.HasValue && classification.Theme.HasValue
            ? GameDevManager.SalesNovelty(GenreUses(), "studio-sales/" + CompetitorAI.IndustryStudioId(Owner)) : 0;
        dev.OpenGameMarket(project, novelty, null, manager.GetNodeOrNull<MarketTrendManager>("MarketTrendManager"), reference, this,
            reviewBeforePrice: review);
        Terms.Account = project.Market;
        Terms.Lifetime = project.SalesLifetimeMonths;
        Game.Sales = project.Sales;
    }

    internal void ApplyLaunchDecision(GameProject p)
    {
        if (Owner.PriceWarReleasesLeft > 0)
        {
            p.Sales = (int)(p.Sales * (100L - CorporateActions.PriceWarCutPercent) / 100);
            Owner.PriceWarReleasesLeft--;
        }
        if (GameplayInterceptors.Listening("rival.release_demand"))
        {
            var input = Game;
            input.Sales = p.Sales;
            p.Sales = (int)GameplayInterceptors.Number("rival.release_demand", competitors.RivalHookArgs(Owner, input), () => p.Sales, 0, int.MaxValue);
        }
    }

    internal bool ExclusiveIn(int month) => Game.Distribution is { Exclusive: true } deal && (deal.Until < 0 || month <= deal.Until || manager.OriginalRequiresPortLicense(Owner, Game));

    internal StudioChannelOrder QuoteChannel(int orders, int genericOrders, int month)
    {
        if (Game.Distribution is not { Model: {} model } deal) return null;
        if (deal.F05Withdrawn) return new(0, genericOrders, 0, false, 0);
        if (Terms.F05Certificate != null) return new(orders, genericOrders, 0, false, model.Fee);
        bool licenseRequired = manager.OriginalRequiresPortLicense(Owner, Game);
        bool exclusive = ExclusiveIn(month);
        bool port = deal.Exclusive && !exclusive && deal.PortMonth < 0;
        var reach = Terms.Target == null ? null : manager.TargetReach(project, project.Market, month, Terms.Target);
        if (model.SystemId != null)
            return new(Math.Min(orders, Math.Max(0, (reach?.Reachable ?? 0) - deal.ModelCopies)), genericOrders, 0, false, model.Fee);
        long installed = reach == null ? 0 : reach.Installed - reach.Gifts;
        int modelOrders = (int)Math.Min(Math.Max(0, installed - deal.ModelCopies), exclusive ? orders : orders / 2);
        int room = int.MaxValue - project.Sales - modelOrders;
        int generic = exclusive ? 0 : (int)Math.Min(room, genericOrders / 2L + (port ? deal.Deferred : 0));
        int deferred = exclusive && !licenseRequired && deal.Until >= 0 ? (int)Math.Min((long)deal.Deferred + orders - modelOrders, room) : 0;
        return new(modelOrders, generic, deferred, port, model.Fee);
    }

    internal void BookChannel(GameSalesReceipt receipt)
    {
        if (receipt.Age == 0 && receipt.Audit?.CultureMarket is {} market)
        {
            int before = (int)Math.Clamp(Math.Round(receipt.Audit.Orders / market.Factor), 0, int.MaxValue);
            int after = (int)Math.Clamp(Math.Round(receipt.Audit.Orders), 0, int.MaxValue);
            Game.CultureMarketReceipt = new(Terms.Modules, before, after, market);
        }
        if (receipt.StudioChannel is not {} row) return;
        var deal = Game.Distribution;
        Game.Distribution = deal with { ModelCopies = deal.ModelCopies + row.Model, GenericCopies = deal.GenericCopies + row.Generic,
            FeePaid = deal.FeePaid + row.Fee, Deferred = row.Deferred, PortMonth = row.Port ? receipt.Month : deal.PortMonth };
    }

    internal void SchedulePayout(int earned, int due, float net)
    {
        var payment = new StudioGamePayment(earned, due, net);
        if (due > earned) Terms.Pending.Add(payment);
        else Pay(payment);
    }

    private void Pay(StudioGamePayment payment)
    {
        string source = FormattableString.Invariant($"{Game.WorkSerial}/{payment.Earned}");
        float developer = manager.GetNode<GameDevManager>("GameDevManager").F17SplitStudioPayout(Owner, Game, payment.Amount);
        developer = manager.B10SplitAcquiredGamePayout(Owner, Game.WorkSerial, developer);
        float publishing = payment.Amount - developer;
        if (publishing > 0)
        {
            var deductions = Terms.F17TitleDeductions ??= new();
            deductions[payment.Earned] = deductions.GetValueOrDefault(payment.Earned) + publishing;
        }
        var opening = Owner.Wallet;
        manager.ReceiveStudioRevenue(Owner, developer, StudioCashKind.Sale, source,
            enjoinable: GameManager.IsEnjoinableStudioTitle(Terms.Target),
            exact: manager.B10HasAcquiredGameFunding(Owner, Game.WorkSerial) ? GameManager.B10AcquiredPayoutExact(developer) : null);
#if DEBUG
        var credited = Owner.Wallet;
#endif
        manager.SettleOriginalProductRevenue(Owner, Game.WorkSerial, developer);
#if DEBUG
        var shared = Owner.Wallet;
#endif
        Terms.Paid += developer;
        if (project != null) project.Revenue = Terms.Paid;
        if (developer > 0 && ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem)) competitors.PostStudioGameRoyalty(Owner, Game, developer);
        // OpenGameMarket pays the launch receipt before Open returns to bind Terms.Account.
        Terms.Account ??= project?.Market;
        Terms.Account?.RecordGroupNet(manager.GameMonth, Owner.Wallet.ChangeFrom(opening));
#if DEBUG
        manager.GetNode<GameDevManager>("GameDevManager").EcoObservePayout(manager.GameMonth, Owner, Game, payment.Earned, opening, credited, shared);
#endif
    }

    internal void CollectDue(int month)
    {
        for (int i = 0; i < Terms.Pending.Count;)
        {
            var payment = Terms.Pending[i];
            if (payment.Due > month) { i++; continue; }
            Pay(payment);
            Terms.Pending.RemoveAt(i);
        }
    }

    internal bool B07EnsureSellingEngine(int month)
    {
        var deal = Terms.ExternalEngine ?? Game.ExternalEngine;
        if (!manager.B07RenewEngine(ref deal, month, 1, Game.Name, Owner, out _)) return false;
        Terms.ExternalEngine = Game.ExternalEngine = deal;
        return true;
    }

    internal void Advance(int month)
    {
        CollectDue(month);
        if (manager.CourtFrozen(Owner.Name)) return;
        if (Terms.AwaitingMarketOpen) {
            if (!B07EnsureSellingEngine(month)) return;
            Terms.AwaitingMarketOpen = false;
            var stock = Terms.Account.TradeInventory;
            Terms.Account = null;
            var queued = Game;
            queued.TradeBeforeRelease = stock;
            Game = queued; // Open prices a new title from its original release terms.
            Open(legacySigned: true);
            return;
        }
        if (Terms.Account.LastMonth >= month) return;
        ReviewF05Platform(month);
        project = Product();
        bool port = Game.Distribution is { Deferred: > 0, Until: >= 0, PortMonth: < 0 } d && month > d.Until && !manager.OriginalRequiresPortLicense(Owner, Game);
        if (project.MonthsOnMarket >= project.SalesLifetimeMonths && !port)
        {
            manager.SettleGameDealerBalances(project, Terms.Account.TradeInventory, 0, this);
            return;
        }
        manager.GetNode<GameDevManager>("GameDevManager").BookSalesMonth(project, this);
        Game.Sales = project.Sales;
        if (manager.HasIndustryCampaign && Terms.Account.LastMonth == month)
            PlanNextPrice(month);
    }

    private void ReviewF05Platform(int month)
    {
        if (!manager.HasIndustryCampaign || Game.Distribution is not { Model: { } model, F05Withdrawn: false } deal ||
            Game.Distribution.Exclusive && (ExclusiveIn(month) || deal.Deferred > 0) ||
            model.ProductId == 0 && model.Maker == Owner.Name) return;
        var rules = GameManager.PlatformEcologyRules;
        if (month - Game.ReleaseMonth < rules.ExitReviewMonths || (month - Game.ReleaseMonth) % rules.ExitReviewMonths != 0) return;
        var receipts = Terms.Account.Receipts.Where(r => r.Month >= month - rules.ExitReviewMonths && r.Month < month && r.StudioChannel != null).ToArray();
        double contribution = receipts.Sum(r => r.Units == 0 ? 0 :
            Math.Max(0, (r.Net + r.StudioChannel.Fee) * r.StudioChannel.Model / r.Units - r.StudioChannel.Fee));
        if (!F05PlatformEconomics.CanExit(month, Game.ReleaseMonth, deal.Exclusive, deal.Until, deal.F05SupportThrough,
            receipts.Length, contribution, rules)) return;
        Game.Distribution = deal with { F05Withdrawn = true };
        Terms.Target = null;
        Terms.F05Certificate = null;
    }

    private void PlanNextPrice(int month)
    {
        int nextAge = project.MonthsOnMarket;
        if (nextAge >= project.SalesLifetimeMonths) return;
        var account = Terms.Account;
        var terms = GameReleasePricing.Status(project, month).NextSettlement;
        var difficulty = FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty);
        var change = terms.Model == PriceModel.Free ? PlanFreePrice(nextAge, terms, difficulty) : PlanPaidPrice(nextAge, terms, account, difficulty);
        if (change == null) return;
        var quote = GameReleasePricing.Preview(project, change, month);
        if (GameReleasePricing.Apply(project, quote, month) && change.Action == GameReleasePriceAction.SetPrice)
            Terms.DirectPriceReview = new(month, [], true);
    }

    private GameReleasePriceChange PlanPaidPrice(int nextAge, GameReleasePriceTerms terms, GameSalesAccount account, FixF23Difficulty difficulty)
    {
        // The anniversary promotion lasts two monthly closes. It does not alter the list price.
        if (difficulty.PromotionAge == 0) return null;
        if (nextAge == difficulty.PromotionAge && terms.DiscountMonthsRemaining == 0)
            return GameReleasePriceChange.SetDiscount(difficulty.Discount * (Owner.Strategy == AIStrategy.Aggressive ? 1.5 : 1), 2);
        var launch = account.Receipts[0];
        var last = account.Receipts[^1];
        // A mature title with little remaining sell-through can trade its retail tail for reach.
        if (launch.Units > 0 && difficulty.FreeAge > 0 && nextAge >= difficulty.FreeAge && manager.EraFreeToPlay && last.Units * 10L <= launch.Units)
            return GameReleasePriceChange.MakeFree(.35);
        return ReviewDirectPrice(nextAge, terms, account, difficulty, last);
    }

    private GameReleasePriceChange ReviewDirectPrice(int age, GameReleasePriceTerms terms, GameSalesAccount account,
        FixF23Difficulty difficulty, GameSalesReceipt last)
    {
        int reviewAge = difficulty.PriceReviewAge;
        if (reviewAge <= 0 || age < reviewAge - 1 || Terms.DirectPriceReview?.Finished == true ||
            terms.DiscountMonthsRemaining > 0 || !Owner.IsOperating || Owner.HistoricalSalesBeneficiary || manager.ControlsCorporateStudio(Owner) ||
            Game.Distribution != null || Terms.Target != null || Terms.F05Certificate != null ||
            Game.ExternalEngine != null || Game.RoyaltyRate > 0 ||
            manager.IsOriginalContractWork(Owner, Game) || manager.B10HasAcquiredGameFunding(Owner, Game.WorkSerial) ||
            manager.GetNode<GameDevManager>("GameDevManager").F17PortfolioTitle(Owner.Name, Game.WorkSerial)?.Funding != null ||
            account.TradeInventory == null || last.Pricing?.Model != PriceModel.BuyToPlay ||
            last.Pricing.DiscountFraction > 0 || last.Trade == null) return null;

        string owner = manager.GameRegionRivalOwner(Owner.Name);
        if (manager.MarketLifecycle.Channels.Accounts.Any(row => row.OwnerId == owner && row.Kind == MarketChannelKind.Game &&
            row.Enabled && row.EnteredMonth.HasValue) || account.TradeInventory.Dealers.Any(stock => stock.Units > 0)) return null;
        // A saved list-price change already consumed the regular review, including on older saves.
        if (account.PricePlans?.Any(plan => plan.Model == PriceModel.BuyToPlay && plan.ListPrice != account.UnitValue) == true) return null;

        var lastLines = DirectPaidLines(last).ToArray();
        if (lastLines.Length == 0)
        {
            if (last.Audit?.Orders != 0 || last.Trade.Lines.Any(line => line.Paid > 0 || line.Stockout > 0 ||
                line.Used > 0 || line.ConsumerPaymentShortfall > 0 || line.Refunds > 0 || line.Pirated > 0)) return null;
            var outlets = ReadDirectPriceOutlets(account.TradeInventory, owner, last.Month).Distinct().ToArray();
            if (outlets.Length == 0) return null;
            bool repeated = age >= reviewAge && Terms.DirectPriceReview is { } previous && previous.Month == last.Month - 1 &&
                previous.EmptyOutlets.Intersect(outlets).Any();
            Terms.DirectPriceReview = new(last.Month, outlets, repeated);
            return null;
        }
        if (age < reviewAge) return null;

        double benchmark = account.BaseReferencePrice > 0 ? account.BaseReferencePrice : terms.ListPrice;
        double revised = Math.Max(GameReleasePricing.MinPaidPrice,
            Math.Round(Math.Min(benchmark, terms.ListPrice * .85), 2, MidpointRounding.AwayFromZero));
        var currentOutlets = ReadDirectPriceOutlets(account.TradeInventory, owner, last.Month).ToHashSet();
        foreach (var group in lastLines.GroupBy(line => new StudioDirectPriceOutlet(line.Region, line.Sku)))
        {
            if (!currentOutlets.Contains(group.Key) || revised >= terms.ListPrice || LastSupplyWasLimited(last)) continue;
            int Paid(GameSalesReceipt receipt) => DirectPaidLines(receipt)
                .Where(line => line.Region == group.Key.Region && line.Sku == group.Key.Sku).Sum(line => line.Paid);
            bool LastSupplyWasLimited(GameSalesReceipt receipt) => receipt.Trade.Lines.Any(line =>
                line.Region == group.Key.Region && line.Sku == group.Key.Sku && (line.Stockout > 0 || line.ConsumerPaymentShortfall > 0));
            var first = account.Receipts.FirstOrDefault(receipt => Paid(receipt) > 0);
            if (first == null || first.Month == last.Month || LastSupplyWasLimited(first) ||
                Paid(last) > Paid(first) * difficulty.SalesLossRatio) continue;
            if (GlobalSettings.AiDecisionDifficulty == GlobalSettings.Difficulty.Relaxed &&
                !account.Receipts.TakeLast(3).Zip(account.Receipts.TakeLast(4),
                    (newer, older) => Paid(newer) < Paid(older)).All(declined => declined)) continue;
            if (!DirectPriceCoversCost(account, group, revised, last.Month)) continue;
            return GameReleasePriceChange.SetPrice(revised);
        }
        return null;
    }

    private static IEnumerable<GameTradeLine> DirectPaidLines(GameSalesReceipt receipt) =>
        receipt.Pricing is { Model: PriceModel.BuyToPlay, DiscountFraction: 0 } && receipt.StudioChannel == null && receipt.Trade != null
            ? receipt.Trade.Lines.Where(line => line.Route is GameTradeRoute.DirectPhysical or GameTradeRoute.DirectDigital &&
                line.Paid > 0 && line.Price > 0 && line.Net > 0 && line.Preorders == 0 && line.ImportSource == null &&
                line.B01RegionalContractSigned == null && !line.Sku.Model)
            : [];

    private IEnumerable<StudioDirectPriceOutlet> ReadDirectPriceOutlets(GameTradeInventory inventory, string owner, int month)
    {
        string home = manager.StudioOfficeRegion(Owner) ?? manager.HomeRegion;
        foreach (var form in manager.B02GameRoutes(project).Select(route => route.Form).Distinct())
        {
            var distribution = manager.B02TradeInventory(project, inventory, form);
            foreach (var cohort in manager.GameDeviceCohorts(home, form, month))
            {
                if (cohort.Units <= 0 || !manager.GameRunsInCohort(project, null, form, cohort, month)) continue;
                var target = manager.GameOrderTarget(project, null, form, cohort.Hardware ?? cohort.System);
                if (target != null || manager.B02GameCohortReach(project, owner, home, form, month, null) <= 0) continue;
                var sku = manager.TradeSkuFor(inventory, form, null, month);
                double physical = manager.B02RegionalPhysicalShare(project, distribution, owner, home, form, null,
                    sku.Medium, PriceModel.BuyToPlay, month);
                if (physical > 0 && distribution.Mix != GameTradeMix.DigitalOnly && inventory.OnHand(sku) > 0 &&
                    manager.B02GameRouteApproved(project, owner, home, form, month, null, sku.Medium) &&
                    manager.B01GameRetailChannel(home, Owner.Name).Owner == null)
                    yield return new(home, sku);
                if (physical < 1 && distribution.Mix != GameTradeMix.PhysicalOnly &&
                    manager.CanGameTradeDigital(form, null, sku.Medium, month) &&
                    manager.B02GameRouteApproved(project, owner, home, form, month, null, IndustryMedium.Digital) &&
                    manager.InternetProductReach(home, month, InternetUse.Download).PaidDeviceShare > 0 &&
                    manager.GameDigitalChannels(project, Owner, form, null, Owner.Name, month).Sum(store => store.Share) < 1)
                    yield return new(home, sku with { Medium = IndustryMedium.Digital });
            }
        }
    }

    private bool DirectPriceCoversCost(GameSalesAccount account, IGrouping<StudioDirectPriceOutlet, GameTradeLine> lines,
        double proposed, int month)
    {
        var (region, sku) = lines.Key;
        var rules = GameTradeRules.Settings;
        double media = 0;
        if (sku.Medium != IndustryMedium.Digital)
        {
            var batch = manager.QuoteGameMediaBatch(project, account.TradeInventory, sku, null, this, rules.Media[sku.Medium].Minimum, month);
            if (batch == null) return false;
            media = (batch.Manufacturing + batch.License) / batch.Units;
        }
        double ticket = RegionalMarket.RegionalPrice(proposed, account.RegionPriceTiers.GetValueOrDefault(region, RegionalPriceTier.Parity));
        return lines.All(line => GameTradeMath.Settle(sku, region, line.Route, null, line.PlatformOwner,
            line.ChannelRate, line.PlatformRate, 1, 0, 0, 0, 0, ticket, project.GarageStudioRevenueShare,
            rules.DirectDeliveryRate, rules.DirectDeliveryPerCopy, retailTax: manager.F21RetailTax(region, month, ticket)).Net > media);
    }

    private static GameReleasePriceChange PlanFreePrice(int nextAge, GameReleasePriceTerms terms, FixF23Difficulty difficulty)
    {
        // Revisit monetization once after observing the free audience.
        if (difficulty.FreeAge > 0 && (nextAge == difficulty.PromotionAge / 2 && terms.MonetizationIntensity == 0 ||
            nextAge == difficulty.FreeAge + 4 && terms.MonetizationIntensity == .35))
            return GameReleasePriceChange.SetMonetization(.5);
        return null;
    }
}

public partial class CompetitorAI
{
    private void AdvanceStudioSales(int month, ILookup<GameGenre, StudioShelfEntry> shelf)
    {
        foreach (var studio in Studios)
        {
            foreach (var (serial, title) in studio.DelistedSales.ToArray())
            {
                var terms = title.Sales;
                if (terms.Pending.Count > 0 || terms.Account.TradeInventory?.DealerBalances.Count > 0)
                {
                    var delisted = new AIStudio.AIGameRelease { WorkSerial = serial, Name = title.Name, MarketSales = terms,
                        EngineSlot = terms.EngineSlot, RoyaltyRate = terms.RoyaltyRate, ExternalEngine = terms.ExternalEngine };
                    var seller = new StudioGameSeller(_gm, this, studio, delisted);
                    seller.CollectDue(month);
                    if (studio.IsOperating) _gm.SettleGameDealerBalances(seller.Product(), terms.Account.TradeInventory, 0, seller);
                }
                int last = Math.Max(terms.Account.LastMonth, terms.Account.RegionalReceipts.LastOrDefault()?.Month ?? -1);
                if (terms.Pending.Count == 0 && terms.Account.TradeInventory?.DealerBalances.Count is not > 0 && month - last >= 12)
                    studio.DelistedSales.Remove(serial);
            }
            for (int i = 0; i < studio.Releases.Count; i++)
            {
                var game = studio.Releases[i];
                if (game.MarketSales == null || _gm.StudioTitleSalesFinished(studio, game)) continue;
                var seller = new StudioGameSeller(_gm, this, studio, game, shelf, releaseIndex: i);
                if (studio.IsOperating) seller.Advance(month);
                else seller.CollectDue(month);
                studio.Releases[i] = seller.Game;
            }
        }
    }
}
