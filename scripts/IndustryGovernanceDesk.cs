using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static void GovernanceButton(Container parent, string label, Action action, bool enabled = true)
    {
        var button = WorkspaceUi.ActionButton(label, action);
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        button.Disabled = !enabled;
        parent.AddChild(button);
    }

    private void OpenIndustryCommissioning()
    {
        if (!EraShowsApp("outgoing")) return;
        _openPopup?.Close();
        _openPopup = new DevMenu(this);
        _openPopup.RenderOutsource();
    }

    private void BuildIndustryGovernance(VBoxContainer body)
    {
        var content = WorkspaceUi.Stack();
        body.AddChild(content);
        var campaign = Industry;
        int quotedMonth = GameMonth;
        void Act(Func<bool> change)
        {
            if (quotedMonth != GameMonth || !ReferenceEquals(campaign, Industry) || _gameOver) return;
            if (!change()) ShowToast(GT("review"), GT("unavailable"), DeskGold);
            WorkspaceUi.Clear(content);
            Draw();
        }
        void Draw()
        {
            var overview = WorkspaceUi.Card(content, WorkspaceUi.Soft, DeskTeal);
            WorkspaceUi.Heading(overview, GT("charter." + Gov.Charter), GT(!IndustryGroupActive ? "cadence.garage" : GovernanceQuarterly ? "cadence.quarter" : "cadence.annual"));
            var rows = _devMgr.MonthlyProfitLog.Where(r => r.month <= GameMonth && r.month > GameMonth - 3).ToArray();
            overview.AddChild(WorkspaceUi.Text(GT("fiscal.quarter", rows.Sum(r => (double)r.revenue), rows.Sum(r => (double)r.expense), rows.Sum(r => (double)r.revenue - r.expense), _res.Money)));
            var links = WorkspaceUi.Actions(); overview.AddChild(links);
            GovernanceButton(links, BusinessText("事业部指挥台", "Division operations"), () => ShowEmpireDesk());
            GovernanceButton(links, GT("ledger"), ShowFinancePanel);
            GovernanceButton(links, GT("contracts"), ShowContractsPanel);
            if (IndustryGroupActive && EraShowsApp("outgoing")) GovernanceButton(links, GT("commission"), OpenIndustryCommissioning);
            if (!IndustryGroupActive)
            {
                if (CanChangeIndustryCharter(IndustryCharter.Group))
                {
                    overview.AddChild(WorkspaceUi.Text(GT("transition.offer")));
                    var choices = WorkspaceUi.Actions(); overview.AddChild(choices);
                    GovernanceButton(choices, GT("stay"), () => Act(() => ChangeIndustryCharter(IndustryCharter.Independent)), CanChangeIndustryCharter(IndustryCharter.Independent));
                    GovernanceButton(choices, GT("incorporate"), () => Act(() => ChangeIndustryCharter(IndustryCharter.Group)));
                }
            }
            else
            {
                if (CanChangeIndustryCharter(IndustryCharter.Divisions))
                    GovernanceButton(overview, GT("split"), () => Act(() => ChangeIndustryCharter(IndustryCharter.Divisions)));
                DrawIndustryBudget(content, Act);
                DrawIndustryPolicy(content, Act);
                DrawIndustryCapital(content, Act);
            }
            if (!IndustryGroupActive && IndustryBoard)
            {
                DrawIndustryPolicy(content, Act);
                DrawIndustryCapital(content, Act);
            }
            if (IndustryTalentMarketOpen) DrawGovernanceTalent(content, Act);
            DrawLeadershipTalent(content, Act);
        }
        Draw();
    }

    private void DrawIndustryBudget(VBoxContainer body, Action<Func<bool>> act)
    {
        var card = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(card, GT("budget"), GT("fiscal.year", Gov.FiscalYear, Gov.PriorSurplus, GovernancePlanOpen ? GovernancePlanCash : Gov.AnnualLimit, Gov.CashReserve));
        var recommendation = Gov.Recommend(GameMonth);
        card.AddChild(WorkspaceUi.Text(recommendation.Tilt >= 0 ? GT("cto.tilt", AreaTitle(recommendation.Tilt), recommendation.RecentShare) : GT("cto.balanced")));
        if (GovernancePlanOpen)
        {
            var grid = WorkspaceUi.Actions(); card.AddChild(grid);
            SpinBox[] fields = new SpinBox[6];
            for (int i = 0; i < fields.Length; i++)
            {
                var field = WorkspaceUi.Stack(2);
                field.CustomMinimumSize = new(138, 0);
                grid.AddChild(field);
                field.AddChild(WorkspaceUi.Text(AreaTitle(i)));
                fields[i] = new SpinBox { MinValue = 0, MaxValue = 85, Step = 1, Value = recommendation.Percent[i], Suffix = "%" };
                field.AddChild(fields[i]);
            }
            var preview = WorkspaceUi.Text(""); card.AddChild(preview);
            var buttons = WorkspaceUi.Actions(); card.AddChild(buttons);
            var approve = WorkspaceUi.ActionButton(GT("approve"), () => act(() => ApproveGovernanceBudget(fields.Select(x => (int)x.Value).ToArray())));
            buttons.AddChild(approve);
            GovernanceButton(buttons, GT("apply.cto"), () => act(() => ApproveGovernanceBudget(recommendation.Percent)));
            void Preview()
            {
                int total = fields.Sum(x => (int)x.Value);
                double cost = fields.Sum(x => Math.Floor(GovernancePlanCash * x.Value / 100));
                preview.Text = GT("budget.preview", cost, 100 - total, GovernancePlanCash - cost);
                approve.Disabled = total > 85;
            }
            foreach (var field in fields) field.ValueChanged += _ => Preview();
            Preview();
        }
        else card.AddChild(WorkspaceUi.Text(GT(Gov.ApprovedYear == IndustryYear ? "budget.approved" : "budget.closed")));
        var supplement = WorkspaceUi.Card(body);
        double available = Math.Floor(Math.Max(0, GovernanceCash - Gov.CashReserve));
        WorkspaceUi.Heading(supplement, GT("supplement"), GT("supplement.terms", available, IndustryGovernanceState.SupplementEfficiency(GameMonth)));
        var inputs = WorkspaceUi.Actions(); supplement.AddChild(inputs);
        var area = new OptionButton(); inputs.AddChild(area);
        for (int i = 0; i < 6; i++) area.AddItem(AreaTitle(i));
        var amount = new SpinBox { MinValue = 0, MaxValue = available, Value = Math.Min(10000, available), Step = 1, Prefix = "¥" };
        inputs.AddChild(amount);
        var quote = WorkspaceUi.Text(""); supplement.AddChild(quote);
        var fund = WorkspaceUi.ActionButton(GT("fund"), () => act(() => SupplementGovernanceBudget(area.Selected, amount.Value)));
        fund.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        inputs.AddChild(fund);
        void PreviewSupplement()
        {
            double paid = amount.Value;
            double efficiency = IndustryGovernanceState.SupplementEfficiency(GameMonth);
            fund.Disabled = !CanSupplementGovernanceBudget(area.Selected, paid);
            quote.Text = paid >= 1 && paid <= available && !_res.CanSpendExactMoney(paid)
                ? BusinessText("当前现金余额无法精确扣除该金额，请调整金额。", "This amount cannot be deducted exactly at the current balance. Adjust the amount.")
                : GT("supplement.preview", paid, paid * (1 - efficiency), paid * efficiency);
        }
        amount.ValueChanged += _ => PreviewSupplement();
        area.ItemSelected += _ => PreviewSupplement();
        PreviewSupplement();
        DrawCapitalTransfers(body, act);
        // Keep the receipt in yuan so pay, conversion loss and contribution always reconcile.
        var receipts = Gov.Receipts.Where(r => CalendarYearAt(r.Month) == IndustryYear).ToArray();
        if (receipts.Length == 0) return;
        var report = WorkspaceUi.Card(body); WorkspaceUi.Heading(report, GT("receipts"));
        foreach (var group in receipts.GroupBy(r => r.Area))
        {
            double cash = group.Sum(r => r.Paid), benefit = group.Sum(r => r.Effective);
            report.AddChild(WorkspaceUi.Text(GT("receipt", GT("area." + group.Key), cash, cash - benefit, benefit)));
        }
    }

    private void DrawIndustryPolicy(VBoxContainer body, Action<Func<bool>> act)
    {
        var card = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(card, GT("policies"), GT("payroll", _empMgr.Employees.Sum(IndustryPayrollCost), Gov.EmployerStanding));
        if (IndustryPayRaiseLocked) card.AddChild(WorkspaceUi.Text(GT("freeze")));
        DrawLeadershipPolicy(card, act);
        var divisions = WorkspaceUi.Actions(); card.AddChild(divisions);
        foreach (var kind in EmpireDesktopDivisions())
            GovernanceButton(divisions, EmpireName(kind), () => ShowEmpireDivision(kind));
        card.AddChild(WorkspaceUi.Text(GT("lab.requirements", IndustryBreakthroughFactor)));
        if (Gov.Flight is { } risk && _empMgr.Employees.Find(e => e.Id == risk.EmployeeId) is { } person)
        {
            int remaining = Math.Max(0, risk.DueMonth - GameMonth);
            card.AddChild(WorkspaceUi.Text(remaining > 3 ? GT("retention.signal", person.DisplayName, (remaining + 2) / 3) : GT("retention.named", risk.Rival, person.DisplayName, remaining)));
            GovernanceButton(card, GT("retain", risk.Offer), () => act(RetainIndustryEmployee), !IndustryPayRaiseLocked && person.PendingRaise == null && !person.ConsideringOffer);
        }
        if (!GovernanceDelegationOpen) return;
        WorkspaceUi.Heading(card, GT("delegate"), GT("delegate.terms"));
        var work = WorkspaceUi.Actions(); card.AddChild(work);
        foreach (string type in new[] { "", "sequel", "dlc", "port" }) GovernanceButton(work, GT("delegate." + (type == "" ? "none" : type)),
            () => act(() => SetGovernanceDelegation(type)), CanSetGovernanceDelegation(type));
    }

    private void DrawIndustryCapital(VBoxContainer body, Action<Func<bool>> act)
    {
        var card = WorkspaceUi.Card(body); WorkspaceUi.Heading(card, GT("capital"));
        var row = WorkspaceUi.Actions(); card.AddChild(row);
        GovernanceButton(row, GT("bank"), OpenStudioCredit, ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem));
        GovernanceButton(row, GT("listing"), ShowIssuerDesk);
        U08Finance(card);
        if (!IndustryBoard) return;
        card.AddChild(WorkspaceUi.Text(GT("floor")));
        if (Gov.Mandate.Length > 0) card.AddChild(WorkspaceUi.Text(GT("board.request", GT("mandate." + Gov.Mandate), CalendarYearAt(Gov.MandateDue), Gov.MandateDue % 12 + 1)));
        if (Gov.MandateResult != 0) card.AddChild(WorkspaceUi.Text(GT(Gov.MandateResult > 0 ? "mandate.met" : "mandate.missed")));
        if (Gov.EnforcedUntil > GameMonth) card.AddChild(WorkspaceUi.Text(GT("board.freeze", Gov.EnforcedUntil - GameMonth)));
        if (Gov.Mandate == "sequel") GovernanceButton(card, GT("board") + " · " + Loc.Tr("development.project.new_sequel"), () => OpenSequelWizard());
        if (Gov.Mandate == "monetize") GovernanceButton(card, GT("board") + " · " + Loc.Tr("development.project.new_followup"), () => { _openPopup?.Close(); _openPopup = new DevMenu(this); _openPopup.RenderPostRelease(); });
    }

    private void DrawGovernanceTalent(VBoxContainer body, Action<Func<bool>> act)
    {
        var card = WorkspaceUi.Card(body); WorkspaceUi.Heading(card, GT("talent"), GT("talent.terms", IndustryRivalChiefs, MarketRivals.Scientists.Count, MarketRivals.PriorityHires));
        DrawPoachingReceipts(card);
        if (!IndustryCanRecruitChief) card.AddChild(WorkspaceUi.Text(GT("blacklist", Math.Max(0, Gov.HiringEmbargoUntil - GameMonth))));
        foreach (var person in MarketRivals.Scientists)
        {
            bool ours = person.Employer == RivalPlayer;
            string status = person.VacancyUntil > 0 ? GT("talent.vacancy") : person.Mentor ? GT("talent.mentor") : ours ? GT("talent.ours") : person.Employer.Length > 0 ? person.Employer : GT("talent.free");
            card.AddChild(WorkspaceUi.Text(GT("talent.person", person.Name, 1 + person.Generation, status)));
            if (AvailableScientist(person)) GovernanceButton(card, GT("talent.hire", person.Name, ScientistOffer(person)),
                () => act(() => TryHireRivalScientist(person)), CanHireRivalScientist(person));
        }
        GovernanceButton(card, GT("university"), () => act(TrySponsorIndustryTalentResearch), CanSponsorIndustryTalentResearch);
        foreach (var f in MarketRivals.Firms.Where(f => f.InsiderUntil >= RivalQuarter))
            card.AddChild(WorkspaceUi.Text(GT("insight", f.Name, RivalText("move." + (f.Move.Length == 0 ? "defer" : f.Move)), f.Performance, f.Sdk, RivalDate(f.InsiderUntil))));
    }
}
