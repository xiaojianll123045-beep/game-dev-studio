using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class ServerManager
{
    private static string Text(string zh, string en) => Loc.UiText(zh, en);

    public void ShowPanel()
    {
        var panel = _gm.MakePanel(Loc.Tr("server.panel_title"));
        panel.Name = "ServerDesk";
        var scroller = _gm.AddScroll(panel);
        scroller.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroller.FollowFocus = true;
        var body = WorkspaceUi.Stack();
        scroller.AddChild(body);
        _gm.AddWindowGuide(body, "server");
        var page = WorkspaceUi.Stack();
        body.AddChild(page);

        var selected = new HashSet<GameProject>();
        var ops = _gm.GetNodeOrNull<LiveOpsSystem>("LiveOpsSystem");
        OnlineBatchResult? batchResult = null;
        var rendered = ReadState();
        var renderedGames = ReadGames();
        (int Month, ServerTier Tier, bool Tenants, Receipt Last, bool Available, int Language) ReadState() =>
            (_gm.GameMonth, CurrentTier, TakeTenants, LastReceipt, ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem), Loc.CurrentLang);
        ServerDeskGame[] ReadGames() => _dev.CompletedProjects
            .Where(game => CanSetOnline(game, false)).Select(game => new ServerDeskGame(game, game.Sales,
            ServerData.HostingRequested(game), CanSetOnline(game, true), ops?.GetOperationsQuote(game))).ToArray();
        void Refresh()
        {
            int position = scroller.ScrollVertical;
            var focus = page.GetViewport().GuiGetFocusOwner();
            string focusName = focus != null && page.IsAncestorOf(focus) ? focus.Name.ToString() : null;
            rendered = ReadState();
            renderedGames = ReadGames();
            selected.IntersectWith(renderedGames.Select(row => row.Game));
            WorkspaceUi.Clear(page);
            RenderServerDesk(panel, page, rendered.Month, rendered.Available, renderedGames, selected, batchResult,
                result => batchResult = result, ops, Refresh);
            if (focusName != null && page.FindChild(focusName, true, false) is BaseButton { Disabled: false } replacement)
                replacement.GrabFocus();
            scroller.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, position);
        }
        Refresh();
        var timer = new Timer { WaitTime = .4, Autostart = true };
        timer.Timeout += () =>
        {
            if (panel.IsQueuedForDeletion() || !_gm.IsTopManagementPanel(panel) || WorkspaceUi.HasPendingButtonPress(page)) return;
            var state = ReadState();
            if (state != rendered || state.Available && !renderedGames.SequenceEqual(ReadGames())) Refresh();
        };
        panel.AddChild(timer);
    }

    private sealed record ServerDeskGame(GameProject Game, int Sales, bool Hosted, bool CanEnable,
        LiveOpsSystem.OperationsQuote? Operations);

    private static string ServerText(string key, params object[] values) => Loc.TrF("server_ops." + key, values);

    private void RenderServerDesk(Panel panel, VBoxContainer page, int month, bool available, ServerDeskGame[] games,
        HashSet<GameProject> selected, OnlineBatchResult? batchResult, Action<OnlineBatchResult> report, LiveOpsSystem ops, Action refresh)
    {
        var section = WorkspaceUi.Card(page);
        void Line(string value, bool heading = false) => section.AddChild(heading ? WorkspaceUi.Title(value) : WorkspaceUi.Text(value));
        bool Active() => !panel.IsQueuedForDeletion() && _gm.IsTopManagementPanel(panel);
        Button Action(string id, string caption, Action apply, string unlockHint = null)
        {
            var button = DeskButton(section, id, caption, apply, Active);
            button.Disabled = unlockHint != null;
            if (unlockHint != null) section.AddChild(WorkspaceUi.Text(unlockHint, color: WorkspaceUi.Muted));
            return button;
        }
        int demand = CurrentDemand;
        string tier = ServerData.GetTierName(CurrentTier);
        Line(Text($"{tier}　自研需求 {demand:N0} / 容量 {FundedCapacity:N0}", Loc.InlineFormat($"{tier}   Studio demand {demand:N0} / capacity {FundedCapacity:N0}")), true);
        if (!available) { Line(Loc.Tr("server.disabled_by_mod")); return; }
        var q = ForecastHosting();
        if(F18Arrears > 0) {
            var debt=PreviewServerDebt();
            Line(Loc.Tr("fix.f18.server_in_arrears"));
            Line($"{Loc.Tr("economy_finance.debt")} ¥{debt.Due:N0} · {Loc.Tr("server.capacity")} 0 → {debt.CapacityAfterPayment:N0}");
            Action("U08PayServer",Loc.Tr("ui.confirm"),()=>{SettleServerDebt(debt);refresh();},debt.Reason);
        }
        if(F18Arrears == 0) {
        Line(Text($"预计月收支　自研 ¥{q.GameRevenue:N0} + 外租 ¥{q.TenantRevenue:N0} − 月费 ¥{q.Fee:N0} = 净额 ¥{q.Net:N0}",
            Loc.InlineFormat($"Monthly forecast   Studio ¥{q.GameRevenue:N0} + tenants ¥{q.TenantRevenue:N0} − fee ¥{q.Fee:N0} = net ¥{q.Net:N0}")));
        AddFeeBreakdown(section, "ForecastFees", q.BaseFee, q.UsageFee);
        Line($"{ServerText("connections")}  {q.Served + q.TenantServed:N0}");
        if (!HasNoServer) Line(Text($"预计成功连接　自研 {q.Served:N0} · 外租 {q.TenantServed:N0}。月末先付月费，余额不足则当期停服。",
            Loc.InlineFormat($"Expected connections   Studio {q.Served:N0} · tenants {q.TenantServed:N0}. The fee is due at close. Insufficient cash pauses hosting for the month.")));
        }
        if (LastReceipt is { } r)
        {
            long net = r.GameRevenue + r.TenantRevenue - r.Fee;
            Line(r.Paid ? Text($"第 {r.Month} 期实收　自研 ¥{r.GameRevenue:N0} · 外租 ¥{r.TenantRevenue:N0} · 实付 ¥{r.Fee:N0} · 净额 ¥{net:N0}",
                Loc.InlineFormat($"Close {r.Month} actual   Studio ¥{r.GameRevenue:N0} · tenants ¥{r.TenantRevenue:N0} · fee paid ¥{r.Fee:N0} · net ¥{net:N0}"))
                : Text($"第 {r.Month} 期停服：月费不足，实际收支 ¥0。下月自动重试。", Loc.InlineFormat($"Close {r.Month}: insufficient cash for the fee. Actual net ¥0. Retries next month.")));
            if (r.BaseFee is { } baseFee && r.UsageFee is { } usageFee)
                AddFeeBreakdown(section, "ReceiptFees", baseFee, usageFee);
        }
        else Line(Text("尚无服务器结算记录。", "No hosting receipt yet."));
        section = WorkspaceUi.Card(page);
        if (CanUpgradeHosting)
        {
            var next = ServerData.NextTier(CurrentTier);
            var n = HostingQuote(next, demand);
            var price = ServerData.Data[next].PurchaseCost;
            string name = ServerData.GetTierName(next);
            Line(Text($"{name}　容量 {CapacityForTier(next):N0} · 月费 ¥{n.Fee:N0} · 当前需求下月净额 ¥{n.Net:N0}",
                Loc.InlineFormat($"{name}   Capacity {CapacityForTier(next):N0} · fee ¥{n.Fee:N0} · net at current demand ¥{n.Net:N0}")));
            Action("BuyServer", Text($"购买{name}　¥{price:N0}", Loc.InlineFormat($"Buy {name}   ¥{price:N0}")), () => { if (CanUpgradeHosting && ServerData.NextTier(CurrentTier) == next) UpgradeServer(); refresh(); });
        }
        AddReductionControls(section, Active, refresh);
        section = WorkspaceUi.Card(page);
        Line(Text("空闲容量出租", "Spare capacity"), true);
        Line(Loc.TrF("fix.f18.tenant_terms", ServerData.TenantOrder, Reliability));
        string unlockHosting = HasNoServer ? Loc.TrF("server.unlock_hosting", ServerData.GetTierName(ServerTier.Basic),
            ServerData.Data[ServerTier.Basic].PurchaseCost) : null;
        Action("Tenants", TakeTenants ? Text("停止接租", "Stop taking tenants") : Text("接入外部租户", "Accept tenants"), () => { TakeTenants = !TakeTenants; refresh(); }, unlockHosting);
        section = WorkspaceUi.Card(page);
        Line(Loc.Tr("ui.games"), true);
        Line(Text("按作品开启联网。首年按销量的 15% 估算并发，随后逐年减半，最低为首年的 1/8。空闲容量可为联网新作提供首发销量加成。",
            "Enable hosting per title. First-year demand is 15% of copies sold. It halves each year down to one eighth. Spare capacity boosts online launches."));
        if (games.Length == 0) Line(Text("还没有在售作品。购机后可先接租户，也可等首款联网游戏发售再购买。", "No titles on sale. Buy capacity for tenants now or wait for your first online release."));
        if (games.Length > 0) AddBatchControls(section, games, selected, batchResult, report, Active, refresh);
        for (int i = 0; i < games.Length; i++)
        {
            var row = games[i];
            var game = row.Game;
            section = WorkspaceUi.Card(page);
            int load = ServerData.TitleDemand(game, month);
            var model = game.PriceModel == PriceModel.Free ? Text("免费", "Free") : Text("付费", "Paid");
            var title = new Label { Text = GameTitles.DisplayName(game), TooltipText = game.Name, MaxLinesVisible = 1,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, MouseFilter = Control.MouseFilterEnum.Pass };
            Theme.ApplyLabel(title, UiTheme.Size("section"), WorkspaceUi.Ink);
            section.AddChild(title);
            Line(Text($"{model} · 销量 {game.Sales:N0} · 需求 {load:N0}", Loc.InlineFormat($"{model} · {game.Sales:N0} copies · demand {load:N0}")));
            if (!ServerData.OnSale(game, month)) Line(Text("已退市", "Off sale"));
            var hosting = PreviewHosting(game,!row.Hosted);
            int served = FundedCapacity > 0 ? ForecastConnections(game) : 0;
            Line($"{Loc.Tr("server_ops.connections")} {served:N0} / {load:N0}");
            if(hosting.ClosureAfterMissedMonths is int grace) Line(Loc.TrF("r2.u08.closure",grace));
            bool enable = !row.Hosted;
            var toggle = Action("Game" + i, enable ? Text("开启联网服务", "Enable online services") : Text("关闭联网服务", "Disable online services"),
                () => { if (ServerData.HostingRequested(game) == enable || SetOnline(game, enable)) refresh(); }, enable ? PreviewHosting(game, true).Reason : null);
            toggle.Disabled |= enable && !row.CanEnable;
            if (row.Operations is { } current) AddOperationsControls(section, i, game, current, ops, Active, refresh);
        }
        section = WorkspaceUi.Card(page);
        Line(Loc.Tr("server.all_tiers_title"), true);
        foreach (var (level, plan) in ServerData.Data)
        {
            if (level == ServerTier.None || level != CurrentTier && !_gm.HostingTierAvailable(level)) continue;
            Line(Loc.TrF("server.tier_row", ServerData.GetTierName(level), CapacityForTier(level), HostingQuote(level, demand).Fee,
                plan.PurchaseCost, plan.Reliability * 100, level == CurrentTier ? Loc.Tr("server.current_marker") : ""));
        }

    }
}
