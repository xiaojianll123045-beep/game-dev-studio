using Godot;

public partial class GameManager
{
    private void RegisterSoftwarePageGuide(Control page, string id)
    {
        var (title, body, legacySource) = SoftwarePageGuide(id);
        if (Loc.CurrentLangCode != "zh" && legacySource != null)
        {
            RegisterLesson(page, id, legacySource);
            return;
        }

        RegisterPageTutorial(page, id, title, body);
    }

    private (string Title, string Body, string LegacySource) SoftwarePageGuide(string id) => id switch
    {
        "software_home" => (BusinessText("软件工作台", "Software studio"),
            BusinessText("先看主开发档期。空闲时点「规划新软件」填写方案，再到方案页点「确认立项」。已有主项目时点「打开当前项目」，这里会显示阶段、完成度、品质、缺陷和预计剩余天数。\n\n" +
                "如果「规划新软件」变灰，查看是否显示「声库正在使用主开发档期」。等主档期空出，或点「并行团队与待发行软件」安排团队工单，用人员的空余工时推进。\n\n" +
                "点「并行团队与待发行软件」也能找已交付但还没上线的软件。已经上线的作品从「已发行软件 · 销售与维护」进入作品库，查看用户数、应收、到账和维护状态。",
                ""), "tut.window.software"),
        "software_plan" => (BusinessText("规划新软件", "Plan new software"),
            BusinessText("填写「产品名称」，选择「软件种类」「兼容平台」「目标市场」和「规模」，再勾选需要的「附加功能」。例如记账软件可以加「报表统计」。如出现技术路线选项，先选一个主系统，再核对语言、引擎和其他目标系统。\n\n" +
                "在「能力投入」把程序、美术、独创性和音频配到合计 100%。参考该种类的评分权重，再从「阶段安排」为需求设计、功能开发、测试交付分别选主开发和阶段精力。提高「AI 工具占比」会缩短工期，也会降低评分和市场需求。\n\n" +
                "核对预计剩余天数和可见的技术费用，再点「确认立项」。涉及技术许可或工具采购时，立项成功才扣对应款项。进入「软件开发」并看到项目名称，即可回工作台用「打开当前项目」继续查看。\n\n" +
                "如果按钮变灰，读预计工期下方的原因。常见问题是名称空白或重名、四项投入未凑到 100%、档期已占用，或种类、兼容平台、渠道和技术条件还未满足。",
                ""), "page.software_plan"),
        "software_work" => (BusinessText("软件开发", "Software development"),
            BusinessText("看项目名称下的阶段、完成度和预计剩余天数，再看品质与缺陷。游戏时间推进才会积累进度。若显示「等待可用工时」，先确认时间未暂停，再检查阶段主开发是否可用、团队是否还有空余工时；有独立重写时，也查看移植人员和剩余工作量。\n\n" +
                "用「项目分工」检查模块分工，用「开发策略」调节速度与缺陷。「赶功能」最快。「打磨品质」和「稳定性优先」可在测试交付及开发完成后继续修复缺陷。「无 AI 返工（重置开发进度）」会清空进度和品质数据，点之前先确认是否要重做。\n\n" +
                "显示「开发完成」且进度到 100% 后，点「发行设置」核对上线条件。也可点「移至待发行货架」腾出主开发档期，之后从并行项目打开。受客户合同约束的软件要先履行交付，留意页面上的里程碑。",
                "Open the current project to check its stage, progress, remaining days and defects. If it is waiting for staff, check available hours and independent port assignments. Change Development focus to prioritize speed, quality or stability.\n\n" +
                "When development reaches 100%, open Release settings or Move to release shelf to free the main slot. Check the contract milestones for commissioned software."), null),
        "software_release" => (BusinessText("软件发行", "Publish software"),
            BusinessText("在「发行设置」选「发行市场」「盈利方式」和「发行合同」，并按页面显示设置服务器、渠道或合作方。买断填「买断定价」，订阅填「每 30 天订阅价」，广告和内购按各自模式设置数量与强度。\n\n" +
                "先看是否「可以发行」。若显示「暂不能发行」，读下方原因，检查开发是否到 100%、合同是否限制上线、价格是否合规，以及年代、渠道、系统兼容、授权或资金条件。无合适合作方时可改选「自发」。发行方的触达、分成期限和保底条款以本页为准。\n\n" +
                "若按钮显示「请提交此版本审核。」，提交时先扣送审产生的费用，审核期间等结果。通过且其他条件仍满足时，系统会自动尝试发行。无需审核时点「立即发行」。「发行费用」在正式上线时扣，设置选项或查看预测不会提交。成功后作品出现在「软件作品库」。\n\n" +
                "买断在用户下单时收费，订阅在首次订阅和每 30 天到期续订时收费。首日预计新增和渠道应收是预测。渠道应收要等结算，在「销售与维护」查看待收、已到账和服务成本。若页面列出结算日，以该日期为准。",
                ""), "money.software"),
        "software_catalog" => (BusinessText("软件作品库", "Software catalog"),
            BusinessText("先看顶部的作品数量和累计用户，再点作品名旁的「销售与维护」打开单作详情。刚发行的作品排在前面。若找不到某款软件，先去「并行软件项目」查它是否还在「待发行」货架，或回当前项目看发行审核。\n\n" +
                "「已到账」是软件已实际回款的合计，「本期应收」要等渠道结算。「累计产品损益」也会计入产品成本，查单款软件的收入、退款和支出时，在详情点「查看收支明细」。",
                "Open a title’s Sales & maintenance page to inspect its results. The newest releases appear first. Unpublished titles are still in development or on the release shelf.\n\n" +
                "Received is cash already remitted. Receivable is still due from channels. Open a title’s cashbook to check actual transactions."), null),
        "software_maintenance" => (BusinessText("软件销售与维护", "Software sales & maintenance"),
            BusinessText("在「经营报告」看新增、流失和净回款，有订阅时也看续订。再到「结算与成本」核对已到账、待收和服务成本。点「查看收支明细」核对实际到账与扣款。\n\n" +
                "在「免费维护」按目标选「稳定性修复」「兼容性优化」或「内容更新」，分别减少退款、延长曝光或提高评分。点击后看完工日。推进游戏时间，更新生效后再看已更新次数、缺陷或评分。\n\n" +
                "如果维护按钮变灰，先看这款作品是否已有维护或团队工单，或已停止维护。点了没排上或到期没完成时，检查可用工时、技术许可或渠道审核。免费维护不向用户收费，但仍需要员工工时，要求送审的渠道还可能产生审核支出。",
                "Under Free updates, choose Stability fixes to reduce refunds, Compatibility update to extend discovery, or Content update to improve ratings. Check the due day and completed update count.\n\n" +
                "If an update is unavailable, check for an active maintenance job, a team order or retirement. Use Settlement & costs and the cashbook to distinguish remittances from service expenses."), null),
        "side_projects" => (BusinessText("并行软件项目", "Team software projects"),
            BusinessText("想同时开另一项工作，点「新建团队工单」。这里最多同时保留六张未完成工单，暂停的也占名额。想看现有任务，点显示项目名称和百分比的行，进入「分配工时」或查看暂停的工单。\n\n" +
                "进度达到目标后会提示「团队已交付」。原创软件和续作会移到「待发行」，点对应的作品进入发行设置。免费更新交给已发行的原作，到作品的「销售与维护」看更新是否生效。\n\n" +
                "如果项目从进行中列表消失，按类型去货架或原作确认。待发行软件要完成发行才能出现在作品库，开新工单时支付的物料费与正式上线的发行费用分别计算。",
                "Use New team work order to start another job. Up to six unfinished orders can coexist, including paused orders. Open an existing row to inspect work or assign hours.\n\n" +
                "Team delivery sends originals and sequels to the release shelf. Free updates go to the original title. Open the shelf entry when you are ready to set up publication."), null),
        "work_order" => (BusinessText("团队工单", "Team work order"),
            BusinessText("先选「原创软件」「续作」或「免费更新」。原创填写「软件名称」，选种类、规模和盈利方式。续作先选已发行的前作，再填名称并选规模和盈利方式。免费更新只需选择已发行的原作和规模。\n\n" +
                "核对「预付物料」和「工作量」。点「安排工单」提交，若接着出现技术路线页，选好目标并核对报价，再点「确认」才正式开单。原创或续作开单时扣物料费，适用的技术费用也一并处理。免费更新不预付物料。\n\n" +
                "看到工单进度页或在「并行软件项目」看到新的一行，就可点开分配工时。按钮变灰时先看报价旁的原因，再查名称是否有效、是否已有同名软件、现金是否够、是否满六单。续作和更新必须有原作，原作已有维护或已停止维护时不能再安排免费更新。",
                "Choose Original software, Sequel, or Free update. Select a published title for a sequel or update. Review materials and person-days before choosing Schedule work order. If a technology page opens, complete the route and confirm the quote there.\n\n" +
                "Materials are charged when an order starts. Free updates have no materials charge. If scheduling is blocked, check the quote, cash, title and six-order limit."), null),
        "order_progress" => (BusinessText("团队工单进度", "Work order progress"),
            BusinessText("先看「工作量」的已完成与目标人日。按人员选 0%、25%、50%、75% 或 100% 分给本单。选项变灰时，检查此人是否已被项目分工、其他工单或移植占用。\n\n" +
                "进度不动时先确认游戏时间在推进、工单未暂停，并且有可用人员分到工时。若有独立移植，也核对它的人员和剩余工作量。要腾出工时，点「暂停并释放工时」。点「恢复开发」若提示「工时已改派，请先降低占用」，先下调本单或释放其他安排中的工时。\n\n" +
                "达到目标时会提示「团队已交付」并返回并行项目列表。原创或续作去「待发行」，免费更新回原作看维护状态。「取消工单（不退物料费）」会直接移除工单，已付物料不会退回。",
                "Work shows completed and required person-days. Assign any available hours in 25% steps. If work stalls, check that time is running, the order is active, and staff can contribute.\n\n" +
                "Use “Pause and free allocations” to release assigned hours. If hours have been reassigned, reduce allocations before resuming. Completed titles enter the release shelf, while updates go to the original title. Cancelling an order does not refund materials."), null),
        _ => throw new System.ArgumentOutOfRangeException(nameof(id))
    };
}
