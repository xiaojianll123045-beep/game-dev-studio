using Godot;
using System.Linq;

public partial class DevMenu
{
    private void RegisterDevMenuGuide(string key)
    {
        // Keep the existing saved lesson IDs. Subpages update replay without a new automatic offer.
        string guideKey = key == "engine" ? "engine_" + _enginePage : key;
        string id = guideKey.StartsWith("engine_", System.StringComparison.Ordinal) ? guideKey : "dev_" + guideKey;
        switch (guideKey)
        {
            case "main":
                Guide("devmenu.dev_center", "manual.first_game", true,
                    "先在开发中心选择你准备做的事。\n\n" +
                    "第一次做游戏，点「新项目」进入立项向导。想研究技术、购买开发套件或管理引擎，就点对应卡片。需要现金时，去外包中心看可接合同。\n\n" +
                    "要为已发售游戏追加内容，点已解锁的 DLC 入口并选择原作。卡片没出现时，先看当前年代和模式是否开放这项业务。");
                break;
            case "genre":
                Guide("devmenu.genre_select", null, false,
                    "先从上排选一个游戏类型，再从下排选一个主题。\n\n" +
                    "两项都选好后，页面会显示「已选」组合和「下一步：立项配置」。核对组合后再继续，选错可以直接重选。\n\n" +
                    "如果下一步没有出现，检查是不是只选了一项。列表只显示目前已解锁的类型和主题。",
                    "dev.select_genre", "dev.select_theme", "devmenu.next_config");
                break;
            case "planning":
                Guide("devmenu.new_project", null, false,
                    "先确认类型和主题，再选目标平台、项目规模和预算。\n\n" +
                    "可以填游戏名，留空会自动命名。按需要选可用引擎、定价和组件，配齐资源与设计分配，再核对预计工期、立项付款和硬件验证结果。\n\n" +
                    "提交成功会进入团队分配。按钮不可用时，看预算或规模提示、分配比例和硬件校验。报价变化后先核对新条件，仍不能立项时查看资金、开发套件和在职员工。",
                    "devmenu.platform", "development.scale.label", "development.scale.no_fit");
                break;
            case "console":
                Guide("devmenu.console_dev", null, false,
                    "先看硬件设计科技是否已解锁，再确认能否腾出团队做主机项目。\n\n" +
                    "点「启动主机研发」会创建主机项目，并切到团队页。在待分配列表查看项目，找空闲团队点「分配开发」，再到项目详情跟进工期和完成状态。\n\n" +
                    "还进不了本页时，先到研究中完成硬件设计。点了启动却没出现项目时，查看资金和项目列表。项目已创建却不推进时，先确认团队已接手。",
                    "devmenu.tech_locked_msg", "devmenu.console_start", "dev.assign_dev");
                break;
            case "outsource":
                Guide("devmenu.outsource", "money.contracts", true,
                    "先看「可接合同」，挑一份团队有能力按时交付的单。\n\n" +
                    "查看技能、定金和尾款条件、预计工期和最长期限。点「接单」后选符合要求的空闲团队。签约成功后回本页看合同状态、剩余工期和尾款变化。\n\n" +
                    "没有可选队伍时，查团队当前任务和技能。经典模式若显示发包区，可给开发中的自家项目付费委外，结果在项目的模块进度和开发日志里。发包失败时先查资金和项目阶段。");
                break;
            case "team":
                Guide("ui.team_manage", "manual.teams", true,
                    "先看上方待分配的项目，再找任务一栏显示空闲的团队。\n\n" +
                    "点团队名可看成员和分工。点「分配开发」时会接手待分配列表第一项，派出前先核对项目名。成功后，团队行会显示新任务，部分项目会直接打开详情。\n\n" +
                    "没有分配按钮时，检查是否还有待分配项目，以及团队是否空闲。没有团队时，可创建新团队，或用空闲员工自动组队。");
                break;
            case "employee":
                Guide("panel.all_employees_title", "manual.staff", false,
                    "先点员工姓名打开人才详情，再决定该让谁培训。\n\n" +
                    "用名册里的技能等级、疲劳和满意度作比较，底部会汇总人数与工资。想回看已离开的员工，可打开离职记录。\n\n" +
                    "点「培训」后留意成功提示和员工状态。按钮灰色就查培训是否仍在进行或处于冷却期。点击后没有成功提示时，先核对可用资金。");
                break;
            case "post_release":
                Guide("development.project.new_followup", "money.followup", true,
                    "先选一款已发售的原作。已经从桌面指定原作的，可以直接查看当前方案。\n\n" +
                    "比较每张方案卡的效果、立项费、工期和规模，卡片有可编辑选项时再按计划调整。点「立项开发」后会打开项目工作区，已有同类项目时会打开现有项目。\n\n" +
                    "按钮灰色或启动失败时，先看方案卡上的解锁要求或报价提示，再查原作资格、目标平台和资金。专用入口只列对应内容，例如 DLC 或模组工具。");
                break;
            case "publishing":
                Guide("tut.money_map.publisher.title", "money.publisher", true,
                    "先在发行邀约里挑一款游戏，再比较预期评分、宣发开销和分成。\n\n" +
                    "对有意合作的邀约点「谈判」。调分成和宣发预算时，边看对方满意度边核算自己的投入。确认报价后回到邀约列表，检查是否可签约。签约后的进度与收益在进行中的发行项目查看。\n\n" +
                    "没有可谈邀约时，看看是否能主动洽谈。入口提示未解锁就先发售两款自己的游戏。对方不满意时先重谈条件，金额合适再确认。");
                break;
            case "prediction":
                Guide("development.forecast.title", "page.forecast", true,
                    "先看本次预测是否有风口，再读顶部置信度。\n\n" +
                    "有风口时打开本页会消耗 10 点灵感。按类型或主题看下方未来六个月的方向和百分比，再把热度较高的月份与发售计划对照。页面若显示风口保险，便可核对已生效的加成。\n\n" +
                    "如果没有风口，本次不消耗灵感。灵感不足时可以先完成游戏开发，想提高置信度就研究相关 AI 科技。");
                break;
            case "finance":
                Guide("fin.finance_ops", "tut.window.ledger", true,
                    "先看月度营销预算滑条，并按现金余量决定每月能投多少。\n\n" +
                    "滑条旁会立即显示调整后的月预算。法律与网络安全保障在各自条目上查看状态和到期时间，场地保单和赔案则进入「公司保险」。\n\n" +
                    "买不了保障或投不了引擎生态项目时，先核对资金。没有引擎时先研发引擎。想确认保单状态或赔案进展，就到公司保险刷新查看。");
                break;
            case "company_insurance":
                Guide("insurance.name.desk", null, false,
                    "先选投保地点，再选承保方和保险产品。\n\n" +
                    "输入累计保额和每次事故免赔额，查看现场防护、承保范围、除外条款和保费。需要时勾上自动续保，再点「确认投保并支付」。下方保单卡会显示状态、期限和剩余保额。\n\n" +
                    "出险后向下找对应赔案。若关闭了自动提交理赔，可在事故卡对适用保单手动申请，然后查看核定额、已付金额和原因。无法投保时查地点、保额和免赔额，再看是否已有生效保单、报价已变或保费余额不足。拒赔时核对出险当天的保单和赔案原因。",
                    "insurance.offer.site", "insurance.insurer_field", "insurance.offer.product", "insurance.amount_invalid", "insurance.offer.bind", "insurance.claim.file", "insurance.claim.no_policy", "insurance.terms.current_exclusions");
                break;
            case "engine_" + nameof(EnginePage.Overview):
                Guide("devmenu.engine_title", "tut.window.engine", true,
                    "先在引擎卡片上核对版本和研发状态，再决定要创建、升级、换组还是对外授权。\n\n" +
                    "没有合适引擎时点「开发新引擎」。就绪的引擎可以点「升级」或「商业」。研发中的引擎可以点「调整研发人员」。\n\n" +
                    "进度、技术债、授权数、市占率和收入都在卡片上。研发没有推进时，查看卡片显示的团队和状态，必要时到调整研发人员页补上合适的人手。");
                break;
            case "engine_" + nameof(EnginePage.NewEngine):
                Guide("devmenu.new_engine_btn", null, false,
                    "先给新引擎输入一个未被使用的名字，再选定位。\n\n" +
                    "按所需能力逐项集成已研究科技，查看新增工期和技术债。接着选实现语言、运行时及要导出的系统，按需勾选预备语言或库，并核对报价和技术路线。\n\n" +
                    "点「启动引擎开发」后回列表看研发状态。按钮灰色时先查重名和报价里的技术限制。启动失败时确认资金能覆盖总价，并备好编程等级合计至少为 6 的合格团队。",
                    "devmenu.engine_name", "devmenu.engine_pos", "devmenu.avail_tech", "devmenu.no_tech", "devmenu.start_engine");
                break;
            case "engine_" + nameof(EnginePage.UpgradeEngine):
                Guide("devmenu.upgrade_btn", null, false,
                    "先确认页面顶端是要升级的引擎，再选至少一项尚未集成的科技。\n\n" +
                    "逐项比较追加工期和技术债。误选可以移除，或清空后重选。核对汇总再点「启动升级」。回引擎列表看进度，升级完成后才更新版本和集成功能。\n\n" +
                    "没有可加的科技时，先去研究新的可集成项目。无法启动时，查是否有空闲团队、引擎是否已在研发，以及是否有业务限制。",
                    "devmenu.avail_tech", "devmenu.all_integrated", "devmenu.start_upgrade", "dev.no_idle_team", "devmenu.back_list");
                break;
            case "engine_" + nameof(EnginePage.BizSettings):
                Guide("devmenu.bizmode_btn", "money.engine", false,
                    "先在模式下拉框里选定这款引擎的授权方式。\n\n" +
                    "闭源供内部使用，开源会发布引擎技术。买断和普通订阅填写金额，分成填写比例。使用按席位订阅时，到客户页查看计费设置。模式和本页数值改动会直接生效。\n\n" +
                    "在本页或返回列表核对授权数、市占率、声誉和收入。等不到授权时，查授权方式、定价和 AI 授权开关。运行时收费按钮只在存在适用客户时出现，确认前先看预览。");
                break;
            case "engine_" + nameof(EnginePage.Staffing):
                Guide("engine.staff.change", "page.engine_staff", false,
                    "先核对现有团队、研发状态和成员疲劳，再决定换人还是换组。\n\n" +
                    "可以撤下单个成员、临时释放整队，也可以从可接手列表指派团队、添加或调动个人。点完操作后，上方会更新队伍、成员和预计工期，交接保留研发进度。\n\n" +
                    "列表没有候选时，先查人员和团队是否空闲、是否能接手。释放队伍后如果显示等待，不要只推进时间，先重新安排人手。");
                break;
            case "engine_clients":
                Guide("r2.u03.clients", null, false,
                    "先从下拉框选一家工作室，查看对方是否正在使用这款引擎。\n\n" +
                    "设置订阅时，先选按席位还是按月总价，再填金额，核对报价和月费后确认。回商业设置可查看授权方式与收入。\n\n" +
                    "要拒绝或恢复向这家工作室提供授权，在该工作室名下操作。按钮灰色时，查看使用情况、份额变化和按钮旁的限制原因。",
                    "eng.Subscription", "r2.u03.seat", "server.monthly_cost");
                break;
            case "engine_versions":
                Guide("r2.u03.versions", null, false,
                    "先核对当前版本与历史版本的实现语言和已支持系统。\n\n" +
                    "要新增系统支持，先选运行时和一个目标操作系统，按需选预备语言或库。核对费用和工期再确认，导出完成后回这里看版本和支持系统。\n\n" +
                    "不能确认时先看系统兼容性和报价下方的原因。要停止维护时，先核对支持截止日期和预计每月节省金额，再确认对应操作。",
                    "r2.u03.export", "software.line.stop_maintenance");
                break;
            case "u03_seed":
                Guide("r2.u03.seed", null, false,
                    "先给准备孵化的新工作室输入一个名称。\n\n" +
                    "确认前核对创始人数、投资额和你获得的股份比例。提交后会打开「第二方合作协议」页，投资成功时可在下拉框里找到新工作室。签合作协议是下一步，可按需要决定。\n\n" +
                    "确认按钮灰色时，核对名称是否为空或已被使用，再看现金能否同时覆盖投资和公司要求保留的资金。提交后找不到新工作室时，先回本页刷新报价。",
                    "insurance.site.studio", "ui.employee_count", "misc.your_shares", "fix.f17.funds");
                break;
            case "u03_framework":
                Guide("r2.u03.framework", null, false,
                    "先从下拉框选一家工作室，查看它当前的合作协议或签约报价。\n\n" +
                    "签约前核对到期月份、目标作品数、优先洽谈期和费用。点确认后，本页会刷新并显示已交付作品数。想提前解除时，先看预计退款，再点现有协议下的「取消」。\n\n" +
                    "无法确认时看按钮旁的提示，并检查这家工作室是否符合合作条件、资金是否够付费用。谈具体作品可返回发行中心，进入「原创联合制作」。",
                    "r2.u03.titles", "r2.u03.firstlook", "industry.report.refunds", "fix.f17.funds");
                break;
            case "u03_original":
                Guide("r2.u03.original", null, false,
                    "先选合作工作室，再从第二个下拉框选原创联合制作或指定平台委约。\n\n" +
                    "填写作品名，选择发行方、游戏类型和主题。核对双方费用、投入人月、收入分成和目标月份再确认。签约成功后，下方作品卡会显示发行方、里程碑和目标月份。\n\n" +
                    "无法签约时，查看报价旁的提示，并核对平台与合作方资格、资金和研发产能。签约后在进行中的卡片上处理更换合作方或取消，作品交付后再查看权利。",
                    "industry.tech.negotiation.partner", "development.distribution.publisher", "dev.select_genre", "dev.select_theme", "fix.f16.no_capacity");
                break;
            case "u03_original_takeover":
                Guide("engine.staff.change", null, false,
                    "先核对作品名和箭头左侧要退出的合作方，再从下拉框选一家接手的工作室。\n\n" +
                    "比较接手后双方的费用、人月和截止月份，合适再确认。提交后会回到「原创联合制作」，在原作品卡核对项目是否继续推进。\n\n" +
                    "按钮灰色时查看报价旁的提示，检查原委约是否仍有效，以及接手方是否符合资格并有足够资金和产能。报价变化时重新打开该作品的更换页再核对。",
                    "r2.u03.work", "r2.u03.until", "fix.f16.no_capacity", "fix.f16.insufficient_cash");
                break;
            case "u03_original_rights":
                Guide("industry.catalogue.license", null, false,
                    "先看页面上方的权利人，再选买断、续作或移植许可和接受方。\n\n" +
                    "续作或移植要填写作品名。移植还需要选目标平台。页面显示承制方选项时，再选一家工作室。核对报价、目标月份和签署人后确认。勾号代表已签署。\n\n" +
                    "确认后回「原创联合制作」查看原作。若许可带出新项目，可在作品列表里跟进。无法确认时，查看签署资格、目标平台、资金或产能提示，再调整方案。",
                    "devmenu.buyout", "devmenu.sequel", "industry.catalogue.port", "fix.f16.insufficient_cash", "fix.f16.no_capacity");
                break;
            case "u03_middleware":
                Guide("r2.u03.middleware", null, false,
                    "先选要做的中间件类别，再选公司已部署的语言和目标操作系统。\n\n" +
                    "看表单下方的立项费和预计工期，核对后确认。成功启动后，本页下方已有组件列表会显示剩余工作量。可随时间推进回来查看，完成时显示「就绪」。\n\n" +
                    "无法立项时，先看报价旁的提示。重点检查语言和目标系统是否兼容、所需技术是否具备、是否有合格空闲团队，以及资金是否够。需要切回引擎时点「返回」。",
                    "r2.u03.export", "fix.f07.middleware_unavailable", "fix.f07.insufficient_funds", "devmenu.status_ready");
                break;
            default:
                _gm.RegisterLesson(_content, id, "manual.production");
                break;
        }

        void Guide(string titleKey, string previousLesson, bool offerAutomatically, string chinese, params string[] localizedKeys)
        {
            if (Loc.CurrentLangCode != "zh" && previousLesson != null)
            {
                if (offerAutomatically) _gm.RegisterLesson(_content, id, previousLesson);
                else
                {
                    var (title, text) = previousLesson switch
                    {
                        "money.engine" => (Loc.Tr("tut.money_map.engine.title"),
                            Loc.Tr("tut.money_map.engine.flow") + "\n\n" + Loc.Tr("tut.money_map.engine.cash")),
                        "manual.staff" => (Loc.Tr("manual.staff.title"),
                            Loc.Tr("manual.staff.purpose") + "\n\n" + Loc.Tr("manual.staff.steps")),
                        _ => (Loc.Tr(previousLesson + ".title"), Loc.Tr(previousLesson + ".body")),
                    };
                    _gm.RegisterPageTutorial(_content, id, title, text, offerAutomatically: false);
                }
                return;
            }

            string textForPage = Loc.UiText(chinese, string.Join("\n\n", localizedKeys.Select(Loc.Tr)));
            _gm.RegisterPageTutorial(_content, id, Loc.Tr(titleKey), textForPage, offerAutomatically);
        }
    }

    private void RegisterPublishingNegotiationGuide(Control host)
    {
        const string id = "negotiation";
        if (Loc.CurrentLangCode != "zh")
        {
            _gm.RegisterLesson(host, id, "money.publisher");
            return;
        }

        _gm.RegisterPageTutorial(host, id, Loc.Tr("deal.title"),
            "先核对窗口里的游戏和工作室，再调分成和宣发预算。\n\n" +
            "降低自己的抽成或增加宣发投入通常能提高对方满意度。边调边看下方预览，满意度达到可签约后，仍要核对自己的成本。\n\n" +
            "点「确认」后回发行中心，在原邀约下查看更新的报价和签约状态。对方不满意时可以重谈。选「取消」会关闭窗口并保留原条件。");
    }
}
