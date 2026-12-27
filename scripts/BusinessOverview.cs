using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void ShowBusinessHub()
    {
        var page = BusinessPage("经营中心", "Business desk", BusinessSection.Hub);
        AddWindowGuide(page, "business");
        page.AddChild(WorkspaceUi.ActionButton(Loc.Tr("automation.title"), ShowAutomationDesk));
        var packs = BusinessButton(page, "经营礼包", "Studio packs", ShowBusinessPacks);
        BusinessButtonColors(packs, new Color("6f5135"), Colors.White);
        var grid = new GridContainer { Name = "Departments", Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 10);
        page.AddChild(grid);
        void FitCards() => grid.Columns = page.Size.X >= 830 ? 3 : 1;
        page.Resized += FitCards;
        FitCards();

        var studio = BusinessHubCard(grid, BusinessSection.Software, "软件工作台", "Software studio", () => {
            if (_software.Current is {} project) ShowSoftwareProduction(project);
            else if (VoiceProjectOccupied) ShowVoiceDesk();
            else if (_side.Shelf.Count > 0 || _side.Jobs.Count > 0) ShowSideSoftwareDesk();
            else ShowSoftwarePlan();
        });
        var market = BusinessHubCard(grid, BusinessSection.Exchange, "证券交易所", "Stock exchange", () => {
            _exchangeTab = Exchange.S.Orders.Count > 0 ? 1 : 0;
            _exchangeNotice = default;
            ShowExchangeDesk();
        });
        long claimable = 0;
        var lottery = BusinessHubCard(grid, BusinessSection.Lottery, "彩票销售站", "Lottery counter", () => {
            if (claimable > 0) LotteryBinder(true); else ShowLotteryDesk();
        });

        AddBusinessCashSummary(page);
        BusinessButton(page, "打开账本", "Open ledger", ShowFinancePanel);
        var advisorSummary = BusinessLabel(page, "", "");
        advisorSummary.Name = "MarketAdvisorSummary";
        BusinessButton(page, "市场顾问", "Market advisor", ShowMarketAdvisor).Name = "MarketAdvisor";
        var diary = new PanelContainer();
        diary.AddThemeStyleboxOverride("panel", BusinessSurface(new Color("e2eae4"), 16, 11));
        page.AddChild(diary);
        var calendar = new VBoxContainer(); diary.AddChild(calendar);
        var calendarTitle = BusinessLabel(calendar, "经营日历", "Business calendar");
        Theme.ApplyLabel(calendarTitle, 17, DeskTeal);
        var dates = BusinessLabel(calendar, "", "");
        dates.Name = "U07CalendarEvents";
        void Refresh()
        {
            advisorSummary.Text = MarketAdvisorSummary();
            var project = _software.Current;
            var voice = _voice.Releases.FirstOrDefault(v => v.Published == 0);
            studio.info.Text = project != null ? SoftwareProgressText(project) : voice != null ? $"{voice.Name}   ·   {voice.Work * 100.0 / voice.Required:F0}%" :
                _side.Jobs.Count + _side.Shelf.Count > 0 ? BusinessText($"并行工单 {_side.Jobs.Count}  ·  待发行 {_side.Shelf.Count}", Loc.InlineFormat($"Team orders {_side.Jobs.Count}  ·  On shelf {_side.Shelf.Count}")) :
                BusinessText("主档期空闲，可以规划新软件。", "Your main team is available for a new product.");
            studio.open.Text = project != null ? BusinessText("继续项目", "Continue project") : voice != null ? BusinessText("查看声库", "Open voice bank") :
                _side.Jobs.Count + _side.Shelf.Count > 0 ? BusinessText("查看团队与货架", "Open teams & shelf") : BusinessText("规划新软件", "Plan new software");
            var x = Exchange;
            market.info.Text = (x.Open ? BusinessText("今日开市", "Market open") : BusinessText("周末休市", "Weekend close")) + "\n" +
                BusinessText($"现货持仓 {x.S.Spot.Count} 只  ·  在途委托 {x.S.Orders.Count} 笔", Loc.InlineFormat($"Spot positions {x.S.Spot.Count}  ·  Open orders {x.S.Orders.Count}"));
            market.open.Text = x.S.Orders.Count > 0 ? BusinessText("管理委托", "Manage orders") : BusinessText("查看行情", "View quotes");
            var tickets = Lottery.GetStatistics(); claimable = tickets.claimable;
            lottery.info.Text = BusinessText($"累计购票 {tickets.purchased:N0} 张\n待兑奖 ¥{claimable:N0}", Loc.InlineFormat($"Tickets bought {tickets.purchased:N0}\nReady to claim ¥{claimable:N0}"));
            lottery.open.Text = claimable > 0 ? BusinessText("领取奖金", "Collect winnings") : BusinessText("去选票", "Browse tickets");
            var labels = StorebizText.Current;
            void MarkLocked(string id, (Label info, Button open) card)
            {
                if (HasStudioPack(id)) return;
                var pack = Array.Find(StudioPacks, entry => entry.Id == id);
                card.info.Text = $"{labels.RevenueGoal} ¥{pack.Revenue:N0} · {labels.Pack} ¥{pack.Price:N0}";
                card.open.Text = labels.ViewPack;
            }
            MarkLocked("software", studio);
            MarkLocked("exchange", market);
            MarkLocked("lottery", lottery);
            market.info.Text += "\n" + (HasStudioPack("exchange")
                ? BusinessText("上市治理：游戏公司股市 → 发行人治理", "Listing: Studio stock market → Issuer governance")
                : labels.ListingPath);
            int settlement = _calendar.Start(_calendar.MonthOf(BusinessDay) + 1) + 1;
            string dayLine(int day, string zh, string en) => BusinessText($"第 {day} 天    {zh}", Loc.InlineFormat($"Day {day}    {en}"));
            var events = new System.Collections.Generic.List<(int day, string text)> {
                (settlement, dayLine(settlement, "下月开始，结算软件应收款", Loc.Inline("Next month begins and software receipts settle")))
            };
            if (project?.LaunchDay > BusinessDay) events.Add((project.LaunchDay, dayLine(project.LaunchDay, $"《{project.Name}》上线", Loc.InlineFormat($"{project.Name} launches"))));
            if (!x.Open) { int next = BusinessDay + 1; while (!ExchangeModel.Weekday(next)) next++; events.Add((next, dayLine(next, "交易所恢复交易", Loc.Inline("The stock exchange reopens")))); }
            dates.Text = string.Join("\n", events.OrderBy(e => e.day).Select(e => e.text));
        }
        Refresh(); BusinessDaily(Refresh);
    }

    private void AddBusinessCashSummary(VBoxContainer page)
    {
        var strip = new PanelContainer();
        strip.AddThemeStyleboxOverride("panel", BusinessSurface(DeskInk, 15, 10));
        page.AddChild(strip);
        var balances = new GridContainer { Columns = 3 };
        balances.AddThemeConstantOverride("h_separation", 14);
        strip.AddChild(balances);
        Label Metric(string caption)
        {
            var column = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            column.AddThemeConstantOverride("separation", 1);
            balances.AddChild(column);
            Theme.ApplyLabel(BusinessLabel(column, caption), 12, DeskMint);
            var value = BusinessLabel(column, "", "");
            Theme.ApplyLabel(value, 20, DeskPaper);
            return value;
        }
        var labels = StorebizText.Current;
        var income = Metric(labels.CashIn);
        var outflow = Metric(labels.CashOut);
        var net = Metric(BusinessText("本月净现金流", "Net cash flow"));
        void Resize() => balances.Columns = page.Size.X < 560 ? 1 : 3;
        page.Resized += Resize; Resize();
        (float incoming, float outgoing) last = (-1, -1);
        void UpdateCash()
        {
            // The ledger retains the closed month's totals until the next transaction.
            float incoming = _res.MonthlyLedgerClosed ? 0 : _res.MonthlyIncome;
            float outgoing = _res.MonthlyLedgerClosed ? 0 : _res.MonthlyExpense;
            if ((incoming, outgoing) == last) return;
            last = (incoming, outgoing);
            income.Text = $"¥{incoming:N0}";
            outflow.Text = $"¥{outgoing:N0}";
            float difference = incoming - outgoing;
            net.Text = difference == 0 ? "¥0" : (difference > 0 ? "+" : "−") + $"¥{Math.Abs(difference):N0}";
            net.AddThemeColorOverride("font_color", difference < 0 ? DeskGold : DeskMint);
        }
        UpdateCash(); _refreshBusinessHeader += UpdateCash;
    }

    private static (Label info, Button open) BusinessHubCard(GridContainer grid, BusinessSection section, string zh, string en, Action enter)
    {
        var card = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var paper = BusinessSurface(DeskPaper, 0, 0, 8);
        paper.ShadowColor = new Color(0, 0, 0, .14f); paper.ShadowSize = 2; paper.ShadowOffset = new(0, 2);
        card.AddThemeStyleboxOverride("panel", paper); grid.AddChild(card);
        var contents = new VBoxContainer(); contents.AddThemeConstantOverride("separation", 0); card.AddChild(contents);
        Color accent = BusinessAccent(section);
        var art = new Control { CustomMinimumSize = new(0, 76), MouseFilter = Control.MouseFilterEnum.Ignore };
        contents.AddChild(art);
        art.Draw += () => DrawDepartmentArt(art, section, accent);
        var inner = new MarginContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        inner.AddThemeConstantOverride("margin_left", 14); inner.AddThemeConstantOverride("margin_right", 14);
        inner.AddThemeConstantOverride("margin_top", 8); inner.AddThemeConstantOverride("margin_bottom", 12);
        contents.AddChild(inner);
        var body = new VBoxContainer(); body.AddThemeConstantOverride("separation", 7); inner.AddChild(body);
        var heading = BusinessLabel(body, zh, en); Theme.ApplyLabel(heading, 20, accent);
        var info = BusinessLabel(body, "", ""); info.SizeFlagsVertical = Control.SizeFlags.ExpandFill; info.CustomMinimumSize = new(0, 45);
        var open = BusinessButton(body, "", "", enter); BusinessButtonColors(open, accent, Colors.White);
        return (info, open);
    }

    // These are department signs, independent of the live market chart and ticket numbers.
    private static void DrawDepartmentArt(Control art, BusinessSection section, Color bg)
    {
        var size = art.Size;
        var ink = new Color("f8edcf"); var tint = bg.Lightened(.48f);
        art.DrawRect(new Rect2(Vector2.Zero, size), bg);
        for (int x = 12; x < size.X; x += 18)
            for (int y = 11; y < size.Y; y += 18) art.DrawCircle(new Vector2(x, y), 1, tint);
        art.DrawSetTransform(new Vector2(Mathf.Round(size.X / 2) - 56, 8));
        if (section == BusinessSection.Software)
        {
            art.DrawRect(new Rect2(9, 4, 92, 49), bg); art.DrawRect(new Rect2(9, 4, 92, 49), ink, false, 2);
            art.DrawLine(new(10, 16), new(100, 16), ink, 2);
            for (int i = 0; i < 3; i++) art.DrawCircle(new(17 + i * 7, 10), 1.6f, ink);
            art.DrawPolyline(new Vector2[] {new(28, 24), new(36, 31), new(28, 38)}, ink, 3, true);
            art.DrawLine(new(43, 38), new(61, 38), tint, 3); art.DrawLine(new(32, 58), new(78, 58), ink, 2);
        }
        else if (section == BusinessSection.Exchange)
        {
            int[] levels = { 34, 26, 33, 22, 12, 17, 8 };
            for (int i = 0; i < levels.Length; i++)
            {
                int x = 11 + 15 * i, y = levels[i];
                art.DrawLine(new(x, y - 6), new(x, y + 20), ink, 2);
                art.DrawRect(new Rect2(x - 4, y, 9, 12), i % 3 == 2 ? tint : ink);
            }
            art.DrawLine(new(4, 57), new(110, 57), tint, 1);
        }
        else
        {
            art.DrawRect(new Rect2(3, 9, 106, 44), ink); art.DrawCircle(new(3, 31), 6, bg); art.DrawCircle(new(109, 31), 6, bg);
            for (int y = 12; y < 51; y += 7) art.DrawLine(new(81, y), new(81, y + 3), bg, 2);
            foreach (int x in new[] { 22, 43, 64 }) { art.DrawCircle(new(x, 31), 8, bg); art.DrawCircle(new(x, 31), 4, tint); }
            art.DrawLine(new(89, 20), new(98, 20), bg, 2); art.DrawLine(new(89, 25), new(98, 25), bg, 2);
        }
        art.DrawSetTransform(Vector2.Zero);
    }
}
