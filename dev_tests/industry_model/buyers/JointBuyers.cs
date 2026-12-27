#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public partial class GameManager
{
    internal int? ConsumerPhysicalPublishedMonth => Industry.Economy?.Published?.Next.Closed;

    internal WorldEconomy.Voucher[] ConsumerPhysicalPending(string work) =>
        Industry.Economy.Pending.Where(v => v.Id.Document == work && v.Entry is WorldEconomy.Sale).ToArray();

    internal FixF02ReviewReceipt[] CheckoutReviewReceipts(string owner, string work) =>
        F02.Reviews.Values.Where(receipt => receipt.Quote.Owner == owner && receipt.Quote.Build == work)
            .OrderBy(receipt => receipt.Quote.Route, StringComparer.Ordinal).ToArray();
}

public partial class JointCareer
{
    private async Task Probebuyers()
    {
        ConsumerSettlementLedgerProbe.CheckLedger();
        ConsumerSettlementLedgerProbe.CheckSavedFrame();
        Log("consumer-saved-frame", new { passes = true });
        await Open("buyers-opening");
        for (int m = 1; m <= 11; m++) await Step(m);
        const int targetMonth = 12;
        const int abundant = 20_000_000;
        string before = State();
        string slot = Checkpoint("buyers-opening");
        var baseline = await BuyerBranch("buyers-full", slot, before, abundant, false, false);
        var costly = await BuyerBranch("buyers-price", slot, before, abundant, true, false);
        var scarce = await BuyerBranch("buyers-stockout", slot, before, 130, false, false);
        var retry = await BuyerBranch("buyers-rollback", slot, before, abundant, false, true);
        Check(baseline.CloseHash == retry.CloseHash && baseline.NextHash == retry.NextHash && baseline.Witness == retry.Witness,
            "failed closing/retry does not replay the same sales and subsequent month");
        Check(baseline.LowWalkUp.All(value => value > 0), "affordable title should record positive walk-up acquisitions in all bands");
        Check(costly.RivalWalkUp[0] == 0 && costly.RivalWalkUp[1] > 0 && costly.RivalWalkUp[2] > 0,
            "higher comparable price crosses only the low-income budget");
        Check(costly.LowWalkUp.Sum() > baseline.LowWalkUp.Sum() && costly.RivalWalkUp.Sum() < baseline.RivalWalkUp.Sum(),
            "higher competitor price diverts actual acquisitions toward the unchanged title");
        Check(scarce.PreorderPaid <= baseline.PreorderPaid && scarce.LowWalkUp.Sum() < baseline.LowWalkUp.Sum() &&
            scarce.Waiting > baseline.Waiting && scarce.Returning > baseline.Returning, "genuine stockout increases deferred buying");
        Log("buyers-comparison", new { targetMonth, baseline, costly, scarce, retry });
    }

    private async Task ProbeConsumerPhysical()
    {
        await Open("physical-opening", careerYear: 2020);
        for (int m = 1; m <= 11; m++) await Step(m);
        string openingHash = State(), opening = Checkpoint("physical-opening");
        await RunPhysical(false);
        var control = await RunPhysical(true);
        Check(await RunPhysical(true, observe: true) == control, "observation changed world, wallet or published original");
        Log("consumer-physical-observer-neutral", new { control.M12, control.M13 });
        foreach (string mode in new[] { "partial", "full", "fault", "fault-retained", "empty" }) await RunPhysical(false, mode);

        async Task<(string M12, string M13, string Evidence)> RunPhysical(bool late, string mode = null, bool observe = false)
        {
            const int business = 12;
            int initialStock = mode == "empty" ? 0 : 8;
            string branch = mode != null ? "physical-pressure-" + mode : observe ? "physical-observed" : late ? "physical-cross-period" : "physical-same-period";
            await Open(branch, opening, 11);
            State(openingHash);
            var ai = game.GetNode<CompetitorAI>("CompetitorAI");
            var pick = (from candidateStudio in ai.OperatingStudios.OrderBy(s => s.Name, StringComparer.Ordinal)
                        let area = game.StudioOfficeRegion(candidateStudio)
                        let owner = game.GameRegionRivalOwner(candidateStudio.Name)
                        where area != null && !game.CourtFrozen(candidateStudio.Name) &&
                            game.ReadConsumerSellerControl(candidateStudio) is { } control && control.ControlChain[^1] != 0 &&
                            game.GameRegionAccess(owner, area, 11) && game.B01GameRetailChannel(area, candidateStudio.Name).Owner == null
                        from cohort in game.GameDeviceCohorts(area, Platform.PC, 11)
                        where !string.IsNullOrEmpty(cohort.System) && cohort.Units > 0
                        orderby cohort.Units descending
                        select (studio: candidateStudio, area, owner, cohort)).FirstOrDefault();
            Check(pick.studio != null, "no live independent same-merchant physical channel");
            var studio = pick.studio;
            string actor = IndustryReplay.StudioKey(studio.Name);
            double price = ProductPricing.Round(12 * game.RegionalNominalPurchasingPower(pick.area));
            var inventory = new GameTradeInventory { Mix = GameTradeMix.PhysicalOnly, AutoReorder = false, GenericPcMedium = IndustryMedium.Disk };
            var sku = game.TradeSkuFor(inventory, Platform.PC, null, business);
            if (initialStock != 0) inventory.MoveStock(sku, initialStock);
            var account = new GameSalesAccount { Demand = 1_000_000_000, DiscoveryDemand = 1_000_000_000,
                UnitValue = price, BaseReferencePrice = 40, ReferencePrice = 40, LastMonth = 11, TradeInventory = inventory };
            var terms = new StudioTitleSales { Account = account, B02DesktopBuild = new(pick.cohort.System, pick.cohort.Major),
                B02RecordedBuild = true, Quality = 85, Review = 85, Lifetime = 1 };
            var release = new AIStudio.AIGameRelease { WorkSerial = ++studio.LastWorkSerial, Name = "Evidence: physical RPG",
                Genre = GameGenre.RPG, Theme = GameTheme.Fantasy, Score = 85, ReleaseMonth = business, MarketSales = terms };
            var draft = new StudioGameSeller(game, ai, studio, release).Product();
            string work = draft.DesktopId;
            string prepare = game.FixF02PrepareGame(draft, studio);
            Log("consumer-physical-prepare", new { late, actor, work, pick.area, sku, prepare });
            int accounting = late ? business + 1 : business;
            GameTradeLine line = null;
            int endingStock = -1;
            var stages = new List<CheckoutStage>();
            var openings = new Dictionary<ConsumerPoolKey, ConsumerOpeningFunding>();
            var postings = new List<GameManager.ConsumerPostingObservation>();
            if (observe)
            {
                game.ConsumerOpeningObserved = (key, funding) => openings.Add(key, funding);
                game.ConsumerPostingObserved = posting => postings.Add(posting);
            }
            long requested = -1;
            bool injectAfterFirstHold = mode is "fault" or "fault-retained", partial = mode == "partial", checkedFault = false;
            var faultBaseline = (Stock: -1, Receipts: -1, LastMonth: -1);
            bool TargetPurchase(ConsumerPurchaseKey purchase) => purchase.Work == work && purchase.BusinessMonth == business;
            WorldEconomy.Voucher[] PublishedForWork(int close) => game.ConsumerCheckoutPublishedProbe(close).Where(v =>
                v.Id.Document == work && v.Entry is WorldEconomy.Sale { Product: WorldEconomy.Product.Games }).ToArray();
            string TargetWallet(ConsumerSettlementSnapshot snapshot) => JsonSerializer.Serialize(new
            {
                authorizations = snapshot.Authorizations.Where(a => TargetPurchase(a.Purchase)).ToArray(),
                captures = snapshot.Captures.Where(c => TargetPurchase(c.Purchase)).ToArray(),
                events = snapshot.Pools.SelectMany(p => p.Events).Where(e => TargetPurchase(e.Purchase)).ToArray()
            });
            game.ConsumerCheckoutProbe = (phase, m, close, finance, who, document) =>
            {
                if (who == actor && document == work) stages.Add(new(phase, m, close, finance, who, document));
            };
            void Book(MonthClosePhase phase)
            {
                // Taxes finishes the real capital statement while Kernel.InFlight still equals 12.
                if (phase != (late ? MonthClosePhase.Taxes : MonthClosePhase.MarketOrderFulfillment) || game.GameMonth != business) return;
                Check(game.Kernel.InFlight == business && game.ConsumerVoucherAccountingMonth == accounting, "physical branch did not reach requested accounting window");
                Check(game.B01GameRetailChannel(pick.area, studio.Name).Owner == null, "physical branch became retail");
                int index = studio.Releases.Count;
                var seller = new StudioGameSeller(game, ai, studio, release, releaseIndex: index);
                var project = seller.Product();
                Check(game.FixF02PrepareGame(project, studio) == null, "physical approval is pending or rejected");
                game.FixF02RecordGamePublication(project);
                var target = game.GameOrderTarget(project, project.PlatformTarget, Platform.PC, pick.cohort.Hardware ?? pick.cohort.System);
                Check(game.GameRegionAccess(pick.owner, pick.area, business) && game.B02GameRouteApproved(project, pick.owner, pick.area, Platform.PC, business, target, sku.Medium),
                    "physical route unavailable");
                studio.Releases.Add(release);
                game.ObserveStudioRelease(studio, release);
                if (mode != null)
                {
                    var dev = game.GetNode<GameDevManager>("GameDevManager");
                    var first = dev.QuoteSalesMonth(project, account, project.MonthsOnMarket, business, seller: seller);
                    GameTradeLine Target(IEnumerable<GameTradeLine> lines) => lines.Single(row =>
                        row.Region == pick.area && row.Route == GameTradeRoute.DirectPhysical && row.Sku == sku &&
                        row.ChannelOwner == null && row.ImportSource == null && row.Preorders == 0);
                    var offered = Target(first.Trade.Lines);
                    long Orders(GameTradeLine row) => (long)row.Paid + row.Refunds + row.Stockout + row.ConsumerPaymentShortfall;
                    if (mode == "empty")
                    {
                        requested = Orders(offered);
                        Check(requested > 0 && offered.Stockout == requested && offered.ConsumerPaymentShortfall == 0 &&
                            offered.Paid == 0 && offered.Refunds == 0 && offered.ConsumerAuthorizations == null &&
                            game.GameConsumers.Settlement.AffordableUnits(new(business, pick.area, 0), checked((long)((decimal)offered.Price * 100))) > 0,
                            "empty-stock control did not have an available wallet");
                        seller.Advance(business);
                        line = Target(account.Receipts.Single(receipt => receipt.Month == business).Trade.Lines);
                        Check(line.Price == offered.Price && line.Stockout == requested && line.Paid == 0 &&
                            line.ConsumerPaymentShortfall == 0 && account.TradeInventory.OnHand(sku) == 0, "empty stock attributed to payment");
                        studio.Releases[index] = seller.Game;
                        return;
                    }
                    Check(offered.Paid == initialStock && offered.Stockout > 0 && offered.Refunds == 0 &&
                        offered.ConsumerPaymentShortfall == 0 && account.TradeInventory.OnHand(sku) == initialStock,
                        "baseline quote not stock-bound or changed real stock");
                    requested = Orders(offered);
                    var frame = game.GameConsumers;
                    var award = frame.Regions[pick.area].Awards[work];
                    Check(offered.ConsumerSource is { OpeningProven: true } && ReferenceEquals(award, offered.ConsumerSource.Award),
                        "baseline quote missing live opening allocation");
                    var wallet = frame.Settlement;
                    decimal priceCents = (decimal)offered.Price * 100;
                    Check(priceCents > 0 && priceCents == decimal.Truncate(priceCents), "non-cent fixture ticket");
                    long ticket = checked((long)priceCents);
                    int liveLegalId = game.ReadConsumerSellerControl(studio).SellerLegalId;
                    var held = new List<ConsumerPurchaseKey>();
                    var beforePressure = wallet.Snapshot();
                    var stockBefore = account.TradeInventory.OnHand(sku);
                    var receiptsBefore = account.Receipts.ToArray();
                    int lastBefore = account.LastMonth;
                    int publishedMonth = game.ConsumerPhysicalPublishedMonth ?? -1;
                    var publishedBefore = PublishedForWork(publishedMonth);
                    var pendingBefore = game.ConsumerPhysicalPending(work);
                    var beforeCapacity = beforePressure.Pools.ToDictionary(p => p.Pool, p => wallet.AffordableUnits(p.Pool, ticket));
                    var beforeOneCent = beforePressure.Pools.ToDictionary(p => p.Pool, p => wallet.AffordableUnits(p.Pool, 1));
                    var injected = new InvalidOperationException("physical refusal later band fixture");
                    bool hit = false;
                    try
                    {
                        try
                        {
                            for (int band = 0; band < ConsumerChoice.IncomeBands; band++)
                            {
                                if (injectAfterFirstHold && held.Count > 0) throw injected;
                                var pool = new ConsumerPoolKey(business, pick.area, band);
                                long before = wallet.AffordableUnits(pool, ticket);
                                long keep = partial && band == 0 ? 3 : 0;
                                Check(award.OpeningAwardUnits(band) >= keep && before >= keep, "refusal fixture offer missing");
                                long reserve = before - keep;
                                if (reserve > 0)
                                {
                                    var key = new ConsumerPurchaseKey(business, liveLegalId, work + "/fixture-reservation", pick.area,
                                        "directPhysical", band.ToString(System.Globalization.CultureInfo.InvariantCulture));
                                    Check(wallet.TryAuthorize(key, pool, reserve, ticket), "fixture authorization failed");
                                    held.Add(key);
                                }
                                Check(wallet.AffordableUnits(pool, ticket) == keep, "fixture did not reach refusal capacity");
                            }
                            seller.Advance(business);
                        }
                        finally { foreach (var key in held) wallet.Release(key); }
                    }
                    catch (InvalidOperationException ex) when (injectAfterFirstHold && ReferenceEquals(ex, injected))
                    {
                        hit = true;
                    }
                    Check(!injectAfterFirstHold || hit && held.Count > 0, "later band fixture did not fire after a hold");
                    var afterPressure = wallet.Snapshot();
                    var beforePools = beforePressure.Pools.ToDictionary(p => p.Pool);
                    var afterPools = afterPressure.Pools.ToDictionary(p => p.Pool);
                    Check(beforePools.Keys.ToHashSet().SetEquals(afterPools.Keys), "pressure changed pool membership");
                    foreach (var (pool, before) in beforePools)
                    {
                        var after = afterPools[pool];
                        var added = afterPressure.Captures.Where(c => c.Pool == pool &&
                            !beforePressure.Captures.Any(prior => prior.Purchase == c.Purchase)).ToArray();
                        Check(added.All(c => !injectAfterFirstHold && c.Purchase.Work == work), "unexpected pressure debit");
                        var pre = Opportunities(beforePressure, before);
                        var post = Opportunities(afterPressure, after);
                        Check(after.HeldCents == before.HeldCents && pre.Held == post.Held &&
                            after.AvailableCents == before.AvailableCents - added.Sum(c => c.Delivery.GrossCents - c.Delivery.ImmediateRefundCents) &&
                            post.Remaining == pre.Remaining - added.Sum(c => c.Delivery.DeliveredUnits), "pressure pool release mismatch");
                        long capacity = wallet.AffordableUnits(pool, ticket);
                        long expectedCapacity = added.Length == 0 ? beforeCapacity[pool] :
                            Math.Min(after.AvailableCents / ticket, post.Remaining);
                        Check(capacity == expectedCapacity, "released pool runtime affordability mismatch");
                    }
                    if (injectAfterFirstHold || !partial)
                    {
                        var opportunityBound = beforePressure.Authorizations.Select(a => a.Purchase).ToHashSet();
                        var sensitive = afterPressure.Authorizations.Where(a => held.Contains(a.Purchase) && !opportunityBound.Contains(a.Purchase))
                            .Select(a => a.Pool).Distinct().Where(pool => beforeOneCent[pool] > 0 &&
                                beforeOneCent[pool] == Opportunities(beforePressure, beforePools[pool]).Remaining).ToArray();
                        Check(sensitive.Length > 0 && sensitive.All(pool => wallet.AffordableUnits(pool, 1) == beforeOneCent[pool]),
                            "no sensitive opportunity control or runtime opportunity not restored");
                    }
                    foreach (var key in held)
                        Check(afterPressure.Pools.SelectMany(p => p.Events).Where(e => e.Purchase == key)
                            .Select(e => e.Kind).SequenceEqual(new[] { "authorize", "release" }), "pressure hold not released exactly once");
                    if (injectAfterFirstHold)
                    {
                        int stock = account.TradeInventory.OnHand(sku);
                        var pending = game.ConsumerPhysicalPending(work);
                        var published = PublishedForWork(publishedMonth);
                        string targetBefore = TargetWallet(beforePressure), targetAfter = TargetWallet(afterPressure);
                        Log("consumer-physical-fault-immediate", new { mode, checkedFault = hit, held = held.Count,
                            stockBefore, stock, lastBefore, lastAfter = account.LastMonth,
                            receiptsBefore = receiptsBefore.Select(receipt => receipt.Month).ToArray(),
                            receiptsAfter = account.Receipts.Select(receipt => receipt.Month).ToArray(),
                            publishedMonth, pendingBefore, pending, publishedBefore, published, targetBefore, targetAfter });
                        Check(hit, "pressure fault was not caught");
                        Check(stock == stockBefore && stockBefore == initialStock, "pressure fault moved stock before rival settlement");
                        Check(account.LastMonth == lastBefore && account.Receipts.SequenceEqual(receiptsBefore), "pressure fault changed sales receipts before rival settlement");
                        Check(pendingBefore.Length == 0 && pending.SequenceEqual(pendingBefore), "pressure fault added a pending sale before rival settlement");
                        Check(publishedMonth == business - 1 && game.ConsumerPhysicalPublishedMonth == publishedMonth &&
                            publishedBefore.Length == 0 && published.SequenceEqual(publishedBefore), "pressure fault changed prior publication");
                        Check(targetBefore == targetAfter && !beforePressure.Authorizations.Any(a => TargetPurchase(a.Purchase)),
                            "pressure fault touched target wallet before rival settlement");
                        faultBaseline = (stock, account.Receipts.Count, account.LastMonth);
                        checkedFault = true;
                        if (mode == "fault")
                        {
                            Check(index < studio.Releases.Count && studio.Releases[index].WorkSerial == release.WorkSerial,
                                "fault fixture release slot changed");
                            studio.Releases.RemoveAt(index);
                        }
                        return;
                    }

                    static (long Held, long Remaining) Opportunities(ConsumerSettlementSnapshot snapshot, ConsumerPoolEvidence pool)
                    {
                        var intents = snapshot.Authorizations.ToDictionary(a => a.Purchase);
                        var capturedByPurchase = snapshot.Captures.ToDictionary(c => c.Purchase);
                        long heldUnits = 0, delivered = 0;
                        foreach (var ev in pool.Events)
                        {
                            long units = intents[ev.Purchase].Units;
                            if (ev.Kind == "authorize") heldUnits += units;
                            else if (ev.Kind == "release") heldUnits -= units;
                            else if (ev.Kind == "capture") { heldUnits -= units; delivered += capturedByPurchase[ev.Purchase].Delivery.DeliveredUnits; }
                            else throw new InvalidOperationException("unknown pressure event");
                        }
                        return (heldUnits, checked((long)decimal.Floor(pool.Funding.OpeningOpportunitiesByTaste.Sum())) - heldUnits - delivered);
                    }
                    line = Target(account.Receipts.Single(r => r.Month == business).Trade.Lines);
                    Check(line.Price == offered.Price && Orders(line) == requested && line.Stockout == offered.Stockout &&
                        line.ConsumerSource is { OpeningProven: true } && ReferenceEquals(line.ConsumerSource.Award, award) &&
                        line.Paid == (partial ? 3 : 0) && line.Refunds == 0 &&
                        line.ConsumerPaymentShortfall == initialStock - line.Paid &&
                        account.TradeInventory.OnHand(sku) == initialStock - line.Paid, "refusal changed demand, stockout or provenance");
                    studio.Releases[index] = seller.Game;
                    return;
                }
                var hooks = GameplayInterceptors.Active;
                long hook = hooks.Register("game.refund_rate", "after", Callable.From((string _, Godot.Collections.Dictionary args, Variant value) =>
                    args["id"].AsString() == work && args["month"].AsInt32() == business ? (Variant).25 : value));
                Check(hook != 0, "physical refund policy was not registered");
                try { seller.Advance(business); }
                finally { hooks.Remove(hook); }
                studio.Releases[index] = seller.Game;
                var lines = account.Receipts.Single(r => r.Month == business).Trade.Lines;
                line = lines.Single(row => row.Region == pick.area && row.Route == GameTradeRoute.DirectPhysical && row.Paid > 0);
                endingStock = account.TradeInventory.OnHand(sku);
                Check(line.Sku == sku && line.ChannelOwner == null && line.Refunds > 0 && line.Stockout > 0 &&
                    line.Paid + line.Refunds == initialStock && initialStock - endingStock == line.Paid &&
                    line.ConsumerAuthorizations is { Length: >= 2 }, "physical stock, refund or same-row allocation mismatch");
                Check(lines.Where(row => !ReferenceEquals(row, line)).All(row => row.Sku != sku || row.Paid == 0), "fixture stock moved on another row");
                Log("consumer-physical-sale", new { late, actor, work, pick.area, initialStock, endingStock,
                    line.Price, line.Paid, line.Pirated, line.Stockout, line.ConsumerPaymentShortfall, line.Refunds, line.RetailTax, line.Net, stages });
            }
            game.StudioMonthPhaseCompleted += Book;
            string closed;
            try { closed = await Step(business); }
            finally
            {
                game.StudioMonthPhaseCompleted -= Book;
                game.ConsumerCheckoutProbe = null;
                game.ConsumerOpeningObserved = null;
                game.ConsumerPostingObserved = null;
            }
            if (mode != null)
            {
                Check(game.ConsumerPhysicalPublishedMonth == business, "pressure publication missing or wrong month");
                var snapshot = game.GameConsumers.Settlement.Snapshot();
                var capturesForWork = Captures();
                var sales = PublishedForWork(business);
                if (injectAfterFirstHold)
                {
                    int stock = account.TradeInventory.OnHand(sku);
                    var receipts = account.Receipts.Where(r => r.Month == business).ToArray();
                    var pending = game.ConsumerPhysicalPending(work);
                    Log("consumer-physical-fault-close", new { mode, checkedFault, faultBaseline, stock, lastMonth = account.LastMonth,
                        receiptCount = account.Receipts.Count, sales, pending, capturesForWork, wallet = TargetWallet(snapshot) });
                    Check(checkedFault, "pressure fault did not complete immediate checks");
                    Check(pending.Length == 0, "pressure fault left a target pending voucher after close");
                    if (mode == "fault" || sales.Length == 0)
                    {
                        Check(sales.Length == 0, "isolated pressure fault published a sale");
                        Check(capturesForWork.Length == 0, "pressure fault without a sale captured a debit");
                        Check(receipts.Length == 0 && account.Receipts.Count == faultBaseline.Receipts && account.LastMonth == faultBaseline.LastMonth,
                            "pressure fault without a sale added a receipt");
                        Check(stock == faultBaseline.Stock, "pressure fault without a sale moved stock");
                    }
                    else
                    {
                        Check(receipts.Length == 1 && account.Receipts.Count == faultBaseline.Receipts + 1 && account.LastMonth == business,
                            "retained fixture sale did not come from one later monthly receipt");
                        var tradeLines = receipts[0].Trade.Lines;
                        Check(stock == faultBaseline.Stock - tradeLines.Where(row => row.Sku == sku).Sum(row => row.Paid),
                            "retained fixture sale stock mismatch");
                        foreach (var original in sales)
                        {
                            var sale = (WorldEconomy.Sale)original.Entry;
                            var row = tradeLines.Single(item => item.Region == original.Area.ToString() && ItemKey(item) == sale.PriceItem);
                            Check(original.Id.Actor == actor && original.Id.Close == business && original.Id.Business == "title-direct" &&
                                sale.Units == row.Paid && sale.TicketPrice == (decimal)row.Price && sale.Gross == sale.Units * sale.TicketPrice,
                                "retained fixture sale original does not match receipt");
                            var bound = capturesForWork.Where(c => c.Voucher == original.Id).ToArray();
                            if (row.Paid > 0 && row.Route == GameTradeRoute.DirectPhysical && row.ConsumerSource is { OpeningProven: true })
                                Check(bound.Length > 0, "retained eligible direct sale lacks wallet capture");
                            if (bound.Length > 0)
                                Check(bound.All(c => c.Delivery.PostedSource == original.Id) &&
                                    bound.Sum(c => c.Delivery.DeliveredUnits - c.Delivery.ImmediateRefundUnits) == sale.Units &&
                                    bound.Sum(c => c.Delivery.GrossCents - c.Delivery.ImmediateRefundCents) == sale.Gross * 100,
                                    "retained fixture sale wallet does not match original");
                        }
                        Check(capturesForWork.All(c => sales.Any(v => v.Id == c.Voucher)), "retained fixture capture has no later original");
                    }
                }
                else
                {
                    Check(line != null && sales.Length == 1, "pressure branch original sale missing or repeated");
                    var original = sales[0];
                    var sale = (WorldEconomy.Sale)original.Entry;
                    Check(original.Id.Close == business && original.Id.Actor == actor && original.Id.Business == "title-direct" &&
                        original.Area.ToString() == pick.area && sale.PriceItem == ItemKey() && sale.Orders == requested &&
                        sale.Units == line.Paid && sale.TicketPrice == (decimal)line.Price && sale.Gross == sale.Units * sale.TicketPrice,
                        "pressure branch original sale mismatch");
                    if (partial)
                        Check(capturesForWork.Length == 1 && capturesForWork[0].Voucher == original.Id &&
                            capturesForWork[0].Delivery.DeliveredUnits == 3 && capturesForWork[0].Delivery.ImmediateRefundUnits == 0 &&
                            capturesForWork[0].Delivery.GrossCents == sale.Gross * 100, "partial refusal original debit mismatch");
                }
                if (!partial && (mode != "fault-retained" || sales.Length == 0))
                    Check(capturesForWork.Length == 0 && !snapshot.Authorizations.Any(intent => TargetPurchase(intent.Purchase)) &&
                        !snapshot.Pools.SelectMany(pool => pool.Events).Any(entry => TargetPurchase(entry.Purchase)),
                        "non-delivery touched target resident wallet");
                Log("consumer-physical-pressure", new { mode, requested, paid = line?.Paid, stockout = line?.Stockout,
                    refused = line?.ConsumerPaymentShortfall, stock = account.TradeInventory.OnHand(sku), fault = checkedFault,
                    original = sales.SingleOrDefault()?.Id, captures = capturesForWork.Length });
                return default;
            }
            Check(line != null && stages.Select(s => s.Phase).SequenceEqual(new[] { "authorized", "posted", "captured" }) &&
                stages.All(s => s.Business == business && s.Accounting == accounting && s.Finance == business), "physical settlement phase or period mismatch");
            var captures = Captures();
            long units = captures.Sum(c => c.Delivery.DeliveredUnits - c.Delivery.ImmediateRefundUnits);
            long net = captures.Sum(c => c.Delivery.GrossCents - c.Delivery.ImmediateRefundCents);
            var id = captures.Select(c => c.Voucher).Distinct().Single();
            Check(id != null && id.Close == accounting && id.Actor == actor && id.Document == work && id.Business == "title-direct" &&
                captures.All(c => c.Voucher == id && c.Delivery.AccountingMonth == accounting) &&
                units == line.Paid && net == (long)(line.Paid * (decimal)line.Price * 100) &&
                captures.Sum(c => c.Delivery.ImmediateRefundUnits) == line.Refunds &&
                captures.Where(c => c.Delivery.GrossCents > c.Delivery.ImmediateRefundCents).Select(c => c.Pool.IncomeBand).Distinct().Count() >= 2,
                "physical debit totals, refund or positive income band mismatch");
            foreach (var capture in captures)
            {
                var pool = game.GameConsumers.Settlement.Read(accounting).Pools.Single(p => p.Pool == capture.Pool);
                var hold = pool.Events.Single(e => e.Purchase == capture.Purchase && e.Kind == "authorize");
                var debit = pool.Events.Single(e => e.Purchase == capture.Purchase && e.Kind == "capture");
                Check(capture.Purchase.Route == "directPhysical" && capture.Purchase.Region == pick.area && capture.Delivery.PostedSource == id &&
                    hold.Sequence < debit.Sequence && debit.AmountCents == capture.Delivery.GrossCents - capture.Delivery.ImmediateRefundCents &&
                    debit.AvailableAfterCents - debit.AvailableBeforeCents == hold.AmountCents - debit.AmountCents &&
                    debit.HeldBeforeCents - debit.HeldAfterCents == hold.AmountCents, "physical wallet authorization or net debit mismatch");
            }
            CheckPeriod(business);
            string save = Checkpoint(branch + "-M12");
            await Open(branch + "-reload", save, business);
            State(closed);
            Check(Captures().SequenceEqual(captures), "physical captures changed after reload");
            CheckPeriod(business);
            string nextClose = await Step(business + 1);
            CheckPeriod(business + 1);
            Check(Captures().SequenceEqual(captures), "same M12 physical debit duplicated after M13");
            var published = game.ConsumerCheckoutPublishedProbe(accounting).SingleOrDefault(v => v.Id == id);
            if (observe)
            {
                var posting = postings.Single(p => p.Voucher == id);
                var savedPools = game.GameConsumers.Settlement.Snapshot().Pools.ToDictionary(pool => pool.Pool);
                bool MatchesOpening(ConsumerPoolKey key) => openings.TryGetValue(key, out var observed) &&
                    savedPools.TryGetValue(key, out var pool) && observed.Basis == pool.Funding.Basis &&
                    observed.OpeningOpportunitiesByTaste.SequenceEqual(pool.Funding.OpeningOpportunitiesByTaste) &&
                    observed.FundsPerOpportunityCentsByTaste.SequenceEqual(pool.Funding.FundsPerOpportunityCentsByTaste);
                Check(openings.Count > 0 && captures.All(c => MatchesOpening(c.Pool)) &&
                    posting.Actor == actor && posting.Region == pick.area && posting.BusinessMonth == business &&
                    posting.PriceItem == ItemKey() && posting.SliceCount == captures.Length && posting.RefundUnits == line.Refunds &&
                    posting.ControlChain[0] == posting.SellerLegalId && captures.All(c => c.Purchase.SellerLegalId == posting.SellerLegalId &&
                        c.Delivery.SellerControlChain == string.Join("/", posting.ControlChain)), "independent observation missing or wrong");
                Log("consumer-physical-observed", new { openingCount = openings.Count, posting });
            }
            else Check(openings.Count == 0 && postings.Count == 0, "disabled observers collected evidence");
            Log("consumer-physical-reload", new { late, id, units, net, captures });
            return (closed, nextClose, JsonSerializer.Serialize(new { published, captures }));

            string ItemKey(GameTradeLine row = null)
            {
                row ??= line;
                return WorldEconomy.RegionalEconometrics.Key(WorldEconomy.Product.Games.ToString(), actor, work,
                    row.Sku.Form.ToString(), row.Sku.ModelId, row.Sku.Medium.ToString(), row.Route.ToString(),
                    row.B01System, row.B01SystemMajor.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    row.B01Device, row.ChannelOwner, row.ImportSource, row.Preorders > 0 ? "preorder" : null);
            }

            ConsumerCapture[] Captures() => game.GameConsumers.Settlement.Snapshot().Captures.Where(c =>
                c.Purchase.Work == work && c.Purchase.BusinessMonth == business).ToArray();

            void CheckPeriod(int close)
            {
                Check(game.ConsumerPhysicalPublishedMonth == close, "physical checkout publication missing or wrong month");
                var originals = game.ConsumerCheckoutPublishedProbe(close).Where(v => v.Id.Document == work &&
                    v.Entry is WorldEconomy.Sale { Product: WorldEconomy.Product.Games }).ToArray();
                Check(originals.Length == (close == accounting ? 1 : 0), "physical original published in wrong period or more than once");
                if (close != accounting) return;
                var original = originals[0];
                Check(original.Id == id && original.Area.ToString() == line.Region && original.Entry is WorldEconomy.Sale sale &&
                    sale.Units == units && sale.Gross * 100 == net && sale.TicketPrice == (decimal)line.Price &&
                    sale.Orders == line.Paid + line.Refunds + line.Stockout + line.ConsumerPaymentShortfall &&
                    sale.PriceItem == ItemKey(),
                    "physical original voucher mismatch");
            }
        }
    }

    private async Task ProbeConsumerCheckoutReplay()
    {
        await Open("checkout-digital-opening", careerYear: 2020);
        for (int m = 1; m <= 11; m++) await Step(m);
        string before = State(), slot = Checkpoint("checkout-digital-opening");
        var clean = await CheckoutReplayBranch(slot, before, null, false);
        foreach (bool studio in new[] { false, true })
            foreach (string phase in new[] { "authorized", "posted", "captured" })
            {
                var failed = await CheckoutReplayBranch(slot, before, phase, studio, clean.Stages);
                var retry = await CheckoutReplayBranch(slot, before, null, studio);
                Check(retry.Close == clean.Close && retry.Next == clean.Next && retry.Proof == clean.Proof &&
                    retry.Stages.SequenceEqual(clean.Stages), $"checkout {studio}/{phase} diverged after reload");
                Log("consumer-checkout-replay", new { studio, phase, work = failed.Stages.Last().Work, matched = true });
            }

        var refund = await CheckoutReplayBranch(slot, before, null, false, supplement: new(12, .20));
        Check(refund.RefundVerified, "no positive immediate refund matched its original and resident wallet");
        var candidate = await CheckoutReplayBranch(slot, before, null, false, supplement: new(12, 0));
        Check(candidate.MultiPaid, "no real original voucher included positive payment from two income bands");
    }

    private sealed record CheckoutSupplement(double PriceMultiple, double RefundRate);

    private sealed record CheckoutStage(string Phase, int Business, int Accounting, int Finance, string Actor, string Work);

    private async Task<(string Close, string Next, string Proof, CheckoutStage[] Stages, bool MultiPaid, bool RefundVerified)> CheckoutReplayBranch(
        string slot, string before, string fault, bool studioFault, CheckoutStage[] cleanStages = null, CheckoutSupplement supplement = null)
    {
        await Open(fault == null ? "checkout-digital-clean" : "checkout-digital-" + fault, slot, 11);
        State(before);
        string[] protectedPaths = StudioSaveLibrary.RecoveryPaths().Select(StudioSaveLibrary.FullPath)
            .Prepend(System.IO.Path.GetFullPath(slot)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string[] Fingerprints() => protectedPaths.Select(path => System.IO.File.Exists(path)
            ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.IO.File.ReadAllBytes(path)))
            : "absent").ToArray();
        var fingerprints = Fingerprints();
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        var ai = game.GetNode<CompetitorAI>("CompetitorAI");
        var error = new InvalidOperationException("consumer-checkout-fault/" + fault);
        string playerWork = null, studioWork = null, studioActor = null;
        int hits = 0;
        var stages = new List<CheckoutStage>();
        game.ConsumerCheckoutProbe = (phase, business, accounting, finance, actor, work) =>
        {
            if (business != 12 || (actor == "player" ? work != playerWork : actor != studioActor || work != studioWork)) return;
            stages.Add(new(phase, business, accounting, finance, actor, work));
            if (phase == fault && actor == (studioFault ? studioActor : "player") && work == (studioFault ? studioWork : playerWork))
            { hits++; throw error; }
        };
        void ReadFunnel(int month)
        {
            // Observe the fixture funnel without relaxing the actual selection below.
            if (fault == null && cleanStages == null)
            {
                var operating = ai.OperatingStudios.ToArray();
                var unblocked = operating.Where(studio => !game.CourtFrozen(studio.Name)).ToArray();
                var resolved = unblocked.Select(studio => (Studio: studio, Control: game.ReadConsumerSellerControl(studio)))
                    .Where(row => row.Control != null).ToArray();
                var independent = resolved.Where(row => row.Control.ControlChain[^1] != 0 &&
                    game.ConsumerCompany(row.Studio.Name) != GameManager.PlayerGamePayee).ToArray();
                var genericPc = new GameProject { Platform = Platform.PC };
                var snapshot = game.InternetMarketForSales(month);
                const string paymentTechnology = "commerce.digital_payments";
                bool paymentAvailable = game.WorldTechnology.IsAvailable(paymentTechnology);
                var paymentEvidence = game.WorldTechnology.FirstEvidence(paymentTechnology);
                foreach (string area in RegionalMarket.Regions)
                {
                    bool playerAccess = game.GameRegionAccess("0", area, month);
                    int rivalAccess = independent.Count(row => game.GameRegionAccess(game.GameRegionRivalOwner(row.Studio.Name), area, month));
                    var cohorts = game.GameDeviceCohorts(area, Platform.PC, month).ToArray();
                    var named = cohorts.Where(cohort => !string.IsNullOrEmpty(cohort.System)).ToArray();
                    var positive = named.Where(cohort => cohort.Units > 0).ToArray();
                    var generic = cohorts.Where(cohort => string.IsNullOrEmpty(cohort.System) && cohort.Units > 0 &&
                        game.GameRunsInCohort(genericPc, null, Platform.PC, cohort, month)).ToArray();
                    var networkRegion = snapshot?.FindRegion(area);
                    var downloadProviders = snapshot?.Providers.Where(provider => provider.RegionId == area &&
                        provider.Kind == InternetAccessKind.Internet && provider.RetailLineMbps >= InternetReach.DownloadMbps).ToArray();
                    var reach = InternetReach.Quote(snapshot, area, InternetUse.Download);
                    double paidReach = reach.PaidDeviceShare;
                    Log("consumer-checkout-funnel", new { area, operating = operating.Length, courtClear = unblocked.Length,
                        controlResolved = resolved.Length, independent = independent.Length, playerAccess, rivalAccess,
                        bothAccess = playerAccess ? rivalAccess : 0, pcCohorts = cohorts.Length, namedSystems = named.Length,
                        namedPositive = positive.Length, namedDevices = positive.Sum(cohort => cohort.Units),
                        genericRuntimeCohorts = generic.Length, genericRuntimeDevices = generic.Sum(cohort => cohort.Units),
                        marketSnapshotMonth = snapshot?.Month, hasNetworkRegion = networkRegion != null,
                        installedDevices = networkRegion?.InstalledDevices, internetAccounts = networkRegion?.InternetAccounts,
                        downloadProviders = downloadProviders?.Length, downloadSubscribers = downloadProviders?.Sum(provider => (long)provider.Subscribers),
                        reachableDownloadAccounts = reach.ReachableAccounts, connectedDownloadShare = reach.ConnectedDeviceShare,
                        contentPaymentShare = networkRegion?.ContentPaymentShare, paymentAvailable,
                        hasPaymentEvidence = paymentEvidence != null, paymentEvidenceMonth = paymentEvidence?.Month, paidReach,
                        namedCandidatePairs = playerAccess && paidReach > 0 ? (long)rivalAccess * positive.Length : 0 });
                }
            }
        }
        Action Prepare()
        {
            // Submit the original builds in M11 so the normal one-month review can mature in M12.
            const int month = 12;
            const string playerId = "46c4a293df30495a9cab5bf88f2c695a";
            const GameGenre genre = GameGenre.RPG;
            const GameTheme theme = GameTheme.Fantasy;
            var match = (from area in RegionalMarket.Regions
                         from studio in ai.OperatingStudios.OrderBy(s => s.Name, StringComparer.Ordinal)
                         let owner = game.GameRegionRivalOwner(studio.Name)
                         where !game.CourtFrozen(studio.Name) && game.ReadConsumerSellerControl(studio) is { } control && control.ControlChain[^1] != 0 && game.ConsumerCompany(studio.Name) != GameManager.PlayerGamePayee &&
                             area == game.HomeRegion && area == game.StudioOfficeRegion(studio) &&
                             game.GameRegionAccess("0", area, game.GameMonth) && game.GameRegionAccess(owner, area, game.GameMonth)
                         from cohort in game.GameDeviceCohorts(area, Platform.PC, game.GameMonth)
                         where !string.IsNullOrEmpty(cohort.System) && cohort.Units > 0 && game.InternetProductReach(area, game.GameMonth, InternetUse.Download).PaidDeviceShare > 0
                         orderby cohort.Units descending
                         select (Area: area, Studio: studio, Owner: owner, Cohort: cohort)).FirstOrDefault();
            Check(match.Studio != null && match.Owner != "0", "no independent AI distributor with a shared installed PC cohort");
            string region = match.Area;
            var rival = match.Studio;
            double power = game.RegionalNominalPurchasingPower(region);
            double playerPrice = ProductPricing.Round((supplement?.PriceMultiple ?? 12) * power);
            double rivalPrice = ProductPricing.Round(12 * power);
            GameSalesAccount Account(double price)
            {
                var media = new GameTradeInventory { Mix = GameTradeMix.DigitalOnly, AutoReorder = false };

                return new() { Demand = 1_000_000_000, DiscoveryDemand = 1_000_000_000, UnitValue = price,
                    BaseReferencePrice = 40, ReferencePrice = 40, LastMonth = month - 1, TradeInventory = media };
            }
            var player = new GameProject { DesktopId = playerId, PlatformCatalogId = playerId, Name = "Evidence: player RPG",
                Genre = genre, Theme = theme, Phase = DevPhase.Released, Platform = Platform.PC, OriginalReleaseMonth = month,
                DesktopLaunchDay = game.BusinessDay, FinalScore = 85, PublishedReviewScore = 85, GameplayScore = 85, GraphicsScore = 85,
                AudioScore = 85, StoryScore = 85, StabilityScore = 85, NetworkScore = 85, SuggestedPrice = (float)playerPrice,
                WizardPlan = new() { SystemIds = [match.Cohort.System], SystemMajors = new() { [match.Cohort.System] = match.Cohort.Major } },
                Market = Account(playerPrice) };
            player.MarkReleased();
            player.CaptureReleaseFacts();

            var terms = new StudioTitleSales { Account = Account(rivalPrice), B02DesktopBuild = new(match.Cohort.System, match.Cohort.Major),
                B02RecordedBuild = true, Quality = 85, Review = 85, Lifetime = 36 };
            var release = new AIStudio.AIGameRelease { WorkSerial = ++rival.LastWorkSerial, Name = "Evidence: AI RPG",
                Genre = genre, Theme = theme, Score = 85, ReleaseMonth = month, MarketSales = terms };
            string rivalId = CompetitorAI.GetRivalWorkId(rival, release);
            Check(!string.IsNullOrEmpty(rivalId) && rivalId != playerId && !dev.Projects.Any(p => p.ExistingDesktopId == rivalId),
                "AI title incorrectly belongs to the player project list");
            var candidate = new StudioGameSeller(game, ai, rival, release).Product();
            string playerBlock = game.FixF02PrepareGame(player);
            string studioBlock = game.FixF02PrepareGame(candidate, rival);
            Log("consumer-checkout-prepare", new { prepMonth = game.GameMonth, business = month, region,
                player = playerId, playerBlock, studio = rivalId, studioBlock,
                playerMedia = ReadMedia(player, "0", game.GameMonth),
                studioMedia = ReadMedia(candidate, match.Owner, game.GameMonth) });
            return () =>
            {
                playerWork = playerId;
                studioWork = rivalId;
                studioActor = IndustryReplay.StudioKey(rival.Name);
                Check(!game.CourtFrozen(rival.Name) && game.ReadConsumerSellerControl(rival) is { } liveControl &&
                    liveControl.ControlChain[^1] != 0 && game.ConsumerCompany(rival.Name) != GameManager.PlayerGamePayee &&
                    game.GameRegionAccess("0", region, month) && game.GameRegionAccess(match.Owner, region, month) &&
                    game.InternetProductReach(region, month, InternetUse.Download).PaidDeviceShare > 0,
                    "prepared checkout fixture lost live seller independence, regional access or paid reach");
                dev.Projects.Add(player);
                int index = rival.Releases.Count;
                var seller = new StudioGameSeller(game, ai, rival, release, releaseIndex: index);
                var rivalGame = seller.Product();
                bool playerReady = PublicationReady(player, "0", "player", game.FixF02PrepareGame(player));
                bool studioReady = PublicationReady(rivalGame, match.Owner, studioActor, game.FixF02PrepareGame(rivalGame, rival));
                Check(playerReady && studioReady, "checkout fixture publication approval or reach blocked");
                dev.CompletedProjects.Add(player);
                rival.Releases.Add(release);
                game.ObserveStudioRelease(rival, release);
                var interceptors = GameplayInterceptors.Active;
                long refundHook = 0;
                if (supplement is { RefundRate: > 0 })
                {
                    refundHook = interceptors.Register("game.refund_rate", "after",
                        Callable.From((string _, Godot.Collections.Dictionary args, Variant value) =>
                            args["id"].AsString() == playerId && args["month"].AsInt32() == month ? (Variant)supplement.RefundRate : value));
                    Check(refundHook != 0, "immediate refund test policy was not registered");
                }
                try { dev.BookSalesMonth(player); }
                finally { if (refundHook != 0) interceptors.Remove(refundHook); }
                LogSeller("player", playerId, player.Market);
                seller.Advance(month);
                rival.Releases[index] = seller.Game;
                LogSeller(studioActor, rivalId, terms.Account);
            };

            object ReadMedia(GameProject project, string owner, int at)
            {
                const string technology = "media.Digital";
                var evidence = game.WorldTechnology.FirstEvidence(technology);
                var target = game.GameOrderTarget(project, project.PlatformTarget, Platform.PC, match.Cohort.Hardware ?? match.Cohort.System);
                var stock = game.B02TradeInventory(project, game.GameTradeState(project, project.Market, null), Platform.PC);
                var medium = game.GameTradeMedium(stock, Platform.PC, target, at);
                return new { at, available = game.WorldTechnology.IsAvailable(technology), evidenceMonth = evidence?.Month,
                    evidenceSource = evidence?.Source, evidenceId = evidence?.EvidenceId, medium = medium.ToString(),
                    digitalEligible = game.CanGameTradeDigital(Platform.PC, target, medium, at),
                    physicalShare = game.GameTradePhysicalShare(stock, Platform.PC, target, medium, project.PriceModel, at),
                    reviews = game.CheckoutReviewReceipts(owner, project.DesktopId).Select(receipt => new {
                        receipt.Quote.Owner, receipt.Quote.Build, receipt.Quote.Route, receipt.Quote.Recipient,
                        receipt.Quote.DueMonth, status = receipt.At(at).ToString(), program = receipt.Quote.B02ProgramTarget }).ToArray() };
            }

            bool PublicationReady(GameProject project, string owner, string actor, string blocker)
            {
                if (blocker == null) game.FixF02RecordGamePublication(project);
                var target = game.GameOrderTarget(project, project.PlatformTarget, Platform.PC, match.Cohort.Hardware ?? match.Cohort.System);
                bool runtime = game.GameDeviceCohorts(region, Platform.PC, month).Any(cohort =>
                    cohort.System == match.Cohort.System && cohort.Major == match.Cohort.Major && cohort.Units > 0 &&
                    game.GameRunsInCohort(project, project.PlatformTarget, Platform.PC, cohort, month));
                bool approved = blocker == null && game.B02GameRouteApproved(project, owner, region, Platform.PC, month, target, IndustryMedium.Digital);
                double reach = approved ? game.B02GameCohortReach(project, owner, region, Platform.PC, month, target) : 0;
                Log("consumer-checkout-publication", new { actor, work = project.DesktopId, owner, region,
                    system = match.Cohort.System, major = match.Cohort.Major, blocker, runtime, approved, reach,
                    media = ReadMedia(project, owner, month) });
                return runtime && approved && reach > 0;
            }
        }
        void LogSeller(string actor, string work, GameSalesAccount account)
        {
            var receipt = account.Receipts.LastOrDefault(row => row.Month == 12);
            Log("consumer-checkout-seller", new { actor, work, account.LastMonth, booked = receipt != null,
                units = receipt?.Units, gross = receipt?.Gross, net = receipt?.Net,
                lines = receipt?.Trade?.Lines.Select(line => new { line.Region, route = line.Route.ToString(), line.Price,
                    line.Paid, line.Refunds, line.Stockout, source = line.ConsumerSource != null,
                    authorizations = line.ConsumerAuthorizations?.Length,
                    openingByBand = supplement == null || line.ConsumerSource == null ? null :
                        Enumerable.Range(0, ConsumerChoice.IncomeBands).Select(line.ConsumerSource.Award.OpeningAwardUnits).ToArray(),
                    deliveredByBand = supplement == null ? null : line.ConsumerAuthorizations?.Select(slice => new {
                        band = slice.Pool.IncomeBand, slice.Units }).ToArray() }),
                stages = stages.Where(row => row.Actor == actor && row.Work == work).Select(row => row.Phase) });
        }
        var bookFixture = Prepare();
        void Book(MonthClosePhase phase)
        {
            if (phase != MonthClosePhase.MarketOrderFulfillment || game.GameMonth != 12) return;
            ReadFunnel(game.GameMonth);
            bookFixture();
        }
        game.StudioMonthPhaseCompleted += Book;
        string closed;
        try
        {
            if (fault != null)
            {
                try { game.StepIndustryMonth(); throw new InvalidOperationException("checkout fault was not reached: " + fault); }
                catch (Exception ex) when (ReferenceEquals(ex, error)) { }
                Check(hits == 1, "failed checkout missed its injection");
                await Frame();
                await Frame();
                Check(fingerprints.SequenceEqual(Fingerprints()), "fault changed the input slot or recovery ring");
                var last = stages.Last();
                Check(cleanStages != null && stages.SequenceEqual(cleanStages.Take(stages.Count)),
                    "fault branch stage order or accounting periods differ from clean prefix");
                Log("consumer-checkout-fault", new { last.Phase, last.Business, last.Accounting, last.Finance, last.Actor, last.Work,
                    unchangedFiles = protectedPaths.Length });
                return (null, null, null, stages.ToArray(), false, false);
            }
            closed = await Step(12);
        }
        finally
        {
            game.StudioMonthPhaseCompleted -= Book;
            game.ConsumerCheckoutProbe = null;
        }
        Check(playerWork != null && studioWork != null, "M12 did not reach the prepared checkout fixture");
        var proof = new List<object>();
        var positiveWorks = new HashSet<(string Actor, string Work)>();
        int multiBandVouchers = 0, multiPaidBandVouchers = 0;
        bool refundVerified = false;
        ReadPublished(12);
        bool multiPaid = multiPaidBandVouchers > 0;
        if (supplement != null)
        {
            string CheckoutEvidence() => JsonSerializer.Serialize(game.GameConsumers.Settlement.Read(12));
            string beforeReload = CheckoutEvidence();
            var originals = game.ConsumerCheckoutPublishedProbe(12);
            Log("consumer-checkout-supplement", new { supplement.PriceMultiple, supplement.RefundRate,
                multiPaid, refundVerified, proof });
            if (multiPaid || refundVerified)
            {
                string saved = Checkpoint(refundVerified ? "checkout-refund-complete" : "checkout-multiband-complete");
                await Open("checkout-complete-reload", saved, 12);
                State(closed);
                Check(CheckoutEvidence() == beforeReload &&
                    JsonSerializer.Serialize(game.ConsumerCheckoutPublishedProbe(12)) == JsonSerializer.Serialize(originals),
                    "closed checkout wallet or original vouchers changed after save and load");
                var captured = game.GameConsumers.Settlement.Snapshot().Captures.Where(c => c.Purchase.BusinessMonth == 12).ToArray();
                string following = await Step(13);
                Check(game.GameConsumers.Settlement.Snapshot().Captures.Where(c => c.Purchase.BusinessMonth == 12).SequenceEqual(captured),
                    "later month changed or duplicated M12 checkout captures");
                Log("consumer-checkout-supplement-reload", new { multiPaid, refundVerified, captures = captured.Length });
                return (closed, following, JsonSerializer.Serialize(proof), stages.ToArray(), multiPaid, refundVerified);
            }
            return (closed, null, JsonSerializer.Serialize(proof), stages.ToArray(), false, false);
        }
        string next = await Step(13);
        ReadPublished(13);
        Check(proof.Count > 0, "no checkout vouchers were published");
        foreach (string actor in new[] { "player", studioActor })
        {
            foreach (string phase in new[] { "authorized", "posted", "captured" })
                Check(stages.Any(row => row.Actor == actor && row.Phase == phase && row.Business == 12), "missing real checkout phase: " + actor + "/" + phase);
            Check(positiveWorks.Contains((actor, actor == "player" ? playerWork : studioWork)),
                "no positive M12 checkout matched to a published original: " + actor);
        }
        string serialized = JsonSerializer.Serialize(new { stages = stages.Select(row => new { row.Phase, row.Business, row.Accounting, row.Finance, row.Actor, row.Work }), proof });
        Log("consumer-checkout-dual-seller", new { stages = stages.Select(row => new { row.Phase, row.Business, row.Accounting, row.Finance, row.Actor, row.Work }), multiBandVouchers, multiPaidBandVouchers, proof });
        return (closed, next, serialized, stages.ToArray(), multiPaid, refundVerified);

        void ReadPublished(int accounting)
        {
            var ledger = game.GameConsumers.Settlement;
            Check(ledger != null, "missing live consumer wallet");
            var captures = ledger.Read(accounting).Captures.Where(c => c.Purchase.BusinessMonth == 12 &&
                (c.Purchase.Work == playerWork || c.Purchase.Work == studioWork)).ToArray();
            var originals = game.ConsumerCheckoutPublishedProbe(accounting);
            var pools = ledger.Read(accounting).Pools.ToDictionary(pool => pool.Pool);
            foreach (var capture in captures)
            {
                var pool = pools[capture.Pool];
                var debit = pool.Events.Single(ev => ev.Purchase == capture.Purchase && ev.Kind == "capture");
                var hold = pool.Events.Single(ev => ev.Purchase == capture.Purchase && ev.Kind == "authorize");
                long net = capture.Delivery.GrossCents - capture.Delivery.ImmediateRefundCents;
                if (supplement is { RefundRate: > 0 } && capture.Purchase.Work == playerWork && capture.Delivery.ImmediateRefundUnits > 0)
                {
                    Check(capture.Delivery.ImmediateRefundCents == capture.Delivery.ImmediateRefundUnits * capture.UnitPriceCents &&
                        capture.Delivery.GrossCents == capture.Delivery.DeliveredUnits * capture.UnitPriceCents && net > 0,
                        "partial immediate refund did not reduce original paid units and cents");
                    refundVerified = true;
                }
                Check(hold.Sequence < debit.Sequence && hold.AmountCents == capture.AuthorizedUnits * capture.UnitPriceCents &&
                    debit.AmountCents == net && debit.HeldBeforeCents - debit.HeldAfterCents == hold.AmountCents &&
                    debit.AvailableAfterCents - debit.AvailableBeforeCents == hold.AmountCents - net,
                    "resident wallet did not hold once and debit the actual net exactly once");
            }
            foreach (var group in captures.GroupBy(c => c.Voucher))
            {
                var original = originals.Single(v => v.Id == group.Key);
                var sale = original.Entry as WorldEconomy.Sale;
                long units = group.Sum(c => c.Delivery.DeliveredUnits - c.Delivery.ImmediateRefundUnits);
                long cents = group.Sum(c => c.Delivery.GrossCents - c.Delivery.ImmediateRefundCents);
                Check(sale != null && original.Id.Close == accounting && sale.Units == units && sale.Gross * 100 == cents &&
                    (units == 0 ? cents == 0 : ledger.MatchesVoucher(original.Id, units, cents)), "published original does not equal checkout slices");
                Check(group.All(c => c.Delivery.PostedSource == original.Id && c.Purchase.Region == original.Area.ToString() &&
                    c.Delivery.AccountingMonth == accounting && sale.TicketPrice == c.UnitPriceCents / 100m), "checkout source, geography, price or accounting month mismatch");
                if (cents > 0) positiveWorks.Add((original.Id.Actor, original.Id.Document));
                if (group.Select(slice => slice.Pool.IncomeBand).Distinct().Count() > 1) multiBandVouchers++;
                if (group.Where(slice => slice.Delivery.DeliveredUnits > slice.Delivery.ImmediateRefundUnits &&
                    slice.Delivery.GrossCents > slice.Delivery.ImmediateRefundCents)
                    .Select(slice => slice.Pool.IncomeBand).Distinct().Count() > 1) multiPaidBandVouchers++;
                proof.Add(new { original.Id, units, cents, slices = group.ToArray() });
            }
        }
    }

    private sealed record BuyerWitness(string CloseHash, string NextHash, string Witness, double[] LowWalkUp,
        double[] RivalWalkUp, int PreorderPaid, double Waiting, double Returning);

    private async Task<BuyerWitness> BuyerBranch(string name, string slot, string expected, int firstStock, bool highPrice, bool fault)
    {
        await Open(name, slot, 11);
        State(expected);
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        string home = game.HomeRegion;
        const GameGenre genre = GameGenre.RPG;
        const GameTheme theme = GameTheme.Fantasy;
        const string firstId = "bfe1c1f6911b4cf3af56cd2b865aa0d1";
        const string secondId = "bfe1c1f6911b4cf3af56cd2b865aa0d2";
        const int rivalStock = 20_000_000;
        bool installed = game.GameDeviceCohorts(home, Platform.PC, 11).Any(row => row.Units > 0);
        Check(installed && game.GameRegionAccess("0", home, 11), "fixture needs an open home PC market with active devices");

        double[] lowWalkUp = null, rivalWalkUp = null;
        int preorderPaid = -1;
        double waiting = -1, returning = -1;
        string witness = null;
        int launches = 0;
        void Launch(MonthClosePhase phase)
        {
            if (phase != MonthClosePhase.MarketOrderFulfillment || game.GameMonth != 12) return;
            launches++;
            int month = game.GameMonth;
            double power = game.RegionalNominalPurchasingPower(home);
            double low = ProductPricing.Round(12 * power);
            double competing = ProductPricing.Round((highPrice ? 42 : 12) * power);
            var first = Seed(firstId, "Buyer Evidence A", low, firstStock);
            var second = Seed(secondId, "Buyer Evidence B", competing, rivalStock);
            // Quote through the official market path after fixture titles are visible to the manager.
            Check(dev.Projects.Contains(first) && dev.Projects.Contains(second), "fixture titles did not enter production project registry");
            first.Preorder = new(month - 1, month - 1, 100, 2000, 100, 100, false, month);
            var priorHoldings = ConsumerChoice.RecoverHoldings(game.GameConsumers.Holdings.GetValueOrDefault(home), month);
            var quote = dev.QuoteSalesMonth(first, first.Market, 0, month);
            Check(quote.Trade != null && quote.ConsumerPreorderOverlap > 0, "official checkout must price a genuine overlapping preorder");
            var market = game.GameConsumers.Regions[home];
            Check(market.Awards.TryGetValue(firstId, out var awardA) && market.Awards.ContainsKey(secondId), "both products must share live market allocations");
            var awardB = market.Awards[secondId];
            var initialWaiting = market.CheckoutWaiting.Sum();
            Check(game.ConsumerMarketSummary().All(row => row.Month < month), "current unsettled offers leaked to public history");
            dev.BookSalesMonth(first);
            dev.BookSalesMonth(second);
            var a = first.Market.Receipts.Single();
            var b = second.Market.Receipts.Single();
            int PaidHome(GameSalesReceipt receipt) => receipt.Trade.Lines.Where(line => line.Region == home && line.Preorders > 0).Sum(line => line.Paid);
            double WalkHome(GameSalesReceipt receipt) => receipt.Trade.Lines.Where(line => line.Region == home).Sum(line => ConsumerChoice.AcquiredCopies(line).WalkUp);
            preorderPaid = PaidHome(a);
            double walkA = WalkHome(a), walkB = WalkHome(b);
            lowWalkUp = Bands(awardA, walkA);
            rivalWalkUp = Bands(awardB, walkB);
            var stockA = VerifyPaid(first, a, firstStock);
            var stockB = VerifyPaid(second, b, rivalStock);
            Check(a.PreorderUnits == preorderPaid && first.Market.TradeInventory.PreordersFilled == preorderPaid && preorderPaid > 0 &&
                preorderPaid <= first.Preorder.Outstanding, "net preorder fulfillment is credited exactly once");
            Check(a.ConsumerPreorderOverlap == quote.ConsumerPreorderOverlap && a.Trade.Lines.SequenceEqual(quote.Trade.Lines),
                "quote and production booking disagree");
            Check(game.GameConsumers.Holdings.TryGetValue(home, out var memory) && memory.Month == month, "current regional holding memory missing");
            double[] delta = Enumerable.Range(0, ConsumerChoice.CohortCount).Select(i =>
                memory.Units[ConsumerChoice.HoldingIndex(genre, i)] - priorHoldings[ConsumerChoice.HoldingIndex(genre, i)]).ToArray();
            Check(Near(delta.Sum(), walkA + walkB + preorderPaid) && delta.All(value => value >= -1e-6),
                "actual trade copies, not reservations or pirates, update genre memory");
            double waitA = ExpectedWait(market, awardA, walkA, a.ConsumerPreorderOverlap);
            double waitB = ExpectedWait(market, awardB, walkB, 0);
            waiting = market.CheckoutWaiting.Sum() - initialWaiting;
            Check(Near(waiting, waitA + waitB), "waiting is not reconciled to distinct ordinary orders");
            Check(ConsumerChoiceState.Valid(game.GameConsumers, month), "settled consumer state invalid");
            witness = JsonSerializer.Serialize(new { home, power, low, competing, funds = market.Funds, lowWalkUp, rivalWalkUp, delta,
                a.ConsumerPreorderOverlap, preorderPaid, preorderOutstanding = first.Preorder.Outstanding - preorderPaid, waiting,
                first = stockA, second = stockB });
            Log("buyers-launch", JsonSerializer.Deserialize<JsonElement>(witness));

            GameProject Seed(string id, string title, double price, int stock)
            {
                var p = new GameProject { DesktopId = id, PlatformCatalogId = id, Name = title, Platform = Platform.PC,
                    Genre = genre, Theme = theme, Phase = DevPhase.Released, OriginalReleaseMonth = month, DesktopLaunchDay = game.BusinessDay,
                    FinalScore = 85, PublishedReviewScore = 85, GameplayScore = 85, GraphicsScore = 85, AudioScore = 85,
                    StoryScore = 85, StabilityScore = 85, NetworkScore = 85, FanSatisfaction = 1, SuggestedPrice = (float)price,
                    Market = new GameSalesAccount { Demand = 1_000_000_000, DiscoveryDemand = 1_000_000_000, UnitValue = price,
                        BaseReferencePrice = 40, ReferencePrice = 40, LastMonth = month - 1 }
                };
                p.MarkReleased();
                p.CaptureReleaseFacts();
                var inventory = new GameTradeInventory { Mix = GameTradeMix.PhysicalOnly, AutoReorder = false, GenericPcMedium = IndustryMedium.Disk };
                inventory.MoveStock(game.TradeSkuFor(inventory, Platform.PC, null, month), stock);
                p.Market.TradeInventory = inventory;
                dev.Projects.Add(p);
                dev.CompletedProjects.Add(p);
                return p;
            }
        }

        string close;
        game.StudioMonthPhaseCompleted += Launch;
        try
        {
            if (fault)
            {
                await Fault("KernelAfterFinanceProbe", expected);
                Check(launches == 1 && !dev.Projects.Any(p => p.ExistingDesktopId is firstId or secondId),
                    "failure left fixture games or sale state in the project books");
            }
            close = await Step(12);
        }
        finally { game.StudioMonthPhaseCompleted -= Launch; }
        Check(launches == (fault ? 2 : 1) && witness != null, "launch did not run in the actual closing phase");
        var closedMarket = game.GameConsumers.Regions[home];
        double waitingAtClose = closedMarket.Waiting.Sum() + closedMarket.CheckoutWaiting.Sum();
        var next = await Step(13);
        var nextMarket = game.GameConsumers.Regions[home];
        returning = nextMarket.Returning.Sum();
        Check(returning >= 0 && returning <= waitingAtClose + 1e-6, "next-month waiting violated population conservation");
        Log("buyers-returning", new { home, opening = nextMarket.Opening.Sum(), waitingAtClose, returning });
        return new(close, next, witness, lowWalkUp, rivalWalkUp, preorderPaid, waiting, returning);
    }

    private static double[] Bands(ConsumerAward award, double bought) => Enumerable.Range(0, 3).Select(band =>
        bought * award.Cohorts.Skip(band * 4).Take(4).Sum() / award.Units).ToArray();

    private static bool Near(double a, double b) => Math.Abs(a - b) <= 1e-6 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));

    private static double ExpectedWait(ConsumerRegionDemand market, ConsumerAward award, double fulfilled, int overlap)
    {
        int orders = award.Routes.Sum(route => route.Units);
        if (orders == 0) return 0;
        double missingShare = Math.Max(0, 1 - (fulfilled + overlap) / orders);
        return Enumerable.Range(0, ConsumerChoice.CohortCount).Sum(i => market.Opening[i] + market.Returning[i] <= 0 ? 0 :
            .60 * missingShare * award.Cohorts[i] * market.Opening[i] / (market.Opening[i] + market.Returning[i]));
    }

    private object VerifyPaid(GameProject p, GameSalesReceipt receipt, int stock)
    {
        var lines = receipt.Trade.Lines;
        var inventory = p.Market.TradeInventory;
        int copies = lines.Sum(line => line.Paid);
        int missing = lines.Sum(line => line.Stockout);
        long left = inventory.Stock.Sum(row => (long)row.Units) + inventory.Dealers.Sum(row => (long)row.Units);
        double gross = lines.Sum(line => GameTradeMath.Money((line.Paid + (double)line.Refunds) * line.Price));
        Check(copies > 0 && lines.All(line => line.Sku.Medium == IndustryMedium.Disk) && stock == left + copies,
            "physical receipts do not reconcile to ordinary inventory");
        Check(Near(receipt.Gross, gross) && Near(p.Market.Gross, gross) &&
            Near(p.Market.Posted.CashReceived, p.Revenue) && Near(p.Revenue, receipt.Net), "sale receipt does not reconcile to actual cash posting");
        Check(receipt.Units == lines.Sum(line => line.Units) && p.Sales == receipt.Units, "trade and title sales disagree");
        return new { copies, missing, left, gross, net = receipt.Net, cash = p.Market.Posted.CashReceived };
    }
}
internal static class ConsumerSettlementLedgerProbe
{
    internal static void CheckLedger()
    {
        Require(ConsumerSettlementLedger.SplitPaidReach(10, [60, 30, 10], [60, 30, 10]).SequenceEqual(new[] { 6, 3, 1 })); // paid reach split by award
        Require(ConsumerSettlementLedger.SplitPaidReach(10, [60, 30, 10], [2, 30, 10]).SequenceEqual(new[] { 2, 6, 2 })); // redistribute after first band caps
        Require(ConsumerSettlementLedger.SplitPaidReach(10, [60, 30, 10], [0, 30, 10]).SequenceEqual(new[] { 0, 8, 2 })); // empty first band and deterministic remainder
        Require(ConsumerSettlementLedger.SplitPaidReach(10, [4, 0, 0], [4, 0, 0]).SequenceEqual(new[] { 4, 0, 0 })); // only funded units deliver
        Require(ConsumerSettlementLedger.SplitPaidReach(1, [1, 1, 1], [1, 1, 1]).SequenceEqual(new[] { 1, 0, 0 })); // tie breaks in band order
        Require(ConsumerSettlementLedger.SplitPaidReach(5, [0, 0, 0], [0, 0, 0]).All(units => units == 0)); // empty quote

        var pool = new ConsumerPoolKey(12, "NA", 0);
        var funding = new ConsumerOpeningFunding("simulatedGameOpeningV1", [10m, 0m, 0m, 0m], [2700L, 2700L, 2700L, 2700L]);
        var ledger = new ConsumerSettlementLedger();
        ledger.OpenPool(pool, funding);
        ledger.OpenPool(pool, funding);
        Reject(() => ledger.OpenPool(pool, funding with { OpeningOpportunitiesByTaste = [9m, 1m, 0m, 0m] }));
        Reject(() => ledger.OpenPool(pool, funding with { OpeningOpportunitiesByTaste = [13m, 0m, 0m, 0m] }));
        var a = new ConsumerPurchaseKey(12, 1, "work", "NA", "directDigital", "a");
        var b = a with { Slice = "b" };
        var beforeBatch = JsonSerializer.Serialize(ledger.Snapshot());
        foreach (var invalid in new[] { b with { Work = "" }, b with { Route = "retail" }, b with { Slice = "" } })
        {
            Reject(() => ledger.AuthorizeBatch([new(a, pool, 1, 2700, null), new(invalid, pool, 1, 2700, null)]));
            Require(JsonSerializer.Serialize(ledger.Snapshot()) == beforeBatch);
        }
        var mixed = new ConsumerAward(27, [13 * .08, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0])
        {
            OpeningCohorts = [10 * .08, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]
        };
        Require(Math.Floor(mixed.Units) == 1 && mixed.OpeningAwardUnits(0) == 0);
        Require(!ConsumerSettlementLedger.HasOpeningTranche(mixed, (int)Math.Floor(mixed.Units), _ => 0));
        var cohorts = new double[ConsumerChoice.CohortCount];
        cohorts[0] = cohorts[8] = 5;
        var balanced = new ConsumerAward(27, cohorts) { OpeningCohorts = (double[])cohorts.Clone() };
        var stateForQuote = new ConsumerChoiceState();
        var legal = new ConsumerSellerControlFact(1, "rival/1", [1]);
        ConsumerSettlementLedger.RequireLiveAward(stateForQuote, legal, a.Work, balanced, balanced, 27);
        Reject(() => ConsumerSettlementLedger.RequireLiveAward(stateForQuote, null, a.Work, balanced, balanced, 27));
        Reject(() => ConsumerSettlementLedger.RequireLiveAward(stateForQuote, legal, a.Work, mixed, balanced, 27));
        Reject(() => ConsumerSettlementLedger.RequireLiveAward(stateForQuote, legal, a.Work, balanced, null, 27));
        stateForQuote.CheckedOut.Add(a.Work);
        Reject(() => ConsumerSettlementLedger.RequireLiveAward(stateForQuote, legal, a.Work, balanced, balanced, 27));
        foreach (var (fundedUnits, otherUnits, refunds) in new[] { (2, 0, 0), (2, 0, 1), (5, 5, 0), (5, 4, 1) })
        {
            var market = new ConsumerRegionDemand
            {
                Opening = (double[])cohorts.Clone(), Returning = new double[ConsumerChoice.CohortCount],
                Used = new double[ConsumerChoice.CohortCount], CheckoutWaiting = new double[ConsumerChoice.CohortCount]
            };
            var delivery = new GameTradeLine(new(Platform.PC, false, IndustryMedium.Digital), "NA", GameTradeRoute.DirectDigital,
                null, null, 0, 0, fundedUnits - refunds, 0, refunds, 0, 0, 27, fundedUnits * 27, 0, 0, 0, (fundedUnits - refunds) * 27)
            { ConsumerAuthorizations = [new(a, pool, fundedUnits, 2700, null)] };
            var holds = new double[ConsumerChoice.HoldingsLength];
            int acquired = fundedUnits - refunds + otherUnits;
            ConsumerChoice.Checkout(market, balanced, acquired, holds, (GameGenre)0, funded: [delivery]);
            Require(holds[0] == fundedUnits - refunds && holds[8] == otherUnits && holds.Sum() == acquired);
            if (fundedUnits == 5) Require(market.CheckoutWaiting[0] == 0);
            if (otherUnits == 4) Require(Math.Abs(market.CheckoutWaiting[8] - .6) < 1e-9);
            Require(ConsumerSettlementLedger.RefundsBySlice(delivery).Single() == refunds);
        }
        var partial = new ConsumerAward(27, [5.8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0])
        { OpeningCohorts = [5.8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0] };
        var waitingFrame = new ConsumerRegionDemand { Opening = partial.OpeningCohorts, Returning = new double[12],
            Used = new double[12], CheckoutWaiting = new double[12] };
        ConsumerChoice.Checkout(waitingFrame, partial, 5, new double[ConsumerChoice.HoldingsLength], (GameGenre)0,
            funded: [Line("NA", 5) with { ConsumerAuthorizations = [new(a, pool, 5, 2700, legal)] }]);
        Require(waitingFrame.CheckoutWaiting.Sum() == 0);

        var lineState = new ConsumerChoiceState { LastMonth = 11 };
        var lineWallet = lineState.OpenSettlementMonth(12);
        lineState.LastMonth = 12;
        lineWallet.OpenPool(pool, funding);
        var euPool = pool with { Region = "EU" };
        lineWallet.OpenPool(euPool, funding);
        foreach (string area in new[] { "NA", "EU" })
        {
            lineState.Regions.Add(area, new());
            lineState.Regions[area].Awards.Add(a.Work, balanced);
        }
        var quotedSku = Line("NA", 0).Sku;
        var unknown = Line("EU", 1) with { ConsumerSource = new(12, a.Work, "EU", 27, balanced, lineWallet, legal, 13, false, quotedSku) };
        var zero = Line("NA", 0) with { ConsumerSource = new(12, a.Work, "NA", 27, balanced, lineWallet, legal, 13, true, quotedSku), ConsumerAuthorizations = [] };
        var fundedLine = zero with { Paid = 1, ConsumerAuthorizations = [new(a, pool, 1, 2700, legal, balanced, lineWallet, 13, quotedSku)] };
        string unchanged = JsonSerializer.Serialize(lineWallet.Snapshot());
        lineWallet.ValidateAndAuthorizeLines(lineState, [unknown], a.Work, 12, 13, legal);
        lineWallet.ValidateAndAuthorizeLines(lineState, [zero], a.Work, 12, 13, legal);
        Require(unknown.Paid == 1 && JsonSerializer.Serialize(lineWallet.Snapshot()) == unchanged);
        lineState.Regions["EU"].Awards[a.Work] = balanced with { };
        Reject(() => lineWallet.ValidateAndAuthorizeLines(lineState, [unknown], a.Work, 12, 13, legal));
        Reject(() => lineWallet.ValidateAndAuthorizeLines(lineState, [fundedLine, unknown], a.Work, 12, 13, legal));
        Require(JsonSerializer.Serialize(lineWallet.Snapshot()) == unchanged);
        lineState.Regions["EU"].Awards[a.Work] = balanced;
        var euKey = a with { Region = "EU" };
        var euFunded = unknown with { ConsumerSource = unknown.ConsumerSource with { OpeningProven = true },
            ConsumerAuthorizations = [new(euKey, euPool, 1, 2700, legal, balanced, lineWallet, 13, quotedSku)] };
        Reject(() => lineWallet.ValidateAndAuthorizeLines(lineState,
            [fundedLine with { ConsumerAuthorizations = euFunded.ConsumerAuthorizations },
             euFunded with { ConsumerAuthorizations = fundedLine.ConsumerAuthorizations }], a.Work, 12, 13, legal));
        Require(JsonSerializer.Serialize(lineWallet.Snapshot()) == unchanged);
        var wrongSku = fundedLine.ConsumerAuthorizations[0] with { Sku = quotedSku with { ModelId = "wrong" } };
        Reject(() => lineWallet.ValidateAndAuthorizeLines(lineState,
            [euFunded, fundedLine with { ConsumerAuthorizations = [wrongSku] }], a.Work, 12, 13, legal));
        Require(JsonSerializer.Serialize(lineWallet.Snapshot()) == unchanged);
        var controlState = new ConsumerChoiceState { LastMonth = 11, Regions = lineState.Regions };
        var controlWallet = controlState.OpenSettlementMonth(12);
        controlState.LastMonth = 12;
        controlWallet.OpenPool(pool, funding);
        controlWallet.OpenPool(euPool, funding);
        GameTradeLine Rebind(GameTradeLine line) => line with { ConsumerSource = line.ConsumerSource with { Wallet = controlWallet },
            ConsumerAuthorizations = line.ConsumerAuthorizations.Select(slice => slice with { Wallet = controlWallet }).ToArray() };
        controlWallet.ValidateAndAuthorizeLines(controlState, [Rebind(fundedLine), Rebind(euFunded)], a.Work, 12, 13, legal);
        var controlSnapshot = controlWallet.Snapshot();
        Require(controlSnapshot.Authorizations.Length == 2);
        foreach (string area in new[] { "NA", "EU" })
        {
            var heldPool = controlSnapshot.Pools.Single(saved => saved.Pool.Region == area);
            Require(heldPool.HeldCents == 2700 && heldPool.AvailableCents == 24300);
        }
        lineWallet.ValidateAndAuthorizeLines(lineState, [fundedLine, unknown], a.Work, 12, 13, legal);
        Require(lineWallet.Snapshot().Authorizations.Single().Purchase == a);

        static GameTradeLine Line(string area, int paid) => new(new(Platform.PC, false, IndustryMedium.Digital), area,
            GameTradeRoute.DirectDigital, null, null, 0, 0, paid, 0, 0, 0, 0, 27, paid * 27, 0, 0, 0, paid * 27);
        var voucher = new WorldEconomy.VoucherId(13, "rival/1", "title-direct", "work", 22);
        var da = new ConsumerDelivery(13, "delivery-a", 5, 1, 13500, 2700, 1);
        var db = new ConsumerDelivery(13, "delivery-b", 4, 0, 10800, 0, 1);
        Require(!ledger.TryAuthorize(a with { Slice = "over-ticket-cap" }, pool, 1, 27000));
        Require(ledger.TryAuthorize(a, pool, 6, 2700));
        Require(ledger.TryAuthorize(b, pool, 4, 2700));
        Require(!ledger.TryAuthorize(a with { Slice = "overdraw" }, pool, 1, 2700));
        Reject(() => ledger.Capture(a, da, null));
        var capture = ledger.Capture(a, da, voucher);
        Require(ledger.HasCapture(a));
        Require(!ledger.TryAuthorize(a, pool, 6, 2700));
        Require(ledger.Capture(a, da, voucher) == capture);
        Reject(() => ledger.Capture(b, db with { DeliveryId = da.DeliveryId }, voucher));
        ledger.Capture(b, db, voucher);
        Require(ledger.MatchesVoucher(voucher, 8, 21600));
        Require(!ledger.MatchesVoucher(voucher, 4, 10800));
        Require(!ledger.MatchesVoucher(voucher, 8, 21599));
        var empty = a with { Slice = "empty" };
        Require(ledger.TryAuthorize(empty, pool, 1, 2700));
        ledger.Release(empty);
        ledger.Release(empty);
        Require(!ledger.TryAuthorize(empty, pool, 1, 2700));
        var beforeFullReturn = ledger.Snapshot();
        var full = a with { Slice = "full-return" };
        Require(ledger.TryAuthorize(full, pool, 1, 2700));
        var fullReturn = new ConsumerDelivery(13, "delivery-return", 1, 1, 2700, 2700, 1);
        var zeroVoucher = voucher with { Line = 23 };
        fullReturn = fullReturn with { PostedSource = zeroVoucher };
        var beforeMisbind = JsonSerializer.Serialize(ledger.Snapshot());
        Reject(() => ledger.Capture(full, fullReturn, voucher));
        Require(JsonSerializer.Serialize(ledger.Snapshot()) == beforeMisbind);
        ledger.Capture(full, fullReturn, zeroVoucher);
        var withoutVoucher = ConsumerSettlementLedger.Restore(ledger.Snapshot());
        Require(withoutVoucher.Capture(full, fullReturn, zeroVoucher).Voucher == zeroVoucher);
        Require(!ledger.MatchesVoucher(zeroVoucher, 0, 0));
        var snapshot = ledger.Snapshot();
        Require(snapshot.Version == 1);
        var physical = b with { Route = "directPhysical" };
        var physicalLedger = new ConsumerSettlementLedger();
        physicalLedger.OpenPool(pool, funding);
        Require(physicalLedger.TryAuthorize(a, pool, 2, 2700));
        Require(physicalLedger.TryAuthorize(physical, pool, 2, 2700));
        var physicalDelivery = new ConsumerDelivery(13, "physical-delivery", 2, 1, 5400, 2700, 1);
        physicalLedger.Capture(a, new(13, "digital-delivery", 2, 0, 5400, 0, 1), voucher);
        Reject(() => physicalLedger.Capture(physical, physicalDelivery, voucher));
        physicalLedger.Capture(physical, physicalDelivery, zeroVoucher);
        var physicalSnapshot = physicalLedger.Snapshot();
        Require(physicalSnapshot.Version == 2);
        Require(ConsumerSettlementLedger.Restore(physicalSnapshot).MatchesVoucher(zeroVoucher, 1, 2700));
        Reject(() => ConsumerSettlementLedger.Restore(physicalSnapshot with { Version = 1 }));
        Reject(() => ConsumerSettlementLedger.Restore(physicalSnapshot with { Captures = physicalSnapshot.Captures.Select(c =>
            c.Purchase == physical ? c with { Voucher = voucher } : c).ToArray() }));
        var json = JsonSerializer.Serialize(snapshot);
        var restored = ConsumerSettlementLedger.Restore(JsonSerializer.Deserialize<ConsumerSettlementSnapshot>(json));
        restored.OpenPool(pool, funding);
        Require(restored.Capture(a, da, voucher) == capture);
        Require(JsonSerializer.Serialize(restored.Snapshot()) == json);
        var state = restored.Read(13).Pools.Single();
        Require(state.OpeningCents == 27000 && state.AvailableCents == 5400 && state.HeldCents == 0);
        Require(restored.Read(13).Captures.Length == 3);
        Require(!restored.TryAuthorize(a with { Slice = "opportunities-exhausted" }, pool, 1, 2700));

        var reverse = new ConsumerSettlementLedger();
        reverse.OpenPool(pool, funding);
        Require(reverse.TryAuthorize(b, pool, 4, 2700));
        Require(reverse.TryAuthorize(a, pool, 6, 2700));
        reverse.Capture(b, db, voucher);
        reverse.Capture(a, da, voucher);
        Require(reverse.MatchesVoucher(voucher, 8, 21600));
        Require(reverse.Read(13).Pools.Single().AvailableCents == 5400);

        var failedBranch = ConsumerSettlementLedger.Restore(beforeFullReturn);
        var retry = a with { Slice = "retry-after-restore" };
        Require(failedBranch.TryAuthorize(retry, pool, 1, 2700));
        Require(failedBranch.Read(13).Pools.Single().AvailableCents == 2700);
        var rollback = ConsumerSettlementLedger.Restore(beforeFullReturn);
        rollback.OpenPool(pool, funding);
        Require(rollback.Read(13).Pools.Single().AvailableCents == 5400);
        Require(rollback.TryAuthorize(retry, pool, 1, 2700));
        rollback.Release(retry);
        Require(rollback.Read(13).Pools.Single().AvailableCents == 5400);
        rollback.SealThrough(12);
        var sealedLedger = ConsumerSettlementLedger.Restore(rollback.Snapshot());
        Require(!sealedLedger.TryAuthorize(a with { Slice = "after-seal" }, pool, 1, 2700));
        var savedPool = snapshot.Pools.Single();
        foreach (string kind in new[] { "release", "capture" })
        {
            int index = Array.FindIndex(savedPool.Events, ev => ev.Kind == kind);
            ConsumerBudgetEvent[] duplicated = [..savedPool.Events.Take(index + 1),
                savedPool.Events[index], ..savedPool.Events.Skip(index + 1)];
            var repeated = savedPool with { Events = duplicated };
            Reject(() => ConsumerSettlementLedger.Restore(snapshot with { Pools = [repeated] }));
            var renumbered = savedPool with
            {
                Events = duplicated.Select((ev, i) => ev with { Sequence = i + 1 }).ToArray()
            };
            Reject(() => ConsumerSettlementLedger.Restore(snapshot with { Pools = [renumbered] }));
        }
        var corrupt = savedPool with { AvailableCents = 13500 };
        Reject(() => ConsumerSettlementLedger.Restore(snapshot with { Pools = [corrupt] }));
    }

    internal static void CheckSavedFrame()
    {
        const int month = 12;
        const string region = "NA";
        var market = new ConsumerRegionDemand
        {
            Population = Enumerable.Repeat(100d, ConsumerChoice.CohortCount).ToArray(),
            Opening = [10, 0, 0, 0, 10, 0, 0, 0, 10, 0, 0, 0],
            Funds = [27, 27, 27, 27, 58, 58, 58, 58, 115, 115, 115, 115],
            Returning = [3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            Used = new double[ConsumerChoice.CohortCount], Waiting = new double[ConsumerChoice.CohortCount],
            CheckoutWaiting = new double[ConsumerChoice.CohortCount]
        };
        var frame = new ConsumerChoiceState { LastMonth = month, Regions = new() { [region] = market } };
        string legacyJson = JsonSerializer.Serialize(frame);
        var legacy = JsonSerializer.Deserialize<ConsumerChoiceState>(legacyJson);
        Require(ConsumerChoiceState.Valid(legacy, month) && legacy.Settlement == null);
        Require(legacy.OpenSettlementMonth(month) == null && legacy.Settlement == null);
        Require(JsonSerializer.Serialize(legacy) == legacyJson);
        var next = legacy.OpenSettlementMonth(month + 1);
        var key = new ConsumerPoolKey(month + 1, region, 0);
        var nextFunding = ConsumerSettlementLedger.OpeningFunding(market, 0);
        next.OpenPool(key, nextFunding);
        next.OpenPool(key, nextFunding);
        Require(next.Snapshot().Pools is [{ OpeningCents: 27000 }]);
        Require(next.AffordableUnits(key with { BusinessMonth = month }, 2700) == 0);

        var source = new ConsumerChoiceState
        {
            LastMonth = month - 1,
            Regions = RegionalMarket.Regions.ToDictionary(id => id, _ => market, StringComparer.Ordinal)
        };
        var ledger = source.OpenSettlementMonth(month);
        source.LastMonth = month;
        foreach (string area in RegionalMarket.Regions)
            for (int band = 0; band < ConsumerChoice.IncomeBands; band++)
                ledger.OpenPool(new(month, area, band), ConsumerSettlementLedger.OpeningFunding(market, band));
        string json = JsonSerializer.Serialize(source);
        Require(ConsumerChoiceState.Valid(JsonSerializer.Deserialize<ConsumerChoiceState>(json), month));
        var snapshot = ledger.Snapshot();
        RejectFrame(snapshot with { SealedThrough = month });
        RejectFrame(snapshot with { Pools = snapshot.Pools.Skip(1).ToArray() });
        RejectFrame(snapshot with { Pools = snapshot.Pools.Where(pool => pool.Pool.Region != region).ToArray() }, region);
        var first = snapshot.Pools[0];
        RejectFrame(snapshot with { Pools = [..snapshot.Pools, first with { Pool = first.Pool with { BusinessMonth = month + 1 } }] });
        var forged = first with
        {
            Funding = first.Funding with { OpeningOpportunitiesByTaste = [13m, 0m, 0m, 0m] },
            OpeningCents = 35100, AvailableCents = 35100
        };
        RejectFrame(snapshot with { Pools = [forged, ..snapshot.Pools.Skip(1)] });
        var repriced = first with
        {
            Funding = first.Funding with { FundsPerOpportunityCentsByTaste = [2800L, 2800L, 2800L, 2800L] },
            OpeningCents = 28000, AvailableCents = 28000
        };
        RejectFrame(snapshot with { Pools = [repriced, ..snapshot.Pools.Skip(1)] });
        Require(JsonSerializer.Serialize(source) == json);

        void RejectFrame(ConsumerSettlementSnapshot invalid, string missingRegion = null)
        {
            var raw = System.Text.Json.Nodes.JsonNode.Parse(json).AsObject();
            if (missingRegion != null) Require(raw[nameof(ConsumerChoiceState.Regions)].AsObject().Remove(missingRegion));
            raw[nameof(ConsumerChoiceState.SettlementSnapshot)] = JsonSerializer.SerializeToNode(invalid);
            var detached = JsonSerializer.Deserialize<ConsumerChoiceState>(raw.ToJsonString());
            try { GameManager.ValidateIndustryLifecycle(new IndustryCampaignData { ConsumerChoice = detached }, month); }
            catch (JsonException ex) when (ex.Message == "Invalid consumer choice state") { return; }
            throw new InvalidOperationException("Consumer lifecycle accepted an invalid settlement frame");
        }
    }

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Consumer settlement draft probe failed");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("Consumer settlement draft accepted invalid evidence");
    }
}
#endif
