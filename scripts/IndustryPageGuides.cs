using Godot;

public partial class GameManager
{
    private void RefreshIndustryGuideLanguage(Control window)
    {
        if (!window.HasMeta("PageTutorialHelp") ||
            window.GetMeta("PageTutorialHelp").AsGodotObject() is not Button help || !IsInstanceValid(help)) return;
        string topic = help.GetMeta("topic", "").AsString();
        if (topic is "research_portfolio" or "diplomacy")
        {
            if (PageGuideVisible && _pageTutorial.GetParent() == window) ClosePageTutorial();
        }
        else if (topic.Length > 0) ClearWindowLesson(window, topic);
        help.TooltipText = Loc.Tr("page.help");
        help.AccessibilityName = help.TooltipText;
    }

    private void RegisterIndustryGuide(Control host, string section, string title)
    {
        string body = Loc.CurrentLang == 0 ? IndustryGuideChinese(section) : IndustryGuideLocalized(section);
        RegisterPageTutorial(host, "industry_" + section, title, body, offerAutomatically: false);
    }

    private static string IndustryGuideLines(params string[] paragraphs) => string.Join("\n\n", paragraphs);

    private static string IndustryGuideChinese(string section) => section switch
    {
        "history" => IndustryGuideLines(
            "先打开「时间线」，选一个年份和一家公司。只想看自己的经营足迹，就勾选「本公司参与」。",
            "看变化用「趋势」，找产品沿革用「谱系」，找组织和行业变动用「事件」。记录显示在筛选栏下方，可以翻页。趋势图只比较一家公司在同一市场的已披露数据。",
            "没有记录时，先取消「本公司参与」，再切回「全部年份」和「全部公司」。仍为空时，可能还没有公开资料。"),
        "market" => IndustryGuideLines(
            "先到「消费群体」选一款已发售且可调价的游戏。若要调整价格，打开该游戏的定价，修改后等月结。",
            "回到下方对照最近两期销量和各地实付零售量。这些地区柱使用同一尺度，只统计本公司游戏并扣除预购。看系统生态时先选地区，再对比兼容应用和驱动覆盖。",
            "没有可调价的游戏或结算记录时，先确认游戏已发售并有零售记录。「市场情报」中的估算要核对观察日期和区间，空白不能当成零。"),
        "crisis" => IndustryGuideLines(
            "先读页面上已经出现的风险卡，确认开始时间、期限和影响。碰到需要选择日期存储方式的事件，去消息里查看选项。",
            "进入日期审计期后，先看资产列表中哪些仍有风险。选可调派的团队，再修复单项、同类资产或全部资产。修复会占用团队一个季度。",
            "结果看资产行的修复状态和跨年结算。通过本页的千年虫账簿入口核对审计支出与赔款。修复按钮不可用时，先查审计期、团队占用和报价。"),
        "archive" => IndustryGuideLines(
            "先在陈列墙按「类别」和「年份」找一件藏品，再点「翻开档案卡」。",
            "游戏档案可查看已留存的首月结算，整机档案可查看首批出货和回款。有订单分析时，点「查看订单归因」，再点图柱或用方向键查看数值。",
            "找不到时，用「返回陈列墙」并放宽筛选。历史档案若只留存应结净额，实际到账金额会缺失。"),
        "os" => IndustryGuideLines(
            "先在「操作系统实验室」选一台参考设备，再挑能在该设备上运行的内核。",
            "已完成研发的节点可以启用。先读节点所需硬件和前置节点，启用后看实验室里的处理器、内存开销和寻址预览。要发布时，在发布卡选发行方式，随后回到同一处查看版本、驱动代次和结算。",
            "若没有合格参考机，换已上市设备或降低原型配置。若无法发布，核对界面标出的编译器成熟度要求、已配置的节点和发布费用。"),
        "service_life" => IndustryGuideLines(
            "先找到要维护的产品合同，核对在服客户、维护占用和上期运维费用。",
            "继续维护时，按卡片上实际提供的选项签约企业支持或重构兼容层。计划停服时，先发预告，费用允许时开放数据导出与迁移。每月末会迁移一批账户。",
            "回到合同卡查看承诺服务期限和迁移人数。只有确认永久终止后才结束服务，确认行会列出声誉和锁定度变化。操作失败时核对资金和当前合同状态。"),
        "hardware" => IndustryGuideLines(
            "先打开「硬件设计台」，填写独立的机型名称并选择机型、规格和发行介质。",
            "在预览里对照算力、功耗、成本和预计最早交付时间。确认报价后支付工程费并排定上市。成功后会切到「出货与回款」，可在此查看对应机型的订单、交付和回款。",
            "按钮不可用时先读预览底部的原因，再核对现金、机型或介质的解锁条件和重名。已有机型需要安排产能时，去「生产线」查看。"),
        "governance" => IndustryGuideLines(
            "先在经营管理顶部看当前组织形态、审批周期和季度现金情况，再决定是否调整组织或预算。",
            "已进入集团经营且年度计划开放时，在预算卡给各方向填写比例，查看预览后再批准。也可直接采用 CTO 建议。批准后回同一张卡看计划状态。",
            "审批期结束时，具备资金的重点事项仍可走追加拨款。按钮不可用时核对月份和现金，再到本页的账簿入口比对实际收支。"),
        "commerce" => IndustryGuideLines(
            "先在「发行策略」比较介质和各商业模式的条件，再决定改介质还是启动试营。",
            "更换介质时，核对已有版本的支持范围。开始商业模式前，先看试营报价和月度成本，运行后回到该模式的卡片看收入、支出和客户数。商店在独立区块显示抽成和渠道账。",
            "开始按钮不可用时，检查模式是否已开放、所需基础设施和可用资金。运营收入未更新时，检查是否已暂停或本期缺少资金。"),
        "endgame" => IndustryGuideLines(
            "先选一项技术瓶颈，阅读卡片上的症状、依赖和准备度，再比较不同路线的代价。",
            "达到门槛后开启一条路线，先看试制进度。概念验证完成后，按路线选择生产线投入或指定适合的项目做商业验证。验证通过后点击交付，回同一卡查看路线、花费与回款。",
            "按钮不可用时，核对是否已有前沿项目在运行、是否满足团队和资金要求。硬件路线还需要可投入的生产线，软件路线要有可用的验证对象。"),
        "rivals_market" => IndustryGuideLines(
            "先在「制造商与收购目标」里选择一家厂商。上面的市场摘要可以先看近期冲击和预告。",
            "公司资料下方会列出策略、份额估算、财务或研发信号，以及已公开的发售报告。独立对手还可能提供收购入口。要研究某次发布，核对信息来源和披露日期。",
            "份额或财务空白时，先确认该公司有公开记录。找不到厂商时改用「公司名册」搜索。"),
        "rivals_directory" => IndustryGuideLines(
            "先选「完整名录」，在搜索框输入公司名称的一部分。探索时也可切到「头部焦点」「业务关联方」或「近期黑马」。",
            "在结果卡查看公司类型、创立时间、上市状态和主要业务。有母公司、投资方或业务往来时，也会显示在卡片上。结果较多时用页码旁的按钮翻页。",
            "找不到公司时，先清空搜索并切回「完整名录」。公司名册列出当前现存公司，其他层级会进一步筛选。"),
        "rivals_disclosures" => IndustryGuideLines(
            "先在「公开发售报告」选择一份报告，看观察和公开日期，再读报告里的类型、题材和已观察到的设计模块。",
            "要宣发自家硬件，先在硬件设计台为正代消费主机草案命名，或使用已定型但尚未出货的机型。这里选机型，填上市承诺和宣称算力，再选官宣或展会演示。官宣结果会更新在页面顶部的承诺区。",
            "没有报告时等到发售资料公开。不能官宣时检查是否已有承诺和机型是否符合条件。不能演示时核对离承诺上市还有几个月，以及近期是否已参加展会。"),
        "rivals_court" => IndustryGuideLines(
            "先找仍可投标的标的，核对卖家、底价、隐性负债和剩余月数。若是生产线，再看剩余寿命和缺陷率惩罚。",
            "选定后输入报价，点「提交报价」。受理后在标的卡查看自己的报价和当前最高报价。拍卖结算后，到页面的近期结果中看买家和成交价，或看是否流拍。",
            "报价未受理时，核对可用资金、标的归属和截止日期。本公司是卖家的标的不提供投标按钮。"),
        _ => ""
    };

    // Where a dedicated translation does not exist, reuse the language of the actual controls and hints.
    private static string IndustryGuideLocalized(string section) => section switch
    {
        "history" => IndustryGuideLines(Loc.Tr("industry_model.history.timeline"), Loc.Tr("industry_model.history.all") + " · " + Loc.Tr("industry_model.history.companies") + " · " + Loc.Tr("industry_model.history.mine"), Loc.TrF("industry_model.history.limit", 500)),
        "market" => IndustryGuideLines(AnalysisText("why"), AnalysisText("eco_hint"), AnalysisText("range")),
        "crisis" => IndustryGuideLines(CT("date.wait"), CT("audit.window"), Loc.Tr("cashbook.topic.y2k")),
        "archive" => IndustryGuideLines(ArchiveText("类别", "Category") + " · " + ArchiveText("年份", "Year") + " · " + ArchiveText("翻开档案卡", "Open file"), ArchiveText("点选图柱查看前后数值，方向键可切换。", "Select a bar to inspect its values. Use the arrow keys to move."), ArchiveText("当前筛选下没有档案。", "No files match these filters.")),
        "os" => IndustryGuideLines(OsText("labHelp"), OsText("noTarget"), OsText("publish")),
        "service_life" => IndustryGuideLines(ServiceLifeText("empty"), ServiceLifeText("end") + " / " + ServiceLifeText("cancel"), ServiceLifeText("failed")),
        "hardware" => IndustryGuideLines(HardwareText("page.design") + " · " + HardwareText("preview"), HardwareText("commission") + " → " + HardwareText("page.sales"), HardwareText("locked.name") + "\n" + HardwareText("locked.cash")),
        "governance" => IndustryGuideLines(GT("cadence.garage"), GT("cadence.annual"), GT("budget.closed")),
        "commerce" => IndustryGuideLines(CommerceText("format.rules"), CommerceText("evidence"), CommerceText("platform.rules")),
        "endgame" => IndustryGuideLines(FrontierText("understaffed"), FrontierText("stage.pilot") + " → " +
            FrontierText("stage.validation") + " → " + FrontierText("ship")),
        "rivals_market" => IndustryGuideLines(RivalText("directory"), AnalysisText("range"), CompetitionText("directory")),
        "rivals_directory" => IndustryGuideLines(Loc.UiText("完整名录", "Full directory") + " · " + Loc.UiText("搜索公司名称", "Search company names"), Loc.UiText("当前分层没有匹配的公司，可搜索其他名称或查看完整名录。", "No companies match this view. Try another name or open the full directory.")),
        "rivals_disclosures" => IndustryGuideLines(Loc.UiText("选择发售报告", "Select release report"), Loc.UiText("在硬件设计台为正代消费主机草案命名后，可在这里官宣。已定型但尚未出货的机型也可演示。", "Name a consumer platform design at the hardware desk to announce it here. Commissioned models can also be demonstrated before shipment.")),
        "rivals_court" => IndustryGuideLines(Loc.UiText("提交报价", "Submit bid"), Loc.UiText("报价未受理，请核对资金、归属和截止日期。", "Bid declined. Check funds, ownership and deadline.")),
        _ => ""
    };
}
