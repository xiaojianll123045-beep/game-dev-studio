using System;
using System.Linq;
using Godot;
using System.Collections.Generic;

/// <summary>
/// 发售后的额外内容类型（参考Game Dev Tycoon+mod社区成熟设计）
/// </summary>
public enum PostReleaseType
{
    None = 0,
    BugFixPatch = 1,      // Bug修复补丁（2月/3%成本）→ 稳定性↑、Bug↓
    ContentUpdate = 2,    // 小型内容更新（4月/10%成本）→ 三围+5、延长寿命
    SkinDLC = 3,          // 外观/皮肤DLC（2月/5%成本）→ 按粉丝数赚快钱
    Expansion = 4,        // 大型资料片（5月/30%成本）→ 0.5规模新项目
    Remaster = 5,         // 重制版（6月/50%成本）→ 全属性+15~20、换平台
    Port = 6,             // 平台移植（3月/20%成本）→ 降价30%上另一平台
    Sequel = 7,           // 续作（标准周期/60%成本）→ 品牌加成+15%~30%
    ModKit = 8,           // Mod工具包（2月/固定5万）→ 长尾销量衰减减半
    ConsoleHardware = 9,   // 主机硬件项目；不计入游戏发售
    GameOfTheYear = 10
}

/// <summary>
/// 游戏开发项目
/// </summary>
public partial class GameProject
{
    public WizardProjectPlan WizardPlan { get; internal set; }
    internal int DesktopLaunchDay { get; set; }
    private string desktopId;
    internal string ExistingDesktopId => desktopId;
    internal string DesktopId { get => desktopId ??= IndustryReplay.Id("project").ToString("N"); set => desktopId = value; }
    public string Name { get; set; }
    public GameGenre Genre { get; set; }
    public GameTheme Theme { get; set; }
    public Platform Platform { get; set; }
    public DevPhase Phase { get; set; } = DevPhase.Idle;

    // ── 项目规模/付费 ──
    public float Scale { get; set; } = 0.5f;
    public bool OnlineServices { get; set; }
    public PriceModel PriceModel { get; set; } = PriceModel.BuyToPlay;
    public float AdIntensity { get; set; }
    public float SuggestedPrice { get => (float)OriginalListPrice; set => OriginalListPrice = ProductPricing.Round(value); }
    internal double OriginalListPrice { get; set; }

    internal const int MaxScore = 100;
    private static float Bounded(float value, float maximum) => float.IsNaN(value) ? 0 : Math.Clamp(value, 0, maximum);

    // ── 六大模块品质属性 ──
    private float _graphicsScore;
    public float GraphicsScore { get => _graphicsScore; set => _graphicsScore = Bounded(value, MaxScore); }
    private float _gameplayScore;
    public float GameplayScore { get => _gameplayScore; set => _gameplayScore = Bounded(value, MaxScore); }
    private float _audioScore;
    public float AudioScore { get => _audioScore; set => _audioScore = Bounded(value, MaxScore); }
    private float _storyScore;
    public float StoryScore { get => _storyScore; set => _storyScore = Bounded(value, MaxScore); }       // 剧情/文案
    private float _networkScore;
    public float NetworkScore { get => _networkScore; set => _networkScore = Bounded(value, MaxScore); }
    private float _stabilityScore;
    public float StabilityScore { get => _stabilityScore; set => _stabilityScore = Bounded(value, MaxScore); }
    public float AIScore { get; set; }          // AI（保留兼容，影响玩法）

    // ── 六大模块进度 ──
    private float _moduleProgressCore;
    public float ModuleProgressCore { get => _moduleProgressCore; set => _moduleProgressCore = Bounded(value, 1); }     // 核心玩法
    private float _moduleProgressVisual;
    public float ModuleProgressVisual { get => _moduleProgressVisual; set => _moduleProgressVisual = Bounded(value, 1); }   // 视觉表现
    private float _moduleProgressAudio;
    public float ModuleProgressAudio { get => _moduleProgressAudio; set => _moduleProgressAudio = Bounded(value, 1); }    // 听觉设计
    private float _moduleProgressStory;
    public float ModuleProgressStory { get => _moduleProgressStory; set => _moduleProgressStory = Bounded(value, 1); }    // 剧情/文案
    private float _moduleProgressStability;
    public float ModuleProgressStability { get => _moduleProgressStability; set => _moduleProgressStability = Bounded(value, 1); }// 程序稳定性
    private float _moduleProgressOnline;
    public float ModuleProgressOnline { get => _moduleProgressOnline; set => _moduleProgressOnline = Bounded(value, 1); }   // 线上服务

    // ── 打磨 ──
    public PolishStrategy PolishStrat { get; set; } = PolishStrategy.Standard;
    public int PolishMonths { get; set; }

    // ── 游戏组件 ──
    public List<string> EquippedComponents { get; set; } = new(); // 存组件ID
    public float SynergyBonus { get; set; }                       // 联动总加分
    public float ComponentDevPenalty { get; set; }                // 多组件导致的开发时间加成

    // 续作/IP
    public float PredecessorScore { get; set; }
    public int PredecessorSales { get; set; }
    public SequelStrategy SequelStrat { get; set; } = SequelStrategy.Cautious;
    public string IPName { get; set; } // IP系列名（空=新IP）
    public string LabelName { get; set; } // 发行标签（空=无标签）

    // ── 宣发冲刺期 ──
    public int MarketingSprintMonths { get; set; }        // 宣发期总月数 (3~5)
    public int MarketingSprintSpent { get; set; }         // 已过月数
    public float MarketingHype { get; set; }              // 期待值 (0~100+)
    public bool MarketingSprintStarted { get; set; }      // 是否已触发宣发期

    // 引擎
    public string EngineName { get; set; }        // 使用的引擎名称

    // 开发中累积分数（受团队技能×开发月数影响，后期越大）
    public float BaseProgramScore { get; set; }   // 程序分
    public float BaseArtScore { get; set; }       // 美术分
    public float BaseQualityScore { get; set; }   // 综合质量分（程序+美术均值）
    public string ScoreTier => BaseQualityScore < 10 ? "D" : BaseQualityScore < 20 ? "C" : BaseQualityScore < 35 ? "B" : BaseQualityScore < 55 ? "A" : BaseQualityScore < 80 ? "S" : "SS";
    public string ScoreTierIcon => ScoreTier switch { "SS" => "💎", "S" => "⭐", "A" => "🟢", "B" => "🟡", "C" => "🟠", _ => "🔴" };

    // 开发进度
    public float DevProgress { get; set; }        // 0~1
    public float EstimatedMonths { get; set; }
    internal float ProjectCalendarCapacity { get; set; } = 1;

    // The forecast already includes its estimated capacity. Recover the underlying
    // work so monthly progress uses the assigned team's current speed only once.
    internal float ProductionWorkMonths => EstimatedMonths * ProjectCalendarCapacity;
    public float MonthsSpent { get; set; }
    public float LastSprintMonth { get; set; } = -3f;  // 旧档兼容：非负表示冲刺已结算
    public bool DirectionPrompted { get; internal set; }
    internal bool CanReceiveDirection => LastSprintMonth < 0 && !IsReleased
        && Phase == DevPhase.Developing && DevProgress < 1f && !GameDevManager.IsLightweightFollowup(this);
    internal bool CanAskDirection => !DirectionPrompted && CanReceiveDirection;

    internal bool TryClaimDirection()
    {
        if (!CanAskDirection) return false;
        DirectionPrompted = true;
        return true;
    }

    // Only the live sprint panel has permission to finish a previously offered choice.
    public bool SprintPlanningPending;
    public bool LaunchBugEventTriggered;
    public bool StreamerMemeDecisionPending;
    internal bool SprintPanelOpen { get; set; }
    public int BugCount { get; set; }             // BUG数量

    // 宣发
    public MarketingStrategy Marketing { get; set; }
    public float MarketingBudget { get => (float)PlannedMarketingBudget; set => PlannedMarketingBudget = value; }
    internal double PlannedMarketingBudget { get; set; }
    public float ExpectedScore { get; set; }      // 期待值（宣发画饼）

    // ── 卡牌加成
    public float MonthlySalesBonus { get; set; } = 1f;
    private float _reviewCardBonus;
    public float ReviewCardBonus { get => _reviewCardBonus; set => _reviewCardBonus = Bounded(value, MaxScore); }

    // ── 最终
    private float _finalScore;
    internal static int MaxReleaseReview => MaxScore + (int)MathF.Ceiling(Math.Max(
        StoryEventBalance.Config.Succession.ReviewCeiling, StoryEventBalance.Config.Succession.ExperimentalCeiling));
    public float FinalScore { get => _finalScore; set => _finalScore = Bounded(value, MaxReleaseReview); }
    private int? _publishedReviewScore;
    internal int? PublishedReviewScore
    {
        get => _publishedReviewScore;
        set => _publishedReviewScore = value.HasValue ? Math.Clamp(value.Value, 0, MaxReleaseReview) : null;
    }
    public int ReleaseReviewScore => PublishedReviewScore ?? (int)MathF.Round(FinalScore);
    internal bool? UsedStarterEngine { get; set; }
    internal bool NeedsLegacyStarterEngineInference { get; set; }

    internal void BindEngine(GameEngine engine)
    {
        EngineName = engine?.Name;
        EngineGeneration = engine?.Generation ?? 0;
        UsedStarterEngine = engine is { IsStarterEngine: true, Generation: 1 };
    }
    public float Revenue { get; set; }
    public bool IsReleased { get; set; }
    public int MonthsOnMarket { get; set; }               // 上市月数
    public int MarketingExtensionMonths { get; set; }
    public int SalesLifetimeMonths => (PriceModel == PriceModel.Free ? 18 : 36) + (IsLongTail ? 12 : 0);

    internal void ApplyOngoingMarketing()
    {
        if (!IsReleased || MonthsOnMarket <= 6 || MonthsOnMarket >= SalesLifetimeMonths || MarketingExtensionMonths >= 12) return;
        MonthsOnMarket--;
        MarketingExtensionMonths++;
    }

    public float TotalLifetimeSales { get; set; }         // 兼容字段：发行时预计的终身毛收入（元）
    public List<float> MonthlySalesHistory { get; set; } = new(); // 每月实际入账

    // 契合度
    private float? _releasedCompatibility;
    // Released projects retain the historical value serialized alongside their score.
    public float GenreThemeCompatibility
    {
        get
        {
            if (IsReleased && _releasedCompatibility.HasValue) return _releasedCompatibility.Value;
            return GameDevManager.UsesLegacyGenreThemeRules(this)
                ? GameDevManager.GetLegacyCompat(Genre, Theme)
                : GameDevManager.NeutralGenreThemeCompatibility;
        }
        set => _releasedCompatibility = value;
    }

    internal void MarkReleased()
    {
        // Archive the last readings before switching off the live signed-machine meters.
        if (PerformanceSpec != null)
        {
            _memoryUsage = MemoryUsage;
            _fpsEstimate = FpsEstimate;
        }
        _releasedCompatibility = GenreThemeCompatibility;
        IsReleased = true;
    }
    public int MissingFeatures { get; set; }              // 缺失的引擎功能数

    // 历史记录
    public List<string> DevLog { get; set; } = new();

    // ── 性能仪表盘 ──
    private float _memoryUsage;
    public float MemoryUsage { get => PerformanceSpec != null && !IsReleased ? Math.Max(0, WorkingSetGB + MemoryCardAdjustment) : _memoryUsage; set => _memoryUsage = value; } // GB
    public float MemoryCardAdjustment { get; set; }

    internal void RefreshMemoryUsage()
    {
        ComponentCount = EquippedComponents.Count;
        if (PerformanceSpec != null) return;
        float platformMemory = Platform switch { Platform.Console => 2f, Platform.Mobile => 0.5f, _ => 3f };
        float componentMemory = ComponentCount * 0.8f * (1 + ComponentCount * 0.15f);
        MemoryUsage = Mathf.Max(0, platformMemory + componentMemory + TechDebt * 0.02f + MemoryCardAdjustment);
    }
    private float _fpsEstimate = 60f;
    public float FpsEstimate { get => PerformanceSpec != null && !IsReleased ? EstimatedHardwareFps : _fpsEstimate; set => _fpsEstimate = value; }
    public float CrashRate { get; set; }                  // 崩溃率 0~1
    public int ComponentCount { get; set; }               // 已装备组件数
    // 平台红线
    private float _platformMemoryLimit, _platformFpsTarget;
    public float PlatformMemoryLimit { get => PerformanceSpec == null ? _platformMemoryLimit : (float)(PerformanceSpec.UsableMemoryKB / KBPerGB); set => _platformMemoryLimit = value; }
    public float PlatformFpsTarget { get => PerformanceSpec?.FpsTarget ?? _platformFpsTarget; set => _platformFpsTarget = value; }
    public bool MemoryOverLimit => MemoryUsage > PlatformMemoryLimit;
    public bool FpsBelowTarget => FpsEstimate < PlatformFpsTarget;
    public string PlatformStressLevel => (MemoryOverLimit || FpsBelowTarget) ? "danger" :
                                          (PerformanceAttention || PerformanceSpec == null && FpsEstimate < PlatformFpsTarget * 1.3f) ? "warn" : "ok";

    // The dashboard and monthly settlement use the same live project debt, including changes made between turns.
    public float DebtInterestRate => TechDebt > 30 ? Mathf.Min(TechDebt * .0015f, .1f) : 0;
    public int NextMonthBugFromDebt => (int)(TechDebt * DebtInterestRate * .3f * 100);
    public float NextMonthSlowFromDebt => ProductionDebtOverhead(TechDebt);
    internal static float ProductionDebtOverhead(float debt) => debt > 30 ? Math.Min(debt * .001f, .1f) : 0;

    // 技术债务（项目级，续作复用代码或赶工产生）
    internal readonly TechDebtAccount DebtAccount = new();
    public float TechDebt
    {
        get => DebtAccount.Total;
        set
        {
            bool incurred = DebtAccount.Total <= 0 && value > 0;
            DebtAccount.Total = value;
            if (incurred && Godot.GodotObject.IsInstanceValid(Services.GameDevManager) && (Services.GameDevManager.Projects.Contains(this) || Services.GameDevManager.CompletedProjects.Contains(this)))
                Services.AchievementManager?.TrackDebtIncurred();
        }
    }
    // A growth ceiling must not write off debt that was already above it.
    internal void ApplyCappedDebtChange(float change) => TechDebt = Math.Clamp(TechDebt + change, 0, Math.Max(100, TechDebt));

    internal float PartialDebtReduction => Math.Min(DebtAccount.Eligible, TechDebt * .5f);

    internal void FixBugs(int requested)
    {
        int fixedCount = Math.Clamp(requested, 0, Math.Max(0, BugCount));
        BugCount -= fixedCount;
        if (fixedCount > 0 && GodotObject.IsInstanceValid(Services.TechDebtManager))
            Services.TechDebtManager.CreditBugFixes(this, fixedCount);
    }

    // 跳票次数
    public int DelayCount { get; set; }

    // 中途决策
    public bool HasTriggeredMidDevDecision { get; set; }
    public bool HasTriggeredMidDevDecision2 { get; set; }

    // ── 开发资源分配滑块（玩家在开发期间可精细调节）──
    public float BudgetGraphics { get; set; } = 0.33f;    // 图形资源占比
    public float BudgetAudio { get; set; } = 0.33f;       // 音效资源占比
    public float BudgetGameplay { get; set; } = 0.34f;    // 玩法资源占比

    // ── 设计哲学 ──
    public DesignPhilosophy Philosophy { get; set; } = DesignPhilosophy.Balanced;

    // ── 设计方向（5项总和=100%，影响评分权重和销量） ──
    public float[] DesignProfile { get; set; } = new float[] { 0.2f, 0.2f, 0.2f, 0.2f, 0.2f };

    // ── 阈值裂变标签 ──
    public string ThresholdTag { get; set; }               // 触发阈值裂变的标签（如"屎山神作"）

    // ── 绝境翻盘传奇 ──
    public bool LegendaryLegacy { get; set; }
    public float LegacyReputationBonus { get; set; }

    // ── 创意表达 ──
    public string GameDescription { get; set; }            // 游戏简介（玩家自定义）
    public string AutoTagline { get; set; }                // 自动生成的宣传语
    public string GameCoverStyle { get; set; }             // 封面风格描述
    // ── 后处理内容 ──
    public PostReleaseType PostRelease { get; set; } = PostReleaseType.None;
    public GameProject BaseProject { get; set; }          // 资料片/重制版/续作的原项目
    public string QATestReport { get; set; }              // QA测试报告
    public long DevelopmentCost { get; set; }             // 开发总成本（用于后续内容定价）
    public float FanSatisfaction { get; set; } = 1f;      // 粉丝满意度(0~2)，影响后续内容销量
    public float BrandPower => GameDevManager.CurrentTitleBrand(this);                 // IP品牌力（自动计算：销量+评分）
    public int PostReleaseCount { get; set; }             // 已发布的后发内容数量
    public bool HasModKit { get; set; }                  // 是否已安装Mod工具包
    public int OriginalReleaseMonth { get; set; }        // 首次发售月份（续作间隔用）
    public bool IsLongTail { get; set; }                 // 是否享受长尾衰减减半
}

/// <summary>
/// 游戏开发流程管理器（5阶段）
/// </summary>
public partial class GameDevManager : Node
{
    private static bool ExplicitTargetIsasMatch(WizardProjectPlan plan, IReadOnlyList<AdaptationTargetResult> included)
    {
        if (plan.TargetIsasBySystem == null) return true;
        if (plan.TargetIsasBySystem.Count != included.Count) return false;
        foreach (var target in included)
        {
            if (!plan.TargetIsasBySystem.TryGetValue(target.SystemId, out var planned)) return false;
            var expected = WizardProjectPlan.NormalizeIsaIds(target.TargetIsaIds);
            var actual = WizardProjectPlan.NormalizeIsaIds(planned);
            if (expected.Length == 0 || !expected.SequenceEqual(actual, StringComparer.Ordinal)) return false;
        }
        return true;
    }
    internal static float ComponentTimePenalty(int count) =>
        Math.Max(0, count - 3) * 0.10f + Math.Max(0, count - 6) * 0.05f;

    // ── 跳票延期系统 ──
    /// <summary>玩家信任度 0~100，影响预售和首周销量</summary>
    public float PlayerTrust { get; set; } = 50f;
    /// <summary>连续跳票次数（惩罚递增）</summary>
    public int ConsecutiveDelays { get; set; }
    /// <summary>承诺未兑现次数</summary>
    public int BrokenPromises { get; set; }
    /// <summary>信任度历史曲线（用于UI显示）</summary>
    public List<float> TrustHistory { get; set; } = new();

    // 跳票原因文本
    public static readonly string[] DelayReasons = {
        "delay.quality",    // 为了品质打磨
        "delay.tech",       // 技术遇到瓶颈
        "delay.content",    // 需要增加更多内容
        "delay.staff",      // 开发团队需要调整
    };
    // ══════════════════ 公司级系统 ══════════════════
    public List<PublishingLabel> Labels { get; private set; } = new();
    public bool IsListed { get; set; }
    public float SharePrice { get; set; } = 100f;
    public int SharesOutstanding { get; set; } = 10000;
    public float IPOProceeds { get; set; }
    public float DividendRate { get; set; }
    public float ExpectedProfit { get; set; }
    public List<(int month, float price)> PriceHistory { get; set; } = new();
    public List<string> AcquiredIPs { get; private set; } = new();
    public bool HasTriggeredBankruptcyOffer { get; set; } // 限一次破产收购操作
    public bool IsPublisher { get; set; }                   // 是否已开展代发行业务

    // ══════════════════ 发行系统 ══════════════════
    public List<PublishedProject> PublishedProjects { get; private set; } = new();
    public List<PublishedDeal> AvailableDeals { get; private set; } = new();
    public int PublishedGameCount { get; set; }              // 累计发行游戏数
    public float PublisherReputation { get; set; }           // 发行商声誉(0~1)
    public int _dealRefreshCounter;

    // Existing saves link projects to this built-in publishing label by name.
    internal const string DefaultPublishingLabelId = "发行品牌";

    public class PublishingLabel
    {
        public string Name { get; set; }
        public GameGenre? PreferredGenre { get; set; }
        public GameTheme? PreferredTheme { get; set; }
        public int FoundedMonth { get; set; }
        public float Reputation { get; set; }
        public int GameCount { get; set; }
        public float TotalScore { get; set; }
        public float AvgScore => GameCount > 0 ? TotalScore / GameCount : 0;
    }

    /// <summary>发行项目（为其他工作室发行的游戏）</summary>
    public class PublishedProject
    {
        public int ContractSerial { get; set; }
        public long WorkSerial { get; set; }
        public FixF17PublishingAccount Funding { get; set; }
        public int LastPublishingReceipt { get; set; } = -1;
        public string GameName { get; set; }
        public string StudioName { get; set; }
        public int? SponsoredEngineSlot { get; set; }
        public GameGenre Genre { get; set; }
        public GameTheme Theme { get; set; }
        public float ExpectedScore { get; set; }
        public float ActualScore { get; set; }
        public int Sales { get; set; }
        public float MarketingCost { get; set; }        // 玩家承担的宣发费
        public float RoyaltyRate { get; set; }          // 分成比例(0.15~0.40)
        public int ReleaseMonth { get; set; }
        public int MonthsOnMarket { get; set; }
        public float TotalRoyaltyEarned { get; set; }
        public List<float> MonthlyRoyaltyHistory { get; set; } = new();
        public bool IsReleased { get; set; }
        public bool IsPublished { get; set; }           // 是否已投产（资金已付）
    }

    /// <summary>发行邀约（AI工作室求发行）支持谈判</summary>
    public class PublishedDeal
    {
        public long WorkSerial { get; set; }
        public string StudioName { get; set; }
        public int? SponsoredEngineSlot { get; set; }
        public string GameName { get; set; }
        public GameGenre Genre { get; set; }
        public GameTheme Theme { get; set; }
        public float ExpectedScore { get; set; }
        public float MarketingCost { get; set; }          // 建议宣发费
        public float PlayerOfferMarketing { get; set; }   // 玩家出价宣发费
        public float RoyaltyRate { get; set; }            // 对方提议分成
        public float PlayerOfferRoyalty { get; set; }     // 玩家出价分成
        public int EstReleaseMonths { get; set; }
        public int MonthsRemaining { get; set; }
        public int DealMonth { get; set; }
        public bool IsNegotiating { get; set; }            // 是否正在谈判中
        public float StudioSatisfaction { get; set; } = 0.5f;  // 对方满意度(0~1)，≥0.3签
        public bool IsPlayerOffer { get; set; }            // 是否为玩家主动发起的邀约
    }

    // ══════════════════ 后发内容开发策略 ══════════════════
    public enum PostReleaseStrategy { Balanced, Aggressive, Conservative }

    // ══════════════════ 项目管理 ══════════════════
    public List<GameProject> Projects { get; private set; } = new();
    public List<GameProject> CompletedProjects { get; private set; } = new();
    public List<(int month, string gameName, long revenue)> MonthlyRevenueLog { get; private set; } = new();
    public List<(int month, long revenue, long expense)> MonthlyProfitLog { get; private set; } = new();
    public long TotalRevenue { get; set; }

    private GameManager _gm;
    private TechManager _techMgr;
    private EmployeeManager _empMgr;
    private ResourceManager _res;
    private RoomManager _rooms;

    private TechDebtManager DebtMgr => _gm?.GetNodeOrNull<TechDebtManager>("TechDebtManager");

    // 旧机制使用的隐藏类型与题材契合度表。
    private static readonly Dictionary<(GameGenre, GameTheme), float> Compatibility = new()
    {
        // ── RPG ──
        [(GameGenre.RPG, GameTheme.Fantasy)] = 1.0f,
        [(GameGenre.RPG, GameTheme.SciFi)] = 0.85f,
        [(GameGenre.RPG, GameTheme.Historical)] = 0.8f,
        [(GameGenre.RPG, GameTheme.Myth)] = 0.95f,
        [(GameGenre.RPG, GameTheme.PostApoc)] = 0.7f,
        [(GameGenre.RPG, GameTheme.Western)] = 0.65f,
        [(GameGenre.RPG, GameTheme.School)] = 0.5f,
        [(GameGenre.RPG, GameTheme.Cyberpunk)] = 0.6f,
        [(GameGenre.RPG, GameTheme.Steampunk)] = 0.55f,
        [(GameGenre.RPG, GameTheme.Space)] = 0.7f,
        [(GameGenre.RPG, GameTheme.Horror)] = 0.4f,
        [(GameGenre.RPG, GameTheme.War)] = 0.65f,
        [(GameGenre.RPG, GameTheme.Mystery)] = 0.55f,
        [(GameGenre.RPG, GameTheme.Romance)] = 0.5f,
        [(GameGenre.RPG, GameTheme.Modern)] = 0.45f,
        [(GameGenre.RPG, GameTheme.Comedy)] = 0.35f,
        // ── ACT ──
        [(GameGenre.ACT, GameTheme.Fantasy)] = 0.85f,
        [(GameGenre.ACT, GameTheme.SciFi)] = 0.8f,
        [(GameGenre.ACT, GameTheme.PostApoc)] = 0.9f,
        [(GameGenre.ACT, GameTheme.Myth)] = 0.8f,
        [(GameGenre.ACT, GameTheme.War)] = 0.75f,
        [(GameGenre.ACT, GameTheme.Western)] = 0.7f,
        [(GameGenre.ACT, GameTheme.Cyberpunk)] = 0.85f,
        [(GameGenre.ACT, GameTheme.Modern)] = 0.75f,
        [(GameGenre.ACT, GameTheme.Steampunk)] = 0.6f,
        [(GameGenre.ACT, GameTheme.Historical)] = 0.7f,
        [(GameGenre.ACT, GameTheme.Space)] = 0.65f,
        [(GameGenre.ACT, GameTheme.Horror)] = 0.55f,
        [(GameGenre.ACT, GameTheme.School)] = 0.4f,
        [(GameGenre.ACT, GameTheme.Mystery)] = 0.5f,
        [(GameGenre.ACT, GameTheme.Romance)] = 0.3f,
        [(GameGenre.ACT, GameTheme.Comedy)] = 0.45f,
        // ── FPS ──
        [(GameGenre.FPS, GameTheme.Modern)] = 0.95f,
        [(GameGenre.FPS, GameTheme.War)] = 1.0f,
        [(GameGenre.FPS, GameTheme.SciFi)] = 0.9f,
        [(GameGenre.FPS, GameTheme.Cyberpunk)] = 0.95f,
        [(GameGenre.FPS, GameTheme.PostApoc)] = 0.85f,
        [(GameGenre.FPS, GameTheme.Horror)] = 0.65f,
        [(GameGenre.FPS, GameTheme.Steampunk)] = 0.55f,
        [(GameGenre.FPS, GameTheme.Space)] = 0.8f,
        [(GameGenre.FPS, GameTheme.Historical)] = 0.6f,
        [(GameGenre.FPS, GameTheme.Fantasy)] = 0.5f,
        [(GameGenre.FPS, GameTheme.Western)] = 0.55f,
        [(GameGenre.FPS, GameTheme.Myth)] = 0.35f,
        [(GameGenre.FPS, GameTheme.School)] = 0.2f,
        [(GameGenre.FPS, GameTheme.Comedy)] = 0.25f,
        [(GameGenre.FPS, GameTheme.Romance)] = 0.15f,
        [(GameGenre.FPS, GameTheme.Mystery)] = 0.3f,
        // ── HOR ──
        [(GameGenre.HOR, GameTheme.Horror)] = 1.0f,
        [(GameGenre.HOR, GameTheme.Mystery)] = 0.9f,
        [(GameGenre.HOR, GameTheme.PostApoc)] = 0.85f,
        [(GameGenre.HOR, GameTheme.Modern)] = 0.6f,
        [(GameGenre.HOR, GameTheme.SciFi)] = 0.55f,
        [(GameGenre.HOR, GameTheme.School)] = 0.5f,
        [(GameGenre.HOR, GameTheme.Cyberpunk)] = 0.7f,
        [(GameGenre.HOR, GameTheme.Fantasy)] = 0.4f,
        [(GameGenre.HOR, GameTheme.Myth)] = 0.35f,
        [(GameGenre.HOR, GameTheme.Steampunk)] = 0.45f,
        [(GameGenre.HOR, GameTheme.Historical)] = 0.4f,
        [(GameGenre.HOR, GameTheme.War)] = 0.35f,
        [(GameGenre.HOR, GameTheme.Western)] = 0.3f,
        [(GameGenre.HOR, GameTheme.Space)] = 0.5f,
        [(GameGenre.HOR, GameTheme.Comedy)] = 0.2f,
        [(GameGenre.HOR, GameTheme.Romance)] = 0.15f,
        // ── SIM ──
        [(GameGenre.SIM, GameTheme.Modern)] = 0.9f,
        [(GameGenre.SIM, GameTheme.Historical)] = 0.7f,
        [(GameGenre.SIM, GameTheme.SciFi)] = 0.65f,
        [(GameGenre.SIM, GameTheme.Space)] = 0.7f,
        [(GameGenre.SIM, GameTheme.School)] = 0.6f,
        [(GameGenre.SIM, GameTheme.Fantasy)] = 0.55f,
        [(GameGenre.SIM, GameTheme.Cyberpunk)] = 0.6f,
        [(GameGenre.SIM, GameTheme.Steampunk)] = 0.5f,
        [(GameGenre.SIM, GameTheme.PostApoc)] = 0.45f,
        [(GameGenre.SIM, GameTheme.War)] = 0.4f,
        [(GameGenre.SIM, GameTheme.Myth)] = 0.35f,
        [(GameGenre.SIM, GameTheme.Western)] = 0.45f,
        [(GameGenre.SIM, GameTheme.Horror)] = 0.3f,
        [(GameGenre.SIM, GameTheme.Comedy)] = 0.5f,
        [(GameGenre.SIM, GameTheme.Romance)] = 0.4f,
        [(GameGenre.SIM, GameTheme.Mystery)] = 0.4f,
        // ── SLG ──
        [(GameGenre.SLG, GameTheme.Historical)] = 0.9f,
        [(GameGenre.SLG, GameTheme.War)] = 1.0f,
        [(GameGenre.SLG, GameTheme.Modern)] = 0.75f,
        [(GameGenre.SLG, GameTheme.SciFi)] = 0.7f,
        [(GameGenre.SLG, GameTheme.Fantasy)] = 0.7f,
        [(GameGenre.SLG, GameTheme.PostApoc)] = 0.65f,
        [(GameGenre.SLG, GameTheme.Space)] = 0.8f,
        [(GameGenre.SLG, GameTheme.Cyberpunk)] = 0.6f,
        [(GameGenre.SLG, GameTheme.Steampunk)] = 0.55f,
        [(GameGenre.SLG, GameTheme.Myth)] = 0.65f,
        [(GameGenre.SLG, GameTheme.Western)] = 0.5f,
        [(GameGenre.SLG, GameTheme.Horror)] = 0.3f,
        [(GameGenre.SLG, GameTheme.School)] = 0.35f,
        [(GameGenre.SLG, GameTheme.Comedy)] = 0.4f,
        [(GameGenre.SLG, GameTheme.Romance)] = 0.3f,
        [(GameGenre.SLG, GameTheme.Mystery)] = 0.35f,
        // ── AVG ──
        [(GameGenre.AVG, GameTheme.Fantasy)] = 0.9f,
        [(GameGenre.AVG, GameTheme.Mystery)] = 0.85f,
        [(GameGenre.AVG, GameTheme.Horror)] = 0.7f,
        [(GameGenre.AVG, GameTheme.Modern)] = 0.75f,
        [(GameGenre.AVG, GameTheme.SciFi)] = 0.75f,
        [(GameGenre.AVG, GameTheme.School)] = 0.8f,
        [(GameGenre.AVG, GameTheme.Myth)] = 0.75f,
        [(GameGenre.AVG, GameTheme.Historical)] = 0.65f,
        [(GameGenre.AVG, GameTheme.Romance)] = 0.85f,
        [(GameGenre.AVG, GameTheme.Comedy)] = 0.7f,
        [(GameGenre.AVG, GameTheme.PostApoc)] = 0.6f,
        [(GameGenre.AVG, GameTheme.Cyberpunk)] = 0.7f,
        [(GameGenre.AVG, GameTheme.Steampunk)] = 0.6f,
        [(GameGenre.AVG, GameTheme.Space)] = 0.65f,
        [(GameGenre.AVG, GameTheme.Western)] = 0.5f,
        [(GameGenre.AVG, GameTheme.War)] = 0.45f,
        // ── RAC ──
        [(GameGenre.RAC, GameTheme.Modern)] = 0.95f,
        [(GameGenre.RAC, GameTheme.SciFi)] = 0.75f,
        [(GameGenre.RAC, GameTheme.Fantasy)] = 0.6f,
        [(GameGenre.RAC, GameTheme.Cyberpunk)] = 0.85f,
        [(GameGenre.RAC, GameTheme.PostApoc)] = 0.7f,
        [(GameGenre.RAC, GameTheme.Steampunk)] = 0.55f,
        [(GameGenre.RAC, GameTheme.Space)] = 0.65f,
        [(GameGenre.RAC, GameTheme.Historical)] = 0.35f,
        [(GameGenre.RAC, GameTheme.School)] = 0.4f,
        [(GameGenre.RAC, GameTheme.Comedy)] = 0.6f,
        [(GameGenre.RAC, GameTheme.Western)] = 0.45f,
        [(GameGenre.RAC, GameTheme.War)] = 0.3f,
        [(GameGenre.RAC, GameTheme.Horror)] = 0.25f,
        [(GameGenre.RAC, GameTheme.Myth)] = 0.3f,
        [(GameGenre.RAC, GameTheme.Mystery)] = 0.35f,
        [(GameGenre.RAC, GameTheme.Romance)] = 0.4f,
        // ── SPO ──
        [(GameGenre.SPO, GameTheme.Modern)] = 0.95f,
        [(GameGenre.SPO, GameTheme.School)] = 0.8f,
        [(GameGenre.SPO, GameTheme.Historical)] = 0.5f,
        [(GameGenre.SPO, GameTheme.Fantasy)] = 0.6f,
        [(GameGenre.SPO, GameTheme.SciFi)] = 0.7f,
        [(GameGenre.SPO, GameTheme.Comedy)] = 0.75f,
        [(GameGenre.SPO, GameTheme.Cyberpunk)] = 0.55f,
        [(GameGenre.SPO, GameTheme.Space)] = 0.5f,
        [(GameGenre.SPO, GameTheme.PostApoc)] = 0.4f,
        [(GameGenre.SPO, GameTheme.War)] = 0.35f,
        [(GameGenre.SPO, GameTheme.Steampunk)] = 0.4f,
        [(GameGenre.SPO, GameTheme.Western)] = 0.45f,
        [(GameGenre.SPO, GameTheme.Myth)] = 0.3f,
        [(GameGenre.SPO, GameTheme.Horror)] = 0.2f,
        [(GameGenre.SPO, GameTheme.Mystery)] = 0.35f,
        [(GameGenre.SPO, GameTheme.Romance)] = 0.55f,
        // ── MUS ──
        [(GameGenre.MUS, GameTheme.Comedy)] = 0.85f,
        [(GameGenre.MUS, GameTheme.Modern)] = 0.8f,
        [(GameGenre.MUS, GameTheme.Romance)] = 0.75f,
        [(GameGenre.MUS, GameTheme.School)] = 0.7f,
        [(GameGenre.MUS, GameTheme.Fantasy)] = 0.55f,
        [(GameGenre.MUS, GameTheme.SciFi)] = 0.5f,
        [(GameGenre.MUS, GameTheme.Historical)] = 0.4f,
        [(GameGenre.MUS, GameTheme.Myth)] = 0.45f,
        [(GameGenre.MUS, GameTheme.Cyberpunk)] = 0.55f,
        [(GameGenre.MUS, GameTheme.Space)] = 0.45f,
        [(GameGenre.MUS, GameTheme.PostApoc)] = 0.3f,
        [(GameGenre.MUS, GameTheme.War)] = 0.2f,
        [(GameGenre.MUS, GameTheme.Western)] = 0.35f,
        [(GameGenre.MUS, GameTheme.Steampunk)] = 0.4f,
        [(GameGenre.MUS, GameTheme.Horror)] = 0.15f,
        [(GameGenre.MUS, GameTheme.Mystery)] = 0.3f,
        // ── FTG ──
        [(GameGenre.FTG, GameTheme.Fantasy)] = 0.85f,
        [(GameGenre.FTG, GameTheme.Modern)] = 0.75f,
        [(GameGenre.FTG, GameTheme.SciFi)] = 0.7f,
        [(GameGenre.FTG, GameTheme.Myth)] = 0.8f,
        [(GameGenre.FTG, GameTheme.PostApoc)] = 0.65f,
        [(GameGenre.FTG, GameTheme.Historical)] = 0.7f,
        [(GameGenre.FTG, GameTheme.Cyberpunk)] = 0.75f,
        [(GameGenre.FTG, GameTheme.Steampunk)] = 0.55f,
        [(GameGenre.FTG, GameTheme.War)] = 0.45f,
        [(GameGenre.FTG, GameTheme.Space)] = 0.6f,
        [(GameGenre.FTG, GameTheme.Western)] = 0.5f,
        [(GameGenre.FTG, GameTheme.School)] = 0.45f,
        [(GameGenre.FTG, GameTheme.Horror)] = 0.4f,
        [(GameGenre.FTG, GameTheme.Comedy)] = 0.35f,
        [(GameGenre.FTG, GameTheme.Romance)] = 0.2f,
        [(GameGenre.FTG, GameTheme.Mystery)] = 0.3f,
        // ── MOBA ──
        [(GameGenre.MOBA, GameTheme.Fantasy)] = 0.9f,
        [(GameGenre.MOBA, GameTheme.SciFi)] = 0.8f,
        [(GameGenre.MOBA, GameTheme.Modern)] = 0.6f,
        [(GameGenre.MOBA, GameTheme.Myth)] = 0.75f,
        [(GameGenre.MOBA, GameTheme.Cyberpunk)] = 0.7f,
        [(GameGenre.MOBA, GameTheme.PostApoc)] = 0.55f,
        [(GameGenre.MOBA, GameTheme.Steampunk)] = 0.5f,
        [(GameGenre.MOBA, GameTheme.Historical)] = 0.55f,
        [(GameGenre.MOBA, GameTheme.War)] = 0.5f,
        [(GameGenre.MOBA, GameTheme.Space)] = 0.65f,
        [(GameGenre.MOBA, GameTheme.Western)] = 0.35f,
        [(GameGenre.MOBA, GameTheme.School)] = 0.4f,
        [(GameGenre.MOBA, GameTheme.Horror)] = 0.3f,
        [(GameGenre.MOBA, GameTheme.Comedy)] = 0.35f,
        [(GameGenre.MOBA, GameTheme.Romance)] = 0.25f,
        [(GameGenre.MOBA, GameTheme.Mystery)] = 0.3f,
        // ── MMO ──
        [(GameGenre.MMO, GameTheme.Fantasy)] = 0.95f,
        [(GameGenre.MMO, GameTheme.SciFi)] = 0.85f,
        [(GameGenre.MMO, GameTheme.Modern)] = 0.65f,
        [(GameGenre.MMO, GameTheme.PostApoc)] = 0.6f,
        [(GameGenre.MMO, GameTheme.Cyberpunk)] = 0.7f,
        [(GameGenre.MMO, GameTheme.Myth)] = 0.75f,
        [(GameGenre.MMO, GameTheme.Space)] = 0.8f,
        [(GameGenre.MMO, GameTheme.Steampunk)] = 0.55f,
        [(GameGenre.MMO, GameTheme.Historical)] = 0.6f,
        [(GameGenre.MMO, GameTheme.War)] = 0.5f,
        [(GameGenre.MMO, GameTheme.Western)] = 0.35f,
        [(GameGenre.MMO, GameTheme.School)] = 0.4f,
        [(GameGenre.MMO, GameTheme.Horror)] = 0.35f,
        [(GameGenre.MMO, GameTheme.Comedy)] = 0.35f,
        [(GameGenre.MMO, GameTheme.Romance)] = 0.3f,
        [(GameGenre.MMO, GameTheme.Mystery)] = 0.35f,
        // ── RTS ──
        [(GameGenre.RTS, GameTheme.SciFi)] = 0.9f,
        [(GameGenre.RTS, GameTheme.War)] = 0.95f,
        [(GameGenre.RTS, GameTheme.Historical)] = 0.8f,
        [(GameGenre.RTS, GameTheme.Fantasy)] = 0.7f,
        [(GameGenre.RTS, GameTheme.Modern)] = 0.75f,
        [(GameGenre.RTS, GameTheme.PostApoc)] = 0.65f,
        [(GameGenre.RTS, GameTheme.Space)] = 0.7f,
        [(GameGenre.RTS, GameTheme.Cyberpunk)] = 0.6f,
        [(GameGenre.RTS, GameTheme.Steampunk)] = 0.5f,
        [(GameGenre.RTS, GameTheme.Myth)] = 0.55f,
        [(GameGenre.RTS, GameTheme.Western)] = 0.4f,
        [(GameGenre.RTS, GameTheme.School)] = 0.25f,
        [(GameGenre.RTS, GameTheme.Horror)] = 0.3f,
        [(GameGenre.RTS, GameTheme.Comedy)] = 0.25f,
        [(GameGenre.RTS, GameTheme.Romance)] = 0.15f,
        [(GameGenre.RTS, GameTheme.Mystery)] = 0.2f,
        // ── SAN ──
        [(GameGenre.SAN, GameTheme.Modern)] = 0.95f,
        [(GameGenre.SAN, GameTheme.Space)] = 0.9f,
        [(GameGenre.SAN, GameTheme.Fantasy)] = 0.8f,
        [(GameGenre.SAN, GameTheme.PostApoc)] = 0.75f,
        [(GameGenre.SAN, GameTheme.SciFi)] = 0.85f,
        [(GameGenre.SAN, GameTheme.Cyberpunk)] = 0.7f,
        [(GameGenre.SAN, GameTheme.Steampunk)] = 0.6f,
        [(GameGenre.SAN, GameTheme.Historical)] = 0.55f,
        [(GameGenre.SAN, GameTheme.War)] = 0.5f,
        [(GameGenre.SAN, GameTheme.Myth)] = 0.5f,
        [(GameGenre.SAN, GameTheme.Western)] = 0.6f,
        [(GameGenre.SAN, GameTheme.School)] = 0.35f,
        [(GameGenre.SAN, GameTheme.Horror)] = 0.4f,
        [(GameGenre.SAN, GameTheme.Comedy)] = 0.45f,
        [(GameGenre.SAN, GameTheme.Romance)] = 0.3f,
        [(GameGenre.SAN, GameTheme.Mystery)] = 0.35f,
        // ── ROG ──
        [(GameGenre.ROG, GameTheme.Fantasy)] = 0.95f,
        [(GameGenre.ROG, GameTheme.Horror)] = 0.8f,
        [(GameGenre.ROG, GameTheme.SciFi)] = 0.85f,
        [(GameGenre.ROG, GameTheme.PostApoc)] = 0.75f,
        [(GameGenre.ROG, GameTheme.Myth)] = 0.8f,
        [(GameGenre.ROG, GameTheme.Cyberpunk)] = 0.7f,
        [(GameGenre.ROG, GameTheme.Steampunk)] = 0.65f,
        [(GameGenre.ROG, GameTheme.Modern)] = 0.5f,
        [(GameGenre.ROG, GameTheme.Historical)] = 0.5f,
        [(GameGenre.ROG, GameTheme.War)] = 0.4f,
        [(GameGenre.ROG, GameTheme.Space)] = 0.7f,
        [(GameGenre.ROG, GameTheme.Western)] = 0.4f,
        [(GameGenre.ROG, GameTheme.School)] = 0.35f,
        [(GameGenre.ROG, GameTheme.Comedy)] = 0.4f,
        [(GameGenre.ROG, GameTheme.Romance)] = 0.2f,
        [(GameGenre.ROG, GameTheme.Mystery)] = 0.55f,
        // ── VIS ──
        [(GameGenre.VIS, GameTheme.Romance)] = 0.9f,
        [(GameGenre.VIS, GameTheme.School)] = 0.85f,
        [(GameGenre.VIS, GameTheme.Comedy)] = 0.7f,
        [(GameGenre.VIS, GameTheme.Mystery)] = 0.8f,
        [(GameGenre.VIS, GameTheme.Modern)] = 0.75f,
        [(GameGenre.VIS, GameTheme.Historical)] = 0.7f,
        [(GameGenre.VIS, GameTheme.Fantasy)] = 0.65f,
        [(GameGenre.VIS, GameTheme.Horror)] = 0.6f,
        [(GameGenre.VIS, GameTheme.SciFi)] = 0.55f,
        [(GameGenre.VIS, GameTheme.Cyberpunk)] = 0.5f,
        [(GameGenre.VIS, GameTheme.Myth)] = 0.5f,
        [(GameGenre.VIS, GameTheme.PostApoc)] = 0.4f,
        [(GameGenre.VIS, GameTheme.War)] = 0.3f,
        [(GameGenre.VIS, GameTheme.Space)] = 0.4f,
        [(GameGenre.VIS, GameTheme.Steampunk)] = 0.45f,
        [(GameGenre.VIS, GameTheme.Western)] = 0.35f,
        // ── PZL ──
        [(GameGenre.PZL, GameTheme.Comedy)] = 0.85f,
        [(GameGenre.PZL, GameTheme.Modern)] = 0.8f,
        [(GameGenre.PZL, GameTheme.Fantasy)] = 0.7f,
        [(GameGenre.PZL, GameTheme.Mystery)] = 0.75f,
        [(GameGenre.PZL, GameTheme.SciFi)] = 0.65f,
        [(GameGenre.PZL, GameTheme.School)] = 0.7f,
        [(GameGenre.PZL, GameTheme.Myth)] = 0.55f,
        [(GameGenre.PZL, GameTheme.Historical)] = 0.5f,
        [(GameGenre.PZL, GameTheme.Cyberpunk)] = 0.5f,
        [(GameGenre.PZL, GameTheme.Space)] = 0.55f,
        [(GameGenre.PZL, GameTheme.Steampunk)] = 0.5f,
        [(GameGenre.PZL, GameTheme.PostApoc)] = 0.4f,
        [(GameGenre.PZL, GameTheme.War)] = 0.3f,
        [(GameGenre.PZL, GameTheme.Western)] = 0.4f,
        [(GameGenre.PZL, GameTheme.Horror)] = 0.35f,
        [(GameGenre.PZL, GameTheme.Romance)] = 0.55f,

        // ── ETC（派对游戏）──
        [(GameGenre.ETC, GameTheme.Comedy)] = 1.0f,
        [(GameGenre.ETC, GameTheme.Modern)] = 0.85f,
        [(GameGenre.ETC, GameTheme.School)] = 0.9f,
        [(GameGenre.ETC, GameTheme.Fantasy)] = 0.6f,
        [(GameGenre.ETC, GameTheme.SciFi)] = 0.55f,
        [(GameGenre.ETC, GameTheme.Space)] = 0.5f,
        [(GameGenre.ETC, GameTheme.Myth)] = 0.45f,
        [(GameGenre.ETC, GameTheme.Ninja)] = 0.6f,
        [(GameGenre.ETC, GameTheme.Pirate)] = 0.65f,
        [(GameGenre.ETC, GameTheme.Historical)] = 0.4f,
        [(GameGenre.ETC, GameTheme.Western)] = 0.55f,
        [(GameGenre.ETC, GameTheme.Cyberpunk)] = 0.35f,
        [(GameGenre.ETC, GameTheme.Steampunk)] = 0.4f,
        [(GameGenre.ETC, GameTheme.Horror)] = 0.25f,
        [(GameGenre.ETC, GameTheme.War)] = 0.2f,
        [(GameGenre.ETC, GameTheme.Romance)] = 0.5f,
        [(GameGenre.ETC, GameTheme.Mystery)] = 0.4f,
        [(GameGenre.ETC, GameTheme.PostApoc)] = 0.3f,
        [(GameGenre.ETC, GameTheme.Dungeon)] = 0.45f,
        [(GameGenre.ETC, GameTheme.Workplace)] = 0.7f,
        [(GameGenre.ETC, GameTheme.DeepSea)] = 0.4f,
        [(GameGenre.ETC, GameTheme.Victorian)] = 0.5f,

        // ── TOW（塔防）──
        [(GameGenre.TOW, GameTheme.War)] = 0.95f,
        [(GameGenre.TOW, GameTheme.Fantasy)] = 0.9f,
        [(GameGenre.TOW, GameTheme.SciFi)] = 0.85f,
        [(GameGenre.TOW, GameTheme.Historical)] = 0.8f,
        [(GameGenre.TOW, GameTheme.Cyberpunk)] = 0.75f,
        [(GameGenre.TOW, GameTheme.PostApoc)] = 0.85f,
        [(GameGenre.TOW, GameTheme.Space)] = 0.7f,
        [(GameGenre.TOW, GameTheme.Myth)] = 0.75f,
        [(GameGenre.TOW, GameTheme.Steampunk)] = 0.65f,
        [(GameGenre.TOW, GameTheme.Modern)] = 0.6f,
        [(GameGenre.TOW, GameTheme.Horror)] = 0.55f,
        [(GameGenre.TOW, GameTheme.Comedy)] = 0.45f,
        [(GameGenre.TOW, GameTheme.Romance)] = 0.2f,
        [(GameGenre.TOW, GameTheme.School)] = 0.35f,
        [(GameGenre.TOW, GameTheme.Mystery)] = 0.4f,
        [(GameGenre.TOW, GameTheme.Western)] = 0.5f,
        [(GameGenre.TOW, GameTheme.Ninja)] = 0.6f,
        [(GameGenre.TOW, GameTheme.Pirate)] = 0.65f,
        [(GameGenre.TOW, GameTheme.Dungeon)] = 0.8f,
        [(GameGenre.TOW, GameTheme.Workplace)] = 0.35f,
        [(GameGenre.TOW, GameTheme.DeepSea)] = 0.55f,
        [(GameGenre.TOW, GameTheme.Victorian)] = 0.45f,

        // ── SUR（生存）──
        [(GameGenre.SUR, GameTheme.PostApoc)] = 1.0f,
        [(GameGenre.SUR, GameTheme.Horror)] = 0.9f,
        [(GameGenre.SUR, GameTheme.DeepSea)] = 0.95f,
        [(GameGenre.SUR, GameTheme.Dungeon)] = 0.85f,
        [(GameGenre.SUR, GameTheme.Space)] = 0.85f,
        [(GameGenre.SUR, GameTheme.Modern)] = 0.7f,
        [(GameGenre.SUR, GameTheme.Historical)] = 0.75f,
        [(GameGenre.SUR, GameTheme.Fantasy)] = 0.6f,
        [(GameGenre.SUR, GameTheme.SciFi)] = 0.65f,
        [(GameGenre.SUR, GameTheme.War)] = 0.75f,
        [(GameGenre.SUR, GameTheme.Western)] = 0.7f,
        [(GameGenre.SUR, GameTheme.Pirate)] = 0.8f,
        [(GameGenre.SUR, GameTheme.Cyberpunk)] = 0.6f,
        [(GameGenre.SUR, GameTheme.Steampunk)] = 0.5f,
        [(GameGenre.SUR, GameTheme.Myth)] = 0.45f,
        [(GameGenre.SUR, GameTheme.School)] = 0.3f,
        [(GameGenre.SUR, GameTheme.Comedy)] = 0.35f,
        [(GameGenre.SUR, GameTheme.Romance)] = 0.15f,
        [(GameGenre.SUR, GameTheme.Mystery)] = 0.4f,
        [(GameGenre.SUR, GameTheme.Ninja)] = 0.55f,
        [(GameGenre.SUR, GameTheme.Workplace)] = 0.4f,
        [(GameGenre.SUR, GameTheme.Victorian)] = 0.5f,

        // ── MOV（互动电影）──
        [(GameGenre.MOV, GameTheme.Mystery)] = 0.95f,
        [(GameGenre.MOV, GameTheme.Modern)] = 0.9f,
        [(GameGenre.MOV, GameTheme.Horror)] = 0.85f,
        [(GameGenre.MOV, GameTheme.Romance)] = 0.9f,
        [(GameGenre.MOV, GameTheme.SciFi)] = 0.8f,
        [(GameGenre.MOV, GameTheme.Cyberpunk)] = 0.85f,
        [(GameGenre.MOV, GameTheme.Historical)] = 0.75f,
        [(GameGenre.MOV, GameTheme.Western)] = 0.7f,
        [(GameGenre.MOV, GameTheme.Fantasy)] = 0.65f,
        [(GameGenre.MOV, GameTheme.Space)] = 0.65f,
        [(GameGenre.MOV, GameTheme.DeepSea)] = 0.7f,
        [(GameGenre.MOV, GameTheme.War)] = 0.6f,
        [(GameGenre.MOV, GameTheme.PostApoc)] = 0.75f,
        [(GameGenre.MOV, GameTheme.Steampunk)] = 0.55f,
        [(GameGenre.MOV, GameTheme.Myth)] = 0.5f,
        [(GameGenre.MOV, GameTheme.School)] = 0.6f,
        [(GameGenre.MOV, GameTheme.Comedy)] = 0.55f,
        [(GameGenre.MOV, GameTheme.Dungeon)] = 0.4f,
        [(GameGenre.MOV, GameTheme.Workplace)] = 0.65f,
        [(GameGenre.MOV, GameTheme.Ninja)] = 0.5f,
        [(GameGenre.MOV, GameTheme.Pirate)] = 0.55f,
        [(GameGenre.MOV, GameTheme.Victorian)] = 0.7f,

        // ── 新主题 × 现有类型 ──
        [(GameGenre.RPG, GameTheme.Ninja)] = 0.7f,
        [(GameGenre.RPG, GameTheme.Pirate)] = 0.6f,
        [(GameGenre.RPG, GameTheme.Victorian)] = 0.55f,
        [(GameGenre.RPG, GameTheme.DeepSea)] = 0.5f,
        [(GameGenre.RPG, GameTheme.Dungeon)] = 0.9f,
        [(GameGenre.RPG, GameTheme.Workplace)] = 0.25f,
        [(GameGenre.ACT, GameTheme.Ninja)] = 0.9f,
        [(GameGenre.ACT, GameTheme.Pirate)] = 0.8f,
        [(GameGenre.ACT, GameTheme.Victorian)] = 0.55f,
        [(GameGenre.ACT, GameTheme.DeepSea)] = 0.5f,
        [(GameGenre.ACT, GameTheme.Dungeon)] = 0.85f,
        [(GameGenre.ACT, GameTheme.Workplace)] = 0.3f,
        [(GameGenre.FPS, GameTheme.Ninja)] = 0.4f,
        [(GameGenre.FPS, GameTheme.Pirate)] = 0.4f,
        [(GameGenre.FPS, GameTheme.Victorian)] = 0.35f,
        [(GameGenre.FPS, GameTheme.DeepSea)] = 0.35f,
        [(GameGenre.FPS, GameTheme.Dungeon)] = 0.3f,
        [(GameGenre.FPS, GameTheme.Workplace)] = 0.25f,
        [(GameGenre.AVG, GameTheme.Ninja)] = 0.6f,
        [(GameGenre.AVG, GameTheme.Pirate)] = 0.65f,
        [(GameGenre.AVG, GameTheme.Victorian)] = 0.75f,
        [(GameGenre.AVG, GameTheme.DeepSea)] = 0.7f,
        [(GameGenre.AVG, GameTheme.Dungeon)] = 0.7f,
        [(GameGenre.AVG, GameTheme.Workplace)] = 0.5f,
        [(GameGenre.SLG, GameTheme.Ninja)] = 0.65f,
        [(GameGenre.SLG, GameTheme.Pirate)] = 0.6f,
        [(GameGenre.SLG, GameTheme.Victorian)] = 0.55f,
        [(GameGenre.SLG, GameTheme.DeepSea)] = 0.5f,
        [(GameGenre.SLG, GameTheme.Dungeon)] = 0.6f,
        [(GameGenre.SLG, GameTheme.Workplace)] = 0.45f,
        [(GameGenre.SIM, GameTheme.Ninja)] = 0.35f,
        [(GameGenre.SIM, GameTheme.Pirate)] = 0.4f,
        [(GameGenre.SIM, GameTheme.Victorian)] = 0.55f,
        [(GameGenre.SIM, GameTheme.DeepSea)] = 0.5f,
        [(GameGenre.SIM, GameTheme.Dungeon)] = 0.4f,
        [(GameGenre.SIM, GameTheme.Workplace)] = 0.8f,
        [(GameGenre.RAC, GameTheme.Ninja)] = 0.35f,
        [(GameGenre.RAC, GameTheme.Pirate)] = 0.3f,
        [(GameGenre.RAC, GameTheme.Victorian)] = 0.4f,
        [(GameGenre.RAC, GameTheme.DeepSea)] = 0.2f,
        [(GameGenre.RAC, GameTheme.Dungeon)] = 0.2f,
        [(GameGenre.RAC, GameTheme.Workplace)] = 0.3f,
        [(GameGenre.SPO, GameTheme.Ninja)] = 0.3f,
        [(GameGenre.SPO, GameTheme.Pirate)] = 0.2f,
        [(GameGenre.SPO, GameTheme.Victorian)] = 0.35f,
        [(GameGenre.SPO, GameTheme.DeepSea)] = 0.2f,
        [(GameGenre.SPO, GameTheme.Dungeon)] = 0.2f,
        [(GameGenre.SPO, GameTheme.Workplace)] = 0.4f,
        [(GameGenre.MUS, GameTheme.Ninja)] = 0.3f,
        [(GameGenre.MUS, GameTheme.Pirate)] = 0.35f,
        [(GameGenre.MUS, GameTheme.Victorian)] = 0.55f,
        [(GameGenre.MUS, GameTheme.DeepSea)] = 0.4f,
        [(GameGenre.MUS, GameTheme.Dungeon)] = 0.25f,
        [(GameGenre.MUS, GameTheme.Workplace)] = 0.35f,
        [(GameGenre.FTG, GameTheme.Ninja)] = 0.9f,
        [(GameGenre.FTG, GameTheme.Pirate)] = 0.7f,
        [(GameGenre.FTG, GameTheme.Victorian)] = 0.5f,
        [(GameGenre.FTG, GameTheme.DeepSea)] = 0.4f,
        [(GameGenre.FTG, GameTheme.Dungeon)] = 0.65f,
        [(GameGenre.FTG, GameTheme.Workplace)] = 0.35f,
        [(GameGenre.MOBA, GameTheme.Ninja)] = 0.3f,
        [(GameGenre.MOBA, GameTheme.Pirate)] = 0.3f,
        [(GameGenre.MOBA, GameTheme.Victorian)] = 0.2f,
        [(GameGenre.MOBA, GameTheme.DeepSea)] = 0.3f,
        [(GameGenre.MOBA, GameTheme.Dungeon)] = 0.35f,
        [(GameGenre.MOBA, GameTheme.Workplace)] = 0.25f,
        [(GameGenre.MMO, GameTheme.Ninja)] = 0.3f,
        [(GameGenre.MMO, GameTheme.Pirate)] = 0.4f,
        [(GameGenre.MMO, GameTheme.Victorian)] = 0.3f,
        [(GameGenre.MMO, GameTheme.DeepSea)] = 0.3f,
        [(GameGenre.MMO, GameTheme.Dungeon)] = 0.55f,
        [(GameGenre.MMO, GameTheme.Workplace)] = 0.2f,
        [(GameGenre.RTS, GameTheme.Ninja)] = 0.55f,
        [(GameGenre.RTS, GameTheme.Pirate)] = 0.5f,
        [(GameGenre.RTS, GameTheme.Victorian)] = 0.5f,
        [(GameGenre.RTS, GameTheme.DeepSea)] = 0.35f,
        [(GameGenre.RTS, GameTheme.Dungeon)] = 0.4f,
        [(GameGenre.RTS, GameTheme.Workplace)] = 0.3f,
        [(GameGenre.HOR, GameTheme.Ninja)] = 0.35f,
        [(GameGenre.HOR, GameTheme.Pirate)] = 0.4f,
        [(GameGenre.HOR, GameTheme.Victorian)] = 0.6f,
        [(GameGenre.HOR, GameTheme.DeepSea)] = 0.7f,
        [(GameGenre.HOR, GameTheme.Dungeon)] = 0.65f,
        [(GameGenre.HOR, GameTheme.Workplace)] = 0.3f,
        [(GameGenre.SAN, GameTheme.Ninja)] = 0.4f,
        [(GameGenre.SAN, GameTheme.Pirate)] = 0.5f,
        [(GameGenre.SAN, GameTheme.Victorian)] = 0.45f,
        [(GameGenre.SAN, GameTheme.DeepSea)] = 0.6f,
        [(GameGenre.SAN, GameTheme.Dungeon)] = 0.65f,
        [(GameGenre.SAN, GameTheme.Workplace)] = 0.35f,
        [(GameGenre.ROG, GameTheme.Ninja)] = 0.55f,
        [(GameGenre.ROG, GameTheme.Pirate)] = 0.55f,
        [(GameGenre.ROG, GameTheme.Victorian)] = 0.45f,
        [(GameGenre.ROG, GameTheme.DeepSea)] = 0.55f,
        [(GameGenre.ROG, GameTheme.Dungeon)] = 0.95f,
        [(GameGenre.ROG, GameTheme.Workplace)] = 0.2f,
        [(GameGenre.VIS, GameTheme.Ninja)] = 0.4f,
        [(GameGenre.VIS, GameTheme.Pirate)] = 0.4f,
        [(GameGenre.VIS, GameTheme.Victorian)] = 0.7f,
        [(GameGenre.VIS, GameTheme.DeepSea)] = 0.45f,
        [(GameGenre.VIS, GameTheme.Dungeon)] = 0.4f,
        [(GameGenre.VIS, GameTheme.Workplace)] = 0.6f,
        [(GameGenre.PZL, GameTheme.Ninja)] = 0.4f,
        [(GameGenre.PZL, GameTheme.Pirate)] = 0.45f,
        [(GameGenre.PZL, GameTheme.Victorian)] = 0.5f,
        [(GameGenre.PZL, GameTheme.DeepSea)] = 0.4f,
        [(GameGenre.PZL, GameTheme.Dungeon)] = 0.55f,
        [(GameGenre.PZL, GameTheme.Workplace)] = 0.5f,
    };

    public override void _Ready()
    {
        _gm = GetNode<GameManager>("..");
        _techMgr = GetNode<TechManager>("../TechManager");
        _empMgr = GetNode<EmployeeManager>("../EmployeeManager");
        _res = GetNode<ResourceManager>("../ResourceManager");
        _rooms = GetNode<RoomManager>("../RoomManager");
        RegisterPlaytestSave();
        RegisterGameSalesSave();
        RegisterPreorderSave();
    }

    /// <summary>
    /// 立项
    /// </summary>
    public GameProject CreateProject(string name, GameGenre genre, GameTheme theme,
        Platform platform, float estimatedMonths, MarketingStrategy marketing,
        float marketingBudget, float scale = 0.5f, PriceModel priceModel = PriceModel.BuyToPlay,
        float adIntensity = 0, List<string> componentIds = null, string ipName = null,
        string labelName = null,
        float predScore = 0, int predSales = 0, SequelStrategy sequelStrat = SequelStrategy.Cautious,
        DesignPhilosophy philosophy = DesignPhilosophy.Balanced,
        float budgetGraphics = 0.33f, float budgetAudio = 0.33f, float budgetGameplay = 0.34f,
        double customPrice = -1, float[] designProfile = null, DesignBlueprint blueprint = null) =>
        CreateProject(false, name, genre, theme, platform, estimatedMonths, marketing, marketingBudget, scale,
            priceModel, adIntensity, componentIds, ipName, labelName, predScore, predSales, sequelStrat, philosophy,
            budgetGraphics, budgetAudio, budgetGameplay, customPrice, designProfile, blueprint: blueprint);

    public float WizardCalendarCapacity(Team team, float scale) => CanTakeProject(team)
        ? ProjectScopeRules.Settings.CalendarCapacity(CalculateTeamSpeed(team), scale) : 0;

    public WizardProjectQuote PreviewWizardProject(WizardProjectPlan plan, AdaptationEstimate estimate)
        => PreviewWizardProject(plan, estimate, null);

    internal WizardProjectQuote PreviewWizardProject(WizardProjectPlan plan, AdaptationEstimate estimate, IndustryPlatformTarget target)
    {
        if (plan == null || plan.MarketingBudget < 0) return default;
        float scale = plan.ScalePercent / 100f;
        var design = ProjectCostDesign(null);
        if (target != null) design = design?.ForTarget(target);
        var economics = QuoteProjectEconomics(scale, null, design);
        long marketing = plan.MarketingBudget;
        var team = Services.TeamManager?.Teams.FirstOrDefault(t => t.DesktopId == plan.TeamId);
        double labor = team?.Members.Count > 0 && estimate != null
            ? team.Members.Average(member => (double)Math.Max(0, _gm.IndustryPayrollCost(member))) * estimate.TotalPersonMonths : 0;
        var engine = _gm.IsExternalEngineId(plan.EngineId) && (plan.TargetIsasBySystem == null ||
            WizardTechnology.UsesProjectEngine(plan.EngineId, plan.SystemIds.Select(plan.LanguageForSystem)))
            ? _gm.PreviewEnginePurchase(plan.EngineId, team?.Members.Count ?? 1) : null;
        var middleware = _gm.QuoteMiddleware(plan.MiddlewareIds, plan.SystemIds);
        long licenseCost = (engine?.Upfront ?? 0) + middleware.Upfront;
        long renewalMonths = estimate == null || !double.IsFinite(estimate.TotalMonths) ? 0 :
            (long)Math.Clamp(Math.Ceiling(estimate.TotalMonths) - 1, 0, int.MaxValue);
        decimal expectedRenewals = (decimal)(engine?.Monthly ?? 0) * renewalMonths;
        bool fits = marketing <= long.MaxValue - economics.SigningFee - licenseCost;
        bool affordable = fits && _gm.AcquisitionBusinessBlockReason(EmpireKind.Games) == null && middleware.Allowed && engine?.Allowed != false && AllowsProjectMarketing(marketing, ProjectMarketingLimit) &&
            CanFundProject(economics.ContractValue + licenseCost, marketing);
        return new(economics.ContractValue, economics.SigningFee + licenseCost, marketing, fits ? economics.SigningFee + licenseCost + marketing : long.MaxValue,
            double.IsFinite(labor) && labor >= 0 && labor < long.MaxValue ? (long)Math.Ceiling(labor) : long.MaxValue, affordable) { B07DependencyCost = licenseCost, B07EstimatedRenewals = expectedRenewals };
    }

    private bool _creatingWizardProject;

    public GameProject CreateWizardProject(string name, GameGenre genre, GameTheme theme, Platform platform,
        Team team, GameEngine engine, WizardProjectPlan plan, AdaptationEstimate estimate) =>
        CreateWizardProject(name, genre, theme, platform, team, engine, plan, estimate, null);

    public GameProject CreateWizardProject(string name, GameGenre genre, GameTheme theme, Platform platform,
        Team team, GameEngine engine, WizardProjectPlan plan, AdaptationEstimate estimate, Func<bool> validNow) =>
        CreateWizardProject(name, genre, theme, platform, team, engine, plan, estimate, validNow, null);

    internal GameProject CreateWizardProject(string name, GameGenre genre, GameTheme theme, Platform platform,
        Team team, GameEngine engine, WizardProjectPlan plan, AdaptationEstimate estimate, Func<bool> validNow, IndustryPlatformTarget target)
    {
        if (_creatingWizardProject || !CanTakeProject(team) || string.IsNullOrWhiteSpace(name) ||
            !Enum.IsDefined(genre) || !Enum.IsDefined(theme) || !Enum.IsDefined(platform) || plan == null ||
            !Enum.IsDefined(plan.Philosophy) || string.IsNullOrWhiteSpace(plan.LanguageId) ||
            plan.EngineId == null && engine != null || !string.IsNullOrEmpty(plan.TeamId) && team.DesktopId != plan.TeamId ||
            !ProjectAllocation.ValidShares(plan.DesignShares, 5) || !ProjectAllocation.ValidShares(plan.ResourceShares, 3) ||
            plan.SystemIds is not { Length: > 0 } || plan.SystemIds.Any(string.IsNullOrWhiteSpace) || plan.RewriteSystemIds == null ||
            plan.SystemIds.Distinct().Count() != plan.SystemIds.Length || plan.RewriteSystemIds.Distinct().Count() != plan.RewriteSystemIds.Length ||
            estimate?.Targets == null || !double.IsFinite(estimate.TotalPersonMonths) || estimate.TotalPersonMonths <= 0 ||
            !float.IsFinite((float)estimate.TotalMonths) || (float)estimate.TotalMonths <= 0) return null;

        var included = estimate.Targets.Where(t => t.Included).ToArray();
        if (included.Length != plan.SystemIds.Length || included.Count(t => t.IsMain) != 1 || included.Any(t => !t.CanSelect) ||
            !included.Any(t => t.IsMain && t.SystemId == plan.SystemIds[0]) ||
            !plan.SystemIds.ToHashSet().SetEquals(included.Select(t => t.SystemId)) ||
            !plan.RewriteSystemIds.ToHashSet().SetEquals(included.Where(t => t.IndependentMonths > 0).Select(t => t.SystemId)) ||
            !ExplicitTargetIsasMatch(plan, included)) return null;

        _creatingWizardProject = true;
        try
        {
            var languages = ResolveSigningLanguages(plan);
            if (languages == null) return null;
            var systems = OrderedReleaseSystems(plan, included, out int firstBatchSize);
            if (systems == null) return null;
            var majors = _gm.GameSystemMajors(systems);
            if (!SigningTargetIsasValid(plan, languages, majors)) return null;
            var snapshot = plan.Snapshot(team) with
            {
                SystemIds = systems, SystemMajors = majors, PlatformSdkTargets = _gm.WizardSdkTargets(systems),
                TargetLanguages = languages, TargetInstructionSets = SigningInstructionSets(systems, majors),
                ReleasedSystemCount = firstBatchSize
            };
            if (target != null && (!_gm.NewIsaAllowsLanguage(target.Specification, languages[systems[0]]) || target.Platform != platform)) return null;
            var build = _gm.QuoteGameInstructionBuild(target, languages[systems[0]], snapshot.RequireIsaExtensions);
            if (snapshot.RequireIsaExtensions && build == null || plan.SignedInstructionBuild != null && plan.SignedInstructionBuild != build)
                return null;
            snapshot = snapshot with { SignedInstructionBuild = build };
            if (snapshot.TargetIsasBySystem != null && !WizardTechnology.UsesProjectEngine(snapshot.EngineId, languages.Values))
                engine = null;
            var quote = PreviewWizardProject(snapshot, estimate, target);
            if (!quote.CanAfford) return null;
            return CreateProject(true, name.Trim(), genre, theme, platform, snapshot.BaseMonths, MarketingStrategy.Normal,
                snapshot.MarketingBudget, snapshot.ScalePercent / 100f, ipName: snapshot.IPName, philosophy: snapshot.Philosophy,
                budgetGraphics: snapshot.ResourceShares[0], budgetAudio: snapshot.ResourceShares[1], budgetGameplay: snapshot.ResourceShares[2],
                designProfile: snapshot.DesignShares, selectedEngine: engine, blueprint: target == null ? null : ProjectCostDesign(null)?.ForTarget(target),
                quotedDevelopment: quote.ContractValue,
                wizardPlan: snapshot, wizardTeam: team, wizardEstimate: estimate,
                validNow: () => validNow?.Invoke() != false && SigningTechnologyStillValid(snapshot) &&
                    _gm.QuoteGameInstructionBuild(target, snapshot.LanguageForSystem(snapshot.SystemIds[0]), snapshot.RequireIsaExtensions) == snapshot.SignedInstructionBuild);
        }
        finally { _creatingWizardProject = false; }
    }

    internal GameProject CreateProject(bool fundMarketing, string name, GameGenre genre, GameTheme theme,
        Platform platform, float estimatedMonths, MarketingStrategy marketing,
        double marketingBudget, float scale = 0.5f, PriceModel priceModel = PriceModel.BuyToPlay,
        float adIntensity = 0, List<string> componentIds = null, string ipName = null,
        string labelName = null,
        float predScore = 0, int predSales = 0, SequelStrategy sequelStrat = SequelStrategy.Cautious,
        DesignPhilosophy philosophy = DesignPhilosophy.Balanced,
        float budgetGraphics = 0.33f, float budgetAudio = 0.33f, float budgetGameplay = 0.34f,
        double customPrice = -1, float[] designProfile = null, GameEngine selectedEngine = null, bool onlineServices = false, GameProject sequelSource = null, DesignBlueprint blueprint = null, bool consoleHardware = false, long? quotedDevelopment = null,
        WizardProjectPlan wizardPlan = null, Team wizardTeam = null, AdaptationEstimate wizardEstimate = null, Func<bool> validNow = null)
    {
        if (_gm.AcquisitionBusinessBlockReason(EmpireKind.Games) != null || !Enum.IsDefined(priceModel) || !float.IsFinite(scale) ||
            priceModel == PriceModel.BuyToPlay && customPrice != -1f && !ProductPricing.Valid(customPrice) ||
            !ProjectAllocation.ValidShares(new[] { budgetGraphics, budgetAudio, budgetGameplay }, 3) ||
            designProfile != null && !ProjectAllocation.ValidShares(designProfile, 5)) return null;
        if (_gm.HasIndustryCampaign && (!_gm.EraPlatform(platform) || !_gm.EraGenre(genre) ||
            onlineServices && !_gm.F18NetworkGamesAvailable || priceModel == PriceModel.Free && !_gm.EraFreeToPlay ||
            componentIds is { Count: > 0 } && GameComponentDB.GetAllWithMods().Any(c => componentIds.Contains(c.Id) && !_gm.EraComponent(c)))) return null;
        var equippedObjs = componentIds == null ? Array.Empty<GameComponent>() :
            GameComponentDB.GetAllWithMods().Where(c => componentIds.Contains(c.Id)).ToArray();
        if (equippedObjs.Any(c => IsAiFeature(c.RequiredTech) && !_techMgr.IsResearched(c.RequiredTech))) return null;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeProjectCreate);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeProjectCreate)) return null;
        int garagePublisherShare = 0;
        DesignBudget signedBudget = null;
        if (!consoleHardware && fundMarketing) blueprint = ProjectCostDesign(blueprint);
        if (blueprint != null)
        {
            if (blueprint.Target is { } requested)
            {
                var machine = _gm.ResolveOwnTarget(requested.ProductId);
                if (consoleHardware || !requested.Own || machine == null || machine.Platform != platform) return null;
                blueprint = blueprint.ForTarget(machine);
            }
            else blueprint = blueprint.ForTarget(null);
            signedBudget = blueprint.Quote(platform, componentIds);
            if (blueprint.Has(DesignBlueprint.GarageScrolling) && !_gm.GarageScrollingUnlocked || !signedBudget.Fits) return null;
            if (blueprint.UseGaragePublisher)
            {
                garagePublisherShare = _gm.GaragePublisherQuote;
                if (garagePublisherShare == 0 || !ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem)) return null;
            }
        }
        name = GameTitles.LimitName(name);
        if (!_gm.HasFranchiseGameRights(sequelSource, ipName) ||
            sequelSource != null && (!UsesFullProduction(sequelSource) || !ReleasedGameSources().Contains(sequelSource))) return null;
        var economics = QuoteProjectEconomics(scale, sequelSource, blueprint);
        long development = consoleHardware ? 0 : economics.SigningFee;
        double marketingCharge = fundMarketing ? marketingBudget : 0;
        if (quotedDevelopment.HasValue && economics.ContractValue != quotedDevelopment.Value) return null;
        var rules = ProjectScopeRules.Settings;
        float calendarCapacity = wizardTeam != null ? WizardCalendarCapacity(wizardTeam, scale) :
            consoleHardware ? 1 : ProjectCalendarCapacity(rules, scale, ForecastCrew(sequelSource == null ? DefaultTeamWorkKind.NewGame : DefaultTeamWorkKind.Sequel));
        float scopeMonths = rules.NominalMonths(estimatedMonths, scale) * ProjectReleaseRules.Settings.SequelWorkMultiplier(sequelSource) / calendarCapacity;
        if (!consoleHardware)
        {
            // Public legacy callers may omit the blueprint. Use the same commitment
            // for the cash check while keeping their existing project format.
            long developmentCommitment = blueprint != null ? economics.ContractValue :
                QuoteProjectEconomics(scale, sequelSource, ProjectCostDesign(null)).ContractValue;
            if (!float.IsFinite(estimatedMonths) || estimatedMonths <= 0 || !float.IsFinite(scopeMonths) ||
                scale < rules.MinimumPercent / 100f || scale > ProjectHistoryLimit(rules) / 100f ||
                fundMarketing && !AllowsProjectMarketing(marketingBudget, ProjectMarketingLimit) ||
                !CanFundProject(developmentCommitment, marketingBudget)) return null;
        }
        GameManager.EnginePurchaseQuote enginePurchase = null;
        long dependencyCosts = 0;
        string category = sequelSource == null ? "project_development" : "post_release";
        if (wizardPlan != null)
        {
            if (validNow?.Invoke() == false || !CanTakeProject(wizardTeam) ||
                selectedEngine != null && (!_gm.Engines.Contains(selectedEngine) || !selectedEngine.AvailableForNewProjects) ||
                !CanFundProject(economics.ContractValue, marketingCharge)) return null;
            if (_gm.IsExternalEngineId(wizardPlan.EngineId) && (wizardPlan.TargetIsasBySystem == null ||
                WizardTechnology.UsesProjectEngine(wizardPlan.EngineId, wizardPlan.SystemIds.Select(wizardPlan.LanguageForSystem))))
            {
                enginePurchase = _gm.PreviewEnginePurchase(wizardPlan.EngineId, wizardTeam.Members.Count);
                if (!enginePurchase.Allowed) return null;
            }
            var middleware = _gm.QuoteMiddleware(wizardPlan.MiddlewareIds, wizardPlan.SystemIds);
            if (!middleware.Allowed) return null;
            dependencyCosts = middleware.Upfront + (enginePurchase?.Upfront ?? 0);
            if (!CanFundProject(economics.ContractValue + dependencyCosts, marketingCharge)) return null;
            long previous = Projects.Concat(CompletedProjects).Select(p => p.WizardPlan?.Sequence ?? 0L).DefaultIfEmpty().Max();
            if (previous == long.MaxValue) return null;
            wizardPlan = _gm.SignBuildLanguages(wizardPlan) with { Sequence = previous + 1 };
        }
        if (!consoleHardware && !_gm.HasGamePlatformSdk(platform, blueprint?.Target, wizardPlan)) return null;
        if (!_res.FundProject(development, marketingCharge, category, name, dependencyCosts)) return null;

        double suggestedPrice = priceModel == PriceModel.Free ? 0 :
            customPrice == -1 ? ProductPricing.Round(ProductPricing.GameRecommendation(scale, equippedObjs)) : customPrice;

        var proj = new GameProject
        {
            DesktopId = IndustryReplay.Id("project").ToString("N"),
            PlatformCatalogId = IndustryReplay.Id("catalog").ToString("N"),
            Name = name,
            Genre = genre,
            Theme = theme,
            Platform = platform,
            Phase = DevPhase.Planning,
            WizardPlan = wizardPlan,
            EstimatedMonths = estimatedMonths,
            Marketing = marketing,
            PlannedMarketingBudget = marketingBudget,
            GaragePublisherSharePercent = garagePublisherShare,
            OnlineServices = onlineServices,
            Scale = scale,
            PriceModel = priceModel,
            AdIntensity = adIntensity,
            PostRelease = consoleHardware ? PostReleaseType.ConsoleHardware : sequelSource == null ? PostReleaseType.None : PostReleaseType.Sequel,
            BaseProject = sequelSource,
            DevelopmentCost = development + dependencyCosts,
            IPName = ipName,
            LabelName = labelName,
            PredecessorScore = sequelSource?.FinalScore ?? predScore,
            PredecessorSales = sequelSource?.Sales ?? predSales,
            SequelStrat = sequelStrat,
            Philosophy = philosophy,
            DesignProfile = designProfile?.ToArray() ?? new float[] { 0.2f, 0.2f, 0.2f, 0.2f, 0.2f },
            BudgetGraphics = budgetGraphics,
            BudgetAudio = budgetAudio,
            BudgetGameplay = budgetGameplay,
            OriginalListPrice = suggestedPrice,
            ConsoleDesignedGeneration = platform is Platform.Console or Platform.All ? _gm.CurrentConsoleGen : 0,
        };

        var engine = wizardPlan != null ? selectedEngine : selectedEngine ?? _gm.Engines.FirstOrDefault(e => e.AvailableForNewProjects);
        proj.BindEngine(engine);
        proj.ExternalEngine = _gm.ConfirmEnginePurchase(enginePurchase, name);
        proj.MiddlewareIds = wizardPlan?.MiddlewareIds ?? [];
        _gm.CreditMiddlewareVendors(proj.MiddlewareIds, name);
        if (proj.ExternalEngine != null) proj.EngineName = new WizardTechnology(_gm).EngineDisplayName(wizardPlan.EngineId);

        // 开发周期受规模影响（基础值来自玩家调整）
        float playerEstimate = estimatedMonths;
        proj.EstimatedMonths = scopeMonths;
        proj.ProjectCalendarCapacity = calendarCapacity;

        bool legacyGenreTheme = UsesLegacyGenreThemeRules(proj);
        proj.DevLog.Add(legacyGenreTheme
            ? PlaytestText.Get("project", name, genre.Name(), theme.Name(), proj.GenreThemeCompatibility)
            : Loc.TrF("devmenu.genre_selected", genre.Name(), theme.Name()));

        // ── 自动生成宣传语 ──
        proj.AutoTagline = GenerateTagline(genre, theme);
        proj.GameCoverStyle = GenerateCoverStyle(genre, theme, scale);
        proj.DevLog.Add(PlaytestText.Get("look", proj.GameCoverStyle));
        if (!string.IsNullOrEmpty(ipName))
        {
            if (IsSequelProject(proj))
                proj.DevLog.Add(PlaytestText.Get("sequel", ipName, proj.PredecessorScore));
            else
                proj.DevLog.Add(PlaytestText.Get("ip", ipName));
        }

        // 严重不符惩罚
        if (legacyGenreTheme && proj.GenreThemeCompatibility < 0.4f)
        {
            proj.EstimatedMonths *= 1.6f; // +60%开发时间
            proj.DevLog.Add(PlaytestText.Get("mismatch"));
        }

        // 初始品质基线（Mod 可通过 BalanceModDB 覆盖）
        proj.GraphicsScore = BalanceModDB.Get("project.init.graphics", 30f);
        proj.GameplayScore = InitialGameplay(proj.GenreThemeCompatibility, legacyGenreTheme);
        proj.AudioScore = BalanceModDB.Get("project.init.audio", 20f);
        proj.NetworkScore = BalanceModDB.Get("project.init.network", 10f);
        proj.StoryScore = BalanceModDB.Get("project.init.story", 15f);
        proj.StabilityScore = BalanceModDB.Get("project.init.stability", 30f);

        CheckEngineCompatibility(proj);
        var productionEngine = _gm.EngineForSignedDependencies(enginePurchase?.Offer, engine, proj.MiddlewareIds);
        proj.MissingFeatures = MissingEngineFeatures(productionEngine, equippedObjs, proj.OnlineServices);

        // 科技加成
        ApplyTechBonuses(proj);

        // ── 组件加成 ──
        if (componentIds != null)
        {
            proj.EquippedComponents = new List<string>(componentIds);
            foreach (var c in equippedObjs)
            {
                foreach (var (attr, bonus) in c.Effects)
                {
                    switch (attr)
                    {
                        case "graphics": proj.GraphicsScore += bonus; break;
                        case "gameplay": proj.GameplayScore += bonus; break;
                        case "audio": proj.AudioScore += bonus; break;
                        case "story": proj.StoryScore += bonus; break;
                        case "network": proj.NetworkScore += bonus; break;
                        case "stability": proj.StabilityScore += bonus; break;
                    }
                }
            }
            var synergies = GameComponentDB.ComputeSynergies(equippedObjs);
            proj.SynergyBonus = synergies.Values.Sum();
            proj.GameplayScore += proj.SynergyBonus * 0.5f;
            if (synergies.Count > 0)
                proj.DevLog.Add(Loc.TrF("development.log.synergy", proj.SynergyBonus, string.Join(", ", synergies.Select(kv => $"{EnumNames.SynergyName(kv.Key)}+{kv.Value:F1}"))));

            // 组件越多，开发时间越长（无上限，但边际递增）
            int compCount = componentIds.Count;
            if (compCount > 3)
            {
                float extra = ComponentTimePenalty(compCount);
                proj.ComponentDevPenalty = extra;
                proj.EstimatedMonths *= (1 + extra);
                proj.DevLog.Add(Loc.TrF("development.log.complexity", extra*100, compCount));
            }
        }

        if (equippedObjs.Any(component => IsAiFeature(component.RequiredTech)))
            proj.GameplayScore += proj.AIScore * ProjectReleaseRules.Settings.AiGameplayWeight;

        proj.BeginReleaseTracking(fundMarketing && marketingBudget > 0);
        proj.TrackedMarketingSpend = fundMarketing ? marketingBudget : 0;
        if (wizardTeam != null)
        {
            wizardTeam.CurrentProject = proj;
            wizardTeam.Task = TeamTask.DevelopGame;
        }
        Projects.Add(proj);
        if (blueprint != null && UsesFullProduction(proj))
        {
            ApplySignedBlueprint(proj, blueprint, signedBudget, _gm.EngineeringPlayFeatures(blueprint, productionEngine, proj.OnlineServices));
            if (blueprint.Engineering != null)
                SignPrototype(proj, economics);
        }
        if (wizardEstimate != null)
        {
            proj.EstimatedMonths = (float)wizardEstimate.TotalMonths;
            proj.F06SignedEngineVersion = new WizardTechnology(_gm).SoftwareEngineVersion(wizardPlan.EngineId);
            proj.F06BaseGameTeamSize = wizardTeam.Members.Count - wizardPlan.RewriteSystemIds.Length;
            proj.F06BaseGamePersonMonths = wizardEstimate.BasePersonMonths;
        }
        proj.SignProductionPerformance(_gm);
        _gm.RegisterIndustryCrisisProject(proj);
        if (wizardTeam != null) StartAssignedDevelopment(proj, wizardTeam);
        ModAPI.FireHooks(ModAPI.GameHook.AfterProjectCreate);

        // ── 新风格红利：首次尝试新类型/主题 +5~8分临时加成 ──
        if (CompletedProjects.Count > 0)
        {
            var usedGenres = CompletedProjects.Select(p => p.Genre).ToHashSet();
            var usedThemes = CompletedProjects.Select(p => p.Theme).ToHashSet();
            if (!usedGenres.Contains(genre))
            {
                proj.GameplayScore += 5;
                proj.DevLog.Add(Loc.TrF("development.log.new_genre", genre.Name()));
            }
            if (!usedThemes.Contains(theme))
            {
                proj.GameplayScore += 3;
                proj.DevLog.Add(Loc.TrF("development.log.new_theme", theme.Name()));
            }
        }

        // ── 教程通知 ──
        _gm.GetNodeOrNull<TutorialManager>("TutorialManager")?.NotifyAction("project_created");

        return proj;
    }

    internal const float NeutralGenreThemeCompatibility = 0.5f;
    private static bool InIndustryCampaign => Services.GameManager?.HasIndustryCampaign == true;

    internal static bool UsesLegacyGenreThemeRules(GameProject project) => !InIndustryCampaign || !UsesFullProduction(project);

    // The older planning panel also uses this query before it has a project instance.
    public static float GetCompat(GameGenre g, GameTheme t) => InIndustryCampaign
        ? NeutralGenreThemeCompatibility
        : GetLegacyCompat(g, t);

    internal static float GetLegacyCompat(GameGenre g, GameTheme t)
    {
        float Original() => Compatibility.TryGetValue((g, t), out var v) ? v : 0.5f + ((int)g + (int)t) * 0.03f % 0.4f;
        return !GameplayInterceptors.Listening(GameplayInterceptors.Compatibility) ? Original() : (float)GameplayInterceptors.Number(
            GameplayInterceptors.Compatibility, new() { ["genre"] = g.ToString(), ["theme"] = t.ToString() }, () => Original(), 0, 1);
    }

    internal static float CompatibilityScoreBonus(float fit) => fit switch
    {
        >= 0.9f => 15f,
        <= 0.25f => -30f,
        <= 0.4f => -15f,
        _ => 0f
    };

    internal static float InitialGameplay(float fit) => InitialGameplay(fit, !InIndustryCampaign);

    private static float InitialGameplay(float fit, bool applyCompatibility)
    {
        float Original() => BalanceModDB.Get("project.init.gameplay_base", 25f)
            + (applyCompatibility ? fit * BalanceModDB.Get("project.init.gameplay_compat", 15f) : 0f);
        if (!GameplayInterceptors.Listening("dev.initial_gameplay")) return Original();
        return (float)GameplayInterceptors.Number("dev.initial_gameplay", new() { ["fit"] = fit },
            () => Original(), 0, 100);
    }

    private void CheckEngineCompatibility(GameProject proj)
    {
        // 根据游戏类型检查所需引擎功能
        proj.DevLog.Add(PlaytestText.Get("engine"));

        // 大多数游戏需要2D V1（已有）
        if (_techMgr.IsResearched("2d_v2"))
            proj.DevLog.Add(PlaytestText.Get("hd"));

        if (proj.Genre == GameGenre.RPG || proj.Genre == GameGenre.AVG)
        {
            if (!_techMgr.IsResearched("save_system"))
            {
                proj.GraphicsScore -= 20;
                proj.DevLog.Add(PlaytestText.Get("noSave"));
            }
        }
    }

    private void ApplyTechBonuses(GameProject proj)
    {
        float Effect(string tech, float full, float baseline = 0) =>
            (float)SoftwareTechnologyEffect.AtGrade(baseline, full, _gm.PlayerSoftwareTechnologyGrade(proj, tech));
        proj.GraphicsScore += Effect("2d_v2", 15);
        proj.GraphicsScore += Effect("2d_v3", 10);

        proj.GraphicsScore += Effect("2d_v4", 15);

        proj.GraphicsScore += Effect("2d_v5", 20);

        proj.GraphicsScore += Effect("3d_v1", 10);
        proj.GraphicsScore += Effect("3d_v2", 15);
        proj.GraphicsScore += Effect("3d_v3", 20);
        proj.GraphicsScore += Effect("3d_v4", 25);
        proj.AudioScore += Effect("audio_v2", 20);
        proj.AudioScore += Effect("dynamic_music", 15);
        proj.AudioScore += Effect("spatial_audio", 10);
        proj.AIScore += Effect("ai_v1", ProjectReleaseRules.Settings.AiFirstTierScore);
        proj.AIScore += Effect("ai_v2", 20);
        proj.AIScore += Effect("ml_ai", 30);
        proj.GameplayScore += Effect("gen_story", 15);
        proj.NetworkScore += Effect("net_v1", 15);
        proj.NetworkScore += Effect("net_v2", 20);
        proj.NetworkScore += Effect("net_v3", 25);
        proj.StabilityScore += Effect("memory_v1", 10);
        proj.StabilityScore += Effect("memory_v2", 15);
        ApplyWorkTechnology(proj);
    }

    private void ApplyWorkTechnology(GameProject proj, bool preview = false)
    {
        float Factor(string tech, float full) =>
            (float)SoftwareTechnologyEffect.AtGrade(1, full, preview ? _gm.ProductionForecastTechnologyGrade(tech) :
                _gm.PlayerSoftwareTechnologyGrade(proj, tech));
        proj.EstimatedMonths *= Factor("2d_v3", 0.75f);
        proj.EstimatedMonths *= Factor("2d_v4", 0.7f);
        proj.EstimatedMonths *= Factor("2d_v5", 0.5f);
        proj.EstimatedMonths *= Factor("multithread", 0.8f);
    }

    /// <summary>
    /// 开始开发
    /// </summary>
    public bool StartDevelopment(GameProject proj, Team team)
    {
        if (proj?.Phase != DevPhase.Planning || proj.IsReleased || !Projects.Contains(proj)) return false;
        if (!CanTakeProject(team)) return false;

        team.Task = TeamTask.DevelopGame;
        team.CurrentProject = proj;
        StartAssignedDevelopment(proj, team);
        return true;
    }

    private void StartAssignedDevelopment(GameProject proj, Team team)
    {
        if (UsesFullProduction(proj))
        {
            proj.Phase = DevPhase.ConceptPlanning;
            RequestStagePlan(proj, PlanTarget.Concept, team.Planner);
            _gm.GetNodeOrNull<TutorialManager>("TutorialManager")?.NotifyAction("concept_planning_started");
        }
        else BeginProduction(proj);
        _gm.SetAutomationCrewDemand(proj, team);
        foreach (var employee in team.Members) _gm.PinAutomationProjectAssignment(team, employee);
        Services.AchievementManager?.CheckProjects(this);
    }

    private void BeginProduction(GameProject proj)
    {
        proj.Phase = DevPhase.Developing;
        proj.DevLog.Add(PlaytestText.Get("started"));
        _gm.GetNodeOrNull<TutorialManager>("TutorialManager")?.NotifyAction("development_started");
    }

    internal bool CanTakeProject(Team team) => team != null && team.Members.Count > 0 &&
        team.Task == TeamTask.None && team.CurrentProject == null && Services.TeamManager.Teams.Contains(team) && !_gm.F07MiddlewareOccupies(team);

    internal static bool CanChangeCrew(GameProject project) => project is { IsReleased: false,
        Phase: DevPhase.ConceptPlanning or DevPhase.Developing or DevPhase.Marketing };

    internal bool HandOverProject(GameProject project, Team next)
    {
        if (!CanChangeCrew(project) || !Projects.Contains(project) || !CanTakeProject(next)) return false;
        foreach (var old in Services.TeamManager.Teams.Where(t => t.CurrentProject == project))
        {
            old.CurrentProject = null;
            if (old.Task == TeamTask.DevelopGame) old.Task = TeamTask.None;
        }
        foreach (int id in project.ModuleLeads.Owners.Distinct().Where(id => id > 0 && !next.Members.Any(m => m.Id == id)).ToArray())
            project.ModuleLeads.RemoveEmployee(id);
        next.CurrentProject = project;
        next.Task = TeamTask.DevelopGame;
        if (project.StagePlan is { Target: PlanTarget.Concept } plan)
        {
            if (plan.PlannerId > 0 && !next.Members.Any(member => member.Id == plan.PlannerId)) UnassignConceptPlanner(project, plan);
            if (plan.PlannerId == 0 && next.Planner != null) AssignStagePlanner(project, plan, next.Planner);
        }
        _gm.RestoreSprintPlanning(next);
        return true;
    }

    internal static bool WorkingThisMonth(Employee member) => member.TrainingLeaveMonths <= 0 && !member.OnVacation &&
        Services.GameManager?.IsConstructionPaidRest(member.Id) != true;

    internal static bool WorkingToday(Employee member) => WorkingThisMonth(member) && member.PersonalLeaveDays == 0;

    /// <summary>
    /// 每月开发推进
    /// </summary>
    public void ProcessMonthlyDev(Team team, float speedFactor = 1f)
    {
        if (team.Task != TeamTask.DevelopGame || _gm.IndustryProjectWorkBlocked || _gm.IndustryTeamOnAuditContract(team)) return;
        FinishLegacyProjectLoad();
        var proj = team.CurrentProject;
        if (proj != null && !proj.IsReleased && Projects.Contains(proj) && !_gm.B07EnsureGameEngine(proj, team)) return;
        if (proj != null && !proj.IsReleased && Projects.Contains(proj) && ResumePrototype(proj, team)) return;
        if (proj == null || proj.IsReleased || (proj.StagePlan is { } plan && plan.WorkDone < PlanningWork(proj)) || !Projects.Contains(proj)) return;
        if (proj.Phase == DevPhase.Marketing)
        {
            UpdateMarketingTurn(proj);
            OfferMarketingTurn(proj);
            return;
        }
        if (proj.Phase != DevPhase.Developing) return;
        if (IsSequelProject(proj) && proj.MarketingSprintStarted && proj.MarketingSprintSpent < proj.MarketingSprintMonths)
            UpdateMarketingTurn(proj, alongsideProduction: true);
        foreach (var member in team.Members) member.LastProgContrib = member.LastArtContrib = 0;
        if (!team.Members.Any(m => team.ProductionAttendance(m, _gm.WorkMonthDays) > 0)) return;
        float conceptProductionShare = _gm.GameProductionShare(proj.ConceptApprovedDay);
        if (conceptProductionShare <= 0f) return;

        proj.ApplyAllocation(_gm.GameMonth);
        proj.RecordDevelopmentTeam(team);
        // Payroll is paid by EmployeeManager. Attribute this team's work without charging it twice.
        proj.DevelopmentCost += (long)Math.Round(team.Members.Sum(member => Math.Max(0, _gm.IndustryPayrollCost(member))) * speedFactor);
        if (_gm.HasIndustryCampaign)
            _gm.F21AttributeGame(proj, team.Members.Sum(member => Math.Max(0, _gm.IndustryPayrollCost(member)) *
                team.ProductionAttendance(member, _gm.WorkMonthDays)) * team.MonthlyWorkShare(_gm.WorkMonthDays) * conceptProductionShare * speedFactor);

        // 计算开发效率
        float speed = ProductionCapacity(team, proj, speedFactor, conceptProductionShare, crashRecovery: true);
        if (GameplayInterceptors.Listening("game.production_speed"))
            speed = (float)GameplayInterceptors.Number("game.production_speed", ModBridge.MarketProject(proj), () => speed, 0, 10000);
        var work = CalculateModuleWork(team, proj, out float paceMultiplier, period: StudioPeriod.Settlement);
        speed = PrototypeProductionCapacity(proj, speed);
        float phaseEnd = ProductionProgressLimit(proj, proj.MonthsSpent + 1);
        float progress = GameProductionForecast.Progress(proj.DevProgress, phaseEnd, speed * paceMultiplier,
            proj.ProductionWorkMonths, proj.NextMonthSlowFromDebt);
        if (progress > 0 && _gm.HasIndustryCampaign)
        {
            _gm.FreezeIndustryBuildProfile(proj);
            progress = GameProductionForecast.Progress(proj.DevProgress, phaseEnd, speed * paceMultiplier,
                proj.ProductionWorkMonths, proj.NextMonthSlowFromDebt);
        }
        // Credit only the work that fits before the next stage. Module completion is
        // the source of quality, so splitting the same work over more monthly ticks
        // cannot lower the finished review.
        float completedFraction = progress / paceMultiplier;
        if (completedFraction > 0) CreativeProjectLeads.CreditCommunityWork(proj, team);
        proj.CreditDesignDirection(proj.DevProgress + progress);
        (float progress, float quality) AdvanceModule(float before, float quality, float rate, int axis, float cap = 1)
        {
            float after = Mathf.Clamp(before + completedFraction * rate, before, Math.Max(cap, before));
            // The cumulative quality curve is 30 * (x - 0.7 * x³ / 3). Its difference
            // credits only new completion, including when resuming an older project.
            return (after, quality + (ProductionModuleQuality(after) - ProductionModuleQuality(before)) * proj.LeadMultiplier(axis));
        }

        var core = AdvanceModule(proj.ModuleProgressCore, 0, work.Core, 0);
        proj.ModuleProgressCore = core.progress;
        proj.AdjustGameplay(core.quality);
        if (!proj.VendorMakingArt)
            (proj.ModuleProgressVisual, proj.GraphicsScore) = AdvanceModule(proj.ModuleProgressVisual, proj.GraphicsScore, work.Visual, 1);
        (proj.ModuleProgressAudio, proj.AudioScore) = AdvanceModule(proj.ModuleProgressAudio, proj.AudioScore, work.Audio, 2, proj.InHouseAudioLimit);
        (proj.ModuleProgressStory, proj.StoryScore) = AdvanceModule(proj.ModuleProgressStory, proj.StoryScore, work.Story, 3);
        (proj.ModuleProgressStability, proj.StabilityScore) = AdvanceModule(proj.ModuleProgressStability, proj.StabilityScore, work.Stability, 4);
        (proj.ModuleProgressOnline, proj.NetworkScore) = AdvanceModule(proj.ModuleProgressOnline, proj.NetworkScore, work.Online * _gm.ConstructionOnlineFactor, 5);

        float previousProgress = proj.DevProgress;
        proj.DevProgress += progress;
        if (previousProgress < PlaytestThreshold && NeedsPlaytestReview(proj))
            _gm.ShowToast(PlaytestText.Get("title"), PlaytestText.Get("open", proj.Name), Theme.AccentDark);

        // ── 性能仪表盘更新 ──
        proj.RefreshMonthlyPerformance();

        // BUG累积
        double bugRate = ProductionDefects(proj.Scale, team.Members.Count(m => team.ProductionAttendance(m, _gm.WorkMonthDays) > 0), previousProgress,
            proj.DevProgress, team.ProdSlider);
        bugRate *= 1 + (DebtMgr?.ComputeTotalDebt() ?? 0) * 0.01f;

        // 技术债务 BUG 倍率
        if (DebtMgr != null)
            bugRate *= DebtMgr.BugRateMultiplier;

        bugRate *= (float)_gm.IndustryProjectBugRate(proj);
        bugRate *= GameManager.TalentLeaderDefects(team.Members,
            e => e.Talent.HasDomain(TalentDomain.Game) && team.ProductionAttendance(e, _gm.WorkMonthDays) > 0);
        if (proj.Blueprint?.Engineering is { } axes) bugRate *= 1 + (float)(DesignBlueprint.Rules.ResidualBugs * axes.Coverage);
        var staffAttendance = team.Members.Select(member => (member.Talent.DefectMultiplier,
            Attendance: team.ProductionAttendance(member, _gm.WorkMonthDays))).ToArray();
        double totalAttendance = staffAttendance.Sum(member => member.Attendance);
        if (totalAttendance > 0)
            bugRate *= staffAttendance.Sum(member => member.DefectMultiplier * member.Attendance) / totalAttendance;
        proj.AccrueDefects(_gm.F11GameBenefits(proj).Defects(bugRate));

        // 灵感随机产出（受债务影响）
        if (IndustryReplay.For("development").NextDouble() < 0.15f)
        {
            float inspMult = DebtMgr?.InspirationMultiplier ?? 1f;
            _res.GainInspiration(3 * inspMult);
        }

        proj.MonthsSpent++;

        // ── 债务利滚利：每月自动产生利息 ──
        if (proj.TechDebt > 10 && proj.DebtInterestRate > 0)
        {
            float interestBug = proj.NextMonthBugFromDebt;
            proj.BugCount += (int)interestBug;
            // The bounded work overhead is already included in Progress; never compound signed work.
        }

        // ── 月度微决策：开发中每月有概率触发轻量二选一（不打断时间流）──
        if (!_gm.IsManaged(proj) && !IsLightweightFollowup(proj) && !_gm.Paused && IndustryReplay.For("development").NextDouble() < 0.20f)
            TriggerMonthlyStandup(proj, team);

        // 两个进度窗口共用本项目的一次方向提示。
        if (!_gm.IsManaged(proj) && proj.CanAskDirection && !proj.HasTriggeredMidDevDecision && proj.MonthsSpent >= 1 && proj.DevProgress >= 0.25f)
            TriggerMidDevDecision(proj, "early");
        else if (!_gm.IsManaged(proj) && proj.CanAskDirection && proj.MonthsSpent >= 2 && proj.DevProgress >= 0.6f && !proj.HasTriggeredMidDevDecision2)
            TriggerMidDevDecision(proj, "late");

        // ── 开发分数累积：每个员工独立贡献程序分/美术分 ──
        float scaleMul = 0.8f + proj.Scale * 1.2f;
        float bonusMul = 1f + proj.EffectiveGameplayScore * 0.003f + proj.GraphicsScore * 0.003f;
        float teamLvSum = team.Members.Sum(m => m.GetHighestLevel() * team.ProductionAttendance(m, _gm.WorkMonthDays));
        float teamMul = 0.7f + teamLvSum * 0.03f;
        float programming = ProgrammingMultiplier, art = ArtMultiplier;
        foreach (var m in team.Members)
        {
            float attendance = team.ProductionAttendance(m, _gm.WorkMonthDays);
            if (attendance <= 0) continue;
            float traitEff = m.GetTraitEfficiencyMod() * attendance * team.MonthlyWorkShare(_gm.WorkMonthDays) * speedFactor;
            traitEff *= (float)_gm.ClimateWorkShare(m);
            float p = m.GetEfficiency(SkillType.Program) * scaleMul * bonusMul * teamMul * 0.8f * traitEff * programming;
            float a = m.GetEfficiency(SkillType.Art) * scaleMul * bonusMul * teamMul * 0.8f * traitEff * (art + _gm.StudioBenefit(team, m, BonusRoom.ArtStudio, StudioPeriod.Settlement));
            m.LastProgContrib = p;
            m.LastArtContrib = a;
            proj.BaseProgramScore += p;
            proj.BaseArtScore += a;
        }
        proj.BaseQualityScore = (proj.BaseProgramScore + proj.BaseArtScore) / 2f;

        // 每月有概率产生一条风味日志
        if (IndustryReplay.For("development").NextDouble() < 0.3f)
        {
            var storyEvt = _gm.GetNodeOrNull<StoryEvents>("StoryEvents");
            if (storyEvt != null)
                proj.DevLog.Add(storyEvt.GenerateFlavorLog(proj));
        }

        // ── 开发里程碑叙事 ──
        var se = _gm.GetNodeOrNull<StoryEvents>("StoryEvents");
        se?.ObserveProjectCrunch(proj);
        se?.CheckDevMilestones(proj, team);
        CheckProductionMilestone(proj, team);
    }

    private float ProductionCapacity(Team team, GameProject proj, float speedFactor, float conceptProductionShare, bool crashRecovery,
        Func<Employee, float> attendance = null, float? workShare = null, StudioPeriod period = StudioPeriod.Settlement)
    {
        float speed = CalculateTeamSpeed(team, attendance, period) * speedFactor * (workShare ?? team.MonthlyWorkShare(_gm.WorkMonthDays)) *
            conceptProductionShare * (_gm?.LegacyTalents.ProductionMultiplier ?? 1f) *
            (_gm?.SuccessionResearchSpeed ?? 1f) * BlackSwanManager.ProductionSpeed(proj);
        if (_gm.HasIndustryCampaign) speed *= _gm.IndustryTeamDeliveryFactor(team) * (float)_gm.IndustryServiceLifeResearchShare;

        speed *= _gm.CompanyCampusDevelopmentFactor(team);
        speed *= (float)_gm.F11GameBenefits(proj).Work;
        if (proj.WizardPlan is { } toolPlan)
            speed *= (float)_gm.SignedBuildWork(toolPlan, proj.ExistingDesktopId);

        // 技术债务减速
        if (DebtMgr != null)
        {
            speed *= (1 + DebtMgr.DevSpeedPenalty);
            if (crashRecovery && DebtMgr.CrashRecoveryMonths > 0) speed = 0; // 崩溃恢复期无法开发
        }
        if (!string.IsNullOrEmpty(proj.ExistingDesktopId)) speed *= _gm.F19CrunchSpeed(proj);

        return speed;
    }

    private static float PrototypeProductionCapacity(GameProject project, float speed) =>
        project.Blueprint?.Prototype is { RouteDifficulty: > 0 } route ? speed / (float)route.RouteDifficulty : speed;

    internal const float MarketingProgressGate = .9f;

    private static float ProductionStageLimit(bool marketingGate, float elapsedMonths, float minimumMonths)
    {
        float limit = marketingGate ? MarketingProgressGate : 1f;
        return minimumMonths > 0 ? Math.Min(limit, Math.Max(0, elapsedMonths) / minimumMonths) : limit;
    }

    internal static float ProductionProgressLimit(GameProject project, float elapsedMonths)
    {
        float limit = ProductionStageLimit(UsesFullProduction(project) && !project.MarketingSprintStarted,
            elapsedMonths, project.F06MinimumFollowupMonths);
        if (project.Blueprint?.Prototype is { } s)
        {
            if (s.Phase != PrototypePhase.Production) return project.DevProgress;
            if (s.RebootAt > 0 && !s.Rebooted) limit = Math.Min(limit, (float)s.RebootAt);
        }
        return limit;
    }

    internal static float PreviewProductionProgress(GameProject project, float gain)
    {
        float limit = ProductionProgressLimit(project, project.MonthsSpent);
        return Mathf.Min(Mathf.Max(limit, project.DevProgress), project.DevProgress + gain);
    }

    internal void CreditProductionProgress(GameProject project, float gain)
    {
        if (!_gm.B07EnsureGameEngine(project, ProductionTeam(project))) return;
        float progress = PreviewProductionProgress(project, gain);
        project.CreditDesignDirection(progress);
        project.DevProgress = progress;
        CheckProductionMilestone(project, ProductionTeam(project));
    }

    internal void CheckProductionMilestone(GameProject proj, Team team)
    {
        if (CheckPrototypeReboot(proj, team) || proj.Blueprint?.Prototype is { Phase: not PrototypePhase.Production }) return;
        bool fullProduction = UsesFullProduction(proj);
        if (proj.DevProgress >= MarketingProgressGate && !proj.MarketingSprintStarted && fullProduction)
        {
            RequestStagePlan(proj, PlanTarget.Marketing);
            return;
        }

        if (proj.DevProgress >= 1.0f)
        {
            proj.DevProgress = 1.0f;

            if (fullProduction)
            {
                RequestStagePlan(proj, PlanTarget.Polish);
                return;
            }

            // A linked add-on delivers directly. Market editions use the ordinary publisher.
            if (proj.BaseProject != null)
            {
                if (IsMarketEdition(proj))
                {
                    // The ordinary publisher accepts a completed build. A cancelled release
                    // remains available on the workbench for a retry.
                    proj.Phase = DevPhase.Polishing;
                    if (team != null)
                    {
                        team.Task = TeamTask.None;
                        team.CurrentProject = null;
                    }
                    ReleaseGameProject(proj, team);
                    return;
                }
                if (proj.WizardPlan?.TargetLanguages is { Count: > 0 } || _gm.FixF02NeedsPatchCertification(proj))
                {
                    proj.Phase = DevPhase.Polishing;
                    if (team?.CurrentProject == proj) { team.CurrentProject = null; team.Task = TeamTask.None; }
                    TryLaunchProject(proj);
                }
                else DeliverAddon(proj, team);
                return;
            }

            CompleteStagePlan(proj, PlanTarget.Polish);
        }
    }

    /// <summary>开发中途决策 — 让玩家感觉在参与而非旁观</summary>
    private void TriggerMidDevDecision(GameProject proj, string phase)
    {
        string pctText = phase == "early" ? Loc.Tr("dev.mid_early") : Loc.Tr("dev.mid_late");
        object remaining = ForecastRemainingMonths(proj) is float months
            ? Math.Max(1, GameProductionForecast.WholeMonths(months)) : Loc.Tr("newgame.ui.pending");
        string status = Loc.TrF("dev.mid_status", proj.Name, pctText, proj.MonthsSpent, remaining, proj.BugCount);

        bool isRPG = proj.Genre is GameGenre.RPG or GameGenre.AVG or GameGenre.VIS or GameGenre.MUS;
        bool isAction = proj.Genre is GameGenre.ACT or GameGenre.FPS or GameGenre.FTG or GameGenre.RAC or GameGenre.SPO;
        bool isOnline = proj.Genre is GameGenre.MOBA or GameGenre.MMO;

        if (phase == "early")
        {
            proj.HasTriggeredMidDevDecision = true;
            var allChoices = new List<(string title, string A, string B, Action onA, Action onB, bool relevant)>()
            {
                (Loc.Tr("devmid.art_title"), Loc.Tr("devmid.art_a"), Loc.Tr("devmid.art_b"),
                    () => { proj.GraphicsScore += 5; proj.StoryScore -= 2; },
                    () => { proj.StoryScore += 3; proj.GraphicsScore -= 1; },
                    isRPG || isAction),
                (Loc.Tr("devmid.mech_title"), Loc.Tr("devmid.mech_a"), Loc.Tr("devmid.mech_b"),
                    () => { proj.AdjustGameplay(8); proj.EstimatedMonths += 1; },
                    () => { proj.AdjustGameplay(2); },
                    true),
                (Loc.Tr("devmid.music_title"), Loc.Tr("devmid.music_a"), Loc.Tr("devmid.music_b"),
                    () => { proj.AudioScore += 6; proj.EstimatedMonths += 0.5f; },
                    () => { proj.AudioScore += 1; },
                    isRPG),
            };
            var relevant = allChoices.Where(c => c.relevant).ToList();
            if (relevant.Count == 0) relevant = allChoices; // fallback
            var c = relevant[IndustryReplay.For("development").Next(relevant.Count)];
            ShowDevelopmentChoice(proj, true, c.title, Loc.TrF("devmid.pick_early", status, c.title), c.A, c.B, c.onA, c.onB, new Color(0.4f, 0.6f, 0.9f), keepPlan: true);
        }
        else
        {
            var allChoices = new List<(string title, string A, string B, Action onA, Action onB, bool relevant)>()
            {
                (Loc.Tr("devmid.story_title"), Loc.Tr("devmid.story_a"), Loc.Tr("devmid.story_b"),
                    () => { proj.StoryScore += 8; proj.EstimatedMonths += 1.5f; },
                    () => { proj.StabilityScore += 3; },
                    isRPG),
                (Loc.Tr("devmid.perf_title"), Loc.Tr("devmid.perf_a"), Loc.Tr("devmid.perf_b"),
                    () => { proj.StabilityScore += 8; proj.FixBugs(3); proj.EstimatedMonths += 0.5f; },
                    () => { proj.AdjustGameplay(2); },
                    isAction || isOnline),
                (Loc.Tr("devmid.online_title"), Loc.Tr("devmid.online_a"), Loc.Tr("devmid.online_b"),
                    () => { proj.NetworkScore += 12; proj.EstimatedMonths += 2; proj.BugCount += 5; },
                    () => { proj.AdjustGameplay(4); },
                    proj.MonthsSpent >= 2 && proj.OnlineServices && _gm.EraOnline &&
                    (_gm.WorldTechnology.CanUse(GameManager.PlayerTechCompany, "net_v1") || _gm.WorldTechnology.CanUse(GameManager.PlayerTechCompany, "net_v2"))),
            };
            var relevant = allChoices.Where(c => c.relevant).ToList();
            if (relevant.Count == 0) return;
            proj.HasTriggeredMidDevDecision2 = true;
            var c = relevant[IndustryReplay.For("development").Next(relevant.Count)];
            ShowDevelopmentChoice(proj, true, c.title, Loc.TrF("devmid.pick_late", status, c.title), c.A, c.B, c.onA, c.onB, new Color(0.3f, 0.7f, 0.4f), keepPlan: true);
        }
    }

    private readonly record struct ModuleWork(float Core, float Visual, float Audio, float Story, float Stability, float Online)
    {
        public float Total => Core + Visual + Audio + Story + Stability + Online;
    }

    private float ProgrammingMultiplier => 1f + _rooms.FurniturePoints(OfficeEffect.Programming) * 0.01f;
    private float ArtMultiplier => 1f + _rooms.FurniturePoints(OfficeEffect.Art) * 0.01f;

    private ModuleWork CalculateModuleWork(Team team, GameProject proj, out float paceMultiplier, Func<Employee, float> attendance = null, StudioPeriod period = StudioPeriod.Today)
    {
        attendance ??= member => team.ProductionAttendance(member, _gm.WorkMonthDays);
        // ── 六大模块独立推进（受玩家分配滑块偏置）──
        float Skill(SkillType skill) => team.Members.Sum(m => m.GetEfficiency(skill) * m.GetTraitEfficiencyMod() *
            attendance(m));
        float program = Skill(SkillType.Program), art = Skill(SkillType.Art), network = Skill(SkillType.Network);
        float coreEff = program * 0.4f + Skill(SkillType.AI) * 0.6f;
        float visualEff = art * 0.7f + program * 0.3f;
        float audioEff = Skill(SkillType.Audio);
        float storyEff = program * 0.5f + art * 0.5f;
        float stabEff = program * 0.6f + network * 0.4f;
        float onlineEff = network;

        float totalModEff = coreEff + visualEff + audioEff + storyEff + stabEff + onlineEff;
        if (totalModEff < 1) totalModEff = 1;

        // 玩家滑块偏置：基础分布 × 滑块加成（滑块高的模块快1~3倍，低的慢0.3~0.8倍）
        float visualBias = 0.3f + proj.BudgetGraphics * 2.7f;   // 0.3 ~ 3.0
        float audioBias = 0.3f + proj.BudgetAudio * 2.7f;
        float coreBias = 0.3f + proj.BudgetGameplay * 2.7f;
        float otherBias = Mathf.Max(0.2f, 1.0f - (visualBias + audioBias + coreBias - 3.0f) * 0.5f);

        var baseline = new ModuleWork(
            coreEff / totalModEff * 3 * coreBias + 0.3f,
            visualEff / totalModEff * 3 * visualBias + 0.3f,
            audioEff / totalModEff * 3 * audioBias + 0.3f,
            storyEff / totalModEff * 3 * otherBias + 0.3f,
            stabEff / totalModEff * 3 * otherBias + 0.4f,
            onlineEff / totalModEff * 3 * otherBias + 0.2f);
        float programming = ProgrammingMultiplier;
        float design = 1f + _rooms.FurniturePoints(OfficeEffect.Design) * 0.01f;
        float ContributionBonus(BonusRoom type, SkillType skill, float total) => total <= 0 ? 0 :
            team.Members.Sum(m => m.GetEfficiency(skill) * m.GetTraitEfficiencyMod() * attendance(m) *
                _gm.StudioBenefit(team, m, type, period)) / total;
        float visual = ArtMultiplier + ContributionBonus(BonusRoom.ArtStudio, SkillType.Art, art);
        float audio = 1f + ContributionBonus(BonusRoom.AudioLab, SkillType.Audio, audioEff) + _rooms.FurniturePoints(OfficeEffect.Audio) * 0.01f;
        float prototyping = CreativeProjectLeads.Owner(proj, team, 0, EmployeeTrait.Genius) != null ? 1.2f : 1f;
        var work = new ModuleWork(baseline.Core * design * prototyping * proj.LeadMultiplier(0), baseline.Visual * visual * proj.LeadMultiplier(1), baseline.Audio * audio * proj.LeadMultiplier(2),
            baseline.Story * design * proj.LeadMultiplier(3), baseline.Stability * programming * proj.LeadMultiplier(4), baseline.Online * programming * proj.LeadMultiplier(5));
        // The clock follows the change in total work. Each module gets only its own multiplier.
        paceMultiplier = work.Total / baseline.Total;
        return work;
    }

    public float CalculateDevSpeed(Team team, GameProject proj)
    {
        if (!GameplayInterceptors.Listening("dev.speed")) return BaseCalculateDevSpeed(team, proj);
        return (float)GameplayInterceptors.Number("dev.speed", new() { ["team"] = team?.Name ?? "", ["proj"] = proj?.Name ?? "" },
            () => BaseCalculateDevSpeed(team, proj), 0, 10000);
    }

    private float BaseCalculateDevSpeed(Team team, GameProject proj)
    {
        float pace = 1f;
        if (proj != null) CalculateModuleWork(team, proj, out pace);
        return CalculateTeamSpeed(team) * pace;
    }

    internal float CalculateDayDevSpeed(Team team, GameProject project)
    {
        if (team.OnTeamVacation) return 0;
        float Attendance(Employee member) => !_gm.IsActiveTalentSupervisor(member) && WorkingToday(member) && member.SickDays <= 0 ? 1 : 0;
        CalculateModuleWork(team, project, out float pace, Attendance);
        return CalculateTeamSpeed(team, Attendance) * pace;
    }

    private float CalculateTeamSpeed(Team team) => CalculateTeamSpeed(team, null);

    private float CalculateTeamSpeed(Team team, Func<Employee, float> attendance, StudioPeriod period = StudioPeriod.Today)
    {
        attendance ??= member => team.ProductionAttendance(member, _gm.WorkMonthDays);
        float totalEff = 0;
        int position = 0;
        foreach (var m in team.Members.Where(e => !_gm.IsActiveTalentSupervisor(e)).OrderBy(e => e.Id))
        {
            float traitEff = m.GetTraitEfficiencyMod() * attendance(m) * (float)TalentHrRules.MarginalOutput(++position);
            totalEff += m.GetEfficiency(SkillType.Program) * traitEff;
            totalEff += m.GetEfficiency(SkillType.Art) * traitEff;
            totalEff += m.GetEfficiency(SkillType.Audio) * traitEff;
        }

        float chem = team.GetChemistryBonus(m => attendance(m) > 0);
        float attended = team.Members.Sum(attendance);
        if (attended > 0)
            chem += team.Members.Sum(m => attendance(m) * _gm.StudioBenefit(team, m, BonusRoom.MeetingRoom, period)) / attended;
        totalEff *= (1 + chem);

        if (team.Captain is { CanMentor: true } captain)
            totalEff *= 1 + .1f * attendance(captain);

        // 产能滑块：重构减慢新内容
        totalEff *= 0.5f + team.ProdSlider * 0.5f;

        // 标准化：良好团队≈1.0，精英≈1.5+，确保 EstimatedMonths 与真实耗时一致
        return totalEff / 5f * _gm.SuccessionStaffEfficiency * _gm.TalentTeamEfficiency(team);
    }

    /// <summary>
    /// 打磨阶段（三种策略 + 边际递减）
    /// </summary>
    public void ProcessMonthlyPolish(Team team = null) =>
        ProcessMonthlyPolish(team?.CurrentProject ?? Projects.FirstOrDefault(p => p.Phase == DevPhase.Polishing), team);

    internal void ProcessMonthlyPolish(GameProject proj, Team team)
    {
        if (proj == null || proj.Phase != DevPhase.Polishing || _gm.IndustryProjectWorkBlocked || _gm.IndustryTeamOnAuditContract(team)) return;
        if (proj.DelayCount > 0 && team == null) return;
        if (team != null)
        {
            foreach (var member in team.Members) member.LastProgContrib = member.LastArtContrib = 0;
            if (!team.Members.Any(m => team.ProductionAttendance(m, _gm.WorkMonthDays) > 0)) return;
        }
        float delivery = _gm.IndustryPolishShare(team);
        if (delivery <= 0 || !_gm.B07EnsureGameEngine(proj, team)) return;

        proj.PolishMonths++;

        // 边际递减：前3月最优，4~9月减半，10~12月缓慢，13月+几乎无效
        float decay = proj.PolishMonths switch
        {
            <= 3 => 1.0f,
            <= 9 => 0.5f,
            <= 12 => 0.2f,
            _ => 0.05f
        };

        float baseEffect = (team != null ? CalculateDevSpeed(team, proj) * team.MonthlyWorkShare(_gm.WorkMonthDays) : 1f) * delivery * 0.3f * decay;
        baseEffect *= _gm.CompanyCampusDevelopmentFactor(team);
        float bugFix = _gm.CompanyBugFixFactor(team, proj);
        if (TryWorkOnQAFixes(proj, team, baseEffect * bugFix)) return;

        switch (proj.PolishStrat)
        {
            case PolishStrategy.Standard:
                proj.FixBugs((int)(baseEffect * bugFix * 10 * _gm.F11GameBenefits(proj).Recovery));
                proj.AdjustGameplay(baseEffect * 2);
                break;

            case PolishStrategy.Deep:
                if (_res.Inspiration >= 10)
                {
                    _res.Inspiration -= 10;
                    proj.FixBugs((int)(baseEffect * bugFix * 15 * _gm.F11GameBenefits(proj).Recovery));
                    proj.AdjustGameplay(baseEffect * 5);
                    proj.DevLog.Add(Loc.TrF("development.log.deep_polish", baseEffect * 5));
                }
                else
                {
                    proj.DevLog.Add(Loc.Tr("development.log.standard_polish"));
                    proj.PolishStrat = PolishStrategy.Standard;
                    goto case PolishStrategy.Standard;
                }
                break;

            case PolishStrategy.Extreme:
                if (team != null)
                {
                    float fatigue = 15 * decay;
                    foreach (var m in team.Members.Distinct())
                        m.Fatigue = Mathf.Min(100, m.Fatigue + fatigue * team.ProductionAttendance(m, _gm.WorkMonthDays) *
                            (float)_gm.IndustryDeliveryShare(m));
                    proj.DevLog.Add(Loc.TrF("development.log.extreme_polish", fatigue));
                }
                proj.FixBugs((int)(baseEffect * bugFix * 20 * _gm.F11GameBenefits(proj).Recovery));
                proj.AdjustGameplay(baseEffect * 8);
                proj.StabilityScore = Mathf.Min(100, proj.StabilityScore + baseEffect);
                break;
        }

        proj.DevLog.Add(PlaytestText.Get("polish", proj.PolishMonths, proj.BugCount, proj.EffectiveGameplayScore));
        _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.CheckDevMilestones(proj, team);

        // 打磨期间分数极缓增长，每个员工独立贡献
        if (team != null)
        {
            float polishMul = 0.15f * decay;
            float programming = ProgrammingMultiplier, art = ArtMultiplier;
            foreach (var m in team.Members)
            {
                float traitEff = m.GetTraitEfficiencyMod();
                float employeeWork = polishMul * team.MonthlyWorkShare(_gm.WorkMonthDays) *
                    team.ProductionAttendance(m, _gm.WorkMonthDays) * (float)_gm.IndustryDeliveryShare(m);
                float p = m.GetEfficiency(SkillType.Program) * 0.8f * employeeWork * traitEff * programming;
                float a = m.GetEfficiency(SkillType.Art) * 0.8f * employeeWork * traitEff * (art + _gm.StudioBenefit(team, m, BonusRoom.ArtStudio, StudioPeriod.Settlement));
                m.LastProgContrib = p;
                m.LastArtContrib = a;
                proj.BaseProgramScore += p;
                proj.BaseArtScore += a;
            }
            proj.BaseQualityScore = (proj.BaseProgramScore + proj.BaseArtScore) / 2f;
        }
    }

    private int _lastStandupMonth = -999;

    private void TriggerMonthlyStandup(GameProject proj, Team team)
    {
        if (_gm.GameMonth - _lastStandupMonth < 3) return;
        if (proj.MonthsSpent < 1) return;

        var rng = IndustryReplay.For("development");
        var pool = new List<(string title, string a, string b, Action onA, Action onB, bool direction, Func<bool> availableA)>();

        const int ideaCost = 3;
        bool CanAffordIdea() => _res.Inspiration >= ideaCost;
        if (CanAffordIdea())
            pool.Add((Loc.Tr("devpol.idea"), Loc.Tr("devpol.idea_a"), Loc.Tr("devpol.idea_b"),
                () =>
                {
                    if (!_res.SpendInspiration(ideaCost)) return;
                    proj.AdjustGameplay(5);
                    proj.DevLog.Add(Loc.Tr("development.log.inspire"));
                },
                () => { }, false, CanAffordIdea));

        if (proj.BugCount > 5)
            pool.Add((Loc.Tr("devpol.bugfix"), Loc.Tr("devpol.bugfix_a"), Loc.Tr("devpol.bugfix_b"),
                () => { proj.FixBugs(8); proj.DevLog.Add(Loc.Tr("development.log.fix_bugs")); },
                () => { }, false, null));

        // Answers can arrive after the original crew returns from leave or changes teams.
        var crew = team.Members.Where(WorkingThisMonth).Distinct().ToArray();
        IEnumerable<Employee> PresentCrew() => crew.Where(m => WorkingToday(m) && team.Members.Contains(m));
        if (crew.Any(m => m.Fatigue > 50))
            pool.Add((Loc.Tr("devpol.fatigue"), Loc.Tr("devpol.fatigue_a"), Loc.Tr("devpol.fatigue_b"),
                () =>
                {
                    proj.DevProgress = Mathf.Max(0f, proj.DevProgress - .03f);
                    proj.DevLog.Add(Loc.Tr("development.log.rest"));
                    foreach (var member in PresentCrew()) member.Fatigue = Mathf.Max(0, member.Fatigue - 8);
                },
                () => { foreach (var m in PresentCrew()) m.Fatigue = Mathf.Min(100, m.Fatigue + 5); proj.DevLog.Add(Loc.Tr("development.log.push_on")); }, false, null));

        if (proj.CanAskDirection)
        {
            pool.Add((Loc.Tr("devpol.design"), Loc.Tr("devpol.design_a"), Loc.Tr("devpol.design_b"),
                () => { proj.AdjustGameplay(4); proj.EstimatedMonths += 0.3f; proj.DevLog.Add(Loc.Tr("development.log.deep_gameplay")); },
                () => { proj.DevLog.Add(Loc.Tr("development.log.design_review")); CreditProductionProgress(proj, 0.05f); }, true, null));

            pool.Add((Loc.Tr("devpol.visual"), Loc.Tr("devpol.visual_a"), Loc.Tr("devpol.visual_b"),
                () => { proj.GraphicsScore += 3; proj.BugCount += 2; proj.DevLog.Add(Loc.Tr("development.log.visual_sprint")); },
                () => { }, true, null));
        }

        if (pool.Count == 0) return;
        _lastStandupMonth = _gm.GameMonth;

        var pick = pool[rng.Next(pool.Count)];
        ShowDevelopmentChoice(proj, pick.direction, pick.title, Loc.TrF("devpol.context", proj.Name, proj.MonthsSpent), pick.a, pick.b, pick.onA, pick.onB, new Color(0.3f, 0.6f, 0.9f), pick.availableA);
    }

    private void ShowDevelopmentChoice(GameProject proj, bool direction, string title, string message,
        string a, string b, Action onA, Action onB, Color color, Func<bool> availableA = null, bool keepPlan = false)
    {
        if (direction && !proj.TryClaimDirection()) return;
        bool answered = false;
        bool Pending() => !answered && !proj.IsReleased && proj.Phase == DevPhase.Developing && Projects.Contains(proj) &&
            Services.TeamManager.Teams.Any(team => team.Task == TeamTask.DevelopGame && team.CurrentProject == proj);
        GameManager.StudioEventOption Option(string label, Action apply, Func<bool> available = null) => new(label, () =>
        {
            if (!Pending() || available?.Invoke() == false) return false;
            answered = true;
            apply();
            return true;
        }, available);
        _gm.QueueStudioEvent(null, Pending, title, message, color, Option(a, onA, availableA), Option(b, onB),
            keepPlan ? Option(Loc.Tr("devpol.bugfix_b"), () => { }) : new(null, null));
    }

    /// <summary>
    /// 发售（完整公式）
    /// </summary>
    // ══════════════════ 跳票延期 ══════════════════
    /// <summary>玩家决定延期，返回是否成功</summary>
    internal bool CanDelayRelease(GameProject proj) => proj?.Playtest != null && CanReleaseNow(proj);

    public bool DelayRelease(GameProject proj, int months, int reasonIndex)
    {
        var preview = PreviewReleaseDelay(proj, months, reasonIndex);
        if (preview.BlockedReason != null) return false;

        proj.Playtest = proj.Playtest with { ReleaseFromMonth = preview.ReleaseMonth };
        proj.F06PromisedScore = preview.PromisedScore;
        proj.DelayCount++;
        proj.Phase = DevPhase.Polishing; // 退回打磨阶段
        proj.EstimatedMonths += months;

        // 信任度惩罚
        PlayerTrust = Mathf.Max(0, PlayerTrust - preview.TrustLoss);
        ConsecutiveDelays++;
        TrustHistory.Add(PlayerTrust);
        ObservePreorderTrust();
        proj.MarketingHype = preview.MarketingHype;
        proj.ExpectedScore = preview.MarketExpectation;

        _gm.ShowToast(Loc.Tr("toast.delayed"), Loc.TrF("toast.delayed_msg", proj.Name, months, Loc.Tr(DelayReasons[reasonIndex])), new Color(0.9f, 0.6f, 0.1f));
        proj.DevLog.Add(Loc.TrF("development.log.delay", months, Loc.Tr(DelayReasons[reasonIndex]), PlayerTrust));

        Services.AchievementManager?.TrackDelay(proj.DelayCount);
        // 触发延期新闻
        if (_gm.GetNodeOrNull<StoryEvents>("StoryEvents") is { } story)
        {
            story.TriggerDelayEvent(proj, months, reasonIndex);
            _gm.RecordDmTrustReleaseAnnouncement(proj, preview.ReleaseMonth);
        }
        return true;
    }

    internal static float ReleaseExpectation(GameProject proj)
    {
        if (proj.DelayCount > 0 || proj.ExpectedScore > 0) return proj.ExpectedScore;
        return DefaultReleaseExpectation(proj);
    }

    internal static string SequelSatisfaction(GameProject proj)
    {
        float expectation = ReleaseExpectation(proj);
        return (proj.FinalScore - expectation) switch
        {
            > 10 => Loc.TrF("dev.seq_result_10", expectation, proj.FinalScore),
            >= 0 => Loc.TrF("dev.seq_result_5", expectation),
            >= -5 => Loc.TrF("dev.seq_result_0", expectation),
            >= -10 => Loc.TrF("dev.seq_result_m5", expectation),
            _ => Loc.TrF("dev.seq_result_m10", expectation)
        };
    }

    /// <summary>更新信任度（发售时调用）</summary>
    public void UpdateTrustAfterRelease(GameProject proj, float finalScore)
    {
        _gm.RecordDmTrustReleased(proj);
        float promisedQuality = ReleasePromise(proj);
        float delta = finalScore - promisedQuality;

        if (delta >= 10)
        {
            PlayerTrust = Mathf.Min(100, PlayerTrust + 10f);
            ConsecutiveDelays = 0;
        }
        else if (delta >= 0)
        {
            PlayerTrust = Mathf.Min(100, PlayerTrust + 3f);
            ConsecutiveDelays = Mathf.Max(0, ConsecutiveDelays - 1);
        }
        else if (delta >= -10)
        {
            PlayerTrust = Mathf.Max(0, PlayerTrust + _gm.ProtectedStoryTrustChange(delta * 0.5f));
        }
        else
        {
            PlayerTrust = Mathf.Max(0, PlayerTrust + _gm.ProtectedStoryTrustChange(delta * 0.8f));
            BrokenPromises++;
            _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.TriggerReviewBomb(proj);
        }
        TrustHistory.Add(PlayerTrust);

    }

    public void ReleaseGame(Team team)
    {
        FinishLegacyProjectLoad();
        ReleaseGameProject(team?.CurrentProject, team);
    }

    public void ReleaseGameDirect(GameProject proj) => ReleaseGameProject(proj, null);

    private void ReleaseGameProject(GameProject proj, Team team)
    {
        if (proj == null || proj.IsReleased) return;
        if (NeedsPlaytestReview(proj) && IsReleaseCandidate(proj) && Projects.Contains(proj))
        {
            var popup = new GameDevPopup(_gm);
            _gm.SetDevPopup(popup);
            popup.ShowProjectStatus(proj);
            return;
        }
        string reason = TryLaunchProject(proj, team);
        if (reason != null) _gm.ShowToast(Loc.Tr("proj.btn_release"), PlaytestText.Get(reason), Theme.AccentDark);
    }

    // The workbench and programmatic releases use the same checks and settle a project only once.
    internal string TryLaunchProject(GameProject proj, Team team = null, Action onReviewClosed = null)
    {
        var reason = ReleaseBlockReason(proj);
        if (reason != null) return reason;
        if (!_releasing.Add(proj)) return "release.busy";
        try
        {
            team ??= Services.TeamManager.Teams.Find(t => t.CurrentProject == proj);
            if (!_gm.B07EnsureGameEngine(proj, team))
                return _gm.B07PreviewGameEngineRenewal(proj).BlockKey ?? "fix.f07.insufficient_funds";
            if (proj.PostRelease == PostReleaseType.ConsoleHardware)
            {
                proj.Phase = DevPhase.Released;
                proj.DesktopLaunchDay = _gm.BusinessDay;
                proj.MarkReleased();
                proj.DevLog.Add(PlaytestText.Get("release.hardware_done"));
                if (team?.CurrentProject == proj) { team.CurrentProject = null; team.Task = TeamTask.None; }
                _gm.MarkHUDDirty();
            }
            else if (!IsMarketEdition(proj))
            {
                if (_gm.FixF02NeedsPatchCertification(proj) && _gm.FixF02PrepareGame(proj) is { } patchBlock) return patchBlock;
                DeliverAddon(proj, team);
            }
            else
            {
                _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.ProcessPreLaunchStory(proj, this);
                if (SettleRelease(proj, team, onReviewClosed) is { } launchBlock) return launchBlock;
            }
            return null;
        }
        finally { _releasing.Remove(proj); }
    }

    internal static float ProductionModuleQuality(float x) => 30f * (x - 0.7f * x * x * x / 3f);

    private readonly HashSet<GameProject> _releasing = new();

    internal static float PreviewReviewScore(GameProject proj) => proj.IsReleased ? proj.FinalScore :
        Mathf.Clamp(ReviewScoreAfterBugs(proj, WeightedReviewScore(proj)) * EngineFitMultiplier(proj.MissingFeatures) + (proj.Blueprint?.ReviewAdjustment ?? 0) + proj.ReviewCardBonus, 0, 100);

    private static float ReviewScoreAfterBugs(GameProject proj, float weightedScore) =>
        weightedScore - proj.BugCount * 0.3f + (UsesLegacyGenreThemeRules(proj)
            ? CompatibilityScoreBonus(proj.GenreThemeCompatibility) : 0f);

    private static float WeightedReviewScore(GameProject proj)
    {
        float wGfx = BalanceModDB.Get("score.weight.graphics", 0.2f);
        float wGp = BalanceModDB.Get("score.weight.gameplay", 0.3f);
        float wAud = BalanceModDB.Get("score.weight.audio", 0.1f);
        float wSto = BalanceModDB.Get("score.weight.story", 0.15f);
        float wNet = BalanceModDB.Get("score.weight.network", 0.1f);
        float wStab = BalanceModDB.Get("score.weight.stability", 0.15f);

        // 设计方向调整评分权重
        var dp = proj.F06DeliveredDesign ?? proj.DesignProfile;
        if (dp != null && dp.Length >= 5)
        {
            // 各方向对六维的偏移系数（每10%分配带来的权重偏移）
            float diff = dp[0], free = dp[1], narr = dp[2], strat = dp[3], soc = dp[4];
            wGfx += diff * (-0.02f) + free * 0.02f + narr * (-0.03f) + strat * (-0.01f);
            wGp  += diff * 0.06f  + free * 0.04f + narr * (-0.04f) + strat * 0.05f  + soc * (-0.02f);
            wAud += diff * (-0.02f) + narr * 0.03f + strat * (-0.02f);
            wSto += diff * (-0.03f) + free * (-0.03f) + narr * 0.08f + soc * (-0.02f);
            wNet += soc * 0.06f;
            wStab += diff * (-0.03f) + free * (-0.02f) + narr * (-0.02f) + strat * (-0.03f) + soc * (-0.02f);
            float total = wGfx + wGp + wAud + wSto + wNet + wStab;
            if (total > 0) { wGfx /= total; wGp /= total; wAud /= total; wSto /= total; wNet /= total; wStab /= total; }
        }

        float wScale = BalanceModDB.Get("score.weight.scale_factor", 0.2f);
        float wScaleBase = BalanceModDB.Get("score.weight.scale_base", 0.9f);
        return (
            proj.GraphicsScore * wGfx +
            proj.EffectiveGameplayScore * wGp +
            proj.AudioScore * wAud +
            proj.StoryScore * wSto +
            proj.NetworkScore * wNet +
            proj.StabilityScore * wStab
        ) * (wScaleBase + proj.Scale * wScale);
    }

    private string SettleRelease(GameProject proj, Team team, Action onReviewClosed)
    {
        ModAPI.FireHooks(ModAPI.GameHook.BeforeGameRelease);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeGameRelease)) return "release.mod_cancelled";
        if (_gm.FixF02PrepareGame(proj) is { } reviewBlock) return reviewBlock;
        if (F05ReleaseBlock(proj) is { } certificationBlock) return certificationBlock;

        // 1. 品质基础分 = 六维加权（受设计方向影响）
        ModAPI.FireHooks(ModAPI.GameHook.BeforeScoreCalc);
        if (proj.Blueprint is { Engineering: not null } design)
            design.MarketFatigue = _gm.GetNodeOrNull<CompetitorAI>("CompetitorAI")?.EngineeringCrowding(proj, _gm.GameMonth) ?? 0;
        var dp = proj.F06DeliveredDesign ?? proj.DesignProfile;
        float rawScore = WeightedReviewScore(proj);

        // 2. 科技修正（引擎匹配度）
        float techBonus = EngineFitMultiplier(proj.MissingFeatures);

        // 3–4. 与开发面板使用相同的 Bug 惩罚；旧机制项目另计类型与题材契合度。
        rawScore = ReviewScoreAfterBugs(proj, rawScore);

        // ── 蓝海开拓者加分：首次使用的题材组合获得额外评分 ──
        float blueOceanScore = GetBlueOceanBonus(proj.Genre, proj.Theme) > 1.0f ? (GetBlueOceanBonus(proj.Genre, proj.Theme) - 1f) * 50f : 0f;
        rawScore += blueOceanScore;
        if (blueOceanScore > 0) proj.DevLog.Add(Loc.TrF("dev.blue_ocean_bonus", blueOceanScore));

        rawScore *= techBonus;

        if (proj.PriceModel == PriceModel.Free) rawScore -= (float)GameReleasePricing.MonetizationReviewCost(proj.AdIntensity);

        // ── 市场风口：类型/主题热度影响评分 ──
        var trendMgr = _gm.GetNodeOrNull<MarketTrendManager>("MarketTrendManager");
        if (trendMgr != null)
        {
            float hypeScoreBonus = trendMgr.GetHypeForGenre(proj.Genre).ScoreBonus
                + trendMgr.GetHypeForTheme(proj.Theme).ScoreBonus;
            rawScore += hypeScoreBonus;
            // 浪潮加成（不同类型/主题市场偏好巨变）
            rawScore += trendMgr.GetTrendScoreBonus(proj.Genre, proj.Theme);
        }

        // ══════════ 保存基础分（用于绝境翻盘判定）══════════
        float scoreBeforeModifiers = rawScore;

        // ══════════════════ 绝境翻盘传奇（在阈值/哲学修正前判定）══════════════════
        var debtMgr = _gm.GetNodeOrNull<TechDebtManager>("TechDebtManager");
        if (debtMgr != null && debtMgr.ComputeTotalDebt() > 80 && _gm.F19ProjectCrunchShare(proj) > 0 && scoreBeforeModifiers > 75)
        {
            proj.LegendaryLegacy = true;
            proj.LegacyReputationBonus = 20f;
            proj.DevLog.Add(Loc.TrF("development.log.comeback", scoreBeforeModifiers));
        }

        // ══════════════════ 阈值裂变评分（加法偏移，禁止乘法叠加）══════════════════
        float gfx = proj.GraphicsScore, gp = proj.EffectiveGameplayScore, stab = proj.StabilityScore, aud = proj.AudioScore;
        string thresholdTag = null;
        float additiveBonus = 0f;  // 全局加法偏移上限 +25

        // 屎山神作：稳定性极烂但玩法顶级 → 高风险高回报
        if (stab < 30f && gp > 90f)
        {
            additiveBonus = Mathf.Min(additiveBonus + 12f, 25f);
            thresholdTag = Loc.Tr("threshold.shit_masterpiece");
            proj.DevLog.Add(Loc.TrF("development.log.unstable_hit", thresholdTag, stab, gp));
        }
        // 视听盛宴：画面+玩法双高
        else if (gfx > 80f && gp > 70f)
        {
            additiveBonus = Mathf.Min(additiveBonus + 8f, 25f);
            thresholdTag = Loc.Tr("threshold.visual_feast");
            proj.DevLog.Add(Loc.TrF("development.log.visual_hit", thresholdTag, gfx, gp));
        }
        // 平庸惩罚：三核心全在60-70灰色地带
        else if (gfx >= 60f && gfx <= 70f && gp >= 60f && gp <= 70f && aud >= 60f && aud <= 70f)
        {
            additiveBonus = Mathf.Min(additiveBonus - 15f, 25f);
            thresholdTag = Loc.Tr("threshold.mediocre");
            proj.DevLog.Add(Loc.TrF("development.log.mediocre", thresholdTag));
        }

        if (thresholdTag != null) proj.ThresholdTag = thresholdTag;

        // ══════════════════ 设计哲学修正（加法偏移）══════════════════
        switch (proj.Philosophy)
        {
            case DesignPhilosophy.Innovative:
                additiveBonus = Mathf.Min(additiveBonus + 6f, 25f);               // 创新 +6
                additiveBonus += (gfx + gp + aud) * 0.02f;                        // 高方差微调
                proj.DevLog.Add(Loc.Tr("development.log.innovation"));
                break;
            case DesignPhilosophy.Polished:
                additiveBonus = Mathf.Min(additiveBonus + 4f, 25f);               // 精雕 +4
                rawScore += (gfx + aud) * 0.04f;                                    // 画面/音效权重（不影响加法池）
                rawScore -= gp * 0.02f;
                proj.DevLog.Add(Loc.Tr("development.log.craft"));
                break;
            case DesignPhilosophy.Niche:
                // 小众蓝海：单核突出直接给固定 +15，不再打折再乘
                if (gp > 85f || gfx > 85f)
                {
                    additiveBonus = Mathf.Min(additiveBonus + 15f, 25f);
                    proj.DevLog.Add(Loc.Tr("development.log.niche_hit"));
                }
                else
                {
                    additiveBonus = Mathf.Min(additiveBonus - 5f, 25f);
                    proj.DevLog.Add(Loc.Tr("development.log.niche_miss"));
                }
                break;
        }

        additiveBonus = SequelInnovationBonus(proj, additiveBonus);

        // ── 设计方向协同效应：极端偏向或均衡分布影响评分 ──
        if (dp != null && dp.Length >= 5)
        {
            string[] dk = { "difficulty", "freedom", "narrative", "strategy", "social" };
            float maxDir = dp.Max(), minDir = dp.Min();
            if (maxDir >= 0.5f)
            {
                float focusBonus = (maxDir - 0.5f) * 30f;
                additiveBonus = Mathf.Min(additiveBonus + focusBonus, 25f);
                proj.DevLog.Add(Loc.TrF("development.log.focus", Loc.Tr($"design.{dk[Array.IndexOf(dp, maxDir)]}.name"), maxDir * 100, focusBonus));
            }
            if (minDir < 0.05f)
            {
                float neglectPenalty = (0.05f - minDir) * 40f;
                additiveBonus -= neglectPenalty;
                proj.DevLog.Add(Loc.TrF("development.log.neglect", Loc.Tr($"design.{dk[Array.IndexOf(dp, minDir)]}.name"), minDir * 100, neglectPenalty));
            }
            float maxMinDiff = maxDir - minDir;
            if (maxMinDiff <= 0.15f)
            {
                additiveBonus += 4f;
                proj.DevLog.Add(Loc.Tr("development.log.balance"));
            }
        }

        // 应用加法偏移（含各种加成）
        rawScore += additiveBonus;
        if (proj.LegendaryLegacy) rawScore += 8f;

        // 加成不能超过基准分的一半：防止低品质靠塞满加成冲满分
        float baseAttrScore = (proj.EffectiveGameplayScore * 0.3f + proj.GraphicsScore * 0.2f
            + proj.AudioScore * 0.1f + proj.StoryScore * 0.15f
            + proj.NetworkScore * 0.1f + proj.StabilityScore * 0.15f)
            * (0.9f + proj.Scale * 0.2f);
        rawScore = Mathf.Min(rawScore, baseAttrScore + Mathf.Max(baseAttrScore * 0.35f, 8f));

        float scoreCap = Mathf.Min(GameProject.MaxScore, _gm.Founder.GetScoreCapBonus() + 98f);
        rawScore = Mathf.Clamp(rawScore, 0, scoreCap);
        proj.FinalScore = rawScore;
        ModAPI.FireHooks(ModAPI.GameHook.AfterScoreCalc);

        // 8.5 和自己竞争：轨迹修正，不覆盖绝对值
        // 不如前作→小幅扣分体现下滑，超越前作→小幅奖励，不变则不动
        if (CompletedProjects.Count > 0)
        {
            float bestPrev = CompletedProjects.Max(p => Math.Min(GameProject.MaxScore, p.FinalScore));
            if (bestPrev > 0 && proj.FinalScore < bestPrev)
            {
                float diff = bestPrev - proj.FinalScore;
                float penalty = Mathf.Min(diff * 0.15f, 5f);
                proj.FinalScore = Mathf.Clamp(proj.FinalScore - penalty, 0, 100);
            }
            else if (bestPrev > 0 && proj.FinalScore > bestPrev)
            {
                float diff = proj.FinalScore - bestPrev;
                float bonus = Mathf.Min(diff * 0.15f, 3f);
                proj.FinalScore = Mathf.Clamp(proj.FinalScore + bonus, 0, 100);
            }
        }

        // 随机波动 ±3 分，避免千篇一律满分
        float scoreVariance = (float)(IndustryReplay.For("development").NextDouble() * 6 - 3);
        proj.FinalScore = Mathf.Clamp(proj.FinalScore + SequelReviewVariance(proj, scoreVariance), 0, 100);

        // Freeze the review used for demand, the press page and downstream release events.
        var dna = _gm.GetNodeOrNull<StudioDNA>("StudioDNA");
        if (dna != null) proj.FinalScore = Mathf.Clamp(proj.FinalScore *
            (1 + dna.GetGenreBonus(proj.Genre) + dna.GetFatiguePenalty(proj.Genre)), 0, 100);
        proj.FinalScore = Mathf.Clamp(proj.FinalScore + BlackSwanManager.ReviewBonus(proj), 0, 100);
        proj.FinalScore = Mathf.Clamp(proj.FinalScore + (proj.Blueprint?.ReviewAdjustment ?? 0), 0, 100);
        int scoreBeforePricing = (int)MathF.Round(proj.FinalScore);
        double referencePrice = FairPrice(proj, scoreBeforePricing);
        int priceAdjustment = proj.PriceModel == PriceModel.BuyToPlay
            ? PriceReviewAdjustment(scoreBeforePricing, proj.OriginalListPrice, referencePrice) : 0;
        if (priceAdjustment != 0) proj.FinalScore = scoreBeforePricing + priceAdjustment;
        proj.FinalScore = Mathf.Clamp(proj.FinalScore + proj.ReviewCardBonus, 0, 100);
        proj.FinalScore = Mathf.Clamp(ModAPI.ApplyScoreModifiers(proj, proj.FinalScore), 0, 100);
        if (GameplayInterceptors.Listening(GameplayInterceptors.Review))
            proj.FinalScore = (float)GameplayInterceptors.Number(GameplayInterceptors.Review,
                ModBridge.MarketProject(proj), () => proj.FinalScore, 0, 100);
        proj.FinalScore += _gm.SuccessionReviewCeiling(proj);
        proj.PublishedReviewScore = (int)MathF.Round(proj.FinalScore);
        // 9. 自我竞争点评信息（FinalScore 已在前面统一计算）
        string selfCompMsg = "";
        if (CompletedProjects.Count > 0)
        {
            float bestRaw = CompletedProjects.Max(p => p.FinalScore);
            if (proj.FinalScore < bestRaw * 0.6f)
                selfCompMsg = Loc.TrF("review.best_worse", bestRaw, proj.FinalScore, rawScore);
            else if (proj.FinalScore > bestRaw)
                selfCompMsg = Loc.TrF("review.best_better", bestRaw, rawScore);
            else
                selfCompMsg = Loc.TrF("review.best_vs", bestRaw, proj.FinalScore, rawScore);
        }

        var fanMgr = _gm.GetNodeOrNull<FanManager>("FanManager");
        _gm.F17CancelProjectCommissions(proj);
        _gm.F17LaunchPlayerPublishing(proj);
        int noveltyFanBoost = proj.PostRelease is PostReleaseType.Port or PostReleaseType.Remaster or PostReleaseType.GameOfTheYear ? 0 : GetNoveltyFanBoost(proj.Genre, proj.Theme);
        if (proj.DelayCount > 0 || proj.ExpectedScore > 0) UpdateTrustAfterRelease(proj, proj.FinalScore);
        ObservePreorderTrust();
        AdvancePreorderMonth(proj);
        _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.AssignTrustCollapseToRelease(proj);
        _gm.FixF02RecordGamePublication(proj);
        noveltyFanBoost = OpenGameMarket(proj, noveltyFanBoost, fanMgr, trendMgr, referencePrice, reviewBeforePrice: scoreBeforePricing);
        // 11. 粉丝增长
        fanMgr?.OnGameReleased(proj);

        proj.CaptureReleaseFacts();
        proj.Phase = DevPhase.Released;
        proj.DesktopLaunchDay = _gm.BusinessDay;
        proj.MarkReleased();
        _gm.RecordTechnicalAssetRelease(proj);
        proj.FanSatisfaction = 1f;

        // 更新发行标签声誉
        if (!string.IsNullOrEmpty(proj.LabelName))
        {
            var label = Labels.FirstOrDefault(l => l.Name == proj.LabelName);
            if (label != null) { label.GameCount++; label.TotalScore += proj.FinalScore; }
        }

        proj.DevLog.Add(GameSalesReport.Totals(proj));

        // 12. 续作满意度检查
        if (proj.PredecessorScore > 0)
            proj.DevLog.Add(Loc.TrF("development.log.sequel_response", SequelSatisfaction(proj)));

        if (team != null)
        {
            team.Task = TeamTask.None;
            team.CurrentProject = null;
        }

        // 员工项目计数
        if (team != null) foreach (var emp in team.Members)
        {
            emp.ProjectsCompleted++;
            if (proj.FinalScore >= 85)
                emp.HighScoreProjects++;
            // IndustryCampaign.RecordIndustryRelease records each market edition on the timeline.
            if (_gm.HasIndustryCampaign && IsMarketEdition(proj) && WorkingToday(emp) && emp.Talent.IndustryAchievements < int.MaxValue)
                emp.Talent.IndustryAchievements++;
        }

        if (fanMgr != null) fanMgr.CasualFans += noveltyFanBoost;

        CompletedProjects.Add(proj);
        _gm.RecordIndustryRelease(proj);
        _gm.PublishReleasePost(proj);
        if (proj.BaseProject != null) proj.BaseProject.PostReleaseCount++;
        _gm.MarkHUDDirty();

        // The launch is already recorded before optional narrative events run.
        string releaseEvt = _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.PickReleaseEvent(proj, this);
        if (releaseEvt != null)
            proj.DevLog.Add(Loc.TrF("development.log.release_event", releaseEvt));

        _gm.GetNodeOrNull<TutorialManager>("TutorialManager")?.NotifyAction("game_released");
        ModAPI.FireHooks(ModAPI.GameHook.AfterGameRelease);

        // ── 新系统联动 ──
        dna?.OnProjectCompleted(proj);
        _gm.GetNodeOrNull<AudienceSystem>("AudienceSystem")?.OnGameReleased(proj);
        _gm.GetNodeOrNull<BrandSystem>("BrandSystem")?.OnGameReleased(proj);
        _gm.GetNodeOrNull<LiveOpsSystem>("LiveOpsSystem")?.InitGameMetrics(proj);
        if (proj.PostRelease == PostReleaseType.Remaster) Services.AchievementManager?.OnRemasterReleased(this);
        if (_gm.ProducerExecuting == proj && proj.Producer.Mode != 3)
        {
            _gm.ShowToast(proj.Name + " · 已发售", $"媒体评分 {proj.ReleaseReviewScore} 分 · 经营总览可查看作品表现", Colors.SeaGreen);
            onReviewClosed?.Invoke();
        }
        else ShowReviewPage(proj, selfCompMsg, scoreBeforePricing, priceAdjustment, onReviewClosed);
        Services.AchievementManager.OnGameReleased(proj);
        return null;
    }

    internal static int[] MediaReviewScores(GameProject project)
    {
        int published = project.ReleaseReviewScore;
        double fun = project.EffectiveGameplayScore, visuals = project.GraphicsScore, sound = project.AudioScore;
        double story = project.StoryScore, stability = project.StabilityScore;
        double general = (fun + visuals + sound + story + stability) / 5;
        double[] focus = { fun, visuals, (sound + visuals) / 2, (story + fun) / 2, stability,
            project.OnlineServices ? project.NetworkScore : general, general, (sound + story) / 2, fun, general };
        var rng = new Random(Guid.TryParse(project.DesktopId, out var id) ? id.GetHashCode() : 0);
        var opinions = focus.Select(quality => .35 * quality + 12 * rng.NextDouble()).ToArray();
        double mean = opinions.Average();
        // Keep the relative differences between outlets, including near 0 and 100.
        int scaleMaximum = published > GameProject.MaxScore ? GameProject.MaxReleaseReview : GameProject.MaxScore;
        double spread = Math.Min(1, Math.Min(published / Math.Max(1, mean - opinions.Min()),
            (scaleMaximum - published) / Math.Max(1, opinions.Max() - mean)));
        var targets = opinions.Select(x => Math.Clamp(published + (x - mean) * spread, 0, scaleMaximum)).ToArray();
        var scores = targets.Select(x => (int)Math.Floor(x)).ToArray();
        // Largest-remainder rounding keeps the visible integer scores consistent with the published average.
        int remaining = published * scores.Length - scores.Sum();
        foreach (int i in Enumerable.Range(0, scores.Length).OrderByDescending(i => targets[i] - scores[i]).Take(remaining))
            scores[i]++;
        return scores;
    }

    // ══════════════════ 媒体评分页面（动画增强版） ══════════════════
    private void ShowReviewPage(GameProject proj, string selfCompMsg, int scoreBeforePricing, int priceAdjustment, Action onReviewClosed)
    {
        if (_gm.IndustryHeadless) { onReviewClosed?.Invoke(); return; }
        int score = proj.ReleaseReviewScore;
        var vp = _gm.GetViewport().GetVisibleRect().Size;
        var S = (Func<float, float>)(v => v * _gm.UIScale);
        float pw = S(540), ph = S(520);

        // 全屏遮罩拦截所有鼠标事件（含滚轮）
        var overlay = new ColorRect { Name = "ReleaseReviewOverlay", Color = new Color(0, 0, 0, 0.35f), MouseFilter = Control.MouseFilterEnum.Stop };
        overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _gm.UiLayer.AddChild(overlay);
        if (onReviewClosed != null) overlay.TreeExited += onReviewClosed;

        var panel = new Panel { Name = "ReleaseReview", Position = new((vp.X - pw) / 2, (vp.Y - ph) / 2), Size = new(pw, ph) };
        panel.MouseFilter = Control.MouseFilterEnum.Stop;
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.97f, 0.96f, 0.94f, 0.97f),
            CornerRadiusTopLeft = 14, CornerRadiusTopRight = 14, CornerRadiusBottomLeft = 14, CornerRadiusBottomRight = 14,
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            BorderColor = score >= 80 ? new Color(0.2f, 0.5f, 0.2f, 0.6f) : score >= 50 ? new Color(0.6f, 0.5f, 0.1f, 0.6f) : new Color(0.7f, 0.2f, 0.2f, 0.6f)
        });

        overlay.AddChild(panel);

        var title = new Label { Text = Loc.TrF("dev.review_title", proj.Name), Position = new(S(20), S(12)), Size = new(pw - S(40), S(28)) };
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.TooltipText = proj.Name;
        title.MouseFilter = Control.MouseFilterEnum.Pass;
        title.AddThemeFontSizeOverride("font_size", 20);
        title.AddThemeColorOverride("font_color", new Color(0.2f, 0.2f, 0.3f));
        panel.AddChild(title);

        // ── 评分揭晓：先显示 ???，0.5秒后揭晓 ──
        string launchTotals = GameSalesReport.Totals(proj);
        string grade = score > GameProject.MaxScore ? "S+" : score >= 95 ? "S" : score >= 85 ? "A" : score >= 70 ? "B" : score >= 50 ? "C" : "D";
        Color gradeColor = score >= 85 ? new Color(0.2f, 0.9f, 0.3f) : score >= 70 ? new Color(0.6f, 0.8f, 0.2f) : score >= 50 ? new Color(0.9f, 0.7f, 0.2f) : new Color(0.9f, 0.3f, 0.2f);

        var scoreReveal = new Label { Text = Loc.Tr("dev.score_reveal"), Position = new(S(20), S(46)), Size = new(pw - S(40), S(28)) };
        scoreReveal.AddThemeFontSizeOverride("font_size", 16);
        scoreReveal.AddThemeColorOverride("font_color", new Color(0.3f, 0.3f, 0.4f));
        panel.AddChild(scoreReveal);

        var salesLabel = new Label { Text = Loc.Tr("dev.sales_reveal"), Position = new(S(20), S(76)), Size = new(pw - S(40), S(20)) };
        salesLabel.AddThemeFontSizeOverride("font_size", 13);
        salesLabel.AddThemeColorOverride("font_color", new Color(0.5f, 0.55f, 0.6f));
        panel.AddChild(salesLabel);

        Label selfLine = null;
        if (!string.IsNullOrEmpty(selfCompMsg))
        {
            selfLine = new Label { Text = selfCompMsg.Replace("\n", " ").Trim(), Position = new(S(20), S(96)), Size = new(pw - S(40), S(24)) };
            selfLine.Hide();
            selfLine.AddThemeFontSizeOverride("font_size", 11);
            selfLine.AddThemeColorOverride("font_color", new Color(0.5f, 0.6f, 0.7f));
            selfLine.AutowrapMode = TextServer.AutowrapMode.Word;
            panel.AddChild(selfLine);
        }

        // ── 0.5秒后揭晓评分：数字跳动 + 颜色闪变 ──
        void RevealScoreAndSales()
        {
            scoreReveal.Text = score > GameProject.MaxScore ? Loc.TrF("story.score_distinction", score, grade) : Loc.TrF("dev.score_final", score, grade);
            scoreReveal.AddThemeColorOverride("font_color", gradeColor);

            selfLine?.Show();
            salesLabel.Text = launchTotals;
            salesLabel.AddThemeColorOverride("font_color", WorkspaceUi.Ink);
        }

        var reveal = scoreReveal.CreateTween();
        reveal.TweenInterval(0.5f);
        reveal.TweenCallback(Callable.From(RevealScoreAndSales));
        reveal.TweenProperty(scoreReveal, "scale", new Vector2(1.15f, 1.15f), 0.15f);
        reveal.TweenProperty(scoreReveal, "scale", Vector2.One, 0.25f);

        // ── 10家媒体评测逐条飞入 ──
        var mediaNames = System.Linq.Enumerable.Range(1, 10).Select(index => Loc.Tr($"review.outlet_{index}")).ToArray();
        var outletScores = MediaReviewScores(proj);
        var scroll = new ScrollContainer { Name = "MediaReviewList", Position = new(S(16), S(144)), Size = new(pw - S(32), S(298)),
            MouseDefaultCursorShape = Control.CursorShape.PointingHand, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var list = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var details = new VBoxContainer { Name = "ReleaseDetails", Visible = false };
        var profile = AudienceProfile();
        details.AddChild(WorkspaceUi.Text(Loc.TrF("social.studio_rating", profile.Rating, profile.Titles), 13, WorkspaceUi.Ink));
        if (priceAdjustment != 0)
        {
            var pricing = WorkspaceUi.Text(Loc.TrF("review.price_adjustment", scoreBeforePricing, proj.Market.BaseReferencePrice, priceAdjustment), 13, WorkspaceUi.Ink);
            pricing.Name = "ReviewPriceAdjustment";
            details.AddChild(pricing);
        }
        GameSalesReport.AddTo(details, proj, _gm);
        scroll.AddChild(list);
        panel.AddChild(scroll);
        var simulated = WorkspaceUi.Text(Loc.Tr("review.fictional"), 12, WorkspaceUi.Muted);
        simulated.Position = new(S(16), S(120));
        simulated.Size = new(pw - S(32), S(22));
        panel.AddChild(simulated);

        if (proj.Playtest is { } decision)
        {
            var feedback = new Label { Text = PlaytestText.Result(decision), CustomMinimumSize = new(pw - S(60), 0),
                AutowrapMode = TextServer.AutowrapMode.WordSmart };
            feedback.AddThemeColorOverride("font_color", Theme.AccentDark);
            details.AddChild(feedback);
        }

        var mediaRows = new List<Control>(mediaNames.Length);
        var mediaAnimation = panel.CreateTween().SetParallel();
        for (int i = 0; i < mediaNames.Length; i++)
        {
            int mediaScore = outletScores[i];

            // ── 每家媒体基于实际评分(mediaScore)给出与分数一致的评语 ──
            int band = mediaScore >= 85 ? 0 : mediaScore >= 70 ? 1 : mediaScore >= 50 ? 2 : 3;
            string comment = i == 5 && !proj.OnlineServices
                ? Loc.Tr(band switch { 0 => "dev.review_90_1", 1 => "dev.review_78_0", 2 => "dev.review_60_2", _ => "dev.review_40_1" })
                : PlaytestText.Get($"media.{i}.{band}");

            var row = new VBoxContainer { CustomMinimumSize = new(0, S(42)), Modulate = new Color(1, 1, 1, 0),
                MouseFilter = Control.MouseFilterEnum.Ignore };

            var topRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            var mediaLabel = new Label { Text = mediaNames[i], CustomMinimumSize = new(S(204), S(18)) };
            mediaLabel.AddThemeFontSizeOverride("font_size", 12);
            mediaLabel.AddThemeColorOverride("font_color", WorkspaceUi.Ink);
            topRow.AddChild(mediaLabel);

            var scoreLabel = new Label { Text = $"{mediaScore:F0}", CustomMinimumSize = new(S(36), S(18)) };
            scoreLabel.AddThemeFontSizeOverride("font_size", 13);
            scoreLabel.AddThemeColorOverride("font_color", mediaScore >= 85 ? new Color(0.2f, 0.9f, 0.3f) : mediaScore >= 70 ? new Color(0.6f, 0.8f, 0.2f) : mediaScore >= 50 ? new Color(0.9f, 0.7f, 0.2f) : new Color(0.9f, 0.3f, 0.2f));
            topRow.AddChild(scoreLabel);
            row.AddChild(topRow);

            var commentLabel = new Label { Text = $"  \"{comment}\"", CustomMinimumSize = new(0, S(18)),
                AutowrapMode = TextServer.AutowrapMode.WordSmart };
            commentLabel.AddThemeFontSizeOverride("font_size", 11);
            commentLabel.AddThemeColorOverride("font_color", WorkspaceUi.Muted);
            row.AddChild(commentLabel);
            list.AddChild(row);
            mediaRows.Add(row);

            // 每条延迟0.3秒飞入
            float delay = 1.0f + i * 0.3f;
            mediaAnimation.TweenProperty(row, "modulate:a", 1f, 0.3f).SetDelay(delay);
        }

        list.AddChild(details);

        var footerSize = new Vector2(S(144), S(36));
        var footerPosition = new Vector2((pw - footerSize.X) / 2, ph - S(44));
        var closeBtn = new Button { Name = "CloseReleaseReview", Text = Loc.Tr("ui.got_it"),
            Position = footerPosition, Size = footerSize, Visible = false };
        WorkspaceUi.ButtonStyle(closeBtn, primary: true);
        closeBtn.AddThemeFontSizeOverride("font_size", 15);
        closeBtn.Pressed += overlay.QueueFree;
        UiEscape.Bind(overlay, overlay.QueueFree);
        panel.AddChild(closeBtn);

        var skipBtn = new Button { Name = "SkipReviewAnimation", Text = Loc.Tr("dev.skip_review_animation"),
            Position = footerPosition, Size = footerSize, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        WorkspaceUi.ButtonStyle(skipBtn);
        skipBtn.AddThemeFontSizeOverride("font_size", 15);
        panel.AddChild(skipBtn);

        void CompleteReview()
        {
            RevealScoreAndSales();
            scoreReveal.Scale = Vector2.One;
            foreach (var row in mediaRows) row.Modulate = Colors.White;
            details.Show();
            scroll.MouseDefaultCursorShape = Control.CursorShape.Arrow;
            bool transferFocus = skipBtn.HasFocus();
            skipBtn.Hide();
            closeBtn.Show();
            if (transferFocus) closeBtn.GrabFocus();
        }

        void SkipAnimation()
        {
            if (!skipBtn.Visible) return;
            reveal.Kill();
            mediaAnimation.Kill();
            CompleteReview();
        }

        skipBtn.Pressed += SkipAnimation;
        scroll.GuiInput += input =>
        {
            if (!skipBtn.Visible || input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            scroll.AcceptEvent();
            SkipAnimation();
        };
        mediaAnimation.TweenCallback(Callable.From(CompleteReview)).SetDelay(4.5f);
    }

    // ══════════════════ 月度销售处理 ══════════════════
    /// <summary>每月对所有已发售游戏计算持续销量（长期衰减，细水长流）</summary>
    public void ProcessMonthlySales() => ProcessMonthlySales(false);

    internal void ProcessMonthlySales(bool beforeHardwareShipments)
    {
        FinishLegacyProjectLoad();
        ModAPI.FireHooks(ModAPI.GameHook.BeforeMonthlySales);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeMonthlySales)) return;
        if (beforeHardwareShipments) _targetSettlementMonth = _gm.GameMonth;
        ObservePreorderTrust();
        foreach (var proj in Projects)
        {
            if (!proj.IsReleased)
            {
                AdvancePreorderMonth(proj);
                if (IsMarketEdition(proj)) PreparePlayerLaunchMedia(proj);
            }
            if (proj.IsReleased) AdvanceSignedReleaseBatch(proj);
            if (beforeHardwareShipments && proj.PlatformTarget != null) continue;
            if (proj.IsReleased && IsPaidAddon(proj)) BookAddonMonth(proj);
            else AdvanceSalesMonth(proj);
        }
        ModAPI.FireHooks(ModAPI.GameHook.AfterMonthlySales);
    }

    private void AdvanceSalesMonth(GameProject proj)
    {
        if (!proj.IsReleased || !IsMarketEdition(proj)) return;
        if (proj.MonthsOnMarket >= proj.SalesLifetimeMonths)
        {
            _gm.SettleGameDealerBalances(proj, proj.Market?.TradeInventory, 0);
            return;
        }
        if (proj.MonthsOnMarket == 0 && (proj.PlatformTarget is not { } t || proj.Market == null || _gm.ActualTargetLaunch(t) == null)) return;
        EnsureLegacyMarket(proj, _gm.GameMonth - 1);
        if (proj.Market.LastMonth >= _gm.GameMonth) return;
        BookSalesMonth(proj);
        var evidence = proj.ReleaseEvidence ??= new();
        evidence.MarketMonths = Math.Max(evidence.MarketMonths + 1, proj.MonthsOnMarket);
        Services.AchievementManager?.OnReleaseSalesChanged(proj);
    }

    /// <summary>
    /// 消耗灵感提升属性
    /// </summary>
    public void BoostWithInspiration(GameProject proj, string attribute, float cost)
    {
        if (!_res.SpendInspiration(cost)) return;

        switch (attribute)
        {
            case "gameplay":
                proj.AdjustGameplay(5 + IndustryReplay.For("development").Next(5));
                break;
            case "graphics":
                proj.GraphicsScore += 5 + IndustryReplay.For("development").Next(5);
                break;
            case "audio":
                proj.AudioScore += 5 + IndustryReplay.For("development").Next(5);
                break;
            case "stability":
                proj.StabilityScore += 3 + IndustryReplay.For("development").Next(3);
                proj.FixBugs(proj.BugCount - (int)(proj.BugCount * 0.7f));
                break;
        }
        proj.DevLog.Add(Loc.TrF("development.log.boost", cost, Loc.Tr($"review.{attribute}")));
    }

    // ══════════════════ 后续内容系统══════════════════

    // Bigger productions reach a wider audience when their reviews justify it. A paid team
    // expands that reach with diminishing returns. Small projects keep their existing curve.
    internal static float ProductionReach(GameProject project)
    {
        if (!AchievementManager.IsTitle(project)) return 1f;
        float scope = Mathf.Clamp((project.Scale - 0.4f) / 0.6f, 0, 1);
        float quality = Mathf.Clamp((project.FinalScore - 35f) / 50f, 0, 1);
        float cost = Math.Max(0L, project.DevelopmentCost);
        return 1f + scope * quality * (0.45f + 0.55f * cost / (cost + 200000f));
    }

    internal bool PlatformAvailable(Platform platform) => _gm.EraPlatform(platform) && platform switch
    {
        Platform.PC => true,
        Platform.Console => _gm.WorldTechnology.IsAvailable("cross_v1") || _gm.WorldTechnology.IsAvailable("cross_v2"),
        Platform.Mobile or Platform.All => _gm.WorldTechnology.IsAvailable("cross_v2"),
        _ => false
    };

    internal Platform? NextPortPlatform(GameProject source) => PortPlatforms(source).Select(platform => (Platform?)platform).FirstOrDefault();

    /// <summary>获取后续内容类型的成本系数</summary>
    public static float GetPostReleaseCostFactor(PostReleaseType type) => type switch
    {
        PostReleaseType.BugFixPatch => 0.03f,
        PostReleaseType.ContentUpdate => 0.10f,
        PostReleaseType.SkinDLC => 0.05f,
        PostReleaseType.Expansion => 0.30f,
        PostReleaseType.GameOfTheYear => 0.20f,
        PostReleaseType.Remaster => 0.50f,
        PostReleaseType.Port => 0.20f,
        PostReleaseType.Sequel => 0.60f,
        PostReleaseType.ModKit => 0f, // 固定费用
        _ => 0f
    };

    internal static float SequelInnovationBonus(GameProject project, float current) =>
        IsSequelProject(project) && project.SequelStrat == SequelStrategy.Revolutionary
            ? Mathf.Min(current + ProjectReleaseRules.Settings.SequelInnovationBonus, 25f) : current;

    internal static float SequelReviewVariance(GameProject project, float roll) =>
        IsSequelProject(project) && project.SequelStrat == SequelStrategy.Conservative
            ? roll * ProjectReleaseRules.Settings.ConservativeReviewVariance : roll;

    internal const int SequelMinimumMonths = 0;

    internal static bool IsSequelProject(GameProject project) =>
        project.PostRelease == PostReleaseType.Sequel || project.PostRelease == PostReleaseType.None && project.PredecessorScore > 0;

    internal static bool UsesFullProduction(GameProject project) => project.PostRelease is PostReleaseType.None or PostReleaseType.Sequel;

    internal static bool IsLightweightFollowup(GameProject project) => project.PostRelease is PostReleaseType.BugFixPatch
        or PostReleaseType.ContentUpdate or PostReleaseType.SkinDLC or PostReleaseType.Expansion or PostReleaseType.ModKit;

    internal IEnumerable<GameProject> ReleasedGameSources() => CompletedProjects.Concat(Projects)
        .Where(p => p.IsReleased && IsMarketEdition(p)).Distinct();

    internal IEnumerable<GameProject> SequelSources() => _gm.FranchiseGameSources(ReleasedGameSources().Where(UsesFullProduction));

    private static float SequelScale(GameProject source) => Mathf.Clamp(source.Scale, 0, 1);

    /// <summary>获取后续内容需要的月份数</summary>
    public static float GetPostReleaseMonths(PostReleaseType type, GameProject baseProj)
    {
        if (!GameplayInterceptors.Listening("dev.followup_months")) return BaseGetPostReleaseMonths(type, baseProj);
        return (float)GameplayInterceptors.Number("dev.followup_months", new() { ["type"] = type.ToString(), ["baseProj"] = baseProj?.Name ?? "" },
            () => BaseGetPostReleaseMonths(type, baseProj), 1, 1000);
    }

    private static float BaseGetPostReleaseMonths(PostReleaseType type, GameProject baseProj) => type switch
    {
        PostReleaseType.BugFixPatch => 2f,
        PostReleaseType.ContentUpdate => 4f,
        PostReleaseType.SkinDLC => 2f,
        PostReleaseType.Expansion => baseProj.EstimatedMonths * 0.35f,
        PostReleaseType.Remaster => baseProj.EstimatedMonths * 0.5f,
        PostReleaseType.GameOfTheYear => 3f,
        PostReleaseType.Port => 3f,
        PostReleaseType.Sequel => ProjectReleaseRules.Settings.SequelBaseWorkMonths * ProjectReleaseRules.Settings.SequelWorkMultiplier(baseProj),
        PostReleaseType.ModKit => 2f,
        _ => 1f
    };

    internal static float QuotePostReleaseMonths(PostReleaseType type, GameProject source, PostReleaseStrategy strategy)
    {
        float multiplier = strategy switch
        {
            PostReleaseStrategy.Aggressive => .7f,
            PostReleaseStrategy.Conservative => 1.3f,
            _ => 1
        };
        return GetPostReleaseMonths(type, source) * multiplier;
    }

    /// <summary>获取后续内容所需成本</summary>
    public static long GetPostReleaseCost(PostReleaseType type, GameProject baseProj) =>
        type == PostReleaseType.Sequel && Services.GameDevManager is { } dev
            ? dev.QuoteProjectEconomics(SequelScale(baseProj), baseProj, dev._gm.HasIndustryCampaign ? new DesignBlueprint { Engineering = DesignBlueprint.Rules.Starter } : null).SigningFee : QuoteFollowupBaseCost(type, baseProj);

    private static long QuoteFollowupBaseCost(PostReleaseType type, GameProject baseProj)
    {
        if (!GameplayInterceptors.Listening("dev.followup_cost")) return BaseGetPostReleaseCost(type, baseProj);
        return (long)GameplayInterceptors.Number("dev.followup_cost", new() { ["type"] = type.ToString(), ["baseProj"] = baseProj?.Name ?? "" },
            () => BaseGetPostReleaseCost(type, baseProj), 0, 1000000000);
    }

    private static long BaseGetPostReleaseCost(PostReleaseType type, GameProject baseProj) => type switch
    {
        PostReleaseType.ModKit => 50000,
        PostReleaseType.GameOfTheYear => Math.Max(6000L, (long)(baseProj.DevelopmentCost * GetPostReleaseCostFactor(type))),
        PostReleaseType.Sequel => Math.Max(30_000 + (long)(60_000 * SequelScale(baseProj)),
            (long)(baseProj.DevelopmentCost * GetPostReleaseCostFactor(type))),
        PostReleaseType.Port => Math.Max(12000L + (long)(24000 * Mathf.Clamp(baseProj.Scale, 0f, 1f)),
            (long)(baseProj.DevelopmentCost * GetPostReleaseCostFactor(type))),
        _ => (long)(baseProj.DevelopmentCost * GetPostReleaseCostFactor(type))
    };

    /// <summary>为已发售游戏创建后续内容项目</summary>
    public GameProject CreatePostReleaseContent(GameProject baseProj, PostReleaseType type, PostReleaseStrategy strategy = PostReleaseStrategy.Balanced)
    {
        if (type == PostReleaseType.Port && NextPortPlatform(baseProj) == null && RivalPortTargets(baseProj).FirstOrDefault() is { } rival)
            return CreateRivalPort(baseProj, rival, strategy);
        return CreateFollowup(baseProj, type, strategy, false);
    }

    internal GameProject CreatePostReleaseContent(GameProject baseProj, PostReleaseType type, PostReleaseStrategy strategy,
        PriceModel sequelPriceModel, float? sequelAdIntensity = null, float? sequelPrice = null)
    {
        if (type != PostReleaseType.Sequel || sequelPriceModel is not (PriceModel.Free or PriceModel.BuyToPlay) ||
            sequelPriceModel == PriceModel.Free && (!_gm.EraFreeToPlay || sequelPrice.HasValue) ||
            sequelPriceModel == PriceModel.BuyToPlay && sequelAdIntensity is not (null or 0) ||
            sequelPrice is float price && !ProductPricing.Valid(price) ||
            sequelAdIntensity is float intensity && (!float.IsFinite(intensity) || intensity is < 0 or > 1)) return null;
        return CreateFollowup(baseProj, type, strategy, false, sequelPriceModel: sequelPriceModel,
            sequelAdIntensity: sequelAdIntensity, sequelPrice: sequelPrice);
    }

    internal GameProject CreateAllPlatformRemaster(GameProject source)
    {
        if (!_gm.CanCommissionAllPlatformRemaster(source)) return null;
        var project = CreateFollowup(source, PostReleaseType.Remaster, PostReleaseStrategy.Balanced, false, editionPlatform: Platform.All);
        if (project != null) _gm.RecordAllPlatformRemaster(source);
        return project;
    }

    internal GameProject CreateCommissionedPort(GameProject source) =>
        CreateFollowup(source, PostReleaseType.Port, PostReleaseStrategy.Balanced, true);

    internal GameProject CreateOfficePort(GameProject source, long price, Func<long, bool> pay) =>
        _gm.OfficeExecuting && price > 0 && pay != null ? CreateFollowup(source, PostReleaseType.Port, PostReleaseStrategy.Balanced, true, officePrice: price, officePayer: pay) : null;

    private GameProject CreateFollowup(GameProject baseProj, PostReleaseType type, PostReleaseStrategy strategy, bool vendorPort, float? editionPrice = null, IndustryPlatformTarget portMachine = null, Platform? editionPlatform = null, bool recovery = false, long? officePrice = null, Func<long, bool> officePayer = null,
        PriceModel? sequelPriceModel = null, float? sequelAdIntensity = null, float? sequelPrice = null, FollowupTerms terms = null, Platform? portPlatform = null, bool inHouseRefundPatch = false,
        GameSystemPortPreview systemPort = null, Team systemPortCrew = null)
    {
        if (portPlatform.HasValue && (type != PostReleaseType.Port || !PortPlatforms(baseProj).Contains(portPlatform.Value))) return null;
        if (terms != null && !terms.IsValid) return null;
        if (!Projects.Contains(baseProj) && !CompletedProjects.Contains(baseProj)) return null;
        if (!inHouseRefundPatch && !_gm.CanScheduleTechFollowup(baseProj, type)) return null;
        if (UsesGameUpdateSlot(type) && GameUpdateReserved(baseProj)) return null;
        if (systemPort == null && (vendorPort ? !_gm.CanOrderConsolePort(baseProj) : !CanCreatePostRelease(type, baseProj))) return null;
        if (systemPort != null && (type != PostReleaseType.Port || !CanTakeProject(systemPortCrew))) return null;
        if (portMachine != null && (type != PostReleaseType.Port || !portMachine.Own && F05RivalPortBlock(baseProj, portMachine) != null)) return null;
        var target = systemPort?.Platform ?? editionPlatform ?? portMachine?.Platform ?? portPlatform ?? (vendorPort ? Platform.Console : type == PostReleaseType.Port ? NextPortPlatform(baseProj) : null);
        if (type == PostReleaseType.Port && !target.HasValue) return null;
        var machine = portMachine ?? (target == null && type is (PostReleaseType.Remaster or PostReleaseType.GameOfTheYear)
            ? baseProj.PlatformTarget : null);
        bool inheritBuild = target == null && type is (PostReleaseType.BugFixPatch or PostReleaseType.ContentUpdate or
            PostReleaseType.SkinDLC or PostReleaseType.Expansion or PostReleaseType.ModKit or PostReleaseType.Remaster or PostReleaseType.GameOfTheYear);
        var inheritedWizard = inheritBuild ? InheritDeliveredBuild(baseProj) : null;
        var portMajors = systemPort == null ? null : _gm.GameSystemMajors([systemPort.SystemId]);
            var portWizard = systemPort == null ? null : baseProj.WizardPlan.Snapshot(systemPortCrew) with
            {
                SystemIds = [systemPort.SystemId],
                SystemMajors = portMajors,
                TargetIsasBySystem = baseProj.WizardPlan.TargetIsasBySystem == null ? null :
                    new Dictionary<string, string[]>(StringComparer.Ordinal)
                    { [systemPort.SystemId] = WizardProjectPlan.NormalizeIsaIds(systemPort.TargetIsaIds) },
                TargetLanguages = new(StringComparer.Ordinal) { [systemPort.SystemId] = systemPort.LanguageId },
            TargetLanguageMajors = new(StringComparer.Ordinal) { [systemPort.LanguageId] = _gm.F11CompanyMajor(TechAvailabilityState.PlayerCompanyId, systemPort.LanguageId) },
            TargetInstructionSets = SigningInstructionSets([systemPort.SystemId], portMajors),
            PlatformSdkTargets = _gm.WizardSdkTargets([systemPort.SystemId]),
            RequireIsaExtensions = false, SignedInstructionBuild = null,
            RewriteSystemIds = [], StaggeredRelease = false, ReleasedSystemCount = 0, MarketingBudget = 0, TechnologyMandate = null
        };
        var inheritedSdk = target == null && type is (PostReleaseType.Remaster or PostReleaseType.GameOfTheYear)
            ? baseProj.InheritedSdkTargets ?? inheritedWizard?.PlatformSdkTargets ??
                (inheritedWizard == null ? null : _gm.WizardSdkTargets(inheritedWizard.SystemIds))
            : null;
        int generation = target == null ? baseProj.ConsoleDesignedGeneration : _gm.CurrentConsoleGen;
        if (type is (PostReleaseType.Port or PostReleaseType.Sequel or PostReleaseType.Remaster or PostReleaseType.GameOfTheYear) &&
            !_gm.HasGamePlatformSdk(target ?? baseProj.Platform, machine, portWizard ?? inheritedWizard, generation, inheritedSdk)) return null;

        DesignBlueprint sequelDesign = null;
        DesignBudget sequelBudget = null;
        IndustryProjectQuote sequelQuote = default;
        if (_gm.HasIndustryCampaign && type == PostReleaseType.Sequel)
        {
            sequelDesign = new DesignBlueprint { Engineering = DesignBlueprint.Rules.Starter };
            sequelBudget = sequelDesign.Quote(baseProj.Platform);
            if (!sequelBudget.Fits || !_gm.EraPlatform(baseProj.Platform)) return null;
            sequelQuote = QuoteProjectEconomics(SequelScale(baseProj), baseProj, sequelDesign);
            if (!CanFundProject(sequelQuote.ContractValue, 0)) return null;
        }
        var followup = QuoteFollowup(baseProj, type, strategy, terms);
        long cost = inHouseRefundPatch ? 0 : vendorPort ? officePrice ?? GameManager.ConsoleCommissionFee(baseProj) : sequelDesign != null ? sequelQuote.SigningFee : systemPort?.Fee ?? followup.Fee;
        if (cost > 0)
        {
            bool paid = officePayer != null ? officePayer(cost) : sequelDesign != null
                ? _res.FundProject(cost, 0, "post_release", baseProj.Name)
                : _res.SpendMoney(cost, vendorPort ? "module_outsourcing" : "post_release", baseProj.Name,
                    vendorPort ? "industry.outsourcing.port" : null);
            if (!paid) return null;
        }

        // ── 策略影响：激进快但波动大，保守慢但稳定 ──
        float strategyQualityFlat = strategy == PostReleaseStrategy.Conservative ? 5f
            : strategy == PostReleaseStrategy.Aggressive ? -3f : 0f;
        float strategyQualityVar = strategy == PostReleaseStrategy.Aggressive ? 0.15f
            : strategy == PostReleaseStrategy.Conservative ? 0.03f : 0.08f;

        string nameSuffix = type switch
        {
            PostReleaseType.BugFixPatch => Loc.Tr("development.post.major_patch"),
            PostReleaseType.ContentUpdate => Loc.Tr("development.post.update"),
            PostReleaseType.SkinDLC => Loc.Tr("development.post.skins"),
            PostReleaseType.Expansion => Loc.Tr("development.post.expansion"),
            PostReleaseType.GameOfTheYear => Loc.Tr("industry.catalogue.goty"),
            PostReleaseType.Remaster => Loc.Tr("development.post.remaster"),
            PostReleaseType.Port => Loc.TrF("dev.port_suffix", systemPort?.Label ?? portMachine?.Name ?? target.Value.Name()),
            PostReleaseType.Sequel => Loc.Tr("devmenu.sequel"),
            PostReleaseType.ModKit => Loc.Tr("development.post.modkit"),
            _ => Loc.Tr("proj.post_release")
        };

        float months = systemPort?.Months ?? (recovery && type == PostReleaseType.BugFixPatch ? 6 : followup.Months);
        float scaleBase = systemPort != null ? baseProj.Scale : followup.Scale;

        var proj = new GameProject
        {
            DesktopId = IndustryReplay.Id("project").ToString("N"),
            PlatformCatalogId = IndustryReplay.Id("catalog").ToString("N"),
            Name = GameTitles.EditionName(baseProj.Name, nameSuffix),
            Genre = baseProj.Genre,
            Theme = baseProj.Theme,
            Platform = target ?? baseProj.Platform,
            ConsoleDesignedGeneration = (target ?? baseProj.Platform) is Platform.Console or Platform.All ? generation : 0,
            InheritedSdkTargets = inheritedSdk,
            WizardPlan = portWizard ?? inheritedWizard,
            DevelopmentCost = cost,
            Phase = vendorPort ? DevPhase.Idle : DevPhase.Planning,
            Scale = scaleBase,
            F06FollowupEffect = followup.Effect,
            F06MinimumFollowupMonths = terms != null || systemPort != null ? months : 0,
            EstimatedMonths = months,
            OnlineServices = baseProj.OnlineServices && type is PostReleaseType.Port or PostReleaseType.Remaster or PostReleaseType.GameOfTheYear,
            AdIntensity = type == PostReleaseType.BugFixPatch ? 0 : sequelPriceModel.HasValue ? sequelAdIntensity ?? 0 : baseProj.AdIntensity,
            PriceModel = type == PostReleaseType.BugFixPatch ? PriceModel.Free : sequelPriceModel ?? (terms?.Price > 0 || type == PostReleaseType.GameOfTheYear ? PriceModel.BuyToPlay : baseProj.PriceModel == PriceModel.Free
                ? PriceModel.Free : (type == PostReleaseType.SkinDLC ? PriceModel.BuyToPlay : baseProj.PriceModel)),
            PostRelease = type,
            BaseProject = baseProj,
            IPName = baseProj.IPName,
            LabelName = baseProj.LabelName,
            BudgetGraphics = baseProj.BudgetGraphics,
            BudgetAudio = baseProj.BudgetAudio,
            BudgetGameplay = baseProj.BudgetGameplay,
            FanSatisfaction = baseProj.FanSatisfaction,
        };

        var engine = portWizard != null || inheritedWizard != null ? new WizardTechnology(_gm).ResolveEngine(baseProj.WizardPlan.EngineId) :
            _gm.Engines.FirstOrDefault(e => e.AvailableForNewProjects);
        proj.BindEngine(engine);
        if (proj.WizardPlan != null || proj.B07UsesSourceRuntime && baseProj.B07RuntimeEngineDeal() != null)
        {
            proj.EngineName = baseProj.EngineName;
            proj.ExternalEngine = baseProj.B07RuntimeEngineDeal();
            proj.UsedStarterEngine = baseProj.UsedStarterEngine;
            proj.EngineGeneration = baseProj.EngineGeneration;
            proj.MiddlewareIds = baseProj.MiddlewareIds;
            proj.F06SignedEngineVersion = _gm.B07SignedGameEngineVersion(baseProj);
            if (inheritedWizard != null) proj.InstructionBuild = baseProj.InstructionBuild;
        }
        if (systemPort != null)
        {
            proj.F06BaseGameTeamSize = baseProj.F06BaseGameTeamSize;
            proj.F06BaseGamePersonMonths = baseProj.F06BaseGamePersonMonths;
        }
        if (type == PostReleaseType.Sequel)
        {
            // 续作继承品牌力并在原类型/主题基础上小幅变化
            proj.PredecessorScore = baseProj.FinalScore;
            proj.PredecessorSales = baseProj.Sales;
            proj.SequelStrat = strategy switch
            {
                PostReleaseStrategy.Aggressive => SequelStrategy.Revolutionary,
                PostReleaseStrategy.Conservative => SequelStrategy.Conservative,
                _ => SequelStrategy.Cautious
            };
            var genres = _gm.EraGenres();
            proj.Genre = genres[(Array.IndexOf(genres, baseProj.Genre) + IndustryReplay.For("development").Next(1, 3)) % genres.Length];
        }

        // ── 定价 ──
        proj.OriginalListPrice = type == PostReleaseType.BugFixPatch ? 0 : terms?.Price ?? editionPrice ?? (type == PostReleaseType.Sequel
            ? sequelPriceModel switch
            {
                PriceModel.Free => 0,
                PriceModel.BuyToPlay => sequelPrice ?? ProductPricing.GameRecommendation(proj.Scale),
                _ => baseProj.OriginalListPrice
            }
            : DefaultFollowupPrice(type, baseProj));
        proj.OriginalListPrice = ProductPricing.Round(proj.OriginalListPrice);

        if (machine != null || editionPlatform.HasValue)
        {
            proj.Blueprint = (baseProj.Blueprint ?? new DesignBlueprint()).ForTarget(machine);
            proj.EquippedComponents = new(baseProj.EquippedComponents);
        }
        if (type == PostReleaseType.GameOfTheYear) proj.IncludedContent = DeliveredContent(baseProj);

        // ── 继承属性 ──
        proj.NetworkScore = baseProj.NetworkScore;
        proj.GraphicsScore = baseProj.GraphicsScore;
        proj.GameplayScore = baseProj.EffectiveGameplayScore;
        proj.AudioScore = baseProj.AudioScore;
        proj.StoryScore = baseProj.StoryScore;
        proj.StabilityScore = baseProj.StabilityScore;

        // ── 按类型追加属性加成 ──
        float effect = followup.Effect;
        switch (type)
        {
            case PostReleaseType.BugFixPatch:
                proj.StabilityScore = Mathf.Min(100, baseProj.StabilityScore + 15 * effect);
                proj.BugCount = baseProj.BugCount - PatchFixCount(baseProj, effect);
                break;
            case PostReleaseType.ContentUpdate:
                proj.GraphicsScore = Mathf.Min(100, baseProj.GraphicsScore + 5 * effect);
                proj.GameplayScore = Mathf.Min(100, proj.GameplayScore + 5 * effect);
                proj.AudioScore = Mathf.Min(100, baseProj.AudioScore + 5 * effect);
                break;
            case PostReleaseType.SkinDLC:
                proj.GraphicsScore = Mathf.Min(100, baseProj.GraphicsScore + 8 * effect);
                break;
            case PostReleaseType.Expansion:
                proj.GameplayScore = Mathf.Min(100, proj.GameplayScore + 10 * effect);
                proj.StoryScore = Mathf.Min(100, baseProj.StoryScore + 8 * effect);
                break;
            case PostReleaseType.Remaster:
                proj.GraphicsScore = Mathf.Min(100, baseProj.GraphicsScore + 18 * effect);
                proj.AudioScore = Mathf.Min(100, baseProj.AudioScore + 15 * effect);
                proj.StabilityScore = Mathf.Min(100, baseProj.StabilityScore + 10 * effect);
                break;
            case PostReleaseType.Port:
                // 移植不改变属性
                break;
            case PostReleaseType.Sequel:
                proj.GraphicsScore = Mathf.Min(100, baseProj.GraphicsScore + 8 + IndustryReplay.For("development").Next(5));
                proj.GameplayScore = Mathf.Min(100, baseProj.GameplayScore + 10 + IndustryReplay.For("development").Next(5));
                proj.StoryScore = Mathf.Min(100, baseProj.StoryScore + 6);
                break;
            case PostReleaseType.ModKit:
                // Mod工具包无属性变化
                break;
        }

        // ── 策略质量修正 ──
        if (strategyQualityFlat != 0)
        {
            float varBias = (float)(IndustryReplay.For("development").NextDouble() - 0.5) * strategyQualityVar * 20f;
            proj.GraphicsScore = Mathf.Clamp(proj.GraphicsScore + strategyQualityFlat + varBias, 0, 100);
            proj.GameplayScore = Mathf.Clamp(proj.GameplayScore + strategyQualityFlat + varBias * 0.7f, 0, 100);
            proj.AudioScore = Mathf.Clamp(proj.AudioScore + strategyQualityFlat * 0.8f + varBias * 0.5f, 0, 100);
        }
        string strategyLabel = strategy == PostReleaseStrategy.Aggressive ? Loc.Tr("development.post.aggressive") : strategy == PostReleaseStrategy.Conservative ? Loc.Tr("development.post.conservative") : "";

        proj.DevLog.Add(Loc.TrF("development.log.post_project", (int)type, strategyLabel, nameSuffix, baseProj.Name));
        CheckEngineCompatibility(proj);
        ApplyTechBonuses(proj);
        // Keep the contracted follow-up schedule. Technology still improves its quality.
        if (terms != null || UsesGameUpdateSlot(type)) proj.EstimatedMonths = months;
        // The sequel quote already incorporates the predecessor's scope.
        if (type == PostReleaseType.Sequel)
        {
            float capacity = ProjectCalendarCapacity(ProjectScopeRules.Settings, proj.Scale, ForecastCrew(proj));
            proj.ProjectCalendarCapacity = capacity > 0 ? capacity : 1;
            proj.EstimatedMonths = months / proj.ProjectCalendarCapacity;
        }
        if (sequelDesign != null)
        {
            ApplySignedBlueprint(proj, sequelDesign, sequelBudget, _gm.EngineeringPlayFeatures(sequelDesign, engine, proj.OnlineServices));
            SignPrototype(proj, sequelQuote);
        }
        proj.SignProductionPerformance(_gm, signEdition: editionPlatform.HasValue);
        proj.BeginReleaseTracking();
        if (recovery) _gm.ScheduleRecoveryWork(proj, (int)Math.Ceiling(months));
        Projects.Add(proj);

        if (systemPort != null) StartDevelopment(proj, systemPortCrew);
        if (!vendorPort)
            _gm.ShowToast(Loc.Tr("development.post.started"), ForecastRemainingMonths(proj) is float calendarMonths
                ? Loc.TrF("development.post.started_detail", nameSuffix, cost, calendarMonths)
                : nameSuffix + " · " + GameProductionForecast.Duration(null), new Color(0.3f, 0.7f, 0.5f));
        return proj;
    }

    private void DeliverAddon(GameProject project, Team team)
    {
        project.Phase = DevPhase.Released;
        project.OriginalReleaseMonth = _gm.GameMonth;
        project.DesktopLaunchDay = _gm.BusinessDay;
        float effect = FollowupEffect(project);
        project.F06FollowupEffect = effect;
        if (IsPaidAddon(project)) project.FinalScore = PreviewReviewScore(project);
        project.MarkReleased();
        if (team?.CurrentProject == project) { team.CurrentProject = null; team.Task = TeamTask.None; }
        ApplyPostReleaseEffect(project);
        if (IsPaidAddon(project) && project.BaseProject != null)
        {
            OpenPaidAddonMarket(project);
            BookAddonMonth(project);
        }
        _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.FinishRefundPatch(project);
        _gm.MarkHUDDirty();
    }

    /// <summary>后续内容项目开发完成时自动调用——直接将效果应用到原项目</summary>
    private void ApplyPostReleaseEffect(GameProject proj)
    {
        var baseProj = proj.BaseProject;
        if (baseProj == null) return;

        string nameSuffix = proj.PostRelease switch
        {
            PostReleaseType.BugFixPatch => Loc.Tr("development.post.bug_patch"),
            PostReleaseType.ContentUpdate => Loc.Tr("development.post.update"),
            PostReleaseType.SkinDLC => Loc.Tr("development.post.skin_dlc"),
            PostReleaseType.Expansion => Loc.Tr("development.post.large_expansion"),
            PostReleaseType.Remaster => Loc.Tr("development.post.remaster"),
            PostReleaseType.Port => Loc.Tr("dev.port_label"),
            PostReleaseType.Sequel => Loc.Tr("devmenu.sequel"),
            PostReleaseType.ModKit => Loc.Tr("development.post.modkit"),
            _ => Loc.Tr("proj.post_release")
        };

        string icon = proj.PostRelease switch
        {
            PostReleaseType.BugFixPatch => "🔧",
            PostReleaseType.ContentUpdate => "🎁",
            PostReleaseType.SkinDLC => "👗",
            PostReleaseType.Expansion => "📚",
            PostReleaseType.Remaster => "✨",
            PostReleaseType.Port => "🎮",
            PostReleaseType.Sequel => "🔗",
            PostReleaseType.ModKit => "🔓",
            _ => "📦"
        };

        bool paid = IsPaidAddon(proj);
        float effect = FollowupEffect(proj);
        switch (proj.PostRelease)
        {
            case PostReleaseType.BugFixPatch:
                baseProj.StabilityScore = Mathf.Min(100, baseProj.StabilityScore + 15 * effect);
                baseProj.FixBugs(PatchFixCount(baseProj, effect));
                baseProj.FanSatisfaction = Mathf.Min(2f, baseProj.FanSatisfaction + 0.15f * effect);
                RefreshMarketAge(baseProj, 2, effect);
                break;
            case PostReleaseType.ContentUpdate when !paid:
                baseProj.GraphicsScore = Mathf.Min(100, baseProj.GraphicsScore + 5 * effect);
                baseProj.GameplayScore = Mathf.Min(100, baseProj.GameplayScore + 5 * effect);
                baseProj.AudioScore = Mathf.Min(100, baseProj.AudioScore + 5 * effect);
                RefreshMarketAge(baseProj, 3, effect);
                baseProj.FanSatisfaction = Mathf.Min(2f, baseProj.FanSatisfaction + 0.1f * effect);
                break;
            case PostReleaseType.SkinDLC:
                if (paid) break;
                var fanMgr = Services.FanManager;
                float totalFans = fanMgr?.TotalFans ?? 1000;
                float buyRate = Mathf.Clamp(baseProj.FanSatisfaction * 0.25f * effect, 0.05f, 0.6f);
                double fairAddonPrice = Math.Max(5, (baseProj.Market?.BaseReferencePrice is > 0
                    ? baseProj.Market.BaseReferencePrice : FairPrice(baseProj, baseProj.ReleaseReviewScore)) * .2);
                double buyers = Math.Min(totalFans, baseProj.Sales) * buyRate * Math.Min(1, PaidPriceConversion(proj.OriginalListPrice, fairAddonPrice));
                long skinRevenue = (long)(Math.Floor(buyers) * proj.OriginalListPrice * .2);
                if (!IsPaidAddon(proj)) _res.EarnMoney(skinRevenue, "skin_dlc", baseProj.Name);
                baseProj.FanSatisfaction = Mathf.Clamp(baseProj.FanSatisfaction - 0.03f, 0.2f, 2f);
                if (!IsPaidAddon(proj)) _gm.ShowToast(Loc.Tr("development.post.skin_release"), Loc.TrF("development.post.skin_sales", baseProj.Name, buyRate*100, skinRevenue), new Color(0.8f, 0.5f, 0.9f));
                break;
            case PostReleaseType.Expansion when !paid:
                baseProj.GameplayScore = Mathf.Min(100, baseProj.GameplayScore + 10 * effect);
                baseProj.StoryScore = Mathf.Min(100, baseProj.StoryScore + 8 * effect);
                RefreshMarketAge(baseProj, 6, effect);
                break;
            case PostReleaseType.ModKit when !paid:
                baseProj.HasModKit = true;
                baseProj.IsLongTail = true;
                baseProj.FanSatisfaction = Mathf.Min(2f, baseProj.FanSatisfaction + 0.2f);
                break;

        }

        // ── 市场浪潮动态加成 ──
        var trendMgr = _gm.GetNodeOrNull<MarketTrendManager>("MarketTrendManager");
        if (!paid && trendMgr != null)
        {
            float genreHype = _gm.UsesDmGenreDemand(baseProj) ? 1f : trendMgr.GetHypeForGenre(baseProj.Genre).SalesBonus;
            float hypeBoost = genreHype * trendMgr.GetHypeForTheme(baseProj.Theme).SalesBonus;
            if (hypeBoost > 1.05f)
            {
                // 风口期发布后发内容，效果额外+20%
                if (proj.PostRelease == PostReleaseType.ContentUpdate)
                    RefreshMarketAge(baseProj, 2, effect);
                else if (proj.PostRelease == PostReleaseType.Expansion)
                    baseProj.GameplayScore = Mathf.Min(100, baseProj.GameplayScore + 3 * effect);
                else if (proj.PostRelease == PostReleaseType.SkinDLC)
                    baseProj.FanSatisfaction = Mathf.Min(2f, baseProj.FanSatisfaction + 0.1f * effect);
            }
        }

        baseProj.PostReleaseCount++;
        _gm.ShowToast(Loc.TrF("development.post.complete", icon, nameSuffix), Loc.TrF("development.post.live", baseProj.Name, nameSuffix, paid ? Loc.Tr("fix.f06.paid_addon_live") : GetEffectSummary(proj.PostRelease)), new Color(0.3f, 0.7f, 0.5f));
    }

    private static string GetEffectSummary(PostReleaseType type) => type switch
    {
        PostReleaseType.BugFixPatch => Loc.Tr("development.post.patch_result"),
        PostReleaseType.ContentUpdate => Loc.Tr("development.post.update_result"),
        PostReleaseType.SkinDLC => Loc.Tr("development.post.skin_result"),
        PostReleaseType.Expansion => Loc.Tr("development.post.expansion_result"),
        PostReleaseType.Remaster => Loc.Tr("development.post.remaster_result"),
        PostReleaseType.Port => Loc.Tr("development.post.port_result"),
        PostReleaseType.Sequel => Loc.Tr("development.post.sequel_result"),
        PostReleaseType.ModKit => Loc.Tr("development.post.modkit_result"),
        _ => ""
    };

    /// <summary>获取后发内容类型的解锁条件说明</summary>
    public static string GetPostReleaseUnlockReq(PostReleaseType type, GameProject baseProj)
    {
        if (baseProj == null || !baseProj.IsReleased) return Loc.Tr("development.post.unreleased");
        if (Services.GameManager?.HasFranchiseGameRights(baseProj) == false) return Loc.Tr("industry.catalogue.managed");
        if (UsesGameUpdateSlot(type) && Services.GameDevManager?.GameUpdateReserved(baseProj) == true) return Loc.Tr("fix.f06.update_busy");
        return type switch
        {
            PostReleaseType.BugFixPatch => (baseProj.StabilityScore < 70 || baseProj.BugCount > 10) ? Loc.Tr("development.post.needs_fixes") : Loc.Tr("development.post.patch_available"),
            PostReleaseType.ContentUpdate => Loc.Tr("development.post.always_available"),
            PostReleaseType.SkinDLC => baseProj.FinalScore >= 50 ? Loc.Tr("development.post.available") : Loc.TrF("development.post.need_50", baseProj.FinalScore),
            PostReleaseType.Expansion => baseProj.FinalScore >= 65 ? Loc.Tr("development.post.available") : Loc.TrF("development.post.need_65", baseProj.FinalScore),
            PostReleaseType.GameOfTheYear => Loc.Tr(Services.GameDevManager?.AnnualEditionRestriction(baseProj) ?? "development.post.available"),
            PostReleaseType.Remaster => RemasterRestriction(baseProj, Services.GameDevManager) ?? Loc.Tr("development.post.available"),
            PostReleaseType.Port => Services.GameDevManager?.NextPortPlatform(baseProj) is { } target
                ? Loc.TrF("dev.port_target", target.Name()) : Loc.Tr("dev.port_unavailable"),
            PostReleaseType.Sequel => UsesFullProduction(baseProj) ? Loc.Tr("development.post.available") : Loc.Tr("development.post.original_only"),
            PostReleaseType.ModKit => Loc.Tr("development.post.modkit_available"),
            _ => "?"
        };
    }

    /// <summary>检查后发内容是否满足解锁条件</summary>
    internal GameProject ActiveFollowup(GameProject source, PostReleaseType type) =>
        Projects.FirstOrDefault(project => project.BaseProject == source && project.PostRelease == type && !project.IsReleased);

    public static bool CanCreatePostRelease(PostReleaseType type, GameProject baseProj)
    {
        if (baseProj?.IsReleased != true || !IsMarketEdition(baseProj) || Services.GameManager?.EraFollowup(type) == false ||
            Services.GameManager?.CanScheduleTechFollowup(baseProj, type) == false ||
            Services.GameManager?.HasFranchiseGameRights(baseProj) == false) return false;
        if (UsesGameUpdateSlot(type) && Services.GameDevManager?.GameUpdateReserved(baseProj) == true) return false;
        return type switch
        {
            PostReleaseType.BugFixPatch => true,
            PostReleaseType.ContentUpdate => true,
            PostReleaseType.SkinDLC => baseProj.FinalScore >= 50,
            PostReleaseType.Expansion => baseProj.FinalScore >= 65,
            PostReleaseType.GameOfTheYear => Services.GameDevManager is {} dev && dev.AnnualEditionRestriction(baseProj) == null,
            PostReleaseType.Remaster => RemasterRestriction(baseProj, Services.GameDevManager) == null,
            PostReleaseType.Port => Services.GameDevManager is { } ports && (ports.NextPortPlatform(baseProj) != null || ports.RivalPortTargets(baseProj).Any()),
            PostReleaseType.Sequel => UsesFullProduction(baseProj),
            PostReleaseType.ModKit => true,
            _ => false
        };
    }

    // ══════════════════ 深层设计 + QA测试 ══════════════════

    /// <summary>统计各模块质量得分（0~1归一化）</summary>
    public Dictionary<string, float> GetDesignScores(GameProject proj)
    {
        var scores = new Dictionary<string, float> {
            ["graphics"] = Mathf.Clamp(proj.GraphicsScore / 120f, 0, 1),
            ["gameplay"] = Mathf.Clamp(proj.EffectiveGameplayScore / 100f, 0, 1),
            ["audio"] = Mathf.Clamp(proj.AudioScore / 80f, 0, 1),
            ["story"] = Mathf.Clamp(proj.StoryScore / 80f, 0, 1),
            ["stability"] = Mathf.Clamp(proj.StabilityScore / 100f, 0, 1),
            ["ai_design"] = Mathf.Clamp(proj.ModuleProgressOnline / 1f, 0.2f, 1f), // AI/关卡设计水平
        };
        return scores;
    }

    /// <summary>执行QA测试（开发完成后、发售前）返回测试报告摘要</summary>
    public string RunQATest(GameProject proj)
    {
        if (!IsReleaseCandidate(proj) || !Projects.Contains(proj)) return string.Empty;
        var existing = GetQAReport(proj);
        if (!string.IsNullOrEmpty(existing)) return existing;
        int found = PreviewQATest(proj).Found;
        (proj.ReleaseEvidence ??= new()).SkippedQA = false;
        proj.QAWorksheet = new(found, 0, GetDesignScores(proj));
        return proj.QATestReport = FormatQAReport(proj);
    }

    public string GetQAReport(GameProject proj) => proj.QAWorksheet?.Scores?.Count > 0 ? FormatQAReport(proj) :
        proj.QATestReport;

    private static string FormatQAReport(GameProject proj)
    {
        var qa = proj.QAWorksheet;
        string Aspect(string key) => key == "ai_design" ? PlaytestText.Get("qa.ai") : Loc.Tr("review." + key);
        var report = new System.Text.StringBuilder(PlaytestText.Get("qa.title", proj.Name));
        report.AppendLine().AppendLine(PlaytestText.Get("qa.bugs", qa.Found, qa.Fixed));
        foreach (var (key, score) in qa.Scores)
        {
            int stars = score > 0.75f ? 5 : score > 0.55f ? 4 : score > 0.35f ? 3 : score > 0.2f ? 2 : 1;
            report.AppendLine($"{Aspect(key)}  {new string('★', stars)}  ({score:P0})");
        }
        var weakest = qa.Scores.MinBy(x => x.Value);
        if (weakest.Value < 0.3f) report.Append(PlaytestText.Get("qa.weak", Aspect(weakest.Key)));
        return report.ToString().TrimEnd();
    }

    // ══════════════════ 创意表达：宣传语与封面风格 ══════════════════

    private static string GenerateTagline(GameGenre genre, GameTheme theme)
    {
        string group = $"development.tagline.{genre}.{theme}";
        return Loc.HasKey(group + ".0")
            ? Loc.Tr($"{group}.{IndustryReplay.For("project-copy").Next(3)}")
            : Loc.Tr($"development.tagline.generic.{IndustryReplay.For("project-copy").Next(4)}");
    }

    private static string GenerateCoverStyle(GameGenre genre, GameTheme theme, float scale)
    {
        string style = PlaytestText.Get("cover." + IndustryReplay.For("project-copy").Next(10));
        string accent = PlaytestText.Get("cover." + IndustryReplay.For("project-copy").Next(10, 18));
        string scaleStyle = PlaytestText.Get("cover." + (scale > 0.7f ? 18 : scale > 0.4f ? 19 : 20));
        return $"{style} · {accent} · {scaleStyle}";
    }

    // ══════════════════ 发行商系统（主动经营+谈判+品牌积累）══════════════════

    /// <summary>接受发行合约（使用谈判结果）</summary>
    public bool AcceptPublishingDeal(PublishedDeal deal) => SignPublishingDeal(deal, false, PreviewPublishingDeal(deal));

    /// <summary>主动向AI工作室发起发行邀约</summary>
    public int PublishingOfferCost => 5000 + (int)(PublisherReputation * 20000);

    public bool ProposeDealToStudio(AIStudio studio) => ProposePublishingOutreach(studio, PreviewPublishingOutreach(studio));

    internal void OfferSponsoredPublishing(AIStudio studio)
    {
        var deal = CreatePublishingOutreachDeal(studio);
        if (deal == null) return;
        IsPublisher = true;
        deal.IsPlayerOffer = true;
        deal.SponsoredEngineSlot = studio.License.EngineSlot;
        AvailableDeals.Add(deal);
    }

    /// <summary>谈判：调整出价并计算对方满意度</summary>
    public float NegotiateDeal(PublishedDeal deal, float newRoyaltyRate, float newMarketingCost)
    {
        deal.PlayerOfferRoyalty = Mathf.Clamp(newRoyaltyRate, 0.10f, 0.50f);
        deal.PlayerOfferMarketing = Mathf.Max(deal.MarketingCost * 0.5f, Mathf.Min(deal.MarketingCost * 2f, newMarketingCost));
        deal.IsNegotiating = true;

        deal.StudioSatisfaction = PreviewDeal(deal, deal.PlayerOfferRoyalty, deal.PlayerOfferMarketing);
        return deal.StudioSatisfaction;
    }

    internal float PreviewDeal(PublishedDeal deal, float royalty, float marketing)
    {
        // 玩家抽成越低，工作室保留的收入越多。
        float royaltySat = (deal.RoyaltyRate - royalty + 0.1f) / 0.2f;
        float marketingSat = deal.MarketingCost > 0 ? (marketing - deal.MarketingCost * 0.8f) / (deal.MarketingCost * 1.2f) : 0;

        // 玩家声誉影响谈判空间
        float repBonus = PublisherReputation * 0.15f;
        return Mathf.Clamp(0.5f + royaltySat * 0.3f + marketingSat * 0.2f + repBonus, 0f, 1f);
    }

    /// <summary>每月处理发行项目</summary>
    public void ProcessPublishingMonthly() => ProcessF17Publishing();

    internal static void ReleasePublishedProject(PublishedProject project, int month, float reputation)
    {
        float variation = (float)(IndustryReplay.For("development").NextDouble() - 0.45) * 20f;
        project.ActualScore = Mathf.Clamp(project.ExpectedScore + variation + reputation * 5f, 20, 98);
        project.Sales = (int)(5000 + project.ActualScore * 200 + project.MarketingCost / 30);
        project.IsReleased = true;
        project.MonthsOnMarket = 0;
        project.ReleaseMonth = month;
    }

    internal static float PublishingReputationAfterRelease(float reputation, float score)
    {
        if (score >= 80) return Mathf.Min(1f, reputation + 0.05f);
        if (score >= 65) return Mathf.Min(1f, reputation + 0.02f);
        if (score >= 50) return Mathf.Max(0, reputation - 0.02f);
        return Mathf.Max(0, reputation - 0.06f);
    }

    internal static int AdvancePublishedSales(PublishedProject project)
    {
        project.MonthsOnMarket++;
        float decay = project.MonthsOnMarket <= 6 ? .8f : project.MonthsOnMarket <= 12 ? .5f :
            project.MonthsOnMarket <= 18 ? .3f : .1f;
        return (int)(project.Sales * .08f * decay);
    }

    // ══════════════════ 局部重构 ══════════════════

    public bool PartialRefactor(GameProject proj)
    {
        if (proj.TechDebt < 20 || proj.PartialDebtReduction <= 0) return false;
        // 消耗1个月进度
        float monthsCost = 1f + proj.TechDebt * 0.015f;
        proj.DevProgress = Mathf.Max(Mathf.Min(0.05f, proj.DevProgress), proj.DevProgress - 0.08f);
        proj.MonthsSpent += monthsCost;
        proj.EstimatedMonths += monthsCost;
        // 债务减半
        float oldDebt = proj.TechDebt;
        proj.TechDebt -= proj.PartialDebtReduction;
        proj.DevLog.Add(Loc.TrF("dev.refactor_done", oldDebt, proj.TechDebt, monthsCost));
        return true;
    }

    // ══════════════════ 宣发冲刺期 ══════════════════

    private void UpdateMarketingTurn(GameProject proj, bool alongsideProduction = false)
    {
        int month = _gm.GameMonth;
        if (proj.MarketingStartMonth < 0) proj.MarketingStartMonth = month - proj.MarketingSprintSpent;
        // An unanswered month expires without spending money or awarding hype.
        int elapsed = Math.Clamp(month - proj.MarketingStartMonth, 0, proj.MarketingSprintMonths);
        if (elapsed > proj.MarketingSprintSpent)
        {
            if (!alongsideProduction) proj.MonthsSpent += elapsed - proj.MarketingSprintSpent;
            proj.MarketingSprintSpent = elapsed;
        }

        if (!alongsideProduction && proj.MarketingSprintSpent >= proj.MarketingSprintMonths)
        {
            RequestStagePlan(proj, PlanTarget.FinalDevelopment);
        }
    }

    // ══════════════════ 红海/蓝海机制 ══════════════════

    /// <summary>统计某个题材组合在玩家已完成项目中的使用次数（不含AI历史，避免信息欺诈）</summary>
    public int CountGenreThemeUses(GameGenre genre, GameTheme theme)
    {
        int count = 0;
        foreach (var p in CompletedProjects.Where(p => p.IsReleased))
        {
            if (p.Genre == genre && p.Theme == theme) count++;
        }
        return count;
    }

    private const int SaturationWindowMonths = 60;

    internal static bool WithinSaturationWindow(int releaseMonth, int currentMonth) =>
        releaseMonth >= 0 && releaseMonth <= currentMonth && currentMonth - releaseMonth < SaturationWindowMonths;

    internal int CountRecentGenreThemeUses(GameGenre genre, GameTheme theme, GameProject exclude = null)
    {
        int month = _gm.GameMonth;
        return CompletedProjects.Count(p => p != exclude && p.IsReleased && p.Genre == genre && p.Theme == theme &&
            WithinSaturationWindow(p.OriginalReleaseMonth, month));
    }

    /// <summary>红海惩罚：近期同题材使用过多，市场饱和销量衰减（0.5~1.0）</summary>
    public float GetRedOceanPenalty(GameGenre genre, GameTheme theme)
    {
        return SalesSaturation(genre, theme, () => CountRecentGenreThemeUses(genre, theme));
    }

    internal static float SalesSaturation(GameGenre genre, GameTheme theme, Func<int> count)
    {
        if (!GameplayInterceptors.Listening("game.saturation")) return BaseRedOceanPenalty(count());
        return (float)GameplayInterceptors.Number("game.saturation", new() { ["genre"] = genre.ToString(), ["theme"] = theme.ToString() },
            () => BaseRedOceanPenalty(count()), 0, 10);
    }

    private static float BaseRedOceanPenalty(int uses)
    {
        if (uses <= 2) return 1.0f;
        if (uses <= 4) return 0.85f;
        if (uses <= 6) return 0.70f;
        return 0.5f;
    }

    /// <summary>蓝海奖励：玩家首次使用的题材组合开拓者加成 (1.0~1.5)</summary>
    public float GetBlueOceanBonus(GameGenre genre, GameTheme theme)
    {
        if (!GameplayInterceptors.Listening("game.novelty")) return BaseGetBlueOceanBonus(genre, theme);
        return (float)GameplayInterceptors.Number("game.novelty", new() { ["genre"] = genre.ToString(), ["theme"] = theme.ToString() },
            () => BaseGetBlueOceanBonus(genre, theme), 0, 10);
    }

    private float BaseGetBlueOceanBonus(GameGenre genre, GameTheme theme)
    {
        int uses = CountGenreThemeUses(genre, theme);
        if (uses >= 3) return 1.0f;
        if (uses == 2) return 1.1f;
        if (uses == 1) return 1.25f;
        // 玩家从未用过 → 真正蓝海
        return 1.5f;
    }

    /// <summary>蓝海开拓者粉丝暴增</summary>
    public int GetNoveltyFanBoost(GameGenre genre, GameTheme theme)
    {
        return SalesNovelty(CountGenreThemeUses(genre, theme), "development");
    }

    internal static int SalesNovelty(int uses, string stream)
    {
        if (uses > 0) return 0;
        return 2000 + IndustryReplay.For(stream).Next(5000); // 首次使用的组合额外粉丝
    }

    public bool ShouldShowNoveltyIndicator(GameGenre genre, GameTheme theme)
    {
        return CountGenreThemeUses(genre, theme) == 0;
    }

    private static string GeneratePublishedGameName(GameGenre genre, GameTheme theme) => GameTitles.Generate(theme, IndustryReplay.For("publisher-titles"));
}
