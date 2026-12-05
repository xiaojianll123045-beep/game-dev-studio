using System;
using System.Linq;
using Godot;

public partial class ServerManager
{
    private static string Text(string zh, string en) => Loc.UiText(zh, en);

    public void ShowPanel() => ShowPanelAt(0);

    private void ShowPanelAt(int scroll)
    {
        var panel = _gm.MakePanel(Loc.Tr("server.panel_title"));
        panel.Name = "ServerDesk";
        var scroller = _gm.AddScroll(panel);
        scroller.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var page = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        page.AddThemeConstantOverride("separation", 8);
        scroller.AddChild(page);
        _gm.AddWindowGuide(page, "server");
        void Line(string value, bool heading = false)
        {
            var label = new Label { Text = value, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            Theme.ApplyLabel(label, heading ? 17 : 14, heading ? Theme.TextTitle : Theme.TextPrimary);
            page.AddChild(label);
        }
        void Action(string id, string caption, Action apply, string unlockHint = null)
        {
            var button = WorkspaceUi.ActionButton(caption, () => { if (!panel.IsQueuedForDeletion()) apply(); }, primary: true);
            button.Name = id;
            button.Disabled = unlockHint != null;
            button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            page.AddChild(button);
            if (unlockHint != null) page.AddChild(WorkspaceUi.Text(unlockHint, 13, WorkspaceUi.Muted));
        }
        void Refresh() => ShowPanelAt(scroller.ScrollVertical);
        int month = _gm.GameMonth;
        int demand = CurrentDemand;
        string tier = ServerData.GetTierName(CurrentTier);
        bool available = ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem);
        Line(Text($"{tier}　自研需求 {demand:N0} / 容量 {TotalCapacity:N0}", Loc.InlineFormat($"{tier}   Studio demand {demand:N0} / capacity {TotalCapacity:N0}")), true);
        if (!available) { Line(Loc.Tr("server.disabled_by_mod")); return; }
        var q = ServerData.Quote(CurrentTier, demand, TakeTenants);
        Line(Text($"预计月收支　自研 ¥{q.GameRevenue:N0} + 外租 ¥{q.TenantRevenue:N0} − 月费 ¥{q.Fee:N0} = 净额 ¥{q.Net:N0}",
            Loc.InlineFormat($"Monthly forecast   Studio ¥{q.GameRevenue:N0} + tenants ¥{q.TenantRevenue:N0} − fee ¥{q.Fee:N0} = net ¥{q.Net:N0}")));
        if (!HasNoServer) Line(Text($"预计成功连接　自研 {q.Served:N0} · 外租 {q.TenantServed:N0}。月末先付月费，余额不足则当期停服。",
            Loc.InlineFormat($"Expected connections   Studio {q.Served:N0} · tenants {q.TenantServed:N0}. The fee is due at close. Insufficient cash pauses hosting for the month.")));
        if (LastReceipt is { } r)
        {
            int net = r.GameRevenue + r.TenantRevenue - r.Fee;
            Line(r.Paid ? Text($"第 {r.Month} 期实收　自研 ¥{r.GameRevenue:N0} · 外租 ¥{r.TenantRevenue:N0} · 实付 ¥{r.Fee:N0} · 净额 ¥{net:N0}",
                Loc.InlineFormat($"Close {r.Month} actual   Studio ¥{r.GameRevenue:N0} · tenants ¥{r.TenantRevenue:N0} · fee paid ¥{r.Fee:N0} · net ¥{net:N0}"))
                : Text($"第 {r.Month} 期停服：月费不足，实际收支 ¥0。下月自动重试。", Loc.InlineFormat($"Close {r.Month}: insufficient cash for the fee. Actual net ¥0. Retries next month.")));
        }
        else Line(Text("尚无服务器结算记录。", "No hosting receipt yet."));
        if (CurrentTier.CanUpgrade())
        {
            var next = ServerData.NextTier(CurrentTier);
            var n = ServerData.Quote(next, demand, TakeTenants);
            var price = ServerData.Data[next].PurchaseCost;
            string name = ServerData.GetTierName(next);
            Line(Text($"{name}　容量 {ServerData.Data[next].Capacity:N0} · 月费 ¥{n.Fee:N0} · 当前需求下月净额 ¥{n.Net:N0}",
                Loc.InlineFormat($"{name}   Capacity {ServerData.Data[next].Capacity:N0} · fee ¥{n.Fee:N0} · net at current demand ¥{n.Net:N0}")));
            Action("BuyServer", Text($"购买{name}　¥{price:N0}", Loc.InlineFormat($"Buy {name}   ¥{price:N0}")), () => { if (UpgradeServer()) Refresh(); });
        }
        Line(Text("空闲容量出租", "Spare capacity"), true);
        Line(Text($"自研游戏优先，每个成功连接 ¥2/月。可用余量每月最多承接 {ServerData.TenantOrder:N0} 个外部连接，成功连接 ¥1/月。可靠性 {Reliability:P1}。",
            Loc.InlineFormat($"Studio games have priority and earn ¥2 per successful connection per month. Rent up to {ServerData.TenantOrder:N0} spare seats at ¥1 each. Reliability {Reliability:P1}.")));
        string unlockHosting = HasNoServer ? Loc.TrF("server.unlock_hosting", ServerData.GetTierName(ServerTier.Basic),
            ServerData.Data[ServerTier.Basic].PurchaseCost) : null;
        Action("Tenants", TakeTenants ? Text("停止接租", "Stop taking tenants") : Text("接入外部租户", "Accept tenants"), () => { TakeTenants = !TakeTenants; Refresh(); }, unlockHosting);
        Line(Text("在售游戏与需求来源", "On-sale games and demand sources"), true);
        Line(Text("按作品开启联网。首年按销量的 15% 估算并发，随后逐年减半，最低为首年的 1/8。空闲容量可为联网新作提供首发销量加成。",
            "Enable hosting per title. First-year demand is 15% of copies sold. It halves each year down to one eighth. Spare capacity boosts online launches."));
        var games = _dev.CompletedProjects.Where(p => ServerData.OnSale(p, month)).ToList();
        if (games.Count == 0) Line(Text("还没有在售作品。购机后可先接租户，也可等首款联网游戏发售再购买。", "No titles on sale. Buy capacity for tenants now or wait for your first online release."));
        for (int i = 0; i < games.Count; i++)
        {
            var game = games[i];
            int load = ServerData.TitleDemand(game, month);
            var model = game.PriceModel == PriceModel.Free ? Text("免费", "Free") : Text("付费", "Paid");
            var title = new Label { Text = GameTitles.DisplayName(game), TooltipText = game.Name, MaxLinesVisible = 1,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, MouseFilter = Control.MouseFilterEnum.Pass };
            Theme.ApplyLabel(title, 15, Theme.TextTitle);
            page.AddChild(title);
            Line(Text($"{model} · 销量 {game.Sales:N0} · 需求 {load:N0}", Loc.InlineFormat($"{model} · {game.Sales:N0} copies · demand {load:N0}")));
            bool enable = !game.OnlineServices;
            Action("Game" + i, enable ? Text("开启联网服务", "Enable online services") : Text("关闭联网服务", "Disable online services"),
                () => { if (SetOnline(game, enable)) Refresh(); }, enable ? unlockHosting : null);
        }
        Line(Loc.Tr("server.all_tiers_title"), true);
        foreach (var (level, plan) in ServerData.Data)
        {
            if (level == ServerTier.None) continue;
            Line(Loc.TrF("server.tier_row", ServerData.GetTierName(level), plan.Capacity, plan.MonthlyCost,
                plan.PurchaseCost, plan.Reliability * 100, level == CurrentTier ? Loc.Tr("server.current_marker") : ""));
        }
        if (scroll > 0) scroller.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scroll);
        var refresh = new Timer { WaitTime = 0.4, Autostart = true };
        refresh.Timeout += () => { if (_gm.GameMonth != month && !panel.IsQueuedForDeletion()) Refresh(); };
        panel.AddChild(refresh);
    }
}
