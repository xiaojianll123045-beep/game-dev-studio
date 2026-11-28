using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private bool _companyHoldingsOnly;

    private void ShowCompanyRiskOnRow(Label label, string name, AIStudio studio)
    {
        label.Text = Loc.DisplayName(name);
        if (studio != null && studio.MarketStatus is not (StudioMarketStatus.Private or StudioMarketStatus.Listed))
            label.Text += " · " + studio.MarketStatusLabel;
        if (_companyHoldingsOnly && studio != null)
        {
            if (studio.PlayerShares > 0) label.Text += $" · {studio.PlayerShares:N0} {Loc.Tr("ui.shares")}";
            else label.Text += BusinessText(" · 品牌控制权", " · Brand control");
        }
        label.TooltipText = studio?.MarketRiskDetail ?? "";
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
        var window = OpenCompanySheet(Loc.DisplayName(name), new(760, 568), new(410, 270),
            new(-10 + (_openPanels.Count % 4) * 5, 12), out var body, out var scroll);
        window.Name = "CompanyDetail";
        window.Protected = true;

        bool listed = isPlayer ? devMgr.IsListed : studio.IsListed;
        float Price() => isPlayer ? devMgr.SharePrice : studio.SharePrice;
        float MarketCap() => isPlayer ? devMgr.SharePrice * devMgr.SharesOutstanding : studio.MarketCap;
        var overview = WorkspaceUi.Card(body, WorkspaceUi.Soft);
        var status = WorkspaceUi.Text(listed ? Loc.Tr("comp.detail_listed") : Loc.Tr("comp.detail_private"), 13, DeskTeal);
        overview.AddChild(status);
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
        float cash = isPlayer ? _res.Money : studio.Money;
        var reputation = Metric(Loc.Tr(isPlayer ? "comp.publisher_rep" : "ui.reputation"), $"{rep:F0}");
        var employees = Metric(Loc.Tr("ui.employees"), $"{(isPlayer ? GetTotalEmployees() : studio.EmployeeCount):N0}");
        var fans = Metric(Loc.Tr("ui.fans"), $"{(isPlayer ? _fanMgr?.TotalFans ?? 0 : studio.Fans):N0}");
        var balance = Metric(Loc.Tr("ui.cash"), $"¥{cash:N0}");
        var quote = Metric(Loc.Tr("comp.stock_price"), "");
        if (!isPlayer && studio.PriceWarReleasesLeft > 0)
            overview.AddChild(WorkspaceUi.Text(Loc.TrF("corp.pricewar_active", studio.PriceWarReleasesLeft, CorporateActions.PriceWarCutPercent), 13, WorkspaceUi.Warn));

        var market = new BoxContainer { Name = "CompanyDetailMarket", Vertical = true };
        market.AddThemeConstantOverride("separation", 10);
        body.AddChild(market);
        Control plot = null;
        var history = isPlayer ? devMgr.PriceHistory : studio.PriceHistory;
        if (history?.Count >= 2)
        {
            var trend = WorkspaceUi.Card(market);
            trend.GetParent<PanelContainer>().SizeFlagsStretchRatio = 1.12f;
            trend.AddChild(WorkspaceUi.Text(Loc.Tr("comp.stock_chart"), 16));
            plot = new Control { Name = "CompanyDetailChart", CustomMinimumSize = new(0, 168),
                SizeFlagsVertical = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
            trend.AddChild(plot);
            plot.Draw += () => DrawCompanyStockChart(plot, history);
            plot.Resized += plot.QueueRedraw;
        }

        var ownership = WorkspaceUi.Card(market);
        ownership.AddChild(WorkspaceUi.Text(Loc.Tr("comp.shares_title"), 16));
        var holders = WorkspaceUi.Stack(5);
        holders.Name = "CompanyDetailHoldings";
        ownership.AddChild(holders);
        void RefreshOwnership()
        {
            if (!IsInstanceValid(window) || window.IsQueuedForDeletion()) return;
            if (!isPlayer && !_competitor.Studios.Contains(studio)) { CloseManagementPanel(window); return; }
            listed = isPlayer ? devMgr.IsListed : studio.IsListed;
            status.Text = isPlayer ? Loc.Tr(listed ? "comp.detail_listed" : "comp.detail_private") : studio.MarketStatusLabel;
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
            balance.Text = balance.TooltipText = $"¥{(isPlayer ? _res.Money : studio.Money):N0}";
            quote.GetParent().GetParent<Control>().Visible = listed;
            quote.Text = quote.TooltipText = listed ? $"¥{Price():F2}" : "—";
            plot?.QueueRedraw();
            WorkspaceUi.Clear(holders);
            if (isPlayer ? !listed : studio.Shareholders.Count == 0 && !listed)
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
            double total = shares.Values.Sum(quantity => (double)quantity);
            if (total <= 0)
            {
                holders.AddChild(WorkspaceUi.Text(Loc.Tr("comp.no_shareholders"), 13, WorkspaceUi.Muted));
                return;
            }
            foreach (var (holder, count) in shares)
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
                line.AddChild(CompanyDetailCell($"{portion:P0}", 13, WorkspaceUi.Muted, 52));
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
        if (!isPlayer)
        {
            _competitor.CompanyMarketChanged += RefreshOwnership;
            window.TreeExiting += () => _competitor.CompanyMarketChanged -= RefreshOwnership;
        }

        var records = isPlayer ? devMgr.CompletedProjects.Select(p => (p.Name, Score: p.FinalScore, p.Sales)).ToArray()
            : studio.Releases.Select(r => (r.Name, r.Score, r.Sales)).ToArray();
        var releases = WorkspaceUi.Card(body);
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
                var label = WorkspaceUi.Text(title, 13, ink);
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
        if (width > 0)
        {
            cell.CustomMinimumSize = new(width, 0);
            cell.HorizontalAlignment = HorizontalAlignment.Right;
        }
        return cell;
    }

    private static void DrawCompanyStockChart(Control plot, List<(int month, float price)> history)
    {
        if (history.Count < 2) return;
        const float top = 9, bottom = 10, right = 8;
        const int fontSize = 11;
        float min = history.Min(entry => entry.price), max = history.Max(entry => entry.price);
        float margin = Mathf.Max(0.5f, (max - min) * .1f);
        min = Mathf.Max(0, min - margin);
        max += margin;
        if (max <= min) return;

        var font = plot.GetThemeDefaultFont();
        float left = font.GetStringSize($"{max:N1}", HorizontalAlignment.Left, -1, fontSize).X + 10;
        float width = plot.Size.X - left - right, height = plot.Size.Y - top - bottom;
        if (width <= 0 || height <= 0) return;
        var grid = new Color("dbe4df");
        for (int i = 0; i <= 4; i++)
        {
            float t = i / 4f, y = top + height * t;
            plot.DrawLine(new(left, y), new(left + width, y), grid);
            plot.DrawString(font, new(0, y + 4), $"{Mathf.Lerp(max, min, t):N1}", HorizontalAlignment.Right, left - 10, fontSize, WorkspaceUi.Muted);
        }
        var points = new Vector2[history.Count];
        for (int i = 0; i < points.Length; i++)
            points[i] = new(left + width * i / (points.Length - 1), top + height * (max - history[i].price) / (max - min));
        plot.DrawColoredPolygon(points.Concat(new Vector2[] { new(left + width, top + height), new(left, top + height) }).ToArray(), new Color("e0eee7"));
        plot.DrawPolyline(points, WorkspaceUi.Accent, 2, true);
        plot.DrawCircle(points[^1], 4, WorkspaceUi.Accent);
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
        var details = WorkspaceUi.Card(body);
        details.AddChild(WorkspaceUi.Text(Loc.DisplayName(studio.Name), 17));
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
        void UpdateTotal(double value)
        {
            quantity.Text = $"{value:N0} {Loc.Tr("ui.shares")}";
            amount.Text = selling ? Loc.TrF("comp.sell_value", StudioShares.SaleProceeds((int)value, price))
                : $"{Loc.Tr("ui.total_price")} · ¥{value * price:N2}";
        }
        UpdateTotal(slider.Value);
        slider.ValueChanged += UpdateTotal;
        var actions = WorkspaceUi.Actions();
        body.AddChild(actions);
        actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr(selling ? "comp.sell_confirm" : "ui.confirm_buy"), () =>
        {
            if (ticket.IsQueuedForDeletion() || !IsTopManagementPanel(ticket)) return;
            bool filled = _competitor.TryTradeStudioShares(studio, holder, (int)slider.Value, price);
            CloseManagementPanel(ticket);
            if (!filled) refresh?.Invoke();
            if (filled) MarkHUDDirty();
            else ShowToast(Loc.Tr("ui.company_list"), Loc.Tr("comp.trade_stale"), DeskGold);
        }, primary: true));
        actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("ui.cancel"), () => CloseManagementPanel(ticket)));
    }
}
