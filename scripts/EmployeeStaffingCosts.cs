using System;
using System.Text.Json;

internal static class EmployeeStaffingCosts
{
    private sealed record Rules(int PublicRecruitmentFee, int[] ExternalHireFees,
        int[] SeverancePerEmployee, int EntrantHiringTarget, int EntrantHiringMonths);

    private static readonly Lazy<Rules> Config = new(() => {
        var rules = JsonSerializer.Deserialize<Rules>(Godot.FileAccess.GetFileAsString("res://scripts/employee_staffing.json"));
        if (rules == null || rules.PublicRecruitmentFee <= 0 || rules.EntrantHiringTarget <= 0 || rules.EntrantHiringMonths <= 0 ||
            rules.ExternalHireFees is not { Length: > 0 } || Array.Exists(rules.ExternalHireFees, fee => fee < 0) ||
            rules.SeverancePerEmployee?.Length != Enum.GetValues<EmpireTerms>().Length || Array.Exists(rules.SeverancePerEmployee, fee => fee < 0))
            throw new JsonException("Invalid employee staffing rules");
        return rules;
    });

    internal static int PublicRecruitmentFee => Config.Value.PublicRecruitmentFee;
    internal const EmpireTerms OrdinarySeveranceTerms = EmpireTerms.Standard;
    internal static int EntrantHiringTarget => Config.Value.EntrantHiringTarget;
    internal static int EntrantHiringMonths => Config.Value.EntrantHiringMonths;
    internal static long Recruitment(int count) => (long)Math.Max(0, count) * PublicRecruitmentFee;
    internal static long Severance(int count, EmpireTerms terms, EmpireLegalRules.Policy? policy = null)
    {
        int baseFee = Config.Value.SeverancePerEmployee[(int)terms];
        long unitFee = policy is { } charge ? (long)Math.Ceiling(baseFee * charge.SeveranceScale) : baseFee;
        return Math.Max(0, count) * unitFee;
    }

    internal static float ExternalHire(int level)
    {
        var fees = Config.Value.ExternalHireFees;
        int band = (int)Math.Clamp(((long)level + 1) / 2, 0, fees.Length - 1);
        return BalanceModDB.Get($"hire.cost.level{band}", fees[band]);
    }
}
