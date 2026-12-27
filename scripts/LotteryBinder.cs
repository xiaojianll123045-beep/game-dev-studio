using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Kind = LotteryStation.Kind;
using Status = LotteryStation.Status;

public partial class GameManager
{
    private const int LotteryPageSize = 10;
    private static string LotteryMoney(long spent, long received, long claimable) => BusinessText(
        $"购票 ¥{spent:N0}  ·  已兑 ¥{received:N0}  ·  净损益 ¥{received-spent:N0}  ·  待兑 ¥{claimable:N0}",
        Loc.InlineFormat($"Spent ¥{spent:N0}  ·  Collected ¥{received:N0}  ·  Net ¥{received-spent:N0}  ·  Unclaimed ¥{claimable:N0}"));
    private static string LotteryIncomplete(bool complete) => complete ? "" : "\n" + BusinessText("旧档的部分归档明细缺失。", "Some archived records are missing from this legacy save.");
    private static string LotteryTotals(LotteryStation.Statistics s) => BusinessText($"累计购票 {s.purchased:N0} 张", Loc.InlineFormat($"Tickets bought: {s.purchased:N0}")) + "\n" + LotteryMoney(s.spent,s.received,s.claimable) + LotteryIncomplete(s.complete);
    private static void LotteryEmpty(VBoxContainer box)
    {
        foreach (Node child in box.GetChildren()) { box.RemoveChild(child); child.QueueFree(); }
    }
    // The jump field survives daily updates while list rows change underneath it.
    private sealed class LotteryPager
    {
        internal int Index;
        private int _pages;
        private readonly Button _prev, _next;
        private readonly Label _counter;
        internal LotteryPager(VBoxContainer p, Action update, int initial) {
            Index = initial;
            var row = LotteryRow(p);
            _prev = LotteryChoice(row, "上一页", "Previous", () => { Index--; update(); });
            _counter = new Label(); _counter.AddThemeColorOverride("font_color", DeskInk); row.AddChild(_counter);
            _next = LotteryChoice(row, "下一页", "Next", () => { Index++; update(); });
            var jump = new LineEdit { PlaceholderText = BusinessText("页码", "Page"), MaxLength = 6, CustomMinimumSize = new Vector2(76, 0) }; row.AddChild(jump);
            void Go() { if (int.TryParse(jump.Text, out int n)) { Index = Math.Clamp(n,1,_pages)-1; update(); } }
            LotteryChoice(row, "跳转", "Go", Go); jump.TextSubmitted += _ => Go();
        }
        internal int Offset(int count) {
            _pages = Math.Max(1,(count + LotteryPageSize - 1) / LotteryPageSize); Index = Math.Clamp(Index,0,_pages-1);
            _prev.Disabled = Index == 0; _next.Disabled = Index == _pages-1; _counter.Text = $" {Index+1} / {_pages} ";
            return Index * LotteryPageSize;
        }
    }
    private static void LotteryConfirm(VBoxContainer p, string zh, string en, Action action)
    {
        var box = new VBoxContainer(); p.AddChild(box);
        var launch = BusinessButton(box, zh, en, null);
        var choices = LotteryRow(box); choices.Visible = false;
        launch.Pressed += () => { launch.Visible = false; choices.Visible = true; };
        LotteryChoice(choices, Loc.Tr("ui.confirm"), action);
        LotteryChoice(choices, Loc.Tr("ui.cancel"), () => { choices.Visible = false; launch.Visible = true; });
    }
    private void LotteryHistogram(VBoxContainer p, Func<SortedDictionary<long,long>> get)
    {
        var label = BusinessLabel(p, "", ""); label.Visible = false;
        void Refresh() {
            if (!label.Visible) return;
            var counts = get(); label.Text = counts.Count == 0 ? BusinessText("暂无已揭晓票券", "No known outcomes yet") :
                string.Join("   ·   ", counts.Select(kv => $"¥{kv.Key:N0} × {kv.Value:N0}"));
        }
        BusinessButton(p, "奖金分布", "Prize distribution", () => { label.Visible = !label.Visible; Refresh(); });
        BusinessDaily(Refresh);
    }
    private void LotteryBinder(bool redemption = false, bool? batches = null, bool sorted = false, int initial = 0, Kind? kind = null, bool onlyWins = false)
    {
        if (!EnterStudioPack("lottery")) return;
        var p = LotteryPage(redemption ? "兑奖点" : "我的票", redemption ? "Claim counter" : "My tickets");
        string topic = redemption ? "lottery_claim" : "lottery_binder";
        if (PlayPageGuides.HasExpandedText)
            RegisterPageTutorial(p, topic, redemption ? BusinessText("兑奖点", "Claim counter") : BusinessText("我的票", "My tickets"),
                redemption ? PlayPageGuides.LotteryClaim : PlayPageGuides.LotteryBinder);
        else
            RegisterLesson(p, topic, "money.lottery");
        bool winners = redemption || onlyWins;
        Action refresh = null;
        var totals = BusinessLabel(p, "", "");
        var note = BusinessLabel(p, "", ""); note.Visible = false;
        var claim = BusinessButton(p, "全部兑奖", "Claim all", () => { note.Text = LotteryFeedback(Lottery.ClaimAll()); note.Visible = true; refresh(); });
        if (!redemption) {
            LotteryConfirm(p, "清理已结算票券（保留累计统计）", "Clear settled tickets (keep lifetime totals)", () => {
                Lottery.ClearSettledTickets(); Lottery.ClearSettledBatches(); LotteryBinder(false,batches,sorted,0,kind,onlyWins);
            });
        }
        LotteryHistogram(p, Lottery.PrizeCounts);
        var row = LotteryRow(p);
        var singlesTab = LotteryChoice(row,"散票","Singles", () => LotteryBinder(redemption,false,sorted,0,kind,onlyWins));
        var ordersTab = LotteryChoice(row,"批次","Orders", () => LotteryBinder(redemption,true,sorted,0,kind,onlyWins));
        LotteryChoice(row, sorted ? "排序 · 奖金优先" : "排序 · 最新购票", sorted ? "Sort · Prize" : "Sort · Newest", () => LotteryBinder(redemption,batches,!sorted,0,kind,onlyWins));
        if (!redemption) LotteryChoice(row, onlyWins ? "显示全部" : "只看待兑奖", onlyWins ? "Show all" : "Claimable only", () => LotteryBinder(false,batches,sorted,0,kind,!onlyWins));
        var filter = new OptionButton(); filter.AddItem(BusinessText("全部票种","All games"));
        foreach (var k in Enum.GetValues<Kind>()) filter.AddItem(LotteryName(k));
        filter.Selected = kind.HasValue ? (int)kind.Value + 1 : 0; row.AddChild(filter);
        filter.ItemSelected += i => LotteryBinder(redemption,batches,sorted,0,i == 0 ? null : (Kind)(i-1),onlyWins);
        var pager = new LotteryPager(p, () => refresh(), initial);
        var rows = new VBoxContainer(); p.AddChild(rows);
        void Back() => LotteryBinder(redemption,batches,sorted,pager.Index,kind,onlyWins);
        void Update() {
            var s = Lottery.GetStatistics(); totals.Text = LotteryTotals(s); claim.Disabled = s.claimable == 0;
            LotteryEmpty(rows);
            int count;
            // On entry (including before a draw), surface singles when there are no matching orders.
            // Explicit tab choices stay put as filters and daily results change.
            int orderCount = batches == false ? 0 : Lottery.CountBatches(kind,winners);
            bool showOrders = batches ?? (orderCount > 0);
            singlesTab.Disabled = !showOrders;
            ordersTab.Disabled = showOrders;
            if (showOrders) {
                count = orderCount;
                var page = Lottery.BatchPage(kind, winners, pager.Offset(count), LotteryPageSize, sorted);
                foreach (var b in page) {
                    string caption = $"#{b.id}  {LotteryName(b.kind)} × {b.quantity}   ·   " + BusinessText($"待兑 ¥{b.claimable:N0} / 总奖金 ¥{b.totalPrize:N0}", Loc.InlineFormat($"Unclaimed ¥{b.claimable:N0} / prizes ¥{b.totalPrize:N0}"));
                    BusinessButton(rows, caption, caption, () => LotteryOrder(b.id,Back,winners,sorted));
                }
            } else {
                var tickets = Lottery.Tickets().Where(t => (!kind.HasValue || t.kind == kind) && (!winners || t.status == Status.WIN));
                if (sorted) tickets = tickets.OrderByDescending(t => t.prize);
                var list = tickets.ToList(); count = list.Count;
                foreach (var t in list.Skip(pager.Offset(count)).Take(LotteryPageSize)) LotteryTicketLink(rows,t,Back);
            }
            if (count == 0) {
                if (showOrders) BusinessLabel(rows, winners ? "没有符合条件的待兑批次。" : "没有相符批次。", winners ? "No matching orders to claim." : "No matching orders.");
                else BusinessLabel(rows, winners ? "没有符合条件的待兑散票。" : "没有相符散票。", winners ? "No matching single tickets to claim." : "No matching single tickets.");
            }
        }
        refresh = Update; refresh(); BusinessDaily(refresh);
    }
    private void LotteryTicketLink(VBoxContainer rows, LotteryStation.Ticket t, Action back)
    {
        string caption = $"#{t.id}   {LotteryName(t.kind)}   ·   {LotteryStatus(t.status)}" + (t.prize > 0 ? $"   ¥{t.prize:N0}" : "");
        BusinessButton(rows, caption, caption, () => LotteryTicket(t.id,back));
    }
    private void LotteryOrder(long id, Action back, bool winners = false, bool sorted = false, int initial = 0)
    {
        var p = LotteryPage($"批次 #{id}",$"Order #{id}");
        if (PlayPageGuides.HasExpandedText)
            RegisterPageTutorial(p, "lottery_order", BusinessText("批次详情", "Lottery order"), PlayPageGuides.LotteryOrder);
        else
            RegisterLesson(p, "lottery_order", "money.lottery");
        BusinessButton(p,"返回","Back",back);
        var summary = BusinessLabel(p,"", ""); var note = BusinessLabel(p,"", ""); note.Visible = false;
        Action refresh = null;
        void Act(LotteryStation.Result r) { NotifyScratchPrize(r, batch: true); note.Text = LotteryFeedback(r); note.Visible = true; refresh(); }
        var scratch = BusinessButton(p,"揭晓整批","Reveal order", () => Act(Lottery.ScratchBatch(id)));
        var claim = BusinessButton(p,"整批兑奖","Claim order", () => Act(Lottery.ClaimBatch(id)));
        var clear = new VBoxContainer(); p.AddChild(clear);
        LotteryConfirm(clear,"清理此批次","Clear this order", () => { if (Lottery.ClearSettledBatch(id)) back(); else refresh(); });
        LotteryHistogram(p, () => Lottery.BatchPrizeCounts(id));
        var row = LotteryRow(p);
        LotteryChoice(row, winners ? "显示全部" : "只看待兑奖", winners ? "Show all" : "Claimable only", () => LotteryOrder(id,back,!winners,sorted));
        LotteryChoice(row, sorted ? "排序 · 奖金优先" : "排序 · 票号", sorted ? "Sort · Prize" : "Sort · Ticket ID", () => LotteryOrder(id,back,winners,!sorted));
        var pager = new LotteryPager(p, () => refresh(), initial); var rows = new VBoxContainer(); p.AddChild(rows);
        void ReturnHere() => LotteryOrder(id,back,winners,sorted,pager.Index);
        void Update() {
            var b = Lottery.GetBatch(id);
            if (b == null) { back(); return; }
            summary.Text = $"{LotteryName(b.kind)} × {b.quantity:N0}   ·   {LotteryDate(b.purchaseDay)}" +
                (b.issue > 0 ? BusinessText($"   第 {LotteryIssue(b.kind,b.issue,b.drawDay)} 期 · {LotteryDate(b.drawDay)} 开奖", Loc.InlineFormat($"   Issue {LotteryIssue(b.kind,b.issue,b.drawDay)} · Draw {LotteryDate(b.drawDay)}")) : "") + "\n" +
                BusinessText($"待刮 {b.covered} · 待开奖 {b.pending} · 未中 {b.lost} · 待兑 {b.winning} · 已兑 {b.claimed} · 过期 {b.expired}",
                    Loc.InlineFormat($"Covered {b.covered} · Pending {b.pending} · Lost {b.lost} · Unclaimed {b.winning} · Claimed {b.claimed} · Expired {b.expired}")) + "\n" +
                LotteryMoney(b.spent,b.received,b.claimable) + "\n" + BusinessText("兑奖截止 ","Claim through ") + LotteryDate(b.claimUntilDay);
            scratch.Visible = b.covered > 0; claim.Visible = b.winning > 0; clear.Visible = Lottery.CanClearBatch(id);
            int offset = pager.Offset(winners ? b.winning : b.quantity);
            LotteryEmpty(rows); foreach (var t in Lottery.BatchTickets(id,winners ? Status.WIN : null,offset,LotteryPageSize,sorted)) LotteryTicketLink(rows,t,ReturnHere);
        }
        refresh = Update; refresh(); BusinessDaily(refresh);
    }
    private void LotteryTicket(long id, Action back)
    {
        var ticket = Lottery.GetTicket(id); if (ticket == null) { back(); return; }
        var p = LotteryPage($"票券 #{id}",$"Ticket #{id}");
        if (PlayPageGuides.HasExpandedText)
            RegisterPageTutorial(p, "lottery_ticket", BusinessText("票券详情", "Lottery ticket"),
                ticket.kind == Kind.SCRATCH ? PlayPageGuides.LotteryScratchTicket : PlayPageGuides.LotteryDrawTicket);
        else
            RegisterLesson(p, "lottery_ticket", "money.lottery");
        BusinessButton(p,"返回","Back",back);
        bool sports = ticket.kind == Kind.LOTTO;
        if (sports) {
            var paper = new PanelContainer(); var style = new StyleBoxFlat { BgColor = new Color("fff6e4"), BorderColor = new Color("aa8e62"),
                ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 10, ContentMarginBottom = 10 };
            style.SetBorderWidthAll(2); paper.AddThemeStyleboxOverride("panel",style); p.AddChild(paper);
            var body = new VBoxContainer(); paper.AddChild(body); p = body;
            BusinessLabel(p,"中国体育彩票 · 超级大乐透","Sports Lottery · Super Lotto").AddThemeFontSizeOverride("font_size",20);
        }
        BusinessLabel(p,$"{LotteryName(ticket.kind)}   ·   票价 ¥{LotteryStation.Price(ticket.kind)}   ·   购票 {LotteryDate(ticket.purchaseDay)}",
            Loc.InlineFormat($"{LotteryName(ticket.kind)}   ·   Price ¥{LotteryStation.Price(ticket.kind)}   ·   Purchased {LotteryDate(ticket.purchaseDay)}"));
        if (ticket.issue > 0) {
            string issue = LotteryIssue(ticket.kind,ticket.issue,ticket.drawDay);
            BusinessLabel(p,$"第 {issue} 期   ·   开奖 {LotteryDate(ticket.drawDay)}",Loc.InlineFormat($"Issue {issue}   ·   Draw {LotteryDate(ticket.drawDay)}"));
            string picks = LotteryNumbers(ticket.kind,ticket.Numbers(), ticket.BackNumbers());
            BusinessLabel(p, (sports ? "前区 + 后区  " : "我的号码  ") + picks, (sports ? "Front + back  " : "My numbers  ") + picks);
        }
        var result = BusinessLabel(p,"", ""); var note = BusinessLabel(p,"", ""); note.Visible = false;
        Action refresh = null;
        void Act(LotteryStation.Result r) { NotifyScratchPrize(r); note.Text = LotteryFeedback(r); note.Visible = true; refresh(); }
        var cells = new List<Button>(); Button reveal = null;
        if (ticket.kind == Kind.SCRATCH) {
            var grid = new GridContainer { Columns = 3 }; p.AddChild(grid);
            for (int i = 0; i < LotteryStation.SCRATCH_CELLS; i++) {
                int cell = i; var slot = new VBoxContainer(); grid.AddChild(slot);
                cells.Add(BusinessButton(slot,"","", () => Act(Lottery.Scratch(id,cell))));
            }
            reveal = BusinessButton(p,"全部刮开","Reveal all cells", () => Act(Lottery.Scratch(id)));
        }
        var claim = BusinessButton(p,"领取奖金","Claim prize", () => Act(Lottery.Claim(id)));
        void Update() {
            var t = Lottery.GetTicket(id); if (t == null) { back(); return; }
            var text = LotteryStatus(t.status) + $"    ¥{t.prize:N0}   ·   " + BusinessText("兑奖截止 ", "Claim through ") + LotteryDate(t.claimUntilDay);
            if (t.matches >= 0) {
                text += "\n" + BusinessText("开奖号码  ","Winning numbers  ") + LotteryNumbers(t.kind,t.WinningNumbers(),t.WinningBackNumbers());
                text += sports ? BusinessText($"   ·   命中 {t.frontMatches}+{t.backMatches}",Loc.InlineFormat($"   ·   Matches {t.frontMatches}+{t.backMatches}")) : BusinessText($"   ·   命中 {t.matches}",Loc.InlineFormat($"   ·   Matches {t.matches}"));
                if (t.prizeTier != 0) text += BusinessText($"   ·   {t.prizeTier} 等奖",Loc.InlineFormat($"   ·   Tier {t.prizeTier}"));
            }
            if (cells.Count > 0) {
                var symbols = t.ScratchCells();
                for (int i = 0; i < symbols.Length; i++) { cells[i].Text = $"{i+1} · {LotterySymbol(symbols[i])}"; cells[i].Disabled = symbols[i] != 0 || t.status != Status.SEALED; }
                reveal.Visible = t.status == Status.SEALED;
            }
            result.Text = text; claim.Visible = t.status == Status.WIN;
        }
        refresh = Update; refresh(); BusinessDaily(refresh);
    }
}
