using Godot;
using System.Linq;

public partial class GameManager
{
    private static readonly (ActionType Type, string Key)[] CompetitionActions =
    {
        (ActionType.Poach, "poach"), (ActionType.NegativePress, "press"), (ActionType.Lawsuit, "sue"),
        (ActionType.HostileTakeover, "takeover"), (ActionType.PriceWar, "pricewar"),
        (ActionType.ExclusiveDeal, "exclusive"), (ActionType.IPDispute, "ip")
    };

    private void ShowAttackPanel(AIStudio selectedTarget = null)
    {
        var window = MakeWorkspaceWindow(Loc.Tr("hud.attack"), new(850, 540), new(460, 285));
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var content = WorkspaceUi.Stack(12);
        scroll.AddChild(content);
        AddWindowGuide(content, "competition");
        var tabs = WorkspaceUi.Actions();
        content.AddChild(tabs);
        var page = WorkspaceUi.Stack(12);
        content.AddChild(page);
        int currentTab = 0;
        var names = new[] { "workui.corp.actions", "workui.corp.history", "workui.corp.credit" };
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            tabs.AddChild(WorkspaceUi.ActionButton(Loc.Tr(names[index]), () => { currentTab = index; Render(); scroll.ScrollVertical = 0; }));
        }

        void Render()
        {
            for (int i = 0; i < tabs.GetChildCount(); i++) WorkspaceUi.ButtonStyle(tabs.GetChild<Button>(i), i == currentTab);
            WorkspaceUi.Clear(page);
            if (currentTab == 1)
            {
                WorkspaceUi.Heading(page, Loc.Tr("workui.corp.history"));
                var logs = CorpActions.ActionLogs.TakeLast(10).Reverse().ToArray();
                if (logs.Length == 0) WorkspaceUi.Card(page).AddChild(WorkspaceUi.Text(Loc.Tr("workui.corp.no_history")));
                foreach (var log in logs)
                {
                    var entry = WorkspaceUi.Card(page, rail: log.Success ? DeskTeal : WorkspaceUi.Warn);
                    entry.AddChild(WorkspaceUi.Text(Loc.TrF("workui.corp.log_date", log.Month / 12 + 1, log.Month % 12 + 1), 12, WorkspaceUi.Muted));
                    entry.AddChild(WorkspaceUi.Text(log.Description, 14));
                }
                return;
            }
            if (currentTab == 2)
            {
                RenderCompetitionCredit(page, Render);
                return;
            }

            var studios = _competitor.Studios.Where(studio => !studio.IsAcquired).ToArray();
            WorkspaceUi.Heading(page, Loc.Tr("corp.select_target"), Loc.Tr("workui.corp.subtitle"));
            if (studios.Length == 0)
            {
                WorkspaceUi.Card(page).AddChild(WorkspaceUi.Text(Loc.Tr("corp.no_target").Trim()));
                return;
            }
            var target = studios.Contains(selectedTarget) ? selectedTarget : studios[0];
            var overview = WorkspaceUi.Card(page, WorkspaceUi.Soft);
            var picker = new OptionButton { Name = "CompetitionTarget", FitToLongestItem = false,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
            StyleBusinessPicker(picker);
            foreach (var studio in studios) picker.AddItem(studio.Name);
            picker.Selected = System.Array.IndexOf(studios, target);
            overview.AddChild(picker);
            var brief = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
            overview.AddChild(brief);
            var grid = new GridContainer { Name = "CompetitionActions" };
            grid.AddThemeConstantOverride("h_separation", 10);
            grid.AddThemeConstantOverride("v_separation", 10);
            page.AddChild(grid);
            void Reflow() => grid.Columns = scroll.Size.X >= 650 ? 2 : 1;
            scroll.Resized += Reflow;
            grid.TreeExiting += () => { if (IsInstanceValid(scroll)) scroll.Resized -= Reflow; };
            Reflow();
            var cards = new System.Collections.Generic.List<(ActionType Type, Label Terms, Label Reason, Label Details, Button Action)>();
            foreach (var item in CompetitionActions)
            {
                var card = WorkspaceUi.Card(grid);
                card.AddChild(WorkspaceUi.Text(Loc.Tr("corp." + item.Key), 16));
                var terms = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
                var reason = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
                var details = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
                card.AddChild(terms);
                card.AddChild(details);
                card.AddChild(reason);
                var action = WorkspaceUi.ActionButton(Loc.Tr("workui.corp.execute"), () =>
                {
                    string blocked = CorpActions.BlockReason(item.Type, target);
                    if (blocked != null) ShowToast(Loc.Tr("corp.failed"), blocked, DeskGold);
                    else CorpActions.Execute(item.Type, target);
                    if (target.IsAcquired) Render();
                    else UpdateActions();
                }, primary: true);
                action.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
                card.AddChild(action);
                cards.Add((item.Type, terms, reason, details, action));
            }
            void UpdateActions()
            {
                brief.Text = Loc.TrF("workui.corp.target_stats", target.Reputation, target.EmployeeCount, _res.Money);
                foreach (var (type, terms, reason, details, action) in cards)
                {
                    terms.Text = Loc.TrF("workui.corp.terms", CorpActions.GetCost(type), CorpActions.GetBaseSuccessRate(type, target) * 100);
                    string blocked = CorpActions.BlockReason(type, target);
                    action.Disabled = blocked != null;
                    reason.Visible = blocked != null;
                    reason.Text = blocked ?? "";
                    int fee = CorpActions.FailureLiability(type);
                    details.Text = type == ActionType.PriceWar
                        ? target.PriceWarReleasesLeft > 0
                            ? Loc.TrF("corp.pricewar_active", target.PriceWarReleasesLeft, CorporateActions.PriceWarCutPercent)
                            : Loc.TrF("corp.pricewar_terms", CorporateActions.PriceWarReleases, CorporateActions.PriceWarCutPercent)
                        : fee > 0 ? Loc.TrF("corp.failure_fee", fee) : "";
                    details.Visible = details.Text.Length > 0;
                }
            }
            picker.ItemSelected += index => { selectedTarget = target = studios[(int)index]; UpdateActions(); };
            UpdateActions();
            var refresh = new Timer { WaitTime = .5, Autostart = true };
            grid.AddChild(refresh);
            refresh.Timeout += UpdateActions;
        }
        Render();
    }

    private void RenderCompetitionCredit(VBoxContainer page, System.Action refresh)
    {
        WorkspaceUi.Heading(page, Loc.Tr("workui.corp.credit"));
        var card = WorkspaceUi.Card(page);
        if (Loan.HasActiveLoan)
        {
            card.AddChild(WorkspaceUi.Text($"{Loc.Tr("loan.principal")}  ¥{Loan.Principal:N0}", 18));
            card.AddChild(WorkspaceUi.Text($"{Loc.Tr("loan.rate")}  {Loan.InterestRate * 100:F1}%    ·    {Loc.Tr("loan.months_left")}  {Loan.RemainingMonths}", 13, WorkspaceUi.Muted));
            card.AddChild(WorkspaceUi.Text($"{Loc.Tr("loan.monthly_pay")}  ¥{Loan.MonthlyPayment:N0}", 14));
            var payoff = WorkspaceUi.ActionButton(Loc.TrF("workui.corp.payoff", Loan.GetEarlyPayoff()), () =>
            {
                if (!_res.SpendMoney(Loan.GetEarlyPayoff(), "loan_payoff"))
                {
                    ShowToast(Loc.Tr("loan.payoff"), Loc.Tr("ui.insufficient_funds"), DeskGold);
                    return;
                }
                Loan.PayOff();
                ShowToast(Loc.Tr("loan.paid"), Loc.Tr("loan.paid_msg"), DeskMint);
                refresh();
            });
            payoff.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            card.AddChild(payoff);
            return;
        }

        float CreditLimit()
        {
            var revenue = _devMgr.MonthlyProfitLog.TakeLast(12).Select(row => (float)row.revenue).DefaultIfEmpty(0).Average();
            return Loan.GetMaxLoanAmount(_res.Money, revenue, (int)(_devMgr.PublisherReputation * 100), _devMgr.IsListed);
        }
        float maxLoan = CreditLimit();
        card.AddChild(WorkspaceUi.Text(Loc.TrF("workui.corp.limit", maxLoan), 18));
        var buttons = WorkspaceUi.Actions();
        foreach (int amount in new[] { 50000, 100000, 200000, 500000, 1000000 }.Where(amount => amount <= maxLoan))
        {
            buttons.AddChild(WorkspaceUi.ActionButton(Loc.TrF("workui.corp.borrow", amount), () =>
            {
                if (Loan.TakeLoan(amount, CreditLimit()))
                {
                    _res.EarnMoney(amount, "loan");
                    ShowToast(Loc.Tr("loan.taken"), Loc.TrF("loan.taken_msg", amount, Loan.InterestRate * 100), DeskMint);
                }
                refresh();
            }));
        }
        if (buttons.GetChildCount() > 0) card.AddChild(buttons);
        else
        {
            buttons.Free();
            card.AddChild(WorkspaceUi.Text(Loc.Tr("workui.corp.no_credit"), 13, WorkspaceUi.Muted));
        }
    }
}
