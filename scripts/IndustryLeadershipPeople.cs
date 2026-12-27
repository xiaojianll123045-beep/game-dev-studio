using System;
using System.Linq;

public partial class GameManager
{
    // SideReserved owns all consumed parallel hours. This callback must never call SideReserved.
    internal int LeadershipReservedHours(int person) => IndustryEmployerPolicies && Leadership.Assigned(person == 0 ? 1 : person)
        ? IndustryLeadershipState.SeatHours : 0;
    private bool LeadershipCareerMentor(Employee e) => MarketRivals.Scientists.Any(s => s.EmployeeId == e.Id && s.Employer == RivalPlayer && s.Mentor && s.VacancyUntil == 0);
    private double LeadershipFrontlineShare(Employee e)
    {
        var scientist = MarketRivals.Scientists.Find(s => s.EmployeeId == e.Id && s.Employer == RivalPlayer && s.Mentor && s.VacancyUntil == 0);
        return scientist == null ? 1 : 1 - .35 * Math.Clamp((RivalQuarter - (scientist.Start + scientist.Career - 20) + 1) / 20d, 0, 1);
    }
    private Employee LeadershipEmployee(int id) => _empMgr.Employees.Find(e => e.Id == id);
    private bool LeadershipSenior(Employee e) => e.GetSkillLevel(SkillType.Program) >= 6 &&
        (e.CanMentor || e.IsChiefArchitect || Leadership.Graduates.Contains(e.Id));
    private double LeadershipWorkShare(Employee e) => IndustryServiceLifeResearchShare * (e.IsFounder && VoiceProjectOccupied ? .4 : 1);
    private IndustryDepartment LeadershipResearchDepartment(Employee e) => Gov.Charter == IndustryCharter.Divisions
        ? StaffDepartment(e) : IndustryDepartment.Research;
    private double LeadershipNetCapacity(Employee employee) => LeadershipFrontlineShare(employee) *
        Math.Max(0, LeadershipWorkShare(employee) - LeadershipReservedHours(SidePersonId(employee)) / 100d);
    private double LeadershipNetShare(Employee employee) => LeadershipPresent(employee) ? LeadershipNetCapacity(employee) * ClimateWorkShare(employee) : 0;

    private double LeadershipProtectedFraction(IndustryDepartment department)
    {
        double quota = StudioExplorationQuota(department);
        if (quota == 0) return 0;
        double net = _empMgr.Employees.Where(e => LeadershipResearchDepartment(e) == department).Sum(LeadershipNetShare);
        // Split the whole protected seats before distributing delivery hours to work orders.
        return net > 0 ? EmpireExploration.SplitStaff(net, quota).Protected / net : 0;
    }

    private double LeadershipUnallocatedDelivery(Employee employee) => LeadershipNetShare(employee) *
        (1 - LeadershipProtectedFraction(LeadershipResearchDepartment(employee)));

    private double LeadershipDeliveryShare(Employee employee) => LeadershipUnallocatedDelivery(employee) *
        (1 - ResearchEmployeeReserved(employee));

    private double LeadershipMonthlyDeliveryShare(Employee employee) => LeadershipPresentAtSettlement(employee)
        ? LeadershipNetCapacity(employee) * ClimateWorkShare(employee) *
            (1 - LeadershipProtectedFraction(LeadershipResearchDepartment(employee))) * (1 - ResearchEmployeeReserved(employee)) : 0;

    internal double IndustryDeliveryShare(Employee employee) => HasIndustryCampaign ? LeadershipMonthlyDeliveryShare(employee) : 1;

    // Engine work already accounts for the actual sick days in the settled period.
    internal double IndustryEngineDeliveryShare(Employee employee) => HasIndustryCampaign ? LeadershipNetCapacity(employee) * ClimateWorkShare(employee, false) *
        (1 - LeadershipProtectedFraction(LeadershipResearchDepartment(employee))) * (1 - ResearchEmployeeReserved(employee)) : 1;

    private double LeadershipParallelFraction(Employee employee)
    {
        int person = SidePersonId(employee);
        double available = LeadershipWorkShare(employee);
        double net = available - LeadershipReservedHours(person) / 100d;
        return net > 0 ? Math.Min(1, available * SideOrderShare(person) / net) : 0;
    }

    internal double IndustryPlanningShare(Employee employee) => IndustryDeliveryShare(employee) *
        (HasIndustryCampaign && (_teamMgr.TeamOf(employee)?.Task ?? TeamTask.None) == TeamTask.None ? 1 - LeadershipParallelFraction(employee) : 1);

    internal float IndustryPolishShare(Team team)
    {
        if (!HasIndustryCampaign) return 1;
        if (team == null) return (float)_empMgr.Employees.Where(SoftwareStaffAvailable)
            .Select(SoftwareDeliveryShare).DefaultIfEmpty().Average();
        float attendance = team.Members.Sum(e => team.ProductionAttendance(e, WorkMonthDays));
        return attendance <= 0 ? 0 : (float)(team.Members.Sum(e => LeadershipMonthlyDeliveryShare(e) *
            team.ProductionAttendance(e, WorkMonthDays)) / attendance);
    }

    private double LeadershipProtectedShare(Employee employee) => LeadershipNetShare(employee) *
        LeadershipProtectedFraction(LeadershipResearchDepartment(employee));
    internal double LeadershipFrontierShare(Employee e)
    {
        double quota = StudioExplorationQuota(LeadershipResearchDepartment(e));
        return quota > 0 ? LeadershipProtectedShare(e) : LeadershipResearchShare(e);
    }
    private bool LeadershipTrainingHours(Employee e, bool alreadyAssigned)
    {
        if (!LeadershipPresent(e)) return false;
        var task = _teamMgr.TeamOf(e)?.Task ?? TeamTask.None;
        if (task is not (TeamTask.None or TeamTask.DevelopGame)) return false;
        // The appointment must also fit the persistent booking when a game team disbands.
        if (!alreadyAssigned && SideReserved(SidePersonId(e)) + IndustryLeadershipState.SeatHours > 100) return false;
        double available = LeadershipWorkShare(e) * (task == TeamTask.None ? 1 - SideOrderShare(SidePersonId(e)) : 1);
        return available >= IndustryLeadershipState.SeatHours / 100d;
    }
    private bool CanPairLeadership(Employee mentor, Employee junior) => IndustryEmployerPolicies && !_gameOver &&
        mentor != null && junior != null && mentor != junior && !junior.IsFounder && LeadershipSenior(mentor) &&
        mentor.GetSkillLevel(SkillType.Program) > junior.GetSkillLevel(SkillType.Program) && !Leadership.Graduates.Contains(junior.Id) &&
        !Leadership.Assigned(mentor.Id) && !Leadership.Assigned(junior.Id) &&
        LeadershipTrainingHours(mentor, false) && LeadershipTrainingHours(junior, false);
    private bool CanStartLeadershipPlacement(int mentorId, int juniorId) =>
        CanPairLeadership(LeadershipEmployee(mentorId), LeadershipEmployee(juniorId)) && GovernanceCash >= IndustryLeadershipState.TrainingFee;
    private bool StartLeadershipPlacement(int mentorId, int juniorId) =>
        CanStartLeadershipPlacement(mentorId, juniorId) && Leadership.AddPlacement(mentorId, juniorId, GameMonth);

    internal double LeadershipReviewCorrection
    {
        get
        {
            if (!HasIndustryCampaign) return 0;
            double available = 0;
            foreach (var e in _empMgr.Employees)
            {
                if (!e.IsChiefArchitect && !LeadershipSenior(e) && !Leadership.Graduates.Contains(e.Id)) continue;
                available += LeadershipResearchShare(e);
            }
            return available > 0 ? Math.Min(.25, .15 + .025 * Math.Max(0, available - 1)) * Math.Min(1, available) : 0;
        }
    }

    private void TickLeadershipPlacements()
    {
        foreach (var pair in Leadership.Placements.ToArray())
        {
            var mentor = LeadershipEmployee(pair.Mentor);
            var junior = LeadershipEmployee(pair.Junior);
            if (mentor == null || junior == null || junior.GetSkillLevel(SkillType.Program) >= mentor.GetSkillLevel(SkillType.Program))
            {
                Leadership.Placements.Remove(pair);
                continue;
            }
            if (pair.Start >= GameMonth || !LeadershipTrainingHours(mentor, true) || !LeadershipTrainingHours(junior, true) ||
                GovernanceCash < IndustryLeadershipState.TrainingFee || !_res.SpendMoney(IndustryLeadershipState.TrainingFee, "research", null, "industry.leadership.mentoring")) continue;
            int months = pair.PaidMonths + 1;
            if (months < IndustryLeadershipState.TrainingMonths)
            {
                Leadership.Placements[Leadership.Placements.IndexOf(pair)] = pair with { PaidMonths = months };
                continue;
            }
            junior.GainCareerLevel(SkillType.Program);
            Leadership.Graduates.Add(junior.Id);
            Leadership.Placements.Remove(pair);
            var division = Empire.Find(EmpireKind.Engine) ?? Empire.Find(EmpireKind.Games);
            if (division != null)
            {
                double transfer = LeadershipCareerMentor(mentor) ? 2 : 1;
                division.Principal += transfer * (1 - division.Principal) / Math.Max(10, division.Staff + _empMgr.Employees.Count);
            }
            RecordIndustryMilestone("leadership-graduate/" + junior.Id, "industry.leadership.graduated", mentor.DisplayName, junior.DisplayName);
        }
    }

    private bool CanFollowLeadershipIntel(IndustryRivalFirm firm) => HasIndustryCampaign && !_gameOver &&
        firm != null && MarketRivals.Firms.Contains(firm) && IndependentRival(firm);

    private void ObserveLeadershipAppointment(string studio, int quarter, bool hired)
    {
        if (!HasIndustryCampaign || string.IsNullOrEmpty(studio)) return;
        var firm = MarketRivals.Firms.Find(f => f.Name == studio);
        if (firm == null) return;
        for (int i = 0; i < Leadership.Signals.Count; i++)
        {
            var s = Leadership.Signals[i];
            if (s.Firm == studio && s.Subject == "recruit" && s.Due == quarter && s.Resolved < 0)
                Leadership.Signals[i] = s with { Resolved = quarter, Outcome = hired ? "recruit" : "defer" };
        }
    }
    private void ObserveLeadershipReport(IndustryRivalReport report)
    {
        if (!HasIndustryCampaign) return;
        var firm = MarketRivals.Firms.Find(f => f.Name == report.Studio);
        if (firm == null) return;
        if (report.Channel == "result")
        {
            for (int i = 0; i < Leadership.Signals.Count; i++)
            {
                var s = Leadership.Signals[i];
                if (s.Firm != firm.Name || s.Resolved >= 0 || s.Subject == "recruit" || s.Quarter > report.Quarter) continue;
                bool sameMove = s.Subject == report.Subject;
                // An identified project may close early or late. Old unkeyed receipts can only match
                // a positive disclosure for the same action in its announced quarter.
                bool match = string.IsNullOrEmpty(s.Evidence)
                    ? sameMove && s.Due == report.Quarter
                    : s.Evidence == report.Evidence && (sameMove || report.Subject == "defer");
                if (match) Leadership.Signals[i] = s with { Resolved = report.Quarter, Outcome = report.Subject };
            }
            return;
        }
        if (report.Channel is not ("jobs" or "expo") || !CanFollowLeadershipIntel(firm) || Leadership.Coverage != firm.Name) return;
        double low = 0, high = 0;
        int hiring = 0;
        if (report.Channel == "expo")
        {
            if (report.Subject != "generation") return;
            var disclosures = Industry.Intelligence.Find(CompetitorCompanyId(firm.Name));
            if (disclosures?.Signals.Exists(s => s.Channel == "expo" && s.Subject == report.Subject &&
                s.Month == GameMonth && s.Available <= GameMonth && s.Recipient == null) != true) return;
            var belief = ObserveCompetitorIntelligence(RivalPlayer, firm.Name);
            if (belief?.EstimatedPerformance is not double sample || belief.PerformanceBand is not double band) return;
            low = sample / (1 + band);
            high = sample / (1 - band);
        }
        else
        {
            var studio = RivalStudio(firm.Name);
            if (studio == null) return;
            hiring = studio.EmployeeCount;
        }
        int fee = IndustryLeadershipState.SignalFee(report.Channel);
        var signal = new IndustryLeadershipSignal(report.Quarter, firm.Name, report.Channel, report.Subject, report.Due,
            "", low, high, 0, 0, 0, hiring, fee, Evidence: report.Evidence);
        Leadership.Observe(signal, cost => GovernanceCash >= cost && _res.SpendMoney((float)cost, "research", null, "industry.leadership.coverage"));
    }
}
