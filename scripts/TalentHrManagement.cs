using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private int TalentHeadcount => _empMgr.Employees.Count + (HasIndustryCampaign ? Empire.Divisions.Sum(d => d.Staff) : 0);

    internal float TalentTeamEfficiency(Team team)
    {
        int reports = team.Members.Count(e => !IsActiveTalentSupervisor(e));
        int span = team.Members.Where(e => e.Hr.IsSupervisor && IsActiveTalentSupervisor(e) && GameDevManager.WorkingThisMonth(e))
            .Sum(e => TalentHrRules.Span(F19ManagementAbility(e)));
        var founder = F19FounderLeader(team);
        double friction = TalentHeadcount >= 40 ? TalentHrRules.ExcessSpanFriction(reports, Math.Max(8, span) + F19FounderSpan(founder)) +
            (TalentHr.LeanManagement ? .10 : 0) : 0;
        return (float)(F19FounderEfficiency(founder) * (1 - Math.Min(.65, friction)) * TalentHrRules.Coordination(reports) * TalentHrRules.ScaleEfficiency(TalentHeadcount));
    }

    internal bool IsActiveTalentSupervisor(Employee employee)
    {
        if (employee.IsFounder || !employee.Hr.IsSupervisor || TalentHeadcount < 40) return false;
        if (!TalentHr.LeanManagement || TalentHr.F19PositionsClosed) return true;
        var supervisors = F19LeanPositions();
        int retained = supervisors.Length - (int)Math.Round(supervisors.Length * F19Payroll.Rules.LeanShare, MidpointRounding.AwayFromZero);
        return supervisors.Take(retained).Contains(employee);
    }

    internal static bool IsTalentTechnicalLeader(Employee e) => e.Talent.Grade >= 4 && IsTalentStar(e) && !e.Hr.IsSupervisor;

    // Reuse the numeric §4.3 defect multiplier of the best qualifying leader.
    internal static double TalentLeaderDefects(IEnumerable<Employee> staff, Predicate<Employee> qualifies) =>
        staff.Where(e => IsTalentTechnicalLeader(e) && qualifies(e)).Select(e => e.Talent.DefectMultiplier)
            .DefaultIfEmpty(1).Min();

    internal IEnumerable<IndustryMilestone> TalentCareerCredits() => Industry.Milestones
        .Where(entry => entry.Key is "talent_hr.technology_credit" or "talent_hr.release_credit" && entry.Names.Length == 2);

    internal IEnumerable<IndustryMilestone> TalentTechnologyCredits(string technology) => Industry.Milestones
        .Where(entry => entry.Key == "talent_hr.technology_credit" && entry.Names.Length == 2 && entry.Names[0] == technology);

    internal void RecordTalentTechnologyCredit(string technology, Employee leader)
    {
        if (leader == null || !IsTalentTechnicalLeader(leader) || !KnowsPoachingTechnology(leader, PlayerTechCompany, technology)) return;
        RecordIndustryMilestone($"talent-tech:{technology}:{leader.Id}", "talent_hr.technology_credit", technology, leader.DisplayName);
    }

    private void OpenTalentHrDesk()
    {
        var panel = MakeWorkspaceWindow(Loc.Tr("talent_hr.title"), new(650, 540), new(400, 350), "talent-hr");
        var body = WorkspaceUi.Stack(8);
        AddScroll(panel).AddChild(body);
        var pay = new SpinBox { MinValue = 0, MaxValue = 1000, Value = TalentHr.MarketWagePercent, Suffix = "%" };
        body.AddChild(WorkspaceUi.Text(Loc.Tr("talent_hr.follow_wage")));
        body.AddChild(pay);
        pay.ValueChanged += value => TalentHr.MarketWagePercent = (int)value;
        U07LeanDesk(body, panel);
        U07EquityRegister(body);

        var employees = _empMgr.Employees.Where(e => !e.IsFounder).OrderBy(e => e.Id).ToArray();
        if (employees.Length == 0) return;
        var picker = new OptionButton();
        foreach (var employee in employees) picker.AddItem(employee.DisplayName);
        body.AddChild(picker);
        picker.Select(0);
        var status = WorkspaceUi.Text("", 14);
        body.AddChild(status);
        var grantPercent = new SpinBox { MinValue = 1, MaxValue = 10, Step = .1, Value = 1, Suffix = "%" };
        body.AddChild(grantPercent);
        Employee Selected() => employees[picker.Selected];
        var equity = BusinessButton(body, Loc.Tr("talent_hr.grant_equity"), null);
        var nonCompete = BusinessButton(body, Loc.Tr("talent_hr.non_compete"), null);
        var supervisor = new CheckBox { Text = Loc.Tr("talent_hr.supervisor") };
        body.AddChild(supervisor);
        equity.Pressed += () =>
        {
            if (!GrantTalentEquity(Selected(), grantPercent.Value))
            {
                status.Text = Loc.Tr("talent_hr.equity_unavailable");
                return;
            }
            Refresh();
        };
        nonCompete.Pressed += () => { SignTalentNonCompete(Selected()); Refresh(); };
        supervisor.Toggled += enabled =>
        {
            if (enabled && (TalentHeadcount < 40 || Selected().Talent.Grade is < 3 or > 5 || _teamMgr.TeamOf(Selected()) == null))
            {
                Refresh();
                return;
            }
            Selected().Hr.IsSupervisor = enabled;
            Refresh();
        };
        picker.ItemSelected += _ => Refresh();
        Refresh();

        void Refresh()
        {
            var person = Selected();
            var hr = person.Hr;
            status.Text = Loc.TrF("talent_hr.intent", person.DepartureIntent, hr.PayPressure, hr.FatiguePressure, hr.CareerPressure, hr.WorkplacePressure);
            status.Text += $"\n{Loc.Tr("pay_request.current")} ¥{person.Salary:N0} · {StorehrText.OvertimePay} ¥{F19EmployeeOvertime(person):N0} · {Loc.Tr("fix.f19.social_insurance")} ¥{F19EmployeeSocialInsurance(person):N0}";
            if (hr.IsSupervisor) status.Text += $"\n{Loc.Tr("encyclopedia.level")} · {F19ManagementAbility(person)}";
            if (hr.IsSupervisor) status.Text += "\n" + Loc.TrF("talent_hr.span", TalentHrRules.Span(F19ManagementAbility(person)));
            if (PlayerTalentCovenant(person) is {} term && (term.Until < 0 || term.Until > GameMonth))
                status.Text += "\n" + Loc.TrF(term.Until < 0 ? "fix.f20.noncompete.signed" : "talent_hr.contract_status", term.Until < 0 ? CovenantPolicy(term.Region).Months : term.Until - GameMonth,
                    TalentCompetitionPenalty(person));
            var awards = TalentHr.EquityAwards.Where(a => a.Person == person.Id).ToArray();
            if (awards.Length != 0)
                status.Text += "\n" + string.Format(PublicFundingText("已归属 {0:N0} 股 · 表决权 {1:P2} · 累计分红 ¥{2:N2}",
                    "{0:N0} vested shares · {1:P2} of votes · ¥{2:N2} in dividends",
                    "{0:N0} سهمًا مستحقًا · {1:P2} من الأصوات · أرباح موزعة بقيمة ¥{2:N2}"),
                    EmployeeVotingShares(person.Id), EmployeeVotingShares(person.Id) / (decimal)Math.Max(1, IssuerShares), awards.Sum(a => a.Dividends));
            bool active = _empMgr.Employees.Contains(person);
            equity.Disabled = !active;
            var covenant = PreviewTalentNonCompete(person);
            nonCompete.Disabled = !active || !covenant.Available;
            status.Text += $"\n{Loc.Tr("talent_hr.non_compete")} · {(covenant.Region == null ? "—" : CampusRegionName(covenant.Region))} · {StorehrText.CovenantDuration(covenant.Months)}\n{Loc.Tr("staff.severance")} ¥{covenant.DepartureCompensation:N0} · {U07Text("release")} ¥{covenant.ReleaseFee:N0} {covenant.Reason}";
            supervisor.Disabled = !active || !hr.IsSupervisor && (TalentHeadcount < 40 || person.Talent.Grade is < 3 or > 5 || _teamMgr.TeamOf(person) == null);
            supervisor.SetPressedNoSignal(hr.IsSupervisor);
        }
    }
}
