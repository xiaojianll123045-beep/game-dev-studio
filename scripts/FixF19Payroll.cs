using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal sealed record F19HrRules(double OvertimeRate, double InsuranceBase, int InsuranceReformYear,
    double EarlyInsuranceFactor, Dictionary<string, double> InsuranceRates, double LeanShare,
    int RotationMonths, int RotationLevel, int RotationMentorLevel, double MinimumContribution, int SoftwareAchievementRating,
    int ManagementGain, int RivalStaffPerProject, int RivalFatiguePerCrunch);

internal static class F19Payroll
{
    internal static F19HrRules Rules => Config.Value;
    private static readonly Lazy<F19HrRules> Config = new(() => JsonSerializer.Deserialize<F19HrRules>(
        Godot.FileAccess.GetFileAsString("res://scripts/world_economy/fix_f19_hr.json")) ?? throw new JsonException("F19 HR rules"));

    internal static double SocialInsurance(double wage, string region, int year, double wageIndex)
    {
        var p = Rules;
        double cap = p.InsuranceBase * Math.Max(0.1, wageIndex);
        double rate = p.InsuranceRates.GetValueOrDefault(region ?? "", p.InsuranceRates["default"]);
        return Math.Round(Math.Clamp(wage, 0, cap) * rate * (year < p.InsuranceReformYear ? p.EarlyInsuranceFactor : 1), 2);
    }

    internal static double OvertimePay(double wage, double normalHours, double scheduledHours, double attendance) =>
        normalHours <= 0 ? 0 : Math.Max(0, wage) * Math.Max(0, scheduledHours / normalHours - 1) *
            Math.Clamp(attendance, 0, 1) * Rules.OvertimeRate;
}

public partial class GameManager
{
    internal static (int Pay, int Fatigue, int Career, int Workplace) F19Pressure(float salary, float market, bool unpaid,
        bool nonCompete, float fatigue, bool sick, int drought, bool ambitious, bool crowded, bool rival,
        CompanyFinancePhase? phase, bool defaulted, bool lean) =>
        (TalentHrRules.PayPressure(salary, market) + (unpaid ? 15 : 0) + (nonCompete ? 2 : 0),
         (fatigue > 70 ? 3 : 0) + (sick ? 5 : 0),
         drought >= 6 ? (ambitious ? 3 : 2) : 0,
         (crowded ? 2 : 0) + (rival ? 2 : 0) + (phase == CompanyFinancePhase.Restructuring ? 10 :
             phase == CompanyFinancePhase.Default || defaulted ? 5 : 0) + (lean ? 3 : 0));

    internal static int F19IntentDelta((int Pay, int Fatigue, int Career, int Workplace) pressure)
    {
        int sum = pressure.Pay + pressure.Fatigue + pressure.Career + pressure.Workplace;
        return sum == 0 ? -1 : sum;
    }

    internal Dictionary<string, int> F19RivalResearchLoad() => _rivalProductResearch.Active
        .Where(p => p.CompletedPersonMonths < p.RequiredPersonMonths).GroupBy(p => p.CompanyId, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

    private bool F19RivalCrowded(AIStudio studio) => OfficeRoster(studio).Any(row => row.Value >
        (studio.Payroll?.Offices?.Where(lease => (lease.Region ?? "") == row.Key).Sum(lease => lease.Seats) ?? 0));

    internal double F19EmployeeSocialInsurance(Employee employee)
    {
        string region = HasIndustryCampaign ? PlayerFundingWorkRegion(employee.Id) : null;
        return F19SocialInsurance(IndustryPayrollCost(employee) + F19EmployeeOvertime(employee), region, ClosingPostingMonth ?? GameMonth);
    }

    internal double F19SocialInsurance(double wage, string region, int month) => F19Payroll.SocialInsurance(wage, region,
        CalendarYearAt(month), HasIndustryCampaign ? CurrentRegionalWageIndex(region ?? HomeRegion) : 1);

    internal double F19RivalSocialInsurance(AIStudio studio, int month)
    {
        string home = StudioOfficeRegion(studio) ?? HomeRegion;
        return studio.ContractWages(studio.EmployeeCount, (wage, region) => F19SocialInsurance(wage, region ?? home, month));
    }
}
