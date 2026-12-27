using System;
using System.Text;
using System.Text.Json;

public partial class GameManager
{
    private sealed record StaffEmployeeState(int RaiseMonth, int FatigueStreak, int SuccessStreak, int Projects,
        int Successes, int MonthsWithoutResults, int LeaveDays, int LeaveWorkdays, int OvertimeProtectionDay, int TeamBuildingMonth,
        int TrainingServiceMonth, int TrainingRepayment, SkillType? TrainingSkill, bool TrainingWithService, string Origin, int SignedMonth);

    private static void AppendStaffEmployeeState(StringBuilder json, Employee employee)
    {
        var state = new StaffEmployeeState(employee.LastVoluntaryRaiseMonth, employee.FatigueStreak, employee.SuccessStreak,
            employee.StaffTrackedProjects, employee.StaffTrackedSuccesses, employee.StaffMonthsWithoutResults, employee.PersonalLeaveDays,
            employee.PersonalLeaveWorkdays, employee.NoOvertimeThroughDay, employee.LastTeamBuildingMonth, employee.TrainingServiceUntilMonth,
            employee.TrainingRepaymentAmount, employee.SelectedTrainingSkill, employee.TrainingWithService, employee.RecruitmentOrigin,
            employee.SignedForStartMonth);
        json.Append(",\"staffState\":").Append(JsonSerializer.Serialize(state));
        json.Append(",\"talentHr\":").Append(JsonSerializer.Serialize(employee.Hr));
        if (employee.IsZeroTalent) json.Append(",\"fixF20Zero\":true");
    }

    private static void RestoreStaffEmployeeState(Employee employee, JsonElement data)
    {
        employee.IsZeroTalent = data.TryGetProperty("fixF20Zero", out var zero) && zero.ValueKind == JsonValueKind.True;
        if (data.TryGetProperty("talentHr", out var hr))
            employee.Hr = hr.Deserialize<TalentEmployeeHr>() ?? throw new JsonException("Null employee HR state");
        if (employee.Hr.MarketPersonId < 0) throw new JsonException("Invalid employee recruitment identity");
        if (employee.Hr.IsaExperienceMonths is { } experience)
            foreach (var entry in experience)
                if (string.IsNullOrWhiteSpace(entry.Key) || !double.IsFinite(entry.Value) ||
                    entry.Value is < 0 or > TechIsaRules.MaximumExperience) throw new JsonException("Invalid ISA experience");
        employee.Hr.Career?.Validate();
        if (!data.TryGetProperty("staffState", out var state) || state.ValueKind != JsonValueKind.Object) return;
        employee.LastVoluntaryRaiseMonth = TryGetPropInt(state, "RaiseMonth", -1);
        employee.FatigueStreak = Math.Max(0, TryGetPropInt(state, "FatigueStreak"));
        employee.SuccessStreak = Math.Max(0, TryGetPropInt(state, "SuccessStreak"));
        employee.StaffTrackedProjects = TryGetPropInt(state, "Projects", -1);
        employee.StaffTrackedSuccesses = Math.Max(0, TryGetPropInt(state, "Successes"));
        employee.StaffMonthsWithoutResults = Math.Max(0, TryGetPropInt(state, "MonthsWithoutResults"));
        employee.PersonalLeaveDays = Math.Clamp(TryGetPropInt(state, "LeaveDays"), 0, 365);
        employee.PersonalLeaveWorkdays = Math.Clamp(TryGetPropInt(state, "LeaveWorkdays"), 0, 31);
        employee.NoOvertimeThroughDay = Math.Max(0, TryGetPropInt(state, "OvertimeProtectionDay"));
        employee.LastTeamBuildingMonth = TryGetPropInt(state, "TeamBuildingMonth", -1);
        employee.TrainingServiceUntilMonth = TryGetPropInt(state, "TrainingServiceMonth", -1);
        employee.TrainingRepaymentAmount = Math.Clamp(TryGetPropInt(state, "TrainingRepayment"), 0, ResourceManager.TrainingFee);
        int skill = state.TryGetProperty("TrainingSkill", out var direction) && direction.ValueKind == JsonValueKind.Number &&
            direction.TryGetInt32(out int selected) ? selected : -1;
        employee.SelectedTrainingSkill = Enum.IsDefined((SkillType)skill) ? (SkillType)skill : null;
        employee.TrainingWithService = state.TryGetProperty("TrainingWithService", out var service) && service.ValueKind == JsonValueKind.True;
        employee.RecruitmentOrigin = TryGetPropStr(state, "Origin", null);
        employee.SignedForStartMonth = TryGetPropInt(state, "SignedMonth", -1);
    }
}
