using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const string MoneyGuide = "tut.money_map.";
    private (DragPanel Window, Action RefreshAccess) _tutorialEarningsMap;
    private sealed record MoneyRoute(string Group, string Id, Action Open, string Pack = null)
    {
        public bool OpensCashbook => Id is "liveops" or "events";
        public string CashbookId => Id switch {
            "followup" => "game",
            "companies" or "trading" or "holdings" or "margin" or "listing" => "securities",
            _ => Id
        };
    }

    private List<MoneyRoute> TutorialMoneyRoutes()
    {
        void DevPage(Action<DevMenu> open)
        {
            _openPopup?.Close();
            _openPopup = new DevMenu(this);
            open(_openPopup);
        }
        void ExchangePage(int tab)
        {
            _exchangeTab = tab;
            _exchangeNotice = default;
            ShowExchangeDesk();
        }

        var routes = new List<MoneyRoute> {
            new("work", "game", ShowDevCenterPanel),
            new("work", "contracts", ShowContractsPanel),
            new("work", "voice", ShowVoiceDesk, "voice"),
            new("work", "software", ShowSoftwareDesk, "software"),
            new("work", "followup", () => DevPage(menu => menu.RenderPostRelease())),
            new("work", "publisher", () => DevPage(menu => menu.RenderPublishingCenter())),
            new("work", "engine", () => DevPage(menu => menu.ShowEnginePage())),
            new("work", "hosting", ShowServerPanel),
            new("work", "liveops", () => OpenFinancePanel("liveops")),
            new("work", "events", () => OpenFinancePanel("events")),
            new("invest", "companies", ShowCompanyPanel),
            new("invest", "trading", () => ExchangePage(0), "exchange"),
            new("invest", "holdings", () => ExchangePage(4), "exchange"),
            new("invest", "margin", () => ExchangePage(3), "exchange"),
            new("costs", "bills", ShowFinancePanel),
            new("costs", "records", ShowRecordShop),
            new("costs", "lottery", ShowLotteryDesk, "lottery")
        };
        if (!_gameOver && ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem))
            routes.Add(new("capital", "loan", OpenStudioCredit));
        routes.Add(new("capital", "listing", ShowIssuerDesk));

        void Expansion(string slot, string id, bool active, Action open)
        {
            if (active || DlcManager.Loaded.Any(pack => pack.Id == slot))
                routes.Add(new("dlc", id, active ? open : null));
        }
        Expansion(FranchiseSlot, "franchise", FranchiseAvailable && HasStudioClock, () => OpenFranchiseDesk());
        Expansion(FoundrySlot, "foundry", FoundryAvailable && HasStudioClock, OpenFoundryFromMore);
        Expansion(CorporateDlcId, "group", IsCorporateSession, () => CallCorporateDlc("open_desk"));
        if (HasIndustryCampaign) routes.RemoveAll(route => !EraShowsApp(route.Id switch {
            "hosting" or "liveops" => "server", "trading" or "holdings" or "margin" or "listing" => "market",
            "publisher" => "outgoing", "companies" => "company", "followup" => "engine", "bills" or "events" => "finance",
            "loan" => "bank", _ => route.Id }));
        return routes;
    }

    private void OpenTutorialEarningsMap()
    {
        var existing = _tutorialEarningsMap.Window;
        if (IsInstanceValid(existing) && !existing.IsQueuedForDeletion())
        {
            RaiseManagementPanel(existing);
            _tutorialEarningsMap.RefreshAccess();
            return;
        }

        var routes = TutorialMoneyRoutes();
        var window = MakeWorkspaceWindow(Loc.Tr(MoneyGuide + "title"), new(860, 585), new(330, 270));
        window.Name = "TutorialEarningsMap";
        RegisterLesson(window, "earnings", "manual.earnings");
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var page = WorkspaceUi.Stack(12);
        scroll.AddChild(page);
        var groups = WorkspaceUi.Actions();
        page.AddChild(groups);
        var intro = WorkspaceUi.Text("", 15);
        page.AddChild(intro);
        var choices = WorkspaceUi.Actions();
        page.AddChild(choices);

        var card = WorkspaceUi.Card(page, rail: DeskTeal);
        var title = WorkspaceUi.Text("", 20, DeskTeal);
        var path = new BoxContainer();
        path.AddThemeConstantOverride("separation", 6);
        card.AddChild(title);
        card.AddChild(path);
        void Reflow() => path.Vertical = scroll.Size.X < 540;
        scroll.Resized += Reflow;
        Reflow();
        var cash = WorkspaceUi.Text("", 15);
        var risk = WorkspaceUi.Text("", 14, WorkspaceUi.Warn);
        var unlock = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        var progress = WorkspaceUi.Text("", 14, DeskTeal);
        foreach (var label in new[] { cash, risk, unlock, progress }) card.AddChild(label);
        MoneyRoute selected = routes[0];
        var open = WorkspaceUi.ActionButton("", () => selected.Open?.Invoke(), primary: true);
        open.Name = "MoneyRouteOpen";
        open.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        var actions = WorkspaceUi.Actions();
        card.AddChild(actions);
        actions.AddChild(open);
        var ledger = WorkspaceUi.ActionButton(Loc.Tr(MoneyGuide + "check_cashbook"), () => OpenFinancePanel(selected.CashbookId));
        ledger.Name = "MoneyRouteCashbook";
        actions.AddChild(ledger);

        void RefreshAccess()
        {
            open.Disabled = selected.Open == null;
            bool locked = selected.Pack != null && !HasStudioPack(selected.Pack);
            progress.Visible = unlock.Visible = locked;
            ledger.Visible = !locked && selected.Open != null && !selected.OpensCashbook;
            if (locked)
            {
                var pack = Array.Find(StudioPacks, item => item.Id == selected.Pack);
                progress.Text = StudioPackProgress(pack);
                unlock.Text = Loc.TrF(MoneyGuide + "locked", BusinessText(pack.Zh, pack.En), pack.Revenue, pack.Price);
            }
            open.Text = Loc.Tr(MoneyGuide + (open.Disabled ? "inactive" : locked ? "view_pack" : selected.Id + ".open"));
        }
        var watch = new Timer { WaitTime = .5, Autostart = true };
        watch.Timeout += () => { if (unlock.Visible && window.IsVisibleInTree()) RefreshAccess(); };
        window.AddChild(watch);
        _tutorialEarningsMap = (window, RefreshAccess);
        window.TreeExiting += () => {
            if (_tutorialEarningsMap.Window == window) _tutorialEarningsMap = default;
        };
        window.Activated += RefreshAccess;
        open.FocusEntered += RefreshAccess;

        void SelectRoute(MoneyRoute route)
        {
            selected = route;
            string key = MoneyGuide + route.Id + ".";
            title.Text = Loc.Tr(key + "title");
            WorkspaceUi.Clear(path);
            foreach (var step in Loc.Tr(key + "flow").Split(" → "))
            {
                var tile = WorkspaceUi.Card(path, WorkspaceUi.Soft);
                tile.AddChild(WorkspaceUi.Text($"{path.GetChildCount()}. {step}", 14, DeskTeal));
            }
            cash.Text = Loc.Tr(key + "cash");
            risk.Text = Loc.Tr(key + "risk");
            foreach (var node in choices.GetChildren().OfType<Button>())
                WorkspaceUi.ButtonStyle(node, primary: node.Name == "MoneyRoute_" + route.Id);
            RefreshAccess();
        }
        void SelectGroup(string group)
        {
            intro.Text = Loc.Tr(MoneyGuide + group + ".intro");
            foreach (var node in groups.GetChildren().OfType<Button>())
                WorkspaceUi.ButtonStyle(node, primary: node.Name == "MoneyGroup_" + group);
            WorkspaceUi.Clear(choices);
            foreach (var route in routes.Where(route => route.Group == group))
            {
                var button = WorkspaceUi.ActionButton(Loc.Tr(MoneyGuide + route.Id + ".title"), () => SelectRoute(route));
                button.Name = "MoneyRoute_" + route.Id;
                choices.AddChild(button);
            }
            SelectRoute(routes.First(route => route.Group == group));
            scroll.ScrollVertical = 0;
        }
        foreach (string group in routes.Select(route => route.Group).Distinct())
        {
            var tab = WorkspaceUi.ActionButton(Loc.Tr(MoneyGuide + group + ".title"), () => SelectGroup(group));
            tab.Name = "MoneyGroup_" + group;
            groups.AddChild(tab);
        }
        SelectGroup(selected.Group);
    }
}
