using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private IndustryGovernanceState Gov => Industry.Governance ??= new();
    internal bool IndustryGroupActive => HasIndustryCampaign && Gov.Charter != IndustryCharter.Independent;
    private bool IndustryBoard => HasIndustryCampaign && (_devMgr?.IsListed == true || Gov.CapitalMonth >= 0 || CapitalControlled || PlayerFinanceControlLost || F22VentureBoardSeat);
    private bool IndustryExplorationKpiLocked => IndustryBoard && _devMgr?.IsListed == true &&
        (Gov.BoardObserved && Gov.MandateDue >= GameMonth || Gov.EnforcedUntil > GameMonth);
    private bool IndustryEmployerPolicies => IndustryGroupActive || IndustryBoard;
    internal bool IndustryGovernanceOpen => HasIndustryCampaign && !_gameOver && (IndustryEmployerPolicies ||
        _tutorialMgr?.FirstContractDelivered == true || GaragePublisherTrust > 0 ||
        _devMgr?.ReleasedGameSources().Any() == true || _software.Library.Count > 0);
    private bool GovernanceQuarterly => IndustryGroupActive && (IndustryAuditWindow || IndustryEndgameQuarterly || Gov.CrisisUntil.Values.Any(end => end > GameMonth));
    private double GovernanceCash => Math.Max(0, Math.Min(_res.Money, (double)_res.Money - StudioDue));
    private bool GovernancePlanOpen => IndustryGroupActive && Gov.ApprovedYear != IndustryYear && (MonthInYear == 1 || Gov.GroupMonth == GameMonth);
    private static string GT(string key, params object[] args) => Loc.TrF("industry.gov." + key, args);
    private static string AreaTitle(int i) => GT("area." + IndustryGovernanceState.Areas[i]);

    internal void RecordIndustryInvestment(string area, double amount)
    {
        if (HasIndustryCampaign) Gov.Record(Math.Max(0, GameMonth - (_closingMonth ? 1 : 0)), area, amount);
    }

    // Read by monthly technology, factory and product settlement. These yuan have already left the ledger.
    internal double IndustryBudgetInvestment(string area) => LeadershipBudget(area).Delivery;
    private bool LeadershipPayrollCurrent => _victoryMgr.WagesDue <= 0;
    private double IndustryBudgetAppropriation(string area)
    {
        int i = Array.IndexOf(IndustryGovernanceState.Areas, area);
        if (!IndustryGroupActive || i < 0) return 0;
        // Product teams settle before the campaign tick. They receive the same month's appropriation as the lab and factory.
        if (_closingMonth && Gov.LastClose < GameMonth) return CapitalBudgetForClose(i);
        return Gov.EffectiveMonth[i];
    }

    internal void ScheduleIndustryCrisis(string reason, int months)
    {
        if (!HasIndustryCampaign || months < 1 || reason is not ("rival" or "restructuring")) return;
        Gov.CrisisUntil[reason] = Math.Max(Gov.CrisisUntil.GetValueOrDefault(reason), GameMonth + months);
        if (IndustryGroupActive && Gov.LastReview != GameMonth) GovernanceReview("crisis." + reason);
    }

    private IndustryPolicy EffectivePolicy(IndustryDepartment department) => LeadershipLegacyPolicy(department);

    private IndustryDepartment StaffDepartment(Employee e)
    {
        if (e.IsChiefArchitect) return IndustryDepartment.Research;
        if (e.IsHardwareEngineer) return IndustryDepartment.Plant;
        var team = _teamMgr.Teams.FirstOrDefault(t => t.Members.Contains(e));
        return team?.Task is TeamTask.ResearchTech or TeamTask.DevelopEngine or TeamTask.Refactor ? IndustryDepartment.Research : IndustryDepartment.Production;
    }

    private IndustryPolicy EmployeeIndustryPolicy(Employee e) => EffectivePolicy(
        Gov.Charter == IndustryCharter.Divisions ? StaffDepartment(e) : IndustryDepartment.Production);

    internal float IndustryPayrollCost(Employee employee)
    {
        if (employee.IsFounder) return 0;
        return ContractPay(employee.Salary, IndustryEmployerPolicies ? LeadershipAxes(StaffDepartment(employee)).PremiumPay : null);
    }

    internal static float ContractPay(float salary, bool? premium) =>
        premium.HasValue ? salary * (premium.Value ? 1.30f : .80f) : salary;

    private float GovernanceScale => 1f / (1f + Math.Max(0, _empMgr.Employees.Count - 10) * .002f);
    internal float IndustryEngineeringFactor => (IndustryEmployerPolicies ? LeadershipPlantDelivery * GovernanceScale : 1) *
        (float)(HasIndustryCampaign && Empire.Find(EmpireKind.Fab) is {} d ? d.DeliveredPerformance : 1);
    internal float IndustryTeamDeliveryFactor(Team team)
    {
        float division = HasIndustryCampaign && Empire.Find(EmpireKind.Games) is {} unit ? (float)unit.DeliveredPerformance : 1;
        if (!IndustryEmployerPolicies) {
            float attendance = team.Members.Sum(e => team.ProductionAttendance(e, WorkMonthDays));
            return attendance <= 0 ? 0 : division * (float)(team.Members.Sum(e => (1 - ResearchEmployeeReserved(e)) *
                ClimateWorkShare(e) * team.ProductionAttendance(e, WorkMonthDays)) / attendance);
        }
        float budget = (float)Math.Min(.25, Math.Log(1 + IndustryBudgetInvestment("product") / 5000) * .07);
        return LeadershipTeamDelivery(team) * GovernanceScale * (1 + budget) * division;
    }

    internal float IndustryBreakthroughFactor
    {
        get
        {
            if (!HasIndustryCampaign) return 1;
            if (_serverMgr.CurrentTier < ServerTier.Standard || _serverMgr.LastReceipt is { Paid: false } bill && bill.Month >= GameMonth - 1) return 0;
            float experience = (float)((1 + .4 * EmpireResearchCapacity) * (1 + ResearchCampusLab));
            if (EmpireFrontierReady) return experience;
            float Capacity(IndustryDepartment department) => LeadershipResearchFactor(department);
            return experience * Math.Min(Capacity(IndustryDepartment.Research), QualifiedIndustryCrews().Select(Capacity).DefaultIfEmpty().Max());
        }
    }

    private IEnumerable<IndustryDepartment> QualifiedIndustryCrews() => _empMgr.Employees
        .Where(e => !e.OnVacation && e.TrainingLeaveMonths == 0 && e.SickDays <= 0 && e.GetHighestLevel() >= 5)
        .GroupBy(e => (Team: _teamMgr.TeamOf(e), Department: Gov.Charter == IndustryCharter.Divisions ? StaffDepartment(e) : IndustryDepartment.Research))
        .Where(crew => crew.Key.Team?.OnTeamVacation != true && crew.Sum(LeadershipResearchShare) >= 3).Select(crew => crew.Key.Department);

    private bool CanChangeIndustryCharter(IndustryCharter next) => IndustryGovernanceOpen && (next switch
    {
        IndustryCharter.Independent => !IndustryGroupActive && Gov.IndependentReview < 0,
        IndustryCharter.Group => !IndustryGroupActive,
        IndustryCharter.Divisions => Gov.Charter == IndustryCharter.Group,
        _ => false
    });

    private bool ChangeIndustryCharter(IndustryCharter next)
    {
        if (!CanChangeIndustryCharter(next)) return false;
        if (next == IndustryCharter.Independent)
        {
            Gov.IndependentReview = GameMonth;
            return true;
        }
        if (next == IndustryCharter.Group)
        {
            Gov.Charter = next;
            Gov.GroupMonth = GameMonth;
            OpenGovernanceYear();
            RecordIndustryMilestone("governance-group", "industry.gov.history.group");
            return true;
        }
        Array.Fill(Gov.Policies, Gov.Policies[0]);
        Gov.Charter = next;
        RecordIndustryMilestone("governance-divisions", "industry.gov.history.divisions");
        return true;
    }

    private void FinalizeGovernanceYear()
    {
        if (!Gov.FiscalClosePending || Gov.ApprovedYear == Gov.FiscalYear) return;
        int end = (Gov.FiscalYear - CampaignStartYear) * 12;
        if (!_devMgr.MonthlyProfitLog.Any(r => r.month == end)) return;
        double surplus = _devMgr.MonthlyProfitLog.Where(r => r.month > end - 12 && r.month <= end).Sum(r => (double)r.revenue - r.expense);
        SetGovernanceYearAmounts(surplus);
        Gov.FiscalClosePending = false;
    }

    private void SetGovernanceYearAmounts(double surplus)
    {
        Gov.PriorSurplus = surplus;
        Gov.AnnualLimit = Math.Floor(Math.Max(0, Math.Min(GovernanceCash, surplus)));
        Gov.CashReserve = Math.Ceiling(Gov.AnnualLimit * .15);
    }

    private double GovernancePlanCash => Math.Floor(Math.Min(GovernanceCash, Gov.AnnualLimit));

    private void OpenGovernanceYear()
    {
        int end = GameMonth - GameMonth % 12;
        var rows = _devMgr.MonthlyProfitLog.Where(r => r.month > end - 12 && r.month <= end).ToArray();
        double surplus = rows.Sum(r => (double)r.revenue - r.expense);
        if (_closingMonth && GameMonth == end && !rows.Any(r => r.month == end)) surplus += _res.OperatingCashFlow;
        Gov.FiscalYear = IndustryYear;
        Gov.FiscalClosePending = _closingMonth && GameMonth == end && !rows.Any(r => r.month == end);
        SetGovernanceYearAmounts(surplus);
    }

    private bool ApproveGovernanceBudget(int[] percentages)
    {
        if (!GovernancePlanOpen || percentages?.Length != 6 || percentages.Any(x => x is < 0 or > 85) || percentages.Sum() > 85 || _gameOver) return false;
        FinalizeGovernanceYear();
        double basis = GovernancePlanCash;
        double[] amounts = percentages.Select(x => Math.Floor(basis * x / 100)).ToArray();
        double paid = amounts.Sum();
        double reserve = basis - paid;
        if (paid > 0 && (GovernanceCash - paid < reserve || !_res.CanSpendExactMoney(paid) ||
            !_res.SpendMoney((float)paid, "industry_budget", null, "industry.gov.ledger.plan"))) return false;
        Gov.ApprovedYear = IndustryYear;
        Gov.CashReserve = reserve;
        Gov.PaymentMonthsLeft = 13 - MonthInYear;
        for (int i = 0; i < amounts.Length; i++)
        {
            Gov.MonthlyPlan[i] = amounts[i] / Gov.PaymentMonthsLeft;
            RecordGovernanceReceipt(i, amounts[i], amounts[i]);
        }
        CapitalFundRemaining(Kernel.Budget, GameMonth + Gov.PaymentMonthsLeft);
        DelegateGovernanceWork();
        return true;
    }

    private void RecordGovernanceReceipt(int i, double paid, double effective)
    {
        if (paid <= 0) return;
        string area = IndustryGovernanceState.Areas[i];
        Gov.Receipts.Add(new(GameMonth, area, paid, effective));
        Gov.Record(GameMonth, area, paid);
    }

    private bool CanSupplementGovernanceBudget(int area, double paid) =>
        IndustryGroupActive && !_gameOver && GameMonth >= Gov.EnforcedUntil && (uint)area < 6 &&
        paid >= 1 && paid <= GovernanceCash - Gov.CashReserve && _res.CanSpendExactMoney(paid);

    private bool SupplementGovernanceBudget(int i, double paid)
    {
        if (!CanSupplementGovernanceBudget(i, paid)) return false;
        if (!_res.SpendMoney((float)paid, "industry_budget", null, "industry.gov.ledger.supplement")) return false;
        double effective = paid * IndustryGovernanceState.SupplementEfficiency(GameMonth);
        int fiscalEnd = (GameMonth / 12 + 1) * 12;
        Kernel.Budget.Allocate(GameMonth + 1, fiscalEnd, i, effective);
        RecordGovernanceReceipt(i, paid, effective);
        return true;
    }

    private bool SetIndustryPolicy(IndustryDepartment department, IndustryPolicy policy) => SetLegacyLeadershipPolicy(department, policy);

    private void BookGovernanceDebt(float points)
    {
        _techMgr.EngineTechDebt += points;
        _res.AddTechDebt(points);
    }

    private void ApplyGovernanceMonth()
    {
        TickLeadershipMonth();
        var staff = _empMgr.Employees.Where(e => !e.IsFounder).ToArray();
        // Funded compiler work retires shared integration debt over successive closes.
        double compiler = IndustryBudgetInvestment("compiler");
        float repair = (float)Math.Min(.65, .4 * Math.Min(1, compiler / 5000) + .25 * Math.Clamp((IndustryTech.CompilerMaturity - 60) / 40, 0, 1));
        float retired = Math.Min(repair, _techMgr.IterationDebt.Eligible);
        _techMgr.EngineTechDebt -= retired;
        _res.ReduceTechDebt(retired);
        AccumulateIndustryEliteService(staff);
        double marketing = IndustryBudgetInvestment("marketing");
        if (marketing > 0) _fanMgr.ChangeFans(casual: (int)Math.Min(1000000, marketing / (500 * (1 + _fanMgr.TotalFans / 500000d))));
    }

    private void GovernanceReview(string message)
    {
        Gov.LastReview = GameMonth;
        QueueIndustryInbox(new("governance", GameMonth, message));
    }

    private void TickIndustryGovernance()
    {
        if (!HasIndustryCampaign || Gov.LastClose >= GameMonth) return;
        Gov.LastClose = GameMonth;
        SettleCampusStudioCrowding();
        SettleEmpire();
        Gov.RollHistory(GameMonth);
        FinalizeGovernanceYear();
        Gov.AdvanceFunding();
        // IPO registers can change between reviews, including in founder-led studios.
        if (IndustryBoard || Gov.BoardObserved) TickGovernanceBoard();
        if (IndustryEmployerPolicies) ApplyGovernanceMonth();
        if (IndustryGroupActive)
        {
            if (Gov.FiscalYear != IndustryYear) OpenGovernanceYear();
            if (MonthInYear == 1 || (GovernanceQuarterly && GameMonth % 3 == 0))
            {
                GovernanceReview(MonthInYear == 1 ? "review.annual" : "review.quarter");
            }
            DelegateGovernanceWork();
            AdvanceGovernanceProjects();
        }
        else if (Gov.LastReview < 0 && CanChangeIndustryCharter(IndustryCharter.Independent)) GovernanceReview("transition.offer");
        if (IndustryEmployerPolicies) TickIndustryTalent();
    }

    // The ledger calls this at posting time. High activity cannot evict the evidence from the rolling cashbook first.
    internal void RecordIndustryOperatingInvestment(string category, double paid)
    {
        if (!HasIndustryCampaign) return;
        string area = category switch {
            "engine_eco" => "compiler", "post_release" or "stage_planning" or "module_outsourcing" or "playtest_rework" => "product",
            "marketing" or "project_marketing" or "ongoing_marketing" => "marketing", "server" => "plant", _ => null };
        if (area != null) RecordIndustryInvestment(area, paid);
    }
}
