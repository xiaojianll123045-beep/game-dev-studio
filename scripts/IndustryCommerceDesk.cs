using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private const string CommercePrefix = "industry.commerce.";
    private static string CommerceText(string key, params object[] args) => Loc.TrF(CommercePrefix + key, args);

    private void BuildIndustryCommerce(VBoxContainer body)
    {
        var content = WorkspaceUi.Stack(8);
        body.AddChild(content);
        void Draw() {
            WorkspaceUi.Clear(content);
            var market = ReadCommerceMarket();
            var s = Distribution;
            var intro = WorkspaceUi.Card(content, WorkspaceUi.Soft);
            WorkspaceUi.Heading(intro, CommerceText("portfolio"), CommerceText("balance", _res.Money));
            GovernanceButton(intro, BusinessText("软件与云服务", "Software & hosting"), () => ShowEmpireDesk("software"));
            U08Reserve(content,Draw);
            intro.AddChild(WorkspaceUi.Text(CommerceText("evidence")));
            foreach (var idea in IndustryCommerceConcept.All) DrawCommerceConcept(content, idea, market, Draw);
            var policy = WorkspaceUi.Card(content);
            WorkspaceUi.Heading(policy, CommerceText("format"), CommerceText("format.rules"));
            var media = WorkspaceUi.Actions(); policy.AddChild(media);
            foreach (var id in new[] { "cartridge", "disc", "download" }) {
                bool available = CommerceFormatAvailable(id);
                AddCommerceButton(media, CommerceText(id), available && s.Format != id, () => {
                    if (!CommerceFormatAvailable(id)) return;
                    foreach (var g in _devMgr.ReleasedGameSources().Where(p => p.Platform is Platform.Console or Platform.All))
                        s.Media.TryAdd(g.DesktopId, s.Format);
                    s.Format = id; Draw();
                }, s.Format == id);
            }
            policy.AddChild(WorkspaceUi.Text(CommerceText("medium.stats", CommerceText(s.Format), CommerceFormatReach(s.Format),
                IndustryCommerceModel.Piracy(s.Format, s.Protection, IndustryCommerceServiceStrength))));
            var sales = Industry.Hardware.Products.Select(p => p.LastSale).Where(sale => sale?.Month == GameMonth).ToList();
            policy.AddChild(WorkspaceUi.Text(CommerceText("hardware", sales.Sum(x => (long)x.Units), sales.Sum(x => (long)x.Units - x.Players),
                sales.Sum(x => (long)x.Players), sales.Sum(x => (long)x.PaidCopies))));
            policy.AddChild(WorkspaceUi.Text(CommerceText("hardware.tools")));
            if (DigitalStoreAvailable || CommerceTrial("store")?.Joined >= 0) DrawCommerceStore(content, market, Draw);
        }
        Draw();
    }

    private static void AddCommerceButton(Container parent, string label, bool enabled, Action action, bool selected = false)
    {
        var button = WorkspaceUi.ActionButton(label, action, selected);
        button.Disabled = !enabled;
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        button.CustomMinimumSize = new(Math.Min(255, Math.Max(115, label.Length * 7)), 36);
        parent.AddChild(button);
    }

    private void DrawCommerceConcept(VBoxContainer body, IndustryCommerceConcept idea, CommerceMarket market, Action redraw)
    {
        var t = CommerceTrial(idea.Id);
        bool open = CommerceWindow(idea);
        var card = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(card, CommerceText(idea.Id), CommerceText("need." + idea.Id));
        if (idea.Id == "cloud") card.AddChild(WorkspaceUi.Text(CommerceText("gpu")));
        if (t != null) {
            card.AddChild(WorkspaceUi.Text(CommerceText("rival", t.Pioneer == IndustryCommerceModel.Player ? CommerceText("player") : t.Pioneer)));
            string status = t.Failed >= 0 ? CommerceText("failed") : t.Proven >= 0 ? CommerceText("validated", t.Adopters.Count) :
                CommerceText("trial", GameMonth - t.Started, t.ClosedQuarter, t.Penetration);
            card.AddChild(WorkspaceUi.Text(status));
            if (t.Failed >= 0 && !open) return;
            foreach (var pair in t.Adopters.TakeLast(3)) card.AddChild(WorkspaceUi.Text(CommerceText("adopter", pair.Key, CommerceText("tactic." + pair.Value))));
        }
        if (t is { Joined: >= 0, Failed: < 0 }) {
            card.AddChild(WorkspaceUi.Text(CommerceText("ledger", t.LastIncome, t.LastCost, t.Customers)));
            if (idea.Id == "royalty") card.AddChild(WorkspaceUi.Text(CommerceText("licenses", t.LastLicensedCopies)));
            if (idea.Id == "subscription") card.AddChild(WorkspaceUi.Text(CommerceText("advances", t.LastRightsPayment)));
            if (idea.Id == "cloud") card.AddChild(WorkspaceUi.Text(CommerceText("remote", t.LastRemoteClients)));
            if (t.Paused || t.LastOperated < GameMonth && GameMonth > t.Joined)
                card.AddChild(WorkspaceUi.Text(CommerceText(t.Paused ? "suspended" : "unfunded"), 13, WorkspaceUi.Warn));
            AddCommerceButton(card, CommerceText(t.Paused ? "resume" : "pause"), true, () => { t.Paused = !t.Paused; redraw(); });
            return;
        }

        if (!open && t?.Proven is not >= 0) {
            card.AddChild(WorkspaceUi.Text(CommerceText("missing"), 13, WorkspaceUi.Muted));
            return;
        }
        bool ready = open && CommerceReady(idea.Id, market);
        card.AddChild(WorkspaceUi.Text(CommerceText(ready ? "available" : "missing") + " · " + CommerceText("upkeep", idea.Monthly)));
        double price = CommerceSwitchCost(idea);
        AddCommerceButton(card, CommerceText("start", price), ready && GovernanceCash >= price,
            () => { JoinIndustryCommerce(idea); redraw(); });
    }

    private void DrawCommerceStore(VBoxContainer body, CommerceMarket market, Action redraw)
    {
        var s = Distribution;
        var card = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(card, CommerceText("platform"), CommerceText("platform.rules"));
        var platforms = WorkspaceUi.Actions(); card.AddChild(platforms);
        foreach (var id in new[] { "open", "closed" }) AddCommerceButton(platforms, CommerceText(id),
            CommerceTrial("store")?.Joined is not >= 0 && s.Platform != id && (id != "closed" || !IndustryRivalAccessOrder), () => { s.Platform = id; redraw(); }, s.Platform == id);
        WorkspaceUi.Heading(card, CommerceText("protection"), CommerceText("protection.rules"));
        var protections = WorkspaceUi.Actions(); card.AddChild(protections);
        foreach (var id in new[] { "none", "drm", "service" }) AddCommerceButton(protections, CommerceText(id),
            s.Protection != id && (id == "none" || market.Capacity > 0), () => { s.Protection = id; redraw(); }, s.Protection == id);
        WorkspaceUi.Heading(card, CommerceText("channel"), CommerceText("fee.rules"));
        var label = WorkspaceUi.Text(CommerceText("fee", s.Fee)); card.AddChild(label);
        var slider = new HSlider { MinValue = 10, MaxValue = IndustryRivalAccessOrder ? 25 : 35, Step = 1, Value = s.Fee, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        slider.ValueChanged += value => { s.Fee = Math.Clamp((int)value, 10, IndustryRivalAccessOrder ? 25 : 35); label.Text = CommerceText("fee", s.Fee); };
        card.AddChild(slider);
        card.AddChild(WorkspaceUi.Text(CommerceText("accounts", s.Accounts, s.Accounts > 0 ? s.Entitlements / s.Accounts : 0, IndustryCommerceModel.LockIn(s))));
        if (CommerceComputeBypass) card.AddChild(WorkspaceUi.Text(CommerceText("bypass"), 13, WorkspaceUi.Warn));
        card.AddChild(WorkspaceUi.Text(CommerceText("retail", s.RetailPressure, IndustryCommerceHardwareDemand)));
        card.AddChild(WorkspaceUi.Text(CommerceText("channel.ledger", s.LastFeeIncome, s.LastTrafficCost, s.LastShare)));
        if (CommerceOperating("store")) U02Store(body, market, redraw);
        if (s.Platform != "open" || !CommerceOperating("store")) return;
        if (s.CampaignUntil >= GameMonth) {
            card.AddChild(WorkspaceUi.Text(CommerceText("promotion", CommerceText("tactic." + s.Campaign), s.CampaignTitle, s.CampaignUntil - GameMonth + 1))); return;
        }
        var title = CommerceCampaignTitle(market);
        if (title == null) return;
        card.AddChild(WorkspaceUi.Text(CommerceText("partner", title.Release.Name, title.Owner.Name)));
        var actions = WorkspaceUi.Actions(); card.AddChild(actions);
        foreach (var tactic in new[] { "exclusive", "giveaway" }) {
            double price = CommerceCampaignPrice(tactic, title);
            AddCommerceButton(actions, CommerceText(tactic, price), _res.Money >= price && (tactic != "exclusive" || !IndustryRivalAccessOrder), () => { RunCommerceCampaign(tactic); redraw(); });
        }
    }
}
