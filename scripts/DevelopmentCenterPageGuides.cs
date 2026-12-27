using Godot;

public partial class GameManager
{
    private void RegisterDevelopmentCenterPageGuide(Control host)
    {
        string body = Loc.CurrentLangCode switch
        {
            "zh" =>
                "在「开发新作」里点「开发游戏」，按向导完成立项。想开发软件或操作系统，可用同栏的「开发软件」或「操作系统」。从「开发衍生作品」发起续作、DLC 或其他后续项目时，先选对应前作。\n\n" +
                "立项后，到「在研项目」看卡片。按卡片上的「分配开发团队」「安排阶段策划」或「处理试玩反馈」处理当前任务。看到「检查发行准备」时，先进去核对发行条件。软件卡片用「详情」查看进度，用「发售」进入发售设置。\n\n" +
                "发行后，可在「近期发行」查看最近游戏的评分和销量。点击「项目」查看项目总览。预算与费用请在对应的立项或发行页面确认。\n\n" +
                "要核对主机工具报价，在「开发工具」里点「主机套件」。要查看或创建游戏引擎，点「引擎管理」。\n\n" +
                "「在研项目」仍为空时，先确认是否已完成立项。某个入口没出现时，检查当前年代和已有作品。产业生涯中，已有发行游戏才会显示衍生作品一栏。",
            "en" =>
                "Under New products, select Develop game and finish the project wizard. If Follow-up projects is available, choose a sequel, DLC or another follow-up and select the predecessor.\n\n" +
                "Once the project is created, look for it under Active projects. Use the action on its card to assign a team, plan stages or review playtest feedback. Review for launch opens the launch checks. Software cards open the production or launch page.\n\n" +
                "Recent releases shows scores and sales for the latest games. Use the Projects button to see the full project overview. Check project costs and launch expenses in their respective pages.\n\n" +
                "Use Console dev kits to check kit quotes, or Engine Manager to view and create game engines.\n\n" +
                "If Active projects is empty, check whether you finished creating the project. Available actions depend on the era and your released games.",
            _ => ""
        };
        if (body.Length == 0) RegisterLesson(host, "dev_center", "manual.first_game");
        else RegisterPageTutorial(host, "dev_center", Loc.Tr("workui.dev.title"), body);
    }

    internal void RegisterGenreThemePageGuide(Control host)
    {
        string body = Loc.CurrentLangCode switch
        {
            "zh" =>
                "先看页首的「基于…」，确认续作接的是哪一款游戏。要改选作品，点「更换前作」回到作品列表。\n\n" +
                "在「选择类型」里确定玩法类型，在「选择主题」里确定故事或背景。前作的选项可能已经带入，可分别点击替换。页脚会随操作显示当前的「类型 × 主题」组合。\n\n" +
                "两项选齐后，点「立项设置」继续填写项目名称、开发方案和工期。这一页只记录选择，费用在后续立项设置中查看。\n\n" +
                "如果「立项设置」仍是灰色，检查页脚是否还显示「选择类型」或「选择主题」，再补选缺少的一项。列表只显示当前已开放的选项。",
            "en" =>
                "Check the predecessor at the top of the page. Use Choose another predecessor to return to the release list and pick a different game.\n\n" +
                "Use Select Genre for the style of play and Select Theme for the setting or subject. Choices from the previous game may already be selected. You can change them separately and verify the pair at the bottom.\n\n" +
                "Select Project Planning to continue with the project name and production plan. Review the budget there. If the button is disabled, look at the footer to see which choice is missing. The lists show the options currently available.",
            _ => ""
        };
        if (body.Length == 0) RegisterLesson(host, "genre_theme", "manual.first_game");
        else RegisterPageTutorial(host, "genre_theme", Loc.Tr("development.project.new_sequel"), body);
    }

    private void RegisterConsoleKitPageGuide(Control host)
    {
        string body = Loc.CurrentLangCode switch
        {
            "zh" =>
                "先从「型号」下拉框选要开发的主机或掌机，核对「主机操作系统」与开发套件。这里的「市占率」是该系统所有版本占全球活跃家用主机和掌机的比例，分母也包括未安装系统的设备。\n\n" +
                "有报价时，核对卖方、开发套件和开发者计划费用，再点带金额的「购买开发套件」。页面刷新后看到「开发套件可用」，就可以使用已取得的开发工具。应付金额大于零时会从可用资金扣除，并记入当月支出。\n\n" +
                "按对应系统和版本核对工具，开发方案中的游戏兼容性和发行授权需另行确认。Bally 的按钮是「购买」，工具仅用于 BASIC 磁带程序。玩家也要有 BASIC 卡带与磁带接口，原生 ROM 卡带发行权需另行取得。\n\n" +
                "如果没有型号可选，当前没有本页可支持的在售机型。如果某型号无报价或按钮是灰色，先看卡片提示，核对可用资金、开发者授权是否开放、套件及交易方是否仍可用。如果点击后提示不可用，以刷新后的报价为准。",
            "en" =>
                "Choose a console or handheld under Model. Check its Console OS and kit. Market share covers all versions of that OS as a share of active consoles and handhelds worldwide, including devices without an OS in the total.\n\n" +
                "Review the seller, kit price and developer program fee, then use Buy Dev Kit at the displayed price. Dev kit available confirms access. Any amount due is deducted from available funds and recorded as a monthly expense.\n\n" +
                "Check game compatibility and publishing rights separately for your target. For Bally, the Buy button provides tools for BASIC tape programs. Players need the BASIC cartridge and tape interface. Native ROM cartridge publishing requires separate rights.\n\n" +
                "If the model picker is hidden, no supported model is currently on sale. If there is no offer or the purchase button is disabled, read the notice and check funds, developer access and seller availability. If a purchase is declined, check the refreshed quote.",
            _ => Loc.Tr("development.console_kit.hint") + "\n\n" + Loc.Tr("development.console_kit.scope") + "\n\n" + Loc.Tr("development.console_kit.tools_only")
        };
        RegisterPageTutorial(host, "console_kit", Loc.Tr("development.console_kit.manage"), body, offerAutomatically: false);
    }
}
