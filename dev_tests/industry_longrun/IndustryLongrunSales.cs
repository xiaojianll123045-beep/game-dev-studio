#if DEBUG
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

public partial class IndustryLongrun
{
    // Kept only across one call to the real month close. Holding these references preserves
    // receipts appended to an account that is subsequently delisted or removed in that close.
    private sealed record SaleBook(string Work, string Actor, string OwnerGroup, string Location, GameSalesAccount Account,
        int Month, GameSalesReceipt[] Existing, RegionalGameSalesReceipt ExistingRegional);
    private sealed record ObservedGameTrade(string Id, string Work, string Region, string OwnerGroup, long? PaidUnits,
        long? RefundUnits, double? NetAmount, double? PublisherNet, string Source, bool ExternalBuyerVerified = false,
        long? BookedUnits = null, double? BookedGross = null);
    private sealed record GameTradeObservation(ObservedGameTrade[] Rows, bool Complete, string[] Limitations,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string BuyerCaptureEvidence = null);

    private readonly Dictionary<ConsumerPoolKey, ConsumerOpeningFunding> buyerOpenings = new();
    private readonly List<GameManager.ConsumerPostingObservation> buyerPostings = new();
    private bool buyerHooks;
    private SaleBook[] buyerClosingBooks;
    private int buyerExportedThrough;

    private SaleBook[] CaptureGameSaleBooks(int month)
    {
        if (!buyerHooks) {
            Require(game.ConsumerOpeningObserved == null && game.ConsumerPostingObserved == null,
                "buyer evidence observers already bound");
            game.ConsumerOpeningObserved = (key, funding) => buyerOpenings.Add(key, funding);
            game.ConsumerPostingObserved = posting => buyerPostings.Add(posting);
            buyerHooks = true;
        }
        var books = ReadGameSaleBooks(month, true);
        if (month > game.Kernel.Month) buyerClosingBooks = books;
        return books;
    }

    private string ExportBuyerCapture(int month)
    {
        // Export raw native wallet prefixes and independent observations. Pending postings
        // leave this process on the successful business close, before a possible segment exit.
        var wallet = game.GameConsumers.Settlement;
        var saved = wallet?.Snapshot();
        var pools = saved?.Pools.Where(p => p.Pool.BusinessMonth == month || p.Pool.BusinessMonth == month - 1).ToArray();
        var poolKeys = pools?.Select(p => p.Pool).ToHashSet();
        var snapshot = saved == null ? null : new ConsumerSettlementSnapshot(saved.Version, pools,
            saved.Authorizations.Where(p => poolKeys.Contains(p.Pool)).ToArray(),
            saved.Captures.Where(p => poolKeys.Contains(p.Pool)).ToArray(), saved.SealedThrough);
        var openings = buyerOpenings.OrderBy(e => e.Key.BusinessMonth).ThenBy(e => e.Key.Region, StringComparer.Ordinal)
            .ThenBy(e => e.Key.IncomeBand).Select(e => new { pool = e.Key, funding = e.Value }).ToArray();
        var postings = buyerPostings.OrderBy(p => p.Voucher.Close).ThenBy(p => p.Voucher.Line).ToArray();
        var journal = game.ConsumerCheckoutPublishedProbe(month)
            .Where(v => v.Id.Business == "title-direct" && v.Entry is WorldEconomy.Sale sale && sale.Product == WorldEconomy.Product.Games)
            .Select(v => {
                var sale = (WorldEconomy.Sale)v.Entry;
                return new { id = v.Id, region = v.Area.ToString(), product = "Games", sale.Units, sale.Gross, sale.TicketPrice,
                    sale.PriceItem, sale.Intermediate,
                    sale.UnclassifiedFinalUse, sale.CountsAsFinalConsumption };
            }).ToArray();
        string wire = System.Text.Json.JsonSerializer.Serialize(new { version = 2, accountingMonth = month,
            coverage = new { route = "directDigital+directPhysical", immediateRefunds = true, delayedRefunds = false, fullSector = false },
            openings, postings, snapshot, journal }, Json);
        buyerOpenings.Clear();
        buyerPostings.Clear();
        buyerExportedThrough = month;
        return wire;
    }

    private SaleBook[] ReadGameSaleBooks(int month, bool capturePrior)
    {
        var state = World;
        var active = state.Population.Active;
        var byId = active.ToLookup(company => company.Id);
        var byName = active.ToLookup(company => company.Name, StringComparer.Ordinal);
        var knownRivals = Rivals.Studios.ToLookup(s => s.Name, StringComparer.Ordinal);
        var books = new List<SaleBook>();
        string Seller(string name)
        {
            if (string.IsNullOrEmpty(name)) return "unknown";
            if (knownRivals[name].Any(game.ControlsCorporateStudio)) return "affiliated";
            var company = byName[name].SingleOrDefault();
            if (company == null)
            {
                // A historical seller's current chain is no longer represented in the active register.
                return "unknown";
            }
            var seen = new HashSet<int>();
            while (seen.Add(company.Id))
            {
                if (company.Id == 0 || company.ParentId == 0) return "affiliated";
                if (company.ParentId < 0) return "independent";
                company = byId[company.ParentId].SingleOrDefault();
                if (company == null) break;
                if (knownRivals[company.Name].Any(game.ControlsCorporateStudio)) return "affiliated";
            }
            return "unknown";
        }
        void Add(string work, string actor, string group, string location, GameSalesAccount account)
        {
            if (account == null) return;
            books.Add(new(work, actor, group, location, account, month,
                capturePrior ? account.Receipts.Where(receipt => receipt.Month == month).ToArray() : [],
                capturePrior ? account.RegionalReceipts.LastOrDefault(receipt => receipt.Month == month) : null));
        }
        // ExistingDesktopId does not allocate a replay identity. Mirror the pure part of InfluenceStudioId
        // instead of invoking a getter that can populate its production identity cache.
        static string RivalPrefix(AIStudio studio)
        {
            string input = studio.FoundedMonth.ToString(CultureInfo.InvariantCulture) + ":" + IndustryReplay.StudioKey(studio.Name);
            return "studio:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)).AsSpan(0, 16));
        }
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        foreach (var title in dev.Projects.Concat(dev.CompletedProjects).Distinct<GameProject>(ReferenceEqualityComparer.Instance))
            Add(title.ExistingDesktopId, "player", "player", "player", title.Market);
        foreach (var studio in Rivals.Studios)
        {
            string owner = Seller(studio.Name), prefix = RivalPrefix(studio), actor = IndustryReplay.StudioKey(studio.Name);
            for (int i = 0; i < studio.Releases.Count; i++)
            {
                var title = studio.Releases[i];
                long serial = title.WorkSerial > 0 ? title.WorkSerial : studio.Releases.IndexOf(title) + 1L;
                Add(FormattableString.Invariant($"{prefix}/{serial}"), actor, owner, "rival", title.MarketSales?.Account);
            }
            foreach (var (serial, title) in studio.DelistedSales)
                Add(FormattableString.Invariant($"{prefix}/{serial}"), actor, owner, "delisted", title.Sales?.Account);
        }
        foreach (var (work, entry) in state.ArchivedOriginalSales ?? [])
            Add(work, IndustryReplay.StudioKey(entry.Publisher), Seller(entry.Publisher), "archived", entry.Terms?.Account);
        foreach (var (work, entry) in state.Population.StudioSales ?? [])
            Add(work, IndustryReplay.StudioKey(entry.Studio), Seller(entry.Studio), "regional-history", entry.Terms?.Account);
        if (game.OfficeLedger is { } office)
            foreach (var firm in office.Firms.Values)
                if (firm.Projects != null)
                    foreach (var title in firm.Projects.Values)
                        Add(title.MarketId, title.Owner, "unknown", "office", title.Market);
        return books.ToArray();
    }

    private GameTradeObservation ObserveGameTrades(int month, SaleBook[] beforeSales)
    {
        var observed = ObserveGameTrades(month, beforeSales, ReadGameSaleBooks(month, false), World.Economy?.Published);
        // The intervening action-window observations use month - 1, never drain hooks.
        return buyerHooks && beforeSales != null && game.Kernel.Month == month && month > buyerExportedThrough &&
            ReferenceEquals(beforeSales, buyerClosingBooks) ? observed with { BuyerCaptureEvidence = ExportBuyerCapture(month) } : observed;
    }

    private static GameTradeObservation ObserveGameTrades(int month, SaleBook[] beforeSales, SaleBook[] after,
        WorldEconomy.MonthClose published)
    {
        var rows = new List<ObservedGameTrade>();
        var limitations = new SortedSet<string>(StringComparer.Ordinal)
        {
            "consumerReceiptsDoNotIdentifyExternalBuyer",
            "transientAccountsWithoutItemizedTitleDirectVouchersRemainUnobserved",
            "laterRefundsNotLinkedToTheOriginalPurchase"
        };
        if (beforeSales == null || beforeSales.Any(book => book.Month != month))
        {
            limitations.Add("missingOrMismatchedOpeningObservation");
            return new([], false, limitations.ToArray());
        }
        var priorIndex = beforeSales.ToLookup(book => book.Work, StringComparer.Ordinal);
        var finalIndex = after.ToLookup(book => book.Work, StringComparer.Ordinal);
        var all = beforeSales.Concat(after).ToArray();
        if (all.Any(book => string.IsNullOrEmpty(book.Work))) limitations.Add("unidentifiedWorkExcluded");
        var reusedAccounts = all.GroupBy(book => book.Account, ReferenceEqualityComparer.Instance)
            .Where(g => g.Select(book => book.Work).Distinct(StringComparer.Ordinal).Count() > 1)
            .SelectMany(g => g.Select(book => book.Work)).ToHashSet(StringComparer.Ordinal);
        foreach (var work in all.Select(book => book.Work).Where(work => !string.IsNullOrEmpty(work))
            .Distinct(StringComparer.Ordinal).OrderBy(work => work, StringComparer.Ordinal))
        {
            var prior = priorIndex[work].ToArray();
            var final = finalIndex[work].ToArray();
            var views = prior.Concat(final).ToArray();
            string group = views.Select(book => book.OwnerGroup).Distinct(StringComparer.Ordinal).Count() == 1
                ? views[0].OwnerGroup : "unknown";
            var receipts = views.SelectMany(book => book.Account.Receipts.Where(r => r.Month == month))
                .Distinct<GameSalesReceipt>(ReferenceEqualityComparer.Instance).ToArray();
            var regional = views.SelectMany(book => book.Account.RegionalReceipts.Where(r => r.Month == month))
                .Distinct<RegionalGameSalesReceipt>(ReferenceEqualityComparer.Instance).ToArray();
            if (receipts.Length == 0 && regional.Length == 0) continue;
            string location = string.Join("+", views.Select(book => book.Location).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal));
            if (group == "unknown") limitations.Add("sellerControlAtSettlementUnknown");
            if (reusedAccounts.Contains(work) || receipts.Length > 1 || regional.Length > 1)
            {
                // No immutable production receipt ID exists to reconcile duplicate/cloned account copies.
                // Do not assume distinct references or matching totals imply separate transactions.
                limitations.Add("ambiguousAccountOrReceiptIdentity");
                Add("ambiguous", null, null, null, null, null, location);
                continue;
            }
            if (receipts.SingleOrDefault() is { } receipt && !prior.SelectMany(book => book.Existing).Any(old => ReferenceEquals(old, receipt)))
            {
                if (receipt.Trade is { } trade && receipt.Pricing?.Model == PriceModel.BuyToPlay)
                {
                    foreach (var area in trade.Lines.Where(line => line.Paid > 0 || line.Refunds > 0)
                        .GroupBy(line => line.Region, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
                    {
                        if (area.Any(line => !double.IsFinite(line.Price) || line.Price < 0 || line.Paid < 0 || line.Refunds < 0))
                        {
                            limitations.Add("invalidTradeLine");
                            Add("trade", area.Key, null, null, null, null, location);
                            continue;
                        }
                        var charged = area.Where(line => line.Price > 0).ToArray();
                        double spend = charged.Sum(line => GameTradeMath.Money(line.Paid * line.Price));
                        long paid = charged.Where(line => GameTradeMath.Money(line.Paid * line.Price) > 0).Sum(line => (long)line.Paid);
                        long refunds = charged.Sum(line => (long)line.Refunds);
                        // Paid is already net of refunds. Do not deduct them a second time. Retail taxes and
                        // seller channel charges do not reduce the amount actually spent by the customer.
                        // Per-region seller payout is not recorded after account-level deductions.
                        double? publisher = trade.Lines.All(line => line.Region == area.Key) && float.IsFinite(receipt.Net) ? receipt.Net : null;
                        if (paid > 0 || refunds > 0) Add("trade", area.Key, paid, refunds, spend, publisher, location);
                    }
                }
                else if ((receipt.Units != 0 || receipt.Refunds != 0 || receipt.Gross != 0) && receipt.Pricing?.Model != PriceModel.Free)
                {
                    limitations.Add("receiptWithoutPaidTradeLines");
                    Add("unitemized", null, null, null, null, float.IsFinite(receipt.Net) ? receipt.Net : null, location);
                }
            }
            if (regional.SingleOrDefault() is { } receiptRegional && !prior.Any(book => ReferenceEquals(book.ExistingRegional, receiptRegional)))
            {
                var previous = prior.Where(book => book.ExistingRegional != null).Select(book => book.ExistingRegional)
                    .Distinct<RegionalGameSalesReceipt>(ReferenceEqualityComparer.Instance).ToArray();
                if (previous.Length > 1)
                {
                    limitations.Add("ambiguousRegionalOpeningBalance");
                    Add("regional", null, null, null, null, null, location);
                    continue;
                }
                var starting = previous.SingleOrDefault();
                double gross = receiptRegional.Gross - (starting?.Gross ?? 0);
                double publisher = (double)receiptRegional.Net - (starting?.Net ?? 0);
                if (receiptRegional.Units != (starting?.Units ?? 0) || gross != 0 || publisher != 0)
                {
                    // Distribution aggregates regular and gray orders. Gross proves value was booked but does
                    // not allocate it to individual copies/regions or attest their refund history.
                    limitations.Add("regionalAggregateHasNoPerCopyPriceRegionOrRefundBreakdown");
                    Add("regional", null, null, null, null, double.IsFinite(publisher) ? publisher : null, location,
                        (long)receiptRegional.Units - (starting?.Units ?? 0), double.IsFinite(gross) ? gross : null);
                }
            }

            void Add(string kind, string region, long? paid, long? refund, double? spend, double? publisher, string source,
                long? bookedUnits = null, double? bookedGross = null)
            {
                string id = FormattableString.Invariant($"{month}:{work.Length}:{work}:{kind}:{region}");
                rows.Add(new(id, work, region, group, paid, refund, spend, publisher, kind + ":" + source,
                    BookedUnits: bookedUnits, BookedGross: bookedGross));
            }
        }
        ReconcilePublishedGameTrades(month, published, all, rows, limitations);
        return new(rows.OrderBy(row => row.Id, StringComparer.Ordinal).ToArray(), false, limitations.ToArray());
    }

    private static void ReconcilePublishedGameTrades(int month, WorldEconomy.MonthClose close, SaleBook[] books,
        List<ObservedGameTrade> rows, SortedSet<string> limitations)
    {
        if (close == null || close.Next.Closed != month || close.Applied.IsDefault)
        {
            limitations.Add("noPublishedEconomicCloseForGameTradeReconciliation");
            return;
        }
        var byWork = books.ToLookup(b => b.Work, StringComparer.Ordinal);
        var detailed = rows.Where(row => row.Source.StartsWith("trade:", StringComparison.Ordinal))
            .ToLookup(row => (row.Work, row.Region));
        var claims = close.Applied.Where(v => v.Id.Close == month && v.Id.Business == "title-direct" &&
                !string.IsNullOrEmpty(v.Id.Document) && !string.IsNullOrEmpty(v.Id.Actor) &&
                v.Entry is WorldEconomy.Sale sale && sale.Product == WorldEconomy.Product.Games &&
                sale.CountsAsFinalConsumption && sale.TicketPrice is > 0 && sale.Units > 0 && sale.Gross > 0 &&
                IsItemizedGameVoucher(sale.PriceItem, v.Id.Actor, v.Id.Document))
            .ToArray();
        var ids = claims.ToLookup(v => v.Id);
        foreach (var bucket in claims.GroupBy(v => (Work: v.Id.Document, Region: v.Area.ToString())))
        {
            var actors = bucket.Select(v => v.Id.Actor).Distinct(StringComparer.Ordinal).ToArray();
            var views = byWork[bucket.Key.Work].ToArray();
            if (actors.Length != 1 || bucket.Any(v => ids[v.Id].Count() != 1) || views.Any(b => b.Actor != actors[0]))
            {
                limitations.Add("ambiguousPublishedGameVoucherIdentity");
                continue;
            }
            var sales = bucket.Select(v => (WorldEconomy.Sale)v.Entry).ToArray();
            long paid = sales.Sum(s => s.Units);
            decimal spend = sales.Sum(s => s.Gross);
            var existing = detailed[bucket.Key].ToArray();
            if (existing.Length != 0)
            {
                // Same Close + Actor + Document + Area: receipts take precedence. Do not top up a
                // mismatch; timing, refunds and hidden overlap cannot be resolved by subtraction.
                if (existing.Length != 1 || existing[0].PaidUnits != paid ||
                    existing[0].NetAmount is not double amount || (decimal)GameTradeMath.Money(amount) != spend)
                    limitations.Add("gameVoucherDoesNotMatchDetailedReceipt");
                continue;
            }
            if (views.Any(b => b.Existing.Length != 0))
            {
                limitations.Add("gameVoucherMayIncludePreObservationReceipt");
                continue;
            }
            var owners = views.Select(b => b.OwnerGroup).Distinct(StringComparer.Ordinal).ToArray();
            string owner = owners.Length == 1 ? owners[0] : actors[0] == "player" && owners.Length == 0 ? "player" : "unknown";
            if (owner == "unknown") limitations.Add("sellerControlAtSettlementUnknown");
            limitations.Add("publishedGameVoucherHasNoRefundCountOrPublisherPayout");
            string work = bucket.Key.Work, region = bucket.Key.Region, actor = actors[0];
            string id = FormattableString.Invariant($"{month}:{work.Length}:{work}:voucher:{actor.Length}:{actor}:{region}");
            rows.Add(new(id, work, region, owner, paid, null, (double)spend, null, "voucher:title-direct"));
        }
    }

    // Controlled inputs from the real boundary types. This checks the exact observer used by
    // longrun, not a second implementation and not a reproduction of the liquidation process.
    internal static void DebugGameTradeReconciliation()
    {
        const int month = 18;
        const string actor = "rival/3", work = "studio:test/4";
        const string ambiguous = "studio:test/5", free = "studio:test/6", regional = "studio:test/7";
        const string zero = "studio:test/8", unsegmented = "studio:test/9";
        const string nolines = "studio:test/10";
        const WorldEconomy.Area area = WorldEconomy.Area.NA;
        const WorldEconomy.Product product = WorldEconomy.Product.Games;
        var sku = new GameTradeSku(Platform.PC, false, IndustryMedium.Digital);
        var line = GameTradeMath.Settle(sku, "NA", default, "test-store", null, 0, 0,
            paid: 3, piracy: 7, refunds: 2, used: 4, stockout: 13, price: 10,
            revenueShare: 1, deliveryRate: 0, deliveryPerCopy: 0);
        WorldEconomy.Voucher Item(int id, string seller, string document, bool freeUse = false,
            decimal gross = 30, decimal price = 10, string business = "title-direct", bool aggregate = false) =>
            new(new(month, seller, business, document, id), area,
                new WorldEconomy.Sale(product, 18, 3, gross)
                {
                    UnclassifiedFinalUse = freeUse, TicketPrice = price,
                    PriceItem = aggregate ? WorldEconomy.RegionalEconometrics.Key("Games", seller, document, "PC", "unsegmented") :
                        WorldEconomy.RegionalEconometrics.Key("Games", seller, document, "PC", null, "Digital",
                            line.Route.ToString(), null, "0", null, "test-store", null, null)
                });
        WorldEconomy.MonthClose Close(params WorldEconomy.Voucher[] vouchers) =>
            new(new(1980, month, 1, []), [], [], [.. vouchers], []);
        static void Check(bool condition, string detail)
        {
            if (!condition) throw new InvalidOperationException("Game trade reconciliation: " + detail);
        }

        var direct = Item(1, actor, work);
        var missing = ObserveGameTrades(month, [], [], Close(direct));
        Check(missing.Rows is [{ Source: "voucher:title-direct", PaidUnits: 3, NetAmount: 30,
            RefundUnits: null, PublisherNet: null, OwnerGroup: "unknown", ExternalBuyerVerified: false }]
            && !missing.Complete, "a launch account missing from both boundaries must add one row, without inferring refunds from 18 orders");

        var receipt = new GameSalesReceipt(month, 0, 1, 1, 1, 0, 1, 1, 1, 1,
            line.Units, line.Gross, (float)line.Net, null, 0, line.Refunds)
        {
            Trade = new([line], [], 0, 0), Pricing = new(PriceModel.BuyToPlay, 10, 10, 10, 0, 0, 0, 0)
        };
        var account = new GameSalesAccount();
        account.Receipts.Add(receipt);
        var removed = new SaleBook(work, actor, "independent", "rival", account, month, [], null);
        var retained = ObserveGameTrades(month, [removed], [], Close(direct));
        Check(retained.Rows is [{ Source: "trade:rival", PaidUnits: 3, RefundUnits: 2, NetAmount: 30,
            OwnerGroup: "independent" }] && !retained.Limitations.Contains("gameVoucherDoesNotMatchDetailedReceipt"),
            "a retained reference must count the trade once, excluding piracy, used copies, stockouts and refunded copies");
        var before = ObserveGameTrades(month, [removed with { Existing = [receipt] }], [removed], Close(direct));
        Check(before.Rows.Length == 0 && before.Limitations.Contains("gameVoucherMayIncludePreObservationReceipt"),
            "a receipt already present at opening cannot be restored as a new voucher sale");

        var regionalAccount = new GameSalesAccount();
        regionalAccount.RegionalReceipts.Add(new(month, 3, 30, 20));
        var regionalBook = new SaleBook(regional, actor, "independent", "rival", regionalAccount, month, [], null);
        var excluded = ObserveGameTrades(month, [], [regionalBook], Close(
            Item(2, actor, ambiguous), Item(3, "rival/99", ambiguous), Item(4, actor, free, freeUse: true),
            Item(5, actor, zero, gross: 0), Item(6, actor, unsegmented, aggregate: true),
            Item(7, actor, regional, business: "sale"), Item(8, actor, nolines, price: 0)));
        Check(excluded.Limitations.Contains("ambiguousPublishedGameVoucherIdentity") &&
            excluded.Rows is [{ PaidUnits: null, RefundUnits: null, NetAmount: null, BookedUnits: 3, BookedGross: 30 }] &&
            excluded.Rows[0].Work == regional, "conflicting actors, free, zero, unsegmented and regional economic entries must not become paid rows");
    }

    private static bool IsItemizedGameVoucher(string item, string actor, string work)
    {
        // Itemized trade has 13 length-prefixed parts. The aggregate fallback has five, with
        // unsegmented as its last part. Parsing lengths prevents a name containing separators
        // or the word unsegmented from being misclassified.
        string prefix = WorldEconomy.RegionalEconometrics.Key("Games", actor, work);
        if (item == null || !item.StartsWith(prefix, StringComparison.Ordinal)) return false;
        ReadOnlySpan<char> rest = item.AsSpan(prefix.Length);
        for (int part = 0; part < 10; part++)
        {
            int colon = rest.IndexOf(':');
            if (colon <= 0) return false;
            if (rest[..colon].SequenceEqual("-")) rest = rest[(colon + 1)..];
            else
            {
                if (!int.TryParse(rest[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out int size) ||
                    size > rest.Length - colon - 1) return false;
                rest = rest[(colon + 1 + size)..];
            }
        }
        return rest.IsEmpty;
    }
}
#endif
