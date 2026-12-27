using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record IndustryPoachingOrder(int SignedMonth, int EmployeeId, int CompanyId, string Studio,
    float Offer, int Countdown, int RetentionDue = -1);

// The payroll contract is the live roster key. Retain the person behind that contract across saves.
public sealed record IndustryPoachedStaff(string Studio, string Contract, JsonElement Person)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[] AttestedTechnologies { get; init; }
}

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IndustryPoachedStaff> PoachedStaff { get; set; }

    public IndustryPoachingOrder PoachingOrder { get; set; }
}

public partial class GameManager
{
    private readonly record struct PoachingTargetSnapshot(int Id, float MarketOffer);
    private readonly record struct PoachingBidderSnapshot(int Id, string Name, float Cash);

    private void PlanIndustryPoachingOrder()
    {
        if (Industry.PoachingOrder != null) return;
        if (IndustryEmployerPolicies) {
            if (GameMonth % 3 != 0 || ReadIndustryFlight() is not {} flight) return;
            if (_empMgr.Employees.Find(e => e.Id == flight.EmployeeId)?.RaiseProtectionActive(GameMonth) != false) return;
            int id = CompetitorCompanyId(flight.Rival);
            if (id > 0) Industry.PoachingOrder = new(GameMonth, flight.EmployeeId, id, flight.Rival, flight.Offer, 0, flight.DueMonth);
            return;
        }
        int seed = MarketRivals.Seed;
        int month = GameMonth;
        if (RivalDraw(seed, month, "studio-poaching", 100) >= 30) return;
        var bidders = CapturePoachingBidders().OrderBy(static bidder => bidder.Id).ToArray();
        if (bidders.Length == 0) return;
        var bidder = bidders[RivalDraw(seed, month, "studio-poaching/bidder", bidders.Length)];
        var candidate = CapturePoachingTarget(bidder.Name);
        if (candidate is not {} target) return;
        float offer = target.MarketOffer;
        if (bidder.Cash >= offer * .3f) Industry.PoachingOrder = new(month, target.Id, bidder.Id, bidder.Name,
            offer, 1 + RivalDraw(seed, month, "studio-poaching/deadline", 4));
    }

    private PoachingTargetSnapshot? CapturePoachingTarget(string bidder)
    {
        var target = RankedPoachingTargets(_empMgr.Employees.Where(CanPoachTalent), bidder, GameMonth).FirstOrDefault();
        return target == null ? null : new(target.Id, MarketPoachingOffer(target));
    }

    private IEnumerable<PoachingBidderSnapshot> CapturePoachingBidders()
    {
        foreach (var studio in _competitor.OperatingStudios) {
            float cash = studio.Money;
            if (cash > 50000 && CanPlanIndustryStudioActions(studio)) {
                string name = studio.Name;
                int id = CompetitorCompanyId(name);
                if (id > 0) yield return new(id, name, cash);
            }
        }
    }

    private void ApplyIndustryPoachingOrder()
    {
        if (Industry.PoachingOrder is not {} order || order.SignedMonth >= GameMonth) return;
        Industry.PoachingOrder = null;
        if (order.SignedMonth != GameMonth - 1 || RivalStudio(order.Studio) is not {} studio ||
            !CanApplyIndustryStudioAction(studio, order.CompanyId) || PoolBarsDirectedSolicitation(studio.Name, TalentMarket.Player) ||
            _empMgr.Employees.Find(e => e.Id == order.EmployeeId) is not { CanLeaveVoluntarily: true, ConsideringOffer: false, PendingRaise: null } target ||
            !target.CanReceivePoachingOffer(GameMonth) || target.Salary >= order.Offer) return;
        if (order.RetentionDue >= 0) {
            if (!IndustryEmployerPolicies || Gov.Flight != null || GameMonth - Gov.LastFlightMonth < 9) return;
            Gov.LastFlightMonth = GameMonth;
            Gov.Flight = new(target.Id, GameMonth, order.RetentionDue, studio.Name, order.Offer);
            return;
        }
        if (IndustryEmployerPolicies || studio.Money <= 50000 || studio.Money < order.Offer * .3f) return;
        studio.PostCash(-(order.Offer * .1f), StudioCashKind.Payroll, "signing-deposit");
        target.ConsideringOffer = true;
        target.OfferAmount = order.Offer;
        target.OfferCountdown = order.Countdown;
        target.TargetCompanyName = studio.Name;
        ShowToast("🔍", Loc.TrF("interface.employee.poach", target.DisplayName, studio.Name), new Godot.Color(.9f, .5f, .1f));
    }

    private bool TrySettleIndustryPoachingDeparture(Employee employee, AIStudio buyer, string expectedStudio, float salary, float deposit)
    {
        if (!HasIndustryCampaign || buyer == null || !buyer.IsOperating || buyer.IsAcquired ||
            !ReferenceEquals(buyer, RivalStudio(expectedStudio)) || PoolBarsDirectedSolicitation(buyer.Name, TalentMarket.Player) || !float.IsFinite(salary) || salary <= 0 ||
            !float.IsFinite(deposit) || deposit < 0) return false;

        var scientist = MarketRivals.Scientists.Find(s => s.Employer == RivalPlayer && s.EmployeeId == employee.Id);
        string contract = scientist == null ? FormattableString.Invariant($"poached/{employee.Id}") : "scientist/" + scientist.Name;
        var department = StaffDepartment(employee);
        using var saved = JsonDocument.Parse(SerializeEmp(employee));
        var person = DeserializeEmp(saved.RootElement);
        person.Salary = salary;
        person.TeamName = null;
        person.IsCaptain = false;
        person.MonthsEmployed = 0;
        person.TrainingRepaymentAmount = 0;
        person.TrainingServiceUntilMonth = -1;
        person.Friends.Clear();
        person.Rivals.Clear();
        person.Hr.ReviewSince = -1;
        person.Hr.IsSupervisor = false;
        person.PendingRaise = null;
        person.ConsideringOffer = false;
        person.OfferAmount = 0;
        person.OfferCountdown = 0;
        person.TargetCompanyName = null;
        using var clean = JsonDocument.Parse(SerializeEmp(person));
        var staff = new IndustryPoachedStaff(buyer.Name, contract, clean.RootElement.Clone()) {
            AttestedTechnologies = ObservedEmployeeProcessTechnology(employee.Id) is {} technology ? [technology] : null
        };
        float fee = scientist == null ? EmployeeManager.GetHireCost(employee.GetHighestLevel()) : ScientistSigningFee(true, false);
        double penalty = TalentCompetitionPenalty(employee, buyer.Name);
        int searchFee = TalentMarket.SuccessFee(employee.Hr.OutsideSearchWage);
        int compensation = employee.TrainingCompensation(GameMonth);
        decimal balance = (decimal)Math.Max(0d, fee - (double)deposit);
        double total = (double)(balance + compensation) + penalty + searchFee;

        if (!_empMgr.TransferEmployee(employee, () => {
            if (employee.IsRetirementDue(GameMonth) || !buyer.IsOperating || buyer.IsAcquired ||
                !ReferenceEquals(buyer, RivalStudio(expectedStudio)) || !TryBookStudioHire(buyer, 1, total, buyer.QuotedSalary(salary, department)))
                return false;
            buyer.PostCash(-(double)balance, StudioCashKind.Payroll, "recruit/" + employee.Id, exact: -balance);
            if (searchFee > 0) PayRivalMarketFee(buyer, searchFee);
            if (compensation > 0) {
                buyer.PostCash(-compensation, StudioCashKind.Payroll, "training-repayment/" + employee.Id, exact: -compensation);
                _res.EarnMoney(compensation, "staff.training_repayment", employee.DisplayName);
            }
            if (penalty > 0) {
                buyer.PostCash(-penalty, StudioCashKind.Payroll, "non-compete/" + employee.Id);
                CreditTalentReleaseFee(PlayerTalentCovenant(employee).Employer, penalty);
            }
            buyer.SignStaff(contract, salary, department);
            return true;
        })) return false;

        person.Hr.NonCompete = penalty > 0 ? null : CovenantForDeparture(PlayerTalentCovenant(employee), TalentMarket.Player, GameMonth);
        person.Hr.NonCompeteUntil = -1;
        person.Hr.NonCompeteSalary = 0;
        person.Hr.OutsideSearchWage = 0;
        using var updated = JsonDocument.Parse(SerializeEmp(person));
        (Industry.PoachedStaff ??= new()).RemoveAll(row => row.Studio == buyer.Name && row.Contract == contract);
        Industry.PoachedStaff.Add(staff with { Person = updated.RootElement.Clone() });
        RegisterPoachedTalent(buyer.Name, person, contract);
        Recruitment.RecordWage(AutomationTalentDomain(person), person.Talent.Rank, GameMonth, (int)Math.Min(int.MaxValue, salary),
            CurrentRegionalWageIndex(StudioOfficeRegion(buyer) ?? HomeRegion));
        if (scientist != null) {
            scientist.Employer = buyer.Name;
            scientist.EmployeeId = 0;
            scientist.DepartedEmployeeId = 0;
            scientist.AppointmentDue = -1;
            scientist.Recruiter = "";
        }
        if (Gov.Flight?.EmployeeId == employee.Id) Gov.Flight = null;
        if (Industry.PoachingOrder?.EmployeeId == employee.Id) Industry.PoachingOrder = null;
        Gov.EliteService.Remove(employee.Id);
        MarketRivals.ProcessStaff.Remove(employee.Id);
        SettlePoachingResearch(PlayerTechCompany, RivalTechCompany(buyer.Name), employee);
        if (employee.IsLegendary) _competitor.AnnounceDefection(employee, buyer);
        return true;
    }

    private string ObservedEmployeeProcessTechnology(int employee)
    {
        if (!MarketRivals.ProcessStaff.TryGetValue(employee, out var process) || process.Buyer.Length != 0) return null;
        int mask = HardwareEngineeringBalance.DefaultMaskIndex(process.Node);
        int nm = (int)HardwareEngineeringBalance.At("nodeNm", mask);
        string tech = FormattableString.Invariant($"process.{nm}nm");
        return WorldTechnology.IsAvailable(tech) && WorldTechnology.CanUse(PlayerTechCompany, tech) ? tech : null;
    }

    private Employee PrepareIndustryScientistHire(IndustryRivalScientist scientist, string former)
    {
        string contract = "scientist/" + scientist.Name;
        var incumbent = former.Length == 0 ? Recruitment.FindApplicant(scientist.MarketPersonId) :
            Recruitment.Roster(former).FirstOrDefault(p => p.Contract == contract);
        if (incumbent?.EmployeeSnapshot != null) {
            var hire = MarketEmployee(incumbent);
            hire.MonthsEmployed = 0;
            hire.Hr.Career = (incumbent.Career ?? CareerExperience.Empty).Join(TalentMarket.Player, HomeRegion, GameMonth);
            return hire;
        }
        if (RivalStudio(former)?.Payroll?.Contracts.Any(c => c.Source == contract) == true &&
            Industry.PoachedStaff?.Find(row => row.Studio == former && row.Contract == contract) is {} staff)
            return DeserializeEmp(staff.Person);
        var candidate = ScientistEmployee(scientist);
        if (incumbent != null) {
            candidate.Hr.MarketPersonId = incumbent.Id;
            candidate.Hr.Career = (incumbent.Career ?? CareerExperience.Empty).Join(TalentMarket.Player, HomeRegion, GameMonth);
            if (incumbent.ResearchAccess is {} known) (candidate.Hr.ResearchAccess ??= new()).UnionWith(known);
        }
        return candidate;
    }

    private void SettleIndustryScientistDeparture(string former, IndustryRivalScientist scientist, Employee hire)
    {
        if (RivalStudio(former) is not {} source) return;
        source.ReleaseScientist(scientist.Name);
        string contract = "scientist/" + scientist.Name;
        if (Recruitment.Roster(former).FirstOrDefault(p => p.Contract == contract) is {} incumbent)
            Recruitment.TakeIncumbent(former, incumbent.Id);
        Industry.PoachedStaff?.RemoveAll(row => row.Studio == former && row.Contract == contract);
        if (Industry.PoachedStaff?.Count == 0) Industry.PoachedStaff = null;
        CreditPoachedResearch(former, hire);
    }

    private static void ValidateIndustryPoachingOrder(IndustryCampaignData state)
    {
        if (state.PoachedStaff is {} staff) {
            var keys = new HashSet<(string Studio, string Contract)>();
            foreach (var row in staff) {
                if (row == null || string.IsNullOrWhiteSpace(row.Studio) || string.IsNullOrWhiteSpace(row.Contract) ||
                    !(row.Contract.StartsWith("poached/", StringComparison.Ordinal) || row.Contract.StartsWith("scientist/", StringComparison.Ordinal)) ||
                    row.Person.ValueKind != JsonValueKind.Object || !keys.Add((row.Studio, row.Contract)) ||
                    row.AttestedTechnologies is {} known && (known.Length == 0 || known.Any(string.IsNullOrWhiteSpace) ||
                        known.Distinct(StringComparer.Ordinal).Count() != known.Length))
                    throw new JsonException("Invalid poached staff roster");
                var person = DeserializeEmp(row.Person);
                if (person.Id <= 1 || !float.IsFinite(person.Salary) || person.Salary <= 0 ||
                    person.IsCaptain || !string.IsNullOrEmpty(person.TeamName) || person.PendingRaise != null || person.ConsideringOffer)
                    throw new JsonException("Invalid poached staff profile");
            }
        }
        if (state.PoachingOrder is not {} order) return;
        if (order.SignedMonth != state.LastMonth || order.EmployeeId <= 0 || order.CompanyId <= 0 || string.IsNullOrEmpty(order.Studio) ||
            !float.IsFinite(order.Offer) || order.Offer <= 0 ||
            (order.RetentionDue == -1 ? order.Countdown is < 1 or > 4 :
                order.Countdown != 0 || order.RetentionDue - order.SignedMonth is not (6 or 9 or 12)))
            throw new JsonException("Invalid queued poaching order");
    }
}
