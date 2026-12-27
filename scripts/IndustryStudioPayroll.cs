using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// Only salaries with a known contract need a row. Unranked legacy staff use the
// player's unranked employee default. No migration posts cash or draws a recruit.
public sealed record StudioEmployment(string Source, float Salary, int Count, IndustryDepartment Department, string Region = null);
public sealed class StudioPayroll
{
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal List<StudioOfficeLease> Offices { get; set; }
    public List<StudioEmployment> Contracts { get; set; } = new();
    public List<StudioEmployment> RegionalStaff { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long PoachedSeatSerial { get; set; }
    public int BilledMonth { get; set; } = -1;
    public decimal AdministrationDue { get; set; }
    public decimal F19SocialInsuranceDue { get; set; }
    public int F19Fatigue { get; set; }
    // Keep the existing save keys and public projections; settlement retains fractional arrears.
    [JsonInclude, JsonPropertyName("WagesDue")] internal decimal WageBalance { get; set; }
    [JsonIgnore] public float WagesDue { get => (float)WageBalance; set => WageBalance = (decimal)(double)value; }
    [JsonInclude, JsonPropertyName("RentDue")] internal decimal RentBalance { get; set; }
    [JsonIgnore] public float RentDue { get => (float)RentBalance; set => RentBalance = (decimal)(double)value; }
    public int RegionalPaidMonth { get; set; } = -1;
    public float RegionalPrepaid { get; set; }
    public IndustryPolicy[] DepartmentPolicies { get; set; }
    public float QuarterCosts { get; set; }
    public int QuarterBills { get; set; }

    internal void Validate(int headcount)
    {
        if (Offices != null && (Offices.Any(l => l == null || l.Units <= 0 || l.SignedMonth < 0 || !Enum.IsDefined(l.Tier) || l.Unpaid < 0 ||
            l.Region != null && EconomicRegionCatalog.LegacyId(l.Region) == null ||
            l.RentPerUnit is < 0 or > int.MaxValue || l.MoveCostPerUnit is < 0 or > int.MaxValue) ||
            Offices.Sum(l => l.Unpaid) > RentBalance || Offices.Where(l => l.Tier == HouseTier.Garage).Sum(l => (long)l.Units) > 1))
            throw new JsonException("Invalid studio office lease");
        if (PoachedSeatSerial < 0 || Contracts == null || RegionalStaff == null || Contracts.Concat(RegionalStaff).Any(c => c == null || string.IsNullOrEmpty(c.Source) || c.Count <= 0 ||
            !float.IsFinite(c.Salary) || c.Salary < 0 || !Enum.IsDefined(c.Department)) || Contracts.Sum(c => (long)c.Count) > headcount ||
            DepartmentPolicies != null && (DepartmentPolicies.Length != 3 || DepartmentPolicies.Any(p => !Enum.IsDefined(p))) ||
            RegionalPaidMonth < -1 || RegionalPrepaid < 0 || !float.IsFinite(RegionalPrepaid) || BilledMonth < -1 || QuarterBills is < 0 or > 3 || AdministrationDue < 0 || F19SocialInsuranceDue < 0 || F19Fatigue is < 0 or > 100 || WagesDue < 0 || RentDue < 0 || QuarterCosts < 0 ||
            !float.IsFinite(WagesDue + RentDue + QuarterCosts)) throw new JsonException("Invalid competitor payroll");
    }

    internal void Trim(int count)
    {
        int excess = Contracts.Sum(c => c.Count) - count;
        for (int i = Contracts.Count - 1; excess > 0 && i >= 0; i--) {
            var row = Contracts[i];
            int removed = Math.Min(row.Count, excess);
            if (removed == row.Count) Contracts.RemoveAt(i);
            else Contracts[i] = row with { Count = row.Count - removed };
            excess -= removed;
        }
    }
}

public partial class AIStudio
{
    internal StudioPayroll Payroll { get; set; }
    private int employeeCount = 5;
    internal static readonly float UnrankedSalary = new Employee().Salary;
    internal float MonthlyStaffCost => ContractWages() + OfficeRent + ((CashManager ?? Services.GameManager) is { } game
        ? (float)game.F19RivalSocialInsurance(this, game.GameMonth) : 0);
    internal float SeniorPayrollDue => (Payroll?.WagesDue ?? 0) + (Payroll?.RentDue ?? 0) + (float)((Payroll?.F19SocialInsuranceDue ?? 0));
    internal float StaffPayable => SeniorPayrollDue + (float)(Payroll?.AdministrationDue ?? 0);
    private static readonly IndustryPolicy[] InitialPolicies = new IndustryGovernanceState().Policies;
    private bool? Premium(IndustryDepartment dept) => Payroll?.DepartmentPolicies is {} policies
        ? IndustryLeadershipAxes.FromLegacy(policies[(int)dept]).PremiumPay
        : IsListed || FundedByPlayer ? IndustryLeadershipAxes.FromLegacy(InitialPolicies[0]).PremiumPay : null;
    internal float QuotedSalary(float salary, IndustryDepartment department) => GameManager.ContractPay(salary, Premium(department));
    internal float ContractWages() => ContractWages(EmployeeCount);
    internal float ContractWages(int retained, Func<float, string, double> perSeat = null) =>
        (float)SumContractWages(retained, (wage, region, _, count) => count * (perSeat?.Invoke(wage, region) ?? wage));

    private double SumContractWages(int retained, Func<float, string, string, int, double> seatsCost)
    {
        int unranked = retained;
        double cost = 0;
        if (Payroll != null) foreach (var c in Payroll.Contracts) {
            int seats = Math.Min(c.Count, unranked);
            unranked -= seats;
            cost += seatsCost(GameManager.ContractPay(c.Salary, c.Source.StartsWith("regional/", StringComparison.Ordinal) ?
                null : Premium(c.Department)), c.Region, c.Source, seats);
        }
        if (Payroll != null) foreach (var band in Payroll.RegionalStaff) {
            int seats = Math.Min(unranked, band.Count);
            cost += seatsCost(band.Salary, band.Region, null, seats);
            unranked -= seats;
        }
        float market = Services.GameManager?.RivalRegionalStartingPay(this) ?? UnrankedSalary;
        return cost + seatsCost(GameManager.ContractPay(market, Premium(IndustryDepartment.Production)), null, null, unranked);
    }

    internal void SignStaff(string source, float salary, IndustryDepartment department, int count = 1)
    {
        if (count <= 0 || !float.IsFinite(salary) || salary < 0) throw new ArgumentOutOfRangeException(nameof(salary));
        int total = checked(EmployeeCount + count);
        RegisterStaffContract(source, salary, department, count);
        EmployeeCount = total;
    }

    internal void RegisterStaffContract(string source, float salary, IndustryDepartment department, int count)
    {
        Payroll ??= new();
        int i = Payroll.Contracts.FindIndex(c => c.Source == source && c.Salary == salary && c.Department == department);
        if (i < 0) Payroll.Contracts.Add(new(source, salary, count, department));
        else Payroll.Contracts[i] = Payroll.Contracts[i] with { Count = Payroll.Contracts[i].Count + count };
    }

    internal void ReleaseStaffSeat(List<StudioEmployment> rows, int index)
    {
        if (rows != null)
        {
            var row = rows[index];
            if (row.Count == 1) rows.RemoveAt(index);
            else rows[index] = row with { Count = row.Count - 1 };
        }
        EmployeeCount--;
    }

    internal void ReleaseScientist(string name)
    {
        var rows = Payroll?.Contracts;
        int index = rows?.FindIndex(c => c.Source == "scientist/" + name) ?? -1;
        if (index >= 0) {
            var row = rows[index];
            if (row.Count == 1) rows.RemoveAt(index);
            else rows[index] = row with { Count = row.Count - 1 };
        }
        EmployeeCount = Math.Max(1, EmployeeCount - 1);
    }

    internal static double RivalScheduledWorkHours(int presentStaff, int activeProjects, bool regularFirstTitle)
    {
        var policy = StaffPolicy.Current;
        if (regularFirstTitle) return policy.RegularWorkHoursPerDay;
        double load = activeProjects * (double)F19Payroll.Rules.RivalStaffPerProject / Math.Max(1, presentStaff);
        return policy.RegularWorkHoursPerDay * Math.Clamp(load, 1, policy.CrunchWorkHoursMultiplier);
    }

    private (float Wages, double Insurance, bool Crunch) CalculateStaffBill(GameManager game, int month, int activeProjects)
    {
        var trainees = game?.F19RivalTrainees(this) ?? [];
        var signedLeave = trainees.Select(p => p.Contract ?? GameManager.MarketContract(p.Id))
            .Where(source => Payroll?.Contracts.Any(c => c.Source == source) == true).GroupBy(source => source)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        int implicitLeave = trainees.Length - signedLeave.Values.Sum();
        var policy = StaffPolicy.Current;
        int present = Math.Max(0, EmployeeCount - trainees.Length);
        bool regularFirstTitle = game?.EcoGameStartupUsesRegularHours(this, activeProjects) == true;
        double scheduled = RivalScheduledWorkHours(present, activeProjects, regularFirstTitle);
        double insuranceTotal = 0;
        string home = game?.StudioOfficeRegion(this) ?? game?.HomeRegion;
        float wages = (float)SumContractWages(EmployeeCount, (wage, region, source, count) =>
        {
            int away = Math.Min(count, source == null ? implicitLeave : signedLeave.GetValueOrDefault(source));
            if (source == null) implicitLeave -= away;
            else if (away > 0) signedLeave[source] -= away;
            double overtime = F19Payroll.OvertimePay(wage, policy.RegularWorkHoursPerDay, scheduled, 1);
            if (game != null)
                insuranceTotal += away * game.F19SocialInsurance(wage, region ?? home, month) +
                    (count - away) * game.F19SocialInsurance(wage + overtime, region ?? home, month);
            return count * wage + (count - away) * overtime;
        });
        return (wages, insuranceTotal, present > 0 && scheduled > policy.RegularWorkHoursPerDay);
    }

    private decimal UnpaidStaffWages(float wages, int month) =>
        (decimal)(double)Math.Max(0, wages - (Payroll?.RegionalPaidMonth == month ? Payroll.RegionalPrepaid : 0));

    internal (decimal Wages, decimal SocialInsurance) QuoteUnbilledStaff(GameManager game, int month, int activeProjects)
    {
        if (Payroll?.BilledMonth >= month) return default;
        var (wages, insurance, _) = CalculateStaffBill(game, month, activeProjects);
        return (UnpaidStaffWages(wages, month), (decimal)insurance);
    }

    internal float BillStaff(int month, int activeProjects = 0)
    {
        Payroll ??= new();
        if (Payroll.BilledMonth >= month) return 0;
        var (wages, insuranceTotal, crunch) = CalculateStaffBill(CashManager ?? Services.GameManager, month, activeProjects);
        float rent = OfficeRent;
        int fatigue = F19Payroll.Rules.RivalFatiguePerCrunch;
        Payroll.F19Fatigue = Math.Clamp(Payroll.F19Fatigue + (crunch ? fatigue : -fatigue), 0, 100);
        decimal insurance = (decimal)insuranceTotal;
        Payroll.F19SocialInsuranceDue += insurance;
        if (Payroll.Offices != null) foreach (var lease in Payroll.Offices) {
            lease.Unpaid += lease.ExactRent;
            Payroll.RentBalance += lease.ExactRent;
        }
        Payroll.BilledMonth = month;
        Payroll.QuarterBills++;
        decimal administration = (CashManager ?? Services.GameManager)?.AccrueRivalCompanyAdministration(this, month) ?? 0;
        Payroll.AdministrationDue += administration;
        Payroll.QuarterCosts += wages + rent + (float)(administration + insurance);
        Payroll.WageBalance += UnpaidStaffWages(wages, month);
        Payroll.RegionalPrepaid = 0;
        return PayStaffArrears();
    }

    internal float PayStaffArrears()
    {
        if (Payroll == null) return 0;
        decimal wages = Math.Min(Wallet.Available, Payroll.WageBalance);
        PostCash(-(double)wages, StudioCashKind.Payroll, "salary", exact: -wages);
        Payroll.WageBalance -= wages;
        decimal rent = Math.Min(Wallet.Available, Payroll.RentBalance);
        PostCash(-(double)rent, StudioCashKind.Expense, "rent", exact: -rent);
        if (rent > 0 && Payroll.Offices is {} leases) {
            // Old rent balances have no location. Pay that balance first without inventing a regional voucher.
            decimal assigned = leases.Sum(l => l.Unpaid);
            decimal unlocated = Payroll.RentBalance - assigned;
            decimal remaining = Math.Max(0, rent - unlocated);
            foreach (var lease in leases) {
                if (remaining <= 0) break;
                decimal paid = Math.Min(remaining, lease.Unpaid);
                if (paid == 0) continue;
                (CashManager ?? Services.GameManager)?.PostStudioLeasePayment(this, lease, paid);
                lease.Unpaid -= paid;
                remaining -= paid;
            }
        }
        Payroll.RentBalance -= rent;
        decimal insurance = Math.Min(Wallet.Available, Payroll.F19SocialInsuranceDue);
        PostCash(-(double)insurance, StudioCashKind.Expense, "salary", exact: -insurance);
        Payroll.F19SocialInsuranceDue -= insurance;
        return (float)wages;
    }

    internal void PayStudioAdministration()
    {
        if (Payroll?.AdministrationDue is not > 0) return;
        decimal administration = Math.Min(Wallet.Available, Payroll.AdministrationDue);
        if (administration <= 0) return;
        PostCash(-(double)administration, StudioCashKind.Expense, "company_administration", exact: -administration);
        Payroll.AdministrationDue -= administration;
    }

    internal float CloseStaffQuarter()
    {
        // The old quarter charged 3,000 wages + 1,000 facilities per head.
        // Only the unobserved part of a quarter straddling a legacy save uses that basis.
        if (Payroll == null) return EmployeeCount * 12000f;
        float costs = Payroll.QuarterCosts + (3 - Payroll.QuarterBills) * EmployeeCount * 4000f;
        Payroll.QuarterBills = 0;
        Payroll.QuarterCosts = 0;
        return costs;
    }
}

public partial class GameManager
{
    // Current roster snapshot; returns only the wages and insurance that have not yet been billed.
    internal (decimal Wages, decimal SocialInsurance) QuoteUnbilledRivalPayroll(AIStudio studio, int month)
    {
        if (studio.Payroll?.BilledMonth >= month) return default;
        int titles = _competitor?.UpcomingReleases.Count(row => row.studio == studio && row.monthsUntil > 0) ?? 0;
        string company = CompetitorAI.IndustryStudioId(studio);
        int research = _rivalProductResearch.Active.Count(project => project.CompanyId == company &&
            project.CompletedPersonMonths < project.RequiredPersonMonths);
        return studio.QuoteUnbilledStaff(this, month, titles + research);
    }

    // Re-read staff actually assigned to the company's divisions at the month boundary.
    // Named contracts and signed pool hires already occupy seats in this same headcount.
    internal void PrepareStudioPayroll(AIStudio studio)
    {
        var payroll = studio.Payroll ??= new();
        payroll.RegionalStaff.Clear();
        if (!HasIndustryCampaign || PopulationCompany(studio.Name) is not { OrganizationBound: true } company) return;
        int remaining = studio.EmployeeCount - payroll.Contracts.Sum(c => c.Count);
        foreach (var unit in company.Divisions) {
            var region = OpeningRegionalRules.Regions.FirstOrDefault(r => r.Id == unit.Hub);
            if (region == null) continue;
            string source = "regional/" + unit.Kind;
            float pay = (float)EmpireState.RegionalPayroll(1, CurrentRegionalWageIndex(region.Id), unit.Principal);
            int contracted = 0;
            for (int i = 0; i < payroll.Contracts.Count; i++) {
                var c = payroll.Contracts[i];
                if (c.Source != source) continue;
                contracted += c.Count;
                if (c.Salary != pay || c.Region != region.Id) payroll.Contracts[i] = c with { Salary = pay, Region = region.Id };
            }
            int count = Math.Min(remaining, Math.Max(0, unit.Staff-contracted));
            if (count > 0) payroll.RegionalStaff.Add(new(source, pay, count, IndustryDepartment.Production, region.Id));
            remaining -= count;
        }
    }
}
