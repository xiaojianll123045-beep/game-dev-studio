using Godot;

public partial class GameManager
{
    internal void RegisterProjectWizardGuide(Control host, int page, bool firstOpen = false)
    {
        var words = WizardChoiceText.Current;
        var (id, title) = page switch
        {
            1 => ("project_wizard", NewGameWizardText.Get("step1")),
            2 => ("project_wizard_market", words.Market),
            3 => ("project_wizard_technology", words.Technology),
            _ => ("project_wizard_production", NewGameWizardText.Get("step3"))
        };
        string body = Loc.CurrentLangCode is "zh" or "en" ? ProjectWizardGuideBody(page) : page switch
        {
            1 => TutorialProjectGuide,
            2 => string.Join("\n\n", words.LanguageFirst, words.DeviceScope, words.Technology + " → " + NewGameWizardText.Get("next")),
            3 => string.Join("\n\n", TutorialPageNote(3), NewGameWizardText.Get("needLanguage"), NewGameWizardText.Get("needSystem"),
                NewGameWizardText.Get("needEngine"), NewGameWizardText.Get("step3") + " → " + NewGameWizardText.Get("next")),
            _ => string.Join("\n\n", TutorialPageNote(4), Loc.Tr("manual.first_game.purpose"), Loc.Tr("manual.first_game.note"),
                NewGameWizardText.Get("badBudget"), Loc.Tr("dev.no_idle_team"), NewGameWizardText.Get("confirm"))
        };
        RegisterPageTutorial(host, id, $"{page}/4  {title}", body, offerAutomatically: firstOpen && page == 1);
    }

    private static string ProjectWizardGuideBody(int page) => page switch
    {
        1 => Loc.UiText(
            "先给游戏起一个没用过的名字，再各选一个「类型」和「题材」。首作可先用默认方案。还没手动改名时，换题材会更新推荐名字。\n\n" +
            "想调整方向时，展开「设计详情（可选）」。难度、自由度、叙事、策略和社交的占比合计要到 100%。默认会自动平衡。系列 IP 可以留空。\n\n" +
            "点「下一步」去选目标市场与操作系统。若仍留在本页，按底部提示查名字是否为空或重复、类型和题材是否可用、设计分配是否达到 100%。若已选委托且技术方案可用，向导会直接到开工确认。",
            "Enter a game title you have not used before, then pick one genre and one theme. For a first game, the defaults are a good starting point. Changing the theme updates the suggested title until you enter your own.\n\n" +
            "Open Design details to change the concept. The five design shares must add up to 100%; automatic balancing is on by default. The franchise IP field may be left blank.\n\n" +
            "Click Next to pick a target market and operating systems. If you stay here, read the message at the bottom and check the title, genre, theme and design total. A delegated project with a valid technical plan can go straight to approval."),
        2 => Loc.UiText(
            "先在系统列表勾选一个准备首发的操作系统。首作可先专注一个目标，点开系统详情查看当前架构、可用语言和锁定原因。\n\n" +
            "在「立项预估」对比活跃设备覆盖和预计游戏受众（加权），再决定是否加系统。窄窗口可点「详情」展开。这里是覆盖预估，实际销量还要看发售后的表现。\n\n" +
            "点「下一步」进入技术页。也可以点「先选编程语言」直接过去，在技术页补选系统。本页没有硬性校验。如果系统无法勾选，先读条目的锁定原因，再到技术页换语言、引擎或架构。",
            "Select one operating system for launch. For your first game, start with one target and open its details to check architectures, supported languages and any lock reason.\n\n" +
            "Compare active devices reached and the weighted audience estimate in the project forecast before adding systems. On a narrow window, open Details to see the full forecast. Actual sales depend on what happens after release.\n\n" +
            "Click Next to move to technology, or use Choose a language first and finish picking systems there. This page has no hard requirement. If a system is locked, read its reason and revisit the language, engine or architecture on the technology page."),
        3 => Loc.UiText(
            "先在语言列表选一个可用的编程语言，点「设为首选」，再核对上方的游戏引擎。可选兼容引擎，也可选「不使用引擎」，后者要自行实现相关功能。\n\n" +
            "查看「可签约设备」和「未覆盖」提示。选「采用预备语言」补齐支持，或点「编辑系统与架构」更换目标。再看立项预估里的覆盖、重写风险和工期。\n\n" +
            "至少有一个目标系统，且所有已选系统和架构都能用有效的语言与技术方案时，点「下一步」选团队和预算。过不去就看底部原因和锁定详情，检查是否有未覆盖的架构、不兼容的引擎或无法构建的 ISA 扩展。",
            "Choose an available programming language, click Set primary, then check the game engine above. Use a compatible engine or choose No engine if you are prepared to build those features yourself.\n\n" +
            "Check signable devices and uncovered targets. Add a reserve language or use Edit systems and architectures to adjust the targets. Check the project forecast for coverage, rewrite risk and duration.\n\n" +
            "Once you have at least one operating system and valid language and technology choices for every selected system and architecture, click Next. If blocked, read the reason at the bottom and check for an uncovered architecture, incompatible engine or unavailable ISA extension."),
        _ => Loc.UiText(
            "先选一支有成员的空闲团队，再设定基础工期、规模和营销预算。想调整画面、音效和玩法的比重时，打开「人员与工作分配」，确认总计 100%。\n\n" +
            "对照「立项预估」里的预计工期、预计成本和开工需付，再看可用资金。可展开「费用明细」查看开发成本和营销费用。首作可以先做小规模，给工资和房租留出余量。\n\n" +
            "通过检查后点「确认开工」。委托模式先核对团队执行方案，再批准。成功后会打开项目工作区。被卡时先看底部提示，检查空闲团队、规模上限和预算差额。技术方案失效会回到对应技术项，报价变化时先核对新金额再确认。",
            "Choose an idle team with members, then set the base duration, scale and marketing budget. To adjust the shares for graphics, audio and gameplay, open staffing and work allocation and check that they total 100%.\n\n" +
            "In the project forecast, compare estimated duration, total cost and the amount due at signing with available funds. Open the cost breakdown for development and marketing. A smaller first project leaves room for wages and rent.\n\n" +
            "Click the final confirmation when the checks pass. If delegating, review the team proposal and approve it. The project workspace opens on success. If blocked, read the message and check for an idle team, scale limits or a funding shortfall. If technology is no longer valid, correct it on the technology page. Recheck the figures if the quote changes.")
    };

    internal void RegisterProjectStatusGuide(Control host, bool preparingRelease)
    {
        string id = preparingRelease ? "release" : "production";
        string body = Loc.CurrentLangCode is "zh" or "en" ? ProjectStatusGuideBody(preparingRelease) : TutorialText("window." + id, "body");
        RegisterPageTutorial(host, id, TutorialText("window." + id, "title"), body);
    }

    internal void ClearProjectStatusGuide(Control owner)
    {
        ClearWindowLesson(owner, "production");
        ClearWindowLesson(owner, "release");
    }

    private static string ProjectStatusGuideBody(bool preparingRelease) => preparingRelease ? Loc.UiText(
        "先读项目里的「试玩评审」。对比「定向返工」「裁剪功能」「维持原案」的费用、缺陷和进度变化，选完回到项目里看处理结果。若还没看到「发售」，先完成试玩评审，再继续制作到打磨、测试或待发售。\n\n" +
        "进入发售候选阶段后，可以点「执行 QA 测试」并查看报告。遇到灰色「发售」按钮，读旁边的原因。缺 SDK、引擎许可、委外交付或平台认证时，先处理对应事项。提示尚未到日期时再推进时间。延期会扣信任度。\n\n" +
        "条件满足后点「发售」。有评测时先看评测，再看发售结果。回项目列表看已发售作品的销量，到相关账本核对回款与支出。",
        "Read the playtest feedback in your project. Compare defects, progress changes and cost before choosing rework, trimming or keeping the current build. Check the recorded decision. If the game is still in production, continue to polishing, testing or ready to release.\n\n" +
        "Once the game is a release candidate, you can run QA and read the report. If Launch is disabled, read the reason beside it. Check for a missing SDK, engine license, outstanding outsourced work or certification. Advance time when the message gives a waiting period. Delaying costs trust.\n\n" +
        "Launch when the conditions are met. Read the review when shown, then check the release result. Find sales in the project list and check actual receipts and expenses in the ledger.") : Loc.UiText(
        "先看作品名称下的阶段和当前待办。若还需要分配开发，从项目列表点「分配开发」，选一支有成员的空闲团队。\n\n" +
        "看到「安排阶段策划」时，比较可用策划的耗时和委外开发费用，选好再推进时间。制作中看模块进度和预估评分，再查内存、帧率以及技术债务。悬停模块进度条可看相应技能。\n\n" +
        "进度停住时先检查时钟、团队是否仍在岗，以及页面是否有方案、原型或重大风险等事项待处理。出现试玩报告后，处理反馈，再回本页看制作进度和发售条件。",
        "Check the phase and current action under the game title. If it needs a team, open Assign development from the project list and select an idle team with members.\n\n" +
        "When stage planning is needed, compare the available planners’ times with outsourcing cost, make a choice and advance time. During production, check module progress and the projected score, then memory, frame rate and technical debt. Hover over a module bar to see the relevant skill.\n\n" +
        "If progress stops, check the clock, whether the team is still assigned and whether a plan, prototype or major risk is awaiting a decision. When playtest feedback arrives, act on it and return here to track production and release requirements.");

    internal void RegisterProjectFranchiseGuide(Control host)
    {
        const string source = "tut.money_map.franchise.";
        string body = Loc.CurrentLangCode is "zh" or "en" ? Loc.UiText(
            "先用一款已发售、且仍有系列经营权的游戏建档，或打开已有系列。项目列表仍可查看游戏的制作、发售和销量。\n\n" +
            "在系列里比较改编授权、自己制作和周边方案。先看投入、授权范围与期限，再决定签约或制作。有样片审核或周边品控待办时，从消息打开系列制作队列。\n\n" +
            "回系列账本看各项实际回款。原游戏收入在这里汇总。找不到作品时，先确认已发售，并检查它是不是移植、年度版或已受其他授权约束。找不到此页签时，检查是否已启用并加载「长青系列」扩展。",
            "Register an eligible released game or open an existing series. The Projects tab still shows game production, releases and sales.\n\n" +
            "Compare adaptation rights, your own production and merchandise. Check commitments, rights and terms before making a deal. Open the series production queue from an inbox task when a pilot or merchandise batch needs your attention.\n\n" +
            "Check actual receipts in the series ledger, which also reports the original game’s income. If a game is missing, confirm it was released and check whether it is a port, a Game of the Year edition or covered by another license. If the tab is missing, check that Franchise Legacy is enabled and loaded.") :
            Loc.Tr(source + "flow") + "\n\n" + Loc.Tr(source + "cash") + "\n\n" + Loc.Tr(source + "risk");
        RegisterPageTutorial(host, "project_franchise", Loc.Tr("franchise.title"), body, offerAutomatically: false);
    }
}
