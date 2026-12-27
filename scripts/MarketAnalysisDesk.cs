using Godot;
using System;
using System.Linq;
using System.Runtime.CompilerServices;

public partial class GameManager
{
    // Only navigation survives an industry window repaint. Never retain observations or a payment intent.
    private sealed class MarketDeskView
    {
        public string Page = "buyers", Region, Maker, Peer;
        public GameProject Release;
        public readonly UnitMarketView Units = new();
    }
    private readonly ConditionalWeakTable<Control, MarketDeskView> _marketDeskViews = new();
    private static string AnalysisText(string key, params object[] args) => Loc.TrF("industry_model.market." + key, args);

    internal void BuildMarketAnalysisDesk(VBoxContainer body)
    {
        var view = _marketDeskViews.GetOrCreateValue(body);
        view.Region ??= HomeRegion;
        var pane = WorkspaceUi.Stack();
        pane.Name = "MarketAnalysis";
        body.AddChild(pane);
        void Draw()
        {
            WorkspaceUi.Clear(pane);
            var tabs = WorkspaceUi.Actions();
            pane.AddChild(tabs);
            foreach (var key in new[] { "buyers", "units", "ecosystem", "signals" })
            {
                string title = key == "units" ? UnitMarketText("title") :
                    key == "ecosystem" ? Loc.Tr("legacy.industry.platform.name") : AnalysisText(key);
                var button = WorkspaceUi.ActionButton(title, () => { view.Page = key; Draw(); }, view.Page == key);
                button.Name = "MarketTab_" + key;
                tabs.AddChild(button);
            }
            var world = WorkspaceUi.ActionButton(Loc.Tr("world_map.title"), ShowWorldMap);
            world.Name = "MarketWorldMap";
            tabs.AddChild(world);
            switch (view.Page)
            {
                case "units": DrawUnitMarket(pane, view.Units, Draw); break;
                case "ecosystem": DrawPlatformMarket(pane, view, Draw); break;
                case "signals": DrawSignalMarket(pane, view, Draw); break;
                default: DrawBuyerMarket(pane, view, Draw); break;
            }
        }
        Draw();
    }

    private static void MarketPicker(Container host, string name, string[] labels, int selected, Action<int> change)
    {
        var picker = new OptionButton { Name = name, FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        StyleBusinessPicker(picker);
        foreach (string label in labels) picker.AddItem(label);
        picker.Select(selected);
        picker.TooltipText = labels[selected];
        picker.ItemSelected += index => change((int)index);
        host.AddChild(picker);
    }

    private static void MarketBar(Container host, string label, double value, double scale)
    {
        host.AddChild(WorkspaceUi.Text(label));
        var bar = WorkspaceUi.Progress(scale > 0 ? value / scale : 0);
        bar.AccessibilityName = label;
        host.AddChild(bar);
    }

    private void DrawBuyerMarket(VBoxContainer pane, MarketDeskView view, Action redraw)
    {
        var pricing = WorkspaceUi.Card(pane, rail: WorkspaceUi.Accent);
        WorkspaceUi.Heading(pricing, PricingText("manage"), AnalysisText("why"));
        var games = _devMgr.Projects.Where(p => _devMgr.GetReleasePricing(p) != null).ToArray();
        if (games.Length > 0)
        {
            int index = Math.Max(0, Array.IndexOf(games, view.Release));
            var game = view.Release = games[index];
            MarketPicker(pricing, "MarketRelease", games.Select(p => p.Name).ToArray(), index,
                i => { view.Release = games[i]; redraw(); });
            var row = WorkspaceUi.Actions();
            pricing.AddChild(row);
            AddReleasePricingEntry(row, game);
            if (game.Market?.Receipts is { Count: > 0 } history)
            {
                var recent = history.TakeLast(2).Reverse().ToArray();
                int max = recent.Max(r => r.Units);
                foreach (var sale in recent)
                {
                    string terms = sale.Pricing == null ? "—" : ReleaseTermsText(sale.Pricing);
                    MarketBar(pricing, TargetDate(sale.Month) + " · " + terms + " · " + AnalysisText("units", sale.Units), sale.Units, max);
                }
            }
        }
        else pricing.AddChild(WorkspaceUi.Text(AnalysisText("empty")));

        var rows = ConsumerMarketSummary();
        if (rows.Count == 0) { pane.AddChild(WorkspaceUi.Text(AnalysisText("empty"))); return; }
        int month = rows.Max(r => r.Month);
        var now = rows.Where(r => r.Month == month).OrderByDescending(r => r.Purchases).ToArray();
        var before = rows.Where(r => r.Month == month - 1).ToDictionary(r => r.Region, r => r.Purchases);
        double total = now.Sum(r => r.Purchases), peak = rows.Max(r => r.Purchases);
        WorkspaceUi.Heading(pane, AnalysisText("retail", TargetDate(month)) + " · " + AnalysisText("units", total), AnalysisText("scope"));
        foreach (var r in now)
        {
            var card = WorkspaceUi.Card(pane);
            bool paired = before.TryGetValue(r.Region, out double prior);
            WorkspaceUi.Heading(card, CampusRegionName(r.Region) + (paired ? " · " + AnalysisText("delta", r.Purchases - prior) : ""));
            string mix = total > 0 ? AnalysisText("mix", r.Purchases, r.Purchases / total) : AnalysisText("units", r.Purchases);
            MarketBar(card, TargetDate(month) + " · " + mix, r.Purchases, peak);
            if (paired) MarketBar(card, TargetDate(month - 1) + " · " + AnalysisText("units", prior), prior, peak);
        }
    }

    private void DrawPlatformMarket(VBoxContainer pane, MarketDeskView view, Action redraw)
    {
        var actions = WorkspaceUi.Actions();
        pane.AddChild(actions);
        var manage = WorkspaceUi.ActionButton(Loc.Tr("industry.tab.os"), () => ShowIndustryDesk("os"));
        manage.Name = "MarketManageOs";
        actions.AddChild(manage);
        pane.AddChild(WorkspaceUi.Text(AnalysisText("eco_hint")));
        var rows = ReadPlatformEcosystems();
        var regions = rows.Select(r => r.RegionId).Distinct().ToArray();
        if (regions.Length == 0) { pane.AddChild(WorkspaceUi.Text(AnalysisText("empty"))); return; }
        int index = Math.Max(0, Array.IndexOf(regions, view.Region));
        view.Region = regions[index];
        MarketPicker(pane, "MarketRegion", regions.Select(CampusRegionName).ToArray(), index,
            i => { view.Region = regions[i]; redraw(); });
        var versions = rows.Where(r => r.RegionId == view.Region).OrderByDescending(r => r.InstalledDevices).ToArray();
        double devices = versions.Max(r => r.InstalledDevices) ?? 0, apps = versions.Max(r => r.CompatibleApplications);
        foreach (var r in versions)
        {
            var card = WorkspaceUi.Card(pane);
            WorkspaceUi.Heading(card, r.Name + " · v" + r.MajorVersion + (r.OnSale == false ? " · " + AnalysisText("off") : "")
                + (r.Supported ? "" : " · " + AnalysisText("unsupported")));
            if (r.InstalledDevices is double count) MarketBar(card, AnalysisText("devices", count), count, devices);
            else card.AddChild(WorkspaceUi.Text(AnalysisText("devices", "—"), color: WorkspaceUi.Muted));
            MarketBar(card, AnalysisText("apps", r.CompatibleApplications), r.CompatibleApplications, apps);
            MarketBar(card, AnalysisText("drivers", r.DriverCoverage), r.DriverCoverage, 1);
        }
    }

    private void DrawSignalMarket(VBoxContainer pane, MarketDeskView view, Action redraw)
    {
        var names = ObserveMarketCompanies();
        if (names.Length == 0) { pane.AddChild(WorkspaceUi.Text(AnalysisText("empty"))); return; }
        int index = Math.Max(0, Array.IndexOf(names, view.Maker));
        string maker = view.Maker = names[index];
        var panel = WorkspaceUi.Card(pane, rail: WorkspaceUi.Accent);
        panel.AddChild(WorkspaceUi.Text(AnalysisText("company")));
        MarketPicker(panel, "MarketMaker", names, index, i => { view.Maker = names[i]; redraw(); });
        var peers = names.Where(n => n != maker).ToArray();
        if (peers.Length > 0)
        {
            int other = Math.Max(0, Array.IndexOf(peers, view.Peer));
            view.Peer = peers[other];
            panel.AddChild(WorkspaceUi.Text(AnalysisText("against")));
            MarketPicker(panel, "MarketPeer", peers, other, i => { view.Peer = peers[i]; redraw(); });
        }
        var order = WorkspaceUi.Stack();
        panel.AddChild(order);
        void Quote(bool confirm = false, string notice = null)
        {
            WorkspaceUi.Clear(order);
            int month = GameMonth;
            var quote = QueryPlayerMarketResearch(maker);
            string Status(string code) => Loc.Tr("industry.market_analysis.research.status." + code);
            if (notice != null && notice != quote.Status) order.AddChild(WorkspaceUi.Text(Status(notice)));
            string info = maker + " · " + Status(quote.Status);
            if (quote.Cost > 0) info += $" · ¥{quote.Cost:N0}";
            if (quote.Available is int due) info += " · " + AnalysisText("due", TargetDate(due));
            order.AddChild(WorkspaceUi.Text(info));
            if (quote.Status != "available") return;
            var actions = WorkspaceUi.Actions();
            order.AddChild(actions);
            if (!confirm)
            {
                var start = WorkspaceUi.ActionButton(AnalysisText("order"), () => Quote(true));
                start.Name = "MarketOrder";
                actions.AddChild(start);
                return;
            }
            var pay = WorkspaceUi.ActionButton(AnalysisText("confirm", quote.Cost), () =>
            {
                if (!actions.IsInsideTree() || view.Maker != maker) return;
                var fresh = QueryPlayerMarketResearch(maker);
                if (month != GameMonth || fresh.Status != "available" || fresh.Cost != quote.Cost || fresh.Available != quote.Available)
                { Quote(false, "stale"); return; }
                Quote(false, OrderPlayerMarketResearch(maker, month).Status);
            }, true);
            pay.Name = "MarketConfirm";
            actions.AddChild(pay);
            actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("legacy.cancel"), () => Quote()));
        }
        Quote();
        pane.AddChild(WorkspaceUi.Text(AnalysisText("range")));
        var companies = peers.Length > 0 ? new[] { maker, view.Peer } : new[] { maker };
        var observations = companies.Select(n => ObserveCompetitorIntelligence(RivalPlayer, n)).ToArray();
        void Compare(string title, Func<CompetitorBelief, CompetitorDatedRange?> select, bool percent = false)
        {
            var card = WorkspaceUi.Card(pane);
            WorkspaceUi.Heading(card, title);
            var values = observations.Select(b => b == null ? null : select(b)).ToArray();
            for (int i = 0; i < values.Length; i++)
                if (values[i] is {} v && (v.Available > GameMonth || v.Month > GameMonth)) values[i] = null;
            double low = percent ? 0 : values.Min(v => Math.Min(0, v?.Range.Minimum ?? 0));
            double high = percent ? 1 : values.Max(v => Math.Max(0, v?.Range.Maximum ?? 0));
            for (int i = 0; i < values.Length; i++)
            {
                string label = companies[i] + " · ";
                if (values[i] is not {} data)
                {
                    card.AddChild(WorkspaceUi.Text(label + CompetitionText("undisclosed")));
                    continue;
                }
                var interval = data.Range;
                string Format(double x) => percent ? $"{x:P1}" : $"¥{x:N0}";
                label += Format(interval.Minimum) + " – " + Format(interval.Maximum);
                card.AddChild(WorkspaceUi.Text(label));
                var band = new Control { CustomMinimumSize = new(0, 10), MouseFilter = Control.MouseFilterEnum.Ignore };
                band.Draw += () =>
                {
                    float X(double x) => high > low ? (float)Math.Clamp((x - low) / (high - low), 0, 1) * Math.Max(0, band.Size.X - 2) : 0;
                    float start = X(interval.Minimum);
                    band.DrawRect(new Rect2(Vector2.Zero, band.Size), WorkspaceUi.Soft);
                    band.DrawRect(new Rect2(start, 0, X(interval.Maximum) - start + 2, band.Size.Y), WorkspaceUi.Accent);
                };
                card.AddChild(band);
                string source = Loc.Tr("industry.market_analysis.source." + data.Source);
                card.AddChild(WorkspaceUi.Text(AnalysisText("observed", source, TargetDate(data.Month), TargetDate(data.Available)), color: WorkspaceUi.Muted));
            }
        }
        Compare(CompareText("cash"), b => b.CashRange);
        Compare(AnalysisText("valuation"), b => b.Valuation);
        Compare(AnalysisText("share"), b => b.PlatformShare, true);
    }
}
