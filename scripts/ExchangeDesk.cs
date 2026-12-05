using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

public partial class GameManager
{
    private sealed class ExchangeWallet(GameManager host) : IExchangeWallet
    {
        public long Available => Math.Max(0, (long)Math.Floor(host._res.Money));
        public bool Spend(long yuan, string reasonKey, string detail) =>
            yuan > 0 && yuan <= Available && host._res.SpendMoney(yuan, "buy_stock", detail, reasonKey);
        public void Credit(long yuan, string reasonKey, string detail)
        {
            if (yuan > 0) host._res.EarnMoney(yuan, "stock", detail, reasonKey);
        }
    }
    private ExchangeModel _exchange;
    private int _exchangeTab, _exchangeStock, _exchangeTarget, _exchangeLeverage = 2;
    private string _exchangeQty = "100", _exchangeLimit = "0", _exchangeAmount = "10000", _exchangePct = "51";
    private ExchangeText _exchangeNotice;
    private ExchangeModel Exchange => _exchange ??= ExchangeModel.Load("", new ExchangeWallet(this), BusinessDay, _calendar);
    private void ExchangeAdvanceDay()
    {
        _exchange ??= ExchangeModel.Load("", new ExchangeWallet(this), Math.Max(1, BusinessDay - 1), _calendar);
        _exchange.Advance(BusinessDay, ExchangeSentiment());
    }
    private int ExchangeSentiment() => Math.Clamp((int)Math.Round(((_competitor?.MarketSentiment ?? 1f) - 1f) * 500), -100, 100);
    private string ExchangeSave() => Exchange.Save();
    private static void ValidateExchange(string json) => ExchangeModel.Validate(json);
    private void ExchangeLoad(string json)
    {
        _exchange = ExchangeModel.Load(json, new ExchangeWallet(this), BusinessDay, _calendar);
        _exchangeTab = _exchangeStock = _exchangeTarget = 0; _exchangeNotice = default;
        _exchangeQty = "100"; _exchangeLimit = "0"; _exchangeAmount = "10000"; _exchangePct = "51"; _exchangeLeverage = 2;
    }
    private static string XText(ExchangeText t)
    {
        if (Loc.CurrentLang <= 1) return BusinessText(t.Zh, t.En);
        // Use a signed cash flow when a dictionary has no standalone direction word.
        static string Term(string key) => Loc.Inline(key) switch { "out" => "−", "in" => "+", var value => value };
        string day = t.JournalDay;
        var receipt = t.Receipt ?? ExchangeReceipt.FromJournal(t.En, out day);
        return receipt == null ? BusinessText(t.Zh, t.En) : day + receipt.Format(Term, Loc.InlineFormat);
    }
    private static string XPrice(int cents) => $"¥{cents / 100m:N2}";
    private static string XName(int id) => ExchangeModel.Stocks[id].Code + "  " + BusinessText(ExchangeModel.Stocks[id].Zh, ExchangeModel.Stocks[id].En);
    private void XAct(Func<ExchangeText> action) { _exchangeNotice = action(); ShowExchangeDesk(); }
    private static OptionButton XSelect(VBoxContainer page, IEnumerable<string> choices, int selected, Action<int> choose)
    {
        var box = new OptionButton { FitToLongestItem = false, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        StyleBusinessPicker(box);
        foreach (string item in choices) box.AddItem(item);
        box.Select(selected);
        if (box.Selected >= 0) box.TooltipText = box.GetItemText(box.Selected);
        box.ItemSelected += index => choose((int)index);
        page.AddChild(box);
        return box;
    }
    private static LineEdit XInput(VBoxContainer page, string zh, string en, string text, Action<string> changed)
    {
        BusinessLabel(page, zh, en);
        var input = new LineEdit { Text = text, MaxLength = 15 };
        StyleBusinessInput(input);
        input.TextChanged += changed.Invoke;
        page.AddChild(input);
        return input;
    }
    private void XLives(VBoxContainer page, Func<string> content)
    {
        var label = BusinessLabel(page, "", ""); void Update() => label.Text = content(); Update(); BusinessDaily(Update);
    }
    private static string XStatus(ExchangeModel x, int id) => x.Day < ExchangeModel.Stocks[id].FirstDay ? BusinessText($"D{ExchangeModel.Stocks[id].FirstDay} 上市", Loc.InlineFormat($"Lists D{ExchangeModel.Stocks[id].FirstDay}")) : x.Day >= x.ExitDay(id) ? BusinessText("已退市", "Delisted") : !x.Tradable(id) ? BusinessText("停牌", "Suspended") : x.Open ? BusinessText("交易中", "Open") : BusinessText("周末休市", "Weekend close");
    private void ShowExchangeDesk()
    {
        if (!EnterStudioPack("exchange")) return;
        var x = Exchange; var page = BusinessPage("证券交易所", "Stock exchange", BusinessSection.Exchange, _exchangeTab.ToString());
        RegisterLesson(page, $"exchange_{_exchangeTab}", _exchangeTab switch { 1 => "page.portfolio", 2 => "page.forecast", 3 => "money.margin", 4 => "money.holdings", 5 => "money.companies", _ => "money.trading" });
        XSelect(page, new[] { BusinessText("行情与交易", "Quotes & trading"), BusinessText("投资组合与委托", "Portfolio & orders"), BusinessText("行业新闻", "Industry news"), BusinessText("融资与融券", "Margin & shorts"), BusinessText("控股收购", "Private acquisitions"), BusinessText("游戏公司股市", "Studio stock market") }, _exchangeTab, index => { _exchangeTab = index; _exchangeNotice = default; ShowExchangeDesk(); });
        if (_exchangeTab != 0 && _exchangeNotice.Zh != null) BusinessLabel(page, XText(_exchangeNotice));
        if (_exchangeTab is 0 or 3) XSelect(page, Enumerable.Range(0, ExchangeModel.Stocks.Length).Select(XName), _exchangeStock, index => { _exchangeStock = index; _exchangeLimit = "0"; _exchangeNotice = default; ShowExchangeDesk(); });
        switch (_exchangeTab)
        {
            case 0: ExchangeQuotePage(page, x, _exchangeStock); break;
            case 1: ExchangePortfolioPage(page, x); break;
            case 2: ExchangeNewsPage(page, x); break;
            case 3: ExchangeRiskPage(page, x, _exchangeStock); break;
            case 4: ExchangeHoldingPage(page, x); break;
            case 5:
                BusinessLabel(page, "交易所与公司股市共用工作室资金。原股市的市场情绪会影响交易所的游戏内容板块。玩家 IPO、AI 公司股票、股东名册与并购在公司页办理。", "Both markets use studio cash. Studio market sentiment feeds the exchange’s games sector. Manage your IPO, AI studio shares, shareholders and takeovers on the company page.");
                BusinessButton(page, "打开公司股市", "Open studio stock market", ShowCompanyPanel);
                BusinessButton(page, "发行人治理", "Issuer governance", ShowIssuerDesk);
                break;
        }
    }
    private static int XQuantity(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : -1;
    private static int XLimit(string text)
    {
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal p) || p < 0 || p > 10000 || p * 100 != decimal.Truncate(p * 100)) return -1;
        return (int)(p * 100);
    }
    private (LineEdit Quantity, LineEdit Limit) ExchangeTicket(VBoxContainer page)
    {
        var quantity = XInput(page, "数量（股，100 股一手）", "Quantity (shares, lots of 100)", _exchangeQty, s => _exchangeQty = s);
        var limit = XInput(page, "限价（元，0 = 市价）", "Limit price in yuan (0 = market)", _exchangeLimit, s => _exchangeLimit = s);
        return (quantity, limit);
    }
    private void ExchangeQuotePage(VBoxContainer page, ExchangeModel x, int id)
    {
        var co = ExchangeModel.Stocks[id]; var b = x.S.Bars[id];
        var columns = new BoxContainer(); columns.AddThemeConstantOverride("separation", 16); page.AddChild(columns);
        var quote = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var order = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        columns.AddChild(quote); columns.AddChild(order);
        void Fit() => columns.Vertical = page.Size.X < 680;
        page.Resized += Fit; Fit();
        XLives(quote, () =>
        {
            string status = XStatus(x, id);
            if (b.Date == 0) return $"{XName(id)} · {status}";
            var d = x.Consolidated(id, b.Print());
            decimal pct = (d.Close - b.Previous) * 100m / b.Previous;
            string sector = BusinessText(ExchangeCatalog.SectorsZh[co.Sector], ExchangeCatalog.SectorsEn[co.Sector]);
            string extra = x.Day >= x.ExitDay(id) ? BusinessText($" · 清算价 {XPrice(x.Mark(id))}", Loc.InlineFormat($" · Settlement {XPrice(x.Mark(id))}")) : "";
            return $"{sector} · {status}{extra}\n" + BusinessText($"D{d.Day} 最新成交 {XPrice(d.Close)}", Loc.InlineFormat($"D{d.Day} Last {XPrice(d.Close)}")) + $"  {pct:+0.00;-0.00;0.00}%\n" +
                BusinessText($"开 {XPrice(d.Open)}   高 {XPrice(d.High)}   低 {XPrice(d.Low)}\n成交量 {d.Volume:N0} 股 · 估值参考 {XPrice(b.Close)}\n价格区间 {XPrice(b.Lower)}–{XPrice(b.Upper)}", Loc.InlineFormat($"O {XPrice(d.Open)}   H {XPrice(d.High)}   L {XPrice(d.Low)}\nVolume {d.Volume:N0} shares · Mark {XPrice(b.Close)}\nPrice band {XPrice(b.Lower)}–{XPrice(b.Upper)}"));
        });
        XLives(quote, () =>
        {
            var asks = x.Book(id, true); var bids = x.Book(id, false);
            if (!x.Open || !x.Tradable(id)) return BusinessText("盘口关闭", "Book closed");
            string spread = bids.Count > 0 && asks.Count > 0 ? XPrice(asks[0].Price - bids[0].Price) : "—";
            string Level(List<ExchangeLevel> side, int i) => i < side.Count ? $"{XPrice(side[i].Price)} × {side[i].Shares:N0}" : "—";
            return BusinessText($"买卖价差 {spread} · 五档盘口\n买盘 / 卖盘（价 × 股）", Loc.InlineFormat($"Spread {spread} · Order book\nBid / Ask (price × shares)")) + "\n" +
                string.Join("\n", Enumerable.Range(0, 5).Select(i => $"{i + 1}     {Level(bids, i)}    /    {Level(asks, i)}")) + "\n" +
                BusinessText($"买盘共 {bids.Sum(l => l.Shares):N0} 股 · 卖盘共 {asks.Sum(l => l.Shares):N0} 股", Loc.InlineFormat($"Bid depth {bids.Sum(l => l.Shares):N0} · Ask depth {asks.Sum(l => l.Shares):N0}"));
        });
        XLives(order, () => BusinessText($"现货持仓 {x.S.Spot.GetValueOrDefault(id)?.Shares ?? 0} 股，可卖 {x.Sellable(id)} 股。", Loc.InlineFormat($"Spot: {x.S.Spot.GetValueOrDefault(id)?.Shares ?? 0} shares, {x.Sellable(id)} sellable.")));
        var ticket = ExchangeTicket(order);
        var preview = BusinessLabel(order, "", ""); preview.Name = "ExchangeTicketPreview";
        string Estimate(bool buy)
        {
            int qty = XQuantity(ticket.Quantity.Text), limit = XLimit(ticket.Limit.Text);
            var q = x.QuoteSpot(id, buy, qty, limit);
            string side = buy ? BusinessText("买入", "Buy") : BusinessText("卖出", "Sell");
            if (q.Error != default) return $"{side} · {XText(q.Error)}";
            string avg = ExchangeModel.AveragePrice(q.Gross, q.Filled);
            string rest = q.Resting > 0 ? BusinessText($" · 挂单 {q.Resting} 股", Loc.InlineFormat($" · rest {q.Resting}")) : qty > q.Filled ? BusinessText($" · 撤余 {qty - q.Filled} 股", Loc.InlineFormat($" · cancel {qty - q.Filled}")) : "";
            string money = buy ? BusinessText($"需 ¥{q.Debit:N0}（含冻结 ¥{q.Held:N0}）", Loc.InlineFormat($"need ¥{q.Debit:N0} (¥{q.Held:N0} held)")) : BusinessText($"净收 ¥{q.Gross - q.Fee:N0}", Loc.InlineFormat($"net ¥{q.Gross - q.Fee:N0}"));
            return $"{side} · {q.Filled}/{qty} @ {avg}{rest}\n" + BusinessText($"费用 ¥{q.Fee:N0} · {money}", Loc.InlineFormat($"Fee ¥{q.Fee:N0} · {money}"));
        }
        void Refresh() => preview.Text = BusinessText("下单预估", "Order estimate") + "\n" + Estimate(true) + "\n" + Estimate(false);
        ticket.Quantity.TextChanged += _ => Refresh(); ticket.Limit.TextChanged += _ => Refresh(); Refresh(); BusinessDaily(Refresh);
        var receipt = BusinessLabel(order, "", ""); receipt.Name = "ExchangeTicketReceipt";
        receipt.Visible = _exchangeNotice.Zh != null;
        if (receipt.Visible) receipt.Text = XText(_exchangeNotice);
        BusinessButton(order, "买入", "Buy", () => Submit(true));
        BusinessButton(order, "卖出", "Sell", () => Submit(false));
        BusinessLabel(order, "市价余量撤销，限价余量挂单。买入后下一交易日可卖。", "Market remainders cancel. Limit remainders rest. Purchases settle next trading day.");
        ExchangeCandles(page, x, id);

        void Submit(bool buy)
        {
            // Read the visible fields, even if LineEdit's deferred TextChanged has not run yet.
            _exchangeNotice = x.Submit(id, buy, XQuantity(ticket.Quantity.Text), XLimit(ticket.Limit.Text));
            receipt.Text = XText(_exchangeNotice);
            receipt.Show();
            _businessDaily?.Invoke();
            _businessScroll.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, receipt);
        }
    }
    private void ExchangePortfolioPage(VBoxContainer page, ExchangeModel x)
    {
        XLives(page, () =>
        {
            long market = x.S.Spot.Sum(p => ExchangeModel.Gross(p.Value.Shares, x.Mark(p.Key))), frozen = x.S.Orders.Sum(o => o.Escrow);
            return BusinessText($"现货市值 ¥{market:N0}    冻结现金 ¥{frozen:N0}    已实现 ¥{x.S.Realized:N0}    分红 ¥{x.S.Dividends:N0}", Loc.InlineFormat($"Spot value ¥{market:N0}    Cash reserved ¥{frozen:N0}    Realized ¥{x.S.Realized:N0}    Dividends ¥{x.S.Dividends:N0}")) + "\n" +
                string.Join("\n", x.S.Spot.Select(p => XName(p.Key) + BusinessText($"  {p.Value.Shares} 股，可卖 {x.Sellable(p.Key)}，成本 ¥{p.Value.Cost:N0}", Loc.InlineFormat($"  {p.Value.Shares} shares, {x.Sellable(p.Key)} sellable, cost ¥{p.Value.Cost:N0}"))));
        });
        BusinessLabel(page, "在途委托", "Open orders");
        var empty = BusinessLabel(page, "无挂单。", "No resting orders.");
        void UpdateEmpty() => empty.Visible = x.S.Orders.Count == 0;
        UpdateEmpty(); BusinessDaily(UpdateEmpty);
        foreach (var o in x.S.Orders.ToArray())
        {
            var btn = BusinessButton(page, "撤单", "Cancel", () => XAct(() => x.Cancel(o.Id)));
            void Update()
            {
                btn.Disabled = !x.S.Orders.Contains(o);
                string held = o.Buy ? BusinessText($"冻结 ¥{o.Escrow:N0}", Loc.InlineFormat($"¥{o.Escrow:N0} held"))
                    : BusinessText($"冻结 {o.Remaining:N0} 股", Loc.InlineFormat($"{o.Remaining:N0} shares held"));
                string status = btn.Disabled ? (o.Remaining == 0 ? BusinessText("已全部成交", "Filled") : BusinessText("余量已撤销", "Remainder cancelled"))
                    : BusinessText($"余 {o.Remaining}/{o.Qty}，{held} · 撤单", Loc.InlineFormat($"{o.Remaining}/{o.Qty} left, {held} · Cancel"));
                btn.Text = $"#{o.Id}  {XName(o.Issuer)}  {BusinessText(o.Buy ? "买" : "卖", o.Buy ? "Buy" : "Sell")} {XPrice(o.Limit)}  {status}";
            }
            Update(); BusinessDaily(Update);
        }
        BusinessLabel(page, "最近流水", "Recent activity");
        XLives(page, () => string.Join("\n", x.S.Log.TakeLast(35).Reverse().Select(XText)));
    }
    private void ExchangeNewsPage(VBoxContainer page, ExchangeModel x)
    {
        XLives(page, () => BusinessText($"今日原股市情绪对游戏板块贡献 {x.S.StudioBps:+#;-#;0} 基点。", Loc.InlineFormat($"Studio market sentiment contributes {x.S.StudioBps:+#;-#;0} bp to the games sector today.")));
        XLives(page, () => string.Join("\n\n", Enumerable.Range(Math.Max(1, x.Day - 6), Math.Min(7, x.Day)).Reverse().SelectMany(d => x.News(d)).Select(n =>
        {
            var (first, last) = ExchangeModel.ImpactWindow(n);
            return $"D{n.Day}   {XText(n.Headline)}\n" + BusinessText($"影响 D{first}–D{last}，{n.Bps:+#;-#;0} 基点", Loc.InlineFormat($"Effective D{first}–D{last}, {n.Bps:+#;-#;0} bp"));
        })));
    }
}
