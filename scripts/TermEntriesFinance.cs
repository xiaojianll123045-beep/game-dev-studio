internal static partial class TermEntries
{
    static partial void AddFinance(Define add)
    {
        // 财报、估值与投资测算
        add("月度损益", "Monthly profit", "当月收入减去支出。借款到账能缓解资金短缺，但不算经营盈利。", "Income less expenses for the month. Borrowing adds cash without earning a profit.", "月利润");
        add("累计营收", "Total revenue", "历次销售和经营收入的总和，尚未扣除成本，不能当成可动用资金。", "Revenue accumulated before costs. It is not the cash available to spend.", "总营收");
        add("净利润", "Net profit", "收入扣除成本、费用和税款后的盈亏。折旧等项目会压低利润，但不在当期付现。", "Earnings after costs, expenses and taxes. Depreciation reduces profit without a current cash payment.", "税后利润", "After-tax profit");
        add("经常性营收", "Normalized revenue", "剔除一次性收入后的营收，是交易所判断公司能否持续经营的依据之一。", "Revenue excluding one-off receipts. The exchange uses it to assess ongoing operations.", "", "Recurring revenue");
        add("经常性利润", "Normalized profit", "剔除一次性项目后持续经营赚取的利润，影响上市资格和股东资金操作额度。", "Ongoing earnings excluding one-off items. They affect listing eligibility and payout limits.", "经常性净利润|经常性盈利", "Normalized earnings|Recurring profit");
        add("可分配利润", "Distributable profit", "本年已结算的经常性利润扣掉已分红和回购支出。实际还能花多少也受现金储备限制。", "Closed earnings this year less dividends and buybacks already paid. Cash reserves can further limit payouts.");
        add("毛利率", "Gross margin", "扣掉直接成本后，销售收入还能留下的比例。剩余部分还要负担运营费用。", "The share of sales left after direct costs. It still has to cover operating expenses.");
        add("利润率", "Profit margin", "利润占收入的比例。可用它比较不同规模业务每单位收入能赚多少。", "Profit as a share of revenue. Compare how much different businesses earn per unit of sales.");
        add("现金流", "Cash flow", "实际收付款的变化。即使账面盈利，回款太慢也可能付不起工资或月供。", "Money moving in and out. Slow collections can leave a profitable studio short of payroll or loan payments.", "现金流入|现金流出", "Cash inflow|Cash outflow");
        add("净现金流", "Net cash flow", "同一期间实际收到的钱减去实际付出的钱。负值表示这段时间消耗了现金。", "Receipts less payments over the same period. A negative figure means the activity consumed cash.", "现金净变动", "Net cash change");
        add("增量现金流", "Incremental cash flow", "只计选择该方案才会新增的收付款，用来判断方案会多占用或释放多少现金。", "Only receipts and payments caused by this choice. It shows how much extra cash the option needs or frees up.");
        add("现金储备", "Cash reserve", "为日常经营和还债预留的资金。动用过多可能使下次结算出现缺口。", "Cash set aside for operations and debt payments. Spending it can leave a shortfall at settlement.", "经营储备", "Operating reserve");
        add("应收款", "Receivables", "已确认但尚未收回的款项，到账前不能用来支付其他账单。", "Amounts owed to you. They cannot fund other bills until collected.", "应收账款", "Accounts receivable");
        add("逾期应收", "Overdue receivables", "客户过了付款期限仍未支付的部分，可能拖累现金流或形成坏账。", "Money customers still owe after the due date. It ties up cash and may become bad debt.");
        add("坏账", "Bad debt", "预计无法收回的应收款。不能再把这部分欠款当作未来回款。", "Receivables considered uncollectible. Exclude them from expected cash receipts.", "", "Bad debts");
        add("托管款", "Escrow", "暂由第三方保管的款项，要等约定条件满足后才能划给收款方。", "Funds held by a third party until the agreed conditions for payment are met.");
        add("完整成本", "Full cost", "除了新增支出，还计入内部工时等分摊成本，用来判断项目实际占用了多少资源。", "Includes allocated costs such as staff time as well as new spending. Compare the total resources each option uses.");
        add("机会成本", "Opportunity cost", "把人手、产能或资金用于当前方案而放弃的其他收益，不一定发生现金支出。", "The return forgone by committing staff, capacity or cash here instead of elsewhere. It need not be a cash expense.");
        add("资金替代收益", "Alternative return on funds", "同一笔资金投向其他用途本可获得的收益，是比较方案时的一项机会成本。", "What the same funds could earn elsewhere. Count it as an opportunity cost when comparing options.");
        add("盈亏平衡销量", "Break-even sales", "预计刚好抵消成本需要卖出的数量。与预期销量比较，可判断回本余地。", "Units needed to cover costs. Compare this with expected sales to see how much room there is for a shortfall.", "保本销量", "Break-even volume");
        add("净现值", "Net present value", "把未来收付款折算到今天，再扣初始投入。正值表示预计能覆盖投入和折现要求。", "Future cash flows discounted to today less the initial outlay. A positive value clears the assumed return threshold.", "", "NPV");
        add("回收期", "Payback period", "预计累计回款抵消投入所需的时间。越久，资金被占用的时间越长。", "How long projected net receipts take to recover the outlay. Longer periods tie up funds for longer.", "", "Payback");
        add("期望利润", "Expected profit", "按各结果发生的概率加权后的平均利润，不保证这一次能赚到。", "Profit averaged across outcomes using their probabilities. A single investment can still lose money.");
        add("盈利概率", "Probability of profit", "预计最终获利的可能性。它不反映赚赔金额，要与期望利润一起看。", "The chance of finishing in profit. Check expected profit too, since probability ignores the size of gains and losses.");
        add("资本支出", "Capital expenditure", "购建设备等长期资产的投入。付款时占用现金，相关成本可分期计入损益。", "Spending on long-lived assets such as equipment. It uses cash now while costs can enter earnings over time.", "", "CapEx");
        add("折旧", "Depreciation", "将设备等有形资产的成本分期计入费用，逐期降低账面价值，不是重复付款。", "Spreads the cost of physical assets over time. It lowers book value without charging the purchase price again.");
        add("摊销", "Amortization", "将已计入资产的开发成本分期转为费用，逐步减少报表中的开发资产余额。", "Moves capitalized development costs into expenses over time, reducing the remaining asset balance.");
        add("资产减值", "Asset impairment", "资产预计不再值账面上的金额时，差额计入损失，压低当期利润。", "A write-down when an asset no longer supports its book value. The loss lowers current profit.");
        add("账面价值", "Book value", "财报记录的资产余额，已扣除相关折旧或减值。拍卖成交价可能与它不同。", "The recorded value after applicable depreciation or write-downs. Auction proceeds can differ.");
        add("资产处置收益", "Disposal gain", "出售资产所得与账面价值之差。只有差额影响处置损益，不是整笔售价。", "Sale proceeds less the asset’s book value. Only the difference counts as a gain or loss.");
        add("净资产", "Net assets", "总资产扣除负债后归股东的账面权益，包含设备等非现金资产。", "Assets less liabilities. This book equity includes noncash assets such as equipment.", "账面净资产", "Book equity");
        add("资产负债率", "Debt / assets", "负债占资产的比例。比率越高，资产价值下降时留给股东的缓冲越小。", "Debt relative to assets. A higher ratio leaves less room for asset losses before equity is exhausted.", "", "Debt-to-assets ratio");
        add("隐性负债", "Hidden liabilities", "买下资产后可能还要承担的债务。估算竞拍总成本时要把它和报价一起考虑。", "Obligations that can come with an asset. Factor them into the acquisition cost alongside your bid.", "隐藏负债");
        add("估值", "Valuation", "对企业或资产价值的估算，是融资定价和收购报价的参考，并不等于成交价。", "An estimate of what a business or asset is worth. It guides funding and acquisition offers but does not guarantee a sale price.");
        add("息税折旧摊销前利润", "EBITDA", "未扣利息、税款、折旧与摊销的利润。适合比较经营表现，不代表可用现金。", "Earnings before interest, taxes, depreciation and amortization. Compare operations, not spendable cash.");
        add("分部加总估值", "SOTP", "分别估算各项业务的价值再合计，可与公司整体市值比较。", "Sum-of-the-parts valuation adds up separately valued businesses. Compare it with the company’s market value.");
        add("环比", "QoQ", "与紧邻的上一个统计期相比。季报中用来观察本季度比上季度有何变化。", "Change from the preceding period. In quarterly reports this compares the current quarter with the last one.", "", "Quarter over quarter");
        add("同比", "YoY", "与上年同期相比，能减少季节性销售波动对趋势判断的影响。", "Change from the same period last year. This helps separate seasonal sales swings from longer trends.", "", "Year over year");

        // 银行、税务与重组
        add("银行贷款", "Bank loans", "银行按信用和偿还能力提供资金，到账后要按约还本付息，不会稀释股权。", "Bank funding adds cash without diluting ownership, but principal and interest must be repaid on schedule.", "贷款到账", "Bank loan");
        add("授信", "Credit limit", "银行愿意提供的信贷额度，不是已到账的钱。已有借款会占用可贷空间。", "The amount a bank is willing to lend, not cash received. Existing borrowing can reduce the room left.", "授信额度|新增借款上限|最大可贷", "Additional borrowing limit|Max loan");
        add("本金", "Principal", "借入且需要归还的原款，不含利息。偿还本金才会直接减少这部分欠款。", "The borrowed amount excluding interest. Paying down principal reduces the underlying debt.");
        add("月利率", "Monthly interest rate", "每个月计算利息使用的比例。比较不同贷款前要先看清是月利率还是年利率。", "The rate used to calculate a month of interest. Check the time unit before comparing it with annual quotes.", "", "Monthly rate");
        add("浮动利率", "Floating interest rate", "贷款利率会随基准调整。基准上升时，要为以后的还款多留现金。", "The loan rate changes with its benchmark. A rise can increase future payments.");
        add("月供", "Monthly payment", "贷款每月应还的本息。规划预算时要与工资、租金等固定支出一起预留。", "Principal and interest due each month. Allow for it alongside payroll and rent.", "按期还贷", "Loan installment");
        add("总利息", "Total interest", "整个还款期内除本金外要付的借款费用。月供较低并不一定意味着总利息较少。", "The cost of borrowing over the full term, excluding principal. Smaller monthly payments need not mean less interest.");
        add("贷款展期", "Loan extension", "把偿还期限往后延，减轻近期还款压力，但本金仍须归还，还应比较总利息。", "Extends the repayment schedule to ease immediate pressure. Principal remains due, so compare total interest too.", "", "Extend loan");
        add("贷款逾期", "Loan overdue", "到期未能还款。欠款会累积，持续拖欠还可能损害公司声誉。", "A scheduled payment was missed. Arrears accumulate and repeated misses can damage reputation.");
        add("抵押", "Mortgage", "以资产为借款提供担保。资产权属和抵押条件会限制能借到的金额。", "An asset backs the loan. Ownership and collateral requirements limit what you can borrow.", "抵押贷款");
        add("抵押比例", "Collateral ratio", "抵押物价值相对借款的比例。若达不到银行要求，须增加担保或少借一些。", "Collateral value relative to borrowing. A shortfall calls for more security or a smaller loan.");
        add("过桥贷款", "Bridge loan", "临时填补资金缺口的借款。接受技术与发行救急贷款后，涨薪会暂时受限。", "Short-term funding for a cash gap. The technology and distribution rescue loan temporarily restricts pay raises.");
        add("公司债券", "Corporate bond", "向投资者借钱发行的债券，不让渡股权，但要为利息和到期还本留足现金。", "Debt issued to investors. It preserves ownership but requires cash for interest and repayment at maturity.", "公司债发行|债券", "Bonds");
        add("未偿债务", "Outstanding debt", "尚未清偿的借款等债务，会占用融资空间，也会影响偿债评估。", "Borrowing and other obligations still unpaid. They affect borrowing capacity and solvency checks.", "现有债务");
        add("净债务", "Net debt", "从债务中扣除可用于还款的现金。净债务过高可能触发持续上市复核中的偿债风险。", "Debt less available cash. High net debt can trigger a solvency warning during listing reviews.");
        add("偿债风险", "Solvency risk", "现金相对到期债务不足的风险。持续未通过偿债复核，上市公司可能面临停牌。", "The risk of lacking cash to pay debts. Repeated failed reviews can suspend trading in a listed company.");
        add("债务重组", "Debt restructuring", "调整债权的偿还方式或期限，让公司有机会继续经营。不同方案会改变还款或持股安排。", "Changes how or when creditors are paid so the company can keep operating. Plans can alter payments or ownership.");
        add("债转股", "Debt-to-equity swap", "债权人用债权换取新股。公司减少欠款，原股东的持股比例则会下降。", "Creditors exchange claims for new shares. The company owes less but existing owners are diluted.", "", "Convert debt to equity");
        add("破产重组", "Bankruptcy restructuring", "公司无力照常偿债后重整业务和资产，部分恢复期收入可能要分给债权人。", "A distressed company reorganizes operations and assets. Creditors may receive a share of recovery income.", "", "In restructuring");
        add("破产资产拍卖", "Bankruptcy auctions", "通过竞价出售破产企业的资产。出价前要核对底价、隐性负债和剩余使用期。", "Assets of failed businesses go to auction. Check the reserve, hidden liabilities and remaining useful life before bidding.");
        add("流拍", "Unsold at auction", "拍卖结束时没有合格出价成交，标的不会转给竞买人。", "The auction closed without a qualifying sale. No bidder takes ownership.");
        add("企业所得税", "Corporate income tax", "按公司应税利润计算的税款。可用亏损和合规研发扣除会影响最终税额。", "Tax on taxable company profit. Eligible losses and research deductions can reduce the amount due.", "所得税", "Income tax");
        add("应缴税款", "Tax payable", "按税务规则核定需要支付的税额。与已缴金额对照可判断还要预留多少现金。", "Tax assessed under the applicable rules. Compare it with tax already paid to budget for settlement.");
        add("已缴税款", "Tax paid", "已经实际付出的税款，和报表中本期确认的税费可能不相等。", "Tax actually paid. Payment timing can make it differ from the tax expense reported this period.");
        add("进口关税", "Import tariffs", "货物进口时征收的税，增加进口零件到手成本，可能改变供应路线的选择。", "A charge on imported goods. It raises landed costs and can change which supply route is cheapest.", "关税", "Customs duty|Import duty");
        add("增值税", "VAT", "对商品或服务增值环节征收的税。进口环节先支付的税款可能要等退税后才收回。", "Value-added tax on goods and services. Import VAT can tie up cash until a refund arrives.", "", "Value-added tax");
        add("进口增值税退税", "Import VAT refund", "退回符合条件的进口增值税。尚未实际退回的部分仍占用资金。", "Recovery of eligible tax paid on imports. Pending refunds still tie up cash.");
        add("汇兑损益", "FX", "汇率变化使外币款项折成本币后的价值发生变化，差额可增加或减少利润。", "Foreign exchange gains or losses arise as currency values change. They can raise or lower reported profit.", "", "Foreign exchange gain");
        add("产业补贴", "Industry subsidy", "按项目条件拨付的公共资金。通过验收可收到尾款，违约则可能要退回已拨款项。", "Public funding tied to project terms. Passing review releases final payment; a breach can require repayment.");
        add("政府基金", "Government fund", "以股权换取公共资金的融资渠道。申请时要考虑总部所在地的新增就业承诺。", "Public funding in exchange for equity. Account for the net hiring commitment in the headquarters region.");

        // 股权融资与上市治理
        add("实缴资本", "Paid-in capital", "股东实际投入公司的资本。可用来判断出资规模，余额还要看之后的经营收支。", "Capital actually contributed by owners. Subsequent operations determine how much cash remains.");
        add("股权融资", "Equity financing", "以股份换取资金。公司不必按月还本，但原股东的持股比例可能下降。", "Raise cash in exchange for shares. No monthly principal payments are due, but existing owners can be diluted.", "股票发行融资", "Share issuance");
        add("天使轮", "Angel round", "早期投资人出资换取股份。签约前可比较到账资金和创始人剩余持股。", "Early investors provide cash for shares. Compare the proceeds with the founder stake remaining after the deal.");
        add("风险投资", "Venture capital", "投资人以资金换取成长中公司的股权，可能附带董事席位和经营要求。", "Investors fund growth in return for equity. The deal may include board seats and operating targets.", "风险投资轮|私募风险投资", "Venture round|Private venture placement");
        add("私募股权轮", "Private equity round", "面向特定投资人发行股份融资。比较各轮报价时要同时看估值和投资人条款。", "Shares are placed with selected investors. Compare valuation and investor terms across funding offers.", "私募融资", "Private funding");
        add("投资方要求", "Investor mandate", "接受资金时承诺的经营目标或限制。签约前要看清达标条件和期限。", "Targets or restrictions accepted with funding. Check both the conditions and the deadline before committing.", "投资人条款", "Investor terms");
        add("股东名册", "Shareholder register", "记录各股东持有的股份，用来核对分红归属和表决权分布。", "A record of share ownership. Check it to see how payouts and voting power are divided.");
        add("表决权", "Voting rights", "股东参与公司决策的投票权。支持票不足时，融资或收购提案可能无法通过。", "Votes shareholders can cast on decisions. Funding or acquisition proposals may fail without sufficient support.");
        add("创始人持股", "Founder stake", "创始人拥有的股份占总股本的比例。增发新股可能削弱创始人的控制力。", "The fraction of shares held by the founder. Issuing more shares can reduce the founder’s influence.", "", "Founder ownership");
        add("总股本", "Shares outstanding", "公司已发行且尚未注销的股份总数，用来计算持股比例和市值。", "All issued shares still in existence. This count determines ownership percentages and market capitalization.");
        add("公众股", "Public float", "由公众持有并可交易的股份。上市和回购时都要留意最低流通要求。", "Shares available for public trading. Check the minimum float when listing or repurchasing shares.", "流通股|公众持股", "Public %");
        add("首次公开发行", "IPO", "公司首次向公众发行股票。成功后可获得募集资金，创始人持股比例也会改变。", "The first public sale of company shares. A successful offering raises cash and changes the founder’s ownership percentage.", "", "Initial public offering");
        add("审计费", "Audit fee", "提交上市申请时支付的审核费用。即使撤回申请或审核失败也不退还。", "A fee paid when filing to list. It is retained if the application fails or is withdrawn.");
        add("招股价", "Offer price", "公开发行时投资者每股支付的价格。结算估值不足以支持定价时，招股可能失败。", "Price per share offered to investors. The offer may fail if the settlement valuation cannot support it.", "发行价", "Issue price");
        add("股票发行费用", "Issue costs", "发行股票发生的费用，从总募资中扣除后才是本次发行实际到账的金额。", "Costs deducted from gross funds raised to calculate the cash received from issuing shares.");
        add("增发融资", "Issue new shares", "上市后再发行股票筹资。额度受近期盈利和发行间隔等限制，也会稀释原有持股。", "Sell additional shares after listing. Earnings and time since the last issue limit the amount, and existing stakes shrink.", "增发", "Shares to issue");
        add("回购并注销", "Buy back and retire", "公司出钱买回公众股并注销。总股本减少，未卖出股份的股东持股比例上升。", "The company buys public shares and cancels them. Remaining shareholders own a larger fraction of a smaller share count.", "回购股数|可回购", "Shares to retire|Buyback limit");
        add("现金分红", "Cash dividend", "公司把现金分给有分红权的股东。股东收到股息，公司可用现金随之减少。", "Cash paid to eligible shareholders. Recipients earn dividend income while the company’s available cash falls.", "股息|分红", "Dividend|Dividends");
        add("市值", "Market Cap", "公司市值等于股价乘以总股本。持仓市值只计算手里的股份，都不代表现金余额。", "Share price times shares outstanding for a company, or shares held for a position. A price change does not move cash.", "", "Market capitalization");
        add("季度财报", "Quarterly reports", "按季度披露营收、利润、现金和债务。上市公司缺报也会计入未达标季度。", "Quarterly figures for revenue, profit, cash and debt. A missing report counts as a failed quarter for listed companies.", "季报", "Quarterly report");
        add("持续上市规则", "Continuing requirements once listed", "挂牌后仍须通过偿债、经营和信息披露复核。持续不达标可能被停牌或退市。", "Listed companies face ongoing solvency, operating and disclosure checks. Repeated failures can lead to suspension or delisting.", "", "Eligibility & supervision");
        add("停牌整改", "Suspended for remediation", "交易暂停，等待公司纠正持续上市问题。复核仍未通过时可能终止挂牌。", "Trading stops while the company addresses listing failures. An unsuccessful review can lead to delisting.");
        add("重新挂牌", "Relisting", "退市后以原有股本恢复交易。不会增发或新增募资，创始人持股比例保持不变。", "Trading resumes in existing shares after delisting. No new funds are raised and founder ownership stays unchanged.");
        add("退市", "Delisting", "证券退出交易市场，不能继续正常买卖。交易所持仓按退市规则清算。", "Normal trading ends. Exchange positions settle under the rules for the departing security.", "终止挂牌", "Delisted");
        add("收购溢价", "Acquisition premium", "为了取得控制权，在原有估值之上多付的金额。准备收购资金时要把它算进去。", "Extra consideration above the base valuation to acquire control. Include it in the purchase budget.", "控股溢价", "Control premium");
        add("尽调", "Due diligence", "交割前核查目标公司的估值与经营情况。跨越控股线或大额交易须等待核查。", "A review of valuation and operations before closing. Large offers and changes of control require time for review.", "尽职调查", "Reviewed valuation");
        add("股权交割", "Stake settlement", "确认交易并完成股权和款项的转移。待交割报价须在有效期内确认。", "Ownership and cash change hands at closing. Confirm a pending offer before its window expires.", "交割", "Closing day");

        // 交易所、现货与信用交易
        add("证券交易所", "Stock exchange", "按市场报价买卖证券的场所。这里和游戏公司股市共用工作室资金。", "A market for trading securities. It draws on the same studio cash as the studio stock market.");
        add("投资组合", "Portfolio & orders", "汇总持有的证券及未结委托。核对持仓价值时要区分已成交股票与冻结资金。", "A view of holdings and outstanding orders. Distinguish shares already purchased from cash reserved for orders.");
        add("停牌", "Trading suspension", "证券暂时停止交易。持仓仍在，但暂停期间不能靠出售这只证券回笼资金。", "Trading pauses temporarily. You still hold the shares but cannot sell them for cash during the suspension.");
        add("五档盘口", "Order book", "按价格列出最接近成交的买卖报价与股数。大单可能需要跨多个价位成交。", "Shows the best bid and ask levels and quantities. Large orders may fill across several prices.", "盘口");
        add("买一", "Best bid", "当前买方愿意出的最高价。立即卖出时先看该价位能接下多少股。", "The highest current bid. Check how many shares can be sold at this price before placing a large sale.");
        add("卖一", "Best ask", "当前卖方愿意接受的最低价。买入量超过该档股数时可能需要付更高价。", "The lowest current asking price. Buying more than this level offers may cost more per share.");
        add("买卖价差", "Bid-ask spread", "最低卖价与最高买价之间的差。价差越大，立即买入再卖出的损失通常越大。", "The gap between best ask and best bid. A wider gap makes an immediate round trip more expensive.");
        add("成交量", "Trading volume", "期间内已实际成交的股数，不包括仍在等待成交的挂单。", "Shares actually traded during the period. Orders still waiting in the book do not count.");
        add("市价单", "Market order", "按盘口可成交的报价立即交易。现货市价单未成交的部分会撤销，不会继续排队。", "Trades immediately against available prices. Unfilled quantities on spot market orders are cancelled.", "市价余量|按市价", "Market remainders");
        add("限价单", "Limit order", "指定最高买价或最低卖价。现货限价单没成交的部分可留在盘口等待。", "Sets the most you will pay or the least you will accept. Unfilled spot quantities can wait in the book.", "限价", "Limit price|Limit buy order|Limit remainders");
        add("在途委托", "Open orders", "尚未完全成交或撤销的指令。余单可能继续占用现金或可卖股数。", "Orders still awaiting a fill or cancellation. They may reserve cash or shares until resolved.", "挂单", "Resting orders");
        add("撤单", "Cancel order", "取消尚未成交的数量，释放相应冻结资金或股份。已经成交的部分不会撤回。", "Cancel the unfilled quantity and release reserved cash or shares. Completed trades stand.");
        add("冻结现金", "Cash reserved", "为未成交买单预留的资金。撤单或成交结算后，多余部分才可另作他用。", "Cash set aside for open buy orders. Any excess becomes available after cancellation or settlement.", "资金冻结");
        add("现货持仓", "Spot holdings", "实际买入并持有的股票。新买入的部分要等到下一个交易日才能卖出。", "Shares bought outright. New purchases cannot be sold until the next trading day.");
        add("现货市值", "Spot market value", "按当前价格估算的现货持仓价值，实际卖出所得还会受盘口和费用影响。", "Current marked value of shares held outright. Sale proceeds depend on market depth and fees.", "", "Spot value");
        add("清算价", "Settlement price", "退市等结算事件采用的价格，用来计算持仓回款或还券所需金额。", "Price used to settle positions at events such as delisting. It determines proceeds or the cost of covering borrowed shares.");
        add("融资账户", "Margin account", "用自有资金作担保借钱买股。借款产生利息，股价下跌还会降低担保比例。", "Borrow against your own funds to buy shares. Interest accrues, and falling share prices reduce coverage.", "融资买入|融资市价买入", "Buy at market on margin");
        add("担保比例", "Margin coverage", "融资账户资产与本息债务之比。低于要求时须补充担保，否则可能强制卖出。", "Margin account assets relative to principal and interest owed. Inadequate coverage can trigger a call or forced sale.", "", "Initial coverage|Required coverage");
        add("追保", "Margin call", "担保不足后补足差额的要求。下个交易日仍不达标时，可能按盘口可成交数量强平。", "A demand to restore coverage. A shortfall at the next session can trigger forced sales against available bids.", "", "Call day");
        add("强制平仓", "Forced liquidation", "担保不足时系统强制卖出股票或买回借券。成交取决于盘口，结算后仍可能欠款。", "Insufficient collateral can force sales or purchases to close positions. Fills depend on market depth and may leave debt.", "强平", "Forced cover");
        add("融券账户", "Stock borrowing", "借股票卖出后再买回归还。卖款被冻结，持有期间还要支付借券费和股息补偿。", "Borrow shares to sell and later return them. Proceeds stay locked while borrowing fees and dividend obligations accrue.", "融券", "Margin & shorts");
        add("借券卖出", "Sell short", "卖出借来的股票，期望以更低价格买回。股价上涨反而会增加还券成本。", "Sell borrowed shares hoping to buy them back for less. A price rise makes it more expensive to return them.", "融券卖出", "Short sale");
        add("买券归还", "Buy to cover", "买回股票归还出借方，减少融券持仓。没有成交的数量仍需归还。", "Repurchase shares to return them to the lender. Any unfilled quantity remains outstanding.");
        add("借券费", "Borrow fees", "借入股票按自然日产生的费用。持有时间越长，股价下跌带来的收益越容易被费用抵消。", "A daily cost of borrowing shares, including nontrading days. Longer positions need larger price declines to offset fees.", "", "Annual borrow rate");
        add("股息补偿", "Dividend compensation", "借来的股票分红时，融券方要补给出借人相应股息，这会增加做空成本。", "When borrowed shares pay dividends, the short seller owes an equivalent payment to the lender.");
        add("还券市值", "Short liability", "按当前价格估算买回全部借券所需的金额。股价越高，担保压力越大。", "Estimated cost of buying back all borrowed shares at current prices. Rising prices put more pressure on collateral.");
        add("保证金", "Collateral", "为交易或履约预先锁定的资金，解除担保前不能自由使用。", "Funds pledged to secure an obligation. You cannot freely spend them while they are locked up.", "冻结抵押", "Bond escrow");
        add("基点", "Basis point", "一个基点是百分之一个百分点。用来表示利率或板块涨跌幅等比例的细微变化。", "One hundredth of a percentage point. It expresses small changes in rates or sector returns.", "", "Basis points|bp");

        // 公司保险
        add("公司保险", "Company insurance", "公司缴纳保费，把约定事故造成的部分损失转给保险人。赔付取决于险种和保单条款。", "The company pays for protection against specified losses. Policy terms determine which costs the insurer pays.");
        add("财产险", "Commercial property", "为承保事故造成的公司财产损失提供赔偿。投保时要核对事故原因和财产类别。", "Covers business property damaged by insured events. Check both the cause and the type of property covered.");
        add("电脑设备险", "Computer equipment insurance", "针对公司电脑设备的保险。事故原因和损坏设备都符合条款时才能获赔。", "Protection for company computers. Both the equipment and the cause of damage must qualify for payment.", "", "Company computer equipment");
        add("营业中断险", "Business interruption", "承保事故造成停业时，可就有凭证的停业损失申请赔偿。", "Pays toward documented losses when a covered incident interrupts operations.", "停业损失", "Interruption loss");
        add("雇员工伤险", "Occupational injury", "员工因工受伤时，保险可分担合同约定由公司承担的工伤费用。", "Helps pay eligible employer costs when an employee is injured at work.");
        add("全公司统保", "Company-wide blanket cover", "用同一份保单保障多个可投保地点。各地点的风险会影响报价，赔款共用保单限额。", "One policy covers multiple eligible sites. Their risks affect pricing and claims share the policy limit.");
        add("投保告知", "Application declaration", "投保时如实说明消防、安防和整改情况。隐瞒重要事实可能导致保单失效。", "Report fire protection, security and corrective notices accurately. Withholding material facts can void the policy.");
        add("承保原因", "Insured perils", "保单列明的事故原因。即使财物受损，原因不在约定范围内也不能获赔。", "Events named in a policy. Damage from an excluded cause does not qualify for payment.");
        add("保费", "Insurance premium", "购买保障要支付的钱。保额、地点风险、出险记录和免赔额都会影响报价。", "The price of cover depends on the limit, site risk, past losses and deductible.", "保险费用", "Commercial insurance premium");
        add("免赔额", "Deductible", "每次事故中由公司先自行承担的金额。提高免赔额可能降低保费，但小额损失更难获赔。", "What the company absorbs per incident. A higher deductible can lower premiums but leaves more small losses unpaid.");
        add("免赔系数", "Deductible factor", "免赔额对保费报价的调整倍数。系数越低，同等条件下保费越低。", "A multiplier reflecting the deductible choice. A lower factor reduces the quoted premium, all else equal.");
        add("保单累计保额", "Aggregate policy limit", "整份保单在保障期内最多赔付的总额。多次事故共用这一上限。", "Maximum total payout across all covered incidents during the policy term.", "保单累计限额|累计保额");
        add("剩余保额", "Available limit", "保单累计限额中尚未用掉的部分。即使核实损失更高，赔款也受它限制。", "The unused portion of the policy limit. It caps further payments even when eligible losses are larger.");
        add("出险记录", "Claims experience", "以往发生保险事故的记录，会影响以后投保和续保的价格。", "Previous losses influence how the insurer prices new cover and renewals.");
        add("理赔申请", "File claim", "出险后向保险人申报损失。提交后还要核查，申请金额不一定等于到账赔款。", "Submit a loss for review. The amount claimed may differ from the eventual payment.", "提交理赔", "File claims automatically");
        add("他保抵扣", "Other cover", "同一笔损失已由其他保单承担的部分，要从本次可赔金额中扣除。", "The portion of a loss already covered by another policy is deducted to prevent duplicate payment.");
        add("核赔", "Approved indemnity", "保险人核查损失并扣除其他保险、免赔额和超限部分后认可的赔款。", "Payment approved after allowing for other cover, the deductible and policy limits.", "核定应付");
        add("保险欺诈", "Insurance fraud", "故意虚报损失会危及理赔，还可能损害声誉并导致保险人暂停承保。", "Fabricating losses jeopardizes payment and can damage reputation or cause the insurer to refuse future cover.");
        add("批改保单", "Amend policy", "在保障期内调整保额或免赔额。保费差额按剩余保障时间结算。", "Change the limit or deductible during the term. The premium difference is prorated for the remaining cover.");
        add("退保", "Cancel policy", "提前终止保单，按剩余期限结算保费，并停止自动续保。之后的新事故不再受保。", "Ends cover early, prorates the premium and stops automatic renewal. Later incidents are no longer covered.");
        add("续保", "Policy renewal", "保障期满时按现行条款重新投保。要为新报价留足资金，以免保障中断。", "Continue cover under current terms. Keep enough cash for the new quote to avoid a lapse.", "", "Quote renewal");

        // 区域经济与开局指标
        add("国内生产总值", "Gross domestic product", "一个经济体在一定时期内生产的最终产品和服务总值。可用来比较地区经济规模。", "Total value of final goods and services produced in an economy over a period. Compare regional economic size.", "", "GDP");
        add("实际 GDP 增长", "Real GDP growth", "扣除价格变化后的经济增长。可帮助判断开局地区的产出是否在扩大。", "Growth in domestic output after adjusting for prices. It shows whether a starting economy is expanding.", "实际GDP增长");
        add("人均国民总收入", "GNI per capita", "居民取得的国民总收入除以人口，可用于对比地区收入水平，不能直接当作玩家预算。", "National income per resident. Compare regional incomes while allowing for differences in actual player budgets.");
        add("消费价格通胀", "Consumer price inflation", "居民购买的商品和服务整体涨价的速度。工资不变时，通胀越高，购买力下降越快。", "How quickly consumer prices rise. With wages unchanged, higher inflation erodes purchasing power faster.", "通胀", "Inflation");
        add("消费价格指数", "CPI", "反映一篮子消费品和服务的价格变化。游戏里的同款科技商品样本只覆盖部分消费。", "The consumer price index tracks a basket of goods and services. The game’s matched tech products cover only part of that basket.", "", "Consumer price index");
        add("样本失业率", "Sample unemployment rate", "行业样本中求职未就业者占劳动力的比例。可用于观察用工松紧，范围仅限样本。", "The share of the sampled workforce seeking work. Use it to assess hiring conditions within the industry sample.");
        add("价格指数", "Price index", "用同款科技商品的成交价观察相对开局的涨跌。指数上升表示样本商品整体变贵。", "Tracks matched consumer tech prices against their starting level. A rise means the sampled products cost more.");
        add("匹配商品数", "Matched products", "在比较期都有成交记录的同款商品数量。样本越少，个别商品越容易影响价格走势。", "Products traded in both periods. With fewer matches, individual products can sway the price trend more.");
        add("名义工资指数", "Nominal wage index", "用开局工资作基准衡量工资变化。要与物价一起看，才能判断购买力是否提高。", "Tracks wages against their starting level. Compare with prices to see whether purchasing power has improved.");
        add("实际购买力", "Real purchasing power", "收入在当地价格下能买到多少商品。可用来比较不同地区消费者能否负担同一售价。", "How much local income can buy at local prices. Compare affordability across regions at the same selling price.", "购买力", "Purchasing power");
        add("常价终端消费", "Final spending at base prices", "用固定的基期价格计算终端消费，便于分辨增长来自购买数量还是涨价。", "Final purchases valued at fixed base prices. This separates changes in quantities from changes in prices.");
        add("实际产出增长率", "Real output growth", "剔除价格变化后产出的增减速度。可用于识别当地业务活动扩张或收缩。", "Change in output after removing price effects. It helps identify regional expansion or contraction.");
        add("领先指数", "Leading index", "尝试提前反映经济走势的指标。月报含噪声，适合结合后续实际产出判断。", "An early signal of economic direction. The monthly reading is noisy, so compare it with subsequent output.");
        add("企业负债", "Corporate debt", "观测企业尚未偿还的债务。结合违约情况，可判断当地企业面临的偿债压力。", "Outstanding obligations of observed firms. Read alongside defaults to assess regional debt pressure.");
        add("写字楼空置率", "Office vacancy rate", "办公空间中尚未被使用的比例。空置率较高通常意味着当地办公需求偏弱。", "Share of office space sitting vacant. A high rate suggests weaker local demand for offices.");
        add("信贷违约潮", "Credit defaults", "多家借款企业集中无法履约，提示当地资金周转和回款风险上升。", "A cluster of borrowers failing to pay. It signals greater local financing and collection risk.");
        add("经济衰退", "Recession", "经济活动持续收缩。规划扩产或销售时，应考虑需求增长放缓的风险。", "A sustained contraction in activity. Allow for weaker demand when planning sales or expansion.");
        add("产能过剩", "Excess capacity", "可生产的数量超过市场能消化的数量。扩产前要留意闲置设备和积压库存。", "Capacity outstrips demand. Check for idle equipment and unsold stock before expanding.");
    }
}
