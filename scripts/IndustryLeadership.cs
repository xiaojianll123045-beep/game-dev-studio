using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private IndustryLeadershipState Leadership => Industry.Leadership ??= new();
    private int LeadershipSlot(IndustryDepartment dept) => Gov.Charter == IndustryCharter.Divisions ? (int)dept : 0;
    private IndustryLeadershipAxes StoredLeadershipAxes(int slot) => Leadership.Departments?[slot] ?? IndustryLeadershipAxes.FromLegacy(Gov.Policies[slot]);
    private IssuerCovenant ActiveIssuerCovenant => _devMgr?.IsListed == true ? _issuer.Charter : null;
    private int LeadershipMinimumRigor => IndustryBoard ? (ActiveIssuerCovenant?.MinimumRigor ?? 1) * 50 : 0;
    private double LeadershipQuotaCap => ActiveIssuerCovenant?.ExplorationCap ??
        EmpireExploration.Effective(.30, IndustryExplorationKpiLocked);
    private IndustryLeadershipAxes LimitLeadership(IndustryLeadershipAxes axes) =>
        axes with { Rigor = Math.Max(LeadershipMinimumRigor, axes.Rigor), Quota = Math.Min(LeadershipQuotaCap, axes.Quota) };

    internal IndustryLeadershipAxes LeadershipAxes(IndustryDepartment department)
    {
        var axes = StoredLeadershipAxes(LeadershipSlot(department));
        return LimitLeadership(axes);
    }
    private IndustryPolicy LeadershipLegacyPolicy(IndustryDepartment department) => LeadershipAxes(department).Legacy;
    private bool SetLegacyLeadershipPolicy(IndustryDepartment department, IndustryPolicy policy)
    {
        if (!Enum.IsDefined(policy)) return false;
        var axes = IndustryLeadershipAxes.FromLegacy(policy);
        return SetLeadershipAxes(department, axes.Rigor, axes.Quota, axes.PremiumPay);
    }
    internal bool SetLeadershipAxes(IndustryDepartment department, int rigorPercent, int quotaPercent, bool premiumPay) =>
        SetLeadershipAxes(department, rigorPercent, quotaPercent / 100d, premiumPay);

    internal bool SetLeadershipAxes(IndustryDepartment department, int rigorPercent, double quota, bool premiumPay)
    {
        if (!Enum.IsDefined(department) || !IndustryEmployerPolicies || _gameOver || LeadershipSlot(department) != (int)department) return false;
        var next = new IndustryLeadershipAxes(rigorPercent, quota, premiumPay);
        var stored = StoredLeadershipAxes((int)department);
        var old = LeadershipAxes(department);
        if (!next.Valid || next == old || IndustryBoard && next != LimitLeadership(next) || IndustryPayRaiseLocked && !old.PremiumPay && premiumPay) return false;
        if (stored.Quota > LeadershipQuotaCap && next.Quota == old.Quota) next = next with { Quota = stored.Quota };
        ApplyLeadershipAxes(department, stored, next);
        return true;
    }
    private void ApplyLeadershipAxes(IndustryDepartment department, IndustryLeadershipAxes old, IndustryLeadershipAxes next)
    {
        var values = Leadership.Departments ??= Gov.Policies.Select(IndustryLeadershipAxes.FromLegacy).ToArray();
        bool company = Gov.Charter != IndustryCharter.Divisions;
        double shock = next.ShockFrom(old);
        for (int i = 0; i < values.Length; i++)
        {
            if (!company && i != (int)department) continue;
            values[i] = next;
            Gov.Policies[i] = next.Legacy;
            Gov.TrustMonths[i] = LeadershipTrustAfter(Gov.TrustMonths[i], old, next);

        }
        if (shock <= 0) return;
        BookGovernanceDebt((float)(2 * shock));
        Gov.EmployerStanding = Math.Max(0, Gov.EmployerStanding - 4 * shock);
        foreach (var e in _empMgr.Employees.Where(e => !e.IsFounder && (company || StaffDepartment(e) == department)))
        {
            e.ChangeDisposition(true, -(float)(8 * shock), "staff.loyalty_leadership");
            e.Satisfaction = Math.Max(0, e.Satisfaction - (float)(6 * shock));
        }
        if (next.Rigor >= 75 || !next.PremiumPay) LockIndustryFlight(department);
    }
    private static int LeadershipTrustAfter(int trust, IndustryLeadershipAxes old, IndustryLeadershipAxes next)
    {
        if (old.Rigor >= 75 && (next.Rigor < 75 || next.Quota > old.Quota)) return 0;
        return Math.Max(0, trust - (int)Math.Ceiling(24 * Math.Min(1, next.ShockFrom(old))));
    }
    private void EnforceLeadershipBoard()
    {
        if (!IndustryBoard) return;
        foreach (var d in Enum.GetValues<IndustryDepartment>())
        {
            if (LeadershipSlot(d) != (int)d) continue;
            var old = StoredLeadershipAxes((int)d);
            if (old.Rigor < LeadershipMinimumRigor) ApplyLeadershipAxes(d, old, old with { Rigor = LeadershipMinimumRigor });
        }
    }

    internal float LeadershipResearchFactor(IndustryDepartment department) => IndustryEmployerPolicies ?
        LeadershipAxes(department).Research(Gov.TrustMonths[LeadershipSlot(department)]) : 1;
    internal double StudioExplorationQuota(IndustryDepartment department) => IndustryEmployerPolicies ? LeadershipAxes(department).Quota : 0;
    private (double Delivery, double Protected) LeadershipBudget(string area)
    {
        var dept = area switch { "product" => IndustryDepartment.Production, "plant" => IndustryDepartment.Plant, _ => IndustryDepartment.Research };
        double quota = area == "marketing" ? 0 : StudioExplorationQuota(dept);
        return EmpireExploration.Split(IndustryBudgetAppropriation(area), quota);
    }
    internal float LeadershipPlantDelivery => IndustryEmployerPolicies ?
        LeadershipAxes(IndustryDepartment.Plant).Delivery * (float)(1 - StudioExplorationQuota(IndustryDepartment.Plant)) : 1;
    internal double LeadershipPlantYield => IndustryEmployerPolicies ? LeadershipAxes(IndustryDepartment.Plant).PlantYield : 1;
    private bool LeadershipPresentAtSettlement(Employee e) => e != null && GameDevManager.WorkingThisMonth(e) &&
        (e.SickDays <= 0 || ClimateClosingAttendance(e));
    private bool LeadershipPresent(Employee e) => e != null && e.PersonalLeaveDays == 0 &&
        !_teamMgr.IsOnTeamVacation(e) && LeadershipPresentAtSettlement(e);
    internal double LeadershipResearchShare(Employee e)
    {
        if (!LeadershipPresent(e)) return 0;
        var task = _teamMgr.TeamOf(e)?.Task ?? TeamTask.None;
        if (task is not (TeamTask.None or TeamTask.ResearchTech or TeamTask.DevelopEngine or TeamTask.Refactor)) return 0;
        if (task == TeamTask.None && SoftwareProjectOccupied) return 0;
        return LeadershipDeliveryShare(e) * (task == TeamTask.None ? 1 - LeadershipParallelFraction(e) : 1);
    }
    internal float LeadershipTeamDelivery(Team team)
    {
        if (!IndustryEmployerPolicies) return 1;
        var present = team.Members.Where(LeadershipPresentAtSettlement).ToArray();
        double serviceShare = IndustryServiceLifeResearchShare;
        if (present.Length == 0 || serviceShare <= 0) return 0;
        // GameDevManager applies the studio service share to the team's final speed.
        float attendance = team.Members.Sum(e => team.ProductionAttendance(e, WorkMonthDays));
        if (attendance <= 0) return 0;
        double hours = present.Sum(e => LeadershipMonthlyDeliveryShare(e) * team.ProductionAttendance(e, WorkMonthDays)) /
            (serviceShare * attendance);
        return (float)(hours * LeadershipAxes(IndustryDepartment.Production).Delivery);
    }

    private void TickLeadershipMonth()
    {
        if (!IndustryEmployerPolicies || Leadership.LastClose >= GameMonth) return;
        Leadership.LastClose = GameMonth;
        EnforceLeadershipBoard();
        var staff = _empMgr.Employees.Where(e => !e.IsFounder).ToArray();
        var staffed = staff.Select(StaffDepartment).ToHashSet();
        foreach (var d in Enum.GetValues<IndustryDepartment>())
        {
            var axes = LeadershipAxes(d);
            int i = (int)d;
            bool occupied = Gov.Charter == IndustryCharter.Divisions ? staffed.Contains(d) : staff.Length > 0;
            Gov.TrustMonths[i] = axes.Exhaustive ? 0 : Math.Min(24, Gov.TrustMonths[i] + (occupied ? 1 : 0));
            Gov.CrunchMonths[i] = axes.Exhaustive && staffed.Contains(d) ? Gov.CrunchMonths[i] + 1 : 0;
        }
        if (Gov.CrunchMonths.Take(2).Any(m => m >= 12)) Gov.HiringEmbargoUntil = Math.Max(Gov.HiringEmbargoUntil, GameMonth + 24);
        if (Gov.CrunchMonths.Take(2).Any(m => m == 12)) _devMgr.PlayerTrust = Math.Max(0, _devMgr.PlayerTrust - 4);
        double standing = 0;
        double burnFactor = 1 - CR.AmenityBurnRelief * CampusStats(null, "NA").Amenity;
        foreach (var e in staff)
        {
            var axes = LeadershipAxes(StaffDepartment(e));
            if (LeadershipPresent(e)) e.Fatigue = Math.Clamp(e.Fatigue + (float)(axes.Fatigue * (axes.Exhaustive ? burnFactor : 1)), 0, 100);
            e.Satisfaction = Math.Clamp(e.Satisfaction + (float)axes.Morale, 0, 100);
            standing += axes.Morale;
        }
        Gov.EmployerStanding = Math.Clamp(Gov.EmployerStanding + Math.Clamp(standing / Math.Max(1, staff.Length), -.75, .25), 0, 100);
        bool pressure = Gov.CrunchMonths.Any(m => m > 0);
        if (pressure && GameMonth % 3 == 0) RecordIndustryMaintenancePressure();
        var production = LeadershipAxes(IndustryDepartment.Production);
        var next = new List<IndustryLeadershipCommitment>();
        foreach (var team in _teamMgr.Teams.Where(t => t.Task == TeamTask.DevelopGame && t.CurrentProject is { IsReleased:false, Phase:DevPhase.Developing }))
        {
            var p = team.CurrentProject;
            if (team.Members.Any(LeadershipPresent))
            {
                int architectures = p.Platform == Platform.All ? Hardware.Products.Where(h => !h.Retired && h.PlayerUnits > 0).Select(h => h.Blueprint.Architecture).Distinct().Count() : 1;
                bool scopeCreep = production.Rigor < 50 && production.Quota > 0;
                p.ApplyCappedDebtChange((float)(StudioCampusDebtFactor * (.36 * (1 - production.Pressure) + .06 * Math.Max(0, team.Members.Count - 5) +
                    .12 * Math.Max(0, architectures - 1) + (scopeCreep ? .25 : 0))));
                if (RivalDraw(MarketRivals.Seed, GameMonth, p.DesktopId, 100) < 45 * (1 - production.Pressure) + (scopeCreep ? 20 : 0)) p.BugCount++;
            }
            // Promise the coming month using today's policy and scope. A later policy change cannot rewrite the quarter.
            double available = team.Members.Count == 0 ? 0 : team.Members.Where(LeadershipPresent)
                .Sum(LeadershipDeliveryShare) / team.Members.Count;
            double expected = Math.Min(1 - p.DevProgress, (.60 + .55 * production.Pressure) * available / Math.Max(1, p.EstimatedMonths));
            next.Add(new(p.DesktopId, p.DevProgress, Math.Max(0, expected)));
        }
        var projects = _devMgr.Projects.Concat(_devMgr.CompletedProjects).Distinct().ToLookup(p => p.DesktopId);
        Leadership.Measure(id => projects[id].FirstOrDefault() is {} p ? p.IsReleased ? 1 : p.DevProgress : null, next, GameMonth);
        if (IndustryBoard && GameMonth % 3 == 0 && Leadership.LastExpected > 0 && Leadership.LastEarned < .75 * Leadership.LastExpected)
            Gov.EnforcedUntil = Math.Max(Gov.EnforcedUntil, GameMonth + 3);
        TickProtectedStudioResearch();
        TickLeadershipPlacements();
    }

    private void TickProtectedStudioResearch()
    {
        if (!LeadershipPayrollCurrent) return;
        foreach (var department in Enum.GetValues<IndustryDepartment>())
        {
            var axes = LeadershipAxes(department);
            if (axes.Quota == 0 || Gov.Charter != IndustryCharter.Divisions && department != IndustryDepartment.Research) continue;
            double fraction = LeadershipProtectedFraction(department);
            double people = _empMgr.Employees.Where(e => LeadershipResearchDepartment(e) == department && e.GetHighestLevel() >= 5)
                .Sum(LeadershipNetShare) * fraction;
            if (people <= 0) continue;
            double cash = Gov.Charter == IndustryCharter.Divisions ? LeadershipProtectedBudget(department) :
                Enum.GetValues<IndustryDepartment>().Sum(LeadershipProtectedBudget);
            var lab = Empire.Find(department == IndustryDepartment.Plant ? EmpireKind.Fab : EmpireKind.Engine) ?? Empire.Find(EmpireKind.Games);
            if (cash <= 0 || lab == null) continue;
            double research = LeadershipResearchFactor(department);
            lab.Knowledge = IndustryPaidResearch.ProtectedKnowledge(lab.Knowledge, cash, people, research, lab.Principal);
            _res.GainInspiration((float)(Math.Min(1, people) * research));
        }
    }

    private double LeadershipProtectedBudget(IndustryDepartment department) => department switch {
        IndustryDepartment.Production => LeadershipBudget("product").Protected,
        IndustryDepartment.Plant => LeadershipBudget("plant").Protected,
        _ => LeadershipBudget("architecture").Protected + LeadershipBudget("process").Protected + LeadershipBudget("compiler").Protected
    };

    private void ClearLeadershipBoardKpi()
    {
        Gov.BoardObserved = false;
        Gov.Mandate = "";
        Gov.MandateDue = -1;
        Gov.MandateResult = 0;
        Gov.EnforcedUntil = 0;
        Leadership.Commitments.Clear();
        Leadership.QuarterEarned = Leadership.QuarterExpected = 0;
    }
}


