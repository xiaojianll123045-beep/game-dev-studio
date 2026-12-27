using System;
using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <summary>
/// AI竞争对手工作室
/// </summary>
public partial class AIStudio
{
    private string _name;
    private int _foundedMonth;
    private bool _lookupIdentityObserved;
    internal static int LookupIdentityVersion;

    internal void ObserveLookupIdentity() => _lookupIdentityObserved = true;

    public string Name
    {
        get => _name;
        set
        {
            if (_lookupIdentityObserved && _name != value)
                System.Threading.Interlocked.Increment(ref LookupIdentityVersion);
            _name = value;
        }
    }
    public int FoundedMonth
    {
        get => _foundedMonth;
        set
        {
            if (_lookupIdentityObserved && _foundedMonth != value)
                System.Threading.Interlocked.Increment(ref LookupIdentityVersion);
            _foundedMonth = value;
        }
    }
    public int Reputation { get; set; } = 50;               // 声誉 0~100
    public float Money { get; set; } = 1000000f;
    public int EmployeeCount
    {
        get => employeeCount;
        set
        {
            if (value < employeeCount) Payroll?.Trim(Math.Max(0, value));
            employeeCount = value;
        }
    }

    public int PriceWarReleasesLeft { get; set; }

    // 科技水平

    // 已发售游戏
    public List<AIGameRelease> Releases { get; set; } = new();

    // 粉丝与IP
    public int Fans { get; set; }
    public int IPCount => CountTitleIps(Services.GameManager);

    internal int CountTitleIps(GameManager manager) =>
        Releases.Where(r => !string.IsNullOrWhiteSpace(r.Franchise)).Select(r => r.Franchise).Distinct(StringComparer.Ordinal).Count() +
        Releases.Where(r => string.IsNullOrWhiteSpace(r.Franchise))
            .Select(r => manager?.ResolveGameClassification(this, r) ?? new WorldAnnualGameClassification(r.Genre, r.Theme, null))
            .Where(classification => classification.Genre.HasValue && classification.Theme.HasValue)
            .GroupBy(classification => (classification.Genre, classification.Theme)).Count(g => g.Count() >= 2);

    // 是否购买了玩家的引擎
    public bool HasPlayerEngine { get; set; }
    public bool IsAcquired { get; set; }
    public bool FundedByPlayer { get; set; }              // 被玩家独立基金资助
    public int FundedMonth { get; set; }                   // 被资助月份

    // ══════ AI 策略 ══════
    public AIStrategy Strategy { get; set; } = AIStrategy.Balanced;

    // ══════ 股市 ══════
    public bool IsListed { get; set; }
    public float SharePrice { get => Audited && IsListed && SharesOutstanding > 0 ? CashManager.TierOneQuote(this) : RawSharePrice; set => RawSharePrice = value; }
    internal const int InitialCapitalShares = 10000;
    public int SharesOutstanding { get; set; } = InitialCapitalShares;
    public float MarketCap => Audited && !IsListed ? CashManager.PrivateTierOneValue(this) : MarketCapAtQuote(SharePrice);
    internal float MarketCapAtQuote(float quote) => Audited ? AtLeast((double)quote * SharesOutstanding) : quote * SharesOutstanding;
    public float LastQuarterProfit { get; set; }
    public float LastQuarterRevenue { get; set; }
    public float LastQuarterExpense { get; set; }
    public float ExpectedProfit { get; set; }      // 分析师预期（业绩是否超预期）
    public float DividendRate { get; set; }         // 0~1，分红比例
    public int BankruptcyCounter { get; set; }     // 季末现金为负的连续季度数
    public float TradingVolume { get; set; }       // 本季度交易量

    // 股东：谁持有多少股（Key=股东名，Value=股数），StudioShares.Public=市场流通，StudioShares.Founder=创始团队
    public Dictionary<string, int> Shareholders { get; set; } = new();

    // 该工作室持有的其他公司股份（Key=公司名，Value=股数）
    public Dictionary<string, int> Portfolio { get; set; } = new();
    // 股价历史（最近 36 个月）
    public List<(int month, float price)> PriceHistory { get; set; } = new();

    internal long LastWorkSerial { get; set; }

    public struct AIGameRelease
    {
        internal RivalGameProduction Production;
        internal int CommandReleaseNotBefore;
        public string Name;
        public string Franchise;
        public float Score;
        public int Sales;
        public int ReleaseMonth;
        public GameGenre Genre;
        public GameTheme Theme;
        public int EngineSlot;
        public float RoyaltyRate;
        // Pending production choices. The bounded industry archive owns shipped designs and their credits.
        internal long WorkSerial;
        internal double? ProductionCost;
        internal F04RivalLaunch F04Launch;
        internal double F19DeliveryCredit;
        internal int ModuleMask;
        internal IndustryInfluenceCredit InfluenceCredit;
        public IndustryRivalCultureReceipt CultureMarketReceipt;
        internal IndustryStudioDistribution Distribution;
        internal StudioTitleSales MarketSales;
        internal F07EngineDeal ExternalEngine;
        internal int SignedEngineGeneration;
        internal string MiddlewareId;
        internal SortedDictionary<string, double> SoftwareImplementations;
        internal GameTradeInventory TradeBeforeRelease;
        internal EngineExport B02DesktopBuild;
    }
}

/// <summary>
/// 竞争对手与市场动态管理器
/// </summary>
public partial class CompetitorAI : Node
{
    public List<AIStudio> Studios { get; private set; } = new();
    private int _gameMonth;

    // 即将发布的AI游戏（档期）
    public List<(AIStudio studio, AIStudio.AIGameRelease game, int monthsUntil)> UpcomingReleases { get; private set; } = new();

    // ══════ 新闻播报 ══════
    public struct NewsItem
    {
        public int Month;
        public string Emoji;
        public string Headline;
        public string Detail;
        public Color Color;
    }
    internal static string NewsDate(int month) => NewsDate(month, Services.GameManager?.CampaignStartYear ?? StudioCalendar.NewStartYear);
    internal static string NewsDate(int month, int startYear) => $"{new StudioCalendar(0, 0, startYear).YearAt(month):D4}.{(month % 12 + 12) % 12 + 1:D2}";

    private static readonly System.Text.RegularExpressions.Regex LegacyReleaseDate = new(
        @"(?<zh>预计 )(?<month>[0-9]+) 月发售$|(?<en>Est\. Month )(?<month>[0-9]+)$");

    internal static string RepairLegacySniperName(string text, string studio)
    {
        if (text == null) return string.Empty;
        return text.Replace("{0}狙击作{1}{3}", $"{studio}狙击作")
            .Replace("{0} Sniper {1}{3}", $"{studio} Sniper");
    }

    private static string StripNewsIcon(string headline, string icon)
    {
        string text = (headline ?? string.Empty).TrimStart();
        if (string.IsNullOrEmpty(icon)) return text;
        while (text.StartsWith(icon, StringComparison.Ordinal)) text = text[icon.Length..].TrimStart(' ', '\uFE0F');
        return text;
    }

    internal static string NewsHeadline(NewsItem item, bool includeIcon = true)
    {
        string text = StripNewsIcon(item.Headline, item.Emoji);
        if (item.Emoji == "🎮")
        {
            foreach (var (separator, closing) in new[] { (" 发售《", "》"), (" Releases ", "") })
            {
                int split = text.IndexOf(separator, StringComparison.Ordinal);
                if (split < 0 || !text.EndsWith(closing, StringComparison.Ordinal)) continue;
                string studio = text[..split];
                int titleStart = split + separator.Length;
                string title = text[titleStart..(text.Length - closing.Length)];
                text = text[..titleStart] + GameTitles.RepairLegacy(title, studio) + closing;
                break;
            }
        }
        return includeIcon && !string.IsNullOrEmpty(item.Emoji) ? $"{item.Emoji} {text}" : text;
    }

    internal static string NewsDetail(NewsItem item, int startYear)
    {
        string text = item.Detail ?? string.Empty;
        string headline = StripNewsIcon(item.Headline, item.Emoji);
        bool chinese = headline.EndsWith(" 公布新游戏计划", StringComparison.Ordinal);
        string suffix = chinese ? " 公布新游戏计划" : Loc.Inline(" Announces New Game");
        if (!headline.EndsWith(suffix, StringComparison.Ordinal)) return text;
        string studio = headline[..^suffix.Length];
        text = RepairLegacySniperName(text, studio);
        string opening = chinese ? "《" : "";
        string closing = chinese ? "》" : "  ";
        if (text.StartsWith(opening, StringComparison.Ordinal))
        {
            int end = text.IndexOf(closing, StringComparison.Ordinal);
            if (end >= opening.Length)
                text = opening + GameTitles.RepairLegacy(text[opening.Length..end], studio) + text[end..];
        }
        var match = LegacyReleaseDate.Match(text);
        if (!match.Success || !int.TryParse(match.Groups["month"].Value, out int releaseMonth) || releaseMonth > 120000)
            return text;
        string date = NewsDate(releaseMonth, startYear);
        return text[..match.Index] + (chinese ? $"预计 {date} 发售" : Loc.InlineFormat($"Est. release {date}"));
    }

    private sealed record SavedNews(int Month, string Emoji, string Headline, string Detail, string Color);

    internal string SerializeNews() => JsonSerializer.Serialize(NewsFeed.Select(item =>
        new SavedNews(item.Month, item.Emoji, item.Headline, item.Detail, item.Color.ToHtml())));

    internal static List<NewsItem> ReadNews(JsonElement root)
    {
        var news = new List<NewsItem>();
        if (!root.TryGetProperty("rivalNews", out var data)) return news;
        foreach (var item in data.EnumerateArray())
        {
            var saved = item.Deserialize<SavedNews>();
            if (saved?.Headline == null || saved.Color == null || !Color.HtmlIsValid(saved.Color) || saved.Month < 0)
                throw new JsonException("Invalid news item");
            news.Add(new NewsItem { Month = saved.Month, Emoji = saved.Emoji, Headline = saved.Headline,
                Detail = saved.Detail, Color = new Color(saved.Color) });
        }
        return news;
    }

    internal void RestoreNews(JsonElement root) => NewsFeed = ReadNews(root);

    public List<NewsItem> NewsFeed { get; private set; } = new();
    public int MaxNews = 10000;

    // ══════ 市场情绪 ══════
    public float MarketSentiment { get; set; } = 1.0f; // 1.0=中性，>1牛市，<1熊市
    private float _sentimentBase = 1.0f;
    private int _sentimentPhase = 0; // 当前牛熊阶段
    public string MarketPhase => _sentimentBase > 1.2f ? $"{Loc.Tr("ui.market_phase_bull")}" : _sentimentBase > 1.05f ? $"{Loc.Tr("ui.market_phase_rise")}" : _sentimentBase > 0.95f ? $"{Loc.Tr("ui.market_phase_stable")}" : _sentimentBase > 0.8f ? $"{Loc.Tr("ui.market_phase_fall")}" : $"{Loc.Tr("ui.market_phase_bear")}";

    private static List<string> _namePrefixes;
    private static int _loadedLang = -1;

    private static string[] GetNameSuffixes()
    {
        return Loc.SplitLocaleList(Loc.Tr("compname.suffixes"));
    }

    private TechManager _techMgr;
    private ResourceManager _res;
    private GameManager _gm;

    public override void _Ready()
    {
        _techMgr = GetNode<TechManager>("../TechManager");
        _res = GetNode<ResourceManager>("../ResourceManager");
        _gm = GetNode<GameManager>("..");
    }

    private static void LoadNamePools()
    {
        if (_loadedLang == Loc.CurrentLang) return;
        _loadedLang = Loc.CurrentLang;
        _namePrefixes = Loc.CurrentLang == 0 ? LoadJsonArray("res://assets/公司名随机前缀_zh.json")
            : Loc.SplitLocaleList(Loc.Tr("compname.prefixes")).ToList();
    }

    private static List<string> LoadJsonArray(string path)
    {
        try
        {
            using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (file == null) return new List<string>();
            string text = file.GetAsText();
            return System.Text.Json.JsonSerializer.Deserialize<List<string>>(text) ?? new List<string>();
        }
        catch { return new List<string>(); }
    }

    private string RandomChineseName(RandomNumberGenerator rng)
    {
        LoadNamePools();
        if (Loc.ChineseNamePools)
        {
            var pfx = _namePrefixes;
            var sfx = GetNameSuffixes();
            if (pfx == null || pfx.Count == 0) return Loc.TrF("compname.fallback", rng.RandiRange(100, 999));
            int count = rng.RandiRange(1, 2);
            string name = "";
            for (int c = 0; c < count; c++)
                name += pfx[rng.RandiRange(0, pfx.Count - 1)];
            name += sfx[rng.RandiRange(0, sfx.Length - 1)];
            return name;
        }
        else
        {
            var pfx = _namePrefixes;
            var sfx = GetNameSuffixes();
            if (pfx.Count == 0) return Loc.TrF("compname.fallback", rng.RandiRange(100, 999));
            string name = pfx[rng.RandiRange(0, pfx.Count - 1)].Trim();
            if (rng.RandiRange(0, 1) == 0 && pfx.Count > 1)
                name += " " + pfx[rng.RandiRange(0, pfx.Count - 1)].Trim();
            name += " " + sfx[rng.RandiRange(0, sfx.Length - 1)];
            return name;
        }
    }

    public string GetRandomName() { using var rng = IndustryReplay.GodotStream("rival-names"); return RandomChineseName(rng); }
    public string GetRandomPersonName() { using var rng = IndustryReplay.GodotStream("person-names"); return EmployeeManager.GeneratePersonName(rng); }

    internal void InitStudios()
    {
        using var rng = IndustryReplay.GodotStream("founding-roster");
        var opening = _gm.OpeningSnapshot;
        int count = Math.Max(1, (int)Math.Ceiling(rng.RandiRange(90, 115) * (opening?.RosterScale ?? 1)));
        var usedNames = new HashSet<string>();
        for (int i = 0; i < count; i++)
        {
            string name = FoundingStudioName(i, usedNames);
            var studio = new AIStudio
            {
                Name = name,
                FoundedMonth = rng.RandiRange(-120, -1),
                Reputation = rng.RandiRange(10, 85),
                // Initial equity/working capital for the synthetic businesses, not proceeds from a fabricated back catalogue.
                Money = rng.RandiRange(50000, 8000000),
                EmployeeCount = rng.RandiRange(1, 35),
                IsListed = rng.RandiRange(0, 100) < 25,
            };
            if (opening != null)
                studio.EmployeeCount = Math.Max(1, (int)Math.Ceiling(studio.EmployeeCount * opening.RosterScale));
            studio.LastQuarterExpense = studio.EmployeeCount * 12000f;
            studio.LastQuarterProfit = -studio.LastQuarterExpense;

            // 初始挂牌也按实际股本与经营状况估值。
            if (studio.IsListed)
            {
                studio.SharesOutstanding = rng.RandiRange(3000, 25000);
                studio.SharePrice = StudioFairPrice(studio, 0, MarketSentiment);
                StudioShares.RecordClose(studio.PriceHistory, 0, studio.SharePrice);
            }
            else
            {
                studio.SharePrice = 0;
                studio.SharesOutstanding = 0;
            }

            // 初始化股东（仅上市）
            if (studio.IsListed)
            {
                // 真实分布：创始人持股15%~65%，其余归公众/机构
                float founderPct = (rng.RandiRange(10, 60)) / 100f;
                int founderShares = Mathf.Max(1, (int)(studio.SharesOutstanding * founderPct));
                int publicShares = studio.SharesOutstanding - founderShares;
                studio.Shareholders[StudioShares.Founder] = founderShares;
                if (rng.RandiRange(0, 100) < 35) // 35%有机构投资者
                {
                    int instShares = (int)(publicShares * (rng.RandiRange(20, 60) / 100f));
                    studio.Shareholders[StudioShares.Institution] = instShares;
                    studio.Shareholders[StudioShares.Public] = publicShares - instShares;
                }
                else
                    studio.Shareholders[StudioShares.Public] = publicShares;
                studio.ExpectedProfit = studio.LastQuarterProfit;
                studio.DividendRate = rng.RandiRange(0, 25) / 100f;
            }

            // Preserve the founding stream positions and the rest of the generated roster.
            foreach (var _ in TechTreeData.AllTech)
                rng.RandiRange(0, 100);
            Studios.Add(studio);
        }
    }

    /// <summary>
    /// 每月推进
    /// </summary>
    internal Godot.Collections.Dictionary RivalHookArgs(AIStudio studio, AIStudio.AIGameRelease game) => new()
    {
        ["studio"] = studio.Name ?? "", ["name"] = game.Name ?? "", ["genre"] = game.Genre.ToString(),
        ["theme"] = game.Theme.ToString(), ["month"] = _gameMonth, ["strategy"] = studio.Strategy.ToString(),
        ["cash"] = studio.Money, ["score"] = game.Score, ["sales"] = game.Sales
    };

    public void MonthlyUpdate() => MonthlyUpdate(_gameMonth + 1);

    private static Dictionary<AIStudio, int> IndexOwners(List<AIStudio> studios)
    {
        var slots = new Dictionary<AIStudio, int>(studios.Count);
        for (int i = 0; i < studios.Count; i++) slots[studios[i]] = i;
        return slots;
    }

    private static bool HasOwner(List<AIStudio> studios, Dictionary<AIStudio, int> slots, AIStudio owner) =>
        slots != null && slots.TryGetValue(owner, out int i) && (uint)i < (uint)studios.Count && ReferenceEquals(studios[i], owner)
        || studios.Contains(owner);
#if DEBUG
    internal static void CheckOwnerSlots()
    {
        var studios = Enumerable.Range(0, 1024).Select(_ => new AIStudio()).ToList();
        var slots = IndexOwners(studios);
        var removed = studios[0]; studios.RemoveAt(0); studios.Add(new AIStudio());
        if (HasOwner(studios, slots, removed) || studios.Any(s => !HasOwner(studios, slots, s))) throw new InvalidOperationException("Owner slots");
        Godot.GD.Print("OWNER SLOTS PASS moved=1023 removed=1 added=1");
    }
#endif
    internal void MonthlyUpdate(int month)
    {
#if DEBUG
        long stamp = System.Diagnostics.Stopwatch.GetTimestamp(), bytes = GC.GetAllocatedBytesForCurrentThread();
        void Mark(string stage) {
            GameManager.RivalCloseSample?.Invoke(month, stage, System.Diagnostics.Stopwatch.GetElapsedTime(stamp).TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - bytes);
            stamp = System.Diagnostics.Stopwatch.GetTimestamp(); bytes = GC.GetAllocatedBytesForCurrentThread();
        }
#endif
        ModAPI.FireHooks(ModAPI.GameHook.BeforeCompetitorUpdate, new() { ["month"] = _gameMonth });
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeCompetitorUpdate)) return;
        _gameMonth = month;
        _gm.ApplyRuntimeEngineSwitches(month);

        using var rng = new RandomNumberGenerator { Seed = IndustrySeed ^ (uint)month };

        // ── AI公司每月支出（工资+运营）──
        int pending = _gm.HasIndustryCampaign ? UpcomingReleases.Count : 0;
        Span<int> nextTitle = pending <= 128 ? stackalloc int[pending] : new int[pending];
        var payrollTitles = pending > 0 ? IndexProductionPayroll(nextTitle) : null;
        var activeTitles = UpcomingReleases.Where(r => r.monthsUntil > 0).ToLookup(r => r.studio);
        var activeResearch = _gm.F19RivalResearchLoad();
        foreach (var studio in Studios)
        {
            if (!studio.IsOperating) continue;
            studio.OpenOperatingBooks(_gm.StudioPostingMonth);
            _gm.PrepareStudioPayroll(studio);
            _gm.HouseStudioRoster(studio, month);
            float salary = studio.BillStaff(month, activeTitles[studio].Count() + activeResearch.GetValueOrDefault(IndustryStudioId(studio)));
            _gm.PostStudioStaffAccrual(studio);
            if (payrollTitles != null && payrollTitles.TryGetValue(studio, out var titles))
                AttributeProductionPayroll(studio, salary, titles, nextTitle);
            if (ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem) && !TryMigrateRivalEngine(studio, month))
                RenewEngineLicense(studio, month);
            // 资金耗尽影响声誉
            if (studio.Money < 10000 && rng.RandiRange(0, 100) < 15)
                studio.Reputation = Mathf.Max(5, studio.Reputation - rng.RandiRange(1, 5));
            // 粉丝自然衰减（每月-0.2%，多作品公司粉丝黏性高，衰减减半）
            int fanDecay = (int)(studio.Fans * 0.002f);
            fanDecay = Mathf.Max(1, fanDecay) / (studio.Releases.Count >= 5 ? 2 : 1);
            studio.Fans = Mathf.Max(0, studio.Fans - fanDecay);
        }

#if DEBUG
        Mark("Legacy.Payroll");
#endif
        // Renewals and opening migrations can invalidate a title’s frozen engine terms.
        if (_gm.HasIndustryCampaign) {
            ApplyIndustryStudioSecurities(month);
            ApplyIndustryStudioActions(month);
            foreach (var studio in OperatingStudios)
                if (_gm.CanPlanIndustryStudioActions(studio) && _gm.PopulationPublishesGames(studio.Name))
                    _gm.PlanHistoricalStudioLanguage(studio, month);
        }
#if DEBUG
        Mark("Legacy.Actions");
#endif
        OpenStudioPorts(month);
        EnsureScheduledWorkIds();
        var shelf = ClassifyStudioSalesShelf(FreezeStudioSalesShelf(month));
        AdvanceStudioSales(month, shelf);
#if DEBUG
        Mark("Legacy.Sales");
#endif
        var dev = _gm.GetNodeOrNull<GameDevManager>("GameDevManager");
        // Freeze crew allocations before titles ship and leave the queue.
        var titleSeats = UpcomingReleases.Where(r => r.monthsUntil > 0).GroupBy(r => r.studio).ToDictionary(g => g.Key,
            g => g.Select((r, index) => (r.game.WorkSerial, index)).ToDictionary(row => row.WorkSerial, row => row.index));
        // ── 处理即将发布 ──
        var ownerSlots = UpcomingReleases.Count >= 32 ? IndexOwners(Studios) : null;
        for (int i = UpcomingReleases.Count - 1; i >= 0; i--)
        {
            var info = UpcomingReleases[i];
            // A signed title from before roster migration retains its delivery terms and owner.
            // The normal species gate still applies to every new production decision.
            var oldContracts = _gm.HasIndustryCampaign ? _gm.LegacyProductionContracts : null;
            string signedId = oldContracts?.Count > 0 ? GetRivalWorkId(info.studio,info.game) : null;
            bool legacySigned = signedId != null && oldContracts.Contains(signedId);
            if (!info.studio.IsOperating || !HasOwner(Studios, ownerSlots, info.studio) ||
                !_gm.PopulationPublishesGames(info.studio.Name) && !legacySigned)
            {
                TraceRivalGame("production_owner_removed");
                _gm.F05CancelLaunch(info.studio, info.game, platformMissed: false);
                UpcomingReleases.RemoveAt(i);
                continue;
            }
            bool partnerWork = dev?.F17PortfolioTitle(info.studio.Name, info.game.WorkSerial) != null;
            bool canAdvance = info.monthsUntil > 0 &&
                (!partnerWork || !_gm.CourtFrozen(info.studio.Name) && _gm.CompetitorGameStaff(info.studio) > 0) &&
                _gm.AdvanceSubsidiaryTitle(info.studio,info.game);
            bool advanced = false;
            if (canAdvance && (info.game.ExternalEngine?.Terms?.Model != EngineBizModel.Subscription ||
                B07EnsureRivalGameEngine(info.studio, ref info.game, month, B07RivalGameSeats(info.studio, titleSeats[info.studio].Count), true)))
            {
                var seats = titleSeats[info.studio];
                double delivery = _gm.F19RivalGameDelivery(info.studio, seats[info.game.WorkSerial], seats.Count);
                if (info.game.Production is { } production && _gm.HasIndustryCampaign)
                {
                    var labor = _gm.RivalGameLabor(info.studio, seats.Count);
                    double capacity = labor.Capacity * delivery;
                    var next = production.Advance(month, labor.Workers, capacity, labor.Defects);
                    advanced = next.LastMonth != production.LastMonth;
                    info.game.Production = next;
                    double remaining = next.RequiredWork - next.FinishedWork;
                    info.monthsUntil = remaining <= 1e-9 ? 0 : capacity <= 0 ? info.monthsUntil :
                        (int)Math.Clamp(Math.Ceiling(remaining / (capacity * (1 - FixF23DecisionRules.Current.QualityWorkShare))), 1, 24);
                    if (info.game.Distribution?.F05Launch == null)
                        info.game.ReleaseMonth = Math.Max(month + info.monthsUntil, info.game.CommandReleaseNotBefore);
                }
                else
                {
                    info.game.F19DeliveryCredit += delivery;
                    if (info.game.F19DeliveryCredit >= 1 - 1e-9)
                    {
                        advanced = true;
                        info.monthsUntil--;
                        info.game.F19DeliveryCredit = Math.Max(0, info.game.F19DeliveryCredit - 1);
                    }
                }
            }
            if (!advanced && info.monthsUntil > 0) TraceRivalGame("production_stalled");
            if (advanced)
            {
                TraceRivalGame("production_advanced");
                if (info.monthsUntil == 0) TraceRivalGame("build_finished");
#if DEBUG
                var observedWork = GetRivalWorkId(info.studio, info.game);
                if (GameDevManager.ObserveLaunchMediaFor(observedWork))
                {
                    int lead = _gm.MaxGameMediaLead;
                    Godot.GD.Print("ECO_MEDIA_ADVANCE ", System.Text.Json.JsonSerializer.Serialize(new
                    {
                        work = observedWork, month, eta = info.monthsUntil, maxLead = lead,
                        purchaseWindow = info.monthsUntil > 0 && info.monthsUntil <= lead,
                        purchaseCallerAvailable = dev != null
                    }));
                }
#endif
                if (info.monthsUntil > 0 && info.monthsUntil <= _gm.MaxGameMediaLead)
                    info.game.TradeBeforeRelease = dev?.PrepareStudioLaunchMedia(info.studio, info.game, info.monthsUntil);
            }
            dev?.F17UpdateProduction(info.studio, info.game, info.monthsUntil, advanced);
            if (info.monthsUntil <= 0 && info.game.Distribution?.F05Launch == null &&
                B07ShipScheduledGame(ref info, month, shelf, legacySigned).HasValue)
            {
                if (signedId!=null) oldContracts.Remove(signedId);
                UpcomingReleases.RemoveAt(i);
            }
            else
            {
                UpcomingReleases[i] = info;
            }
        }

#if DEBUG
        Mark("Legacy.Production");
#endif
        if (!_gm.HasIndustryCampaign) PlanLegacyStudioActions(month);

        // ── 传奇遗产引来的关注 ──
        if (_gm.HasLegendaryLegacy && _gameMonth % 6 == 0 && rng.RandiRange(0, 100) < 40)
        {
            PushNews("🏆", Loc.Tr("news.legend_industry_title"),
                Loc.Tr("news.legend_industry_detail"),
                new Color(1f, 0.85f, 0.1f));
        }

#if DEBUG
        Mark("Legacy.Planning");
#endif
        // ── 季度财报 + 股市模拟 ──
        if (_gameMonth % 3 == 0)
        {
            // 市场情绪漂移（缓慢随机游走）
            float previousSentiment = _sentimentBase;
            _sentimentPhase++;
            _sentimentBase += rng.RandiRange(-3, 3) / 100f;
            _sentimentBase = Mathf.Clamp(_sentimentBase + (float)Mathf.Sin(_sentimentPhase * 0.3f) * 0.005f, 0.75f, 1.3f);
            MarketSentiment = _sentimentBase + rng.RandiRange(-3, 3) / 100f; // 日内波动

            // 牛市/熊市转向时发新闻
            bool rising = previousSentiment <= 1.05f && _sentimentBase > 1.05f;
            bool falling = previousSentiment >= 0.95f && _sentimentBase < 0.95f;
            if ((rising || falling) && ConfirmListedMarketDirection(_gameMonth, rising))
            {
                string direction = Loc.Tr(rising ? "news.bull_come" : "news.bear_come");
                PushNews(rising ? "🐂" : "🐻", direction,
                    $"Sentiment {_sentimentBase:P0}  {(rising ? Loc.Tr("news.sentiment_high") : Loc.Tr("news.sentiment_low"))}",
                    rising ? new Color(0.9f, 0.2f, 0.1f) : new Color(0.3f, 0.4f, 0.9f));
            }

            var dividendReceipts = new Dictionary<AIStudio, double>();
            var holders = DividendHolders();
            var payouts = new List<(AIStudio Owner, AIStudio Issuer, float Amount)>();
            foreach (var studio in Studios)
            {
                if (!studio.IsOperating) continue;

                // ── 计算本季度真实财务 ──
                // 销售按实际发售月份入账。
                float qRevenue = (float)studio.DelistedNet(_gameMonth - 3, _gameMonth);
                // Kernel delivery closes after the rival tick. Use the last three completed months.
                qRevenue += _gm.EcoVendorQuarterRevenue(studio.Name, _gameMonth - 1);
                foreach (var r in studio.Releases) qRevenue += (float)StudioGameReceipts(r, _gameMonth - 3, _gameMonth);
                float qExpense = studio.CloseStaffQuarter() + studio.QuarterLicenseExpense;
                studio.QuarterLicenseExpense = 0;
                float qProfit = qRevenue - qExpense;
                studio.LastQuarterRevenue = qRevenue;
                studio.LastQuarterExpense = qExpense;
                studio.LastQuarterProfit = qProfit;

                if (!_gm.HasIndustryCampaign && !studio.MarketRecord.Delisted &&
                    (studio.IsListed ? studio.Money < studio.MonthlyStaffCost : studio.Shareholders.Count == 0) &&
                    rng.RandiRange(0, 100) < 10)
                    _gm.FileStudioIssue(studio, 0, studio.IsListed ? studio.DividendRate : rng.RandiRange(0, 25) / 100f, qProfit);

                if (!studio.IsListed || studio.SharesOutstanding <= 0) continue;

                float oldPrice = studio.SharePrice;
                float fair = StudioFairPrice(studio, _gameMonth, MarketSentiment);
                studio.SharePrice = QuarterlyQuote(oldPrice, fair);
                studio.TradingVolume = 0;
                bool beatEstimate = qProfit > studio.ExpectedProfit;
                studio.ExpectedProfit = studio.ExpectedProfit * 0.6f + qProfit * 0.4f;
                float dividend = 0;
                if (qProfit > 0 && studio.DividendRate > 0 && rng.RandiRange(0, 100) < 60)
                    dividend = PayStudioDividend(studio, dividendReceipts, payouts, holders);

                // ── 重大波动新闻 ──
                float pctChange = oldPrice > 0 ? (studio.SharePrice - oldPrice) / oldPrice * 100 : 0;
                if (Mathf.Abs(pctChange) > 15)
                {
                    string dir = pctChange > 0 ? Loc.Tr("news.price_surge") : Loc.Tr("news.price_plunge");
                    PushNews(pctChange > 0 ? "🚀" : "💥",
                        Loc.TrF("news.price_dir", dir) + $" {studio.Name} {pctChange:F0}%",
                        Loc.TrF("comp.quarter_valuation", oldPrice, studio.SharePrice, qProfit, fair, dividend),
                        pctChange > 0 ? new Color(0.3f, 0.9f, 0.3f) : new Color(0.9f, 0.25f, 0.2f));
                }
                // 财报新闻（不带股价大波动的）
                else if (Mathf.Abs(qProfit) > 200000)
                {
                    string prefix = qProfit > 0 ? "📊" : "📉";
                    PushNews(prefix, $"{studio.Name} {Loc.Tr("news.quarterly")}",
                        Loc.TrF("news.quarterly_detail", qRevenue, qProfit, beatEstimate ? Loc.Tr("news.beat_expect") : ""),
                        qProfit > 0 ? new Color(0.4f, 0.7f, 0.4f) : new Color(0.5f, 0.4f, 0.3f));
                }
            }

            // Settle cross-holdings together so issuer iteration order cannot affect a peer’s valuation.
            foreach (var (owner, amount) in dividendReceipts) owner.Money += (float)amount;
            foreach (var payout in payouts) payout.Owner.PostCash(payout.Amount, StudioCashKind.Dividend, payout.Issuer.Name);

            // ── 公司间互相买卖股份 ──
            ReviewCompanyMarket();
            if (_gm.HasIndustryCampaign) ModAPI.FireHooks(ModAPI.GameHook.AfterCompetitorUpdate);
            else SimulateInterCompanyTrading(rng);
        }
#if DEBUG
        Mark("Legacy.Quarter");
#endif
        foreach (var studio in OperatingStudios.Where(s => s.IsListed))
            StudioShares.RecordClose(studio.PriceHistory, _gameMonth, studio.SharePrice);
        CompanyMarketChanged?.Invoke();

#if DEBUG
        Mark("Legacy.Market");
#endif
        _gm.RunTalentAiPoaching();
    }

    private bool ConfirmListedMarketDirection(int month, bool rising)
    {
        if (month < 6) return false;
        int basis = month - 6;
        var traded = Studios.Where(s => s.CashCompany?.CashBook != null).SelectMany(s => s.CashCompany.CashBook.Vouchers)
            .Where(v => v.Kind == StudioCashKind.EquityTrade && v.Amount != 0 && v.Month >= basis && v.Month < month)
            .ToLookup(v => v.Source, v => v.Month, StringComparer.Ordinal);
        var eligible = OperatingStudios.Where(s => s.IsListed && s.SharesOutstanding > 0 &&
            (_gm.HasIndustryCampaign ? traded[s.Name].Any(m => m < month - 3) && traded[s.Name].Any(m => m >= month - 3) : s.TradingVolume > 0))
            .Select(s => (Start: s.PriceHistory.FindLast(q => q.month <= basis).price,
                End: s.PriceHistory.FindLast(q => q.month < month).price)).Where(q => q.Start > 0 && q.End > 0).ToArray();
        if (eligible.Length < 2) return false;
        double market = eligible.Average(q => q.End / (double)q.Start);
        return rising ? market > 1.05 : market < .95;
    }

    private void PlanLegacyStudioActions(int month)
    {
        // ── 自适应AI：安排新游戏 ──
        using var planningRandom = new RandomNumberGenerator { Seed = IndustrySeed ^ 0xa982f31e15b2d15dUL ^ (uint)month };
        AllocateStudioStrategies(planningRandom);
        if (planningRandom.RandiRange(0, 3) == 0)
        {
            var eligibility = new StudioTitleEligibility(_gm);
            if (!eligibility.CanSelectConcept) return;
            var intelligence = FreezeLegacyStudioTitleIntelligence(month);
            var usedTitles = Studios.SelectMany(studio => studio.Releases.Select(game => game.Name))
                .Concat(UpcomingReleases.Select(release => release.game.Name)).ToHashSet(StringComparer.Ordinal);
            foreach (var studio in Studios)
            {
                if (!studio.IsOperating || !_gm.PopulationPublishesGames(studio.Name)) continue;
                if (_gm.EcoReserveDeliveryTeam(studio)) continue;
                if (planningRandom.RandiRange(0, 100) > 25) continue;

                CheckEnginePurchase(studio);

                var game = new AIStudio.AIGameRelease { WorkSerial = ReserveWorkSerial(studio), ProductionCost = 0 };
                int devMonths = planningRandom.RandiRange(3, 12);

                var counts = studio.Strategy == AIStrategy.NicheHunter ? BuildNicheCounts() : null;
                if (!eligibility.TrySelectConcept(planningRandom, studio.Strategy, intelligence.PlayerGenre, counts,
                    ref game, ref devMonths, out var drawnGenre)) continue;
                if (IndependentStudio(studio))
                {
                    game.InfluenceCredit = eligibility.SelectModules(IndustryStudioId(studio), studio.Strategy,
                        planningRandom, intelligence.PlayerDesigns, intelligence.RivalDesigns, ref game,
                        intelligence.PromotedMarkets, drawnGenre);
                    if (game.InfluenceCredit is { } credit)
                    {
                        bool recombined = (game.ModuleMask & ~credit.Source.ModuleMask) != 0;
                        devMonths = recombined ? devMonths + 1 : Math.Max(2, devMonths - 1);
                    }
                }
                var titleRandom = new Random((int)planningRandom.Randi());
                game.Name = _gm.CourtSequel(studio,game.Genre,game.Theme,month);
                if (game.Name == null || !usedTitles.Add(game.Name))
                    game.Name = GameTitles.Unique(game.Theme, usedTitles, titleRandom);
                if (GameplayInterceptors.Listening("rival.game_duration"))
                {
                    int original = devMonths;
                    devMonths = (int)GameplayInterceptors.Number("rival.game_duration", RivalHookArgs(studio, game), () => original, 2, 24);
                }
                int baseMonths = devMonths;
                var distribution = _gm.PlanStudioDistribution(studio, month);
                devMonths += GameManager.F05StudioEngineering(distribution?.Model);
                if (!_gm.FundCompetitorTitle(studio, ref game, devMonths)) {
                    if (devMonths == baseMonths || !_gm.FundCompetitorTitle(studio, ref game, baseMonths)) continue;
                    devMonths = baseMonths;
                    distribution = null;
                }
                game.ReleaseMonth = _gameMonth + devMonths;

                float baseScore = studio.Reputation * 0.5f + planningRandom.RandiRange(20, 40);
                // 开发周期影响质量：低于 6 个月有惩罚
                if (baseMonths < 6) baseScore -= (6 - baseMonths) * 4f;
                game.Distribution = _gm.SignStudioPlatformSdk(studio, distribution);
                if (_gm.HasIndustryCampaign)
                    game.B02DesktopBuild = _gm.B02RivalDesktopBuild(studio, studio.License?.EngineSlot ?? -1);
                if (game.Distribution?.Model?.SystemId == null) {
                    game.EngineSlot = studio.License?.EngineSlot ?? -1;
                    game.RoyaltyRate = studio.License?.Royalty ?? 0;
                } else {
                    game.EngineSlot = -1;
                }
                if (game.EngineSlot >= 0)
                    baseScore += EngineQualityBonus(studio.License);
                if (studio.Strategy == AIStrategy.Aggressive) baseScore += 5; // 狙击加成
                if (studio.Strategy == AIStrategy.NicheHunter) baseScore += 8; // 蓝海红利
                // 狙击者如果声誉太低也做不出像样的狙击作
                if (studio.Strategy == AIStrategy.Aggressive && studio.Reputation < 40)
                    baseScore = Mathf.Min(baseScore, 50);
                game.Score = Mathf.Clamp(baseScore, 20, 95);
                _gm.SignRivalSoftwareImplementation(studio, ref game);

                game.F04Launch = _gm.FinanceAnnouncedGame(studio, game, month);
                UpcomingReleases.Add((studio, game, devMonths));
                PushNews("🎮", Loc.TrF("news.announce_title", studio.Name),
                    Loc.TrF("news.announce_detail", game.Name, game.Genre.Name(), game.Theme.Name(), NewsDate(_gm.GameMonth + devMonths, _gm.CampaignStartYear)) +
                    (game.Distribution?.Model == null ? "" : "\n" + _gm.StudioPlatformSummary(game.Distribution)),
                    studio.Strategy == AIStrategy.Aggressive ? new Color(1f, 0.4f, 0.3f) :
                    studio.Strategy == AIStrategy.Copycat ? new Color(0.9f, 0.5f, 0.2f) :
                    new Color(0.4f, 0.7f, 1f));
            }
        }
    }

    private StudioTitleInputs FreezeLegacyStudioTitleIntelligence(int month)
    {
        var inputs = new StudioTitleInputs();
        CompetitorGameReleaseReport latest = null;
        foreach (var report in _gm.ObserveCompetitorGameReleases(month, issuer: 0))
        {
            inputs.AddObservedReport(report);
            if (latest == null || report.ReleaseMonth > latest.ReleaseMonth || report.ReleaseMonth == latest.ReleaseMonth &&
                StringComparer.Ordinal.Compare(report.WorkId, latest.WorkId) > 0) latest = report;
        }
        inputs.PlayerGenre = latest?.Genre;
        foreach (var release in _industry.Releases)
            if (release.Work.ReleaseMonth <= month) inputs.AddRivalDesign(release);
        foreach (var market in _industry.PromotedMarkets(month)) inputs.AddPromotedMarket(market);
        return inputs;
    }

    private bool AdoptsOpenWorld(AIStudio.AIGameRelease game, int month)
    {
        if ((game.ModuleMask & DesignBlueprint.LargeMaps) == 0 ||
            game.InfluenceCredit is not { ModuleId: DesignBlueprint.LargeMaps, Source: { } source } ||
            source.StudioId != IndustryInfluence.PlayerStudioId) return false;
        // The large-map module alone does not establish an open-world mechanic.
        return _gm.ObserveCompetitorGameReleases(month, issuer: 0).Any(report =>
            report.WorkId == source.WorkId && report.ReleaseMonth == source.ReleaseMonth &&
            (report.Modules & DesignBlueprint.LargeMaps) != 0 && report.OpenWorldAvailable.HasValue);
    }

    private AIStudio.AIGameRelease? ShipScheduledGame((AIStudio studio, AIStudio.AIGameRelease game, int monthsUntil) info,
        int month, ILookup<GameGenre, StudioShelfEntry> shelf = null, bool legacySigned = false, Func<bool> acceptDelivery = null) =>
        B07ShipScheduledGame(ref info, month, shelf, legacySigned, acceptDelivery);

    private AIStudio.AIGameRelease? B07ShipScheduledGame(ref (AIStudio studio, AIStudio.AIGameRelease game, int monthsUntil) pending,
        int month, ILookup<GameGenre, StudioShelfEntry> shelf = null, bool legacySigned = false, Func<bool> acceptDelivery = null)
    {
        if (month < pending.game.CommandReleaseNotBefore) return null;
        TraceRivalGame("ship_attempt");
        if (!B07EnsureRivalGameEngine(pending.studio, ref pending.game, month, 1, true)) { TraceRivalGame("ship_engine_blocked"); return null; }
        var info = pending;
        var model = info.game.Distribution?.Model;
        var target = _gm.StudioSalesTarget(model);
        if (model != null && target == null && !legacySigned) { TraceRivalGame("ship_target_missing"); return null; }
        var production = info.game.Production;
        if (production != null) info.game.Score = production.Review(info.game);
        if (!_gm.TryF05CertifyStudioBuild(info.studio, info.game, target, month, out var certificate)) { TraceRivalGame("ship_certification_blocked"); return null; }
        info.game.ReleaseMonth = month;
        info.game.Sales = 0;
        var terms = new StudioTitleSales {
            DevelopmentCost = (long)Math.Max(0, info.game.ProductionCost ?? 0),
            F04Launch = info.game.F04Launch,
            OpenWorld = AdoptsOpenWorld(info.game, month),
            Modules = info.game.ModuleMask, Position = RivalPosition(info.game.ModuleMask, info.game.InfluenceCredit),
            Target = target, B02RecordedBuild = !legacySigned, B02DesktopBuild = info.game.B02DesktopBuild ??
                (!legacySigned && _gm.HasIndustryCampaign && target == null ? _gm.B02RivalDesktopBuild(info.studio, info.game.EngineSlot) : null),
            F05Certificate = certificate, EngineSlot = info.game.EngineSlot, ExternalEngine = info.game.ExternalEngine,
            SignedEngineGeneration = info.game.SignedEngineGeneration, MiddlewareId = info.game.MiddlewareId,
            RoyaltyRate = info.game.RoyaltyRate
        };
        var development = _gm.GetNodeOrNull<GameDevManager>("GameDevManager");
        terms.FreeToPlay = StudioGameSeller.PlansFreeTitle(_gm, info.studio, info.game);
        info.game.MarketSales = terms;
        var seller = new StudioGameSeller(_gm, this, info.studio, info.game, shelf);
        if (target != null && (certificate != null || info.game.Distribution.F05SupportThrough >= 0) &&
            !_gm.EnsureStudioPlatformSdk(info.studio, _gm.CurrentModelSdkTarget(target))) { TraceRivalGame("ship_sdk_blocked"); return null; }
        if (!legacySigned)
        {
            var build = seller.Product(preparing: true);
            string reviewBlock = _gm.FixF02PrepareGame(build, info.studio);
            if (production != null && build.BugCount < production.B07DefectCount)
            {
                production = production with { Defects = build.BugCount };
                pending.game.Production = info.game.Production = production;
                info.game.Score = production.Review(pending.game);
                if (!_gm.TryF05CertifyStudioBuild(info.studio, info.game, target, month, out certificate)) { TraceRivalGame("ship_recertification_blocked"); return null; }
                terms.F05Certificate = certificate;
                seller.Game = info.game;
            }
            if (reviewBlock != null) { TraceRivalGame("ship_publication_blocked"); return null; }
        }
        if (acceptDelivery?.Invoke() == false) { TraceRivalGame("ship_contract_blocked"); return null; }
        terms.B07ShippedDefects = production?.B07DefectCount ?? 0;
        terms.F17Promotion = (development?.F17PrepareLaunch(info.studio, info.game) ?? 0) +
            _gm.B10PrepareAcquiredGameLaunch(info.studio, info.game.WorkSerial);
        seller.Open(legacySigned);
        TraceRivalGame(terms.AwaitingMarketOpen ? "shipped_market_deferred" : "shipped");
        info.game = seller.Game;
        _gm.RecordRivalSoftwareShipment(info.studio, info.game);
        info.game.SoftwareImplementations = null;
        info.game.TradeBeforeRelease = null;
        var shipped = info.game;
        shipped.Production = null;
        shipped.InfluenceCredit = null;
        shipped.ModuleMask = 0;
        info.studio.Releases.Add(shipped);
        info.studio.Fans += info.game.Sales / 50;
        _gm.ObserveStudioRelease(info.studio, shipped);
        development?.F17RecordLaunch(info.studio, shipped);
        info.studio.Reputation = (int)Mathf.Clamp(info.studio.Reputation + (info.game.Score - 50) * 0.3f, 10, 100);
        int scoreI = (int)info.game.Score;
        string grade = scoreI >= 90 ? "🔥" : scoreI >= 75 ? "👍" : "👎";
        PushNews("🎮", Loc.TrF("news.release_title", info.studio.Name, info.game.Name),
            $"{info.game.Genre.Name()}×{info.game.Theme.Name()}  " + Loc.TrF("news.release_detail", info.game.Score, grade, FormatSales(info.game.Sales)) +
                (info.game.CultureMarketReceipt is { } receipt ? "\n" + Loc.TrF("industry.culture_market.rival",
                    string.Join(", ", receipt.Market.Sources.Select(s => s.Title)), receipt.Market.Factor, receipt.BaseUnits, receipt.ExpandedUnits) : ""),
            info.game.Score >= 80 ? new Color(0.3f, 0.8f, 0.4f) : new Color(0.8f, 0.8f, 0.3f));

        // ── 玩家资助的工作室发布游戏 → 生态反馈 ──
        if (info.studio.FundedByPlayer && month - info.studio.FundedMonth >= 4 && month - info.studio.FundedMonth <= 14)
        {
            var resMgr = _gm.GetNodeOrNull<ResourceManager>("ResourceManager");
            if (info.game.Score >= 75)
                resMgr?.ShowEcoSuccess(info.studio.Name, info.game.Name, info.game.Score);
            else if (info.game.Score < 50)
                resMgr?.ShowEcoFailure(info.studio.Name);
            info.studio.FundedByPlayer = false;
        }

        RecordInfluenceRelease(info.studio, info.game);
        return shipped;
    }

    // Cash plus the earnings value of the last twelve months' releases after annual payroll and rent.
    // The multiple reflects reputation and sentiment. The market quote is never an input to fair value.
    internal static float StudioFairPrice(AIStudio studio, int month, float sentiment) =>
        QuoteStudioPrice(studio, month, sentiment, studio.SharesOutstanding);

    private static float QuoteStudioPrice(AIStudio studio, int month, float sentiment, int shares)
    {
        double receipts = studio.DelistedNet(month - 12, month) + studio.Releases.Sum(r => StudioGameReceipts(r, month - 12, month));
        double earnings = Math.Max(0, receipts - studio.EmployeeCount * 48000d);
        double multiple = (8 + studio.Reputation * 0.15) * (0.5 + sentiment * 0.5);
        return (float)Math.Max(3, (studio.Money + earnings * multiple) / shares);
    }

    internal static float QuarterlyQuote(float previous, float fair)
    {
        if (previous <= 0) return fair;
        // A quarter incorporates up to 30% of the relative valuation gap in either direction.
        double relativeGap = (fair - (double)previous) / Math.Max(fair, previous);
        return (float)(previous * (1 + 0.30 * relativeGap));
    }

    private static MonthLookup<AIStudio, string> DividendHolders() =>
        new(static s => s.Name, StringComparer.Ordinal, static s => s.ObserveLookupIdentity());

    private static AIStudio DividendOwner(MonthLookup<AIStudio, string> holders, List<AIStudio> studios, string name) =>
        holders.Find(studios, name, AIStudio.LookupIdentityVersion, static s => s.IsOperating);
#if DEBUG
    internal static void CheckDividendOwners()
    {
        var rows = Enumerable.Range(0, 1024).Select(i => new AIStudio { Name = $"firm{i}" }).ToList();
        var holders = DividendHolders();
        var expected = new Dictionary<AIStudio, double>();
        var actual = new Dictionary<AIStudio, double>();
        for (int i = 0; i < 4096; i++) {
            if (i == 1024) rows[1].Name = rows[2].Name;
            if (i == 2048) rows.RemoveAt(1);
            string name = $"firm{i % 1050}";
            var old = rows.Find(s => s.Name == name && s.IsOperating);
            var owner = DividendOwner(holders, rows, name);
            if (!ReferenceEquals(old, owner)) throw new InvalidOperationException("Dividend recipient");
            if (owner == null) continue;
            float amount = (float)(i * 0.17);
            actual[owner] = actual.GetValueOrDefault(owner) + amount;
            expected[old] = expected.GetValueOrDefault(old) + amount;
        }
        if (!expected.SequenceEqual(actual)) throw new InvalidOperationException("Dividend totals");
        GD.Print($"DIVIDEND PASS queries=4096 recipients={actual.Count}");
    }
#endif
    private float PayStudioDividend(AIStudio issuer, Dictionary<AIStudio, double> receipts, List<(AIStudio Owner, AIStudio Issuer, float Amount)> payouts, MonthLookup<AIStudio, string> holders)
    {
        if (!_gm.F22StudioPayoutAllowed(issuer)) return 0;
        double available = Math.Min(issuer.LastQuarterProfit * (double)issuer.DividendRate, issuer.Money);
        // The ex-dividend quote and cash distribution must reconcile down to the quote floor.
        double distributable = Math.Min(available / issuer.SharesOutstanding, issuer.SharePrice - 3d);
        double perShare = Math.Floor(distributable * 100) / 100;
        if (perShare <= 0) return 0;
        issuer.PostCash(-((float)(perShare * issuer.SharesOutstanding)), StudioCashKind.Dividend, "share-register");
        foreach (var (holder, shares) in issuer.Shareholders)
        {
            float amount = (float)(shares * perShare);
            if (holder == StudioShares.Player) _res.EarnMoney(amount, "corporate_dividend", issuer.Name, "cashbook.tx.share_dividend");
            else if (DividendOwner(holders, Studios, holder) is { } owner)
                {
                    if (owner.Audited && payouts != null) payouts.Add((owner,issuer,amount));
                    else receipts[owner] = receipts.GetValueOrDefault(owner) + amount;
                }
            else _gm.CreditRegionalShareholder(holder,amount,dividend:true);
        }
        issuer.SharePrice -= (float)perShare;
        return (float)perShare;
    }

    private static void ApplyStudioTrade(AIStudio issuer, int signedShares)
    {
        double impact = 0.30 * signedShares / issuer.SharesOutstanding;
        issuer.SharePrice = (float)Math.Max(Math.Min(3, issuer.SharePrice), issuer.SharePrice * (1 + impact));
        issuer.TradingVolume += Math.Abs(signedShares);
    }

    /// <summary>
    /// 公司间互相买卖股份，生成交叉持股网络
    /// </summary>
    private void SimulateInterCompanyTrading(RandomNumberGenerator rng)
    {
        RebuildStudioPortfolios();
        var listed = Studios.Where(s => s.CanTradeShares).ToList();
        if (listed.Count == 0) return;

        // 每季度有~60%的上市公司进行一次交易
        foreach (var buyer in Studios)
        {
            if (!buyer.IsOperating || buyer.MarketStatus == StudioMarketStatus.Suspended) continue;
            if (rng.RandiRange(0, 100) > 60) continue; // 40%概率参与交易

            float cashReserve = buyer.Money * (rng.RandiRange(10, 30) / 100f); // 用10%~30%闲置资金投资
            if (cashReserve < 5000) continue;

            // ── 决定买入还是卖出 ──
            bool isSelling = buyer.Portfolio.Count > 0 && rng.RandiRange(0, 100) < 30; // 30%概率抛售

            if (isSelling)
            {
                // 抛售：随机选一笔持股卖出
                var targets = buyer.Portfolio.Where(kv =>
                {
                    var target = Studios.FirstOrDefault(s => s.Name == kv.Key);
                    return target?.CanTradeShares == true;
                }).ToList();
                if (targets.Count == 0) continue;

                var pick = targets[rng.RandiRange(0, targets.Count - 1)];
                var targetStudio = Studios.First(s => s.Name == pick.Key);
                int sellQty = Mathf.Min(pick.Value, rng.RandiRange(pick.Value / 4, pick.Value));
                if (buyer.Audited) sellQty = Math.Min(sellQty,targetStudio.Shareholders.GetValueOrDefault(buyer.Name)); // 卖25%~100%
                if (sellQty <= 0) continue;

                float sellPrice = targetStudio.SharePrice;
                float proceeds = sellQty * sellPrice;
                buyer.PostCash(proceeds, StudioCashKind.EquityTrade, targetStudio.Name);
                buyer.Portfolio[pick.Key] -= sellQty;
                if (buyer.Portfolio[pick.Key] <= 0) buyer.Portfolio.Remove(pick.Key);
                // 卖的股份回到公众池
                StudioShares.Transfer(targetStudio, buyer.Name, StudioShares.Public, sellQty);
                // 大量抛售压股价
                float totalShares = targetStudio.SharesOutstanding;
                ApplyStudioTrade(targetStudio, -sellQty);

                if (sellQty > totalShares * 0.03f) // 超过3%发新闻
                    PushNews("📉", $"{buyer.Name} {Loc.Tr("news.reduce_hold")} {targetStudio.Name}",
                        Loc.TrF("news.sell_news", sellQty, sellPrice, sellPrice, targetStudio.SharePrice),
                        new Color(0.9f, 0.35f, 0.25f));
            }
            else
            {
                // 买入：选一家上市公司（不是自己，不是已经大量持有的）
                var targets = listed.Where(s => s != buyer && !buyer.Portfolio.Any(p =>
                    p.Key == s.Name && (float)p.Value / s.SharesOutstanding > 0.15f)).ToList(); // 不买超过15%的
                if (targets.Count == 0) continue;
                var target = targets[rng.RandiRange(0, targets.Count - 1)];

                // 可购股数：公众持有的，不超过自己现金
                int publicAvail = target.Shareholders.GetValueOrDefault(StudioShares.Public, 0);
                if (publicAvail <= 0) continue;
                int maxBuy = (int)Math.Min(publicAvail, cashReserve / (double)target.SharePrice);
                if (maxBuy < 5) continue;
                int buyQty = rng.RandiRange(Mathf.Max(1, maxBuy / 4), maxBuy);

                float fillPrice = target.SharePrice;
                float cost = buyQty * fillPrice;
                if (buyer.Money < cost) continue;
                buyer.PostCash(-(cost), StudioCashKind.EquityTrade, target.Name);
                buyer.Portfolio.TryGetValue(target.Name, out int existing);
                buyer.Portfolio[target.Name] = existing + buyQty;
                StudioShares.Transfer(target, StudioShares.Public, buyer.Name, buyQty);

                // 大量买入推升股价
                float totalSh = target.SharesOutstanding;
                ApplyStudioTrade(target, buyQty);

                if (buyQty > totalSh * 0.02f) // 超过2%发新闻
                    PushNews("📈", Loc.TrF("news.buy_title", buyer.Name, target.Name),
                        Loc.TrF("comp.block_buy", buyQty, fillPrice, (float)(existing + buyQty) / totalSh * 100, target.SharePrice),
                        new Color(0.3f, 0.7f, 0.3f));
            }
        }
        ModAPI.FireHooks(ModAPI.GameHook.AfterCompetitorUpdate);
    }

    public void PushNews(string emoji, string headline, string detail, Color color)
    {
        NewsFeed.Insert(0, new NewsItem { Month = _gm?.GameMonth ?? _gameMonth, Emoji = emoji, Headline = headline, Detail = detail, Color = color });
        while (NewsFeed.Count > MaxNews) NewsFeed.RemoveAt(NewsFeed.Count - 1);
    }

    internal void PostStudioGameRoyalty(AIStudio owner, AIStudio.AIGameRelease game, float net) => SettleGameRoyalty(owner, game, net);

    private static string FormatSales(int n) => n >= 1000000 ? $"{n / 1000000f:F1}M" : n >= 1000 ? $"{n / 1000f:F1}K" : $"{n}";

    private static string LvDesc(Employee e) => e.GetHighestLevel() switch
    {
        >= 10 => Loc.Tr("grade.5"),
        >= 8 => Loc.Tr("grade.4"),
        >= 6 => Loc.Tr("grade.3"),
        _ => Loc.Tr("grade.0")
    };

    /// <summary>
    /// 检查档期冲突
    /// </summary>
    public float GetScheduleConflictPenalty(int currentMonth)
    {
        int nearby = UpcomingReleases.Count(r => r.monthsUntil >= -1 && r.monthsUntil <= 1);
        if (nearby == 0) return 0;
        return Mathf.Min(0.3f, nearby * 0.1f); // 最多-30%
    }

    // ══════════════════ AI自适应策略辅助 ══════════════════

    private void AllocateStudioStrategies(RandomNumberGenerator rng)
    {
        foreach (var s in Studios)
        {
            if (!s.IsOperating || s.Strategy != AIStrategy.Balanced) continue;
            int roll = rng.RandiRange(0, 100);
            s.Strategy = roll switch
            {
                < 25 => AIStrategy.Aggressive,
                < 50 => AIStrategy.Copycat,
                < 75 => AIStrategy.NicheHunter,
                _ => AIStrategy.Balanced
            };
        }
    }

    [ThreadStatic] private static Dictionary<(GameGenre, GameTheme), int> _nicheCounts;
    private ILookup<GameGenre, StudioShelfEntry> ClassifyStudioSalesShelf(ILookup<GameGenre, StudioShelfEntry> shelf)
    {
        if (_gm.AnnualHistory == null) return shelf;
        var correctedGenres = new Dictionary<(AIStudio Owner, long Serial), GameGenre?>();
        foreach (var entry in shelf.SelectMany(group => group).Where(entry => entry.Month < 0))
        {
            int index = entry.Owner.Releases.FindIndex(row => row.WorkSerial == entry.Serial && row.ReleaseMonth == entry.Month);
            if (index < 0) continue;
            var classification = _gm.ResolveGameClassification(entry.Owner, entry.Owner.Releases[index]);
            if (classification.Genre != entry.Genre) correctedGenres[(entry.Owner, entry.Serial)] = classification.Genre;
        }
        if (correctedGenres.Count == 0) return shelf;
        return ClassifiedEntries().ToLookup(entry => entry.Genre);

        IEnumerable<StudioShelfEntry> ClassifiedEntries()
        {
            foreach (var entry in shelf.SelectMany(group => group))
            {
                if (entry.Month >= 0 || !correctedGenres.TryGetValue((entry.Owner, entry.Serial), out var correctedGenre))
                    yield return entry;
                else if (correctedGenre is GameGenre genre)
                    yield return entry with { Genre = genre };
            }
        }
    }

    private Dictionary<(GameGenre, GameTheme), int> BuildNicheCounts()
    {
        var counts = _nicheCounts ??= new();
        counts.Clear();
        foreach (var release in UpcomingReleases) {
            var classification = _gm.ResolveGameClassification(release.studio, release.game);
            if (classification.Genre is not GameGenre genre || classification.Theme is not GameTheme theme) continue;
            var key = (genre, theme);
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        return counts;
    }

    /// <summary>王牌制作人叛逃到目标公司</summary>
    public void HandleDefection(Employee emp, string companyName)
    {
        var studio = Studios.FirstOrDefault(s => s.Name == companyName);
        if (studio == null || !studio.IsOperating) return;

        if (!_gm.TryBookStudioHire(studio, 1, 0, studio.QuotedSalary(emp.Salary, IndustryDepartment.Production))) return;
        studio.SignStaff("poached/" + emp.Id, emp.Salary, IndustryDepartment.Production);
        AnnounceDefection(emp, studio);
    }

    internal void AnnounceDefection(Employee emp, AIStudio studio)
    {
        string companyName = studio.Name;
        studio.Reputation = Mathf.Min(100, studio.Reputation + 5);

        // 王牌带来的技术增益：该工作室后续游戏获得风格加成
        _defectedLegends[companyName] = _defectedLegends.GetValueOrDefault(companyName, 0) + 1;

        PushNews("💀", Loc.TrF("news.defection_title", emp.DisplayName, companyName),
            Loc.TrF("news.defection_detail", emp.DisplayName, companyName, emp.GetHighestLevel()),
            new Color(0.8f, 0.2f, 0.2f));
    }

    private Dictionary<string, int> _defectedLegends = new();
}
