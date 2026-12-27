using System;
using System.Linq;
using Godot;
using WorldEconomy;

internal static class MarketAdvisor
{
    internal enum Signal { Insufficient, Market, Company, Mixed, NoClearSignal }

    internal readonly record struct Finance(int Month, double Profit, double Income, double Costs, double Other)
    {
        internal static Finance From(IndustryKernelStatement row) => new(row.Month, row.Profit, row.Income,
            row.OperatingExpense + row.Interest + row.Depreciation + row.Development.Amortization + row.Development.Impairment + (double)row.IncomeTax,
            row.DisposalGain + row.InsuranceRecovery);
    }

    internal readonly record struct Market(int Month, long Own, long Rivals)
    {
        internal decimal Total => (decimal)Own + Rivals;
        internal decimal? Share => Own >= 0 && Rivals >= 0 && Total > 0 ? Own / Total : null;
    }

    // The capture ledger preserves original settlement ownership even after a seller exits or is acquired.
    internal static Market? PaidGameSample(ConsumerSettlementEvidence evidence, MonthClose published = null)
    {
        if (evidence?.Captures is not { Length: > 0 } || evidence.AccountingMonth <= 0) return null;
        int month = evidence.AccountingMonth;
        if (published != null && (published.Next.Closed != month || published.Applied.IsDefault)) return null;
        var applied = published?.Applied.ToLookup(row => row.Id);
        // Keep a fixed channel across both months, including saves from before physical checkout coverage.
        var digital = evidence.Captures.Where(row => row.Purchase.Route == "directDigital").ToArray();
        if (digital.Any(row => row.Voucher == null && (row.Delivery.DeliveredUnits != row.Delivery.ImmediateRefundUnits ||
            row.Delivery.GrossCents != row.Delivery.ImmediateRefundCents))) return null;
        var captures = digital.Where(row => row.Voucher != null).ToArray();
        if (captures.Select(row => row.Purchase).Distinct().Count() != captures.Length ||
            captures.Select(row => row.Delivery.DeliveryId).Distinct().Count() != captures.Length) return null;

        long own = 0, rivals = 0;
        foreach (var rows in captures.GroupBy(row => row.Voucher))
        {
            var first = rows.First();
            var voucher = rows.Key;
            int root = first.Delivery.SellerControlRoot;
            if (voucher.Close != month || voucher.Business != "title-direct" || voucher.Line <= 0 || root < 0 ||
                rows.Any(row => row.Delivery.PostedSource != voucher || row.Delivery.AccountingMonth != month ||
                    row.Purchase.Work != voucher.Document || row.Purchase.SellerLegalId != first.Purchase.SellerLegalId ||
                    row.Purchase.Route != first.Purchase.Route || row.Purchase.Region != first.Purchase.Region ||
                    row.Delivery.SellerControlRoot != root || row.Delivery.ImmediateRefundUnits > row.Delivery.DeliveredUnits ||
                    row.Delivery.ImmediateRefundCents > row.Delivery.GrossCents)) return null;
            long units = rows.Sum(row => row.Delivery.DeliveredUnits - row.Delivery.ImmediateRefundUnits);
            long cents = rows.Sum(row => row.Delivery.GrossCents - row.Delivery.ImmediateRefundCents);
            if (applied != null)
            {
                var matches = applied[voucher].ToArray();
                if (matches.Length != 1 || matches[0].Area.ToString() != first.Purchase.Region ||
                    matches[0].Entry is not Sale { Product: Product.Games, CountsAsFinalConsumption: true } sale ||
                    sale.Units != units || sale.Gross != cents / 100m) return null;
            }
            if (units == 0 && cents == 0) continue;
            if (units <= 0 || cents <= 0) return null;
            if (root == 0) own = checked(own + units);
            else rivals = checked(rivals + units);
        }
        return own > 0 || rivals > 0 ? new Market(month, own, rivals) : null;
    }

    internal sealed record Result(Finance Previous, Finance Current, double Revenue, double Cost, double Other,
        double Residual, Market? PreviousMarket, Market? CurrentMarket, Signal Reading, bool MarketMoved, bool ShareMoved, bool CostsMoved);

    internal static bool HasHardwareActivity(Market? previous, Market? current) => previous is { Own: > 0 } || current is { Own: > 0 };

    internal static Result Compare(Finance previous, Finance current, Market? previousMarket, Market? currentMarket)
    {
        if (previous.Month <= 0 || previous.Month >= current.Month ||
            !double.IsFinite(previous.Profit) || !double.IsFinite(current.Profit)) return null;

        double revenue = current.Income - previous.Income;
        double cost = previous.Costs - current.Costs;
        double other = current.Other - previous.Other;
        double residual = current.Profit - previous.Profit - revenue - cost - other;
        if (!double.IsFinite(residual)) return null;

        if (previousMarket?.Month != previous.Month || previousMarket.Value.Own < 0 || previousMarket.Value.Rivals < 0) previousMarket = null;
        if (currentMarket?.Month != current.Month || currentMarket.Value.Own < 0 || currentMarket.Value.Rivals < 0) currentMarket = null;
        if (previousMarket?.Share is not decimal oldShare || currentMarket?.Share is not decimal newShare || current.Month != previous.Month + 1)
            return new(previous, current, revenue, cost, other, residual, previousMarket, currentMarket, Signal.Insufficient, false, false, false);

        // Relative shipment change, percentage-point share change and absolute accounting contribution use distinct units.
        bool marketMoved = Math.Abs(currentMarket.Value.Total - previousMarket.Value.Total) >= previousMarket.Value.Total / 20;
        bool shareMoved = Math.Abs(newShare - oldShare) >= .01m;
        double scale = Math.Max(1, Math.Max(Math.Abs(previous.Income), Math.Abs(current.Income)) / 20);
        bool costsMoved = Math.Abs(cost) >= scale;
        bool companyMoved = shareMoved || costsMoved || Math.Abs(other) >= scale;
        var reading = Math.Abs(residual) >= scale ? Signal.Insufficient : (marketMoved, companyMoved) switch
        {
            (true, true) => Signal.Mixed,
            (true, false) => Signal.Market,
            (false, true) => Signal.Company,
            _ => Signal.NoClearSignal
        };
        return new(previous, current, revenue, cost, other, residual, previousMarket, currentMarket, reading, marketMoved, shareMoved, costsMoved);
    }

#if DEBUG
    internal static void CheckCalculation()
    {
        var previous = new Finance(7, 50, 100, 50, 0);
        var oldMarket = new Market(7, 20, 80);
        var current = new Finance(8, 29, 80, 52, 1);
        var market = Compare(previous, current, oldMarket, new(8, 16, 64));
        Require(market is { Reading: Signal.Market, Revenue: -20, Cost: -2, Other: 1, Residual: 0 });
        var company = Compare(previous, new(8, 40, 100, 60, 0), oldMarket, new(8, 18, 82));
        Require(company is { Reading: Signal.Company, Cost: -10, ShareMoved: true, CostsMoved: true });
        var mixed = Compare(previous, new(8, 45, 80, 35, 0), oldMarket, new(8, 20, 60));
        Require(mixed is { Reading: Signal.Mixed, Revenue: -20, Cost: 15, Residual: 0 });
        var costAndIncomeRise = Compare(previous, new(8, 54, 122, 68, 0), oldMarket, new(8, 20, 80));
        Require(costAndIncomeRise is { Reading: Signal.Company, Revenue: 22, Cost: -18, Residual: 0 });
        var profitFallsDespiteIncome = Compare(previous, new(8, 45, 110, 65, 0), oldMarket, new(8, 20, 80));
        Require(profitFallsDespiteIncome is { Reading: Signal.Company, Revenue: 10, Cost: -15, Residual: 0 });
        Require(Compare(default, current, null, null) == null);
        Require(Compare(previous, current, null, new(8, 16, 64)).Reading == Signal.Insufficient);
        Require(!HasHardwareActivity(new(7, 0, 100), new(8, 0, 160)));
        Require(HasHardwareActivity(new(7, 1, 99), new(8, 0, 100)));
        Require(Compare(previous, previous with { Month = 8 }, oldMarket, new(8, 20, 80)).Reading == Signal.NoClearSignal);
        Require(Compare(previous, current, oldMarket, new(9, 16, 64)).Reading == Signal.Insufficient);
        Require(Compare(previous, current, oldMarket, new(8, 0, 0)).Reading == Signal.Insufficient);
        Require(Compare(previous, current with { Month = 9 }, oldMarket, new(9, 16, 64)).Reading == Signal.Insufficient);
        Require(Compare(previous, current with { Profit = 40 }, oldMarket, new(8, 16, 64)).Reading == Signal.Insufficient);
        Require(Compare(previous, current with { Income = double.NaN }, oldMarket, new(8, 16, 64)) == null);

        var pool = new ConsumerPoolKey(7, "NA", 0);
        var ownedVoucher = new VoucherId(7, "subsidiary", "title-direct", "game-a", 1);
        var rivalVoucher = new VoucherId(7, "later-liquidated", "title-direct", "game-b", 2);
        ConsumerCapture Capture(VoucherId id, int seller, int root, string route, string slice, long units, long refunds) =>
            new(new(7, seller, id.Document, "NA", route, slice), pool, units, 100,
                new(7, slice, units, refunds, units * 100, refunds * 100, root, id), id);
        var paid = new ConsumerSettlementEvidence(2, 7, [], [
            Capture(ownedVoucher, 9, 0, "directDigital", "a", 8, 2),
            Capture(ownedVoucher, 9, 0, "directDigital", "b", 5, 1),
            Capture(rivalVoucher, 10, 10, "directDigital", "c", 40, 10),
            Capture(new(7, "boxed", "title-direct", "game-b", 4), 10, 10, "directPhysical", "box", 20, 0),
            Capture(new(7, "wholesaler", "title-direct", "game-c", 3), 11, 11, "wholesale", "d", 80, 0)
        ], new());
        Require(PaidGameSample(paid) is { Own: 10, Rivals: 30, Share: .25m });
        var unvouchered = paid.Captures[0] with { Voucher = null, Delivery = paid.Captures[0].Delivery with { PostedSource = null } };
        Require(PaidGameSample(paid with { Captures = [unvouchered, paid.Captures[2]] }) == null);
        var fullyRefunded = unvouchered with { Delivery = unvouchered.Delivery with {
            ImmediateRefundUnits = unvouchered.Delivery.DeliveredUnits, ImmediateRefundCents = unvouchered.Delivery.GrossCents } };
        Require(PaidGameSample(paid with { Captures = [fullyRefunded, paid.Captures[2]] }) is { Own: 0, Rivals: 30, Share: 0 });
        var applied = new MonthClose(new World(1980, 7, 1, []), [], [], [
            new(ownedVoucher, Area.NA, new Sale(Product.Games, 10, 10, 10m)),
            new(rivalVoucher, Area.NA, new Sale(Product.Games, 30, 30, 30m))], []);
        Require(PaidGameSample(paid, applied) is { Own: 10, Rivals: 30, Share: .25m });
        var badAreaApplied = applied with { Applied = [
            new(ownedVoucher, Area.EU, new Sale(Product.Games, 10, 10, 10m)),
            applied.Applied[1]] };
        Require(PaidGameSample(paid, badAreaApplied) == null);
        var badUnitsApplied = applied with { Applied = [
            new(ownedVoucher, Area.NA, new Sale(Product.Games, 10, 9, 10m)),
            applied.Applied[1]] };
        Require(PaidGameSample(paid, badUnitsApplied) == null);
        var badAmountApplied = applied with { Applied = [
            new(ownedVoucher, Area.NA, new Sale(Product.Games, 10, 10, 9m)),
            applied.Applied[1]] };
        Require(PaidGameSample(paid, badAmountApplied) == null);
        Require(PaidGameSample(paid with { AccountingMonth = 8 }) == null);
        Require(PaidGameSample(paid with { Captures = [paid.Captures[0], paid.Captures[0]] }) == null);
        Require(PaidGameSample(paid with { Captures = [] }) == null);

        static void Require(bool condition)
        {
            if (!condition) throw new InvalidOperationException("Market advisor calculation check failed");
        }
    }
#endif
}

public partial class GameManager
{
    private void ShowMarketAdvisor()
    {
        var page = BusinessPage("市场顾问", "Market advisor", BusinessSection.Hub, "market-advisor");
        var advisorPanel = _businessPanel;
        BusinessButton(page, "返回经营中心", "Back to business desk", () =>
        {
            CloseManagementPanel(advisorPanel);
            ShowBusinessHub();
        }).Name = "MarketAdvisorBack";
        BusinessButton(page, "打开账本", "Open ledger", ShowFinancePanel);
        var report = AddMarketAdvisorReport(page);
        BusinessDaily(() => report.Text = MarketAdvisorText());
    }

    private void ShowDesktopMarketAdvisor()
    {
        var panel = CreateManagementPanel(BusinessText("市场顾问", "Market advisor"), true, new Vector2(820, 510));
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var page = WorkspaceUi.Stack(9);
        page.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(page);
        BusinessButton(page, "返回桌面", "Back to desktop", () => CloseManagementPanel(panel)).Name = "MarketAdvisorClose";
        var overview = BusinessLabel(page, "");
        var report = AddMarketAdvisorReport(page);
        void Refresh()
        {
            report.Text = MarketAdvisorText();
            var rows = ReadAdvisorMarketAccounts(GameMonth);
            overview.Visible = rows.Length > 0;
            if (!overview.Visible) return;
            overview.Text = Loc.Tr("rail.advisor_accounts_scope") + "\n" + string.Join("\n",
                rows.OrderBy(r => r.Profit / r.Investment).Select(r =>
                    $"{StoreprodText.GenreName(r.Genre)}   {r.Profit / r.Investment:+0.0%;-0.0%;0%}   " +
                    Loc.TrF("rail.advisor_accounts", MarketAdvisorDate(GameMonth), r.Titles, r.Investment, r.NetReceipts, r.Profit)));
        }
        Refresh();
        IndustryMonthPresentation += Refresh;
        panel.TreeExiting += () => IndustryMonthPresentation -= Refresh;
    }

    private Label AddMarketAdvisorReport(VBoxContainer page)
    {
        AddDmAdvisorTabs(page);
        var report = BusinessLabel(page, MarketAdvisorText());
        report.Name = "MarketAdvisorReport";
        return report;
    }

    private IndustryKernelStatement[] MarketAdvisorStatements() => HasIndustryCampaign ? Kernel.Finance.Statements
        .Where(row => row.Month > 0 && row.Month <= Kernel.Month).TakeLast(2).Reverse().ToArray() : [];

    private string MarketAdvisorDate(int month)
    {
        int year = CalendarYearAt(month - 1), period = (month - 1) % 12 + 1;
        return Loc.TrF("loc.dynamic.26", year, period);
    }

    private static string MarketAdvisorMoneyChange(double amount) => amount.ToString("+#,0.00;-#,0.00;0.00");

    private static string MarketAdvisorDirection(double change) => change < 0 ? BusinessText("下降", "down") :
        change > 0 ? BusinessText("增长", "up") : BusinessText("持平", "unchanged");

    private string MarketAdvisorSummary()
    {
        var statements = MarketAdvisorStatements();
        if (statements.Length < 2 || !double.IsFinite(statements[0].Profit - statements[1].Profit))
            return BusinessText("税后利润变化　需要两期已结报表", "After-tax profit change   Two closed statements required");
        string range = $"{MarketAdvisorDate(statements[1].Month)} → {MarketAdvisorDate(statements[0].Month)}";
        double delta = statements[0].Profit - statements[1].Profit;
        string change = delta == 0 ? MarketAdvisorDirection(0) : $"{MarketAdvisorDirection(delta)} {MarketAdvisorMoneyChange(delta)}";
        return Loc.TrF("loc.dynamic.27", range, change);
    }

    private string MarketAdvisorText()
    {
        var statements = MarketAdvisorStatements();
        if (statements.Length < 2)
            return BusinessText("数据不足。至少需要两期完整关账，结账后回来比较。", "Insufficient data. Return after two months have closed.");

        MarketAdvisor.Market? MarketAt(int month)
        {
            var sample = Kernel.World.LastOrDefault(row => row.Month == month);
            return sample == null ? null : new(sample.Month, sample.PlayerShipments, sample.RivalShipments);
        }

        var previousMarket = MarketAt(statements[1].Month);
        var currentMarket = MarketAt(statements[0].Month);
        // Hardware records cannot explain a studio with no observed hardware sales in either comparison month.
        bool hardwareRelevant = MarketAdvisor.HasHardwareActivity(previousMarket, currentMarket);
        var previousGames = MarketAdvisorGameSample(statements[1].Month);
        var currentGames = MarketAdvisorGameSample(statements[0].Month);
        bool gameComparable = statements[0].Month == statements[1].Month + 1 && previousGames.HasValue && currentGames.HasValue;
        bool gameRelevant = gameComparable && (previousGames.Value.Own > 0 || currentGames.Value.Own > 0);
        var previousFinance = MarketAdvisor.Finance.From(statements[1]);
        var currentFinance = MarketAdvisor.Finance.From(statements[0]);
        var hardwareResult = MarketAdvisor.Compare(previousFinance, currentFinance,
            hardwareRelevant ? previousMarket : null, hardwareRelevant ? currentMarket : null);
        var result = gameRelevant ? MarketAdvisor.Compare(previousFinance, currentFinance, previousGames, currentGames) : hardwareResult;
        if (result == null) return BusinessText("数据不足。请在账本中查看已结报表。", "Insufficient data. Check the closed statements in the ledger.");

        string reading = result.Reading switch
        {
            MarketAdvisor.Signal.Market => BusinessText("市场信号较明显", "Market signal"),
            MarketAdvisor.Signal.Company => BusinessText("企业信号较明显", "Company signal"),
            MarketAdvisor.Signal.Mixed => BusinessText("市场与企业信号并存", "Mixed market and company signals"),
            MarketAdvisor.Signal.NoClearSignal => BusinessText("未见明显的市场或企业信号", "No clear market or company signal"),
            _ => BusinessText("数据不足，暂无法判断", "Insufficient data to assess")
        };
        string heading = $"{MarketAdvisorDate(result.Previous.Month)} → {MarketAdvisorDate(result.Current.Month)}";
        double profitChange = result.Current.Profit - result.Previous.Profit;
        string movement = $"{MarketAdvisorDirection(profitChange)} {MarketAdvisorMoneyChange(profitChange)}";
        string profit = profitChange == 0
            ? Loc.TrF("loc.dynamic.28", result.Current.Profit)
            : Loc.TrF("loc.dynamic.29", result.Previous.Profit, result.Current.Profit, movement);
        string Contribution(double amount) => amount == 0 ? BusinessText("持平", "unchanged") : MarketAdvisorMoneyChange(amount);
        string contributions = Loc.TrF("loc.dynamic.30", Contribution(result.Revenue), Contribution(result.Cost), Contribution(result.Other));
        if (Math.Abs(result.Residual) >= .01)
            contributions += Loc.TrF("loc.dynamic.31", MarketAdvisorMoneyChange(result.Residual));

        string volume = "", share = "";
        if (hardwareResult.PreviousMarket is { } a && hardwareResult.CurrentMarket is { } b)
        {
            decimal change = b.Total - a.Total;
            volume = change == 0
                ? Loc.TrF("loc.dynamic.32", b.Total)
                : Loc.TrF("loc.dynamic.33", a.Total, b.Total, MarketAdvisorDirection((double)change), Math.Abs(change));
        }
        if (hardwareResult.PreviousMarket?.Share is decimal oldShare && hardwareResult.CurrentMarket?.Share is decimal newShare)
        {
            decimal change = (newShare - oldShare) * 100;
            share = change == 0
                ? Loc.TrF("loc.dynamic.34", newShare)
                : Loc.TrF("loc.dynamic.35", oldShare, newShare, MarketAdvisorDirection((double)change), Math.Abs(change));
        }
        string scope = gameComparable ? BusinessText("两期统一取可核验的数字版终端直销，扣除即时退款，按成交时控制关系计算玩家集团份额。样本覆盖范围为数字版直销，利润为公司全业务口径。",
            "Both months cover verified paid direct digital checkout net of immediate refunds. Group ownership is measured at sale. The sample covers direct digital sales only. Profit covers the whole company.") : !hardwareRelevant ? BusinessText("两期没有本公司的已记录硬件销量，现有记录也无法对比同口径的两期游戏行业销量与份额。可先按作品及地区核对自己的游戏销量、售价和退货。",
            "Your company has no recorded hardware sales in these months, and comparable two-month game-industry totals and shares are unavailable. Review game units, prices and returns by title and region.") : BusinessText("销量口径为本公司直销及渠道销量加同行已记录出货。利润为公司全业务口径；两期变化只能提示核查方向。",
            "Units cover your recorded direct and channel sales plus rival shipments. Profit covers the whole company. These changes suggest what to check next.");
        string action = result.Reading switch
        {
            _ when profitChange < 0 && result.Revenue < 0 && -result.Revenue >= -result.Cost =>
                BusinessText("先核对收入下降的业务，再按作品及地区检查销量、售价和退货。",
                    "Find which business lost income, then check units, prices and returns by title and region."),
            _ when profitChange < 0 && result.Cost < 0 =>
                BusinessText("在账本中比较营业费用、利息、折旧与税，先核对增加最多的一项。",
                    "Compare operating expenses, interest, depreciation and tax. Start with the largest increase."),
            MarketAdvisor.Signal.Market or MarketAdvisor.Signal.Company or MarketAdvisor.Signal.Mixed when gameRelevant =>
                BusinessText("按作品、地区和版本核对付费实售、售价及退款，再用账本确认收入和成本变化。",
                    "Compare paid units, prices and refunds by title, region and edition, then verify income and costs in the ledger."),
            MarketAdvisor.Signal.Market => BusinessText("在调整产量前，先按地区和渠道核对实际订单与库存周转。",
                "Check orders and inventory turnover by region and channel before changing production."),
            MarketAdvisor.Signal.Company when result.CostsMoved => BusinessText("打开账本逐项核对营业费用、利息、折旧与税，先查金额变化最大的一项。",
                "Open the ledger and compare operating expenses, interest, depreciation and tax. Start with the largest change."),
            MarketAdvisor.Signal.Company when result.ShareMoved => BusinessText("按产品核对售价、缺货和渠道覆盖，再查是哪些产品拉动了份额变化。",
                "Compare price, stockouts and channel coverage by product to find which products moved your share."),
            MarketAdvisor.Signal.Company => BusinessText("先核对资产处置和保险赔款，再比较两期的日常经营。",
                "Check asset disposals and insurance recoveries before comparing recurring operations."),
            MarketAdvisor.Signal.Mixed => BusinessText("先核对地区订单和库存，再在账本中拆查本公司收入及成本变化。",
                "Check regional orders and inventory first, then review your income and cost changes in the ledger."),
            MarketAdvisor.Signal.NoClearSignal => BusinessText("查看变化最大的账目，并用下一期已结报表确认趋势。",
                "Review the largest ledger movement and use the next closed month to check whether it persists."),
            _ => BusinessText("先核对已结账月份、销量记录与账本差额，再决定是否调整经营。",
                "Check that the closed months and shipment records align, and reconcile ledger differences before making changes.")
        };
        if (gameRelevant)
            reading = Loc.TrF("loc.dynamic.36", reading);
        else if (hardwareRelevant)
            reading = Loc.TrF("loc.dynamic.37", reading);
        if (gameComparable && !gameRelevant)
            reading += BusinessText("两期游戏样本均只有同行成交，游戏样本仅供市场对照。",
                "Both game samples contain only rival sales and are shown for market comparison.");
        string gameComparison = gameComparable ? MarketAdvisorGameComparison(previousGames.Value, currentGames.Value) :
            BusinessText("游戏实售样本不足，暂无法比较两期销量与份额。", "There are too few comparable paid game receipts to report a two-period volume or share.");
        string explanation = MarketAdvisorProfitDecline(result);
        return string.Join("\n", new[] { heading, profit, explanation, Loc.TrF("loc.dynamic.38", action),
            reading, contributions, gameComparison, volume, share, scope }.Where(line => line.Length > 0));
    }

    private MarketAdvisor.Market? MarketAdvisorGameSample(int month)
    {
        var economy = Industry.Economy;
        var published = economy?.Published;
        if (published == null || month > published.Next.Closed || month < economy.FirstObserved ||
            (month != published.Next.Closed && !economy.PreviousReports.Any(report => report.Month == month))) return null;
        var evidence = Industry.ConsumerChoice?.Settlement?.Read(month);
        return MarketAdvisor.PaidGameSample(evidence, month == published.Next.Closed ? published : null);
    }

    private static string MarketAdvisorGameComparison(MarketAdvisor.Market previous, MarketAdvisor.Market current)
    {
        string Units(decimal oldUnits, decimal newUnits) => oldUnits == newUnits
            ? Loc.TrF("loc.dynamic.39", newUnits)
            : Loc.TrF("loc.dynamic.40", oldUnits, newUnits, MarketAdvisorDirection((double)(newUnits - oldUnits)));
        decimal oldShare = previous.Share.Value, newShare = current.Share.Value;
        decimal change = (newShare - oldShare) * 100;
        string share = change == 0 ? Loc.TrF("loc.dynamic.41", newShare) :
            Loc.TrF("loc.dynamic.42", oldShare, newShare, MarketAdvisorDirection((double)change), Math.Abs(change));
        string totals = Units(previous.Total, current.Total), own = Units(previous.Own, current.Own);
        return Loc.TrF("loc.dynamic.43", totals, own, share);
    }

    private static string MarketAdvisorProfitDecline(MarketAdvisor.Result result)
    {
        if (result.Current.Profit >= result.Previous.Profit) return "";
        string revenue = Math.Abs(result.Revenue).ToString("N2");
        string cost = Math.Abs(result.Cost).ToString("N2");
        if (result.Revenue < 0 && result.Cost > 0)
            return Loc.TrF("loc.dynamic.44", revenue, cost);
        if (result.Revenue < 0 && result.Cost < 0)
            return Loc.TrF("loc.dynamic.45", revenue, cost);
        if (result.Revenue > 0 && result.Cost < 0)
            return Loc.TrF("loc.dynamic.46", revenue, cost);
        if (result.Revenue < 0)
            return Loc.TrF("loc.dynamic.47", revenue);
        if (result.Cost < 0)
            return Loc.TrF("loc.dynamic.48", cost);
        if (result.Other < 0)
            return Loc.TrF("loc.dynamic.49", Math.Abs(result.Other));
        return BusinessText("现有分项不足以解释利润下降，请先核对账本差额。", "The available breakdown does not explain the decline. Reconcile the statements first.");
    }
}
