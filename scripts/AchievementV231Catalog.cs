using Godot;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;

/// <summary>
/// V2.3.1 的六类核心成就。枚举序号与规格书章节顺序一致。
/// </summary>
public enum AchievementV231Category
{
    GarageAndGameDevelopment,
    Semiconductor,
    OperatingSystemsEcosystemsAndHardware,
    OrganizationGovernanceAndCapital,
    LegalWarfare,
    HistoryAndEndgame,
}

/// <summary>一个不可变的 V2.3.1 成就定义；不包含任何解锁或奖励行为。</summary>
public sealed class AchievementV231Definition
{
    internal AchievementV231Definition(
        string id, int bitIndex, string chineseName, bool isHidden,
        string triggerSpec, string archiveLore, AchievementV231Category category)
    {
        Id = id;
        BitIndex = bitIndex;
        ChineseName = chineseName;
        IsHidden = isHidden;
        TriggerSpec = triggerSpec;
        ArchiveLore = archiveLore;
        Category = category;
        string key = id.Substring(4).ToUpperInvariant();
        Stem = key;
        TitleLocKey = $"ACH_{key}_TITLE";
        DescriptionLocKey = $"ACH_{key}_DESC";
        LoreLocKey = $"ACH_{key}_LORE";
    }

    public string Id { get; }
    public int BitIndex { get; }
    public string ChineseName { get; }
    public bool IsHidden { get; }
    public string TriggerSpec { get; }
    public string ArchiveLore { get; }
    public AchievementV231Category Category { get; }
    public string TitleLocKey { get; }
    public string DescriptionLocKey { get; }
    public string LoreLocKey { get; }
    public bool AllowInSandboxPreset => false;

    // ChineseName/TriggerSpec/ArchiveLore are lossless zh-CN source baselines.
    // These display properties consult locales/achievements without entering simulation state.
    // Loc.cs loads locales/achievements/. The two Steam-facing keys are title and archive lore.
    // Locale key spellings drifted between builds, so every lookup tries the known spellings and
    // falls back to the Chinese baseline. A missing line must never surface a raw key.
    internal string Stem { get; }
    internal string LowerStem => Id.Substring(4);
    public string Title => Id == IronmanCareerAward.Id ? Loc.Tr(IronmanCareerAward.Title) : AchievementV231Catalog.Lookup(
        new[] { "ach." + Id, "ach.ach_" + LowerStem, "ach.ach_" + Stem, "ACH_" + Stem + "_TITLE" }, null, ChineseName);
    // Trigger text is never partly filled in from the lore line.
    public string Description => Id == IronmanCareerAward.Id ? Loc.Tr(IronmanCareerAward.Description) : AchievementV231Catalog.Lookup(
        new[] { "ACH_" + Stem + "_TRIGGER", "ach.ach_" + LowerStem + "_trigger", "ach." + Id + "_trigger", "ACH_" + Stem + "_DESC" },
        null, Loc.IsChineseVariant ? TriggerSpec : "");
    public string Lore => Id == IronmanCareerAward.Id ? "" : AchievementV231Catalog.Lookup(
        new[] { "ACH_" + Stem + "_LORE", "ach.ach_" + LowerStem + "_lore", "ach." + Id + "_lore",
            "ach.ach_" + LowerStem + "_desc", "ach.ach_" + Stem + "_desc", "ach." + Id + "_desc" }, null, ArchiveLore);
}

/// <summary>不可变的分类元数据。</summary>
public sealed class AchievementV231CategoryDefinition
{
    internal AchievementV231CategoryDefinition(AchievementV231Category category, string id, string chineseName, int expectedCount)
    {
        Category = category;
        Id = id;
        ChineseName = chineseName;
        ExpectedCount = expectedCount;
        EnglishName = id switch {
            "GARAGE_GAME_DEVELOPMENT" => "Garage & game development",
            "SEMICONDUCTOR" => "Semiconductor physics & die binning",
            "OS_ECOSYSTEM_HARDWARE" => "OS, ecosystem standards & hardware",
            "ORGANIZATION_GOVERNANCE_CAPITAL" => "Organization, governance & capital",
            "LEGAL_WARFARE" => "Legal warfare & commercial conflict",
            "HISTORY_AND_ENDGAME" => "History, turnarounds & the 2030 endgame",
            _ => chineseName
        };
        TitleLocKey = $"ACHIEVEMENT_V231_CATEGORY_{id}";
    }

    public AchievementV231Category Category { get; }
    public string Id { get; }
    public string ChineseName { get; }
    public string EnglishName { get; }
    public int ExpectedCount { get; }
    public string TitleLocKey { get; }
    public string DisplayName => AchievementV231Catalog.Lookup(
        new[] { TitleLocKey, "ach.cat." + Id.ToLowerInvariant(), "achievement.category." + Id.ToLowerInvariant() }, null,
        Loc.IsChineseVariant ? ChineseName : EnglishName);
}

/// <summary>
/// 最新设计/成就系统设计规格书（V2.3.1）.md 的完整强类型只读目录。
/// All 是规格书顺序的 55 项；ById 使用序数、区分大小写的成就 ID 比较。
/// </summary>
public static class AchievementV231Catalog
{
    public const string SchemaVersion = "2.3.1";
    public const int ExpectedCount = 55;

    public static IReadOnlyList<AchievementV231CategoryDefinition> Categories { get; } =
        Array.AsReadOnly(new AchievementV231CategoryDefinition[]
        {
            new(AchievementV231Category.GarageAndGameDevelopment, "GARAGE_GAME_DEVELOPMENT", "车库起家与游戏开发", 9),
            new(AchievementV231Category.Semiconductor, "SEMICONDUCTOR", "半导体物理与芯片刀法", 11),
            new(AchievementV231Category.OperatingSystemsEcosystemsAndHardware, "OS_ECOSYSTEM_HARDWARE", "操作系统、生态标准与硬件商战", 9),
            new(AchievementV231Category.OrganizationGovernanceAndCapital, "ORGANIZATION_GOVERNANCE_CAPITAL", "组织治理、职场黑话与资本大戏", 10),
            new(AchievementV231Category.LegalWarfare, "LEGAL_WARFARE", "地表最强法务部与商战博弈", 6),
            new(AchievementV231Category.HistoryAndEndgame, "HISTORY_AND_ENDGAME", "历史清算、绝地翻盘与 2030 终局", 10),
        });

    public static IReadOnlyList<AchievementV231Definition> All { get; }
    public static IReadOnlyList<AchievementV231Definition> AllAchievements => All;
    public static IReadOnlyDictionary<string, AchievementV231Definition> ById { get; }

    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> LocaleCache = new(StringComparer.Ordinal);

    static AchievementV231Catalog()
    {
        AchievementV231Definition[] entries = BuildEntries();
        Validate(entries);
        All = Array.AsReadOnly(entries);
        ById = new ReadOnlyDictionary<string, AchievementV231Definition>(
            entries.ToDictionary(entry => entry.Id, StringComparer.Ordinal));
    }

    private static AchievementV231Definition[] BuildEntries() => new AchievementV231Definition[]
    {
        // 0 · 车库起家与游戏开发
        new("ach_garage_miracle", 0, "车库奇迹", false,
            "公司存续满 96 个月，取得集团章程，且本局未签过救助协议。",
            "没拿投资人的钱，也没靠外包续命，全靠几行汇编硬扛过 1983。", AchievementV231Category.GarageAndGameDevelopment),
        // 1 · 车库起家与游戏开发
        new("ach_its_a_feature", 1, "这波啊，这波是特性", true,
            "Alpha/Beta 虚拟测试员检出良性奇葩 Bug 时选择保留，发售后在速通/Mod 圈引爆口碑加成",
            "只要玩家玩得开心，越界读取也能写成官方机制。", AchievementV231Category.GarageAndGameDevelopment),
        // 2 · 车库起家与游戏开发
        new("ach_buy_bug_get_game", 2, "买 Bug 送游戏", true,
            "系统复杂度拉满强行上线，发售时残余 Bug 导致技术分低于 4.0，但总销量仍破百万",
            "首日补丁比游戏本体还大，但大伙一边骂一边玩了三百小时。", AchievementV231Category.GarageAndGameDevelopment),
        // 3 · 车库起家与游戏开发
        new("ach_new_folder", 3, "新建文件夹", true,
            "高调画饼（Vaporware）官宣项目后跳票超 2 季度，触发品牌声誉降级惩罚",
            "播片做完了，文件夹也建好了，至于代码——下季度一定写。", AchievementV231Category.GarageAndGameDevelopment),
        // 4 · 车库起家与游戏开发
        new("ach_midprod_reboot", 4, "大厂病：推倒重来", true,
            "预研期 `prototype_confidence < θ_gate` 仍强行铺人量产，触发 Mid-production Reboot 烧毁超 50% 预算",
            "几百号人干了两年，制作人早上醒来突然觉得不好玩。", AchievementV231Category.GarageAndGameDevelopment),
        // 5 · 车库起家与游戏开发
        new("ach_genre_founder", 5, "开山祖师", false,
            "新作命中市场特征空间高需求空白区并触发文化涟漪，3 年内引诱至少 5 家 AI 工作室跟风立项",
            "你没有去凑 9.0 分，但全行业接下来五年都在抄你的作业。", AchievementV231Category.GarageAndGameDevelopment),
        // 6 · 车库起家与游戏开发
        new("ach_ninth_art", 6, "第九艺术", false,
            "全程保持总人数 `headcount <= 50`，靠精品独立艺术路线完成通关",
            "拒绝了华尔街，拒绝了年货，用三十个人做出了时代的眼泪。", AchievementV231Category.GarageAndGameDevelopment),
        // 7 · 车库起家与游戏开发
        new("ach_curse_and_pay", 7, "骂得越狠，流水越高", true,
            "推出 F2P 内购大作，引发核心玩家口碑下滑，但单作净现金流创公司历史新高",
            "硬核论坛已经炎上三天了，财务总监在办公室笑出了声。", AchievementV231Category.GarageAndGameDevelopment),
        // 8 · 车库起家与游戏开发
        new("ach_runtime_betrayal", 8, "引擎界の背刺之王", true,
            "作为商业引擎霸主单方面追征按安装量计费的 Runtime Fee，引爆口碑雪崩并催生开源反抗联盟",
            "你赚到了本季度的追征款，顺手把十年攒下的开发者信用一把火烧了。", AchievementV231Category.GarageAndGameDevelopment),
        // 9 · 半导体物理与芯片刀法
        new("ach_huang_scalpel", 9, "老黄的手术刀", false,
            "开启 Die Binning，单款芯片通过旗舰 + 屏蔽降级副 SKU 累计出货 ≥ 1000 万颗，且未触发过度阉割声誉惩罚",
            "坏了一个核？别扔，刷个固件改名叫 70 系列。", AchievementV231Category.Semiconductor),
        // 10 · 半导体物理与芯片刀法
        new("ach_red_to_green", 10, "满屏红点变翠绿", false,
            "同一制程节点在 Wafer Map 上靠累计投片量 Q 爬坡，将 `Y_die` 从低于 20% 提升至高于 85%",
            "没有什么比一整片圆形硅片从绝望的红变成大片翠绿更解压的了。", AchievementV231Category.Semiconductor),
        // 11 · 半导体物理与芯片刀法
        new("ach_dragonfruit_cpu", 11, "火龙果出世", true,
            "出厂工作点拉至 `OC` 越过 V/f 甜点区致功耗按 f³ 飙升、边缘芯片烤废，上市后触发过热召回",
            "跑分赢了同行 5%，代价是买主机送冬季电暖气。", AchievementV231Category.Semiconductor),
        // 12 · 半导体物理与芯片刀法
        new("ach_one_wafer_three_skus", 12, "一鱼三吃", false,
            "同一套光罩（零额外 NRE），仅靠调整 `vf_bin`（ECO/STD/OC）衍生出掌机、家用机/PC 与服务器三个盈利 SKU",
            "同一片晶圆切出来的硅，降压进掌机，超频卖发烧友，这叫工业美学。", AchievementV231Category.Semiconductor),
        // 13 · 半导体物理与芯片刀法
        new("ach_glue_is_power", 13, "胶水也是生产力", false,
            "芯片总面积 `A_die > 858 mm²` 撞破光罩极限，强制拆分为 Chiplet 封装并成功量产盈利",
            "光刻机曝光场就这么大，粘在一起能跑就行，谁敢说我胶水多核？", AchievementV231Category.Semiconductor),
        // 14 · 半导体物理与芯片刀法
        new("ach_respin_burner", 14, "流片烧钱机", true,
            "单款芯片遭遇连续 2 次 `FULL_RESPIN` 整套光罩重投，仍扛住现金流并最终实现项目盈利",
            "第一次流片几乎必错——但连续烧掉两套先进光罩还没破产，算你命硬。", AchievementV231Category.Semiconductor),
        // 15 · 半导体物理与芯片刀法
        new("ach_risk_production_win", 15, "富贵险中求", false,
            "开启风险试产（Risk Production）抢跑上市，硬扛前 2 季度 BOM 血亏，最终拿下该世代过半装机份额",
            "前半年每卖一台都在滴血，但你把对手永远锁死在了起跑线上。", AchievementV231Category.Semiconductor),
        // 16 · 半导体物理与芯片刀法
        new("ach_silicon_legacy_debt", 16, "祖传屎山（硅片版）", true,
            "连续 5 代不肯断代死守同一老指令集，导致 Die Shot 灰色“历史解码税区”膨胀至 18% 上限",
            "芯片里将近五分之一的面积，都在伺候四十年前的远古指令。", AchievementV231Category.Semiconductor),
        // 17 · 半导体物理与芯片刀法
        new("ach_second_source_curse", 17, "教会徒弟，饿死师父", true,
            "签下附带“强制第二供应源”毒丸条款的千万级 Design Win 大单，拿到授权的第三方在 10 年后市场份额反超你",
            "当年为了吃下 IBM 级大单签的字，亲手给未来三十年的死敌发了门票。", AchievementV231Category.Semiconductor),
        // 18 · 半导体物理与芯片刀法
        new("ach_fab_never_stops", 18, "晶圆厂不能停", false,
            "自有晶圆厂稼动率跌破 65% 成本悬崖后，靠外租填谷承接低价代工单将稼动率拉回 90% 以上",
            "洁净室 24 小时不能停机，哪怕贴着成本线接单，也比空转流血强。", AchievementV231Category.Semiconductor),
        // 19 · 半导体物理与芯片刀法
        new("ach_sanction_bypass", 19, "卡脖子？那就换道超车", false,
            "主力产能大区触发 `blocks_advanced_tool_quota == true` 被硬性断供，转而在低风险区建厂或靠 Chiplet 完成反杀",
            "他们禁运了最新的机台，却没算到你用多芯粒拼出了另一条活路。", AchievementV231Category.Semiconductor),
        // 20 · 操作系统、生态标准与硬件商战
        new("ach_one_core_working", 20, "一核有难，七核围观", true,
            "发售多核硬件（≥ 4 核）却未在 OS 中点亮 SMP 对称多处理，在 Profiler 中触发单核过载警报",
            "纸面八核震天响，实机跑起来七个兄弟在旁边喊加油。", AchievementV231Category.OperatingSystemsEcosystemsAndHardware),
        // 21 · 操作系统、生态标准与硬件商战
        new("ach_apple_iron_fist", 21, "教你用电脑", false,
            "OS 选择“周期性砍旧接口”铁腕路线，扛住开发者炎上与客户流失后将 KTLO 锁死人力砍半",
            "旧驱动不兼容？32 位软件跑不了？那说明它们该进博物馆了。", AchievementV231Category.OperatingSystemsEcosystemsAndHardware),
        // 22 · 操作系统、生态标准与硬件商战
        new("ach_windows_curse", 22, "连 Bug 一起兼容", false,
            "OS 选择永久兼容路线，累积 `ABICompatDepth >= 8`，且 B2B 企业客户年续约率连续 5 年超 95%",
            "为了某大客户三十年前的财务软件，内核工程师专门把当年的内存越界 Bug 保留了下来。", AchievementV231Category.OperatingSystemsEcosystemsAndHardware),
        // 23 · 操作系统、生态标准与硬件商战
        new("ach_dragon_slayer", 23, "屠龙者终成恶龙", false,
            "靠免费开源 OS 掀翻旧霸主，随后为防 AOSP 分叉强推闭源服务套件（GMS 化）并触发反垄断审查",
            "开源是为了干掉旧垄断，闭源套件是为了成为新垄断。", AchievementV231Category.OperatingSystemsEcosystemsAndHardware),
        // 24 · 操作系统、生态标准与硬件商战
        new("ach_no_miners_allowed", 24, "矿工退散，玩家狂喜", false,
            "硬件击穿商用算力套利红线，靠“固件算力锁 + 高溢价 B2B 工作站版”把 `α_arb` 压回 3% 以下",
            "想要算力？去买三倍价钱的专业卡，把游戏机还给玩家。", AchievementV231Category.OperatingSystemsEcosystemsAndHardware),
        // 25 · 操作系统、生态标准与硬件商战
        new("ach_osborne_waiters", 25, "等等党永不为奴", true,
            "两代正代主机发售间隔不足 3 年，触发严重奥斯本世代疲劳（`GenFatigue`）致首发销量腰斩",
            "早买早享受，晚买享折扣，你发这么勤快，大伙决定直接等下一代。", AchievementV231Category.OperatingSystemsEcosystemsAndHardware),
        // 26 · 操作系统、生态标准与硬件商战
        new("ach_gray_market_lock", 26, "精神阿根廷人", true,
            "跨区低价定价引发大规模水货与跨区账号倒流高毛利区；开启强锁区后又触发海外玩家炎上",
            "全球玩家都在连夜学习跨区买游戏，直到你拉下了锁区电闸。", AchievementV231Category.OperatingSystemsEcosystemsAndHardware),
        // 27 · 操作系统、生态标准与硬件商战
        new("ach_format_war_victor", 27, "格式战争的胜利者", false,
            "在介质换代或图形 API 标准战中成功游说联盟胜出，坐收全行业 SEP-FRAND 版税并目送败方产线减值",
            "标准之战没有亚军，输家的专用压盘线明天就得按废铁计提减值。", AchievementV231Category.OperatingSystemsEcosystemsAndHardware),
        // 28 · 操作系统、生态标准与硬件商战
        new("ach_handheld_dimension_hit", 28, "提前十年的降维打击", false,
            "靠低功耗制程将上代主机架构塞进 ≤ 10W 便携壳体，以高性价比掌机拿下全球便携市场 60%+ 份额",
            "性能狂人还在客厅卷功耗，你已经把上一代霸主装进了玩家的口袋。", AchievementV231Category.OperatingSystemsEcosystemsAndHardware),
        // 29 · 组织治理、职场黑话与资本大戏
        new("ach_alumni_mafia", 29, "向社会输送人才", true,
            "触发裁员冲击波（全公司 ≥ 10% 或单部门 ≥ 25%），孵化出至少 2 家敌对的明星前员工裂变对手",
            "你以为省了工资，其实是为硅谷举办了一场盛大的仙童裂变典礼。", AchievementV231Category.OrganizationGovernanceAndCapital),
        // 30 · 组织治理、职场黑话与资本大戏
        new("ach_corp_nursing_home", 30, "大厂养老院", true,
            "给主力研发部同时挂上“低交付纪律 + 30% 探索容错配额”，连续 3 年烧掉巨额预算却零重大突破",
            "氛围极佳、从不加班、论文不断，就是死活拿不出能上市的产品。", AchievementV231Category.OrganizationGovernanceAndCapital),
        // 31 · 组织治理、职场黑话与资本大戏
        new("ach_hardcore_grinder", 31, "狠起来连自己都卷", false,
            "用“高交付纪律 + 30% 探索容错 + 高待遇”打造硬核军团，成功熬出任意终局高墙突破",
            "钱给够，标准拉满，允许失败但不允许平庸——欢迎来到硅谷绞肉机。", AchievementV231Category.OrganizationGovernanceAndCapital),
        // 32 · 组织治理、职场黑话与资本大戏
        new("ach_underwater_options", 32, "空中接飞刀", true,
            "高比例股权激励（SBC）遭遇股价暴跌致期权深度水下，引发核心层大逃亡，被迫发天价现金留任奖",
            "牛市用期权画饼省下的现金，熊市要连本带利加倍还回去。", AchievementV231Category.OrganizationGovernanceAndCapital),
        // 33 · 组织治理、职场黑话与资本大戏
        new("ach_negative_sale_price", 33, "倒贴卖毒壳", true,
            "打包出售背满技术债、KTLO 与潜在赔付的老部门，经隐形负债折现后成交价 `SalePrice < 0`",
            "甩包袱？买家比你精明得多，想脱手就得倒贴一笔分手费。", AchievementV231Category.OrganizationGovernanceAndCapital),
        // 34 · 组织治理、职场黑话与资本大戏
        new("ach_going_private", 34, "华尔街滚出去", false,
            "上市融资完成重资产扩张后，溢价回购全部流通股完成私有化退市，彻底踢走季报董事会",
            "从此以后，谁也不能为了下季度财报逼我去做换皮年货了。", AchievementV231Category.OrganizationGovernanceAndCapital),
        // 35 · 组织治理、职场黑话与资本大戏
        new("ach_white_knight_save", 35, "白衣骑士救场", false,
            "上市市值腰斩遭 AI 巨头发动恶意收购时，靠毒丸增发或白衣骑士紧急增援成功保住控制权",
            "门口的野蛮人已经举牌了，但你的敌人还有更怕他坐大的敌人。", AchievementV231Category.OrganizationGovernanceAndCapital),
        // 36 · 组织治理、职场黑话与资本大戏
        new("ach_take_or_pay_bleed", 36, "照付不议，血本无归", true,
            "作为 Fabless 签下高额 Take-or-Pay 长约后遇需求崩盘，被迫支付 60%+ 违约金并计提库存减值",
            "没有晶圆厂就不怕重资产？代工厂的照付不议合同会教你做人。", AchievementV231Category.OrganizationGovernanceAndCapital),
        // 37 · 组织治理、职场黑话与资本大戏
        new("ach_price_protection_shock", 37, "降价一时爽，价保火葬场", true,
            "线下实体主导期大幅降价清仓主机，被零售商渠道价保（Price Protection）当季抽走巨额现金",
            "你以为拉一下定价滑块就能清库存，全美零售商拿着未售清单排队找你补差价。", AchievementV231Category.OrganizationGovernanceAndCapital),
        // 38 · 组织治理、职场黑话与资本大戏
        new("ach_power_is_compute", 38, "算力的尽头是电力", false,
            "2020s 扩张云/MaaS 集群撞上大区电网 MW 硬顶，靠自研低功耗服务器芯片与降 PUE 突破算力密度上限",
            "买得到光刻机，造得出张量卡，最后卡死你的竟然是变电站批文。", AchievementV231Category.OrganizationGovernanceAndCapital),
        // 39 · 地表最强法务部与商战博弈
        new("ach_strongest_legal_dept", 39, "地表最强法务部", false,
            "开启无差别零容忍铁拳扫荡民间汉化、同人二创与老机模拟器，将盗版率压至极低并引爆全网炎上",
            "律师函发得比游戏补丁还快，玩家们含泪为你封神。", AchievementV231Category.LegalWarfare),
        // 40 · 地表最强法务部与商战博弈
        new("ach_patent_mad_draw", 40, "核威慑：谁也别想赢", false,
            "向专利厚度相近的实业巨头发动进攻性专利战，双方陷入律师费黑洞并被迫签下交叉授权",
            "打了两年官司，唯一的赢家是两家外部跨国律所的合伙人。", AchievementV231Category.LegalWarfare),
        // 41 · 地表最强法务部与商战博弈
        new("ach_injunction_bond_lost", 41, "赔了夫人又折兵", true,
            "在对手旗舰档期前冻结 100%+ 预期营收担保金申请临时禁令，终审败诉后担保金直接赔付给对手",
            "想在圣诞前夜按死死对头，结果亲手给对方报销了整季销售额。", AchievementV231Category.LegalWarfare),
        // 42 · 地表最强法务部与商战博弈
        new("ach_npe_nightmare", 42, "光脚的不怕穿鞋的", false,
            "遭遇实业敞口低于 0.15 的专利流氓（NPE）勒索，无法反诉禁令，靠专利无效化或立法游说脱身",
            "你手握一万项专利，却找不到对方生产的一件实业产品可以反告。", AchievementV231Category.LegalWarfare),
        // 43 · 地表最强法务部与商战博弈
        new("ach_frand_smackdown", 43, "漫天要价的代价", true,
            "持有标准必要专利（SEP）却超 FRAND 上限漫天要价，被监管机构剥夺禁令申请权并强制降费",
            "成为行业标准是印钞机，但如果想拿它勒死全行业，铁拳就会落下。", AchievementV231Category.LegalWarfare),
        // 44 · 地表最强法务部与商战博弈
        new("ach_rivals_as_tenants", 44, "把宿敌变成租客", false,
            "靠公有云或纯晶圆代工路线，同时向 3 家以上曾与你竞争的头部巨头收取长期云房租或代工费",
            "台面上斗得你死我活，台面下他们的联机服务器和芯片全跑在你的地盘上。", AchievementV231Category.LegalWarfare),
        // 45 · 历史清算、绝地翻盘与 2030 终局
        new("ach_y2k_apocalypse", 45, "债留千禧年", true,
            "本局仍有未修复的日期缺陷，并在千年虫结算中实际触发召回。",
            "当年省下的两个字节，在跨年钟声敲响那一刻长成了百倍账单。", AchievementV231Category.HistoryAndEndgame),
        // 46 · 历史清算、绝地翻盘与 2030 终局
        new("ach_y2k_savior", 46, "千年虫大救星", false,
            "在本局完成一单千年虫金牌审计并收到款项。",
            "别人跨年抢修产线，你跨年收审计费兼买厂。", AchievementV231Category.HistoryAndEndgame),
        // 47 · 历史清算、绝地翻盘与 2030 终局
        new("ach_sega_comeback", 47, "三十年河东，三十年河西", false,
            "资不抵债触发世嘉式 Chapter 11 清盘重组退守纯软件，却在 10 年内东山再起并率先破壁通关",
            "卖掉工厂、停掉主机、解散产线——只要核心 IP 和人还在，帝国就能重建。", AchievementV231Category.HistoryAndEndgame),
        // 48 · 历史清算、绝地翻盘与 2030 终局
        new("ach_rewrite_history", 48, "改写人类计算史", false,
            "攻克任意终局高墙并完成量产，早于对应技术的历史基准。仅有未来情景的路线按情景基准判断。",
            "硅基时代还没走到尽头，就被你提前画上了句号。", AchievementV231Category.HistoryAndEndgame),
        // 49 · 历史清算、绝地翻盘与 2030 终局
        new("ach_ai_blurry_mess", 49, "AI 糊图，狗都不玩", true,
            "打穿端到端神经渲染终局墙后过度压榨算力，因时序伪影与延迟抖动触发硬核玩家声誉重罚",
            "帧率是跑上去了，但画面糊得像没戴眼镜看油画。", AchievementV231Category.HistoryAndEndgame),
        // 50 · 历史清算、绝地翻盘与 2030 终局
        new("ach_photonics_too_fragile", 50, "光进铜退，但塞不进兜里", false,
            "打穿硅光互连墙，在承受光电封装成本跃升与掌机形态临时封禁的前提下实现盈利",
            "光互连击穿了功耗墙，但娇贵的对准精度暂时容不下掌机的摔打。", AchievementV231Category.HistoryAndEndgame),
        // 51 · 历史清算、绝地翻盘与 2030 终局
        new("ach_pim_programmer_hell", 51, "程序员的终极噩梦", false,
            "打穿冯·诺依曼存储墙切入存算一体架构，硬扛旧工具链作废与前 3 年开发阻力暴涨，重建全新生态",
            "数据不再来回搬运了，代价是整个软件界重新学习写代码。", AchievementV231Category.HistoryAndEndgame),
        // 52 · 历史清算、绝地翻盘与 2030 终局
        new("ach_engineering_hedge", 52, "以毒攻毒（工程对冲）", false,
            "在无尽模式中同时打穿两堵以上终局墙，并达成真实物理对冲（如硅光喂饱神经渲染，或异构编译压制存算阻力）",
            "物理法则从不给免费午餐，终极造物不是取消代价，而是让代价互相抵消。", AchievementV231Category.HistoryAndEndgame),
        // 53 · 历史清算、绝地翻盘与 2030 终局
        new("ach_vertical_monster", 53, "我全都要（全栈怪物）", false,
            "同一局内同时运营游戏、OS、硬件、晶圆厂、公有云、数字商店六大事业部，且全部持续盈利超 5 年",
            "从沙子里的硅，到玩家屏幕上的像素，每一道税都流进你的金库。", AchievementV231Category.HistoryAndEndgame),
        // 54 · 历史清算、绝地翻盘与 2030 终局
        new("ach_six_paths_master", 54, "六道轮回（全流派制霸）", false,
            "分别以六大非对称流派（独立艺术 / 硬核制造 / 工具链标准 / 蓝海性价比 / 开放渠道 / 垂直整合）各通关一次",
            "你用六种完全不同的活法，把计算机工业的五十年重演了六遍。", AchievementV231Category.HistoryAndEndgame),
    };

    private static void Validate(IReadOnlyList<AchievementV231Definition> entries)
    {
        if (entries.Count != ExpectedCount)
            throw new InvalidOperationException($"V2.3.1 achievement count must be {ExpectedCount}, got {entries.Count}.");
        if (entries.Select(entry => entry.Id).Distinct(StringComparer.Ordinal).Count() != ExpectedCount)
            throw new InvalidOperationException("V2.3.1 achievement IDs must be unique and ordinal.");
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].BitIndex != i)
                throw new InvalidOperationException($"V2.3.1 bit index mismatch at {entries[i].Id}.");
        foreach (var category in Categories)
        {
            int actual = entries.Count(entry => entry.Category == category.Category);
            if (actual != category.ExpectedCount)
                throw new InvalidOperationException($"V2.3.1 category {category.Id} expects {category.ExpectedCount}, got {actual}.");
        }
    }

    // Tries each spelling in the language tables, then the packaged achievement locale file,
    // then English, and only finally the zh-CN baseline. Empty results are treated as missing.
    internal static string Lookup(IReadOnlyList<string> keys, string fallbackKeys, string chineseBaseline)
    {
        foreach (string key in keys)
        {
            if (string.IsNullOrEmpty(key)) continue;
            if (Loc.HasKey(key)) {
                string value = Loc.Tr(key);
                if (!string.IsNullOrWhiteSpace(value) && value != key) return value;
            }
        }
        string code = Loc.CurrentLangCode is "lzh" or "meow_zh" ? "zh" :
            Loc.CurrentLangCode == "meow" ? "en" :
            Loc.CurrentLangCode == "meow_ja" ? "ja" : Loc.CurrentLangCode;
        foreach (string key in keys)
        {
            if (string.IsNullOrEmpty(key)) continue;
            if (LoadLocale(code).TryGetValue(key, out string value) && !string.IsNullOrWhiteSpace(value)) return value;
            if (LoadLocale("en").TryGetValue(key, out value) && !string.IsNullOrWhiteSpace(value)) return value;
            if (LoadLocale("zh").TryGetValue(key, out value) && !string.IsNullOrWhiteSpace(value)) return value;
        }
        return chineseBaseline ?? "";
    }

    internal static string LocalizedText(string key, string chineseBaseline)
    {
        string code = Loc.CurrentLangCode is "lzh" or "meow_zh" ? "zh" :
            Loc.CurrentLangCode == "meow" ? "en" :
            Loc.CurrentLangCode == "meow_ja" ? "ja" : Loc.CurrentLangCode;
        return Loc.HasKey(key) ? Loc.Tr(key) : LoadLocale(code).GetValueOrDefault(key) ??
            LoadLocale("en").GetValueOrDefault(key) ?? chineseBaseline;
    }

    private static IReadOnlyDictionary<string, string> LoadLocale(string code)
    {
        if (LocaleCache.TryGetValue(code, out var cached)) return cached;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        string path = $"res://locales/achievements/{code}.json";
        if (FileAccess.FileExists(path))
        {
            using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (file != null)
            {
                try
                {
                    using var document = JsonDocument.Parse(file.GetAsText());
                    if (document.RootElement.ValueKind == JsonValueKind.Object)
                        foreach (var property in document.RootElement.EnumerateObject())
                            if (property.Value.ValueKind == JsonValueKind.String)
                                values[property.Name] = property.Value.GetString() ?? "";
                }
                catch (JsonException error) { GD.PushError($"Invalid V2.3.1 achievement locale {path}: {error.Message}"); }
            }
        }
        var readOnly = new ReadOnlyDictionary<string, string>(values);
        LocaleCache[code] = readOnly;
        return readOnly;
    }
}
