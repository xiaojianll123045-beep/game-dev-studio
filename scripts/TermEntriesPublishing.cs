internal static partial class TermEntries
{
    static partial void AddPublishing(Define add)
    {
        // Release pricing and promotion
        add("付费模式", "Price model", "决定玩家怎样付费。买断按份收款，免费游戏则可从广告和内购获得收入。", "Sets how players pay. Paid copies earn a sale price, while free games can earn from ads and purchases.");
        add("买断制", "Buy-to-Play", "玩家一次付费取得游戏。售价影响每份收入，也会影响购买意愿和口碑。", "Players pay once for the game. Price affects income per copy, demand and reviews.", "", "B2P");
        add("免费游玩", "Free-to-Play", "玩家无需先买游戏。活跃人数和变现强度会影响后续收入。", "Players can start without buying a copy. Active users and monetization intensity affect later earnings.", "", "F2P|Free+Ads");
        add("游戏内购", "In-game purchases", "玩家在游戏内另付费购买内容。它能带来额外收入，但过强的付费压力会伤害口碑。", "Players buy extras inside the game. These purchases earn revenue, but aggressive monetization can hurt reviews.", "内购", "IAP|Microtransactions");
        add("广告强度", "Ad intensity", "免费游戏的广告变现力度。调高能增加单个玩家带来的收入，也可能降低转化率和评价。", "Higher ad intensity earns more per player but can reduce conversion and review scores.", "变现强度", "Monetization intensity");
        add("发行后定价", "Manage release pricing", "调整已发售游戏的售价或付费方式。保存前可预览口碑变化，新方案从下次结算生效。", "Change how a released game is priced. Preview the review impact before saving terms for the next settlement.");
        add("限时折扣", "Limited-time discount", "在指定期间按原价减价销售。折扣结束后恢复原价，和永久改价不同。", "A temporary cut to the selling price. The list price returns when the promotion ends.");
        add("转为免费", "Make free-to-play", "永久停止这款游戏的买断销售。之后要靠免费模式取得收入，不能再恢复按份收费。", "Permanently ends paid sales for this game. Future earnings use the free model and paid sales cannot resume.");
        add("区域定价", "Regional pricing", "为不同地区分别定价。调整时要比较当地购买力、每份收入和可能发生的渠道补偿。", "Set prices by region. Weigh local purchasing power and income per copy against any price protection charges.");
        add("渠道价保", "Price protection", "降价时对受保护的渠道库存补偿差价。改价前先看报价，这笔钱也要计入降价成本。", "A price cut can require compensation on protected channel stock. Include the quoted amount in the cost of repricing.", "预计价保");
        add("宣发", "Marketing", "通过广告、试玩版等方式让玩家在发售前了解作品。积累的期待值有助于首发销售。", "Ads, demos and other promotion build awareness before release. The resulting hype helps launch sales.");
        add("宣发预算", "Marketing budget", "预留给作品推广的资金。支出会增加项目成本，需要靠后续销售收回。", "Money set aside to promote a title. Campaign spending adds to the costs sales must recover.", "立项宣发预算", "Mkt Budget|Upfront marketing");
        add("期待值", "Hype", "发售前积累的玩家关注度。宣发可以提高它，首发时能带动销量，但不代表作品评分。", "Prelaunch interest built through promotion. It boosts launch sales but is not a quality rating.");
        add("病毒式传播", "Viral marketing", "玩家自发转发宣传内容。一旦触发，同一次宣发能带来更多期待值。", "Players spread a campaign themselves. When it goes viral, the same action generates more hype.", "病毒式营销", "Went viral");

        // Publishing, licensing and contract work
        add("发行中心", "Publishing Center", "为其他工作室发行游戏的业务入口。比较预计评分、推广投入和发行分成后再签约。", "Publish games for other studios. Compare expected scores, promotion costs and your share before signing.");
        add("发行商预付款", "Publisher advance", "发行商在发售前给开发方的资金。它能缓解制作期的资金压力，后续按合同结算分成。", "Funding paid to a developer before launch. It helps cover production, with later receipts split under the deal.", "发行预付款");
        add("发行商分成", "Publisher share", "合同约定归发行商的收入比例。替其他工作室发行时，这是你收取的部分。", "The fraction of eligible revenue kept by the publisher. When publishing for another studio, this is your cut.", "发行分成|代发行分成");
        add("发行标签", "Publishing labels", "发行作品时使用的品牌标识，可为相关作品提供品牌声誉加成。", "Brand names attached to published titles. They can give those releases a reputation bonus.");
        add("版税", "Royalty", "按授权合同支付给权利人的费用。采用收入分成时，销售收入越高，应付版税也越高。", "A payment to a rights holder. Under revenue sharing, higher eligible sales mean more royalties due.", "授权分成", "Royalties");
        add("引擎授权", "Engine licensing", "允许其他工作室使用引擎。买断、订阅和分成决定授权方何时、按什么方式收款。", "Lets other studios use an engine. Buyout, subscription and royalty terms determine how and when its owner gets paid.", "", "Engine license");
        add("买断价", "Buyout price", "一次取得约定使用权的价格。与按月订阅不同，这笔授权费在购买时支付。", "A one-time price for the specified rights. Unlike a subscription, this license fee is paid up front.");
        add("订阅制", "Subscription", "按期付费以持续使用产品或内容。估算长期成本或收入时，要考虑订阅维持多久。", "Recurring payments keep access to a product or content. The length of the subscription determines total cost or revenue.");
        add("游戏库订阅", "Game library subscription", "玩家定期付费访问一批游戏。经营方收取订阅费，也要负担内容授权等费用。", "Players pay for access to a catalogue. The operator collects subscriptions and pays for content rights.");
        add("承接外包", "Take contracts", "由你的团队替客户完成工作，交付后按合同收款。接单会占用本可用于自研的团队。", "Your team does work for a client and collects the agreed payment on delivery. That team is busy until the job ends.", "外包接单|接受外包", "Take on contract work|Take a contract|Contract Work");
        add("委外开发", "Commission a project module", "由你付费请外部团队制作美术、本地化或移植版。比较报价和交付时间再发包。", "Pay another team for art, localization or a port. Compare quotes and delivery dates before commissioning work.", "模块委外开发|外包模块", "Outsource modules|Commissioning work|Outsourced module development");
        add("外包合同", "Outsourcing contract", "约定外部工作内容、期限和报酬。接单时要区分预付款和交付后才收到的尾款。", "Sets the scope, deadline and payment for outside work. Separate any advance from the balance due on delivery.");
        add("第二方委制", "Second-party commissions", "由平台方出资委托外部工作室制作作品。签约时要看清交付要求和权利归属。", "A platform owner funds a title made by an outside studio. Check delivery obligations and who keeps the rights.", "", "Second-party commission");
        add("平台移植", "Platform port", "为已发售作品制作另一平台的版本。能接触新的玩家，但要另付开发成本并满足平台要求。", "A new version for another platform. It reaches new players but needs development work and platform approval where required.");
        add("限时独占", "Timed exclusivity", "在约定期间把发行权限定给指定平台或渠道。期满前，其他受限渠道不能同步发售。", "Reserves distribution for a platform or channel for a set period. Other covered outlets must wait until it expires.", "限时独占权", "Timed exclusive");
        add("独占协议", "Exclusive deal", "把约定范围内的发行权交给一家合作方。签约前要比较合同收益和失去的其他销售机会。", "Grants one partner exclusive rights within the agreed scope. Weigh the deal against sales forgone elsewhere.", "独占发行", "Exclusive distribution");

        // Platform access and regional distribution
        add("开发者计划", "Developer program", "平台面向开发者提供的准入安排。加入可能需要缴费，取得开发资格不等于作品已获准发售。", "Platform access for developers may require a fee. Membership does not by itself clear a game for release.");
        add("发行许可", "Publishing license", "允许在指定平台或范围内销售作品的权利。拥有开发工具并不代表已经取得这项权利。", "Permission to sell within the specified scope. Owning development tools does not itself grant publishing rights.", "发行授权");
        add("准入审核", "Admission review", "平台先审核开发者能否加入。未获批准时，即使有开发工具也可能不能在此发行。", "The platform checks who may participate. Until approved, developers may be unable to publish there.");
        add("平台认证", "Platform certification", "平台检查具体版本能否发售。需要认证的版本若被退回，须按要求修改并重新提交。", "A platform checks a build before release. A returned build must be corrected and submitted again.", "发行审核");
        add("上架费", "Listing fee", "作品进入平台销售时收取的费用。估算发行成本时，先检查是否符合减免条件。", "A charge for listing a title on a platform. Check for waivers before budgeting the release.");
        add("认证费", "Certification fee", "平台检查版本时收取的费用。提交前先核对缺陷状况，以免退件后再付重审费。", "A fee for checking a build. Review defects before submitting to avoid extra fees for another review.");
        add("重审费", "Resubmission fee", "退件后再次提交版本所需的审核费用。反复退件会增加发行开支。", "A charge for submitting a returned build again. Repeated reviews can raise release costs.");
        add("年龄分级", "Age rating", "标明作品适合的年龄范围。超过平台允许的最高分级可能无法通过审核。", "Indicates the intended age group. A title above the platform’s maximum rating may fail review.");
        add("装机量", "Installed base", "已投入使用的设备或系统数量。兼容的装机量限制潜在受众，并不等于一定会购买的人数。", "Devices or systems in use. Compatible installations limit potential reach, but not everyone in that group will buy.");
        add("可服务装机量", "Addressable installed base", "现有设备中符合产品支持条件的部分。评估需求时，它比所有设备的总数更有参考价值。", "The portion of installed devices a product can support. It is a better guide to potential demand than all devices combined.");
        add("区域发行商", "Regional publisher", "在特定地区帮助作品触达买家的合作方。签约时比较覆盖能力、费用和回款时间。", "A partner that helps reach buyers in a particular region. Compare reach, fees and settlement delays.");
        add("游戏地区发行", "Regional game distribution", "按地区管理游戏的销售渠道。向外地销售前要确认渠道已开通，并计入开通费和月费。", "Manage sales access by region. Check that channels are open and budget for entry and monthly fees.", "地区发行");
        add("本土直发", "Home market access", "在本地市场直接销售的渠道。它不代表其他地区也已开放，外地销售要另查准入。", "Direct access to the home market. Other regions may still need their own distribution arrangements.");

        // Physical media, storefronts and copy protection
        add("实体介质", "Physical media", "承载游戏的实物载体。按平台选择介质并安排生产，到货入库后才能用这批货发货。", "Physical copies made for a specific platform. Orders must arrive and enter stock before they can be shipped.", "发行介质", "Physical medium");
        add("卡带", "Cartridge", "把程序存储在芯片上的实体介质。发行卡带版要核对机型、授权和备货成本。", "Physical media storing software on chips. Check the model, licensing and stock costs before ordering cartridges.");
        add("光盘", "Optical disc", "由光驱读取的实体介质。只有支持相应格式的平台才能用它发行，实体销售仍需库存。", "A disc read by an optical drive. Physical sales need a platform that supports the format and copies in stock.");
        add("软盘", "Floppy disk", "用磁性盘片存储程序的介质。发行软盘版前要确认机型支持并安排备货。", "Removable magnetic storage. Check machine support and order stock before releasing a floppy edition.");
        add("数字发行", "Digital distribution", "通过下载交付游戏，不受实体库存限制。选择仅数字时，每条发行路线都必须支持数字渠道。", "Delivers games by download without physical stock. Digital-only release requires every route to support downloads.", "数字渠道|仅数字", "Digital channel|Digital only");
        add("最低起订量", "Minimum order quantity", "一次订购实体介质至少要买的数量。即使预计销量较低，也要准备足够的采购资金。", "The smallest batch a supplier accepts. Even a small launch needs enough cash for that order.");
        add("自动补货", "Automatic restocking", "让系统代为补订实体库存。采购需要资金和运输时间，在途货物还不能卖。", "Lets the system reorder physical stock. Orders require cash and lead time, and goods in transit cannot be sold yet.", "", "Auto-restock");
        add("数字商店", "Digital store", "提供下载和销售服务的平台。经营者可从第三方交易抽成，也要承担商店的运营开支。", "A storefront for downloads. Its operator can earn fees on third-party sales while paying to run the service.", "", "Digital distribution store");
        add("商店抽成", "Store commission", "商店从销售收入中扣取的部分。对平台是收入，对发行方则会减少实际回款。", "The store’s cut of sales. It earns money for the platform and reduces receipts for the publisher.", "第三方抽成|平台抽成", "Third-party fee|Store fee");
        add("全程联网 DRM", "Always-online DRM", "通过联网验证游戏使用权的防拷贝措施。能减少盗版，但会损害性能并降低需求。", "Online checks verify the right to play. They reduce piracy at the cost of performance and demand.", "在线 DRM", "Online DRM|DRM");
        add("防拷贝保护", "Copy protection", "限制未经授权复制的措施。硬件保护会增加制造成本，在线验证也可能影响玩家体验。", "Measures against unauthorized copying. Hardware protection adds production costs and online checks can affect play.");
        add("防盗版芯片", "Security chip", "主机中用于核验正版介质的硬件。采用它时要把额外的芯片成本计入每台主机。", "Console hardware that checks authorized media. Its cost adds to the manufacturing cost of each unit.");

        // Demand and market research
        add("发售档期", "Release window", "安排作品上市的时间。假日需求和同期竞品都会影响销量，选档期时要一起考虑。", "When a title goes on sale. Holiday demand and competing releases can both affect sales.");
        add("版本重叠", "Overlapping editions", "多个版本面向同一批玩家。估算新增销量时不能把它们的潜在受众简单相加。", "Editions may compete for the same buyers. Adding their audiences together can overstate new sales.");
        add("市场饱和", "Market saturation", "相似作品过于集中，剩余需求变少。近期反复使用相同题材可能使销量下降。", "Similar releases exhaust demand. Repeating a theme too often can reduce sales.", "红海惩罚");
        add("长尾销售", "Long-tail sales", "首发高峰过去后持续产生的销售。估算作品总回报时，还要看后续月份的实际收入。", "Sales that continue after the launch peak. Include later receipts when assessing a game’s lifetime return.", "长尾收入", "Tail revenue");
        add("市场调研", "Market research", "通过调查了解玩家偏好和购买能力。用于比较立项、定价和备货方案，不是销量保证。", "Study player preferences and affordability to compare concepts, prices and stock plans. Results are not guaranteed sales.");
        add("委托调研", "Commissioned research", "付费请外部机构按约定范围调查。选择交付日期时，要确保报告赶得上决策。", "Pay an outside provider to research an agreed question. Choose delivery early enough to inform the decision.", "", "Commission research");
        add("调研可信度", "Research confidence", "衡量调研结果有多可靠。可信度低时，不宜单凭这份报告决定大规模备货。", "Indicates how much weight to give a study. Weak evidence alone is a poor basis for a large stock order.");
        add("有效样本", "Effective sample", "能为本次估计提供有效信息的样本规模。它可能小于回答人数，过小会使估计不稳定。", "The amount of usable evidence behind an estimate. It can be smaller than the respondent count, making results less stable.");
        add("抽样框", "Sampling frame", "可被抽中接受调查的人群名单或范围。未覆盖的人群可能在调研结果中缺席。", "The pool from which respondents are selected. Groups outside it may be missing from the results.");
        add("便利抽样", "Convenience sampling", "调查容易联系到的玩家。结果可能偏向活跃受访者，不宜直接当作整个市场的偏好。", "Surveys players who are easy to reach. Their preferences may not represent the wider market.");
        add("概率抽样", "Probability sampling", "按已知的入选概率抽取受访者。相较随手收集反馈，更适合估计目标群体的偏好。", "Selects respondents with known chances of inclusion. It supports broader estimates better than informal feedback.");
        add("抽样误差", "Sampling error", "只调查部分玩家带来的估计波动。两个方案的差距很小时，可能不足以判断哪个更受欢迎。", "Variation from surveying only part of the market. Small differences may not show a real preference.");
        add("消费意愿", "Purchase intent", "玩家愿意购买的倾向。即使感兴趣，预算不足或渠道未开通也可能无法成交。", "How inclined players are to buy. Budgets or unavailable channels can still prevent a sale.");
        add("可支付订单", "Affordable orders", "有购买意愿且预算足够的订单。实际成交还取决于渠道和供货能力。", "Potential orders buyers can afford. Actual sales still depend on distribution and supply.");
        add("可服务需求", "Serviceable demand", "在现有条件下能够覆盖的需求。用它估算备货规模，比直接照搬市场总人数更合适。", "Demand the business can actually reach. Use it rather than the whole market to guide stock planning.");

        // Live operations and season passes
        add("在线运营", "Live ops", "发售后持续服务玩家。免费游戏可取得运营收入，免费游戏和已托管的买断游戏都要负担团队成本。", "Ongoing service after launch. Free games can earn operating revenue, while both free and hosted paid games incur team costs.", "长线运营|游戏运营管理", "Live operations");
        add("日活", "Daily active users", "一天内活跃的玩家数。免费游戏计算广告收入时，要看实际获得服务的日活人数。", "Players active in a day. Free games earn ad revenue based on the daily players actually served.", "日活跃用户", "DAU");
        add("月活", "Monthly active users", "一个月内活跃的玩家数。月活越高，通常需要投入更多客服和反作弊预算。", "Players active in a month. A larger audience generally needs more support and anti-cheat spending.", "月活跃用户", "MAU");
        add("每用户平均收入", "Average revenue per user", "每名用户平均带来的收入。免费游戏用它结合实际日活和变现强度估算广告收入。", "Average earnings per user. Free games combine it with served daily users and monetization intensity to estimate ad income.", "每用户收入", "ARPU");
        add("差评率", "Negative review rate", "玩家评价中负面评价所占的比例。处理运营危机时，可以用它观察玩家反应。", "The share of reviews that are negative. Watch it to assess player response to a live service incident.");
        add("反作弊覆盖率", "Anti-cheat coverage", "为竞技游戏投入反作弊服务的程度。提高覆盖率会增加审核成本，但可减少作弊造成的玩家流失。", "How much anti-cheat support a competitive game receives. More coverage costs more but limits losses from cheating.");
        add("预计流失率", "Expected churn", "预计会离开的活跃玩家比例。服务中断和竞技游戏中的作弊问题都可能使它升高。", "The share of active players expected to leave. Outages and cheating in competitive games can raise it.");
        add("内容季票", "Content season pass", "玩家预付一季内容的费用。完整交付后才能确认这笔收入，未履约的托管款要退还。", "Players prepay for a season of content. Full delivery releases the payment. Otherwise held funds are refunded.");
        add("进度通行证", "Progression pass", "依赖在线服务的赛季付费内容。收入随交付月份逐步确认，未交付部分的款项会退还。", "An online season pass. Revenue is earned as months are delivered and undelivered portions are refunded.");
        add("暂停运营", "Pause operations", "暂时停止为该作提供服务，也会关闭它的联网托管。工作室的服务器方案仍单独计费。", "Stops service and hosting for the title. The studio’s server plan is still billed separately.", "停运", "Suspend operations");
    }
}
