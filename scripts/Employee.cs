using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

internal enum DepartureReason { Left, Dismissed, Retired }
internal enum RetirementPlan { OnTime, Rehire, Adviser }
internal sealed record EmployeeDeparture(int Id, string Name, string TeamName, int Month, DepartureReason Reason, int Rank = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Adviser = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int AgeAtDeparture = 0)
{
    internal string DisplayName => Loc.DisplayName(Name);
}

/// <summary>
/// 单名员工
/// </summary>
public partial class Employee
{
    public string Name { get; set; }
    public int Id { get; set; }
    internal bool IsFounder => Id == 1; // Reserved even after an explicit dismissal.
    internal bool CanLeaveVoluntarily => !IsFounder;
    internal const int RetirementAge = 70;
    internal const int RetirementNoticeMonths = 12;
    internal const int RehireMonths = 12;
    internal int? BirthMonth { get; set; }
    internal RetirementPlan? RetirementArrangement { get; set; }
    internal long? RetirementMonth => BirthMonth is int birth ? (long)birth + RetirementAge * 12 : null;
    internal long? PlannedDepartureMonth => RetirementMonth + (RetirementArrangement == RetirementPlan.Rehire ? RehireMonths : 0);

    internal void EnsureCareerAge(int currentMonth)
    {
        if (BirthMonth is int birth && (long)currentMonth - birth >= 18 * 12 && (long)currentMonth - birth <= 100 * 12) return;
        // Older saves had tenure but no birthdate. Give existing staff at least a year before retirement.
        int baseline = IsFounder ? 25 * 12 : (23 + (int)(Math.Abs((long)Id) % 15)) * 12;
        int age = Math.Min((RetirementAge - 1) * 12, baseline + Math.Clamp(MonthsEmployed, 0, RetirementAge * 12));
        BirthMonth = currentMonth - age;
    }

    internal int AgeYears(int currentMonth) => BirthMonth is int birth ? (int)(((long)currentMonth - birth) / 12) : 25;
    internal int MonthsBeforeRetirement(int currentMonth) => PlannedDepartureMonth is long month
        ? (int)Math.Clamp(month - currentMonth, 0, int.MaxValue)
        : (RetirementAge - 25) * 12;
    internal bool IsRetirementDue(int currentMonth) => RetirementMonth <= currentMonth;
    internal bool CanPlanRetirement(int currentMonth) => RetirementArrangement == null && RetirementMonth is long due &&
        due > currentMonth && due - currentMonth <= RetirementNoticeMonths;

    internal bool IsRetirementDepartureDue(int month, bool completedFirstDay) => PlannedDepartureMonth is long due &&
        (month > due || month == due && (RetirementArrangement != RetirementPlan.Rehire || completedFirstDay));
    // Original draw rank. Zero denotes an employee without a recorded draw rank.
    public int TalentRank { get; internal init; }
    public static string TalentRankCode(int rank) => rank switch
    {
        1 => "R", 2 => "SR", 3 => "SSR", 4 => "UR", _ => string.Empty
    };

    // Keep the original draw grade for save compatibility and recruitment history.
    internal int PromotedTalentRank { get; set; }
    internal int CurrentTalentRank => Math.Max(TalentRank, PromotedTalentRank);
    internal int MatchedPayRank { get; set; }
    internal string DisplayName => Loc.DisplayName(Name);
    internal static string FormatDisplayName(string name, int band) =>
        band is >= 1 and <= 4 ? Loc.DisplayName(name) + " · " + MatchedPayLabel(band) : Loc.DisplayName(name);

    internal static int StartingPay(int rank) => 5000 + rank * 5000;
    internal static string MatchedPayLabel(int rank) => Loc.TrF("recruit.pay_band", TalentRankCode(rank));

    public bool IsZeroTalent { get; internal set; } // Exclusive draw identity, independent of name and skill progression.
    public int PlanningLevel { get => GetSkillLevel(SkillType.Planning); set => SetSkill(SkillType.Planning, value); }
    public float Salary { get; set; } = 8000f;          // 月薪

    // Six legacy game-ability views for existing Lv0–10 gates and Mod APIs. Talent owns progress.
    public Dictionary<SkillType, SkillLevelInfo> Skills { get; set; } = new();

    // 职业生涯
    public int MonthsEmployed { get; set; }              // 入职月数
    // Both counters are persisted for old saves; StaffWinStreak settles each release event.
    public int ProjectsCompleted
    {
        get => _projectsCompleted;
        set => SetProjectsCompleted(value);
    }
    public int HighScoreProjects
    {
        get => _highScoreProjects;
        set => SetHighScoreProjects(value);
    }

    // 特殊能力
    internal const int MinimumMentorLevel = 6;
    public bool CanMentor => GetHighestLevel() >= MinimumMentorLevel;
    public bool CanWritePaper => GetHighestLevel() >= 8; // Lv8可写白皮书
    public bool IsGrandmaster => GetHighestLevel() >= 10; // Lv10大宗师
    public bool IsHardwareEngineer { get; set; }         // 已转职硬件工程师
    public bool IsChiefArchitect { get; set; }           // 已转职首席架构师

    // 培训
    public bool TrainingThisYear { get; set; }           // 今年已培训
    public int LastTrainAbsoluteMonth { get; set; }       // 上次培训的绝对月份（GameMonth + GameYear*12）
    public int TrainingCooldown(int currentMonth)
    {
        if (!GameplayInterceptors.Listening("employee.training_cooldown")) return BaseTrainingCooldown(currentMonth);
        return (int)GameplayInterceptors.Number("employee.training_cooldown", new() { ["currentMonth"] = currentMonth, ["id"] = Id, ["name"] = Name ?? "" },
            () => BaseTrainingCooldown(currentMonth), 0, 1200);
    }

    private int BaseTrainingCooldown(int currentMonth)
    {
        // Existing saves store month + 12 * (year + 1), with a 12-month gap at each year boundary.
        if (LastTrainAbsoluteMonth < 12) return 0;
        int stamp = LastTrainAbsoluteMonth - 12;
        int lastMonth = stamp / 24 * 12 + stamp % 24;
        return System.Math.Clamp(12 - (currentMonth - lastMonth), 0, 12);
    }

    public bool CanTrain(int month) => TrainingLeaveMonths <= 0 && TrainingCooldown(month) == 0;
    public bool HadMentorEvent { get; set; }             // 已触发名师指导

    // 队长
    public bool IsCaptain { get; set; }
    public string TeamName { get; set; }
    internal string TeamLabel => string.IsNullOrWhiteSpace(TeamName) ? Loc.Tr("interface.team.unassigned") : TeamName;

    // 疲劳
    public float Fatigue { get; set; }                  // 倦怠度 0~100

    // 满意度 0~100（低于30触发离职风险，高于80效率+10%）
    private float _satisfaction = 70f;
    public float Satisfaction
    {
        get => IsFounder ? 100f : _satisfaction;
        set
        {
            if (IsFounder) return;
            bool crossed = _satisfaction >= 20 && value < 20;
            _satisfaction = value;
            if (crossed && GodotObject.IsInstanceValid(Services.EmployeeManager) &&
                Services.EmployeeManager.Employees.Contains(this))
                Services.AchievementManager?.OnEmployeeChanged(Services.EmployeeManager.Employees.Count);
        }
    }

    // 性格深度
    public string Nickname { get; set; }                // 绰号（事件赋予）
    public List<string> Memories { get; set; } = new(); // 职业生涯重要事件
    public int SickDays { get; set; }                   // 剩余病假天数
    internal int SickWorkdaysThisMonth { get; set; }
    internal int CrowdedWorkdaysThisMonth { get; set; }
    public bool OnVacation { get; set; }                // 休假中
    internal int TrainingReturnDay { get; set; }
    internal int TrainingRoll { get; set; }
    internal SkillType? TrainingPaySkill { get; set; }
    public int TrainingLeaveMonths { get; set; }         // 外出培训剩余月数（0=正常）
    public int CompanyYears => MonthsEmployed / 12;

    // 开发贡献（用于UI显示"脑袋上冒球"）
    public float LastProgContrib { get; set; }          // 上次程序分贡献
    public float LastArtContrib { get; set; }            // 上次美术分贡献

    // 人际关系
    public HashSet<int> Friends { get; set; } = new();  // 好友ID列表
    public HashSet<int> Rivals { get; set; } = new();   // 竞争对手ID列表

    // ── 恩怨系统 ──
    public bool HoldingGrudge { get; set; }
    public int GrudgeTargetId { get; set; } = -1;
    public bool IsGrudgeTarget { get; set; }                     // 被人怀恨（防止自动离职断开恩怨链）
    public List<string> MemoryLog { get; set; } = new();  // 重大事件记忆

    public void RecordMemory(string msg) { MemoryLog.Add($"[{MemoryLog.Count + 1}] {msg}"); }
    public bool HoldsGrudgeAgainst(int id) => HoldingGrudge && GrudgeTargetId == id;

    // ── 野心/忠诚系统（王牌制作人）──
    /// <summary>野心 0~100，随成功项目膨胀</summary>
    public float Ambition { get; set; } = 10f;
    /// <summary>忠诚 0~100，受待遇和事件影响</summary>
    public float Loyalty { get; set; } = 60f;
    /// <summary>是否正在考虑对手挖角</summary>
    public bool ConsideringOffer { get; set; }
    /// <summary>对手开价</summary>
    public float OfferAmount { get; set; }
    /// <summary>挖角倒计时（月）</summary>
    public int OfferCountdown { get; set; }
    /// <summary>目标公司名</summary>
    public string TargetCompanyName { get; set; }
    /// <summary>连续成功项目数</summary>
    public int ConsecutiveHits { get; set; }
    /// <summary>是否王牌制作人（连续3款高分）</summary>
    public bool IsLegendary { get; set; }

    // 特质
    public EmployeeTrait Trait { get; set; } = EmployeeTrait.None;
    public string CustomTraitId { get; internal set; } = "";
    internal ModEmployeeTrait CustomTrait => TraitModDB.Find(CustomTraitId);
    public string GetTraitsDesc() => CustomTrait?.DisplayName ?? Trait switch
    {
        EmployeeTrait.Workaholic => Loc.Tr("emp.trait_workaholic"),
        EmployeeTrait.Social => Loc.Tr("emp.trait_social"),
        EmployeeTrait.Sensitive => Loc.Tr("emp.trait_sensitive"),
        EmployeeTrait.Genius => Loc.Tr("emp.trait_genius"),
        EmployeeTrait.Mentor => Loc.Tr("emp.trait_mentor"),
        EmployeeTrait.LoneWolf => Loc.Tr("emp.trait_lonewolf"),
        EmployeeTrait.Perfectionist => Loc.Tr("emp.trait_perfectionist"),
        EmployeeTrait.Chill => Loc.Tr("emp.trait_chill"),
        EmployeeTrait.Ambitious => Loc.Tr("emp.trait_ambitious"),
        EmployeeTrait.Nostalgic => Loc.Tr("emp.trait_nostalgic"),
        EmployeeTrait.TechClean => Loc.Tr("emp.trait_techclean"),
        EmployeeTrait.Lucky => Loc.Tr("emp.trait_lucky"),
        _ => ""
    };

    /// <summary>
    /// 根据特质调整效率
    /// </summary>
    public float GetTraitEfficiencyMod()
    {
        if (!GameplayInterceptors.Listening("employee.trait_efficiency")) return BaseGetTraitEfficiencyMod();
        return (float)GameplayInterceptors.Number("employee.trait_efficiency", new() { ["id"] = Id, ["name"] = Name ?? "" },
            () => BaseGetTraitEfficiencyMod(), 0, 100);
    }

    private float BaseGetTraitEfficiencyMod()
    {
        if (CustomTrait is {} custom) return custom.Efficiency;
        float def = Trait switch
        {
            EmployeeTrait.Workaholic => 1.1f,
            EmployeeTrait.LoneWolf => 1.2f,
            EmployeeTrait.Chill => 0.9f,
            EmployeeTrait.Perfectionist => 1.05f,
            _ => 1.0f
        };
        return BalanceModDB.Get($"trait.{Trait.ToString().ToLower()}.efficiency", def);
    }

    /// <summary>
    /// 根据特质调整疲劳增速
    /// </summary>
    public float GetTraitFatigueMod()
    {
        if (!GameplayInterceptors.Listening("employee.trait_fatigue")) return BaseGetTraitFatigueMod();
        return (float)GameplayInterceptors.Number("employee.trait_fatigue", new() { ["id"] = Id, ["name"] = Name ?? "" },
            () => BaseGetTraitFatigueMod(), 0, 100);
    }

    private float BaseGetTraitFatigueMod()
    {
        if (CustomTrait is {} custom) return custom.Fatigue;
        float def = Trait switch
        {
            EmployeeTrait.Workaholic => 0.5f,
            EmployeeTrait.Chill => 0.7f,
            EmployeeTrait.Ambitious => 1.2f,
            _ => 1.0f
        };
        return BalanceModDB.Get($"trait.{Trait.ToString().ToLower()}.fatigue", def);
    }

    /// <summary>
    /// 满意度对效率的加成（≥80 → +10%, <30 → -20%）
    /// </summary>
    public float GetSatisfactionEfficiencyMod()
    {
        if (!GameplayInterceptors.Listening("employee.morale_efficiency")) return BaseGetSatisfactionEfficiencyMod();
        return (float)GameplayInterceptors.Number("employee.morale_efficiency", new() { ["id"] = Id, ["name"] = Name ?? "" },
            () => BaseGetSatisfactionEfficiencyMod(), 0, 100);
    }

    private float BaseGetSatisfactionEfficiencyMod()
    {
        if (Satisfaction >= 80) return 1.10f;
        if (Satisfaction < 30) return 0.80f;
        return 1.0f;
    }

    internal const float MonthlySatisfactionPerOfficePoint = 0.15f;

    // The month-end caller subtracts this signed loss before the single 0..100 clamp.
    public float GetSatisfactionDecay()
    {
        var rooms = Services.RoomManager;
        int points = GodotObject.IsInstanceValid(rooms) ? rooms.FurniturePoints(OfficeEffect.Satisfaction) : 0;
        return GetTraitSatisfactionDecay() - points * MonthlySatisfactionPerOfficePoint;
    }

    internal float GetTraitSatisfactionDecay()
    {
        if (!GameplayInterceptors.Listening("employee.trait_morale")) return BaseGetTraitSatisfactionDecay();
        return (float)GameplayInterceptors.Number("employee.trait_morale", new() { ["id"] = Id, ["name"] = Name ?? "" },
            () => BaseGetTraitSatisfactionDecay(), 0, 100);
    }

    private float BaseGetTraitSatisfactionDecay()
    {
        if (CustomTrait is {} custom) return custom.SatisfactionDecay;
        float baseDecay = 1.0f;
        float def = Trait switch
        {
            EmployeeTrait.Ambitious => baseDecay * 2.0f,
            EmployeeTrait.Chill => baseDecay * 0.3f,
            EmployeeTrait.Sensitive => baseDecay * 1.8f,
            EmployeeTrait.Lucky => baseDecay * 0.5f,
            _ => baseDecay
        };
        return BalanceModDB.Get($"trait.{Trait.ToString().ToLower()}.satisfaction_decay", def);
    }

    /// <summary>
    /// 添加职业生涯记忆
    /// </summary>
    public void AddMemory(string memory)
    {
        Memories.Add(Loc.TrF("interface.employee.memory", MonthsEmployed / 12 + 1, memory));
        if (Memories.Count > 10) Memories.RemoveAt(0);
    }

    /// <summary>
    /// 获取最高技能等级
    /// </summary>
    public int GetHighestLevel()
    {
        int max = 0;
        foreach (var kv in Skills)
            if (kv.Value.Level > max) max = kv.Value.Level;
        return max;
    }

    /// <summary>
    /// 获取指定技能等级
    /// </summary>
    public int GetSkillLevel(SkillType type)
    {
        return Skills.TryGetValue(type, out var info) ? info.Level : 0;
    }

    /// <summary>
    /// 获取效率倍率
    /// </summary>
    public float GetEfficiency(SkillType type)
    {
        float rate = (float)(Services.GameManager?.WorkplaceRate(this, type) ?? 1);
        if (!GameplayInterceptors.Listening("employee.efficiency")) return BaseGetEfficiency(type) * rate;
        return rate * (float)GameplayInterceptors.Number("employee.efficiency", new() { ["type"] = type.ToString(), ["id"] = Id, ["name"] = Name ?? "" },
            () => BaseGetEfficiency(type), 0, 1000);
    }

    private float BaseGetEfficiency(SkillType type)
    {
        return (float)Talent.EffectivePersonMonths((TalentAbility)type, 1, 1) *
            (Services.GameManager?.OfficeComputerFactor(this,GameManager.ComputerRole(type)) ?? 1f);
    }

    /// <summary>
    /// 添加EXP（配对技能获得全额，非配对获得20%）
    /// </summary>
    public void AddExp(SkillType type, int amount, bool matched)
    {
        if (!Enum.IsDefined(type) || amount <= 0) return;
        if (!matched) return;
        Talent.GrantExperience((TalentAbility)type, amount);
        SyncGameSkill(type);
    }
}
