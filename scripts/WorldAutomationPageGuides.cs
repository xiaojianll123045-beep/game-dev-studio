using Godot;

public partial class GameManager
{
    // Keep the existing translated hints and labels for languages without a dedicated walkthrough.
    private static string WorldAutomationGuideText(string chinese, string translated)
        => Loc.CurrentLangCode == "zh" ? chinese : translated;

    private static string WorldDirectoryGuideLabels(params string[] keys)
        => string.Join(" · ", System.Array.ConvertAll(keys, DirectoryLabel));

    private void RegisterWorldDirectoryGuide(Control window, bool products, bool background)
    {
        string tableHint = DirectoryLabel("world_dir.hint");
        string rankHint = Loc.Tr("tut.tooltip.world_rank");
        if (background)
        {
            RegisterPageTutorial(window, "world_directory_background", DirectoryLabel("l3.background"),
                WorldAutomationGuideText(
                    "先在顶部选「地区」和「行业」，把目录缩小到你想看的企业。两个筛选都选「全部」可以浏览完整目录。\n\n" +
                    "每页最多显示 12 家。点「上一页」「下一页」，或输入页码后按 Enter 跳转。页码旁依次显示总页数和筛选后的企业总数。表中的 # 是企业编号。点列头可按编号、地区或行业排序。\n\n" +
                    "选中一行点「查看详情」，也可以双击或按 Enter。详情显示地区、行业、员工人数和现金。按行业汇总推算的资料会标为估计。\n\n" +
                    "列表为空时，把地区和行业改回「全部」。若详情提示该编号没有在营企业，返回目录重选一条记录。",
                    WorldDirectoryGuideLabels("economy_finance.region", "l3.sector", "ui.prev_page", "ui.next_page") +
                    "\n\n" + tableHint + "\n\n" + DirectoryLabel("l3.missing")), offerAutomatically: false);
            return;
        }

        if (products)
        {
            RegisterPageTutorial(window, "world_directory_products", DirectoryLabel("world_dir.products"),
                WorldAutomationGuideText(
                    "先在分类下拉框选游戏、软件、硬件、「系统与编程语言」或单独的「编程语言」，再输入产品名或公司名缩小范围。状态可筛选在售与已归档，「仅看本公司」会保留自家的产品。\n\n" +
                    "点列头比较世界排名、同品类排名、用户与覆盖量或总营收，再点同一列可反转顺序。比较前先读数字后的单位。采用指数的产品只在相应品类内比较，世界排名可显示「—」。\n\n" +
                    "顶部「最高排名产品」显示自家世界排名最高的产品。要看某一行的发行、平台等资料，选中后点「查看详情」，也可双击或按 Enter。\n\n" +
                    "找不到产品时，清空搜索，把分类和状态恢复到「全部」，并关闭「仅看本公司」。",
                    WorldDirectoryGuideLabels("world_dir.search", "newgame.ui.genre", "panel.col_status", "world_dir.mine_only") +
                    "\n\n" + tableHint + "\n\n" + rankHint), offerAutomatically: false);
            return;
        }

        RegisterPageTutorial(window, "world_directory", DirectoryLabel("world_dir.companies"),
            WorldAutomationGuideText(
                "先在搜索框输入公司名。想找自家公司时，勾选「仅看本公司」，或在列表中找带 ★ 的一行。\n\n" +
                "顶部「我的公司」显示自家名次及用户与覆盖量。公司名次按旗下可比较产品的覆盖量合计排列，同一人可能被多个产品计入。点「近12月营收」或其他列头可按对应指标重排，重复点同一列可反转顺序。\n\n" +
                "选中一行后点「查看详情」，也可双击或按 Enter，在公司详情查看财务、员工和旗下产品。对手的现金与估值有时只显示区间，「—」表示当前没有可显示的数据。\n\n" +
                "没有匹配记录时，清空搜索并取消「仅看本公司」。想看未列在这张表里的背景企业，切到「背景企业」。",
                tableHint + "\n\n" + rankHint));
    }

    private void RegisterWorldCompanyDetailGuide(Control window)
    {
        RegisterPageTutorial(window, "world_directory_company_detail", DirectoryLabel("world_dir.company_details"),
            WorldAutomationGuideText(
                "先看公司名称下方的世界排名、地区与状态，确认你打开的是哪家公司。带 ★ 的是自家公司。\n\n" +
                "财务区可分别读月营收、近12月营收、总营收、现金、估值与市值。对手的现金和估值若显示区间，旁边会列出来源、观测月份及可查看的月份。「—」表示当前缺少相应数据。\n\n" +
                "下方「旗下产品」列出这家公司的产品。可点列头按用户与覆盖量、营收或评分排序，再选中一行点「查看详情」。没有记录时，返回世界产品页，试着用产品名查询。",
                WorldDirectoryGuideLabels("world_dir.rank", "economy_finance.region", "panel.col_status") + "\n\n" +
                WorldDirectoryGuideLabels("world_dir.monthly", "world_dir.trailing", "world_dir.cash", "world_dir.valuation") +
                "\n\n" + DirectoryLabel("world_dir.portfolio") + "\n" + DirectoryLabel("world_dir.hint")),
            offerAutomatically: false);
    }

    private void RegisterWorldProductDetailGuide(Control window, bool language)
    {
        string rankHint = Loc.Tr("tut.tooltip.world_rank");
        string text = language
            ? WorldAutomationGuideText(
                "先看名称下方的排名、采用读数和状态，再向下滚动查看语言资料。采用指数要与同类读数比较。\n\n" +
                "有资料时，可查看定位、年份、运行表现、发行方和采用企业数。设计评分与生态评分各有自己的指标，可进一步看编译器、标准库、工具和文档等项目。汇编页显示所涵盖的指令集数量。\n\n" +
                "有发行方按钮时，可点开公司详情。「—」或缺少某一栏表示当前没有对应资料。",
                WorldDirectoryGuideLabels("rival.research.language", "world_dir.unit.adoption_index", "world_dir.category_rank") +
                "\n\n" + rankHint)
            : WorldAutomationGuideText(
                "先看标题下的分类和状态，再对照世界排名、同品类排名与用户和覆盖量的单位。\n\n" +
                "向下查看活跃数、总营收、评分、发行日期、平台和该产品特有的指标。累计销量、活跃用户和在用设备采用不同口径。看到「—」时，这项数据当前未提供。\n\n" +
                "如果公司名可以点击，可打开对应公司详情。有「打开项目管理」时，可进入自家游戏或软件的管理页。若没有入口，可返回世界产品继续查其他产品。",
                WorldDirectoryGuideLabels("world_dir.rank", "world_dir.category_rank", "world_dir.coverage", "world_dir.active") +
                "\n\n" + rankHint + "\n\n" + WorldDirectoryGuideLabels("world_dir.company_details", "world_dir.manage"));
        RegisterPageTutorial(window, "world_directory_product_detail", DirectoryLabel("world_dir.product_details"), text,
            offerAutomatically: false);
    }

    private void RegisterAutomationOverviewGuide(Control host)
    {
        RegisterPageTutorial(host, "automation_overview", AutoText("title"),
            WorldAutomationGuideText(
                "先选一项要交给系统的工作，打开对应的设置核对目标和预算，再开启那一项的开关。\n\n" +
                "自动建造：在「建造设置」选园区，决定工位数是跟随编制还是设固定目标。按需调整每个工位的设施配比、质量档、预算上限和扩建时机。有多个园区时，只有点「将当前设置应用到所有园区」才会把这一套设置复制过去。\n\n" +
                "自动派工：开启后看已钉住人数和本月自动调整次数。有非游戏项目用工需求时，可展开派工卡片的「处理明细」，指定员工与项目。若确认按钮不可用，先读按钮上方的限制提示。\n\n" +
                "自动招工：在「招工设置」设目标员工数（不含创始人），拖动招聘质量滑杆看目标职级范围，再设工资与预算上限。首次打开开关时，核对预计招聘人数和花费，再点「开启」。首次启动自动建造也要确认预计建造项数和花费。\n\n" +
                "月度处理后，在下方看建造项数、派工次数和实际入职人数。招工卡还会列出待入职人数和已承诺金额。结果为零时，先确认开关是否开启，再查目标、预算和下方「处理明细」。有待处理事项时点「任务指引」，裁员仍须另行确认。",
                AutoText("build") + " · " + AutoText("build_settings") + "\n" +
                AutoText("dispatch") + " · " + AutoText("details") + "\n" +
                AutoText("hire") + " · " + AutoText("hire_settings") + "\n\n" +
                AutoText("details") + " · " + Loc.Tr("inbox.tasks")), offerAutomatically: false);
    }

    private static string AutomationDefaultTeamCaption(string kind) => kind == DefaultTeamWorkKind.Sequel
        ? Loc.Tr("devmenu.sequel") : AutoText("default_teams.kind." + kind);

    private void RegisterAutomationTeamsGuide(Control host, string kind)
    {
        string caption = AutomationDefaultTeamCaption(kind);
        string firstStep = kind switch
        {
            DefaultTeamWorkKind.Sequel => "先点「续作」，勾选你希望在选择续作开发团队时优先考虑的团队。",
            DefaultTeamWorkKind.DlcAndUpdate => "先点「DLC 与更新」，勾选负责补丁、内容更新、外观 DLC 或扩展包的候选团队。",
            DefaultTeamWorkKind.Outsource => "先点「承接外包」，勾选你希望在接单选队时优先使用的团队。",
            DefaultTeamWorkKind.Engine => "先点「引擎」，勾选你希望引擎项目在选择团队时优先考虑的团队。",
            DefaultTeamWorkKind.Port => "先点「移植」，勾选你希望在创建移植项目时优先考虑的团队。",
            _ => "先点「原创新游」，勾选你希望开发游戏向导优先推荐的团队。",
        };
        bool originalTopic = kind == DefaultTeamWorkKind.NewGame;
        RegisterPageTutorial(host, originalTopic ? "default_teams" : "default_teams_" + kind,
            AutoText("default_teams.tab") + " · " + caption,
            WorldAutomationGuideText(
                firstStep + " 各工种的勾选与排序独立保存。\n\n" +
                "在「优先顺序」查看号码、人数和忙闲状态。用 ↑、↓ 调整次序，点 × 移除当前项，点「清空」移除本工种的全部候选。修改后可立即在这张列表确认。\n\n" +
                "项目入口会优先考虑名单里靠前且符合该项目要求的团队。若名单第一的团队没被采用，先检查人数、任务状态和对应项目的选队条件。没有可勾选的团队时，先到团队管理创建团队。",
                AutoText("default_teams.intro") + "\n\n" + AutoText("default_teams.priority") + " · " +
                AutoText("default_teams.up") + " · " + AutoText("default_teams.down") + " · " + Loc.Tr("sandbox.clear_all") +
                "\n\n" + AutoText("default_teams.no_teams")), offerAutomatically: originalTopic);
    }
}
