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
        if (records == null || records.Any(r => r == null || r.Name == null || r.Month < 0 || !Enum.IsDefined(r.Reason) ||
            (r.Adviser || r.AgeAtDeparture != 0) && r.Reason != DepartureReason.Retired || r.AgeAtDeparture < 0))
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

    public static int TalentDrawPrice => EmployeeStaffingCosts.PublicRecruitmentFee;
    internal const int BulkTalentDrawCount = 1000;
    internal const int ZeroTalentDenominator = 50_000;
    internal static bool IsZeroRoll(int roll) => roll == 0; // One winning integer in [0, 50_000).
    internal const int MaxTalentLuck = 200;
    // Keep the integer draw weights for deterministic saves and replays.
    internal const int TalentRankDenominator = 2_000_000;
    private static int RankWeight(int rank, int luck)
    {
        const int sr = 300_000, ssr = 80_000, ur = 200;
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
    // Retired draft UI ABI. There is no luck state or rank effect.
    internal int TalentLuck => 0;

    internal static long RecruitmentPrice(int count, SkillType? role) => (long)Math.Ceiling(
        EmployeeStaffingCosts.Recruitment(count) * (role.HasValue ? (double)StaffPolicy.Current.TargetedRecruitmentMultiplier : 1));

    internal DrawStatus TalentAvailability(int count, SkillType? role = null)
    {
        if (_hiring || count < 1 || count > BulkTalentDrawCount || count + _pendingTalent.Count > BulkTalentDrawCount) return DrawStatus.Cancelled;
        return _res.CanAffordRecruitment(RecruitmentPrice(count, role)) ? DrawStatus.Ready : DrawStatus.ShortOfFunds;
    }

    private RoomManager _rooms;
    // 外部雇佣价格（根据等级，Mod 可通过 BalanceModDB 覆盖）
    internal static float GetHireCost(int level)
    {
        float baseCost = EmployeeStaffingCosts.ExternalHire(level);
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
        var founder = Employees.FirstOrDefault(e => e.IsFounder);
        if (founder == null) return;
        // 开局技能取自创始人配置
        var profile = _gm.Founder;
        GameManager.SeedFounderManagement(founder, profile.Management, preserveGrowth: false);
        int[] levels = { profile.Programming, profile.Art, profile.Audio, profile.Network, profile.AI, profile.Planning };
        foreach (var skill in Employee.CareerSkills) founder.SetSkill(skill, levels[(int)skill]);
        var talent = founder.Talent;
        var domains = (profile.PrimaryDomain, profile.SecondaryDomain1, profile.SecondaryDomain2);
        (talent.PrimaryDomain, talent.SecondaryDomain1, talent.SecondaryDomain2) =
            TalentProgression.ValidSpecializations(domains.PrimaryDomain, domains.SecondaryDomain1, domains.SecondaryDomain2)
                ? domains : (TalentDomain.Game, TalentDomain.None, TalentDomain.None);
        foreach (var ability in Enum.GetValues<TalentAbility>().Where(TalentProgression.IsNonGameAbility))
        {
            int points = talent.HasSpecializationFor(ability) ? profile.InitialNonGameAbilityPoints.GetValueOrDefault(ability) : 0;
            talent.SetAbility(ability, Math.Clamp(points, 0, 10) * 10);
        }
        talent.EvaluateRank();
        founder.SyncGameSkills();
    }

    internal bool ConfirmFounderSpecializations(TalentDomain primary, TalentDomain secondary1 = TalentDomain.None,
        TalentDomain secondary2 = TalentDomain.None)
    {
        var founder = Employees.FirstOrDefault(employee => employee.IsFounder);
        if (!_gm.Founder.HasCreated || _gm.ModDecisionReadOnly || founder == null ||
            !founder.Talent.ConfirmFounderSpecializations(primary, secondary1, secondary2)) return false;
        founder.SyncGameSkills();
        return true;
    }

    internal TalentAbility? SettleFounderPractice(int seed, int year, int closingMonth)
    {
        var founder = Employees.FirstOrDefault(employee => employee.IsFounder);
        if (founder == null || closingMonth < 0) return null;
        int month = closingMonth % 12 + 1;
        var gained = founder.Talent.SettleFounderPractice(year, closingMonth, StudioLegacy.PracticeChance,
            StudioLegacy.PracticeRoll(seed, year, month, 0xA732u), StudioLegacy.PracticeRoll(seed, year, month, 0xC829u));
        if (gained is TalentAbility ability)
        {
            founder.SyncGameSkills();
            if (Enum.IsDefined((SkillType)ability)) founder.LastGrowthSkill = (SkillType)ability;
        }
        return gained;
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
        using var rng = IndustryReplay.GodotStream(drawLevel.HasValue ? "public-talent-skills" : "recruit");
        using var nameDraw = IndustryReplay.RecruitNameStream(drawLevel.HasValue);
        var emp = CreateEmployee(GeneratePersonName(nameDraw ?? rng), drawLevel ?? 0, proposedId);

        emp.BirthMonth = _gm.GameMonth - rng.RandiRange(19 * 12, 56 * 12 - 1);

        int rank = drawLevel ?? (rng.RandiRange(0, 99) switch { < 80 => 1, < 95 => 2, < 99 => 3, _ => 4 });
        emp.RollSpecialty(rank, false, rng);
        emp.Talent.PotentialThousandths = rng.RandiRange(700, 1400); // Numeric §4.2
        emp.Talent.EvaluateRank();
        emp.SyncGameSkills();
        emp.Salary = _gm.StaffStartingPay(emp);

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
        int next = Math.Max(_nextId, _gm.NextTalentShareholderId);
        foreach (var e in Employees) next = Math.Max(next, e.Id + 1);
        foreach (var e in Departures) next = Math.Max(next, e.Id + 1);
        foreach (var e in _pendingTalent) next = Math.Max(next, e.Id + 1);
        return next;
    }

    internal DrawStatus DrawCandidates(int count, out IReadOnlyList<Employee> candidates, SkillType? role = null) =>
        DrawCandidatesWithRandom(count, IndustryReplay.PublicTalentRoll, out candidates, role);

    internal DrawStatus DrawCandidatesWithRandom(int count, Func<int, int> nextBelow, out IReadOnlyList<Employee> candidates, SkillType? role = null)
    {
        candidates = Array.Empty<Employee>();
        var status = TalentAvailability(count, role);
        if (status != DrawStatus.Ready) return status;
        _hiring = true;
        try
        {
            int firstId = NextAvailableId();
            var batch = new Employee[count];
            for (int i = 0; i < count; i++)
            {
                int rank = TalentRankAt(nextBelow(TalentRankDenominator), 0);
                var e = GenerateRecruit(rank, firstId + i);
                if (role is { } specialty) e.AlignRecruitmentRole(specialty);
                e.Salary = _gm.StaffStartingPay(e);
                batch[i] = e;
            }
            if (!_res.SpendRecruitment(RecruitmentPrice(count, role))) return DrawStatus.ShortOfFunds;
            _pendingTalent.AddRange(batch);
            _nextId = firstId + count;
            candidates = Array.AsReadOnly(batch);
            return DrawStatus.Ready;
        }
        finally { _hiring = false; }
    }

    internal bool PassCandidate(Employee e)
    {
        if (_hiring || e.SignedForStartMonth >= 0 || !_pendingTalent.Remove(e)) return false;
        return true;
    }

    internal int PassAllCandidates()
    {
        if (_hiring) return 0;
        return _pendingTalent.RemoveAll(e => e.SignedForStartMonth < 0);
    }

    internal void RestoreTalentDraft(int luck, IEnumerable<Employee> pending)
    {
        // Snapshot first: the caller may pass our own read-only view during a round trip.
        var restored = pending?.Where(e => e != null && !Employees.Contains(e)).Distinct().ToArray();
        _pendingTalent.Clear();
        if (restored != null) _pendingTalent.AddRange(restored);
    }

    internal DrawStatus SignCandidate(Employee e, Team studioTeam = null)
    {
        if (_hiring || e.SignedForStartMonth >= 0 || !_pendingTalent.Contains(e)) return DrawStatus.Cancelled;
        if (e.IsRetirementDue(_gm.GameMonth))
        {
            _pendingTalent.Remove(e);
            return DrawStatus.Cancelled;
        }
        if (studioTeam != null && _gm.TeamStudioVacancies(studioTeam) == 0) return DrawStatus.Full;
        if (studioTeam == null && _rooms.FreeWorkstations == 0)
        {
            e.SignedForStartMonth = _gm.GameMonth;
            return DrawStatus.Ready;
        }
        _hiring = true;
        try { return CommitHire(e, 0, signing: true, studioTeam: studioTeam); }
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
        if (_rooms.FreeWorkstations == 0 && !_gm.EcoOfficeHasOffer(emp.Hr.MarketPersonId)) return DrawStatus.Full;
        _hiring = true;
        try { return CommitHire(emp, cost, signing: false); }
        finally { _hiring = false; }
    }

    private DrawStatus CommitHire(Employee emp, float cost, bool signing, Team studioTeam = null)
    {
        var hook = new Dictionary<string, object> { ["employee"] = emp, ["cost"] = cost };
        ModAPI.FireHooks(ModAPI.GameHook.BeforeEmployeeHire, hook);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeEmployeeHire, hook)) return DrawStatus.Cancelled;
        var hired = ModEventBus.EmployeeHireArgs(emp);
        if (ModEventBus.IsVetoed(hired) || Employees.Contains(emp)) return DrawStatus.Cancelled;
        emp.EnsureCareerAge(_gm.GameMonth);
        if (emp.IsRetirementDue(_gm.GameMonth)) return DrawStatus.Cancelled;
        if (studioTeam == null ? _rooms.FreeWorkstations == 0 && (signing || !_gm.EcoOfficeHasOffer(emp.Hr.MarketPersonId)) : _gm.TeamStudioVacancies(studioTeam) == 0) return DrawStatus.Full;
        if (signing)
        {
            // A hook may have loaded a different draft or filled the last seat.
            if (!_pendingTalent.Contains(emp)) return DrawStatus.Cancelled;
            _pendingTalent.Remove(emp);
            emp.SignedForStartMonth = -1;
        }
        else if (cost > 0 && !_res.SpendMoney(cost, "salary")) return DrawStatus.ShortOfFunds;

        if (emp.Id < 2 || Employees.Any(e => e.Id == emp.Id) || _pendingTalent.Any(e => e.Id == emp.Id))
            emp.Id = NextAvailableId();
        _nextId = Math.Max(_nextId, emp.Id + 1);
        emp.SyncGameSkills();
        Employees.Add(emp);
        if (studioTeam != null) GetNode<TeamManager>("../TeamManager").AddToTeam(studioTeam, emp);
        _res.TotalEmployees = Employees.Count;
        Services.AchievementManager?.OnEmployeeChanged(Employees.Count);
        _gm.GetNodeOrNull<TutorialManager>("TutorialManager")?.NotifyAction("employee_hired");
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
    internal bool TransferEmployee(Employee emp, Func<bool> sign) => RemoveFromCompany(emp, false, acceptTransfer: sign);

    internal bool TransferFoundingTeam(Employee[] staff, Func<bool> incorporate, Action registerFounders)
    {
        // Complete every departure veto before funding the company, then commit the fixed roster.
        bool Eligible(Employee employee) => employee.CanLeaveVoluntarily && Employees.Contains(employee) &&
            !employee.IsRetirementDue(_gm.GameMonth) && !employee.ConsideringOffer && employee.PendingRaise == null;
        if (staff.Length < 2 || staff.Distinct().Count() != staff.Length || !staff.All(Eligible) ||
            !staff.All(employee => F19CanBeginDeparture(employee, false)) || !staff.All(Eligible) || !incorporate()) return false;
        foreach (var employee in staff) RecordDeparture(employee, DepartureReason.Left);
        registerFounders();
        Services.AchievementManager?.OnEmployeeChanged(Employees.Count);
        _rooms.ScheduleRosterRefresh();
        foreach (var _ in staff) ModAPI.FireHooks(ModAPI.GameHook.AfterEmployeeLeave);
        return true;
    }
    public void DismissEmployee(Employee emp) => DismissEmployee(emp, EmployeeStaffingCosts.OrdinarySeveranceTerms);
    internal bool DismissEmployee(Employee emp, EmpireTerms terms) => RemoveFromCompany(emp, playerDismissal: true, terms: terms);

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

    internal void DropRetirementAgeCandidates() => _pendingTalent.RemoveAll(candidate => candidate.IsRetirementDue(_gm.GameMonth));

    internal bool RetireEmployee(Employee employee) => RemoveFromCompany(employee, playerDismissal: false, retirement: true);

    private bool RemoveFromCompany(Employee emp, bool playerDismissal, bool retirement = false, Func<bool> acceptTransfer = null, EmpireTerms terms = EmployeeStaffingCosts.OrdinarySeveranceTerms, bool talentGroupDeparture = false, bool prepaidDismissal = false)
    {
        if (emp == null || (!retirement && !playerDismissal && !emp.CanLeaveVoluntarily) || !Employees.Contains(emp)) return false;
        if (!prepaidDismissal && !F19CanBeginDeparture(emp, retirement)) return false;
        if (acceptTransfer != null && !acceptTransfer()) return false;
        if (!retirement && !playerDismissal && acceptTransfer == null)
            PayVoluntaryTrainingCompensation(emp);
        var layoff = playerDismissal ? _gm.EmpireStaffBeforeDismissal(emp) : null;
        if (playerDismissal && !prepaidDismissal && !_res.SpendMoney(_gm.StaffDismissalCost(emp, terms), "salary"))
            return false;
        if (playerDismissal && _gm.StaffTeamOf(emp) is { } team)
            _gm.ApplyColleagueLayoff(emp, team.Members.Where(staff => staff != emp).ToArray());
        if (!retirement && acceptTransfer == null) _gm.ReleaseEmployeeToTalentMarket(emp);
        var followers = !retirement && !playerDismissal && !talentGroupDeparture ? _gm.TalentDepartureFollowers(emp) : Array.Empty<Employee>();
        RecordDeparture(emp, retirement ? DepartureReason.Retired : playerDismissal ? DepartureReason.Dismissed : DepartureReason.Left);
        foreach (var follower in followers) RemoveFromCompany(follower, playerDismissal: false, talentGroupDeparture: true);
        if (layoff is {} before) _gm.RecordEmpireStaffExit(before.Kind, 1, terms, before.Unit, before.Company);
        if (playerDismissal && emp.Id == 1) Services.AchievementManager?.TrackFiredCEO();
        Services.AchievementManager?.OnEmployeeChanged(Employees.Count);
        ModAPI.FireHooks(ModAPI.GameHook.AfterEmployeeLeave);
        _rooms.ScheduleRosterRefresh();
        return true;
    }

    /// <summary>
    /// 发放工资（每月）
    /// </summary>
    public void PaySalaries()
    {
        foreach (var employee in Employees) _gm.F19PracticeManagement(employee);
        float total = Employees.Sum(e => _gm.IndustryPayrollCost(e)) + _gm.F19EarnedOvertime;
        GetParent<GameManager>().BillStudioWages(total);
        _gm.F19BillSocialInsurance((float)Employees.Sum(_gm.F19EmployeeSocialInsurance) + _gm.F19DepartedOvertimeInsurance());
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
        foreach (var employee in Employees) employee.MonthsEmployed++;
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

                float attendance = team.MonthlyWorkShare(_gm.WorkMonthDays) * team.ProductionAttendance(emp, _gm.WorkMonthDays);
                if (attendance <= 0) continue;
                if (_gm.HasIndustryCampaign) _gm.RecordPlayerCareerWork(emp, attendance);
                float efficiency = emp.GetTraitEfficiencyMod() * emp.GetSatisfactionEfficiencyMod() * (1 - emp.Fatigue / 100);
                if (!emp.IsFounder || !_gm.HasIndustryCampaign)
                {
                    foreach (var skill in Employee.CareerSkills)
                    {
                        if (!IsSkillMatched(skill, team.Task, team)) continue;
                        if (emp.GrowTalent((TalentAbility)skill, attendance, efficiency, HasTalentMentor(emp, team, skill)))
                            emp.LastGrowthSkill = skill;
                    }
                }

                // 疲劳增长（受特质影响，Mod 可通过 BalanceModDB 覆盖基础值）
                float gain = (fatigueBase * emp.GetTraitFatigueMod() - (emp.IsCaptain ? 1.5f : 0f)) * attendance;
                gain *= _gm.StaffWorkHoursShare(emp);
                emp.Fatigue = Mathf.Clamp(emp.Fatigue + gain, 0, 100);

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
                emp.Fatigue = Mathf.Max(0, emp.Fatigue - (idleRecovery + 5f *
                    _gm.StudioBenefit(teamMgr.TeamOf(emp), emp, BonusRoom.Lounge, StudioPeriod.Settlement)) * _gm.ClimateRecovery(emp));
        }
        EvaluateMonthlyTalentRanks();
        ModAPI.FireHooks(ModAPI.GameHook.AfterMonthlyExpSettle);
    }

    internal void ReturnTrainees(int today)
    {
        foreach (var employee in Employees)
        {
            if (employee.TrainingPaySkill != null && employee.CanProposeRaise(_gm.GameMonth))
                _gm.RequestTrainingRaise(employee);
            if (employee.TrainingReturnDay <= 0 || employee.TrainingReturnDay > today) continue;
            employee.TrainingReturnDay = 0;
            employee.TrainingLeaveMonths = 0;
            FinishTraining(employee, employee.TrainingRoll);
            employee.TrainingRoll = 0;
        }
    }

    private void FinishTraining(Employee employee, int roll)
    {
        if (employee.Hr.TrainingAbility is int ability && Enum.IsDefined((TalentAbility)ability))
        {
            FinishAbilityTraining(employee, (TalentAbility)ability, roll);
            return;
        }
        employee.Hr.TrainingAbility = null;
        if (employee.SelectedTrainingSkill is { } selected)
        {
            FinishDirectedTraining(employee, selected, roll);
            return;
        }
        var eligible = Employee.CareerSkills.Where(s => employee.GetSkillLevel(s) < 10).ToArray();
        if ((roll & 1) != 0 || eligible.Length == 0)
        {
            _gm.ShowToast(Loc.Tr("training.return"), Loc.TrF("training.no_growth", employee.DisplayName), WorkspaceUi.Muted);
            return;
        }
        var skill = eligible[new System.Random((int)((uint)roll >> 1)).Next(eligible.Length)];
        int gained = employee.GrowTrainingTalent(skill);
        if (gained <= 0)
        {
            _gm.ShowToast(Loc.Tr("training.return"), Loc.TrF("training.no_growth", employee.DisplayName), WorkspaceUi.Muted);
            return;
        }
        string message = Loc.TrF("talent.levels.training_exp", employee.DisplayName, skill.Name(), gained);
        employee.AddMemory(message);
        if (employee.IsFounder) _gm.ShowToast(Loc.Tr("training.return"), message, WorkspaceUi.Accent);
        else { employee.TrainingPaySkill = skill; _gm.RequestTrainingRaise(employee); }
    }

    public void RemoveEmployee(Employee emp)
    {
        if (emp == null || !Employees.Contains(emp)) return;
        PayVoluntaryTrainingCompensation(emp);
        _gm.ReleaseEmployeeToTalentMarket(emp);
        RecordDeparture(emp, DepartureReason.Left);
        Services.AchievementManager?.OnEmployeeChanged(Employees.Count);
        _rooms.ScheduleRosterRefresh();
    }

    private void RecordDeparture(Employee employee, DepartureReason reason)
    {
        _gm.CloseTalentEquity(employee);
        _gm.ResolveInboxItem(InboxEventKind.TalentDepartureIntent, employee.Id.ToString());
        _gm.ResolveInboxItem(InboxEventKind.TalentPoaching, employee.Id.ToString());
        if (reason == DepartureReason.Left)
            _gm.RecordInboxItem(InboxEventKind.TalentDeparted, employee.Id.ToString(), employee.DisplayName, _gm.GameMonth.ToString());
        _gm.RemoveSoftwareAssignments(employee);
        var teams = GetNode<TeamManager>("../TeamManager");
        bool retiring = reason == DepartureReason.Retired;
        Departures.Add(new(employee.Id, employee.Name ?? "", teams.TeamOf(employee)?.Name, _gm.GameMonth, reason, employee.Talent.Rank,
            Adviser: retiring && employee.RetirementArrangement == RetirementPlan.Adviser,
            AgeAtDeparture: retiring ? employee.AgeYears(_gm.GameMonth) : 0));
        teams.RemoveFromAllTeams(employee);
        employee.TeamName = null;
        employee.IsCaptain = false;
        Employees.Remove(employee);
        _gm.RefreshWorkplaceRoster();
        foreach (var colleague in Employees.Where(other => other.HoldsGrudgeAgainst(employee.Id)))
        {
            colleague.HoldingGrudge = false;
            colleague.GrudgeTargetId = -1;
        }
        if (employee.HoldingGrudge && Employees.Find(other => other.Id == employee.GrudgeTargetId) is { } target)
            target.IsGrudgeTarget = Employees.Any(other => other.HoldsGrudgeAgainst(target.Id));
        foreach (var project in Services.GameDevManager.Projects)
            if (!project.IsReleased && project.StagePlan != null) teams.ReconcilePlanningRoster(project, Employees);
        _res.TotalEmployees = Employees.Count;
    }

    private bool IsSkillMatched(SkillType skill, TeamTask task, Team team)
    {
        if (task == TeamTask.DevelopGame) return true; // All six skills contribute to game production and planning.
        if (task == TeamTask.DevelopEngine) return skill is SkillType.Program or SkillType.Art or SkillType.Audio;
        if (task == TeamTask.Refactor) return skill == SkillType.Program;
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
