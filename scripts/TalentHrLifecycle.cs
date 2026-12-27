using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public sealed class TalentEmployeeHr
{
    public CareerExperience Career { get; set; }
    public long MarketPersonId { get; set; }
    public int ReviewSince { get; set; } = -1;
    public int LastIntentMonth { get; set; } = -1;
    public int LastResultCount { get; set; }
    public int MonthsWithoutResults { get; set; }
    public int PayPressure { get; set; }
    public int FatiguePressure { get; set; }
    public int CareerPressure { get; set; }
    public int WorkplacePressure { get; set; }
    public TalentNonCompete NonCompete { get; set; }
    public HashSet<TalentResearchAccess> ResearchAccess { get; set; }
    public int OutsideSearchWage { get; set; }
    public int NonCompeteUntil { get; set; } = -1;
    public float NonCompeteSalary { get; set; }
    public float OutsideMarketWage { get; set; }
    public int ManagementAbility { get; set; } = 20;
    public bool F19ManagementAssessed { get; set; }
    public int F19LastManagementMonth { get; set; } = -1;
    public bool IsSupervisor { get; set; }
    public int? TrainingAbility { get; set; }
    public string F19RotationProject { get; set; }
    public int? F19RotationAbility { get; set; }
    public Dictionary<int, F19RotationProgress> F19RotationProgress { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, double> IsaExperienceMonths { get; set; }
}

public sealed record TalentEquityAward(int Person, int Month, double Percent, int Left = -1)
{
    public int PromisedShares { get; init; }
    public int IssuedShares { get; init; }
    public int RetiredShares { get; init; }
    public decimal Dividends { get; init; }
    public decimal BuybackProceeds { get; init; }
    internal int OutstandingShares => IssuedShares - RetiredShares;
    internal int VestingElapsed(int month) => Math.Clamp((Left < 0 ? month : Left) - Month, 0, TalentHrRules.EquityVestingMonths);
    public double Vested(int month) => Percent * VestingElapsed(month) / TalentHrRules.EquityVestingMonths;
}

public sealed record TalentRivalOffer(string Company, long Person, int Due, int Salary, float MarketPay)
{
    public string Buyer { get; init; } // null in older saves: player is the bidder
    public int SearchReferenceWage { get; init; }
    public bool FeeTermsRecorded { get; init; }
    public bool Automatic { get; init; }
    public int ReleaseFeeCap { get; init; }
}

public sealed class TalentCompanyHr
{
    public int MarketWagePercent { get; set; } = 100;
    public bool LeanManagement { get; set; }
    public bool F19PositionsClosed { get; set; }
    public Dictionary<string, Dictionary<int, double>> F19Contributions { get; set; } = new();
    public List<TalentEquityAward> EquityAwards { get; set; } = new();
    public List<TalentRivalOffer> RivalOffers { get; set; } = new();
}

public partial class Employee
{
    internal TalentEmployeeHr Hr { get; set; } = new();
    internal float DepartureIntent => 100 - Satisfaction;
    internal void ChangeDepartureIntent(float delta) => Satisfaction = Math.Clamp(Satisfaction - delta, 0, 100);
}

public partial class GameManager
{
    private TalentCompanyHr TalentHr => Industry.Hr;

    private void FollowTalentMarketWages()
    {
        if (IndustryPayRaiseLocked || TalentHr.MarketWagePercent <= 0) return;
        foreach (var employee in _empMgr.Employees.Where(e => !e.IsFounder))
        {
            float target = StaffPolicy.RoundWage(StaffMarketPay(employee) * TalentHr.MarketWagePercent / 100f);
            if (target > employee.Salary) employee.Salary = target;
        }
    }

    // numeric §4.5: satisfaction and departure intent share one scale. Components below
    // are the current month's inputs for the staff panel, never a second morale balance.
    private void AccumulateTalentDepartureIntent(Employee staff, float marketPay, bool sick)
    {
        if (staff.IsFounder || staff.Hr.LastIntentMonth == GameMonth) return;
        var hr = staff.Hr;
        hr.LastIntentMonth = GameMonth;
        hr.MonthsWithoutResults = staff.ProjectsCompleted != hr.LastResultCount ? 0 : hr.MonthsWithoutResults + 1;
        hr.LastResultCount = staff.ProjectsCompleted;
        var team = _teamMgr.TeamOf(staff);
        bool hasRival = team?.Members.Any(other => staff.Rivals.Contains(other.Id)) == true;
        var financePhase = HasIndustryCampaign ? GetCompanyFinance()?.Phase : null;
        var pressures = F19Pressure(staff.Salary, marketPay, _victoryMgr.WagesDue > 0, PlayerTalentCovenant(staff) is { Until: < 0 },
            staff.Fatigue, sick, hr.MonthsWithoutResults, staff.Ambition >= 70,
            staff.CrowdedWorkdaysThisMonth > 0, hasRival, financePhase, Defaults > 0,
            TalentHr.LeanManagement && TalentHeadcount >= 40 && staff.Talent.Grade >= 4);
        if (HasIndustryCampaign && hr.MonthsWithoutResults >= 6 &&
            CareerEmployerOpportunity(null, AutomationTalentDomain(staff)) >= .75) pressures.Career = Math.Max(0, pressures.Career - 2);
        (hr.PayPressure, hr.FatiguePressure, hr.CareerPressure, hr.WorkplacePressure) = pressures;
        staff.ChangeDepartureIntent(F19IntentDelta(pressures));

        if (staff.DepartureIntent < TalentHrRules.ConsiderAt || staff.RaiseProtectionActive(GameMonth))
        {
            if (hr.ReviewSince >= 0 && staff.PendingRaise is { } quote &&
                (quote.Reasons & (PayReason.Training | PayReason.Rival)) == 0) staff.PendingRaise = null;
            if (hr.ReviewSince >= 0) ResolveInboxItem(InboxEventKind.TalentDepartureIntent, staff.Id.ToString());
            hr.ReviewSince = -1;
            return;
        }
        if (hr.ReviewSince < 0)
        {
            hr.ReviewSince = GameMonth;
            RecordInboxItem(InboxEventKind.TalentDepartureIntent, staff.Id.ToString(), staff.DisplayName);
        }
        if (staff.LastPayProposalMonth < hr.ReviewSince)
            OfferStaffRetention(staff, PayReason.Morale);
    }

    private void SettleTalentAiResignations()
    {
        if (!HasIndustryCampaign || !ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSatisfaction)) return;
        var rng = IndustryReplay.For("talent-ai-resignation");
        foreach (var studio in _competitor.OperatingStudios.OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            int companyId = CompetitorCompanyId(studio.Name);
            var phase = companyId > 0 ? GetCompanyFinance(companyId)?.Phase : null;
#if DEBUG
            bool trace = TraceQaFounderDeparture(companyId);
            if (trace) {
                var payroll = studio.Payroll;
                var wages = studio.CashCompany?.CashBook?.Vouchers
                    .Where(v => v.Month == GameMonth && v.Kind == StudioCashKind.Payroll && v.Source == IndustryReplay.StudioKey("salary")).ToArray();
                GD.Print("ECO_FOUNDER_DEPARTURE " + System.Text.Json.JsonSerializer.Serialize(new {
                    month = GameMonth, companyId, stage = "payroll", phase = phase?.ToString(),
                    staff = studio.EmployeeCount, wallet = studio.Wallet.Available, billedMonth = payroll?.BilledMonth,
                    fatigue = payroll?.F19Fatigue, unpaidWages = payroll?.WageBalance, unpaidRent = payroll?.RentBalance, vouchers = wages,
                    contracts = payroll?.Contracts.Where(c => c.Source == MarketContract(1803)).ToArray(),
                    pendingTitles = _competitor.UpcomingReleases.Where(row => row.studio == studio).Select(row => new {
                        row.game.WorkSerial, row.game.ReleaseMonth, row.monthsUntil,
                        work = row.game.Production?.FinishedWork, requiredWork = row.game.Production?.RequiredWork
                    }).ToArray(),
                    releasedTitles = studio.Releases.Select(title => new { title.WorkSerial, title.ReleaseMonth }).ToArray()
                }));
            }
#endif
            bool retained = false;
            bool? crowded = null;
            var roster = Recruitment.Roster(studio.Name);
            if (roster.Count == 0) continue;
            double wageIndex = CurrentRegionalWageIndex(StudioOfficeRegion(studio) ?? HomeRegion);
            string covenantRegion = TalentEmployerRegion(studio.Name);
            foreach (var staff in roster.OrderBy(e => e.Id).ToArray())
            {
                int results = (int)Math.Min(int.MaxValue, (long)studio.Releases.Count + staff.F19ResearchProjects);
                int drought = results == staff.LastResultCount ? staff.MonthsWithoutResults + 1 : 0;
                int market = MarketWageAtIndex(staff, wageIndex);
                var pressures = F19Pressure(staff.Salary, market,
                    studio.Payroll?.WageBalance > 0, IncumbentCovenant(staff, studio.Name, covenantRegion) is { Until: < 0 }, studio.Payroll?.F19Fatigue ?? 0,
                    studio.Payroll?.F19Fatigue >= StaffPolicy.Current.ChronicFatigueLevel, drought, staff.Rank >= 12,
                    crowded ??= F19RivalCrowded(studio), false, phase, false, false);
                if (drought >= 6 && CareerEmployerOpportunity(studio, staff.Domain) >= .75) pressures.Career = Math.Max(0, pressures.Career - 2);
                float satisfaction = Math.Clamp(staff.Satisfaction - F19IntentDelta(pressures), 0, 100);
                int review = 100 - satisfaction < TalentHrRules.ConsiderAt || GameMonth < staff.RaiseProtectedUntil ? -1 :
                    staff.ReviewSince < 0 ? GameMonth : staff.ReviewSince;
                var next = staff with { Satisfaction = satisfaction, ReviewSince = review, MonthsWithoutResults = drought, LastResultCount = results };
                Recruitment.UpdateIncumbent(studio.Name, next);
                if (review < 0 || GameMonth < review + TalentHrRules.DecisionMonths &&
                    rng.NextDouble() >= TalentHrRules.ResignationChance(100 - satisfaction)) {
#if DEBUG
                    if (trace && staff.Id == 1803) TraceDecision("stayed");
#endif
                    continue;
                }
                if (!retained && TryFundRivalRetention(studio, next, market)) {
#if DEBUG
                    if (trace && staff.Id == 1803) TraceDecision("retained");
#endif
                    retained = true;
                    continue;
                }
                // Voluntary exit is not a directed transfer: an independent AI firm may lose its last seat.
                if (Recruitment.ResignIncumbent(studio.Name, staff.Id, TalentReleaseMonth,
                    p => ReleaseMarketSeat(studio, p, allowLastSeat: !ControlsCorporateStudio(studio)))) {
                    RemoveDepartedMarketProfile(studio, staff);
                    RefreshMarketEmployment(studio);
                    crowded = null;
#if DEBUG
                    if (trace && staff.Id == 1803) TraceDecision("voluntary_exit");
#endif
                }
#if DEBUG
                else if (trace && staff.Id == 1803) TraceDecision("release_rejected");

                void TraceDecision(string stage) => GD.Print("ECO_FOUNDER_DEPARTURE " + System.Text.Json.JsonSerializer.Serialize(new {
                    month = GameMonth, companyId, stage, personId = staff.Id, contract = staff.Contract,
                    staff.Salary, market, previousSatisfaction = staff.Satisfaction, satisfaction, review, drought,
                    pressures.Pay, pressures.Fatigue, pressures.Career, pressures.Workplace,
                    unpaidWages = studio.Payroll?.WageBalance, headcount = studio.EmployeeCount, availableMonth = TalentReleaseMonth
                }));
#endif
            }
        }
    }

#if DEBUG
    private bool TraceQaFounderDeparture(int companyId) => companyId == 100 && GameMonth is >= 9 and <= 24 &&
        SteamManager.QaIsolationActive && OS.GetEnvironment("GDT_QA_FOUNDER_DEPARTURE") == "1";
#endif

    private void SettleTalentResignations()
    {
        if (!HasIndustryCampaign) SettleTalentShareRegister();
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSatisfaction)) return;
        var rng = IndustryReplay.For("talent-resignation");
        foreach (var staff in _empMgr.Employees.OrderBy(e => e.Id).ToArray())
        {
            if (_gameOver) return;
            if (!staff.CanLeaveVoluntarily || !_empMgr.Employees.Contains(staff) || staff.IsRetirementDue(GameMonth) ||
                staff.ConsideringOffer || staff.RaiseProtectionActive(GameMonth) || staff.Hr.ReviewSince < 0 || staff.Hr.ReviewSince >= GameMonth ||
                staff.DepartureIntent < TalentHrRules.ConsiderAt) continue;
            if (GameMonth >= staff.Hr.ReviewSince + TalentHrRules.DecisionMonths ||
                rng.NextDouble() < TalentHrRules.ResignationChance(staff.DepartureIntent))
                _empMgr.FireEmployee(staff);
        }
    }

    internal Employee[] TalentDepartureFollowers(Employee staff)
    {
        if (staff.Talent.Grade < 4 || !IsTalentStar(staff)) return Array.Empty<Employee>();
        var rng = IndustryReplay.For("talent-group-departure");
        // The legacy relationship list stores friends rather than exact affinity values.
        return _empMgr.Employees.Where(other => other != staff && other.CanLeaveVoluntarily &&
            !other.IsRetirementDue(GameMonth) && other.MonthsEmployed >= 3 && !other.RaiseProtectionActive(GameMonth) &&
            staff.Friends.Contains(other.Id) && StaffTeamOf(staff) is { } team && StaffTeamOf(other) == team &&
            other.DepartureIntent >= TalentHrRules.ConsiderAt).OrderBy(other => other.Id)
            .Where(_ => rng.NextDouble() < .50).ToArray();
    }

    private bool GrantTalentEquity(Employee employee, double percent)
    {
        if (employee == null || employee.IsFounder || !_empMgr.Employees.Contains(employee) || _gameOver || ModDecisionReadOnly ||
            !double.IsFinite(percent) || percent is < 1 or > 10) return false;
        int year = CalendarYearAt(GameMonth);
        var awards = TalentHr.EquityAwards;
        if (awards.Any(a => a.Person == employee.Id && a.Left < 0 && a.VestingElapsed(GameMonth) < TalentHrRules.EquityVestingMonths) ||
            awards.Where(a => CalendarYearAt(a.Month) == year).Sum(a => (decimal)a.Percent) + (decimal)percent > 10m) return false;
        int promised = CompanyFinanceRules.NewShares(IssuerShares, percent / 100d);
        if (promised == 0) return false;
        awards.Add(new(employee.Id, GameMonth, percent) { PromisedShares = promised });
        employee.ChangeDepartureIntent(-TalentHrRules.EquityRelief(employee.Ambition));
        return true;
    }

    internal void CloseTalentEquity(Employee employee)
    {
        var awards = TalentHr.EquityAwards;
        bool changed = false;
        for (int i = 0; i < awards.Count; i++)
        {
            if (awards[i].Person != employee.Id || awards[i].Left >= 0) continue;
            awards[i] = awards[i] with { Left = GameMonth };
            changed = true;
        }
        if (changed) SettleTalentShareRegister();
    }

    internal static bool IsTalentStar(Employee employee) => employee.IsLegendary || employee.SuccessStreak >= StaffPolicy.Current.SuccessesForAmbition;
}

public partial class IndustryCampaignData
{
    public TalentCompanyHr Hr { get; set; } = new();
}
