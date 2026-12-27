using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class F19CrunchLedger
{
    public int Month { get; set; } = -1;
    public int ThroughDay { get; set; }
    public Dictionary<int, F19CrunchPay> People { get; set; } = new();
    public Dictionary<string, F19CrunchWork> Projects { get; set; } = new();

    internal bool Valid(int month) => Month >= -1 && Month <= month && ThroughDay >= 0 && People != null && Projects != null &&
        People.All(p => p.Key > 0 && p.Value != null && p.Value.Amount >= 0 && p.Value.Days > 0 && float.IsFinite(p.Value.LastBaseWage) && p.Value.LastBaseWage >= 0) &&
        Projects.Values.All(p => p != null && p.Workdays >= p.CrunchDays && p.CrunchDays >= 0 && p.Pay >= 0);
}

internal sealed class F19CrunchPay
{
    public decimal Amount { get; set; }
    public int Days { get; set; }
    public float LastBaseWage { get; set; }
    public string Region { get; set; }
}

internal sealed class F19CrunchWork
{
    public int Workdays { get; set; }
    public int CrunchDays { get; set; }
    public decimal Pay { get; set; }
}

public partial class GameManager
{
    private F19CrunchLedger F19CurrentCrunch => _account.F19Crunch.Month == (ClosingPostingMonth ?? GameMonth)
        ? _account.F19Crunch : null;

    internal float F19EarnedOvertime => (float)(F19CurrentCrunch?.People.Values.Sum(p => p.Amount) ?? 0);
    internal float F19EmployeeOvertime(Employee employee) => (float)(F19CurrentCrunch?.People.GetValueOrDefault(employee.Id)?.Amount ?? 0);
    internal float F19ProjectOvertime(GameProject project) => (float)(F19CurrentCrunch?.Projects.GetValueOrDefault(project.DesktopId)?.Pay ?? 0);

    private void F19AttributeCrunchPayroll()
    {
        foreach (var project in _devMgr.Projects)
            project.DevelopmentCost += (long)Math.Round(F19ProjectOvertime(project));
    }
    internal double F19ProjectCrunchShare(GameProject project)
    {
        var row = F19CurrentCrunch?.Projects.GetValueOrDefault(project.DesktopId);
        return row is { Workdays: > 0 } ? row.CrunchDays / (double)row.Workdays : 0;
    }

    internal float F19CrunchSpeed(GameProject project) => 1 + .8f * (float)F19ProjectCrunchShare(project);
    internal bool F19WorkedCrunch => F19CurrentCrunch?.Projects.Values.Any(p => p.CrunchDays > 0) == true;
    internal float F19EmployeeCrunchShare(Employee employee) =>
        (F19CurrentCrunch?.People.GetValueOrDefault(employee.Id)?.Days ?? 0) / (float)WorkMonthDays;

    private void F19RecordCrunchDay(int day)
    {
        int month = _calendar.MonthOf(day);
        var ledger = _account.F19Crunch;
        if (ledger.Month != month) _account.F19Crunch = ledger = new() { Month = month };
        if (ledger.ThroughDay >= day) return;
        ledger.ThroughDay = day;
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem) || IndustryWorkHeldAt(month) ||
            _debtMgr?.CrashRecoveryMonths > 0) return;
        var rules = StaffPolicy.Current;
        var counted = new HashSet<int>();
        foreach (var team in _teamMgr.Teams)
        {
            var project = team.CurrentProject;
            if (team.Task != TeamTask.DevelopGame || project is not { Phase: DevPhase.Developing, IsReleased: false } ||
                project.ConceptApprovedDay >= day || IndustryTeamOnAuditContract(team) ||
                project.StagePlan is { } plan && plan.WorkDone < GameDevManager.PlanningWork(project)) continue;
            foreach (var employee in team.Members.Where(e => AtWork(e) && !IsActiveTalentSupervisor(e)))
            {
                if (!counted.Add(employee.Id)) continue;
                if (!ledger.Projects.TryGetValue(project.DesktopId, out var work))
                    ledger.Projects[project.DesktopId] = work = new();
                work.Workdays++;
                if (!StaffOnCrunch(employee) || StaffWorkHoursShare(employee.NoOvertimeThroughDay, day, 1, crunch: true) < 1) continue;
                work.CrunchDays++;
                float wage = employee.IsFounder ? 0 : IndustryPayrollCost(employee);
                decimal pay = (decimal)F19Payroll.OvertimePay(wage, rules.RegularWorkHoursPerDay,
                    rules.RegularWorkHoursPerDay * (double)rules.CrunchWorkHoursMultiplier, 1d / _calendar.MonthLength(month));
                if (!ledger.People.TryGetValue(employee.Id, out var person)) ledger.People[employee.Id] = person = new();
                person.Days++;
                person.Amount += pay;
                person.LastBaseWage = wage;
                person.Region = HasIndustryCampaign ? PlayerFundingWorkRegion(employee.Id) : null;
                work.Pay += pay;
            }
        }
    }

    internal float F19DepartedOvertimeInsurance()
    {
        var ledger = F19CurrentCrunch;
        if (ledger == null) return 0;
        var active = _empMgr.Employees.Select(e => e.Id).ToHashSet();
        return (float)ledger.People.Where(p => !active.Contains(p.Key) && p.Value.Amount > 0).Sum(p =>
            F19SocialInsurance(p.Value.LastBaseWage + (double)p.Value.Amount, p.Value.Region, ledger.Month) -
            F19SocialInsurance(p.Value.LastBaseWage, p.Value.Region, ledger.Month));
    }
}
