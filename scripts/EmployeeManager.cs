using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// 员工管理器
/// </summary>
public partial class EmployeeManager : Node
{
    private GameManager _gm;
    private ResourceManager _res;
    public List<Employee> Employees { get; private set; } = new();
    private int _nextId = 2; // Id 1 is reserved for the founder, including after loading a save.

    // 随机名字池 — 从locale读取，支持多语言
    private static string[] RecruitNames(string key)
    {
        string raw = Loc.Tr(key);
        var builtIn = raw.Contains(',') || raw.Contains('،') ? Loc.SplitLocaleList(raw) : raw.Select(c => c.ToString()).ToArray();
        var extra = NameDB.GetNames(key + "." + Loc.CurrentLangCode);
        return extra.Length == 0 ? builtIn : builtIn.Concat(extra).Distinct().ToArray();
    }
    private static readonly SkillType[] SkillTypes = {
        SkillType.Program, SkillType.Art, SkillType.Audio, SkillType.Network, SkillType.AI
    };

    public const int TalentDrawPrice = 5000;
    internal const int ZeroTalentDenominator = 50_000;
    internal static bool IsZeroRoll(int roll) => roll == 0; // One winning integer in [0, 50_000).
    internal const int MaxTalentLuck = 200;
    // One weight unit is 0.00005 percentage points, the UR bonus from one pass.
    internal const int TalentRankDenominator = 2_000_000;
    private static int RankWeight(int rank, int luck)
    {
        int n = Math.Clamp(luck, 0, MaxTalentLuck);
        const int sr = 300_000;
        int ssr = 80_000 + 400 * n;
        int ur = 200 + n;
        return rank switch { 1 => TalentRankDenominator - sr - ssr - ur, 2 => sr, 3 => ssr, 4 => ur, _ => 0 };
    }

    internal static decimal TalentRankPercent(int rank, int luck) => 100m * RankWeight(rank, luck) / TalentRankDenominator;

    internal static int TalentRankAt(int roll, int luck)
    {
        if ((uint)roll >= TalentRankDenominator) throw new ArgumentOutOfRangeException(nameof(roll));
        for (int rank = 1; rank <= 3; rank++)
        {
            roll -= RankWeight(rank, luck);
            if (roll < 0) return rank;
        }
        return 4;
    }

    internal enum DrawStatus { Ready, Full, ShortOfFunds, Cancelled }
    private bool _hiring;
    private readonly List<Employee> _pendingTalent = new();
    private IReadOnlyList<Employee> _pendingView;
    internal IReadOnlyList<Employee> PendingTalent => _pendingView ??= _pendingTalent.AsReadOnly();
    internal int TalentLuck { get; private set; }

    internal DrawStatus TalentAvailability(int count)
    {
        if (_hiring || _pendingTalent.Count != 0 || count is not (1 or 10)) return DrawStatus.Cancelled;
        if (Employees.Count >= _rooms.TotalCapacity) return DrawStatus.Full;
        return _res.Money >= TalentDrawPrice * count ? DrawStatus.Ready : DrawStatus.ShortOfFunds;
    }

    private RoomManager _rooms;
    // 外部雇佣价格（根据等级，Mod 可通过 BalanceModDB 覆盖）
    private float GetHireCost(int level)
    {
        float[] defaults = { 5000, 20000, 80000, 300000, 800000 };
        int idx = Mathf.Min(level, defaults.Length - 1);
        float baseCost = BalanceModDB.Get($"hire.cost.level{idx}", defaults[idx]);
        return !GameplayInterceptors.Listening(GameplayInterceptors.Hire) ? baseCost : (float)GameplayInterceptors.Number(
            GameplayInterceptors.Hire, new() { ["level"] = level }, () => baseCost, 0, 1000000000);
    }

    public override void _Ready()
    {
        _gm = GetNode<GameManager>("..");
        _res = GetNode<ResourceManager>("../ResourceManager");
        _rooms = GetNode<RoomManager>("../RoomManager");
        // 员工初始化由 GameManager.InitGame() 负责，此时 Loc 等服务已就绪
    }

    /// <summary>
    /// 创始人从零开始——上手容易但需要成长
    /// </summary>
    public void InitStartingEmployees()
    {
        var founder = CreateEmployee(Loc.Tr("person.founder_name"));
        founder.Id = 1;
        founder.Salary = 0;
        founder.Fatigue = 0;
        Employees.Add(founder);
        ApplyFounderSkills();
    }

    // Character creation completes after the office and its employee nodes are built.
    public void ApplyFounderSkills()
    {
        var founder = Employees.FirstOrDefault(e => e.Id == 1);
        if (founder == null) return;
        // 开局技能取自创始人配置
        var gm = GetNode<GameManager>("..");
        int ProgLv = Mathf.Clamp(gm.Founder.Programming, 1, 5);
        int ArtLv = Mathf.Clamp(gm.Founder.Art, 1, 5);
        int AudioLv = Mathf.Clamp(gm.Founder.Audio, 1, 5);
        int AiLv = Mathf.Clamp(gm.Founder.AI, 1, 5);
        int NetLv = Mathf.Clamp(gm.Founder.Network, 1, 5);
        float Eff(int lv) => 0.5f + lv * 0.3f;
        founder.Skills[SkillType.Program] = new SkillLevelInfo { Level = ProgLv, Exp = 0, ExpToNext = 0, Efficiency = Eff(ProgLv) };
        founder.Skills[SkillType.Art] = new SkillLevelInfo { Level = ArtLv, Exp = 0, ExpToNext = 0, Efficiency = Eff(ArtLv) };
        founder.Skills[SkillType.Audio] = new SkillLevelInfo { Level = AudioLv, Exp = 0, ExpToNext = 0, Efficiency = Eff(AudioLv) };
        founder.Skills[SkillType.AI] = new SkillLevelInfo { Level = AiLv, Exp = 0, ExpToNext = 0, Efficiency = Eff(AiLv) };
        founder.Skills[SkillType.Network] = new SkillLevelInfo { Level = NetLv, Exp = 0, ExpToNext = 0, Efficiency = Eff(NetLv) };
    }

    /// <summary>
    /// 创建员工基础信息
    /// </summary>
    private Employee CreateEmployee(string name, int talentRank = 0, int? proposedId = null)
    {
        int id = proposedId ?? NextAvailableId();
        if (!proposedId.HasValue) _nextId = id + 1;
        return new Employee
        {
            Name = name,
            TalentRank = talentRank,
            Id = id,
            Skills = new Dictionary<SkillType, SkillLevelInfo>(),
            MonthsEmployed = 0,
            ProjectsCompleted = 0,
            HighScoreProjects = 0
        };
    }

    /// <summary>
    /// 随机生成可招聘员工
    /// </summary>
    public Employee GenerateRecruit() => GenerateRecruit(null, null);

    // Story and acquisition recruits retain their independent per-skill rolls.
    private Employee GenerateRecruit(int? drawLevel, int? proposedId)
    {
        using var rng = new RandomNumberGenerator();
        var fns = RecruitNames("person.firstnames"); var lns = RecruitNames("person.lastnames");
        bool spacedName = Loc.CurrentLang == 1;
        var emp = CreateEmployee(fns[rng.RandiRange(0, fns.Length - 1)] +
                                  (spacedName ? " " : "") +
                                  lns[rng.RandiRange(0, lns.Length - 1)], drawLevel ?? 0, proposedId);

        // 随机1~2个技能
        int skillCount = rng.RandiRange(1, 2);
        var chosen = new HashSet<int>();
        for (int i = 0; i < skillCount; i++)
        {
            int idx;
            do { idx = rng.RandiRange(0, 4); } while (chosen.Contains(idx));
            chosen.Add(idx);

            // Secondary skills and non-draw hires use the original skill distribution, independent of card rarity.
            int level = drawLevel.HasValue && i == 0 ? drawLevel.Value : rng.RandiRange(0, 99) switch
            {
                < 80 => 1, < 95 => 2, < 99 => 3, _ => 4
            };
            if (drawLevel.HasValue) level = Math.Min(level, drawLevel.Value);
            int expThreshold = level switch
            {
                1 => 100, 2 => 300, 3 => 800, 4 => 2000, _ => 0
            };
            float eff = level switch
            {
                1 => 1.0f, 2 => 1.8f, 3 => 3.0f, 4 => 5.0f, 5 => 8.0f, _ => 0.5f
            };

            emp.Skills[SkillTypes[idx]] = new SkillLevelInfo
            {
                Level = level,
                Exp = expThreshold,
                ExpToNext = level < 5 ? (level == 1 ? 300 : level == 2 ? 800 : level == 3 ? 2000 : 5000) - expThreshold : 0,
                Efficiency = eff
            };
        }

        emp.Salary = 5000 + emp.GetHighestLevel() * 5000;

        // 随机特质（80%概率获得1个）
        if (rng.RandiRange(0, 99) < 80)
        {
            var traits = System.Enum.GetValues<EmployeeTrait>().Where(t => t != EmployeeTrait.None).ToArray();
            int slot = rng.RandiRange(0, traits.Length + TraitModDB.Count - 1);
            if (slot < traits.Length) emp.Trait = traits[slot];
            else emp.CustomTraitId = TraitModDB.IdAt(slot - traits.Length);
        }

        return emp;
    }

    private int NextAvailableId()
    {
        int next = _nextId;
        foreach (var e in Employees) next = Math.Max(next, e.Id + 1);
        foreach (var e in _pendingTalent) next = Math.Max(next, e.Id + 1);
        return next;
    }

    internal DrawStatus DrawCandidates(int count, out IReadOnlyList<Employee> candidates) =>
        DrawCandidatesWithRandom(count, System.Security.Cryptography.RandomNumberGenerator.GetInt32, out candidates);

    internal DrawStatus DrawCandidatesWithRandom(int count, Func<int, int> nextBelow, out IReadOnlyList<Employee> candidates)
    {
        candidates = Array.Empty<Employee>();
        var status = TalentAvailability(count);
        if (status != DrawStatus.Ready) return status;
        _hiring = true;
        try
        {
            int luck = TalentLuck, firstId = NextAvailableId();
            var batch = new Employee[count];
            for (int i = 0; i < count; i++)
            {
                int rank = TalentRankAt(nextBelow(TalentRankDenominator), luck);
                var e = GenerateRecruit(rank, firstId + i);
                if (IsZeroRoll(nextBelow(ZeroTalentDenominator)))
                {
                    e.IsZeroTalent = true;
                    e.Name = "零号 / Zero";
                }
                batch[i] = e;
            }
            if (!_res.SpendMoney(count * TalentDrawPrice, "recruitment")) return DrawStatus.ShortOfFunds;
            _pendingTalent.AddRange(batch);
            _nextId = firstId + count;
            candidates = Array.AsReadOnly(batch);
            return DrawStatus.Ready;
        }
        finally { _hiring = false; }
    }

    internal bool PassCandidate(Employee e)
    {
        if (_hiring || !_pendingTalent.Remove(e)) return false;
        TalentLuck = Math.Min(MaxTalentLuck, TalentLuck + 1);
        return true;
    }

    internal void RestoreTalentDraft(int luck, IEnumerable<Employee> pending)
    {
        // Snapshot first: the caller may pass our own read-only view during a round trip.
        var restored = pending?.Where(e => e != null && !Employees.Contains(e)).Distinct().ToArray();
        _pendingTalent.Clear();
        if (restored != null) _pendingTalent.AddRange(restored);
        TalentLuck = Math.Clamp(luck, 0, MaxTalentLuck);
    }

    internal DrawStatus SignCandidate(Employee e)
    {
        if (_hiring || !_pendingTalent.Contains(e)) return DrawStatus.Cancelled;
        if (Employees.Count >= _rooms.TotalCapacity) return DrawStatus.Full;
        _hiring = true;
        try { return CommitHire(e, 0, signing: true); }
        finally { _hiring = false; }
    }

    // Scripted hires retain their own price and do not consume pending draw decisions.
    public bool HireEmployee(Employee emp)
    {
        if (_hiring || emp == null || Employees.Contains(emp) || _pendingTalent.Contains(emp)) return false;
        _hiring = true;
        try
        {
            int level = emp.GetHighestLevel();
            float cost = GetHireCost(level);
            if (_gm.HasLegendaryLegacy && level >= 3) cost *= 0.5f;
            return CommitHire(emp, cost, signing: false) == DrawStatus.Ready;
        }
        finally { _hiring = false; }
    }

    private DrawStatus CommitHire(Employee emp, float cost, bool signing)
    {
        var hook = new Dictionary<string, object> { ["employee"] = emp, ["cost"] = cost };
        ModAPI.FireHooks(ModAPI.GameHook.BeforeEmployeeHire, hook);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeEmployeeHire, hook)) return DrawStatus.Cancelled;
        var hired = ModEventBus.EmployeeHireArgs(emp);
        if (ModEventBus.IsVetoed(hired) || Employees.Contains(emp)) return DrawStatus.Cancelled;
        if (signing)
        {
            // A hook may have loaded a different draft or filled the last seat.
            if (!_pendingTalent.Contains(emp)) return DrawStatus.Cancelled;
            if (Employees.Count >= _rooms.TotalCapacity) return DrawStatus.Full;
            _pendingTalent.Remove(emp);
            TalentLuck = 0;
        }
        else if (!_res.SpendMoney(cost, "salary")) return DrawStatus.ShortOfFunds;

        if (!signing || emp.Id < 2 || Employees.Any(e => e.Id == emp.Id) || _pendingTalent.Any(e => e.Id == emp.Id))
            emp.Id = NextAvailableId();
        _nextId = Math.Max(_nextId, emp.Id + 1);
        Employees.Add(emp);
        _res.TotalEmployees = Employees.Count;
        Services.AchievementManager?.OnEmployeeChanged(Employees.Count);
        _gm.GetNodeOrNull<TutorialManager>("TutorialManager")?.NotifyAction("employee_hired");
        if (signing && emp.IsZeroTalent) Services.AchievementManager?.TrackZeroTalentHire();
        _rooms.RefreshEmployees();
        hired.NewValue = emp.Id;
        ModEventBus.Notify(hired);
        ModAPI.FireHooks(ModAPI.GameHook.AfterEmployeeHire, hook);
        return DrawStatus.Ready;
    }

    /// <summary>
    /// 解雇员工
    /// </summary>
    public void FireEmployee(Employee emp) => RemoveFromCompany(emp, playerDismissal: false);
    public void DismissEmployee(Employee emp) => RemoveFromCompany(emp, playerDismissal: true);

    private void RemoveFromCompany(Employee emp, bool playerDismissal)
    {
        if (emp == null || !Employees.Contains(emp)) return;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeEmployeeLeave);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeEmployeeLeave)) return;
        emp.TeamName = null;
        emp.IsCaptain = false;
        // 从所有团队中移除
        var teamMgr = GetNode<TeamManager>("../TeamManager");
        foreach (var team in teamMgr.Teams)
        {
            team.Members.Remove(emp);
            if (team.Captain == emp) { team.Captain = team.Members.FirstOrDefault(); }
        }
        if (playerDismissal && emp.Id != 1)
            GetParent<GameManager>().Endings?.NoteLayoff(Employees.Sum(employee => employee.Salary));
        if (!Employees.Remove(emp)) return;
        _res.TotalEmployees = Employees.Count;
        if (playerDismissal && emp.Id == 1) Services.AchievementManager?.TrackFiredCEO();
        Services.AchievementManager?.OnEmployeeChanged(Employees.Count);
        ModAPI.FireHooks(ModAPI.GameHook.AfterEmployeeLeave);
        _gm.CheckEmptyOfficeEnding();
    }

    /// <summary>
    /// 发放工资（每月）
    /// </summary>
    public void PaySalaries()
    {
        float total = 0;
        foreach (var e in Employees)
            total += e.Salary;
        GetParent<GameManager>().BillStudioWages(total);
    }

    internal int LastWorkMonth { get; set; } = -1;

    /// <summary>
    /// 每月工时结算：给所有被分配到任务的员工加EXP
    /// </summary>
    public void MonthlyExpSettle(List<Team> activeTeams, TeamManager teamMgr)
    {
        if (LastWorkMonth == _gm.GameMonth) return;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeMonthlyExpSettle);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeMonthlyExpSettle)) return;
        LastWorkMonth = _gm.GameMonth;
        // Each payroll employee has one work or recovery entry, even for overlapping team rosters.
        var unassigned = Employees.ToHashSet();
        float fatigueBase = BalanceModDB.Get("fatigue.monthly_gain", 3f);
        foreach (var team in activeTeams)
        {
            if (team.Task == TeamTask.None) continue;

            foreach (var emp in team.Members)
            {
                if (!unassigned.Remove(emp)) continue;
                emp.MonthsEmployed++;

                if (emp.TrainingLeaveMonths > 0 || emp.OnVacation) continue;

                // 疲劳增长（受特质影响，Mod 可通过 BalanceModDB 覆盖基础值）
                float gain = fatigueBase * emp.GetTraitFatigueMod() - (emp.IsCaptain ? 1.5f : 0f);
                emp.Fatigue = Mathf.Clamp(emp.Fatigue + gain, 0, 100);

                // 队长加成
                bool hasCaptainBonus = team.Captain != null && team.Captain != emp &&
                                       team.Captain.CanMentor;

                foreach (var kv in emp.Skills)
                {
                    bool matched = IsSkillMatched(kv.Key, team.Task, team);
                    int baseExp = matched ? 15 : 3;
                    if (hasCaptainBonus) baseExp = (int)(baseExp * 1.1f);
                    emp.AddExp(kv.Key, baseExp, matched);
                }
            }
        }

        // Lounge and furniture both scale the existing five-point idle recovery.
        float idleRecovery = 5f * (1f + _rooms.GetFatigueRecoveryBonus() + _rooms.FurniturePoints(OfficeEffect.Recovery) * 0.01f);
        foreach (var emp in Employees)
        {
            // TrainEmployee already applied training relief when the leave started.
            if (emp.TrainingLeaveMonths > 0) emp.TrainingLeaveMonths--;
            else if (unassigned.Contains(emp) || emp.OnVacation)
                emp.Fatigue = Mathf.Max(0, emp.Fatigue - idleRecovery);
        }
        ModAPI.FireHooks(ModAPI.GameHook.AfterMonthlyExpSettle);
    }

    public void RemoveEmployee(Employee emp)
    {
        if (emp == null || !Employees.Remove(emp)) return;
        GetNode<TeamManager>("../TeamManager").RemoveFromAllTeams(emp);
        _res.TotalEmployees = Employees.Count;
        Services.AchievementManager?.OnEmployeeChanged(Employees.Count);
        _gm.CheckEmptyOfficeEnding();
    }

    private bool IsSkillMatched(SkillType skill, TeamTask task, Team team)
    {
        if (task == TeamTask.DevelopGame) return true; // 开发匹配所有技能
        if (task == TeamTask.ResearchTech && team.TargetTech != null)
        {
            return skill == team.TargetTech.Value.PrimarySkill ||
                   skill == team.TargetTech.Value.SecondarySkill;
        }
        if (task == TeamTask.Outsource && team.CurrentContract != null)
        {
            return skill == team.CurrentContract.Value.PrimarySkill;
        }
        return false;
    }
}
