using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

public partial class Employee
{
    internal int PersonalLeaveDays { get; set; }
    internal int PersonalLeaveWorkdays { get; set; }
    internal int NoOvertimeThroughDay { get; set; }
    internal int LastTeamBuildingMonth { get; set; } = -1;
    internal int TrainingServiceUntilMonth { get; set; } = -1;
    internal int TrainingRepaymentAmount { get; set; }
    internal SkillType? SelectedTrainingSkill { get; set; }
    internal bool TrainingWithService { get; set; }
    internal string RecruitmentOrigin { get; set; }
    internal int SignedForStartMonth { get; set; } = -1;
    internal int TrainingCompensation(int month) => month < TrainingServiceUntilMonth ? TrainingRepaymentAmount : 0;
}

public partial class GameManager
{
    private enum StaffPayAction { Raise, Bonus, Cut }
    private int _autoVacationThreshold = 85;

    private static string PayActionKey(StaffPayAction action) => action switch
    {
        StaffPayAction.Raise => "staff.raise",
        StaffPayAction.Bonus => "staff.bonus",
        _ => "staff.pay_cut"
    };

    private bool CanChangeStaffPay(Employee staff) => !staff.IsFounder && _empMgr.Employees.Contains(staff) &&
        staff.PendingRaise == null && GameMonth >= staff.NextPayReviewMonth;

    private void ShowStaffPay(IReadOnlyList<Employee> selection, StaffPayAction action, bool allowGroup = false)
    {
        var initial = selection.Where(staff => !staff.IsFounder).Distinct().ToArray();
        if (initial.Length == 0) return;
        var title = Loc.Tr(PayActionKey(action));
        var panel = MakeWorkspaceWindow(title, new(500, 410), new(335, 250), PayActionKey(action));
        var body = WorkspaceUi.Stack(7);
        AddScroll(panel).AddChild(body);
        int selected = 0;
        LineEdit input = null;
        Label details = null;
        Button apply = null;
        var groups = new List<Employee[]> { initial };
        if (allowGroup)
        {
            var scope = new OptionButton();
            body.AddChild(scope);
            scope.AddItem(initial.Length == 1 ? initial[0].DisplayName : $"{initial.Length}");
            foreach (var team in initial.Select(_teamMgr.TeamOf).OfType<Team>().Distinct())
            {
                groups.Add(team.Members.Where(staff => !staff.IsFounder).ToArray());
                scope.AddItem(team.Name);
            }
            foreach (var role in initial.Select(staff => staff.Profession).Distinct())
            {
                groups.Add(_empMgr.Employees.Where(staff => !staff.IsFounder && staff.Profession == role).ToArray());
                scope.AddItem(role.Name());
            }
            scope.ItemSelected += index => { selected = (int)index; Preview(); };
        }
        body.AddChild(WorkspaceUi.Text(Loc.Tr(action == StaffPayAction.Bonus ? "staff.bonus" : "pay_request.target")));
        input = new LineEdit { VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Number };
        if (action != StaffPayAction.Bonus)
            input.Text = ((int)Math.Ceiling(initial[0].Salary * (action == StaffPayAction.Raise ? 1.10 : .90))).ToString(CultureInfo.InvariantCulture);
        StyleBusinessInput(input);
        body.AddChild(input);
        details = WorkspaceUi.Text("");
        body.AddChild(details);
        apply = BusinessButton(body, Loc.Tr("pay_request.submit"), () =>
        {
            if (!Plan(out var staff, out int amount)) return;
            if (action == StaffPayAction.Bonus)
            {
                if (!_res.SpendMoney((float)((long)amount * staff.Length), "staff.bonus")) return;
                foreach (var employee in staff) ApplyStaffBonus(employee, amount);
            }
            else foreach (var employee in staff)
            {
                if (action == StaffPayAction.Raise) ApplyStaffRaise(employee, amount);
                else ApplyStaffCut(employee, amount);
            }
            RefreshRosterWindows();
            panel.QueueFree();
        });
        input.TextChanged += _ => Preview();
        Preview();

        bool Plan(out Employee[] staff, out int amount)
        {
            staff = groups[selected].Where(_empMgr.Employees.Contains).ToArray();
            if (!TryStaffAmount(input.Text, out amount) || staff.Length == 0) return false;
            int pay = amount;
            return action switch
            {
                StaffPayAction.Bonus => (long)pay * staff.Length <= _res.Money,
                StaffPayAction.Raise => !IndustryPayRaiseLocked && staff.All(e => CanChangeStaffPay(e) && pay >= e.Salary),
                _ => StaffCanOfferCut() && staff.All(e => CanChangeStaffPay(e) && pay < e.Salary)
            };
        }

        void Preview()
        {
            bool valid = Plan(out var staff, out int amount);
            apply.Disabled = !valid;
            long subtotal = action == StaffPayAction.Bonus ? (long)staff.Length * amount : (long)staff.Sum(e => amount - (double)e.Salary);
            var label = Loc.Tr(action == StaffPayAction.Bonus ? "staff.bonus" : "pay_request.increase");
            details.Text = $"{staff.Length} · {label} ¥{subtotal:N0}";
            if (valid && action == StaffPayAction.Cut)
            {
                var leaving = staff.Where(e => !StaffAcceptsCut(e, amount)).Select(e => e.DisplayName).ToArray();
                if (leaving.Length > 0) details.Text += "\n" + Loc.Tr("staff.departure_risk") + " · " + string.Join(Loc.Tr("career.name_separator"), leaving);
            }
        }
    }

    internal void ApplyStaffRaise(Employee staff, float amount)
    {
        if (amount <= staff.Salary) return;
        float fraction = (amount - staff.Salary) / Math.Max(1, staff.Salary);
        var rules = StaffPolicy.Current;
        staff.Salary = amount;
        staff.Satisfaction = Math.Min(100, staff.Satisfaction + Math.Min(rules.MaximumRaiseSatisfaction, fraction * rules.RaiseSatisfactionPerFraction));
        staff.ChangeDisposition(true, fraction * rules.RaiseLoyaltyPerFraction, "staff.raise");
        staff.LastVoluntaryRaiseMonth = staff.LastPayProposalMonth = GameMonth;
        staff.Hr.ReviewSince = -1;
        if (staff.PendingRaise is { } quote && !quote.Reasons.HasFlag(PayReason.Training)) staff.PendingRaise = null;
        ResolveInboxItem(InboxEventKind.TalentDepartureIntent, staff.Id.ToString());
        ResolveInboxItem(InboxEventKind.TalentPoaching, staff.Id.ToString());
        staff.ConsideringOffer = false;
        staff.OfferCountdown = 0;
        staff.OfferAmount = 0;
        staff.TargetCompanyName = null;
        if (HasIndustryCampaign) CancelProtectedPoaching(staff);
    }

    private void CancelProtectedPoaching(Employee staff)
    {
        if (Industry.PoachingOrder?.EmployeeId == staff.Id) Industry.PoachingOrder = null;
        if (Gov.Flight?.EmployeeId == staff.Id) Gov.Flight = null;
    }

    internal static void ApplyStaffBonus(Employee staff, float amount)
    {
        if (amount <= 0) return;
        float salary = Math.Max(1, staff.Salary);
        staff.Satisfaction = Math.Min(100, staff.Satisfaction + StaffPolicy.Current.MaximumBonusSatisfaction * (amount / (amount + salary)));
    }

    private bool StaffAcceptsCut(Employee staff, float wage)
    {
        float allowedCut = StaffPolicy.Current.BaseAcceptedCut * (staff.Loyalty + 100) / 150;
        return wage >= staff.Salary * (1 - allowedCut) && wage >= Math.Min(staff.Salary * .90f, StaffMarketPay(staff) * .90f);
    }

    private void ApplyStaffCut(Employee staff, float wage)
    {
        staff.LastPayProposalMonth = GameMonth;
        if (!StaffAcceptsCut(staff, wage))
        {
            _empMgr.FireEmployee(staff);
            return;
        }
        staff.Salary = wage;
        staff.ChangeDepartureIntent(20); // numeric §4.5
    }

    private void AddStaffPayMenu(PopupMenu menu, bool individual)
    {
        menu.AddItem(Loc.Tr("staff.raise"), 810);
        menu.AddItem(Loc.Tr("staff.bonus"), 811);
        if (!individual) return;
        menu.AddItem(Loc.Tr("staff.pay_cut"), 812);
        menu.SetItemDisabled(menu.ItemCount - 1, !StaffCanOfferCut());
        menu.AddItem(Loc.Tr("interface.team.vacation_take"), 813);
    }

    private bool HandleStaffPayMenu(long id, Employee[] staff, bool individual)
    {
        if (id is >= 810 and <= 812)
        {
            ShowStaffPay(staff, (StaffPayAction)(id - 810), individual);
            return true;
        }
        if (id != 813 || staff.Length != 1) return false;
        ShowPersonalLeave(staff[0]);
        return true;
    }

    internal bool SchedulePersonalLeave(Employee employee, int days)
    {
        if (days < 1 || !_empMgr.Employees.Contains(employee) || employee.TrainingLeaveMonths > 0) return false;
        employee.PersonalLeaveDays = days;
        return true;
    }

    private void ShowPersonalLeave(Employee employee)
    {
        var panel = MakeWorkspaceWindow(Loc.Tr("interface.team.vacation_take"), new(430, 260), new(320, 200));
        var body = WorkspaceUi.Stack(7);
        AddScroll(panel).AddChild(body);
        body.AddChild(WorkspaceUi.Text(employee.DisplayName));
        var days = new SpinBox { MinValue = 1, MaxValue = 365, Value = employee.PersonalLeaveDays > 0 ? employee.PersonalLeaveDays : 5 };
        body.AddChild(days);
        BusinessButton(body, Loc.Tr("interface.team.vacation_take"), () =>
        {
            if (SchedulePersonalLeave(employee, (int)days.Value)) panel.QueueFree();
        });
    }

    internal long StaffDismissalCost(Employee employee, EmpireTerms terms)
    {
        long basic = EmpireStaffBeforeDismissal(employee) is { } before
            ? EmployeeStaffingCosts.Severance(1, terms, EmpireLegalRules.For(IndustryYear, Empire.Find(before.Kind)?.Hub ?? HomeRegion, before.Company))
            : EmployeeStaffingCosts.Severance(1, terms);
        return (long)Math.Ceiling(basic * (1 + .5 * employee.Talent.Grade)); // numeric §4.5
    }

    internal void ApplyColleagueLayoff(Employee leaving, IEnumerable<Employee> colleagues)
    {
        var rules = StaffPolicy.Current;
        float years = leaving.MonthsEmployed / 12f;
        foreach (var colleague in colleagues.Where(_empMgr.Employees.Contains))
        {
            colleague.Satisfaction = Math.Max(0, colleague.Satisfaction - Math.Min(rules.MaximumLayoffSatisfaction, years * rules.LayoffSatisfactionPerYear));
            colleague.ChangeDisposition(true, -years * rules.LayoffLoyaltyPerYear, "menu.fire");
        }
    }

    private void ShowStaffDismissal(IEnumerable<Employee> selection)
    {
        var staff = selection.Where(_empMgr.Employees.Contains).Distinct().ToArray();
        if (staff.Length == 0) return;
        var panel = MakeWorkspaceWindow(Loc.Tr("menu.fire"), new(500, 340), new(320, 220));
        var content = WorkspaceUi.Stack(7);
        AddScroll(panel).AddChild(content);
        content.AddChild(WorkspaceUi.Text(string.Join(Loc.Tr("career.name_separator"), staff.Select(e => e.DisplayName))));
        var terms = new OptionButton();
        foreach (var option in Enum.GetValues<EmpireTerms>()) terms.AddItem(Loc.Tr("staff.severance." + option), (int)option);
        terms.Select((int)EmployeeStaffingCosts.OrdinarySeveranceTerms);
        content.AddChild(terms);
        var cost = WorkspaceUi.Text("");
        content.AddChild(cost);
        Button apply = null;
        apply = BusinessButton(content, Loc.Tr("menu.fire"), () =>
        {
            var selected = (EmpireTerms)terms.GetSelectedId();
            if (staff.Where(_empMgr.Employees.Contains).Sum(e => StaffDismissalCost(e, selected)) > _res.Money) { Preview(); return; }
            foreach (var employee in staff) _empMgr.DismissEmployee(employee, selected);
            RefreshRosterWindows();
            panel.QueueFree();
        });
        terms.ItemSelected += _ => Preview();
        Preview();
        void Preview()
        {
            long total = staff.Where(_empMgr.Employees.Contains).Sum(e => StaffDismissalCost(e, (EmpireTerms)terms.GetSelectedId()));
            cost.Text = Loc.Tr("staff.severance") + $" · ¥{total:N0}";
            apply.Disabled = total > _res.Money;
        }
    }
}
