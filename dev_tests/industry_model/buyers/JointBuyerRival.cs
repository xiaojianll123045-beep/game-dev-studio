#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

public partial class JointCareer
{
    private async Task Probebuyersai()
    {
        await Open("buyers-ai-opening");
        for (int month = 1; month <= 11; month++) await Step(month);
        string state = State(), slot = Checkpoint("buyers-ai-opening");
        var forward = await BuyerRivalBranch(slot, state, false, false);
        var expensive = await BuyerRivalBranch(slot, state, true, false);
        var reversed = await BuyerRivalBranch(slot, state, false, true);
        BuyerRivalCompareWorld(12, forward.Month12, reversed.Month12);
        BuyerRivalCompareWorld(13, forward.Month13, reversed.Month13);
        var (f, e, r) = (forward.Trade, expensive.Trade, reversed.Trade);
        Check(f.Region == e.Region && f.Region == r.Region && f.Rival.Owner == e.Rival.Owner &&
            f.Rival.Owner == r.Rival.Owner, "comparison changed region or AI owner");
        Check(f.Player.Bands.All(value => value > 0) && f.Rival.Bands.All(value => value > 0),
            "same-region baseline should produce commercial copies for all three income bands on both titles");
        Check(RivalClose(e.Player.Price, f.Player.Price) && e.Rival.Price > f.Rival.Price &&
            e.Rival.Bands[0] == 0 && e.Rival.Bands[1] > 0 && e.Rival.Bands[2] > 0 &&
            e.Player.Bands[0] > f.Player.Bands[0] && e.Rival.Bands.Sum() < f.Rival.Bands.Sum(),
            "AI ticket price should cross the first budget band and substitute toward the unchanged player title");
        Check(RivalSame(f.Player, r.Player) && RivalSame(f.Rival, r.Rival) &&
            f.HoldingDelta.Zip(r.HoldingDelta, RivalClose).All(equal => equal),
            "exchanging real booking order changed the shared opening allocation, deliveries, seller cash, or possession");
        Log("buyer-ai-comparison", new { forward = f, expensive = e, reversed = r });
    }

    private sealed record BuyerRivalSeller(string Owner, string Product, double Price, double[] Bands, double[] Reserved,
        int Paid, long RemainingStock, double Gross, double Net, double Cash);
    private sealed record BuyerRivalResult(string Region, BuyerRivalSeller Player, BuyerRivalSeller Rival,
        double[] HoldingDelta, double[] Opportunities, double[] Funds);

    private static bool RivalClose(double a, double b) => Math.Abs(a - b) <= 1e-6 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));
    private static bool RivalSame(BuyerRivalSeller a, BuyerRivalSeller b) => a.Owner == b.Owner && a.Product == b.Product &&
        RivalClose(a.Price, b.Price) && a.Bands.Zip(b.Bands, RivalClose).All(equal => equal) &&
        a.Reserved.Zip(b.Reserved, RivalClose).All(equal => equal) && a.Paid == b.Paid && a.RemainingStock == b.RemainingStock &&
        RivalClose(a.Gross, b.Gross) && RivalClose(a.Net, b.Net) && RivalClose(a.Cash, b.Cash);

    private sealed record BuyerRivalBranchResult(BuyerRivalResult Trade, byte[] Month12, byte[] Month13);

    private byte[] BuyerRivalSnapshot(string expected)
    {
        // Use exactly the same serializer and canonical projection as IndustryWorldHash.
        // Reflection keeps the diagnostic outside the production API; do not sort arrays, round numbers, or omit fields here.
        var method = typeof(GameManager).GetMethod("SerializeSaveJson", BindingFlags.Instance | BindingFlags.NonPublic,
            null, [typeof(bool)], null) ?? throw new MissingMethodException("SerializeSaveJson");
        byte[] snapshot = IndustryReplayWorld.Canonical((string)method.Invoke(game, [false]));
        Check(Convert.ToHexString(SHA256.HashData(snapshot)) == expected, "snapshot differs from the recorded production world hash");
        return snapshot;
    }

    private void BuyerRivalCompareWorld(int comparedMonth, byte[] forward, byte[] reverse)
    {
        using var a = JsonDocument.Parse(forward);
        using var b = JsonDocument.Parse(reverse);
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int total = 0;
        Visit(a.RootElement, b.RootElement, "");
        Log("buyer-ai-world-diff", new { comparedMonth, total, groups = counts,
            forward = Convert.ToHexString(SHA256.HashData(forward)), reverse = Convert.ToHexString(SHA256.HashData(reverse)) });

        static string Key(string name) => name.Replace("~", "~0").Replace("/", "~1");
        static string Value(JsonElement node) => node.ValueKind switch
        {
            JsonValueKind.Undefined => "<missing>",
            JsonValueKind.Array => $"<array:{node.GetArrayLength()}>",
            JsonValueKind.Object => $"<object:{node.EnumerateObject().Count()}>",
            _ => node.GetRawText()
        };
        void Visit(JsonElement left, JsonElement right, string path)
        {
            var leftKind = left.ValueKind;
            var rightKind = right.ValueKind;
            if (leftKind == JsonValueKind.Object && rightKind == JsonValueKind.Object)
            {
                var x = left.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                var y = right.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                foreach (string field in x.Keys.Union(y.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
                    Visit(x.GetValueOrDefault(field), y.GetValueOrDefault(field), path + "/" + Key(field));
                return;
            }
            if (leftKind == JsonValueKind.Array && rightKind == JsonValueKind.Array)
            {
                int n = left.GetArrayLength(), m = right.GetArrayLength();
                for (int i = 0; i < Math.Max(n, m); i++)
                    Visit(i < n ? left[i] : default, i < m ? right[i] : default, FormattableString.Invariant($"{path}/{i}"));
                return;
            }
            if (leftKind == rightKind && Value(left) == Value(right)) return;
            total++;
            string group = string.Join("/", path.Split('/').Take(4));
            counts[group] = counts.GetValueOrDefault(group) + 1;
            // Per-group sample keeps logs bounded even if a changed RNG stream reshuffles long arrays.
            if (counts[group] <= 8)
                Log("buyer-ai-world-field", new { comparedMonth, path, forward = Value(left), reverse = Value(right) });
        }
    }

    private async Task<BuyerRivalBranchResult> BuyerRivalBranch(string slot, string state, bool high, bool reverse)
    {
        await Open(high ? "buyers-ai-price" : reverse ? "buyers-ai-reversed" : "buyers-ai-forward", slot, 11);
        State(state);
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        var ai = game.GetNode<CompetitorAI>("CompetitorAI");
        BuyerRivalResult result = null;
        void Book(MonthClosePhase phase)
        {
            int month = game.GameMonth;
            if (phase != MonthClosePhase.MarketOrderFulfillment || month != 12) return;
            const string playerId = "46c4a293df30495a9cab5bf88f2c692a";
            const GameGenre genre = GameGenre.RPG;
            const GameTheme theme = GameTheme.Fantasy;
            const int stock = 20_000_000;
            // Pick an independent operating studio and an installed PC system in a market open to both sellers.
            var match = (from area in RegionalMarket.Regions
                         from studio in ai.OperatingStudios.OrderBy(s => s.Name, StringComparer.Ordinal)
                         let owner = game.GameRegionRivalOwner(studio.Name)
                         where !game.CourtFrozen(studio.Name) && game.ConsumerCompany(studio.Name) != GameManager.PlayerGamePayee &&
                             game.GameRegionAccess("0", area, month) && game.GameRegionAccess(owner, area, month)
                         from cohort in game.GameDeviceCohorts(area, Platform.PC, month)
                         where !string.IsNullOrEmpty(cohort.System) && cohort.Units > 0
                         orderby cohort.Units descending
                         select (Area: area, Studio: studio, Owner: owner, Cohort: cohort)).FirstOrDefault();
            Check(match.Studio != null && match.Owner != "0", "no independent AI distributor with a shared installed PC cohort");
            string region = match.Area;
            var rival = match.Studio;
            double power = game.RegionalNominalPurchasingPower(region);
            double playerPrice = ProductPricing.Round(12 * power);
            double rivalPrice = ProductPricing.Round((high ? 42 : 12) * power);
            GameSalesAccount Account(double price)
            {
                var media = new GameTradeInventory { Mix = GameTradeMix.PhysicalOnly, AutoReorder = false, GenericPcMedium = IndustryMedium.Disk };
                media.MoveStock(game.TradeSkuFor(media, Platform.PC, null, month), stock);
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
            dev.Projects.Add(player);
            dev.CompletedProjects.Add(player);
            game.FixF02RecordGamePublication(player);

            var terms = new StudioTitleSales { Account = Account(rivalPrice), B02DesktopBuild = new(match.Cohort.System, match.Cohort.Major),
                B02RecordedBuild = true, Quality = 85, Review = 85, Lifetime = 36 };
            var release = new AIStudio.AIGameRelease { WorkSerial = ++rival.LastWorkSerial, Name = "Evidence: AI RPG",
                Genre = genre, Theme = theme, Score = 85, ReleaseMonth = month, MarketSales = terms };
            int index = rival.Releases.Count;
            rival.Releases.Add(release);
            string rivalId = CompetitorAI.GetRivalWorkId(rival, release);
            Check(!string.IsNullOrEmpty(rivalId) && rivalId != playerId && !dev.Projects.Any(p => p.ExistingDesktopId == rivalId),
                "AI title incorrectly belongs to the player project list");
            var seller = new StudioGameSeller(game, ai, rival, release, releaseIndex: index);
            var rivalGame = seller.Product();
            game.FixF02RecordGamePublication(rivalGame);
            game.ObserveStudioRelease(rival, release);
            double[] old = ConsumerChoice.RecoverHoldings(game.GameConsumers.Holdings.GetValueOrDefault(region), month);
            // Open the same shelf using whichever seller is first for this branch.
            var firstQuote = reverse ? dev.QuoteSalesMonth(rivalGame, terms.Account, 0, month, seller: seller) :
                dev.QuoteSalesMonth(player, player.Market, 0, month);
            Check(firstQuote.Trade != null && game.GameConsumers.Regions.ContainsKey(region), "shared consumer close did not open");
            var market = game.GameConsumers.Regions[region];
            Check(market.Awards.ContainsKey(playerId) && market.Awards.ContainsKey(rivalId), "both owners must share the same finite regional shelf");
            var playerAward = market.Awards[playerId];
            var rivalAward = market.Awards[rivalId];
            double[] slots = market.Opening.Zip(market.Returning, (fresh, prior) => fresh + prior).ToArray();
            for (int i = 0; i < slots.Length; i++)
            {
                double units = market.Awards.Values.Sum(award => award.Cohorts[i]);
                double cost = market.Awards.Values.Sum(award => award.Cohorts[i] * award.Price);
                Check(units + market.Used[i] + market.Waiting[i] <= slots[i] + 1e-5 && cost <= slots[i] * market.Funds[i] + 1e-5,
                    "region users or currency were allocated once per owner rather than shared");
            }
            decimal walletBefore = rival.Wallet.Available;
            void BookRival() { seller.Advance(month); rival.Releases[index] = seller.Game; }
            if (reverse) { BookRival(); dev.BookSalesMonth(player); }
            else { dev.BookSalesMonth(player); BookRival(); }
            var playerTrade = ReadTrade("0", playerId, player.Market, playerAward, player.Market.Posted?.CashReceived ?? 0);
            string voucherSource = FormattableString.Invariant($"{release.WorkSerial}/{month}");
            var voucher = rival.CashCompany?.CashBook?.Vouchers.SingleOrDefault(v => v.Month == month && v.Kind == StudioCashKind.Sale && v.Source == voucherSource);
            double posted = voucher?.Amount ?? terms.Paid;
            Check(!rival.Audited || voucher is not null, "audited AI studio did not produce its title cash voucher");
            Check(rival.Releases[index].Sales == terms.Account.Receipts.Single().Units,
                "AI studio catalogue did not retain the sale after its real seller advanced");
            double walletDelta = (double)(rival.Wallet.Available - walletBefore);
            Check(posted > 0 && RivalClose(posted, terms.Paid) && Math.Abs(walletDelta - posted) <= Math.Max(1, Math.Abs((double)walletBefore) * 1e-6),
                "AI sale did not pay the independent studio wallet");
            var rivalTrade = ReadTrade(match.Owner, rivalId, terms.Account, rivalAward, posted);
            var holdings = game.GameConsumers.Holdings[region];
            double[] holdingDelta = Enumerable.Range(0, slots.Length).Select(i =>
                holdings.Units[ConsumerChoice.HoldingIndex(genre, i)] - old[ConsumerChoice.HoldingIndex(genre, i)]).ToArray();
            for (int band = 0; band < 3; band++)
                Check(RivalClose(holdingDelta.Skip(band * 4).Take(4).Sum(), playerTrade.Bands[band] + rivalTrade.Bands[band]),
                    "possession change differs from acquired copies attributed to this income band");
            result = new(region, playerTrade, rivalTrade, holdingDelta, slots, (double[])market.Funds.Clone());
            Log("buyer-ai-settled", new { reverse, high, studio = rival.Name, release.WorkSerial, walletDelta,
                system = match.Cohort.System, major = match.Cohort.Major, installed = match.Cohort.Units,
                voucher = voucher?.Source, result });

            BuyerRivalSeller ReadTrade(string owner, string id, GameSalesAccount account, ConsumerAward award, double cash)
            {
                var receipt = account.Receipts.Single();
                var lines = receipt.Trade.Lines;
                int paid = lines.Sum(line => line.Paid);
                double localPaid = lines.Where(line => line.Region == region).Sum(line => ConsumerChoice.AcquiredCopies(line).WalkUp);
                long left = account.TradeInventory.Stock.Sum(row => (long)row.Units) + account.TradeInventory.Dealers.Sum(row => (long)row.Units);
                Check(localPaid > 0 && lines.Where(line => line.Region == region && line.Paid > 0).All(line => RivalClose(line.Price, award.Price)),
                    "actual common-region settlement did not charge the awarded ticket price");
                Check(stock == left + paid && RivalClose(receipt.Gross, lines.Sum(line => line.Gross)) &&
                    receipt.Net > 0 && RivalClose(receipt.Net, cash), "physical copies or cash did not reconcile to receipts");
                return new(owner, id, award.Price, Enumerable.Range(0, 3).Select(band =>
                    localPaid * award.Cohorts.Skip(band * 4).Take(4).Sum() / award.Units).ToArray(),
                    (double[])award.Cohorts.Clone(), paid, left, receipt.Gross, receipt.Net, cash);
            }
        }
        game.StudioMonthPhaseCompleted += Book;
        string closed;
        try { closed = await Step(12); }
        finally { game.StudioMonthPhaseCompleted -= Book; }
        Check(result != null, "AI market test did not execute inside month close");
        if (high) return new(result, null, null);
        var month12 = BuyerRivalSnapshot(closed);
        var month13 = BuyerRivalSnapshot(await Step(13));
        return new(result, month12, month13);
    }
}
#endif
