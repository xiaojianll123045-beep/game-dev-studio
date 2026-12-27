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
        var tabs = WorkspaceUi.Actions();
        content.AddChild(tabs);
        var page = WorkspaceUi.Stack(12);
        content.AddChild(page);
        int currentTab = 0;
        Employee selectedLead = null;
        System.Action refreshActions = null;
        var social = WorkspaceUi.ActionButton(StudioSocialTitle, () => ShowStudioSocial());
        void Refresh()
        {
            social.Text = StudioSocialTitle;
            refreshActions?.Invoke();
        }
        var refresh = new Timer { Name = "CompetitionRefresh", WaitTime = .5, Autostart = true };
        window.AddChild(refresh);
        refresh.Timeout += Refresh;
        _competitor.CompanyMarketChanged += Refresh;
        window.TreeExiting += () => _competitor.CompanyMarketChanged -= Refresh;
        var names = new[] { "workui.corp.actions", "workui.corp.history", "workui.corp.credit" };
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var tab = WorkspaceUi.ActionButton(Loc.Tr(names[index]), () => { currentTab = index; Render(); scroll.ScrollVertical = 0; });
            if (index == 2) tab.Disabled = !ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem);
            tabs.AddChild(tab);
        }

        tabs.AddChild(social);
        tabs.AddChild(WorkspaceUi.ActionButton(DirectoryLabel("world_dir.companies"), () => ShowWorldDirectoryDesk()));
        tabs.AddChild(WorkspaceUi.ActionButton(DirectoryLabel("world_dir.products"), () => ShowWorldDirectoryDesk(true)));

        void Render()
        {
            RegisterCompetitionGuide(content, currentTab);
            for (int i = 0; i < names.Length; i++) WorkspaceUi.ButtonStyle(tabs.GetChild<Button>(i), i == currentTab);
            refreshActions = null;
            WorkspaceUi.Clear(page);
            if (currentTab == 1)
            {
                WorkspaceUi.Heading(page, Loc.Tr("workui.corp.history"));
                var logs = CorpActions.ActionLogs.TakeLast(10).Reverse().ToArray();
                if (logs.Length == 0) WorkspaceUi.Card(page).AddChild(WorkspaceUi.Text(Loc.Tr("workui.corp.no_history")));
                foreach (var log in logs)
                {
                    var entry = WorkspaceUi.Card(page, rail: log.Success ? DeskTeal : WorkspaceUi.Warn);
                    entry.AddChild(WorkspaceUi.Text(Loc.TrF("workui.corp.log_date", CalendarYearAt(log.Month), log.Month % 12 + 1), 12, WorkspaceUi.Muted));
                    entry.AddChild(WorkspaceUi.Text(log.Description, 14));
                }
                return;
            }
            if (currentTab == 2)
            {
                RenderCompetitionCredit(page, Render);
                return;
            }

            var studios = CorpActions.Targets.ToArray();
            var leads = CorpActions.AvailableLeads().ToArray();
            System.Action updateCards = null;
            refreshActions = () => {
                if (!studios.SequenceEqual(CorpActions.Targets) || !leads.SequenceEqual(CorpActions.AvailableLeads())) Render();
                else updateCards?.Invoke();
            };
            WorkspaceUi.Heading(page, Loc.Tr("corp.select_target"), Loc.Tr("workui.corp.subtitle"));
            if (studios.Length == 0)
            {
                WorkspaceUi.Card(page).AddChild(WorkspaceUi.Text(Loc.Tr("corp.no_target").Trim()));
                return;
            }
            selectedTarget ??= studios[0];
            var target = studios.Contains(selectedTarget) ? selectedTarget : null;
            var lead = selectedLead = leads.Contains(selectedLead) ? selectedLead : leads.FirstOrDefault();
            var overview = WorkspaceUi.Card(page, WorkspaceUi.Soft);
            var picker = new OptionButton { Name = "CompetitionTarget", FitToLongestItem = false, ActionMode = BaseButton.ActionModeEnum.Release,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
            StyleBusinessPicker(picker);
            foreach (var studio in studios) picker.AddItem(studio.Name);
            picker.Selected = System.Array.IndexOf(studios, target);
            if (target == null) picker.Text = Loc.Tr("corp.select_target");
            overview.AddChild(picker);
            overview.AddChild(WorkspaceUi.Text(Loc.Tr("corp.staffing"), 13, WorkspaceUi.Muted));
            var leadPicker = new OptionButton { Name = "CompetitionLead", FitToLongestItem = false };
            StyleBusinessPicker(leadPicker);
            foreach (var employee in leads) leadPicker.AddItem(CorpActions.LeadName(employee));
            if (lead == null) { leadPicker.AddItem(Loc.Tr("corp.no_lead")); leadPicker.Disabled = true; }
            else leadPicker.Selected = System.Array.IndexOf(leads, lead);
            overview.AddChild(leadPicker);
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
                    string blocked = CorpActions.BlockReason(item.Type, target, lead);
                    if (blocked != null) ShowToast(Loc.Tr("corp.failed"), blocked, DeskGold);
                    else CorpActions.Execute(item.Type, target, lead);
                    Refresh();
                }, primary: true);
                action.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
                card.AddChild(action);
                cards.Add((item.Type, terms, reason, details, action));
            }
            void UpdateActions()
            {
                brief.Visible = target != null;
                if (target != null)
                    brief.Text = Loc.TrF("workui.corp.target_stats", target.Reputation, target.EmployeeCount, _res.Money);
                foreach (var (type, terms, reason, details, action) in cards)
                {
                    terms.Visible = target != null;
                    if (target == null)
                    {
                        action.Disabled = true;
                        reason.Hide();
                        details.Hide();
                        continue;
                    }
                    bool offer = CorpActions.UsesAcquisitionOffer(type, target);
                    terms.Text = offer ? "" : Loc.TrF("workui.corp.terms", CorpActions.GetCost(type), CorpActions.GetBaseSuccessRate(type, target) * 100);
                    action.Text = offer ? Loc.Tr("industry.rivals.expense.acquisition") : Loc.Tr("workui.corp.execute");
                    string blocked = CorpActions.BlockReason(type, target, lead);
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
            leadPicker.ItemSelected += index => { selectedLead = lead = leads[(int)index]; UpdateActions(); };
            updateCards = UpdateActions;
            UpdateActions();
        }
        Render();
    }

    private void RenderCompetitionCredit(VBoxContainer page, System.Action refresh)
    {
        if (_gameOver || !ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem)) return;
        WorkspaceUi.Heading(page, Loc.Tr("workui.corp.credit"));
        var card = WorkspaceUi.Card(page);
        string risk = HasIndustryCampaign ? CapitalBankStatus() : "";
        if (risk.Length > 0) card.AddChild(WorkspaceUi.Text(risk, 14));
        if (Loan.HasActiveLoan)
        {
            card.AddChild(WorkspaceUi.Text($"{Loc.Tr("loan.principal")}  ¥{Loan.Principal:N0}", 18));
            card.AddChild(WorkspaceUi.Text($"{Loc.Tr("loan.rate")}  {Loan.InterestRate * 100:F1}%    ·    {Loc.Tr("loan.months_left")}  {Loan.RemainingMonths}", 13, WorkspaceUi.Muted));
            card.AddChild(WorkspaceUi.Text($"{Loc.Tr("loan.monthly_pay")}  ¥{Loan.MonthlyPayment:N0}", 14));
            float quotedPayoff = Loan.GetEarlyPayoff();
            var payoff = WorkspaceUi.ActionButton(Loc.TrF("workui.corp.payoff", quotedPayoff), () =>
            {
                if (_gameOver || !ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem) ||
                    !Loan.HasActiveLoan || Loan.GetEarlyPayoff() != quotedPayoff)
                {
                    refresh();
                    return;
                }
                if (!PayOffStudioLoan(quotedPayoff))
                {
                    ShowToast(Loc.Tr("loan.payoff"), Loc.Tr("ui.insufficient_funds"), DeskGold);
                    return;
                }
                ShowToast(Loc.Tr("loan.paid"), Loc.Tr("loan.paid_msg"), DeskMint);
                refresh();
            });
            payoff.Name = "BankPayoff";
            payoff.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            card.AddChild(payoff);
            var quoteTimer = new Timer { WaitTime = .5, Autostart = true };
            quoteTimer.Timeout += () =>
            {
                if (Loan.GetEarlyPayoff() != quotedPayoff || HasIndustryCampaign && risk != CapitalBankStatus() || !ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem))
                    refresh();
            };
            card.AddChild(quoteTimer);
            return;
        }

        float CreditLimit()
        {
            var revenue = _devMgr.MonthlyProfitLog.TakeLast(12).Select(row => (float)row.revenue).DefaultIfEmpty(0).Average();
            return Loan.GetMaxLoanAmount(_res.Money, revenue, (int)(_devMgr.PublisherReputation * 100), _devMgr.IsListed);
        }
        float maxLoan = CreditLimit();
        card.AddChild(WorkspaceUi.Text(Loc.TrF("workui.corp.limit", maxLoan), 18));
        DrawCustomBankLoan(card, CreditLimit, refresh);
        var buttons = WorkspaceUi.Actions();
        var amounts = new[] { 50000, 100000, 200000, 500000, 1000000 }.Where(amount => amount <= maxLoan);
        if (HasIndustryCampaign && maxLoan is >= 1 and < 50000) amounts = new[] { (int)maxLoan };
        foreach (int amount in amounts)
        {
            if (UnderwriteIndustryLoan(amount, 12, level: false) is {} termsForAmount && amount > termsForAmount.Available) continue;
            float rate = Loan.CalcInterestRate(amount, maxLoan);
            string terms = $"{Loc.TrF("workui.corp.borrow", amount)} · {rate * 100:F2}%";
            var offer = WorkspaceUi.ActionButton(terms, () =>
            {
                if (!_gameOver && ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem) && FundStudioLoan(amount, CreditLimit(), rate))
                {
                    ShowToast(Loc.Tr("loan.taken"), Loc.TrF("loan.taken_msg", amount, Loan.InterestRate * 100), DeskMint);
                }
                refresh();
            });
            offer.Name = "BankBorrow" + amount;
            offer.TooltipText = $"{Loc.Tr("loan.rate")}  {rate * 100:F2}%\n{Loc.Tr("loan.monthly_pay")}  ¥{amount / 12f + amount * rate:N0} → ¥{amount / 12f * (1 + rate):N0}";
            buttons.AddChild(offer);
        }
        if (buttons.GetChildCount() > 0) card.AddChild(buttons);
        else
        {
            buttons.Free();
            card.AddChild(WorkspaceUi.Text(Loc.Tr("workui.corp.no_credit"), 13, WorkspaceUi.Muted));
        }
        var offerTimer = new Timer { WaitTime = .5, Autostart = true };
        offerTimer.Timeout += () =>
        {
            if (!WorkspaceUi.HasPendingButtonPress(page) &&
                (_gameOver || !ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem) || Loan.HasActiveLoan || CreditLimit() != maxLoan || HasIndustryCampaign && risk != CapitalBankStatus()))
                refresh();
        };
        card.AddChild(offerTimer);
    }
}
