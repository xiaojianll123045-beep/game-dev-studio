using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static string DmText(string key) => Loc.Tr("dm.ui." + key);

    private void AddDmAdvisorTabs(VBoxContainer page)
    {
        if (!HasIndustryCampaign) return;
        var tabs = WorkspaceUi.Actions();
        page.AddChild(tabs);
        tabs.AddChild(WorkspaceUi.Title(DmText("diagnosis")));
        tabs.AddChild(WorkspaceUi.ActionButton(DmText("opportunities"), () => OpenDmResearch("advice")));
    }

    private void ShowDmResearch() => OpenDmResearch("opportunities");

    private void OpenDmResearch(string page)
    {
        if (!HasIndustryCampaign) return;
        var panel = CreateManagementPanel(DmText("title"), true, new Vector2(1020, 680));
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var body = WorkspaceUi.Stack();
        body.Name = "DmResearch";
        scroll.AddChild(body);
        var desk = new DmUi(this, body, page);
        var tree = GetTree();
        void SyncSession()
        {
            if (desk.Current) return;
            WorkspaceUi.Clear(body);
            scroll.ScrollVertical = 0;
            desk = new DmUi(this, body, "opportunities");
            desk.Draw();
        }
        void Refresh() { if (desk.Current) desk.Draw(); else SyncSession(); }
        tree.ProcessFrame += SyncSession;
        IndustryMonthPresentation += Refresh;
        panel.TreeExiting += () =>
        {
            tree.ProcessFrame -= SyncSession;
            IndustryMonthPresentation -= Refresh;
        };
        desk.Draw();
    }

    // One navigation context per window. All business results are requested again on navigation.
    private sealed partial class DmUi
    {
        private readonly GameManager game;
        private readonly VBoxContainer root;
        private readonly string company;
        private readonly int generation;
        internal bool Current => generation == game.CommandControlGeneration && company == game.DmSurveySessionCompany;
        private string page, notice, expanded;
        private readonly UnitMarketView units = new();
        private int offset;
        private static readonly string[] Pages = ["overview", "demand", "consumers", "brand", "product",
            "rivals", "hardware", "software", "trends", "advice"];

        internal DmUi(GameManager game, VBoxContainer root, string page)
        {
            this.game = game;
            company = game.DmSurveySessionCompany;
            generation = game.CommandControlGeneration;
            this.root = root;
            this.page = page;
        }

        private static string T(string key) => key == "units" ? UnitMarketText("title") : DmText(key);
        private string Date(int month) => month < 0 ? "—" : $"{game.CalendarYearAt(month)}-{month % 12 + 1:00}";
        private static string Field(string key, object value) => $"{T(key)}  {value}";
        private static void Text(Container parent, string text, Color? color = null) =>
            parent.AddChild(WorkspaceUi.Text(text, color: color));

        private static HFlowContainer Row(Container parent)
        {
            var row = WorkspaceUi.Actions();
            parent.AddChild(row);
            return row;
        }

        private Button Button(Container parent, string key, Action click, bool active = false)
        {
            var button = WorkspaceUi.ActionButton(T(key), () => { if (Current && parent.IsInsideTree()) click(); }, active);
            button.Name = "Dm_" + key;
            parent.AddChild(button);
            return button;
        }

        private void Pick(Container parent, string key, string[] labels, int index, Action<int> change)
        {
            if (labels.Length == 0) return;
            var field = WorkspaceUi.Stack(2);
            field.SizeFlagsHorizontal = Control.SizeFlags.Fill;
            parent.AddChild(field);
            Text(field, T(key), WorkspaceUi.Muted);
            var picker = new OptionButton { Name = "Dm_" + key, FitToLongestItem = false,
                AccessibilityName = T(key), TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
            StyleBusinessPicker(picker);
            picker.CustomMinimumSize = new(176, picker.CustomMinimumSize.Y);
            foreach (var label in labels) picker.AddItem(label);
            picker.Select(Math.Max(0, index));
            picker.TooltipText = picker.Text;
            picker.ItemSelected += i => { if (Current && picker.IsInsideTree()) change((int)i); };
            field.AddChild(picker);
        }

        private void Go(string destination)
        {
            page = destination;
            offset = 0;
            expanded = null;
            root.GetParent<ScrollContainer>().ScrollVertical = 0;
            Draw();
        }

        private void Links(Container parent, params string[] destinations)
        {
            foreach (string target in destinations) Button(parent, target, () => Go(target), page == target);
        }

        private void Toggle(string id)
        {
            expanded = expanded == id ? null : id;
            Draw();
        }

        private void Done(bool ok, string destination)
        {
            notice = ok ? "saved" : "failed";
            Go(ok ? destination : page);
        }

        private IEnumerable<TItem> Slice<TItem>(Container host, IReadOnlyList<TItem> items)
        {
            const int size = 8;
            if (items.Count == 0) Text(host, T("empty"), WorkspaceUi.Muted);
            offset = Math.Clamp(offset, 0, Math.Max(0, (items.Count - 1) / size * size));
            if (items.Count > size)
            {
                var nav = Row(host);
                Button(nav, "previous", () => { offset -= size; Draw(); }).Disabled = offset == 0;
                Text(nav, $"{offset + 1}–{Math.Min(offset + size, items.Count)} / {items.Count}");
                Button(nav, "next", () => { offset += size; Draw(); }).Disabled = offset + size >= items.Count;
            }
            return items.Skip(offset).Take(size);
        }

        internal void Draw()
        {
            WorkspaceUi.Clear(root);
            if (!game.HasIndustryCampaign) return;
            var heading = Row(root);
            Links(heading, "opportunities", "units", "reputation", "competition", "orders");
            Button(heading, "refresh", Draw);
            var world = WorkspaceUi.ActionButton(Loc.Tr("world_map.title"), () => { if (Current) game.ShowWorldMap(); });
            world.Name = "DmWorldMap";
            heading.AddChild(world);
            var commands = Row(root);
            Links(commands, "direction");
            Button(commands, "request", () => BeginRequest(null), page == "request");
            Button(commands, "buy", () => Go("shop"), page == "shop");
            Links(commands, "manage", "review");
            if (CanSell()) Links(commands, "service");
            var columns = new HBoxContainer();
            root.AddChild(columns);
            var nav = WorkspaceUi.Stack(5);
            nav.SizeFlagsHorizontal = Control.SizeFlags.Fill;
            columns.AddChild(nav);
            Links(nav, Pages);
            nav.AddChild(new HSeparator());
            Links(nav, "shop", "contracts", "library");
            var body = WorkspaceUi.Stack();
            columns.AddChild(body);
            string caption = company == PlayerTechCompany ? game.Founder.CompanyName : company;
            WorkspaceUi.Heading(body, T(page), Field("company", caption) + "   ·   " + Field("month", UnitNumber(Date(game.GameMonth))));
            if (notice != null)
            {
                Text(body, T(notice), notice == "saved" ? WorkspaceUi.Accent : WorkspaceUi.Warn);
                notice = null;
            }
            switch (page)
            {
                case "units": game.DrawUnitMarket(body, units, () => { if (Current) Draw(); }); break;
                case "review": Review(body); break;
                case "manage": Manage(body); break;
                case "advice": Advice(body); break;
                case "orders": case "shop": case "contracts": case "service":
                case "direction": case "request": Survey(body); break;
                default: Reports(body); break;
            }
        }
    }
}
