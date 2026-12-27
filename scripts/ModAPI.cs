using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public static partial class ModAPI
{
    private static GameManager _gm;
    private static ResourceManager _res => _gm?.ResMgr;
    private static EmployeeManager _emp => Services.EmployeeManager;
    private static GameDevManager _dev => Services.GameDevManager;
    private static FanManager _fan => Services.FanManager;
    private static TechManager _tech => Services.TechManager;
    private static RoomManager _room => Services.RoomManager;
    private static TeamManager _team => Services.TeamManager;
    private static MarketTrendManager _trend => Services.MarketTrendManager;
    private static CompetitorAI _comp => Services.CompetitorAI;
    private static TechDebtManager _debt => Services.TechDebtManager;
    private static ServerManager _server => Services.ServerManager;
    private static StoryEvents _story => Services.StoryEvents;

    internal static bool DecisionReadOnly => _gm?.ModDecisionReadOnly == true;
    private static bool DeferDecisionWrite(Step6ModWriteKind kind, double value) => _gm?.DeferStep6ModWrite(kind, value) == true;

    public static void Init(GameManager gm) { if (!DecisionReadOnly && gm?.ModDecisionReadOnly != true) _gm = gm; }

    internal static void EndSession()
    {
        _gm = null;
        foreach (var handlers in _cancelHooks.Values) handlers.Clear();
        foreach (var handlers in _actionHooks.Values) handlers.Clear();
        foreach (var handlers in _cancelHooksEx.Values) handlers.Clear();
        foreach (var handlers in _actionHooksEx.Values) handlers.Clear();
        _monthlyCallbacks.Clear(); _eventCallbacks.Clear(); _scoreModifiers.Clear();
        _saveSerializers.Clear(); _saveDeserializers.Clear(); _features.Clear(); _disabledModFeatures.Clear();
    }

    // ═══════════════ 核心访问 ═══════════════
    public static GameManager GameManager => DecisionReadOnly ? null : _gm;
    public static ResourceManager Resource => DecisionReadOnly ? null : _res;
    public static EmployeeManager Employees => DecisionReadOnly ? null : _emp;
    public static GameDevManager Development => DecisionReadOnly ? null : _dev;
    public static FanManager Fans => DecisionReadOnly ? null : _fan;
    public static TechManager Tech => DecisionReadOnly ? null : _tech;
    public static RoomManager Room => DecisionReadOnly ? null : _room;
    public static TeamManager Teams => DecisionReadOnly ? null : _team;
    public static MarketTrendManager Market => DecisionReadOnly ? null : _trend;
    public static CompetitorAI Competitors => DecisionReadOnly ? null : _comp;
    public static TechDebtManager Debt => DecisionReadOnly ? null : _debt;
    public static ServerManager Server => DecisionReadOnly ? null : _server;
    public static StoryEvents Story => DecisionReadOnly ? null : _story;

    public static void Log(string msg) => DlcManager.Log("Mod", msg);

    // ═══════════════ 钩子上下文 ═══════════════
    public class HookContext
    {
        public Dictionary<string, object> Args { get; set; } = new();
        public object ReturnValue { get; set; }
        public bool ReturnValueSet { get; set; }

        public T Get<T>(string key, T fallback = default)
        {
            if (Args.TryGetValue(key, out var v) && v is T tv) return tv;
            return fallback;
        }
        public void Set(string key, object val) => Args[key] = val;
    }

    // ═══════════════ 资金 ═══════════════
    public static float GetMoney() => _res?.Money ?? 0;
    public static void SetMoney(float v) { if (!DeferDecisionWrite(Step6ModWriteKind.SetMoney, v) && _res != null) _res.SetCashDuringPlay(v); }
    public static void AddMoney(float v) { if (!DeferDecisionWrite(Step6ModWriteKind.AddMoney, v) && _res != null) _res.AddCashDuringPlay(v); }
    public static bool SpendMoney(float v, string reason) => DecisionReadOnly ? false : (_res?.SpendMoney(v, reason) ?? false);
    public static float GetMonthlyIncome() => _res?.MonthlyIncome ?? 0;
    public static float GetMonthlyExpense() => _res?.MonthlyExpense ?? 0;

    // ═══════════════ 灵感 ═══════════════
    public static float GetInspiration() => _res?.Inspiration ?? 0;
    public static float GetMaxInspiration() => _res?.MaxInspiration ?? 100;
    public static void AddInspiration(float v) { if (!DeferDecisionWrite(Step6ModWriteKind.AddInspiration, v) && _res != null) _res.GainInspiration(v); }
    public static void SetInspiration(float v) { if (!DeferDecisionWrite(Step6ModWriteKind.SetInspiration, v) && _res != null) _res.Inspiration = Mathf.Min(v, _res.MaxInspiration); }
    public static bool SpendInspiration(float v) => DecisionReadOnly ? false : (_res?.SpendInspiration(v) ?? false);

    // ═══════════════ 员工 ═══════════════
    public static int GetEmployeeCount() => _emp?.Employees.Count ?? 0;
    public static List<Employee> GetAllEmployees() => DecisionReadOnly ? new() : (_emp?.Employees ?? new());
    public static Employee GetEmployee(int id) => DecisionReadOnly ? null : (_emp?.Employees.Find(e => e.Id == id));
    public static void AddEmployee(Employee e) { if (!DecisionReadOnly) _emp?.HireAtPrice(e, 0); }
    public static void RemoveEmployee(Employee e) { if (!DecisionReadOnly) _emp?.RemoveEmployee(e); }
    public static void FireEmployee(Employee e) { if (!DecisionReadOnly) _emp?.DismissEmployee(e); }

    // ═══════════════ 粉丝 ═══════════════
    public static int GetCasualFans() => _fan?.CasualFans ?? 0;
    public static int GetDiehardFans() => _fan?.DiehardFans ?? 0;
    public static int GetTotalFans() => _fan?.TotalFans ?? 0;
    public static void AddCasualFans(int v) { if (!DeferDecisionWrite(Step6ModWriteKind.AddCasualFans, v) && _fan != null) _fan.ChangeFans(casual: v); }
    public static void AddDiehardFans(int v) { if (!DeferDecisionWrite(Step6ModWriteKind.AddDiehardFans, v) && _fan != null) _fan.ChangeFans(diehard: v); }
    public static bool HoldFanEvent(float cost) => DecisionReadOnly ? false : (_fan?.HoldFanEvent(cost) ?? false);
    public static int GetGuaranteedSales() => _fan?.GetGuaranteedSales() ?? 0;

    // ═══════════════ 公司 ═══════════════
    public static string GetCompanyName() => _gm?.Founder?.CompanyName ?? "";
    public static float GetPlayerTrust() => _dev?.PlayerTrust ?? 0;
    public static void SetPlayerTrust(float v) { if (!DeferDecisionWrite(Step6ModWriteKind.SetTrust, v) && _dev != null) _dev.PlayerTrust = Mathf.Clamp(v, 0, 100); }
    public static float GetReputation() => _dev?.PublisherReputation ?? 0;
    public static float GetSharePrice() => _dev?.SharePrice ?? 0;
    public static bool IsListed() => _dev?.IsListed ?? false;

    // ═══════════════ 时间 ═══════════════
    public static int GetMonth() => _gm?.GameMonth ?? 0;
    public static int GetCalendarYearAt(int month) => _gm?.CalendarYearAt(month) ?? 0;
    public static int GetYear() => _gm?.GameYear ?? 0;
    public static int GetMonthInYear() => _gm?.MonthInYear ?? 1;
    public static int GetTotalMonths() => _gm?.GameMonth ?? 0;
    public static bool IsPaused() => _gm?.Paused ?? false;
    public static void SetPaused(bool v) { if (!DecisionReadOnly && _gm != null) _gm.Paused = v; }
    public static void SetSpeed(float multiplier) { if (!DecisionReadOnly) _gm?.SetStudioMultiplier(multiplier); }
    public static void SetSpeed(int s) { if (!DecisionReadOnly) _gm?.SetGameSpeed(Mathf.Clamp(s, 1, 8)); }

    // ═══════════════ 项目 ═══════════════
    public static List<GameProject> GetCompletedProjects() => DecisionReadOnly ? new() : (_dev?.CompletedProjects ?? new());
    public static List<GameProject> GetActiveProjects() => DecisionReadOnly ? new() : (_dev?.Projects.Where(p => !p.IsReleased).ToList() ?? new());
    public static GameProject GetCurrentProject(Team team) => DecisionReadOnly ? null : (team?.CurrentProject);
    public static List<GameProject> GetAllProjects() => DecisionReadOnly ? new() : (_dev?.Projects ?? new());

    /// <summary>读取项目字段</summary>
    public static float GetProjectScore(GameProject p, string field) => field.ToLower() switch
    {
        "graphics" => p?.GraphicsScore ?? 0,
        "gameplay" => p?.GameplayScore ?? 0,
        "audio" => p?.AudioScore ?? 0,
        "story" => p?.StoryScore ?? 0,
        "network" => p?.NetworkScore ?? 0,
        "stability" => p?.StabilityScore ?? 0,
        "final" => p?.FinalScore ?? 0,
        "progress" => (p?.DevProgress ?? 0) * 100,
        "bug" => p?.BugCount ?? 0,
        "debt" => p?.TechDebt ?? 0,
        "sales" => p?.Sales ?? 0,
        "revenue" => p?.Revenue ?? 0,
        "months" => p?.MonthsSpent ?? 0,
        "hype" => p?.MarketingHype ?? 0,
        _ => 0
    };

    /// <summary>修改项目字段</summary>
    public static void SetProjectScore(GameProject p, string field, float value)
    {
        if (DecisionReadOnly) return;
        if (p == null) return;
        switch (field.ToLower())
        {
            case "graphics": p.GraphicsScore = Mathf.Clamp(value, 0, 100); break;
            case "gameplay": p.GameplayScore = Mathf.Clamp(value, 0, 100); break;
            case "audio": p.AudioScore = Mathf.Clamp(value, 0, 100); break;
            case "story": p.StoryScore = Mathf.Clamp(value, 0, 100); break;
            case "network": p.NetworkScore = Mathf.Clamp(value, 0, 100); break;
            case "stability": p.StabilityScore = Mathf.Clamp(value, 0, 100); break;
            case "bug": p.BugCount = Mathf.Max(0, (int)value); break;
            case "debt": p.TechDebt = Mathf.Clamp(value, 0, 100); break;
            case "progress": p.DevProgress = Mathf.Clamp(value / 100f, 0, 1); break;
            case "sales": p.Sales = Mathf.Max(0, (int)value); break;
            case "hype": p.MarketingHype = Mathf.Max(0, value); break;
        }
    }

    // ═══════════════ 科技 ═══════════════
    public static bool IsTechResearched(string techId) => _tech?.IsResearched(techId) ?? false;
    public static string[] GetWorldTechIds() => WorldTechCatalog.BuiltIn.Definitions.Select(definition => definition.Id)
        .Union(TechTreeData.AllTech.Keys, StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
    public static string[] GetWorldTechPrerequisites(string techId) => techId != null
        ? WorldTechCatalog.PrerequisitesFor(techId)?.ToArray() ?? Array.Empty<string>() : Array.Empty<string>();
    public static bool IsWorldTechAvailable(string techId) => _gm?.WorldTechnology.IsAvailable(techId) == true;
    public static WorldTechEvidence GetWorldTechOrigin(string techId) => IsWorldTechAvailable(techId)
        ? _gm.WorldTechnology.FirstEvidence(techId) : null;
    public static void UnlockTech(string techId) => TryUnlockTech(techId);
    internal static bool TryUnlockTech(string techId) => !DecisionReadOnly && _tech?.UnlockModTechnology(techId) == true;
    public static List<string> GetAllTechIds() => _tech?.AcquiredStudioTechIds().ToList() ?? new();


    // ═══════════════ 引擎 ═══════════════
    public static List<GameEngine> GetEngines() => DecisionReadOnly ? new() : (_gm?.Engines ?? new());
    public static void AddEngine(GameEngine e) { if (!DecisionReadOnly && _gm != null) _gm.Engines.Add(e); }
    public static int GetEngineGeneration() => _tech?.EngineGeneration ?? 1;

    // ═══════════════ 办公室 ═══════════════
    public static int GetOfficeTier() => _room != null ? (int)_room.CurrentTier : 0;
    public static void SetOfficeTier(int tier) { if (!DecisionReadOnly && _room != null && !_room.InStarterGarage && HouseData.Data.ContainsKey((HouseTier)tier)) _room.CurrentTier = (HouseTier)tier; }
    public static List<BonusRoom> GetBonusRooms() => DecisionReadOnly ? new() : (_room?.PurchasedBonusRooms.ToList() ?? new());
    public static void BuyBonusRoom(BonusRoom room) { if (!DecisionReadOnly) _room?.BuyBonusRoom(room); }

    // ═══════════════ 技术债务 ═══════════════
    public static float GetTotalDebt() => _debt?.ComputeTotalDebt() ?? 0;
    public static bool IsCrunchMode() => _debt?.CrunchMode ?? false;
    public static void SetCrunchMode(bool v) { if (!DecisionReadOnly && _debt != null) _debt.CrunchMode = v; }
    public static bool HasDebtCrashed() => _debt?.HasCrashed ?? false;
    public static float GetBugRateMultiplier() => _debt?.BugRateMultiplier ?? 1f;
    public static float GetDevSpeedPenalty() => _debt?.DevSpeedPenalty ?? 0;
    public static float GetFatiguePerMonth() => _debt?.FatiguePerMonth ?? 0;
    public static bool IsCrashRecovery() => _debt?.CrashRecoveryMonths > 0;

    // ═══════════════ 服务器 ═══════════════
    public static int GetServerTier() => _server != null ? (int)_server.CurrentTier : 0;
    public static bool UpgradeServer() => DecisionReadOnly ? false : (_server?.UpgradeServer() ?? false);
    public static int GetServerDemand() => _server?.CurrentDemand ?? 0;
    public static int GetServerCapacity() => _server?.TotalCapacity ?? 0;
    public static bool IsServerOverloaded() => _server?.IsOverloaded ?? false;
    public static float GetServerMonthlyCost() => _server?.MonthlyCost ?? 0;

    // ═══════════════ 工作室 DNA ═══════════════
    private static StudioDNA StudioDna => _gm?.GetNodeOrNull<StudioDNA>("StudioDNA");
    public static StudioDNA GetStudioDNA() => DecisionReadOnly ? null : StudioDna;
    public static float GetGenreProficiency(string genre)
    {
        var dna = StudioDna;
        if (dna == null || !Enum.TryParse<GameGenre>(genre, true, out var g)) return 0;
        return dna.GenreProficiency.GetValueOrDefault(g, 0);
    }
    public static float GetThemeProficiency(string theme)
    {
        var dna = StudioDna;
        if (dna == null || !Enum.TryParse<GameTheme>(theme, true, out var t)) return 0;
        return dna.ThemeProficiency.GetValueOrDefault(t, 0);
    }
    public static string GetStudioLabel() => StudioDna?.StudioLabel ?? "";
    public static List<string> GetUnlockedTags() => StudioDna?.UnlockedTags.ToList() ?? new();

    // ═══════════════ IP 宇宙 ═══════════════
    public static List<string> GetAllIPIds() => IPManager.AllIPs.Keys.ToList();
    public static IPUniverse GetIP(string id) => DecisionReadOnly ? null : (IPManager.AllIPs.GetValueOrDefault(id));
    public static IPUniverse CreateIP(string id, string name) => DecisionReadOnly ? null : (IPManager.GetOrCreate(id, name));
    public static int GetIPFanCount(string ipId) => IPManager.AllIPs.GetValueOrDefault(ipId)?.FanCount ?? 0;
    public static int GetIPHeatLevel(string ipId) => IPManager.AllIPs.GetValueOrDefault(ipId)?.HeatLevel ?? 0;
    public static float GetIPSalesBonus(string ipId) => IPManager.AllIPs.GetValueOrDefault(ipId)?.SalesBonus ?? 1f;
    public static void AddGameToIP(string ipId, string title, float score, string genre, string theme, bool isSequel)
    {
        if (DecisionReadOnly) return;
        IPManager.AllIPs.GetValueOrDefault(ipId)?.AddGame(title, score, genre, theme, isSequel);
    }

    // ═══════════════ 品牌系统 ═══════════════
    private static BrandSystem StudioBrand => _gm?.GetNodeOrNull<BrandSystem>("BrandSystem");
    public static BrandSystem GetBrandSystem() => DecisionReadOnly ? null : StudioBrand;
    public static float GetBrandCoherence()
    {
        var brand = StudioBrand;
        if (brand == null) return 0;
        var prop = brand.GetType().GetProperty("BrandCoherence");
        return prop != null ? (float)prop.GetValue(brand) : 0;
    }

    // ═══════════════ 经济系统 ═══════════════
    public static float GetIndustryReputation() => Services.EconomySystemEx?.IndustryReputation ?? 0;
    public static float GetCreativePotential() => Services.EconomySystemEx?.CreativePotential ?? 0;
    public static float GetMarketHeat() => Services.EconomySystemEx?.MarketHeatMultiplier ?? 1f;
    public static float GetCostIndex() => Services.EconomySystemEx?.CostIndex ?? 1f;

    // ═══════════════ 社区系统 ═══════════════
    public static float GetCommunityToxicity() => Services.CommunitySystemEx?.CommunityToxicity ?? 0;
    public static int GetPendingReviewCount() => Services.CommunitySystemEx?.PendingReviews?.Count ?? 0;

    // ═══════════════ 贷款系统 ═══════════════
    public static bool HasActiveLoan() => _gm?.Loan?.HasActiveLoan ?? false;
    public static bool TakeLoan(float amount, float maxLoan) => DecisionReadOnly ? false : (_gm?.FundStudioLoan(amount, maxLoan) ?? false);
    public static float GetLoanPrincipal() => _gm?.Loan?.Principal ?? 0;
    public static int GetLoanOverdueMonths() => _gm?.Loan?.OverdueMonths ?? 0;

    // ═══════════════ 活动项目 ═══════════════
    /// <summary>Creates a funded production project. The estimate is in base months.</summary>
    /// <returns>The registered project, or null if creation is unavailable or rejected.</returns>
    public static GameProject CreateProject(string name, GameGenre genre, GameTheme theme,
        Platform platform, float estimatedMonths, MarketingStrategy marketing,
        float marketingBudget, float scale = 0.5f, PriceModel priceModel = PriceModel.BuyToPlay) =>
        DecisionReadOnly ? null : _dev?.CreateProject(true, name, genre, theme, platform, estimatedMonths,
            marketing, marketingBudget, scale, priceModel);
    public static bool StartDevelopment(GameProject proj, Team team) => DecisionReadOnly ? false : (_dev?.StartDevelopment(proj, team) ?? false);
    public static void ReleaseGame(Team team) { if (!DecisionReadOnly) _dev?.ReleaseGame(team); }
    public static void DelayRelease(GameProject proj, int months) { if (!DecisionReadOnly) _dev?.DelayRelease(proj, months, 0); }

    // ═══════════════ 弹窗 ═══════════════
    public static void ShowToast(string title, string msg, Color? color = null) =>
        _gm?.ShowToast(title, msg, color ?? Colors.Gold);
    public static void ShowPopup(string title, string msg, Color? color = null)
    {
        if (!DecisionReadOnly) _gm?.ShowPopup(title, msg, color ?? Colors.White);
    }
    public static void ShowChoicePopup(string title, string desc, string optA, string optB,
        Action onA, Action onB, Color? color = null)
    {
        if (!DecisionReadOnly) _gm?.ShowChoicePopup(title, desc, optA, optB, onA, onB, color ?? Colors.White);
    }
    public static void ShowTriChoicePopup(string title, string desc, string optA, string optB, string optC,
        Action onA, Action onB, Action onC, Color? color = null)
    {
        if (!DecisionReadOnly) _gm?.ShowTriChoicePopup(title, desc, optA, optB, optC, onA, onB, onC, color ?? Colors.White);
    }

    // ═══════════════ 事件系统（钩子系统）═══════════════
    public enum GameHook
    {
        BeforeMonthEnd, AfterMonthEnd,
        BeforeProjectCreate, AfterProjectCreate,
        BeforeGameRelease, AfterGameRelease,
        BeforeEmployeeHire, AfterEmployeeHire,
        BeforeResearchComplete, AfterResearchComplete,
        BeforeSprint, AfterSprint,
        BeforeMarketing, AfterMarketing,
        OnGameStart, OnGameLoad,
        BeforeScoreCalc, AfterScoreCalc,
        BeforeMonthlySalary, AfterMonthlySalary,
        BeforeOfficeUpgrade, AfterOfficeUpgrade,
        BeforeServerUpgrade, AfterServerUpgrade,
        BeforeFanEvent, AfterFanEvent,
        BeforeLoanTaken, AfterLoanRepaid,
        BeforeEmployeeLeave, AfterEmployeeLeave,
        BeforeCrisisTrigger, AfterCrisisChoice,
        BeforeBlackSwan, AfterBlackSwanResponse,
        BeforeEngineLicense, AfterEngineLicense,
        OnCompanyIPO, OnCompanyBankruptcy,
        OnQuarterlyReport, OnYearlyReport,
        OnSaveGame, OnLoadGame,
        BeforeCompetitorUpdate, AfterCompetitorUpdate,
        BeforeMarketTrendTick, AfterMarketTrendTick,
        BeforeFanMonthlyUpdate, AfterFanMonthlyUpdate,
        BeforeConsoleLifecycle, AfterConsoleLifecycle,
        BeforeTutorialTick, AfterTutorialTick,
        BeforeMonthlySales, AfterMonthlySales,
        BeforeMonthlyExpSettle, AfterMonthlyExpSettle,
        BeforeAnnualAwards, AfterAnnualAwards,
        BeforeEmployeeSatisfaction, AfterEmployeeSatisfaction,
    }

    private static Dictionary<GameHook, List<Func<bool>>> _cancelHooks = new();
    private static Dictionary<GameHook, List<Action>> _actionHooks = new();
    private static Dictionary<GameHook, List<Func<HookContext, bool>>> _cancelHooksEx = new();
    private static Dictionary<GameHook, List<Action<HookContext>>> _actionHooksEx = new();

    public static void RegisterCancelHook(GameHook hook, Func<bool> handler)
    {
        if (DecisionReadOnly) return;
        if (!_cancelHooks[hook].Contains(handler))
            _cancelHooks[hook].Add(handler);
    }

    public static void RegisterActionHook(GameHook hook, Action handler)
    {
        if (DecisionReadOnly) return;
        if (!_actionHooks[hook].Contains(handler))
            _actionHooks[hook].Add(handler);
    }

    static ModAPI()
    {
        foreach (GameHook h in Enum.GetValues(typeof(GameHook)))
        {
            _cancelHooks[h] = new List<Func<bool>>();
            _actionHooks[h] = new List<Action>();
            _cancelHooksEx[h] = new List<Func<HookContext, bool>>();
            _actionHooksEx[h] = new List<Action<HookContext>>();
        }
    }

    public static void RegisterCancelHookEx(GameHook hook, Func<HookContext, bool> handler)
    {
        if (DecisionReadOnly) return;
        if (!_cancelHooksEx[hook].Contains(handler))
            _cancelHooksEx[hook].Add(handler);
    }

    public static void RegisterActionHookEx(GameHook hook, Action<HookContext> handler)
    {
        if (DecisionReadOnly) return;
        if (!_actionHooksEx[hook].Contains(handler))
            _actionHooksEx[hook].Add(handler);
    }

    public static bool IsCancelled(GameHook hook)
    {
        foreach (var h in _cancelHooks[hook])
            try { if (h()) return true; } catch (Exception e) { GD.PrintErr($"[Mod] Cancel hook error: {e.Message}"); }
        return false;
    }

    public static bool IsCancelled(GameHook hook, Dictionary<string, object> args)
    {
        var ctx = new HookContext { Args = args ?? new() };
        foreach (var h in _cancelHooks[hook])
            try { if (h()) return true; } catch (Exception e) { GD.PrintErr($"[Mod] Cancel hook error: {e.Message}"); }
        foreach (var h in _cancelHooksEx[hook])
            try { if (h(ctx)) return true; } catch (Exception e) { GD.PrintErr($"[Mod] Cancel hook ex error: {e.Message}"); }
        return false;
    }

    public static void FireHooks(GameHook hook)
    {
        foreach (var h in _actionHooks[hook])
            try { h(); } catch (Exception e) { GD.PrintErr($"[Mod] Action hook error: {e.Message}"); }
    }

    public static void FireHooks(GameHook hook, Dictionary<string, object> args)
    {
        var ctx = new HookContext { Args = args ?? new() };
        foreach (var h in _actionHooks[hook])
            try { h(); } catch (Exception e) { GD.PrintErr($"[Mod] Action hook error: {e.Message}"); }
        foreach (var h in _actionHooksEx[hook])
            try { h(ctx); } catch (Exception e) { GD.PrintErr($"[Mod] Action hook ex error: {e.Message}"); }
    }

    // ═══════════════ 月度阶段（可覆写的游戏循环片段）═══════════════
    public enum MonthlyPhase
    {
        IPUniverseTick,
        BlackSwanTick,
        AchievementCardCheck,
        DebtCrashRecovery,
        PaySalaries,
        PayRent,
        StoryEventsTick,
        QuarterlyReport,
        IndustryNews,
        WindInsuranceDecay,
        TeamDevelopment,
        TeamChemistry,
        EmployeeExpSettle,
        MonthlySales,
        EmployeeFatigueTick,
        TechDebtTick,
        MarketTrendTick,
        NewSystemsTick,
        LoanProcessing,
        FanUpdate,
        PlayerTrustDecay,
        EmployeePoaching,
        CompetitorTick,
        AudienceTick,
        LiveOpsTick,
        FounderLegacyTick,
        ResourceMonthEnd,
        EngineMaintenance,
        ProfitLogging,
        AnnualAwards,
        EmployeeSatisfaction,
        OutsourceTick,
        PublishingMonthly,
        EngineMonthlyTick,
        ContractRefresh,
        GameOverCheck,
        FanPetition,
        ConsoleLifecycle,
        EraMilestone,
        AchievementCheck,
        ServerMonthlyTick,
        TutorialTick,
        VictoryCheck,
        AutoSave,
    }

    // ═══════════════ 注册回调 ═══════════════
    private static List<Action> _monthlyCallbacks = new();
    private static List<Action<string>> _eventCallbacks = new();
    private static List<Func<GameProject, float>> _scoreModifiers = new();

    public static void RegisterMonthlyCallback(Action cb)
    {
        if (DecisionReadOnly) return;
        if (!_monthlyCallbacks.Contains(cb)) _monthlyCallbacks.Add(cb);
    }
    public static void RegisterEventCallback(Action<string> cb)
    {
        if (DecisionReadOnly) return;
        if (!_eventCallbacks.Contains(cb)) _eventCallbacks.Add(cb);
    }
    public static void RegisterScoreModifier(Func<GameProject, float> mod)
    {
        if (DecisionReadOnly) return;
        if (!_scoreModifiers.Contains(mod)) _scoreModifiers.Add(mod);
    }

    public static void ProcessMonthlyCallbacks()
    {
        foreach (var cb in _monthlyCallbacks)
            try { cb(); } catch (Exception e) { GD.PrintErr($"[Mod] Monthly error: {e.Message}"); }
    }
    public static void ProcessEventCallbacks(string eventId)
    {
        foreach (var cb in _eventCallbacks)
            try { cb(eventId); } catch (Exception e) { GD.PrintErr($"[Mod] Event error: {e.Message}"); }
    }
    public static float ApplyScoreModifiers(GameProject proj, float baseScore)
    {
        float modified = baseScore;
        foreach (var mod in _scoreModifiers)
            try { modified += mod(proj); } catch (Exception e) { GD.PrintErr($"[Mod] Score mod error: {e.Message}"); }
        return modified;
    }

    // ═══════════════ 完全重写开关 ═══════════════
    public static class Features
    {
        public const string EmployeeSystem = "feature.employee";
        public const string FanSystem = "feature.fan";
        public const string TechSystem = "feature.tech";
        public const string MarketTrendSystem = "feature.market_trend";
        public const string CompetitorSystem = "feature.competitor";
        public const string LoanSystem = "feature.loan";
        public const string StoryEventSystem = "feature.story_event";
        public const string OutsourceSystem = "feature.outsource";
        public const string PublishingSystem = "feature.publishing";
        public const string ConsoleLifecycle = "feature.console";
        public const string ServerSystem = "feature.server";
        public const string TutorialSystem = "feature.tutorial";
        public const string AchievementSystem = "feature.achievement";
        public const string EmployeeSatisfaction = "feature.emp_satisfaction";
        public const string LiveOpsSystem = "feature.liveops";
        public const string AudienceSystem = "feature.audience";
        public const string EngineSystem = "feature.engine";
        public const string CrisisSystem = "feature.crisis";
    }

    private static Dictionary<string, bool> _features = new();
    public static void OverrideFeature(string featureId, bool enabled) { if (!DecisionReadOnly) _features[featureId] = enabled; }
    public static bool IsFeatureOverridden(string featureId) => _features.ContainsKey(featureId);
    public static bool IsFeatureEnabled(string featureId) => _features.GetValueOrDefault(featureId, true);

    // ═══════════════ 成就系统 ═══════════════
    public static void UnlockAchievement(string achievementId) { if (!DecisionReadOnly) _gm?.GetNodeOrNull<AchievementManager>("AchievementManager")?.UnlockExternalAchievement(achievementId); }
    public static AchievementManager GetAchievementManager() =>
        DecisionReadOnly ? null : (_gm?.GetNodeOrNull<AchievementManager>("AchievementManager"));

    // ═══════════════ Mod 存档数据持久化 ═══════════════
    private static Dictionary<string, Func<string>> _saveSerializers = new();
    private static Dictionary<string, Action<string>> _saveDeserializers = new();

    /// <summary>注册 Mod 存档序列化回调（返回 JSON 字符串）</summary>
    public static void RegisterSaveHandler(string modId, Func<string> serializer, Action<string> deserializer)
    {
        if (DecisionReadOnly) return;
        _saveSerializers[modId] = serializer;
        _saveDeserializers[modId] = deserializer;
    }

    /// <summary>构建存档中的 modData 段</summary>
    public static string BuildSaveData()
    {
        var parts = new List<string>();
        foreach (var kv in _saveSerializers)
        {
            try
            {
                string data = kv.Value();
                if (!string.IsNullOrEmpty(data))
                    parts.Add($"\"{kv.Key}\":{data}");
            }
            catch (Exception e) { GD.PrintErr($"[Mod] Save error [{kv.Key}]: {e.Message}"); }
        }
        return string.Join(",", parts);
    }

    /// <summary>从存档中加载 modData</summary>
    public static void LoadSaveData(Dictionary<string, string> modData)
    {
        if (DecisionReadOnly) return;
        foreach (var kv in modData)
        {
            if (_saveDeserializers.TryGetValue(kv.Key, out var deserializer))
            {
                try { deserializer(kv.Value); }
                catch (Exception e) { GD.PrintErr($"[Mod] Load error [{kv.Key}]: {e.Message}"); }
            }
        }
    }

    // ═══════════════ Mod 黑名单/冲突管理 ═══════════════
    private static readonly HashSet<string> _disabledModFeatures = new();
    public static HashSet<string> DisabledModFeatures => DecisionReadOnly ? new(_disabledModFeatures) : _disabledModFeatures;
    public static void DisableFeature(string featureId) { if (!DecisionReadOnly) DisabledModFeatures.Add(featureId); }
    public static void EnableFeature(string featureId) { if (!DecisionReadOnly) DisabledModFeatures.Remove(featureId); }
    public static bool IsFeatureDisabled(string featureId) => DisabledModFeatures.Contains(featureId);

    // ═══════════════ 自定义 Mod 事件触发 ═══════════════
    public static void TriggerModEvent(string eventId)
    {
        if (DecisionReadOnly) return;
        ProcessEventCallbacks(eventId);
        Log($"触发 Mod 事件: {eventId}");
    }
}
