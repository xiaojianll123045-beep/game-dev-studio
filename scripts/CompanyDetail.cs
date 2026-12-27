using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private bool _companyHoldingsOnly;

    private void ShowCompanyRiskOnRow(PanelContainer row, Label label, string name, AIStudio studio)
    {
        var lines = BrandLines(DirectoryBrand(studio));
        label.Text = lines.Primary;
        if (lines.Secondary.Length > 0) label.Text += "\n" + lines.Secondary;
        if (studio == null && name != lines.Primary) label.Text += " · " + name;
        if (IsSoftwareSpecialist(studio)) label.Text += " · " + DirectoryCategory(WorldProductCategory.Software);
        if (studio != null && studio.MarketStatus is not (StudioMarketStatus.Private or StudioMarketStatus.Listed))
            label.Text += " · " + studio.MarketStatusLabel;
        if (_companyHoldingsOnly && studio != null)
        {
            if (studio.PlayerShares > 0) label.Text += $" · {studio.PlayerShares:N0} {Loc.Tr("ui.shares")}";
            else label.Text += BusinessText(" · 品牌控制权", " · Brand control");
        }
        row.TooltipText = label.Text +
            (string.IsNullOrEmpty(studio?.MarketRiskDetail) ? "" : "\n" + studio.MarketRiskDetail);
    }

    public void ShowStudioMarketDetail(AIStudio studio)
    {
        if (studio != null && _competitor.Studios.Contains(studio)) ShowCompanyDetail(studio.Name, false, studio, _devMgr);
    }

    private DragPanel OpenCompanySheet(string title, Vector2 preferred, Vector2 minimum, Vector2 offset, out VBoxContainer body, out ScrollContainer scroll)
    {
        var view = GetViewport().GetVisibleRect().Size;
        var size = preferred.Min((view - new Vector2(32, 32)).Max(Vector2.One));
        var panel = new DragPanel
        {
            Position = ((view - size) / 2 + offset).Clamp(Vector2.Zero, view - size),
            Size = size, MinimumWindowSize = minimum, DragZoneHeight = 46, ClipContents = true
        };
        void Close() => CloseManagementPanel(panel);
        body = WorkspaceUi.SheetBody(panel, title, Close, out scroll);
        scroll.FollowFocus = true;
        UiEscape.Bind(panel, Close);
        PushPanel(panel);
        return panel;
    }

    private void ShowCompanyDetail(string name, bool isPlayer, AIStudio studio, GameDevManager devMgr)
    {
        if (!isPlayer && studio == null) return;
        var brand = DirectoryBrand(studio);
        var window = OpenCompanySheet(Loc.DisplayName(BrandLines(brand).Primary), new(760, 568), new(410, 270),
            new(-10 + (_openPanels.Count % 4) * 5, 12), out var body, out var scroll);
        window.Name = "CompanyDetail";
        RegisterCompanyDetailGuide(window);
        window.Protected = true;

        bool listed = isPlayer ? devMgr.IsListed : studio.IsListed;
        float Price() => isPlayer ? devMgr.SharePrice : studio.SharePrice;
        float MarketCap() => isPlayer ? devMgr.SharePrice * devMgr.SharesOutstanding : studio.MarketCap;
        var overview = WorkspaceUi.Card(body, WorkspaceUi.Soft);
        var status = WorkspaceUi.Text(listed ? Loc.Tr("comp.detail_listed") : Loc.Tr("comp.detail_private"), 13, DeskTeal);
        AddBrandCard(overview, brand, status);
        var risk = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
        overview.AddChild(risk);
        var stats = new GridContainer { Name = "CompanyDetailMetrics", Columns = 2 };
        stats.AddThemeConstantOverride("h_separation", 8);
        stats.AddThemeConstantOverride("v_separation", 8);
        overview.AddChild(stats);

        Label Metric(string caption, string value)
        {
            var tile = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            var surface = Theme.Panel(WorkspaceUi.Paper, null, 6);
            surface.ContentMarginLeft = surface.ContentMarginRight = 10;
            surface.ContentMarginTop = surface.ContentMarginBottom = 7;
            tile.AddThemeStyleboxOverride("panel", surface);
            var content = WorkspaceUi.Stack(2);
            tile.AddChild(content);
            stats.AddChild(tile);
            content.AddChild(WorkspaceUi.Text(caption, 12, WorkspaceUi.Muted));
            var number = CompanyDetailCell(value, 17, WorkspaceUi.Ink);
            content.AddChild(number);
            return number;
        }

        float rep = isPlayer ? devMgr.PublisherReputation * 100f : studio.Reputation;
        float cash = isPlayer ? _res.Money : CompanyDirectoryCash(studio);
        var reputation = Metric(Loc.Tr(isPlayer ? "comp.publisher_rep" : "ui.reputation"), $"{rep:F0}");
        var employees = Metric(Loc.Tr("ui.employees"), $"{(isPlayer ? GetTotalEmployees() : studio.EmployeeCount):N0}");
        var fans = Metric(Loc.Tr("ui.fans"), $"{(isPlayer ? _fanMgr?.TotalFans ?? 0 : studio.Fans):N0}");
        var balance = Metric(!isPlayer && HasIndustryCampaign && !ControlsCorporateStudio(studio) ? BusinessText("现金估算","Estimated cash") : Loc.Tr("ui.cash"), $"¥{cash:N0}");
        var quote = Metric(Loc.Tr("comp.stock_price"), "");
        if (!isPlayer && studio.PriceWarReleasesLeft > 0)
            overview.AddChild(WorkspaceUi.Text(Loc.TrF("corp.pricewar_active", studio.PriceWarReleasesLeft, CorporateActions.PriceWarCutPercent), 13, WorkspaceUi.Warn));

        var refreshOperations = HasIndustryCampaign ? AddDmUnitFirmUi(overview, isPlayer, studio) : null;

        var market = new BoxContainer { Name = "CompanyDetailMarket", Vertical = true };
        market.AddThemeConstantOverride("separation", 10);
        body.AddChild(market);
        var history = isPlayer ? devMgr.PriceHistory : studio.PriceHistory;
        var trend = WorkspaceUi.Card(market);
        var trendCard = trend.GetParent<PanelContainer>();
        trendCard.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        trendCard.SizeFlagsStretchRatio = 1.25f;
        trend.AddChild(WorkspaceUi.Text(Loc.Tr("comp.stock_chart"), 16));
        var lastClose = WorkspaceUi.Text("", 14, WorkspaceUi.Accent);
        lastClose.MouseFilter = Control.MouseFilterEnum.Pass;
        trend.AddChild(lastClose);
        var plot = new CompanyPriceChart { Name = "CompanyDetailChart", History = history, Calendar = _calendar,
            MouseFilter = Control.MouseFilterEnum.Pass, ClipContents = true };
        trend.AddChild(plot);

        var ownership = WorkspaceUi.Card(market);
        ownership.GetParent<PanelContainer>().SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        var registerTitle = WorkspaceUi.Text(Loc.Tr("comp.shares_title"), 16);
        ownership.AddChild(registerTitle);
        var registerScroll = new ScrollContainer { Name = "CompanyShareholderScroll", FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        ownership.AddChild(registerScroll);
        var holders = WorkspaceUi.Stack(5);
        holders.Name = "CompanyDetailHoldings";
        registerScroll.AddChild(holders);
        void FitRegister()
        {
            registerScroll.CustomMinimumSize = new(0, Math.Min(holders.GetCombinedMinimumSize().Y, plot.CustomMinimumSize.Y + 26));
        }
        holders.MinimumSizeChanged += FitRegister;
        void RefreshOwnership()
        {
            if (!IsInstanceValid(window) || window.IsQueuedForDeletion()) return;
            if (!isPlayer && !_competitor.Studios.Contains(studio)) { CloseManagementPanel(window); return; }
            listed = isPlayer ? devMgr.IsListed : studio.IsListed;
            refreshOperations?.Invoke();
            status.Text = isPlayer ? IssuerStatusText() : studio.MarketStatusLabel;
            if (listed)
            {
                string cap = Loc.TrF("comp.detail_market_cap", MarketCap());
                status.Text = isPlayer || studio.MarketStatus == StudioMarketStatus.Listed ? cap : status.Text + " · " + cap;
            }
            risk.Text = isPlayer ? "" : studio.MarketRiskDetail;
            risk.Visible = risk.Text.Length > 0;
            if (!isPlayer)
            {
                employees.Text = employees.TooltipText = $"{studio.EmployeeCount:N0}";
                fans.Text = fans.TooltipText = $"{studio.Fans:N0}";
                reputation.Text = reputation.TooltipText = $"{studio.Reputation:F0}";
            }
            balance.Text = balance.TooltipText = $"¥{(isPlayer ? _res.Money : CompanyDirectoryCash(studio)):N0}";
            quote.GetParent().GetParent<Control>().Visible = listed;
            quote.Text = quote.TooltipText = listed ? $"¥{Price():F2}" : "—";
            trendCard.Visible = history.Count > 0;
            if (history.Count > 0)
            {
                var (month, close) = history[^1];
                lastClose.Text = Loc.TrF("comp.month_close", plot.Date(month), close);
                lastClose.TooltipText = isPlayer ? "" : Loc.Tr("comp.quote_basis");
                if (history.Count >= 2)
                {
                    double change = close / (double)history[^2].price - 1;
                    lastClose.Text += $"   {change:+0.00%;-0.00%;0.00%}";
                    lastClose.AddThemeColorOverride("font_color", change < 0 ? WorkspaceUi.Warn : WorkspaceUi.Accent);
                }
            }
            plot.QueueRedraw();
            Reflow();
            registerTitle.Text = Loc.Tr("comp.shares_title");
            WorkspaceUi.Clear(holders);
            if (isPlayer ? !listed && _issuer.FirstListed == 0 : studio.Shareholders.Count == 0 && !listed)
            {
                if (isPlayer && Founder.HasCreated)
                {
                    holders.AddChild(WorkspaceUi.Text(StudioShares.PlayerLabel(Founder) + BusinessText(" · 创始人权益", " · Founder equity"), 13, DeskTeal));
                    return;
                }
                if (!isPlayer && _competitor.HasPlayerRights(studio))
                    holders.AddChild(WorkspaceUi.Text(StudioShares.PlayerLabel(Founder) + BusinessText(" · 品牌控制权", " · Brand control"), 13, DeskTeal));
                holders.AddChild(WorkspaceUi.Text(!isPlayer && (studio.MarketRecord.Bankrupt || studio.MarketRecord.Delisted)
                    ? BusinessText("股东名册已结清", "Share register settled") : Loc.Tr("comp.not_listed"), 13, WorkspaceUi.Muted));
                return;
            }

            var shares = isPlayer
                ? new Dictionary<string, int> { [StudioShares.Player] = IssuerFounderShares, [StudioShares.Public] = IssuerPublicShares }
                : studio.Shareholders;
            if (isPlayer && CapitalControlled) shares[_issuer.ControlHolder] = _issuer.ControlShares;
            double total = shares.Values.Sum(quantity => (double)quantity);
            if (total <= 0)
            {
                holders.AddChild(WorkspaceUi.Text(Loc.Tr("comp.no_shareholders"), 13, WorkspaceUi.Muted));
                return;
            }
            registerTitle.Text += $" · {shares.Count:N0}";
            foreach (var (holder, count) in shares.OrderByDescending(pair => pair.Key == StudioShares.Player)
                         .ThenByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal))
            {
                bool ours = holder == StudioShares.Player;
                var row = new HBoxContainer { Name = "CompanyShareholder" };
                row.AddThemeConstantOverride("separation", 9);
                holders.AddChild(row);
                var holding = WorkspaceUi.Stack(3);
                row.AddChild(holding);
                var line = new HBoxContainer();
                holding.AddChild(line);
                var label = CompanyDetailCell(ours ? StudioShares.PlayerLabel(Founder) : StudioShares.Label(holder), 13, ours ? DeskTeal : WorkspaceUi.Ink);
                label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                line.AddChild(label);
                double portion = count / total;
                string percentage = !(isPlayer && CapitalControlled) && (portion >= 0.01 || portion == 0) ? $"{portion:P0}" : $"{portion:P2}";
                if (portion is > 0 and < 0.0001) percentage = $"<{0.0001:P2}";
                var weight = CompanyDetailCell(percentage, 13, WorkspaceUi.Muted, 68);
                weight.TooltipText = $"{count:N0} {Loc.Tr("ui.shares")} · {portion:P2}";
                line.AddChild(weight);
                if (ours) holding.AddChild(WorkspaceUi.Text($"{count:N0} {Loc.Tr("ui.shares")}", 12, DeskTeal));
                holding.AddChild(WorkspaceUi.Progress(portion));
                if (!isPlayer)
                {
                    if (!studio.CanTradeShares || holder == StudioShares.Founder || count <= 0)
                        row.AddChild(new Control { CustomMinimumSize = new(66, 34), MouseFilter = Control.MouseFilterEnum.Ignore });
                    else
                    {
                        var trade = WorkspaceUi.ActionButton(Loc.Tr(ours ? "comp.detail_sell" : "comp.detail_buy"),
                            () => ShowStudioTrade(studio, holder, count, Price(), RefreshOwnership), caution: ours);
                        trade.CustomMinimumSize = new(66, 34);
                        trade.TooltipText = Loc.Tr(ours ? "comp.tip_sell" : "comp.tip_buy");
                        row.AddChild(trade);
                    }
                }
            }
        }
        RefreshOwnership();
        if (isPlayer)
        {
            IssuerQuoteChanged += RefreshOwnership;
            window.TreeExiting += () => IssuerQuoteChanged -= RefreshOwnership;
        }
        else
        {
            _competitor.CompanyMarketChanged += RefreshOwnership;
            window.TreeExiting += () => _competitor.CompanyMarketChanged -= RefreshOwnership;
        }

        bool specialist = IsSoftwareSpecialist(studio);
        DrawCompanySoftware(body, studio, specialist);
        if (!isPlayer && (!specialist || studio.Releases.Count > 0))
        {
            var reports = WorkspaceUi.Card(body);
            reports.Name = "CompanyReleaseReports";
            DrawCompetitorReleaseReports(reports, CompetitorCompanyId(studio.Name));
        }

        if (isPlayer && GetNodeOrNull<BrandSystem>("BrandSystem") is { } brandSystem)
            AddBrandProfile(body, brandSystem, devMgr);

        var records = isPlayer ? devMgr.CompletedProjects.Select(p => (p.Name, Score: p.FinalScore, p.Sales)).ToArray()
            : studio.Releases.Select(r => (r.Name, r.Score, r.Sales)).ToArray();
        var releases = WorkspaceUi.Card(body);
        releases.GetParent<Control>().Visible = !specialist || records.Length > 0;
        releases.AddChild(WorkspaceUi.Text($"{Loc.Tr("ui.released_games")} · {records.Length:N0}", 16));
        if (records.Length == 0) releases.AddChild(WorkspaceUi.Text(Loc.Tr("comp.no_games"), 13, WorkspaceUi.Muted));
        else
        {
            void Row(string title, string score, string sales, Color ink, Color scoreInk, bool shade)
            {
                var surface = new PanelContainer();
                var style = Theme.Panel(shade ? WorkspaceUi.Soft : WorkspaceUi.Paper, null, 5);
                style.ContentMarginLeft = style.ContentMarginRight = 8;
                style.ContentMarginTop = style.ContentMarginBottom = 5;
                surface.AddThemeStyleboxOverride("panel", style);
                releases.AddChild(surface);
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 10);
                surface.AddChild(row);
                var label = CompanyDetailCell(title, 13, ink);
                label.MouseFilter = Control.MouseFilterEnum.Pass;
                label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                row.AddChild(label);
                row.AddChild(CompanyDetailCell(score, 13, scoreInk, 58));
                row.AddChild(CompanyDetailCell(sales, 13, ink, 89));
            }
            Row(Loc.Tr("comp.detail_game"), Loc.Tr("ui.score"), Loc.Tr("ui.sales"), WorkspaceUi.Muted, WorkspaceUi.Muted, false);
            int index = 0;
            foreach (var record in records.TakeLast(8).Reverse())
            {
                Color scoreInk = record.Score >= 80 ? DeskTeal : record.Score >= 60 ? WorkspaceUi.Ink : WorkspaceUi.Warn;
                Row(Loc.DisplayName(record.Name), $"{record.Score:F0}", $"{record.Sales:N0}", WorkspaceUi.Ink, scoreInk, index++ % 2 == 0);
            }
        }

        void Reflow()
        {
            float width = scroll.Size.X;
            stats.Columns = width >= 690 ? stats.GetChildCount() : width >= 540 ? (listed ? 3 : 4) : 2;
            market.Vertical = width < 680;
            bool chartFirst = history.Count > 0 && (market.Vertical || scroll.Size.Y < 340);
            int marketIndex = chartFirst ? 0 : 1;
            if (market.GetIndex() != marketIndex) body.MoveChild(market, marketIndex);
            plot.CustomMinimumSize = new(0, Math.Clamp(scroll.Size.Y * 0.39f, 124, 210));
            FitRegister();
        }
        scroll.Resized += Reflow;
        Reflow();
    }

    private static Label CompanyDetailCell(string text, int size, Color color, int width = 0)
    {
        var cell = WorkspaceUi.Text(text, size, color);
        cell.AutowrapMode = TextServer.AutowrapMode.Off;
        cell.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        cell.TooltipText = text;
        cell.MouseFilter = Control.MouseFilterEnum.Pass;
        if (width > 0)
        {
            cell.CustomMinimumSize = new(width, 0);
            cell.HorizontalAlignment = HorizontalAlignment.Right;
        }
        return cell;
    }

    private sealed partial class CompanyPriceChart : Control
    {
        public List<(int month, float price)> History;
        private Rect2 _plot;
        internal StudioCalendar Calendar { private get; init; }
        internal string Date(int month) => $"{Calendar.YearAt(month):D4}/{(month % 12 + 12) % 12 + 1:D2}";

        public override string _GetTooltip(Vector2 atPosition)
        {
            if (History.Count == 0 || _plot.Size.X <= 0) return "";
            double t = Math.Clamp((atPosition.X - _plot.Position.X) / _plot.Size.X, 0, 1);
            double month = History[0].month + t * (History[^1].month - History[0].month);
            var entry = History.MinBy(p => Math.Abs(p.month - month));
            return $"{Date(entry.month)} · ¥{entry.price:N2}";
        }

        public override void _Draw()
        {
            if (History.Count == 0) return;
            const int fontSize = 12;
            var font = GetThemeDefaultFont();
            double min = History.Min(p => p.price), max = History.Max(p => p.price);
            double pad = Math.Max(0.02, Math.Max((max - min) * 0.08, max * 0.002));
            min = Math.Max(0, min - pad);
            max += pad;
            string format = max - min < 10 ? "N2" : max - min < 100 ? "N1" : "N0";
            float left = font.GetStringSize(max.ToString(format), fontSize: fontSize).X + 10;
            _plot = new Rect2(left, 9, Size.X - left - 6, Size.Y - 33);
            if (!_plot.HasArea()) return;
            for (int i = 0; i <= 3; i++)
            {
                float t = i / 3f, y = _plot.Position.Y + _plot.Size.Y * t;
                DrawLine(new(left, y), new(_plot.End.X, y), new Color("d1dcd6"));
                DrawString(font, new(0, y + 4), (max - (max - min) * t).ToString(format),
                    HorizontalAlignment.Right, left - 8, fontSize, WorkspaceUi.Muted);
            }
            int first = History[0].month, last = History[^1].month;
            float X(int month) => last == first ? _plot.GetCenter().X : left + _plot.Size.X * (month - first) / (last - first);
            var points = History.Select(p => new Vector2(X(p.month), _plot.Position.Y + _plot.Size.Y * (float)((max - p.price) / (max - min)))).ToArray();
            if (points.Length > 1) DrawPolyline(points, WorkspaceUi.Accent, 2.5f, true);
            if (points.Length <= 12) foreach (var point in points) DrawCircle(point, 2.5f, WorkspaceUi.Accent);
            DrawCircle(points[^1], 4, WorkspaceUi.Accent);

            int intervals = Math.Min(last - first, Math.Clamp((int)(_plot.Size.X / 95), 1, 4));
            for (int i = 0; i <= intervals; i++)
            {
                int month = intervals == 0 ? first : first + (int)Math.Round((last - first) * (double)i / intervals);
                string label = Date(month);
                float w = font.GetStringSize(label, fontSize: fontSize).X;
                float x = Math.Clamp(X(month) - w / 2, 0, Math.Max(0, Size.X - w));
                DrawString(font, new(x, Size.Y - 4), label, HorizontalAlignment.Left, -1, fontSize, WorkspaceUi.Muted);
            }
        }
    }

    private void ShowStudioTrade(AIStudio studio, string holder, int available, float price, Action refresh = null)
    {
        if (!studio.CanTradeShares || !_competitor.Studios.Contains(studio))
        {
            ShowToast(Loc.Tr("ui.company_list"), studio.MarketStatusLabel, DeskGold);
            refresh?.Invoke();
            return;
        }
        bool selling = holder == StudioShares.Player;
        int maximum = selling ? available : price > 0 ? (int)Math.Min(available, Math.Max(0, _res.Money / (double)price)) : 0;
        if (maximum < 1)
        {
            ShowToast(Loc.Tr("ui.company_list"), Loc.Tr("comp.trade_stale"), DeskGold);
            return;
        }
        string title = Loc.Tr(selling ? "comp.sell_title" : "ui.buy_stock_title");
        var ticket = OpenCompanySheet(title, new(430, 354), new(335, 230), new(30, 22), out var body, out _);
        RegisterStudioShareOrderGuide(ticket, title);
        var details = WorkspaceUi.Card(body);
        var lines = BrandLines(DirectoryBrand(studio));
        details.AddChild(WorkspaceUi.Text(lines.Primary, 17));
        if (lines.Secondary.Length > 0) details.AddChild(WorkspaceUi.Text(lines.Secondary, 14, WorkspaceUi.Muted));
        details.AddChild(WorkspaceUi.Text(selling ? Loc.TrF("comp.sell_info", available, price, available * price)
            : $"{Loc.Tr("ui.seller")} · {StudioShares.Label(holder)}\n{Loc.Tr("ui.price")} · ¥{price:F2}\n{Loc.Tr("ui.max_buy")} · {maximum:N0} {Loc.Tr("ui.shares")}", 13, WorkspaceUi.Muted));
        var quantity = WorkspaceUi.Text("", 14);
        details.AddChild(quantity);
        var row = new HBoxContainer();
        details.AddChild(row);
        var slider = new HSlider { MinValue = 1, MaxValue = maximum, Step = 1, Value = Math.Max(1, maximum / 2),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        row.AddChild(slider);
        row.AddChild(WorkspaceUi.ActionButton(Loc.Tr("comp.sell_all"), () => slider.Value = maximum));
        var amount = WorkspaceUi.Text("", 15, DeskTeal);
        details.AddChild(amount);
        Button confirm = null;
        void UpdateTotal(double value)
        {
            quantity.Text = $"{value:N0} {Loc.Tr("ui.shares")}";
            string blocked = selling ? null : IndustryShareControlBlockReason(studio, (int)value);
            amount.Text = blocked ?? (selling ? Loc.TrF("comp.sell_value", StudioShares.SaleProceeds((int)value, price))
                : $"{Loc.Tr("ui.total_price")} · ¥{value * price:N2}");
            if (confirm != null) confirm.Disabled = blocked != null;
        }
        slider.ValueChanged += UpdateTotal;
        var actions = WorkspaceUi.Actions();
        body.AddChild(actions);
        confirm = WorkspaceUi.ActionButton(Loc.Tr(selling ? "comp.sell_confirm" : "ui.confirm_buy"), () =>
        {
            if (ticket.IsQueuedForDeletion() || !IsTopManagementPanel(ticket)) return;
            bool filled = _competitor.TryTradeStudioShares(studio, holder, (int)slider.Value, price);
            CloseManagementPanel(ticket);
            if (!filled) refresh?.Invoke();
            if (filled) MarkHUDDirty();
            else ShowToast(Loc.Tr("ui.company_list"), Loc.Tr("comp.trade_stale"), DeskGold);
        }, primary: true);
        actions.AddChild(confirm);
        UpdateTotal(slider.Value);
        actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("ui.cancel"), () => CloseManagementPanel(ticket)));
    }
}
