using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record F19ManagementQuote(int[] Supervisors, long Severance, double MonthlyPayrollSavings,
    int ReleasedSeats, int ReassignedStaff, double AdditionalFriction, string Reason)
{
    internal bool Available => Reason == null;
}

public partial class GameManager
{
    private Employee[] F19LeanPositions() => _empMgr.Employees.Where(e => !e.IsFounder && e.Hr.IsSupervisor)
        .OrderByDescending(e => F19ManagementAbility(e)).ThenBy(e => e.Id).ToArray();

    internal F19ManagementQuote PreviewLeanManagement(bool enabled, bool closePositions)
    {
        var eligible = F19LeanPositions();
        int count = (int)Math.Round(eligible.Length * F19Payroll.Rules.LeanShare, MidpointRounding.AwayFromZero);
        var removed = enabled && !TalentHr.F19PositionsClosed ? eligible.TakeLast(count).ToArray() : [];
        long severance = closePositions ? removed.Sum(e => StaffDismissalCost(e, EmployeeStaffingCosts.OrdinarySeveranceTerms)) : 0;
        string reason = _gameOver || _closingMonth || ModDecisionReadOnly || (enabled && TalentHeadcount < 40) ||
            (enabled && closePositions && removed.Length == 0) ? Loc.Tr("fix.f19.management_unavailable") :
            severance > _res.Money ? Loc.Tr("ui.insufficient_funds") : null;
        return new(removed.Select(e => e.Id).ToArray(), severance,
            closePositions ? removed.Sum(e => IndustryPayrollCost(e) + F19EmployeeSocialInsurance(e)) : 0,
            closePositions ? removed.Length : 0, closePositions ? 0 : removed.Length, enabled ? .10 : 0, reason);
    }

    internal bool TryLeanManagement(bool enabled, bool closePositions)
    {
        var quote = PreviewLeanManagement(enabled, closePositions);
        if (!quote.Available) return false;
        if (enabled && closePositions)
        {
            var removed = _empMgr.Employees.Where(e => quote.Supervisors.Contains(e.Id)).ToArray();
            if (!_empMgr.F19CloseManagementPositions(removed, quote.Severance)) return false;
            TalentHr.F19PositionsClosed = true;
        }
        if (!enabled) TalentHr.F19PositionsClosed = false;
        TalentHr.LeanManagement = enabled;
        return true;
    }

    internal static int F19ManagementAbility(Employee employee) => employee.Hr.F19ManagementAssessed
        ? employee.Hr.ManagementAbility : Math.Clamp(12 + (int)((uint)employee.Id % 9) + 3 * employee.Talent.Grade +
            Math.Min(15, employee.ProjectsCompleted), 0, 100);

    internal static void SeedFounderManagement(Employee founder, int openingManagement, bool preserveGrowth)
    {
        int baseline = Math.Clamp(openingManagement, 1, 10) * 10;
        founder.Hr.ManagementAbility = preserveGrowth && founder.Hr.F19ManagementAssessed
            ? Math.Max(baseline, Math.Clamp(founder.Hr.ManagementAbility, 0, 100)) : baseline;
        founder.Hr.F19ManagementAssessed = true;
    }

    private Employee F19FounderLeader(Team team) => team?.Members.FirstOrDefault(e => e.IsFounder &&
        (team.Captain == null || team.Captain == e) && e.SickDays <= 0 &&
        team.ProductionAttendance(e, WorkMonthDays) > 0);

    private static int F19FounderSpan(Employee founder) => founder == null ? 0 :
        TalentHrRules.Span(F19ManagementAbility(founder)) - TalentHrRules.Span(0);

    private static double F19FounderEfficiency(Employee founder) => founder == null ? 1 : 1 + .001 * F19ManagementAbility(founder);

    internal void F19PracticeManagement(Employee employee)
    {
        if (!GameDevManager.WorkingThisMonth(employee) || employee.Hr.F19LastManagementMonth == GameMonth) return;
        var team = _teamMgr.TeamOf(employee);
        bool activeFounder = employee.IsFounder && F19FounderLeader(team) == employee && team.Task != TeamTask.None;
        string product = employee.IsFounder && employee.SickDays <= 0 && CanJoinProductCrew(employee) ? ProductAssignment(employee) : null;
        if (!activeFounder && product == null && !IsActiveTalentSupervisor(employee)) return;
        int reports = activeFounder || !employee.IsFounder
            ? team?.Members.Count(e => e != employee && !IsActiveTalentSupervisor(e) &&
                (!employee.IsFounder || team.ProductionAttendance(e, WorkMonthDays) > 0)) ?? 0 : 0;
        if (reports == 0 && (employee.IsFounder ? product != null : team == null))
            reports = _empMgr.Employees.Count(e => e != employee && ProductAssignment(e) is { } assigned &&
                (!employee.IsFounder || product == assigned && CanJoinProductCrew(e) && e.SickDays <= 0 && GameDevManager.WorkingThisMonth(e)));
        if (reports == 0) return;
        employee.Hr.ManagementAbility = Math.Min(100, F19ManagementAbility(employee) + F19Payroll.Rules.ManagementGain);
        employee.Hr.F19ManagementAssessed = true;
        employee.Hr.F19LastManagementMonth = GameMonth;
    }

    private double F19RAndDManagement(IEnumerable<Employee> members, string productId = null)
    {
        var staff = members.Where(e => !IsActiveTalentSupervisor(e)).Distinct().ToArray();
        var teams = staff.Select(_teamMgr.TeamOf).Where(t => t != null).Distinct().ToArray();
        var founder = staff.FirstOrDefault(e => e.IsFounder && GameDevManager.WorkingThisMonth(e) &&
            (productId == null ? F19FounderLeader(_teamMgr.TeamOf(e)) == e :
                ProductAssignment(e) == productId || _software.Current is { } software &&
                SoftwareCrewId(software) == productId && InSoftwareProductionCrew(e)));
        double founderEfficiency = 1 + (F19FounderEfficiency(founder) - 1) / Math.Max(1, teams.Length);
        if (TalentHeadcount < 40) return founderEfficiency;
        int span = teams.SelectMany(t => t.Members).Distinct().Where(e => IsActiveTalentSupervisor(e) && GameDevManager.WorkingThisMonth(e))
            .Sum(e => TalentHrRules.Span(F19ManagementAbility(e)));
        if (productId != null)
        {
            int total = _empMgr.Employees.Count(e => ProductAssignment(e) != null && !IsActiveTalentSupervisor(e));
            int pool = _empMgr.Employees.Where(e => _teamMgr.TeamOf(e) == null && IsActiveTalentSupervisor(e) && GameDevManager.WorkingThisMonth(e))
                .Sum(e => TalentHrRules.Span(F19ManagementAbility(e)));
            span += pool * staff.Count(e => _teamMgr.TeamOf(e) == null) / Math.Max(staff.Length, total);
        }
        double friction = TalentHrRules.ExcessSpanFriction(staff.Length, Math.Max(8, span) + F19FounderSpan(founder)) + (TalentHr.LeanManagement ? .10 : 0);
        return founderEfficiency * (1 - Math.Min(.65, friction)) * TalentHrRules.ScaleEfficiency(TalentHeadcount);
    }
}

public partial class EmployeeManager
{
    private bool F19CanBeginDeparture(Employee employee, bool retirement)
    {
        ModAPI.FireHooks(ModAPI.GameHook.BeforeEmployeeLeave);
        return (retirement || !ModAPI.IsCancelled(ModAPI.GameHook.BeforeEmployeeLeave)) && Employees.Contains(employee);
    }

    internal bool F19CloseManagementPositions(Employee[] employees, long severance)
    {
        if (!employees.All(e => Employees.Contains(e) && F19CanBeginDeparture(e, false)) ||
            !employees.All(Employees.Contains) || !_res.PostExactCorporateCash(-severance, "salary")) return false;
        foreach (var employee in employees)
            RemoveFromCompany(employee, playerDismissal: true, prepaidDismissal: true);
        return true;
    }
}
