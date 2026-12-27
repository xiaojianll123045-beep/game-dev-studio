using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static long XAmount(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long amount) ? amount : -1;
    private void ExchangeRiskPage(VBoxContainer page, ExchangeModel x, int id)
    {
        BusinessLabel(page, "融资账户", "Margin account");
        XLives(page, () =>
        {
            long assets = x.Assets, debt = x.Debt; string ratio = debt == 0 ? "—" : $"{100m * assets / debt:F1}%";
            return BusinessText($"现金 ¥{x.S.MarginCash:N0}    持仓 ¥{x.LongValue:N0}    本金 ¥{x.S.Principal:N0}    利息 ¥{x.Interest:N0}\n净值 ¥{assets - debt:N0}    担保比例 {ratio}    追保日 {(x.S.CallDay == 0 ? "—" : "D" + x.S.CallDay)}",
                Loc.InlineFormat($"Cash ¥{x.S.MarginCash:N0}    Holdings ¥{x.LongValue:N0}    Principal ¥{x.S.Principal:N0}    Interest ¥{x.Interest:N0}\nEquity ¥{assets - debt:N0}    Coverage {ratio}    Call day {(x.S.CallDay == 0 ? "—" : "D" + x.S.CallDay)}")) +
                string.Concat(x.S.Long.Select(p => $"\n{XName(p.Key)} ×{p.Value.Shares}  " + BusinessText($"可卖 {p.Value.Shares - p.Value.Today}", Loc.InlineFormat($"{p.Value.Shares - p.Value.Today} sellable"))));
        });
        var amount = XInput(page, "转账或偿债金额（元）", "Transfer or repay (yuan)", _exchangeAmount, s => _exchangeAmount = s);
        BusinessButton(page, "转入融资账户", "Deposit margin cash", () => XAct(() => x.Fund(XAmount(amount.Text), true)));
        XLives(page, () => Loc.TrF("world_economy.exchange.withdraw", x.WithdrawableMargin, x.WithdrawalCoverage));
        BusinessButton(page, "转回工作室", "Withdraw to studio", () => XAct(() => x.Fund(XAmount(amount.Text), false)));
        BusinessButton(page, "偿还利息及本金", "Repay interest and principal", () => XAct(() => x.Repay(XAmount(amount.Text))));
        BusinessLabel(page, "日息 0.03%。初始担保比例 200%，低于 150% 需追保。下一交易日仍不足将按可用深度强平。", "Interest 0.03% per day. Initial coverage 200%. Below 150%, top up by the next session or holdings may be liquidated against available bids.");
        XLives(page, () =>
        {
            var bid = x.Book(id, false); var ask = x.Book(id, true);
            string Best(List<ExchangeLevel> side) => side.Count == 0 ? "—" : $"{XPrice(side[0].Price)} × {side[0].Shares:N0}";
            return XStatus(x, id) + BusinessText($" · 买一 {Best(bid)} · 卖一 {Best(ask)}", Loc.InlineFormat($" · Best bid {Best(bid)} · Best ask {Best(ask)}"));
        });
        var ticket = ExchangeTicket(page);
        var tradeReceipt = BusinessLabel(page, "", ""); tradeReceipt.Name = "ExchangeRiskReceipt"; tradeReceipt.Hide();
        void Trade(Func<ExchangeText> action)
        {
            tradeReceipt.Text = XText(action()); tradeReceipt.Show(); _businessDaily?.Invoke();
            _businessScroll.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, tradeReceipt);
        }
        BusinessLabel(page, "融资单按市价整笔成交，深度不足则拒单。", "Margin orders require full market depth for the requested quantity.");
        XSelect(page, new[] { "1×", "1.5×", "2×" }, _exchangeLeverage, i => _exchangeLeverage = i);
        BusinessButton(page, "融资市价买入", "Buy at market on margin", () => Trade(() => x.MarginTrade(id, true, XQuantity(ticket.Quantity.Text), new[] { 100, 150, 200 }[_exchangeLeverage])));
        BusinessButton(page, "融资市价卖出还款", "Sell margin shares at market", () => Trade(() => x.MarginTrade(id, false, XQuantity(ticket.Quantity.Text))));
        BusinessLabel(page, "融券账户", "Stock borrowing");
        XLives(page, () =>
        {
            var loan = x.S.Shorts.GetValueOrDefault(id); int pool = Math.Max(0, ExchangeModel.BorrowPool(id) - (loan?.Shares ?? 0));
            return BusinessText($"{XName(id)} 可借 {pool} 股，年费率 {ExchangeModel.BorrowRate(id) / 100m:F2}%。欠款 ¥{x.S.ShortDebt:N0}。", Loc.InlineFormat($"{XName(id)}: {pool} available, annual borrow rate {ExchangeModel.BorrowRate(id) / 100m:F2}%. Arrears ¥{x.S.ShortDebt:N0}.")) +
            string.Concat(x.S.Shorts.Select(p => $"\n{XName(p.Key)} ×{p.Value.Shares}  " + BusinessText($"冻结抵押 ¥{p.Value.Collateral:N0}，还券市值 ¥{ExchangeModel.Gross(p.Value.Shares, x.Mark(p.Key)):N0}", Loc.InlineFormat($"collateral ¥{p.Value.Collateral:N0}, liability ¥{ExchangeModel.Gross(p.Value.Shares, x.Mark(p.Key)):N0}")) + (p.Value.Liquidating ? BusinessText(" · 强平中", " · forced cover") : "")));
        });
        BusinessLabel(page, "借券卖出缴存 50% 保证金，卖款冻结。按自然日计费并补偿股息。净担保低于借券市值的 30% 时强平。按上方限价或市价成交，余量立即撤销。", "Post 50% collateral to short. Sale proceeds stay locked. Borrow fees accrue daily and dividends are owed. Forced cover starts below 30% net margin. Short and cover tickets take available depth at the entered price or better. Any remainder cancels.");
        BusinessButton(page, "借券卖出", "Sell short", () => Trade(() => x.ShortTrade(id, false, XQuantity(ticket.Quantity.Text), XLimit(ticket.Limit.Text))));
        BusinessButton(page, "买券归还", "Buy to cover", () => Trade(() => x.ShortTrade(id, true, XQuantity(ticket.Quantity.Text), XLimit(ticket.Limit.Text))));
    }
    private static string XPolicy(int p) => p switch { 1 => BusinessText("留存储备", "Retain earnings"), 2 => BusinessText("再投资", "Reinvest"), _ => BusinessText("分红优先", "Pay dividends") };
    private static int XPercent(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : -1;
    private void ExchangeHoldingPage(VBoxContainer page, ExchangeModel x)
    {
        XSelect(page, ExchangeModel.Targets.Select(t => BusinessText(t.Zh, t.En)), _exchangeTarget, i => { _exchangeTarget = i; _exchangeNotice = default; ShowExchangeDesk(); });
        int id = _exchangeTarget; var target = ExchangeModel.Targets[id];
        XLives(page, () =>
        {
            var h = x.Stake(id);
            return BusinessText($"估值 ¥{x.Valuation(id):N0}    持股 {h.Percent}%    本月有分红权 {h.Eligible}%\n储备 ¥{h.Reserve:N0}    累计实收 ¥{h.Paid:N0}    当前 / 下月政策 {XPolicy(h.Policy)} / {XPolicy(h.NextPolicy)}",
                Loc.InlineFormat($"Valuation ¥{x.Valuation(id):N0}    Stake {h.Percent}%    Eligible this month {h.Eligible}%\nReserve ¥{h.Reserve:N0}    Paid to studio ¥{h.Paid:N0}    Policy now / next month {XPolicy(h.Policy)} / {XPolicy(h.NextPolicy)}"));
        });
        var pct = XInput(page, "交易后目标持股（0–100%，0 为退出）", "Target ownership (0–100%, 0 to exit)", _exchangePct, s => _exchangePct = s);
        var preview = BusinessLabel(page, "", "");
        void Quote()
        {
            var o = x.Plan(id, XPercent(pct.Text));
            preview.Text = o == null ? BusinessText("请输入新的目标持股。", "Enter a new target stake.") : BusinessText($"现金变动 ¥{o.Delta:+#,0;-#,0;0}    可交割 D{o.Review}", Loc.InlineFormat($"Cash change ¥{o.Delta:+#,0;-#,0;0}    Closing day D{o.Review}"));
        }
        pct.TextChanged += _ => Quote(); Quote(); BusinessDaily(Quote);
        BusinessButton(page, "提交股权交易", "Submit stake transaction", () => XAct(() => x.OfferStake(id, XPercent(pct.Text))));
        BusinessLabel(page, "跨越 51% 控股线需尽调 3 天，大额报价需 5 天。交割前不划款，买入控股有溢价，退出折价 12%。", "Crossing 51% control requires a three-day review. Large deals take five days. Cash moves at closing. A control premium applies on entry and a 12% spread on exit.");
        XLives(page, () => x.S.Offers.Find(o=>o.Target==id) is { } o ? BusinessText($"待交割 {ExchangeModel.Targets[o.Target].Zh}  {o.From}% → {o.To}%    已锁定 ¥{o.Delta:+#,0;-#,0;0}\n尽调估值 ¥{o.Value:N0}，最近利润 ¥{o.LastProfit:N0}。交割 D{o.Review}–D{o.Expires}。",
            Loc.InlineFormat($"Pending: {ExchangeModel.Targets[o.Target].En}  {o.From}% → {o.To}%    Locked ¥{o.Delta:+#,0;-#,0;0}\nReviewed valuation ¥{o.Value:N0}, last profit ¥{o.LastProfit:N0}. Close D{o.Review}–D{o.Expires}.")) : BusinessText("无待交割报价。", "No pending offer."));
        var confirm = BusinessButton(page, "确认交割", "Confirm closing", () => XAct(() => x.ConfirmOffer(id)));
        var cancel = BusinessButton(page, "撤回报价", "Withdraw offer", () => XAct(() => x.CancelOffer(id)));
        void Availability() {
            var offer = x.S.Offers.Find(o=>o.Target==id);
            confirm.Disabled = offer == null || x.Day < offer.Review; cancel.Disabled = offer == null;
        }
        Availability(); BusinessDaily(Availability);
        if (x.Stake(id).Percent >= 51)
        {
            BusinessLabel(page, "下月经营政策", "Policy for next month");
            XSelect(page, Enumerable.Range(0, 3).Select(XPolicy), x.Stake(id).NextPolicy, p => XAct(() => x.SetPolicy(id, p)));
            BusinessButton(page, $"立项授权续作《{target.IpZh}》", Loc.InlineFormat($"Start licensed sequel: {target.IpEn}"), () => ExchangeStartSequel(id));
            if (!x.Stake(id).Integrated)
            {
                XLives(page, () => BusinessText($"并入制作组需要 {target.Team} 个空工位，当前可用 {_roomMgr.FreeWorkstations} 个。", Loc.InlineFormat($"The transfer requires {target.Team} empty workstations. Available: {_roomMgr.FreeWorkstations}.")));
                BusinessButton(page, $"并入 {target.Team} 人制作组并承担月薪", Loc.InlineFormat($"Transfer team of {target.Team} and assume payroll"), () => XAct(() => x.Integrate(id, () => ExchangeInstallTeam(id))));
            }
        }
        XLives(page, () => string.Join("\n", x.Stake(id).Reports.AsEnumerable().Reverse().Select(r => BusinessText($"D{r.Day}  利润 ¥{r.Profit}，分配 ¥{r.Distributed}，留存 ¥{r.Retained}，再投资 ¥{r.Invested}", Loc.InlineFormat($"D{r.Day}  Profit ¥{r.Profit}, payout ¥{r.Distributed}, retained ¥{r.Retained}, invested ¥{r.Invested}")))));
    }
    private static readonly (GameGenre Genre, GameTheme Theme)[] ExchangeLicenses = {
        (GameGenre.PZL,GameTheme.Modern), (GameGenre.ACT,GameTheme.School),
        (GameGenre.AVG,GameTheme.Mystery), (GameGenre.SLG,GameTheme.Space),
        (GameGenre.PZL,GameTheme.Modern), (GameGenre.RAC,GameTheme.Modern),
        (GameGenre.MUS,GameTheme.Cyberpunk), (GameGenre.ROG,GameTheme.DeepSea),
        (GameGenre.SIM,GameTheme.Space), (GameGenre.RPG,GameTheme.Fantasy)
    };
    private void ExchangeStartSequel(int id)
    {
        var target = ExchangeModel.Targets[id];
        if (Exchange.Stake(id).Percent < 51 || _devMgr.Projects.Any(p => ExchangeSeries(CatalogueOrigin(p)) == id && !p.IsReleased))
        {
            XAct(() => new("须控股且没有在制同系列项目。", "Requires control and no active project in this series."));
            return;
        }
        var predecessors = _devMgr.CompletedProjects.Where(p => ExchangeSeries(CatalogueOrigin(p)) == id).ToArray();
        var last = predecessors.LastOrDefault();
        var (genre, theme) = ExchangeLicenses[id];
        var project = _devMgr.CreateProject($"{BusinessText(target.IpZh, target.IpEn)} {predecessors.Length + 2}",
            genre, theme, Platform.PC, 6, MarketingStrategy.Normal, 0, ipName: target.IpEn,
            predScore: last?.FinalScore ?? 0, predSales: last?.Sales ?? 0);
        if (project == null) { XAct(() => new("项目未能立项。", "The project could not be started.")); return; }
        project.ExchangeFamilyId = id;
        CloseAll();
        _openDevPopup = new GameDevPopup(this);
        _openDevPopup.ShowAssignTeam(project);
    }
    private bool ExchangeInstallTeam(int id)
    {
        if (_teamMgr == null || _empMgr == null || _res == null) return false;
        var t = ExchangeModel.Targets[id];
        if (_roomMgr.FreeWorkstations < t.Team) return false;
        var members = Enumerable.Range(0, t.Team).Select(_ => _empMgr.GenerateRecruit()).ToList();
        _empMgr.Employees.AddRange(members); _res.TotalEmployees = _empMgr.Employees.Count;
        _teamMgr.CreateTeam(Loc.TrF("team.acquired_name", BusinessText(t.Zh, t.En)), members);
        _roomMgr.RefreshEmployees();
        _achMgr?.OnEmployeeChanged(_res.TotalEmployees);
        return true;
    }
}
