using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string ReverseDeskText(string key, params object[] args) => Loc.TrF("industry.reverse_desk." + key, args);

    private void ShowReverseEngineeringDesk()
    {
        var window = MakeWorkspaceWindow(ReverseDeskText("title"), new(760, 610), new(380, 300));
        IndustryWorkspaceTheme.Apply(window);
        var scroll = AddScroll(window);
        scroll.FollowFocus = true;
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var body = WorkspaceUi.Stack();
        body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(body);

        (string, string, int, string) sampleSelection = default;
        string restoreSelection = null;
        (int, int, int, int, int) Stamp() => (GameMonth, Loc.CurrentLang, Industry.TeardownOrders.Count,
            Industry.RestorationOrders.Count, Industry.SoftwareSamples.Count);
        var drawn = Stamp();
        void Draw()
        {
            int position = scroll.ScrollVertical;
            WorkspaceUi.Clear(body);
            window.SetWorkspaceTitle(ReverseDeskText("title"));
            var names = TopologyCompanyNames(out _);
            foreach (var firm in MarketRivals.Firms) names.TryAdd(RivalTechCompany(firm.Name), firm.Name);
            string Maker(string id) => names.GetValueOrDefault(id, id);

            var samples = WorkspaceUi.Card(body);
            WorkspaceUi.Heading(samples, ReverseDeskText("samples"));
            var quotes = ListWorldTechTeardownSamples();
            if (quotes.Length == 0) samples.AddChild(WorkspaceUi.Text(ReverseDeskText("no_samples")));
            else {
                static (string, string, int, string) Key(WorldTechTeardownOrder q) => (q.SourceKind, q.SourceCompanyId, q.ModelQuarter, q.TechId);
                DrawSampleQuotes(samples, quotes, Maker, Draw, Array.FindIndex(quotes, q => Key(q) == sampleSelection),
                    q => sampleSelection = Key(q));
            }
            var restore = WorkspaceUi.Card(body);
            WorkspaceUi.Heading(restore, ReverseDeskText("restore"));
            var offers = ListWorldTechRestorationQuotes();
            if (offers.Length == 0) restore.AddChild(WorkspaceUi.Text(ReverseDeskText("no_restoration")));
            else {
                DrawReverseQuotePicker(restore, "Restoration", ReverseDeskText("restore"), ReverseDeskText("fund"), offers,
                    q => TechnologyMarketTitle(q.TechId), q => ReverseDeskText("restore_grade", WorldTechnology.UsableRestorationGrade(PlayerTechCompany, q.TechId)),
                    q => (q.Fee, q.OrderedMonth, q.DueMonth), q => q == QuoteWorldTechRestoration(q.TechId) && OrderWorldTechRestoration(q),
                    Draw, Array.FindIndex(offers, q => q.TechId == restoreSelection), q => restoreSelection = q.TechId);
            }
            DrawPlayerReverseOrders(body, Maker);
            scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, position);
            drawn = Stamp();
        }
        Draw();
        var timer = new Timer { WaitTime = .35, Autostart = true };
        timer.Timeout += () => {
            if (window.IsVisibleInTree() && !window.IsQueuedForDeletion() && drawn != Stamp() && !WorkspaceUi.HasPendingButtonPress(body) &&
                !body.FindChildren("*", "OptionButton", true, false).OfType<OptionButton>().Any(p => p.GetPopup().Visible)) Draw();
        };
        window.AddChild(timer);
    }

    private string ReverseSampleName(WorldTechTeardownOrder order, Func<string, string> maker) =>
        ReverseDeskText(order.SourceKind == "software" ? "software" : "hardware", maker(order.SourceCompanyId),
            order.SourceKind == "software" ? order.ModelQuarter.ToString() : RivalDate(order.ModelQuarter), TechnologyMarketTitle(order.TechId));

    private void DrawSampleQuotes(Container parent, WorldTechTeardownOrder[] quotes, Func<string, string> maker, Action refresh,
        int initial = 0, Action<WorldTechTeardownOrder> selected = null) =>
        DrawReverseQuotePicker(parent, "RivalTeardown", ReverseDeskText("samples"), ReverseDeskText("order"), quotes,
            q => ReverseSampleName(q, maker), q => ReverseDeskText(q.SourceKind == "software" ? "released" : "shipped", TargetDate(q.FirstShipment), q.Grade),
            q => (q.Fee, q.OrderedMonth, q.DueMonth), OrderWorldTechReverseEngineering, refresh, initial, selected);

    private void DrawReverseQuotePicker<T>(Container parent, string name, string label, string action, T[] quotes,
        Func<T, string> title, Func<T, string> grade, Func<T, (float Fee, int Start, int End)> terms, Func<T, bool> order,
        Action refresh, int initial, Action<T> selected)
    {
        var picker = new OptionButton { Name = name + "Samples", AccessibilityName = label, FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        StyleBusinessPicker(picker);
        foreach (var quote in quotes) picker.AddItem(title(quote));
        parent.AddChild(picker);
        var details = WorkspaceUi.Text("");
        details.Name = name + "Quote";
        parent.AddChild(details);
        var button = WorkspaceUi.ActionButton(action, () => {
            if (!order(quotes[picker.Selected])) ShowToast(ReverseDeskText("title"), ReverseDeskText("refused"), WorkspaceUi.Warn);
            refresh();
        }, true);
        button.Name = "Order" + name;
        parent.AddChild(button);
        void UpdateFunds() {
            float fee = terms(quotes[picker.Selected]).Fee;
            button.Disabled = _res.Money - StudioDue < fee || !_res.CanSpendExactMoney(fee);
            button.TooltipText = button.Disabled ? ReverseDeskText("funds") : "";
        }
        void Select(int i) {
            var quote = quotes[i];
            var (fee, start, end) = terms(quote);
            picker.TooltipText = title(quote);
            details.Text = grade(quote) + "\n" + ReverseDeskText("terms", fee, end - start, TargetDate(end));
            selected?.Invoke(quote);
            UpdateFunds();
        }
        picker.ItemSelected += i => Select((int)i);
        picker.Select(Math.Max(initial, 0));
        Select(picker.Selected);
        var fundsTimer = new Timer { WaitTime = .35, Autostart = true };
        fundsTimer.Timeout += () => { if (button.IsVisibleInTree()) UpdateFunds(); };
        button.AddChild(fundsTimer);
    }

    private void DrawPlayerReverseOrders(Container body, Func<string, string> maker)
    {
        var history = WorkspaceUi.Card(body);
        history.Name = "PlayerReverseOrders";
        WorkspaceUi.Heading(history, ReverseDeskText("history"));
        var teardowns = Industry.TeardownOrders.Where(o => o.CompanyId == PlayerTechCompany).Reverse();
        var restorations = Industry.RestorationOrders.Where(o => o.CompanyId == PlayerTechCompany).ToDictionary(o => o.TechId);
        bool any = false;
        foreach (var order in teardowns) {
            any = true;
            string status = order.CompletedMonth is int end ? ReverseDeskText("acquired", TargetDate(end), order.Grade,
                WorldTechnology.UsableRestorationGrade(PlayerTechCompany, order.TechId)) : ReverseDeskText("in_lab", TargetDate(order.DueMonth), order.Grade);
            if (restorations.TryGetValue(order.TechId, out var restore))
                status += "\n" + (restore.CompletedMonth is int done ? ReverseDeskText("restored", TargetDate(done)) : ReverseDeskText("restoring", TargetDate(restore.DueMonth)));
            history.AddChild(WorkspaceUi.Text(ReverseSampleName(order, maker) + "\n" + status));
        }
        if (!any) history.AddChild(WorkspaceUi.Text(ReverseDeskText("no_orders")));
    }
}
