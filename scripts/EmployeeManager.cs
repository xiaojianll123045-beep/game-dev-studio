using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

/// <summary>
/// 员工管理器
/// </summary>
public partial class EmployeeManager : Node
{
    private GameManager _gm;
    private ResourceManager _res;
    public List<Employee> Employees { get; private set; } = new();
    internal List<EmployeeDeparture> Departures { get; private set; } = new();

    internal static List<EmployeeDeparture> ReadDepartures(System.Text.Json.JsonElement root)
    {
        if (!root.TryGetProperty("employeeDepartures", out var rows)) return new();
        var records = System.Text.Json.JsonSerializer.Deserialize<List<EmployeeDeparture>>(rows);
        if (records == null || records.Any(r => r == null || r.Name == null || r.Month < 0 || !Enum.IsDefined(r.Reason)))
            throw new System.Text.Json.JsonException("Invalid employee departure record");
        return records;
    }

    internal void RestoreDepartures(System.Text.Json.JsonElement root) => Departures = ReadDepartures(root);

    private int _nextId = 2; // Id 1 is reserved for the founder, including after loading a save.

    // 随机名字池 — 从locale读取，支持多语言
    private static string[] RecruitNames(string key)
    {
        string raw = Loc.Tr(key);
        var builtIn = Loc.ChineseNamePools && raw.IndexOfAny(new[] { ',', '،', '，', '、' }) < 0
            ? raw.EnumerateRunes().Select(rune => rune.ToString()).ToArray() : Loc.SplitLocaleList(raw);
        var extra = NameDB.GetNames(key + "." + Loc.CurrentLangCode);
        return extra.Length == 0 ? builtIn : builtIn.Concat(extra).Distinct().ToArray();
    }
    internal static string GeneratePersonName(RandomNumberGenerator rng)
    {
        var first = RecruitNames("person.firstnames");
        var last = RecruitNames("person.lastnames");
        if (first.Length == 0 || last.Length == 0) return Loc.Tr("compname.employee");
        string firstPart = first[rng.RandiRange(0, first.Length - 1)];
        string lastPart = last[rng.RandiRange(0, last.Length - 1)];
        // Both Chinese catalogs inherited the original reversed key meanings (firstnames contains surnames).
        return Loc.ChineseNamePools ? Loc.FormatPersonName(lastPart, firstPart) : Loc.FormatPersonName(firstPart, lastPart);
    }

    public const int TalentDrawPrice = 5000;
    internal const int BulkTalentDrawCount = 1000;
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

    // Six of 24 outcomes award the trait. Six divides evenly across 1, 2 or 3 lower grades.
    internal static int RollMatchedPay(int rank, int roll) => rank is >= 2 and <= 4 && roll < 6 ? 1 + roll % (rank - 1) : 0;

    internal enum DrawStatus { Ready, Full, ShortOfFunds, Cancelled }
    private bool _hiring;
    private readonly List<Employee> _pendingTalent = new();
    private IReadOnlyList<Employee> _pendingView;
    internal IReadOnlyList<Employee> PendingTalent => _pendingView ??= _pendingTalent.AsReadOnly();
    internal int TalentLuck { get; private set; }

    internal DrawStatus TalentAvailability(int count)
    {
        if (_hiring || _pendingTalent.Count != 0 || count is not (1 or 10 or BulkTalentDrawCount)) return DrawStatus.Cancelled;
        return _res.Money >= TalentDrawPrice * count ? DrawStatus.Ready : DrawStatus.ShortOfFunds;
    }

    private RoomManager _rooms;
    // 外部雇佣价格（根据等级，Mod 可通过 BalanceModDB 覆盖）
    private float GetHireCost(int level)
    {
        float[] defaults = { 5000, 20000, 80000, 300000, 800000 };
        int idx = Mathf.Min((level + 1) / 2, defaults.Length - 1);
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
        var profile = gm.Founder;
        int[] levels = { profile.Programming, profile.Art, profile.Audio, profile.Network, profile.AI, profile.Planning };
        foreach (var skill in Employee.CareerSkills) founder.SetSkill(skill, levels[(int)skill]);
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
            BirthMonth = _gm.GameMonth - 25 * 12,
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

    // Story and acquisition recruits roll their own tier when no draw tier is supplied.
    private Employee GenerateRecruit(int? drawLevel, int? proposedId)
    {
        using var rng = new RandomNumberGenerator();
        var emp = CreateEmployee(GeneratePersonName(rng), drawLevel ?? 0, proposedId);

        emp.BirthMonth = _gm.GameMonth - rng.RandiRange(19 * 12, 56 * 12 - 1);

        int rank = drawLevel ?? (rng.RandiRange(0, 99) switch { < 80 => 1, < 95 => 2, < 99 => 3, _ => 4 });
        emp.RollSpecialty(rank, false, rng);
        emp.Salary = Employee.StartingPay(rank);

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
        foreach (var e in Departures) next = Math.Max(next, e.Id + 1);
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
                    using var rng = new RandomNumberGenerator();
                    e.RollSpecialty(rank, true, rng);
                    e.Name = "零号 / Zero";
                }
                e.MatchedPayRank = RollMatchedPay(rank, nextBelow(24));
                if (e.MatchedPayRank > 0) e.Salary = Employee.StartingPay(e.MatchedPayRank);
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

    internal int PassAllCandidates()
    {
        if (_hiring) return 0;
        int count = _pendingTalent.Count;
        _pendingTalent.Clear();
        TalentLuck = Math.Min(MaxTalentLuck, TalentLuck + count);
        return count;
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
        if (e.IsRetirementDue(_gm.GameMonth))
        {
            _pendingTalent.Remove(e);
            return DrawStatus.Cancelled;
        }
        if (_rooms.FreeWorkstations == 0) return DrawStatus.Full;
        _hiring = true;
        try { return CommitHire(e, 0, signing: true); }
        finally { _hiring = false; }
    }

    // Scripted hires retain their own price and do not consume pending draw decisions.
    public bool HireEmployee(Employee emp)
    {
        if (emp == null) return false;
        int level = emp.GetHighestLevel();
        float cost = GetHireCost(level);
        if (_gm.HasLegendaryLegacy && level >= 6) cost *= 0.5f;
        return HireAtPrice(emp, cost) == DrawStatus.Ready;
    }

    internal DrawStatus HireAtPrice(Employee emp, float cost)
    {
        if (_hiring || emp == null || Employees.Contains(emp) || _pendingTalent.Contains(emp)) return DrawStatus.Cancelled;
        if (_rooms.FreeWorkstations == 0) return DrawStatus.Full;
        _hiring = true;
        try { return CommitHire(emp, cost, signing: false); }
        finally { _hiring = false; }
    }

    private DrawStatus CommitHire(Employee emp, float cost, bool signing)
    {
        var hook = new Dictionary<string, object> { ["employee"] = emp, ["cost"] = cost };
        ModAPI.FireHooks(ModAPI.GameHook.BeforeEmployeeHire, hook);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeEmployeeHire, hook)) return DrawStatus.Cancelled;
        var hired = ModEventBus.EmployeeHireArgs(emp);
        if (ModEventBus.IsVetoed(hired) || Employees.Contains(emp)) return DrawStatus.Cancelled;
        emp.EnsureCareerAge(_gm.GameMonth);
        if (emp.IsRetirementDue(_gm.GameMonth)) return DrawStatus.Cancelled;
        if (_rooms.FreeWorkstations == 0) return DrawStatus.Full;
        if (signing)
        {
            // A hook may have loaded a different draft or filled the last seat.
            if (!_pendingTalent.Contains(emp)) return DrawStatus.Cancelled;
            _pendingTalent.Remove(emp);
            TalentLuck = 0;
        }
        else if (cost > 0 && !_res.SpendMoney(cost, "salary")) return DrawStatus.ShortOfFunds;

        if (emp.Id < 2 || Employees.Any(e => e.Id == emp.Id) || _pendingTalent.Any(e => e.Id == emp.Id))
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

    internal bool CanMakeCrisisLayoffs => Employees.Any(employee => employee.CanLeaveVoluntarily);

    internal bool TryMakeCrisisLayoffs()
    {
        var candidates = Employees.Where(employee => employee.CanLeaveVoluntarily).OrderByDescending(employee => employee.Salary)
            .ThenBy(employee => employee.Id).ToArray();
        int quota = (candidates.Length + 4) / 5;
        int dismissed = 0;
        foreach (var employee in candidates)
        {
            if (employee.CanLeaveVoluntarily && RemoveFromCompany(employee, playerDismissal: true)) dismissed++;
            if (dismissed == quota) break;
        }
        return dismissed > 0;
    }

    internal Employee[] RetireDueEmployees()
    {
        int month = _gm.GameMonth;
        _pendingTalent.RemoveAll(candidate => candidate.IsRetirementDue(month));
        return Employees.Where(employee => employee.IsRetirementDue(month)).ToArray()
            .Where(employee => RemoveFromCompany(employee, playerDismissal: false, retirement: true)).ToArray();
    }

    private bool RemoveFromCompany(Employee emp, bool playerDismissal, bool retirement = false)
    {
        if (emp == null || (!retirement && !playerDismissal && !emp.CanLeaveVoluntarily) || !Employees.Contains(emp)) return false;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeEmployeeLeave);
        if (!retirement && ModAPI.IsCancelled(ModAPI.GameHook.BeforeEmployeeLeave)) return false;
        if (!Employees.Contains(emp)) return false; // A leave hook may already have removed this employee.
        if (playerDismissal && emp.Id != 1)
            GetParent<GameManager>().Endings?.NoteLayoff(Employees.Sum(employee => employee.Salary));
        RecordDeparture(emp, retirement ? DepartureReason.Retired : playerDismissal ? DepartureReason.Dismissed : DepartureReason.Left);
        if (playerDismissal && emp.Id == 1) Services.AchievementManager?.TrackFiredCEO();
        Services.AchievementManager?.OnEmployeeChanged(Employees.Count);
        ModAPI.FireHooks(ModAPI.GameHook.AfterEmployeeLeave);
        _rooms.ScheduleRosterRefresh();
        if (!retirement) _gm.CheckEmptyOfficeEnding();
        return true;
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
        foreach (var employee in Employees)
        {
            employee.MonthsEmployed++;
            if (employee.MonthsEmployed % 12 == 0) employee.GrowCareerSkill();
        }
        // Each payroll employee has one work or recovery entry, even for overlapping team rosters.
        var unassigned = Employees.ToHashSet();
        float fatigueBase = BalanceModDB.Get("fatigue.monthly_gain", 3f);
        foreach (var team in activeTeams)
        {
            if (team.Task == TeamTask.None) continue;

            foreach (var emp in team.Members)
            {
                if (!unassigned.Remove(emp)) continue;


                if (emp.TrainingLeaveMonths > 0 || emp.OnVacation) continue;

                // 疲劳增长（受特质影响，Mod 可通过 BalanceModDB 覆盖基础值）
                float gain = (fatigueBase * emp.GetTraitFatigueMod() - (emp.IsCaptain ? 1.5f : 0f)) *
                    team.MonthlyWorkShare(_gm.WorkMonthDays);
                emp.Fatigue = Mathf.Clamp(emp.Fatigue + gain, 0, 100);

                // 队长加成
                bool hasCaptainBonus = team.Captain != null && team.Captain != emp &&
                                       team.Captain.CanMentor;

                foreach (var skill in Employee.CareerSkills)
                {
                    bool matched = IsSkillMatched(skill, team.Task, team);
                    int baseExp = matched ? 15 : 3;
                    if (hasCaptainBonus) baseExp = (int)(baseExp * 1.1f);
                    emp.AddExp(skill, baseExp, matched);
                }
            }
        }

        // Lounge and furniture both scale the existing five-point idle recovery.
        float idleRecovery = 5f * (1f + _rooms.GetFatigueRecoveryBonus() + _rooms.FurniturePoints(OfficeEffect.Recovery) * 0.01f);
        foreach (var emp in Employees)
        {
            // TrainEmployee already applied training relief when the leave started.
            if (emp.TrainingLeaveMonths > 0)
            {
                // Slots from before dated leave return at their original monthly settlement.
                if (emp.TrainingReturnDay == 0 && --emp.TrainingLeaveMonths == 0) FinishTraining(emp, new System.Random(unchecked(emp.Id * 397 + emp.LastTrainAbsoluteMonth)).Next());
            }
            else if (unassigned.Contains(emp) || emp.OnVacation)
                emp.Fatigue = Mathf.Max(0, emp.Fatigue - idleRecovery);
        }
        ModAPI.FireHooks(ModAPI.GameHook.AfterMonthlyExpSettle);
    }

    internal void ReturnTrainees(int today)
    {
        foreach (var employee in Employees)
        {
            if (employee.TrainingReturnDay <= 0 || employee.TrainingReturnDay > today) continue;
            employee.TrainingReturnDay = 0;
            employee.TrainingLeaveMonths = 0;
            FinishTraining(employee, employee.TrainingRoll);
            employee.TrainingRoll = 0;
        }
    }

    private void FinishTraining(Employee employee, int roll)
    {
        var eligible = Employee.CareerSkills.Where(s => employee.GetSkillLevel(s) < 10).ToArray();
        if ((roll & 1) != 0 || eligible.Length == 0)
        {
            _gm.ShowToast(Loc.Tr("training.return"), Loc.TrF("training.no_growth", employee.DisplayName), WorkspaceUi.Muted);
            return;
        }
        var skill = eligible[new System.Random((int)((uint)roll >> 1)).Next(eligible.Length)];
        int level = employee.GetSkillLevel(skill) + 1;
        employee.GainCareerLevel(skill);
        if (employee.CareerTarget == employee.Profession) employee.ChooseCareer(employee.Profession);
        employee.LastGrowthSkill = skill;
        string message = Loc.TrF("training.gained", employee.DisplayName, skill.Name(), level);
        employee.AddMemory(message);
        if (employee.IsFounder) _gm.ShowToast(Loc.Tr("training.return"), message, WorkspaceUi.Accent);
        else { employee.TrainingPaySkill = skill; _gm.RequestTrainingRaise(employee); }
    }

    public void RemoveEmployee(Employee emp)
    {
        if (emp == null || !Employees.Contains(emp)) return;
        RecordDeparture(emp, DepartureReason.Left);
        Services.AchievementManager?.OnEmployeeChanged(Employees.Count);
        _rooms.ScheduleRosterRefresh();
        _gm.CheckEmptyOfficeEnding();
    }

    private void RecordDeparture(Employee employee, DepartureReason reason)
    {
        _gm.RemoveSoftwareLead(employee);
        var teams = GetNode<TeamManager>("../TeamManager");
        Departures.Add(new(employee.Id, employee.Name ?? "", teams.TeamOf(employee)?.Name, _gm.GameMonth, reason, employee.MatchedPayRank));
        teams.RemoveFromAllTeams(employee);
        employee.TeamName = null;
        employee.IsCaptain = false;
        Employees.Remove(employee);
        foreach (var project in Services.GameDevManager.Projects)
            if (!project.IsReleased && project.StagePlan != null) teams.ReconcilePlanningRoster(project, Employees);
        _res.TotalEmployees = Employees.Count;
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
