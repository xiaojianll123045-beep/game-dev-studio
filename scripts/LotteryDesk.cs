using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Kind = LotteryStation.Kind;
using Status = LotteryStation.Status;

public partial class GameManager
{
    // Lottery draws use the shared business day ID.
    private LotteryStation _lottery;
    private long? LotteryCampaignSeed => ReplayStreams is {} state ? unchecked((long)state.DomainSeed("lottery-station")) : null;
    // The booth issues physical tickets. Any print technology from the office equipment catalog suffices.
    private static readonly string[] LotteryPrinters = { "computer.dot", "computer.ink", "computer.laser" };
    private string LotteryPrinter() => LotteryPrinters.FirstOrDefault(WorldTechnology.IsAvailable);
    private bool LotteryCanSell() => HasStudioPack("lottery") && LotteryPrinter() != null;
    private string LotteryPrintRequirement() {
        var names = LotteryPrinters.Select(TechnologyMarketTitle).ToArray();
        return BusinessText($"出票需要本局已解锁的打印技术：{names[0]}、{names[1]}或{names[2]}。",
            Loc.InlineFormat($"Ticket printing requires {names[0]}, {names[1]} or {names[2]}."));
    }
    private LotteryStation Lottery => _lottery ??= LotteryStation.ParseJson("", LotteryTransfer, CampaignStartYear, BusinessDay, LotteryCampaignSeed, LotteryCanSell);
    private bool LotteryTransfer(long delta, string label)
    {
        if (_res == null) return false;
        if (delta < 0) return _res.SpendMoney(-delta, "lottery_purchase");
        _res.EarnMoney(delta, "lottery_prize");
        return true;
    }
    private void LotteryAdvanceDay()
    {
        var station = Lottery;
        int previous = station.Day;
        station.Advance(BusinessDay);
        var reminders = station.PrizeRemindersSince(previous);
        foreach (var draw in reminders.Draws)
            QueueIndustryInbox(new("lottery-prize", draw.Key, "draw", Value: draw.Value));
        foreach (var deadline in reminders.Deadlines)
            QueueIndustryInbox(new("lottery-prize", deadline.Key, "deadline", Value: deadline.Value));
    }
    private void NotifyScratchPrize(LotteryStation.Result result, bool batch = false)
    {
        if (result.revealedPrize <= 0) return;
        QueueIndustryInbox(new("lottery-prize", Lottery.Day, batch ? "scratch-batch" : "scratch",
            Subject: result.ticketId.ToString(System.Globalization.CultureInfo.InvariantCulture), Value: result.revealedPrize));
    }

    private bool LotteryNoticePending(IndustryInboxSource source) => source.Detail switch {
        "draw" => Lottery.HasUnclaimedDraw(source.Month),
        "deadline" => Lottery.HasUnclaimedDeadline(source.Month),
        "scratch" => long.TryParse(source.Subject, out long id) && Lottery.GetTicket(id)?.status == Status.WIN,
        "scratch-batch" => long.TryParse(source.Subject, out long id) && Lottery.GetBatch(id)?.winning > 0,
        _ => false
    };

    private string LotterySave() => Lottery.SaveJson();
    private static void ValidateLottery(string json) => LotteryStation.ParseJson(json, null, StudioCalendar.LegacyStartYear, null);
    private void LotteryLoad(string json) => _lottery = LotteryStation.ParseJson(json, LotteryTransfer, CampaignStartYear, BusinessDay, LotteryCampaignSeed, LotteryCanSell);

    private static string LotteryName(Kind kind) => BusinessText(LotteryStation.NameZh(kind), LotteryStation.NameEn(kind));
    private static string LotteryStatus(Status status) => status switch {
        Status.SEALED => BusinessText("待刮开", "Covered"), Status.PENDING => BusinessText("待开奖", "Awaiting draw"),
        Status.WIN => BusinessText("待兑奖", "Ready to claim"), Status.LOST => BusinessText("未中奖", "No prize"),
        Status.CLAIMED => BusinessText("已兑奖", "Claimed"), _ => BusinessText("已过期", "Expired") };
    private static readonly string[] LotterySymbolsZh = {"未刮开", "星星", "月亮", "太阳", "钻石", "铃铛", "樱桃"};
    private static readonly string[] LotterySymbolsEn = {"Covered", "Star", "Moon", "Sun", "Diamond", "Bell", "Cherry"};
    private static string LotterySymbol(int i) => BusinessText(LotterySymbolsZh[i], LotterySymbolsEn[i]);
    private string LotteryDate(int day)
    {
        return _calendar.DateOf(day)?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            ?? BusinessText($"第 {day} 天", Loc.InlineFormat($"Day {day}"));
    }
    private string LotteryIssue(Kind k, int issue, int drawDay) => k != Kind.LOTTO ? issue.ToString() :
        (LotteryDate(drawDay) is {Length: 10} date && date[4] == '-' ? date.Substring(2,2) : "") + issue.ToString("D3");
    private static string LotteryNumbers(Kind k, int[] front, int[] back) => k == Kind.DIGIT ? string.Concat(front) :
        string.Join("  ", front.Select(i => i.ToString("D2"))) + (back.Length == 0 ? "" : "   +   " + string.Join("  ", back.Select(i => i.ToString("D2"))));
    private static int[] LotteryParsePicks(string s) => s.Split(new[]{' ', ',', '，', '、', '\t'}, StringSplitOptions.RemoveEmptyEntries)
        .Select(x => int.TryParse(x, out int n) ? n : -1).ToArray();
    private static string LotteryFeedback(LotteryStation.Result r)
    {
        string en = r.code switch {
            LotteryStation.Code.OK when r.claimedCount > 0 => Loc.InlineFormat($"Claimed {r.claimedCount} ticket(s) for ¥{r.payout:N0}."),
            LotteryStation.Code.OK => "Done.", LotteryStation.Code.UNAVAILABLE => "Sales are closed for this issue.",
            LotteryStation.Code.INVALID_NUMBERS => "Check the count and range of your numbers.", LotteryStation.Code.INVALID_CELL => "Invalid cell.",
            LotteryStation.Code.NOT_FOUND => "Ticket or order not found.", LotteryStation.Code.WRONG_KIND => "This ticket does not support that action.",
            LotteryStation.Code.ALREADY_SCRATCHED => "Already revealed.", LotteryStation.Code.NOT_READY => "The result is not ready yet.",
            LotteryStation.Code.NO_PRIZE => "No prize to collect.", LotteryStation.Code.ALREADY_CLAIMED => "Already claimed.",
            LotteryStation.Code.EXPIRED => "The claim period has ended.", LotteryStation.Code.WALLET_REJECTED => "The studio account declined the transaction.",
            LotteryStation.Code.TICKET_LIMIT => "Ticket binder is full.", _ => "Enter a quantity from 1 to 100." };
        string text = BusinessText(r.message, en);
        if (r.revealedPrize > 0) text += BusinessText($"  新揭晓最高奖金 ¥{r.revealedPrize:N0}", Loc.InlineFormat($"  Largest new prize: ¥{r.revealedPrize:N0}"));
        return text;
    }
    private static HFlowContainer LotteryRow(VBoxContainer page)
    {
        var row = new HFlowContainer(); page.AddChild(row); return row;
    }
    private static Button LotteryChoice(HFlowContainer row, string zh, string en, Action action) =>
        LotteryChoice(row, BusinessText(zh, en), action);

    private static Button LotteryChoice(HFlowContainer row, string text, Action action)
    {
        var slot = new VBoxContainer(); row.AddChild(slot); return BusinessButton(slot, text, action);
    }
    private static LineEdit LotteryInput(VBoxContainer p, string hint, int maxLength)
    {
        var field = new LineEdit { PlaceholderText = hint, MaxLength = maxLength }; p.AddChild(field); return field;
    }
    private static void LotteryNumberPad(VBoxContainer page, LineEdit input, int maximum, int picks, string zh, string en)
    {
        var title = BusinessButton(page, zh, en, null);
        var grid = new GridContainer { Columns = 5, Visible = false }; page.AddChild(grid);
        title.Pressed += () => grid.Visible = !grid.Visible;
        var keys = new List<Button>();
        for (int i = 1; i <= maximum; i++) {
            int number = i;
            var slot = new VBoxContainer(); grid.AddChild(slot);
            void Toggle() {
                var selected = LotteryParsePicks(input.Text).Where(n => n >= 1 && n <= maximum).ToHashSet();
                if (!selected.Remove(number) && selected.Count < picks) selected.Add(number);
                input.Text = string.Join(" ", selected.OrderBy(n => n));
                Update(input.Text);
            }
            // Reserve the checked width before the first click so neighboring targets stay put.
            string checkedText = $"✓ {number:D2}";
            var key = BusinessButton(slot, checkedText, checkedText, Toggle);
            key.CustomMinimumSize = new Vector2(Math.Max(42f, key.GetMinimumSize().X), key.CustomMinimumSize.Y);
            keys.Add(key);
        }
        void Update(string value) {
            var selected = LotteryParsePicks(value).Where(n => n >= 1 && n <= maximum).ToHashSet();
            for (int i = 0; i < keys.Count; i++) {
                bool picked = selected.Contains(i + 1);
                keys[i].Text = (picked ? "✓ " : "") + (i + 1).ToString("D2");
                keys[i].Disabled = !picked && selected.Count >= picks;
            }
        }
        // LineEdit.Text set by quick pick does not emit TextChanged in Godot.
        grid.VisibilityChanged += () => Update(input.Text);
        input.TextChanged += Update; Update(input.Text);
    }
    private VBoxContainer LotteryPage(string zh, string en)
    {
        var p = BusinessPage(zh, en, BusinessSection.Lottery);
        var row = LotteryRow(p);
        foreach (var k in Enum.GetValues<Kind>()) LotteryChoice(row, LotteryStation.NameZh(k), LotteryStation.NameEn(k), () => LotteryShop(k));
        LotteryChoice(row, "我的票", "My tickets", () => LotteryBinder());
        LotteryChoice(row, "兑奖点", "Claim counter", () => LotteryBinder(true));
        return p;
    }
    private void ShowLotteryDesk() => LotteryShop(Kind.SCRATCH);
    private void LotteryShop(Kind kind)
    {
        if (!EnterStudioPack("lottery")) return;
        var p = LotteryPage(LotteryStation.NameZh(kind), LotteryStation.NameEn(kind));
        var rules = kind switch {
            Kind.SCRATCH => ("刮开六格，任意三颗相同的星星、月亮、太阳或钻石即中奖。", "Reveal all six cells. Three stars, moons, suns or diamonds win."),
            Kind.DRAW => ("从 1–15 选 3 个不同号码，顺序不限。", "Choose 3 different numbers from 1–15, in any order."),
            Kind.DIGIT => ("选择 000–999，允许重复。由末位起连续相同的位数决定奖金。", "Choose 000–999. Match consecutive digits from the right to win."),
            _ => ("前区 1–35 选 5 个，后区 1–12 选 2 个。区内不重复，两区分别对奖。", "Choose 5 from 1–35 and 2 from 1–12. Match each zone separately; no repeats within a zone.") };
        BusinessLabel(p, rules.Item1, rules.Item2);
        RegisterPageTutorial(p, "lottery_" + kind, LotteryName(kind), PlayPageGuides.LotteryShop(kind, rules));
        var schedule = BusinessLabel(p, "", "");
        var note = BusinessLabel(p, "", ""); note.Visible = false;
        void Feedback(Button source, LotteryStation.Result result) {
            // Keep failed purchases in context, including when expanded number pads fill the viewport.
            int before = source.GetIndex() - (note.GetIndex() < source.GetIndex() ? 1 : 0);
            p.MoveChild(note, before);
            note.Text = LotteryFeedback(result);
            note.Visible = true;
        }
        Button quickPick = null;
        LineEdit front = null, back = null;
        if (kind != Kind.SCRATCH) {
            front = LotteryInput(p, kind switch { Kind.DIGIT => "000–999", Kind.DRAW => "1 2 3", _ => BusinessText("前区，例如 1 2 3 4 5", "Front, e.g. 1 2 3 4 5") }, 40);
            if (kind == Kind.LOTTO) back = LotteryInput(p, BusinessText("后区，例如 1 2", "Back, e.g. 1 2"), 15);
            if (kind == Kind.DRAW) LotteryNumberPad(p,front,15,3,"点选 3 个号码","Pick 3 numbers");
            if (kind == Kind.LOTTO) {
                LotteryNumberPad(p,front,35,5,"点选前区 5 个号码","Pick 5 front numbers");
                LotteryNumberPad(p,back,12,2,"点选后区 2 个号码","Pick 2 back numbers");
            }
            quickPick = BusinessButton(p, "机选号码", "Quick pick", () => {
                if (kind == Kind.LOTTO) { var picks = Lottery.QuickPickLotto(); front.Text = string.Join(" ", picks[0]); back.Text = string.Join(" ", picks[1]); }
                else front.Text = kind == Kind.DIGIT ? string.Concat(Lottery.QuickPickDigits()) : string.Join(" ", Lottery.QuickPick());
                front.EmitSignal(LineEdit.SignalName.TextChanged, front.Text);
                if (back != null) back.EmitSignal(LineEdit.SignalName.TextChanged, back.Text);
            });
        }
        long price = LotteryStation.Price(kind);
        Button buy = null, bulk = null;
        buy = BusinessButton(p, $"购买一张 · ¥{price}", Loc.InlineFormat($"Buy one · ¥{price}"), () => {
            var r = kind switch { Kind.SCRATCH => Lottery.BuyScratch(), Kind.DRAW => Lottery.BuyDraw(LotteryParsePicks(front.Text)),
                Kind.DIGIT => Lottery.BuyDigit(front.Text.Trim().Select(c => c - '0').ToArray()),
                _ => Lottery.BuyLotto(LotteryParsePicks(front.Text), LotteryParsePicks(back.Text)) };
            if (r.Ok()) LotteryTicket(r.ticketId, () => LotteryShop(kind)); else Feedback(buy, r);
        });
        BusinessLabel(p, "批量购票 · 每张独立机选", "Bulk purchase · independent quick picks");
        var quantity = LotteryInput(p, "1–100", 3); quantity.Text = "10";
        var presets = LotteryRow(p);
        foreach (int n in new[]{10,25,50,100}) LotteryChoice(presets, n.ToString(), n.ToString(), () => { quantity.Text = n.ToString(); quantity.EmitSignal(LineEdit.SignalName.TextChanged, quantity.Text); });
        bulk = BusinessButton(p, "", "", () => {
            int.TryParse(quantity.Text, out int n);
            var r = Lottery.BuyBulk(kind, n);
            if (r.Ok()) LotteryOrder(r.ticketId, () => LotteryShop(kind)); else Feedback(bulk, r);
        });
        var stats = BusinessLabel(p, "", "");
        void Update() {
            bool open = Lottery.SalesAvailable();
            var (next, issue, latest) = kind switch {
                Kind.DRAW => (Lottery.NextDrawDay(), Lottery.LatestDraw()?.issue + 1 ?? 1, Lottery.LatestDraw()),
                Kind.DIGIT => (Lottery.NextDigitDay(), Lottery.NextDigitIssue(), Lottery.LatestDigitDraw()),
                Kind.LOTTO => (Lottery.NextLottoDay(), Lottery.NextLottoIssue(), Lottery.LatestLottoDraw()),
                _ => (0, 0, (LotteryStation.Draw)null) };
            schedule.Text = !open ? LotteryPrintRequirement() : kind == Kind.SCRATCH ?
                BusinessText("兑奖期至购票后第 90 天（含）。", "Claim through the 90th day after purchase.") :
                BusinessText($"每 7 天开奖。下期 {LotteryIssue(kind, issue, next)} · {LotteryDate(next)}", Loc.InlineFormat($"Weekly draw. Next issue {LotteryIssue(kind, issue, next)} · {LotteryDate(next)}"));
            if (open && LotteryPrinter() is string printer)
                schedule.Text += "\n" + TechnologyMarketTitle(printer) + " · " + FacilityOrigin(printer);
            if (quickPick != null) quickPick.Disabled = !open;
            if (open && latest != null) schedule.Text += "\n" + BusinessText("最近开奖", "Last draw") + $"  {LotteryDate(latest.day)}   {LotteryNumbers(kind, latest.Numbers(), latest.BackNumbers())}";
            buy.Disabled = !open || _res.Money < price;
            bool valid = int.TryParse(quantity.Text, out int count) && count is >= 1 and <= LotteryStation.MAX_BULK_TICKETS;
            bulk.Disabled = !open || !valid || _res.Money < count * price;
            bulk.Text = valid ? BusinessText($"确认购买 {count} 张 · ¥{count * price:N0}", Loc.InlineFormat($"Buy {count} tickets · ¥{count * price:N0}")) : BusinessText("请输入 1–100 张", "Enter 1–100 tickets");
            if (kind == Kind.LOTTO) stats.Text = LotteryTotals(Lottery.LottoStatistics());
            else if (kind == Kind.SCRATCH) {
                var s = Lottery.GetScratchStatistics();
                stats.Text = BusinessText($"共购 {s.purchased} 张 · 刮完 {s.finished} · 中奖 {s.won}", Loc.InlineFormat($"Bought {s.purchased} · Revealed {s.finished} · Winners {s.won}")) + "\n" +
                    string.Join("   ", Enumerable.Range(1,6).Select(i => $"{LotterySymbol(i)} {s.SymbolCount(i)}")) + "\n" + LotteryMoney(s.Spent(),s.received,s.claimable) + LotteryIncomplete(s.complete);
            } else stats.Visible = false;
        }
        quantity.TextChanged += _ => Update(); Update(); BusinessDaily(Update);
        LotteryPrizeTable(p, kind);
    }
    private static void LotteryPrizeTable(VBoxContainer p, Kind kind)
    {
        var heading = BusinessLabel(p, "固定奖金与概率", "Fixed prizes and odds"); heading.AddThemeFontSizeOverride("font_size",18);
        var (prizes, english) = kind switch {
            Kind.SCRATCH => (LotteryStation.ScratchPrizes(), new[]{"Three diamonds", "Three suns", "Three moons", "Three stars", "No prize"}),
            Kind.DRAW => (LotteryStation.DrawPrizes(), new[]{"3 matches", "2 matches", "1 match", "0 matches"}),
            Kind.DIGIT => (LotteryStation.DigitPrizes(), new[]{"All 3 digits", "Last 2 only", "Last digit only", "Last digit differs"}),
            _ => (LotteryStation.LottoPrizes(), new[]{"Tier 1 · 5+2", "Tier 2 · 5+1", "Tier 3 · 5+0", "Tier 4 · 4+2", "Tier 5 · 4+1", "Tier 6 · 3+2", "Tier 7 · 4+0", "Tier 8 · 3+1 / 2+2", "Tier 9 · 3+0 / 2+1 / 1+2 / 0+2", "No prize"}) };
        for (int i = 0; i < prizes.Count; i++) {
            var v = prizes[i]; string value = $"   ¥{v.amount:N0}   ·   {v.outcomes:N0} / {v.totalOutcomes:N0}";
            BusinessLabel(p, v.name + value, english[i] + value);
        }
    }
}
