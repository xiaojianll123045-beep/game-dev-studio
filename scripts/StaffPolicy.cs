using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;

internal sealed class StaffPolicy
{
    private static readonly Lazy<StaffPolicy> Rules = new(() =>
        JsonSerializer.Deserialize<StaffPolicy>(Godot.FileAccess.GetFileAsString("res://scripts/world_economy/staffing_market.json"))
        ?? throw new JsonException("Missing staffing balance rules"));
    internal static StaffPolicy Current => Rules.Value;

    public float[] MarketBaseByLevel { get; init; }
    public float MinimumRegionalFactor { get; init; }
    public float RegionalWageElasticity { get; init; }
    public float SecondarySkillPremium { get; init; }
    public float UnderpaidFraction { get; init; }
    public int RaiseProtectionMonths { get; init; }
    public float RaiseSatisfactionPerFraction { get; init; }
    public float RaiseLoyaltyPerFraction { get; init; }
    public float MaximumRaiseSatisfaction { get; init; }
    public float MaximumBonusSatisfaction { get; init; }
    public int CashReservePayrollMonths { get; init; }
    public int LossMonthsForCut { get; init; }
    public float BaseAcceptedCut { get; init; }
    public float CutSatisfactionPerFraction { get; init; }
    public float TenureLoyaltyMonthly { get; init; }
    public float FatigueLoyaltyMonthly { get; init; }
    public float ChronicFatigueLevel { get; init; }
    public int ChronicFatigueMonths { get; init; }
    public float RefusedRaiseLoyalty { get; init; }
    public float LayoffLoyaltyPerYear { get; init; }
    public float LayoffSatisfactionPerYear { get; init; }
    public float MaximumLayoffSatisfaction { get; init; }
    public float AmbitionPerSuccess { get; init; }
    public int SuccessesForAmbition { get; init; }
    public int MonthsWithoutResults { get; init; }
    public float AmbitionLossMonthly { get; init; }
    public float TargetedRecruitmentMultiplier { get; init; }
    public float ReputationWeight { get; init; }
    public int TeamBuildingPricePerEmployee { get; init; }
    public int TeamBuildingCooldownMonths { get; init; }
    public double TrainingMatchChance { get; init; }
    public double TrainingOtherChance { get; init; }
    public int TrainingServiceMonths { get; init; }
    public int RetentionRestDays { get; init; }
    public int RetentionReducedOvertimeDays { get; init; }
    public float RegularWorkHoursPerDay { get; init; }
    public float TypicalOvertimeHoursPerDay { get; init; }
    public float CrunchWorkHoursMultiplier { get; init; }
    public int SickDaysForDepartureConcern { get; init; }
    public float SickDepartureSatisfactionCeiling { get; init; }

    internal float EstimateWage(Employee employee, float laborIndex)
    {
        return RoundWage((float)TalentProgression.MarketPay(employee.Talent.Rank, employee.Talent.PrimaryLevel, laborIndex));
    }

    internal static float RoundWage(float value) => MathF.Ceiling(value / 100) * 100;

    internal static float RegionalIndex(int year, string region)
    {
        int knownYear = WorldOpening.Years.LastOrDefault(x => x <= year);
        return (float)(WorldOpening.For(knownYear)?.Area(region).LaborIndex ?? 1);
    }
}

public partial class Employee
{
    internal int LastVoluntaryRaiseMonth { get; set; } = -1;
    internal int FatigueStreak { get; set; }
    internal int SuccessStreak { get; set; }
    internal int StaffTrackedProjects { get; set; } = -1;
    internal int StaffTrackedSuccesses { get; set; }
    internal int StaffMonthsWithoutResults { get; set; }
    internal bool CanReceivePoachingOffer(int month) => CanLeaveVoluntarily && !RaiseProtectionActive(month);

    internal bool RaiseProtectionActive(int month) => LastVoluntaryRaiseMonth >= 0 &&
        month < LastVoluntaryRaiseMonth + StaffPolicy.Current.RaiseProtectionMonths;
}

public partial class GameManager
{
    internal float StaffMarketPay(Employee staff, string region = null)
    {
        var person = HeadhunterPlayerCandidate(staff);
        if (region != null || !HasIndustryCampaign) return MarketWage(person, region ?? TalentWorkRegion(staff));
        if (OfficePosting(staff.Id) is {} posting) return EcoHiringMarketWage(person, posting.Area);
        string workRegion = TalentWorkRegion(staff);
        return workRegion == HomeRegion ? EcoHiringMarketWage(person, HomeEconomy) : MarketWage(person, workRegion);
    }

    internal float MarketPoachingOffer(Employee staff) => StaffMarketPay(staff);

    internal bool TryMarketPoachingOffer(Employee staff, out float offer)
    {
        offer = 0;
        if (!staff.CanReceivePoachingOffer(GameMonth)) return false;
        offer = MarketPoachingOffer(staff);
        return true;
    }

    internal float StaffWorkHoursShare(Employee staff)
    {
        if (staff.NoOvertimeThroughDay <= 0) return 1;
        int period = _closingMonth ? Math.Max(0, GameMonth - 1) : GameMonth;
        return StaffWorkHoursShare(staff.NoOvertimeThroughDay, _calendar.Start(period) + 1, _calendar.MonthLength(period), StaffOnCrunch(staff));
    }

    private bool StaffOnCrunch(Employee staff) => _debtMgr is { CrunchMode: true, LeverageUnlocked: true } &&
        _teamMgr.TeamOf(staff)?.Task == TeamTask.DevelopGame;

    private float StaffWorkHoursToday(Employee staff, int day) =>
        staff.NoOvertimeThroughDay <= 0 ? 1 : StaffWorkHoursShare(staff.NoOvertimeThroughDay, day, 1, StaffOnCrunch(staff));

    internal static float StaffWorkHoursShare(int protectedThrough, int workStart, int days, bool crunch = false)
    {
        if (protectedThrough <= 0 || days <= 0) return 1;
        var rules = StaffPolicy.Current;
        int protectionStart = protectedThrough - rules.RetentionReducedOvertimeDays + 1;
        int protectedDays = Math.Max(0, Math.Min(workStart + days - 1, protectedThrough) - Math.Max(workStart, protectionStart) + 1);
        float regular = rules.RegularWorkHoursPerDay;
        float scheduled = crunch ? regular * rules.CrunchWorkHoursMultiplier : regular + rules.TypicalOvertimeHoursPerDay;
        return scheduled > 0 ? 1 - protectedDays * (scheduled - regular) / (days * scheduled) : 1;
    }

    private void ProcessStaffDisposition(Employee employee)
    {
        if (employee.IsFounder) return;
        var rules = StaffPolicy.Current;
        employee.FatigueStreak = employee.Fatigue >= rules.ChronicFatigueLevel ? employee.FatigueStreak + 1 : 0;
        if (employee.FatigueStreak >= rules.ChronicFatigueMonths)
            employee.ChangeDisposition(true, -rules.FatigueLoyaltyMonthly, "pay_request.fatigue");
        else
            employee.ChangeDisposition(true, rules.TenureLoyaltyMonthly, "staff.tenure");

        if (employee.StaffTrackedProjects >= 0 && employee.ProjectsCompleted == employee.StaffTrackedProjects &&
            ++employee.StaffMonthsWithoutResults >= rules.MonthsWithoutResults)
            employee.ChangeDisposition(false, -rules.AmbitionLossMonthly, "staff.project_drought");
        // Release outcomes are settled in StaffWinStreak in event order; monthly close only
        // tracks the absence of any project result for ambition decay.
        employee.StaffTrackedProjects = employee.ProjectsCompleted;
    }

    private bool StaffCanOfferCut()
    {
        var rules = StaffPolicy.Current;
        float payroll = _empMgr.Employees.Sum(IndustryPayrollCost);
        if (payroll > 0 && _res.Money < payroll * rules.CashReservePayrollMonths) return true;
        var periods = _devMgr.MonthlyProfitLog.TakeLast(rules.LossMonthsForCut).ToArray();
        return periods.Length == rules.LossMonthsForCut && periods[^1].month == GameMonth &&
            periods[0].month == GameMonth - periods.Length + 1 && periods.All(row => row.revenue < row.expense);
    }

    private static bool TryStaffAmount(string text, out int amount) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out amount) && amount > 0;
}
