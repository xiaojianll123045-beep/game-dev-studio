using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class LiveOpsSystem
{
    internal static string DeskTitle => Loc.UiText("游戏运营管理", "Manage live operations");

    internal void ShowDesk() => ShowDesk(0);

    private void ShowDesk(int scrollPosition)
    {
        var panel = _gm.MakePanel(DeskTitle);
        panel.Name = "LiveOpsDesk";
        var scroll = _gm.AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var page = WorkspaceUi.Stack(8);
        scroll.AddChild(page);
        void Line(string value) => page.AddChild(WorkspaceUi.Text(value, 14));
        Line(Loc.UiText("免费游戏按活跃玩家取得运营收入。免费游戏和已托管的买断游戏需要支付团队运营成本。停运会同时关闭该作的联网托管。服务器月费仍在服务器面板单独结算。",
            "Free games earn income from active players. Free games and hosted paid games incur team operating costs. Pausing also stops hosting for that game. The Servers panel bills the studio’s server plan separately."));
        int month = _gm.GameMonth;
        bool enabled = ModAPI.IsFeatureEnabled(ModAPI.Features.LiveOpsSystem);
        bool hostingEnabled = HostingEnabled();
        if (!enabled) Line(Loc.UiText("游戏运营功能已关闭。", "Live operations are disabled."));
        var catalogue = GameMetrics;
        int count = 0;
        var titles = Catalogue();
        var editions = titles.Values.ToLookup(p => p.Name);
        foreach (var (key, game) in titles)
        {
            var m = MetricsFor(key, game);
            if (game.PriceModel != PriceModel.Free && !game.OnlineServices && !m.RestoreHosting && m.LastReceipt == null) continue;
            bool onSale = ServiceLifeActive(game);
            bool canRestoreHosting = m.RestoreHosting && hostingEnabled;
            bool available = enabled && onSale && (RequiresOps(game) || canRestoreHosting);
            bool paused = m.Paused;
            string state = !onSale ? Loc.UiText("已退市", "Off sale") : paused ? Loc.UiText("已停运", "Paused") :
                RequiresOps(game) ? Loc.UiText("运营中", "Operating") : Loc.UiText("未托管", "Hosting inactive");
            string title = GameTitles.DisplayName(game);
            var copies = editions[game.Name];
            if (copies.Count() > 1) title += $" (#{copies.TakeWhile(p => p != game).Count() + 1})";
            page.AddChild(WorkspaceUi.Text($"{title} · {game.Platform.Name()} · {state}", 17));
            if (available)
            {
                var quote = Forecast(game, m, retail: OnSale(game));
                long income = quote.Income, cost = (long)quote.Cost, net = income - cost;
                if (paused) Line(Loc.UiText("恢复后的下期估算", "Forecast if resumed"));
                Line(Loc.UiText($"按当前玩家数预计下期运营：收入 ¥{income:N0}，成本 ¥{cost:N0}，净额 ¥{net:N0}。",
                    Loc.InlineFormat($"Next operating period at current player numbers: income ¥{income:N0}, cost ¥{cost:N0}, net ¥{net:N0}.")));
            }
            if (m.LastReceipt is { } r)
            {
                long net = r.Income - r.Cost;
                Line(r.Funded ? Loc.UiText($"第 {r.Month} 期实收 ¥{r.Income:N0}，实付 ¥{r.Cost:N0}，净额 ¥{net:N0}。",
                    Loc.InlineFormat($"Period {r.Month}: received ¥{r.Income:N0}, paid ¥{r.Cost:N0}, net ¥{net:N0}.")) :
                    Loc.UiText($"第 {r.Month} 期资金不足，已停运，当期收支均为 ¥0。", Loc.InlineFormat($"Period {r.Month}: insufficient funds. Operations paused with ¥0 received or paid.")));
            }
            if (available)
            {
                var toggle = WorkspaceUi.ActionButton(paused ? Loc.UiText("恢复运营", "Resume operations") : Loc.UiText("暂停运营", "Pause operations"), () =>
                {
                    if (!_gm.IsTopManagementPanel(panel) || panel.IsQueuedForDeletion() || catalogue != GameMetrics ||
                        Catalogue().GetValueOrDefault(key) != game || !ServiceLifeActive(game) ||
                        !ModAPI.IsFeatureEnabled(ModAPI.Features.LiveOpsSystem) || m.Paused != paused) return;
                    if (paused)
                    {
                        if (m.RestoreHosting && Services.ServerManager?.SetOnline(game, true) != true) return;
                        m.RestoreHosting = false;
                        m.Paused = false;
                    }
                    else if (RequiresOps(game)) Pause(key, game, m);
                    ShowDesk(scroll.ScrollVertical);
                });
                toggle.Name = "ToggleLiveOps" + count;
                page.AddChild(toggle);
            }
            U08Live(page,game,m,()=>ShowDesk(scroll.ScrollVertical));
            count++;
        }
        if (count == 0) Line(Loc.UiText("尚无需要运营的已发售游戏。", "No released games require live operations yet."));
        scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scrollPosition);
        var timer = new Timer { WaitTime = .4, Autostart = true };
        static bool HostingEnabled() => Services.ServerManager is { HasNoServer: false } &&
            ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem);
        var rendered = HostingStates(titles).ToArray();
        timer.Timeout += () =>
        {
            if (panel.IsQueuedForDeletion() || !_gm.IsTopManagementPanel(panel) || WorkspaceUi.HasPendingButtonPress(page)) return;
            if (_gm.GameMonth != month || hostingEnabled != HostingEnabled() ||
                enabled != ModAPI.IsFeatureEnabled(ModAPI.Features.LiveOpsSystem) ||
                !rendered.SequenceEqual(HostingStates(Catalogue())))
                ShowDesk(scroll.ScrollVertical);
        };
        IEnumerable<(string Key, GameProject Game, bool Online, bool Paused, bool Restore)> HostingStates(Dictionary<string, GameProject> entries)
        {
            foreach (var (key, game) in entries)
            {
                var metrics = GameMetrics.GetValueOrDefault(key);
                yield return (key, game, ServerData.HostingRequested(game), metrics?.Paused == true, metrics?.RestoreHosting == true);
            }
        }
        panel.AddChild(timer);
    }
}
