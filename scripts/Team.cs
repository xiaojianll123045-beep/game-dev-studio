using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// 团队
/// </summary>
public partial class Team
{
    internal string DesktopId { get; set; } = IndustryReplay.Id("team").ToString("N");
    private string _name;
    public string Name
    {
        get => _name;
        set
        {
            _name = value;
            foreach (var member in Members) member.TeamName = value;
        }
    }
    public List<Employee> Members { get; set; } = new();
    public Employee Captain { get; set; }
    public Employee Planner { get; internal set; }
    public TeamTask Task { get; set; } = TeamTask.None;

    internal const float HighFatigue = 75f;
    private const float AutoVacationFatigue = 85f;
    private const float DailyVacationRecovery = 34f;
    internal const float PersonalLeaveRecovery = DailyVacationRecovery;
    internal bool AutoVacation { get; set; } = true;
    internal int VacationDaysRemaining { get; private set; }
    internal int VacationDaysThisMonth { get; private set; }
    internal bool OnTeamVacation => VacationDaysRemaining > 0;
    internal int LastTeamBuildingMonth { get; set; } = -1;
    internal float MonthlyWorkShare(int daysPerMonth) =>
        1f - Mathf.Clamp(VacationDaysThisMonth / Math.Max(1f, daysPerMonth), 0f, 1f);

    internal float ProductionAttendance(Employee member, int daysPerMonth, bool settled = true)
    {
        if (Services.GameManager?.IsActiveTalentSupervisor(member) == true || !GameDevManager.WorkingThisMonth(member)) return 0;
        int scheduled = daysPerMonth - VacationDaysThisMonth - (settled ? 0 : VacationDaysRemaining);
        int leave = member.PersonalLeaveWorkdays + (settled ? 0 : member.PersonalLeaveDays);
        int translation = Services.GameManager?.EcoTranslationHours(member) ?? 0;
        return scheduled <= 0 ? 0 : 1f - Mathf.Clamp((leave + translation / 8f) / scheduled, 0f, 1f);
    }

    internal float ProductionSkill(SkillType skill, int daysPerMonth) =>
        Members.Sum(member => member.GetSkillLevel(skill) * ProductionAttendance(member, daysPerMonth));

    internal bool StartVacation(int days)
    {
        if (OnTeamVacation || Members.Count == 0 || days is < 1 or > 3) return false;
        VacationDaysRemaining = days;
        return true;
    }

    private float HighestFatigue()
    {
        float highestFatigue = 0f;
        foreach (var member in Members) highestFatigue = Mathf.Max(highestFatigue, member.Fatigue);
        return highestFatigue;
    }

    internal int RecommendedVacationDays() => Mathf.Clamp(Mathf.CeilToInt(HighestFatigue() / DailyVacationRecovery), 1, 3);

    internal void ScheduleAutoVacation(int fatigueThreshold = (int)AutoVacationFatigue)
    {
        if (!AutoVacation || OnTeamVacation) return;
        int present = 0, exhausted = 0;
        float totalFatigue = 0;
        foreach (var member in Members)
        {
            if (!GameDevManager.WorkingToday(member) || member.SickDays > 0) continue;
            present++;
            totalFatigue += member.Fatigue;
            if (member.Fatigue >= fatigueThreshold) exhausted++;
        }
        if (exhausted * 2 > present && totalFatigue >= present * fatigueThreshold)
            StartVacation(RecommendedVacationDays());
    }

    internal void FinishVacationDay()
    {
        if (!OnTeamVacation) return;
        foreach (var member in Members) member.Fatigue = Mathf.Max(0f, member.Fatigue - DailyVacationRecovery);
        VacationDaysRemaining--;
        VacationDaysThisMonth++;
    }

    internal void ResetVacationMonth() => VacationDaysThisMonth = 0;

    internal void RestoreVacation(int remaining, int taken, int daysPerMonth)
    {
        VacationDaysRemaining = Mathf.Clamp(remaining, 0, 3);
        VacationDaysThisMonth = Mathf.Clamp(taken, 0, daysPerMonth);
    }

    // 默契度
    public Dictionary<int, float> Chemistry { get; set; } = new(); // roster-ordered employee ID pair -> months together
    public const float MaxChemistry = 12f;  // 12个月满默契

    // 任务目标
    public GameProject CurrentProject { get; set; }
    public TechInfo? TargetTech { get; set; }
    public OutsourceContract? CurrentContract { get; set; }

    // 产能滑块（0~1，0=全部重构，1=全部新内容）
    public float ProdSlider { get; set; } = 0.7f;

    // 外包计时
    public int OutsourceMonthsRemaining { get; set; }

    /// <summary>
    /// 获取团队对指定技能的总等级
    /// </summary>
    public int GetTotalSkillLevel(SkillType type)
    {
        int total = 0;
        foreach (var m in Members)
            if (m.TrainingLeaveMonths <= 0) total += m.GetSkillLevel(type);
        return total;
    }

    /// <summary>获取团队某技能的综合效率（等级×人数）</summary>
    public float GetSkillEff(SkillType type)
    {
        float eff = 0;
        foreach (var m in Members)
            if (m.TrainingLeaveMonths <= 0 && Services.GameManager?.IsActiveTalentSupervisor(m) != true) eff += m.GetEfficiency(type) * m.GetTraitEfficiencyMod();
        return eff;
    }

    /// <summary>
    /// 获取默契加成
    /// </summary>
    public float GetChemistryBonus() => GetChemistryBonus(null);

    internal float GetChemistryBonus(Func<Employee, bool> attended)
    {
        if (Members.Count < 2) return 0;
        float minChem = float.MaxValue;
        int friendPairs = 0;
        bool hasWorkingPair = false;
        for (int i = 0; i < Members.Count; i++)
        {
            var a = Members[i];
            for (int j = i + 1; j < Members.Count; j++)
            {
                var b = Members[j];
                if (a.TrainingLeaveMonths > 0 || b.TrainingLeaveMonths > 0 ||
                    attended != null && (!attended(a) || !attended(b))) continue;
                hasWorkingPair = true;
                int key = ChemistryKey(a, b);
                if (!Chemistry.TryGetValue(key, out float chem)) chem = 0;
                if (chem < minChem) minChem = chem;
                // 战场兄弟：互相是好友的组合额外+5%默契
                if (a.Friends.Contains(b.Id) && b.Friends.Contains(a.Id)) friendPairs++;
            }
        }
        if (!hasWorkingPair || minChem < 12) return 0;
        float baseBonus = minChem / MaxChemistry * 0.15f; // 最高+15%
        float friendBonus = friendPairs * 0.05f;            // 每对战场兄弟 +5%
        return baseBonus + friendBonus;
    }

    // Existing saves store these keys in roster order, including when a veteran joins a newer hire.
    private static int ChemistryKey(Employee first, Employee second) => first.Id * 10000 + second.Id;

    internal void PreserveRemainingChemistry()
    {
        var liveKeys = new HashSet<int>();
        for (int i = 0; i < Members.Count; i++)
            for (int j = i + 1; j < Members.Count; j++)
                liveKeys.Add(ChemistryKey(Members[i], Members[j]));
        foreach (int key in Chemistry.Keys.Where(key => !liveKeys.Contains(key)).ToArray())
            Chemistry.Remove(key);
    }

    /// <summary>
    /// 每月更新默契
    /// </summary>
    public void UpdateChemistry()
    {
        if (Members.Count < 2) return;
        for (int i = 0; i < Members.Count; i++)
        {
            for (int j = i + 1; j < Members.Count; j++)
            {
                if (Members[i].TrainingLeaveMonths > 0 || Members[j].TrainingLeaveMonths > 0) continue;
                int key = ChemistryKey(Members[i], Members[j]);
                if (!Chemistry.ContainsKey(key)) Chemistry[key] = 0;
                Chemistry[key] = Mathf.Min(MaxChemistry, Chemistry[key] + 1);
            }
        }
    }
}
