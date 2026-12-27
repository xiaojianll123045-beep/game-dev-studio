internal static partial class TermEntries
{
    static partial void AddDevelopment(Define add)
    {
        add("项目规模", "Project scale", "作品计划制作的内容量。扩大规模会增加预算需求，也会拉长基础工期。", "How much content you plan to build. Larger projects need more funding and a longer base schedule.");
        add("基础工期", "Base schedule", "估算开发时间的起点。团队产能、组件复杂度和引擎适配都会改变完工预期。", "The starting estimate for development time. Team capacity, component complexity and engine fit affect the finish date.");
        add("项目分工", "Project leads", "按模块指定负责人。兼管多项工作会分散精力，体力不足也会降低实际发挥的技能等级。", "Assign a lead to each module. Splitting duties or working while tired reduces the skill a lead can contribute.");
        add("开发资源分配", "Resource Allocation", "在画面、音频和玩法之间分配开发投入。提高一项的比重会挤占其余两项。", "Divides development effort between graphics, audio and gameplay. Raising one share leaves less for the others.");
        add("设计方向", "Design Direction", "决定作品着重表现哪些方面。分配比例会影响评分侧重和能吸引的玩家群体。", "Sets the creative priorities of a game. The mix affects review weights and which players it appeals to.");
        add("核心玩法", "Core gameplay", "玩家反复进行的主要操作和决策。策划阶段的表现会为作品积累乐趣。", "The actions and decisions players repeat most often. Work on the design during planning builds Fun.");
        add("可玩原型", "Playable prototype", "能实际操作的早期版本。评审时可先看测试员对玩法的反馈，再决定如何调整。", "An early build testers can play. Their feedback helps you decide what to change during review.");
        add("玩法特性", "Gameplay features", "构成游戏规则的具体机制。选择时要兼顾玩法之间的配合和目标硬件的承载能力。", "Mechanics that define how the game plays. Pick features that work together and fit the target hardware.", "玩法特性组合", "Gameplay feature");
        add("玩法组合", "Gameplay combinations", "多项玩法放在一起产生的效果。搭配会改变创新、乐趣和定价前的评分。", "How mechanics interact. The combination can change Innovation, Fun and the review score before pricing.");
        add("游戏组件", "Game components", "加入项目的功能模块。组件多了会延长工期，还要检查引擎是否支持所需技术。", "Features added to a project. A larger set can extend development and may require extra engine support.", "", "Game component");
        add("功能蔓延", "Feature creep", "开发途中不断追加原计划外的功能。新增工作会挤占原定工期。", "Unplanned features added during production. The extra work puts the original schedule at risk.");
        add("灵感注入", "Inspiration infusion", "把积累的灵感花在指定开发模块上，提升该模块的表现。", "Spend stored inspiration to improve one development module.", "", "Infuse inspiration");
        add("灵感碎片", "Inspiration fragments", "可用于提升作品趣味性的创意资源。使用后会消耗库存。", "A creative resource you can spend to make a game more fun.", "", "Inspiration shard|Inspiration fragment");

        add("游戏引擎", "Game Engine", "供多个项目复用的技术基础。选引擎时要核对它是否支持游戏组件和联机需求。", "Reusable technology behind a game. Check support for your components and online features before choosing one.", "自研引擎", "In-house engine");
        add("引擎适配", "Engine fit", "引擎对项目所需功能的支持程度。缺少必要技术会降低匹配度，拖慢开发。", "How well the engine supports the project. Missing features lower the match and slow development.", "引擎匹配度", "Engine match");
        add("引擎重构", "Engine Refactor", "整理引擎内部代码，降低技术债，减少后续项目受旧问题牵累的风险。", "Rework engine code to reduce technical debt and keep old problems from slowing later projects.", "", "Engine refactoring");
        add("引擎原型", "Engine prototype", "用来验证引擎核心功能的早期版本。负责人的特长会影响原型开发速度。", "An early build for testing core engine features. The lead’s strengths affect how quickly it takes shape.", "", "Engine prototyping");
        add("代码复用", "Reuse code", "沿用旧项目的实现可以缩短开发时间，但新项目也可能带着技术债开工。", "Reusing an earlier implementation saves development time but can leave the new project with technical debt.", "复用代码", "Code reuse|Reuse prev code");
        add("技术债", "Tech debt", "赶工或沿用旧代码留下的维护负担。债务高时开发更慢、缺陷更多，可通过重构减轻。", "Shortcuts and reused code can leave extra maintenance work. High debt slows development and adds bugs. Refactoring reduces it.", "技术债务", "Technical debt");
        add("局部重构", "Partial refactor", "用一部分开发时间整理问题代码。项目技术债会下降，预计完工时间也会推迟。", "Spend development time cleaning up problem code. This reduces project debt but delays completion.", "", "Partial refactoring");

        add("质量保证", "Quality assurance", "通过测试查找会影响玩家的问题。发售前可根据测试报告决定继续打磨还是直接上线。", "Testing that reveals problems players may encounter. Use the report to decide whether to keep polishing or ship.", "QA测试|QA 测试", "QA|QA testing");
        add("程序缺陷", "Bugs", "程序行为不符合预期的问题。未修复的缺陷会增加崩溃风险，打磨可以减少缺陷。", "Faults that make software behave unexpectedly. Remaining bugs raise crash risk. Polishing helps clear them.", "缺陷", "Bug");
        add("缺陷率", "Bug rate", "开发过程中产生缺陷的频率。相同工作量下，缺陷率越高，后续通常要修的问题越多。", "How often new work introduces bugs. A higher rate leaves more issues to fix for the same amount of work.", "", "Defect rate");
        add("崩溃率", "Crash rate", "程序意外退出的风险。未修复的缺陷和积累的技术债都会推高这项风险。", "The risk of the program closing unexpectedly. Both unresolved bugs and technical debt increase it.");
        add("打磨阶段", "Polishing phase", "开发完成后集中修复缺陷的阶段。多打磨一个月能继续减少问题，但收益会逐渐变小。", "Time set aside for fixes after development. Each extra month of polishing tends to remove fewer bugs.", "打磨进度|标准打磨", "Polish phase|Standard polish");
        add("深度打磨", "Deep polish", "额外消耗灵感来修复更多缺陷。选用前要为这轮打磨留出灵感。", "Spend inspiration to fix additional bugs during polishing. Keep enough in reserve for this option.");
        add("极限打磨", "Extreme polish", "风险较高的打磨策略。临近发售时，要权衡进一步改善质量的机会和结果的不确定性。", "A high-risk polishing strategy. Weigh the chance of improving quality against the uncertainty close to release.");

        add("主开发档期", "Main development slot", "供主项目使用的开发时段。档期被占用时，可用团队的空余工时另开并行工单。", "The slot used by your main project. When it is busy, spare staff hours can still go toward parallel work orders.");
        add("开发策略", "Development focus", "决定软件开发偏重进度、品质还是稳定性。赶功能最快，其他策略可以继续修复缺陷。", "Sets the balance between speed, quality and stability. Rushing features is fastest. The other options allow more time for fixes.");
        add("无 AI 返工", "Rework without AI", "放弃已有成果，重新开发软件。确认后，开发进度和品质数据都会清空。", "Restart software development without AI. Confirming clears both progress and quality data.", "无AI返工");
        add("独立移植", "Independent port", "另派人员为目标平台重做软件。主项目有进展时，也要检查移植团队的剩余工作量。", "A separate team adapts the software for another platform. Track its remaining work alongside progress on the main project.", "独立重写", "Independent rewrite");
        add("格式兼容", "Format Compatibility", "软件能否处理其他版本或产品的文件。开发导入工具可让用户继续使用已有文件。", "Whether software can read files from another version or product. An importer lets users bring their existing files along.");
        add("导入工具", "Importer", "把其他格式的文件读入本软件的工具。开发前要确认目标格式可用，并留出工程费用。", "A tool that reads another file format. Check that the format is supported and budget for development.");
        add("大版本升级", "Major-version upgrade", "为现有软件推出重要的新版本。老用户付费升级产生的回款会单独记录。", "A substantial new release of existing software. Payments from users who upgrade are tracked separately.", "", "Major version upgrade");
        add("格式过时", "Format Obsolescence", "原有文件格式逐渐落后于用户需求。可在软件维护中检查格式兼容选项。", "The existing file format falls behind user needs. Review format compatibility options when planning maintenance.");
        add("系统过时", "Operating System Obsolescence", "软件支持的系统逐渐老旧。适配新操作系统需要安排工程投入。", "The systems your software supports are aging. Adapting to a newer system takes engineering work.");
        add("硬件过时", "Hardware Obsolescence", "软件原先针对的设备逐渐落伍。规划维护时可选择硬件优化来适应新设备。", "The hardware originally targeted by the software is aging. Hardware optimization helps adapt it to newer devices.");
        add("免费维护", "Free updates", "已发行软件向用户免费提供的更新。仍会占用员工工时，有些渠道还要收取审核费。", "Updates supplied at no charge to users. They still take staff time and some outlets charge review fees.", "免费更新", "Free update");
        add("稳定性修复", "Stability fixes", "针对已发行软件运行问题的维护。更新生效后可减少退款。", "Maintenance that addresses problems running released software. Once delivered, it helps reduce refunds.", "", "Stability fix");
        add("兼容性优化", "Compatibility update", "改善已发行软件对运行环境的支持。更新生效后可延长作品获得曝光的时间。", "Improves support for the environments users run the software on. The update keeps the product visible for longer.");
        add("内容更新", "Content update", "为已发行软件补充内容的维护方式。更新生效后可改善用户评分。", "Adds content to released software. Once the update reaches users, it can improve ratings.");
        add("停止维护", "Stop Maintenance", "结束软件的后续维护。停止后不能再为该作品安排免费更新工单。", "Ends ongoing support for the software. You can no longer schedule free update orders for it.");

        add("团队工单", "Team work order", "用员工空余工时并行开发软件、续作或免费更新。暂停可以释放工时，但仍占工单名额。", "Uses spare staff hours for software, sequels or free updates. Pausing frees hours but still occupies an order slot.", "工单|并行软件项目", "Work order|Work orders|Team work orders");
        add("预付物料", "Upfront materials", "原创和续作开单时扣除的物料费。取消工单不退这笔费用，免费更新无需预付。", "Materials paid for when an original or sequel order starts. Cancellation gives no refund. Free updates need no advance payment.", "", "Prepaid materials");
        add("分配工时", "Assign hours", "指定每位员工投入工单的时间比例。已分给项目、移植或其他工单的时间不能重复使用。", "Sets each worker’s share of time on an order. Hours committed to projects, ports or other orders cannot be assigned twice.");
        add("人日", "Person-days", "一人工作一天的工作量。工单按投入的人日累积进度，只分配部分工时会拉长交付时间。", "One person’s work for a day. Orders accumulate person-days, so part-time assignments take longer to deliver.", "", "Person-day");
        add("人月", "Person-months", "一人全职工作一个月的工作量。估算工期时要看实际可投入的人力。", "One month of full-time work by one person. Use the staff time actually available to estimate completion.", "", "Person-month|Staff-months");

        add("科技树", "Research tree", "按前置关系连接的科技路线。选中目标可以查看缺少哪些条件，以及完成后能继续研究什么。", "A map of technology dependencies. Select a target to see missing requirements and what it leads to.", "技术树", "Tech tree");
        add("前置科技", "Prerequisite technology", "研究目标所需的基础技术。缺少前置时，先在科技树查看并补齐对应分支。", "Technology required before research can begin. Follow the links in the tree to fill gaps first.", "前置技术", "Missing prerequisites|Prerequisite technologies");
        add("后续科技", "Follow-on technologies", "以当前技术为基础的研究项目。掌握这项技术后，仍要核对其他立项条件。", "Research that builds on the selected technology. Check for additional requirements before starting it.");
        add("自主掌握", "Developed in-house", "公司自己完成了这项技术的研究。科技树会将其与仅有使用权的技术区分开。", "Your company completed the research itself. The tree tracks this separately from having permission to use the technology.");
        add("世界已有", "Exists in the world", "已有公司取得这项技术。规划项目时还要确认本公司能否使用。", "Someone has already developed this technology. Check your own access before planning a project around it.");
        add("科研预算", "Research budget", "按领域分配的研究经费。实际投入受可用现金和主导团队是否在岗影响。", "Research funding divided among fields. Available cash and active leads determine how much can actually be spent.");
        add("固定月额", "Fixed monthly budget", "每月按设定金额安排科研经费。即使上月未盈利，也会按可用资金安排投入。", "Sets a monthly research target independent of last month’s profit. Spending still depends on cash available.");
        add("上月利润比例", "Share of last month’s profit", "用上月利润的一部分安排科研预算。缺少利润报告或上月没有正利润时，自动投入为零。", "Funds research from a share of prior profit. Automatic funding is zero without a profit statement or positive profit.", "", "Share of last month's profit");
        add("主导团队", "Research lead", "承担某个领域研究工作的团队。没有主导方在岗时，该领域当月不推进，也不扣款。", "A team responsible for a research field. Without an active lead, the field makes no progress and incurs no charge that month.", "科研主导方", "Research leads|Active lead");
        add("优先目标", "Priority target", "在科研领域中指定优先攻克的技术。选定后仍需满足前置条件并安排经费和人员。", "The technology to pursue first in a field. It still needs prerequisites, funding and staff.");
        add("有效投入", "Effective investment", "科研经费和拨款中实际转化为研究进展的部分。可用它判断本期研究推进情况。", "The share of research spending and grants that translates into progress. Use it to assess the work done this period.");
        add("方向可信度", "Direction confidence", "根据情报判断对手研究方向的把握程度。可信度低时，对投入和进度的估计要谨慎使用。", "How reliable the reported direction of a rival’s research is. Treat spending and progress estimates cautiously when confidence is low.");
        add("先导研究", "Pilot research", "正式推进技术路线前的小规模探索。通过原型验证判断这条路线是否值得继续投入。", "Early work that tests a research route. Prototype results help you decide whether to keep investing.");
        add("原型验证证据", "Prototype evidence", "可重复实验积累的验证结果。对照目标值可以判断研究距离原型验证还有多远。", "Results from repeatable tests. Compare them with the target to see how much validation the prototype still needs.", "", "Repeatable prototype evidence");
    }
}
