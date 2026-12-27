using Godot;

public partial class GameManager
{
    private void RegisterExchangeGuide(Control host, int tab)
    {
        string id = $"exchange_{tab}";
        if (Loc.CurrentLang != 0)
        {
            string localized = tab switch { 1 => "page.portfolio", 3 => "money.margin", 4 => "money.holdings", _ => null };
            if (localized != null)
            {
                RegisterLesson(host, id, localized);
                return;
            }
        }

        var (title, text) = tab switch
        {
            1 => ("投资组合与委托",
                "先看现货市值、冻结现金、已实现和分红。现货市值是按参考价估算的持仓价值。逐只核对持有股数、可卖股数和成本。今天买入的股份要等到下个交易日才可卖，卖出挂单也会占用可卖股数。\n\n" +
                "「在途委托」显示订单号、方向、限价和剩余股数。买单余量冻结现金，卖单余量冻结股份。点该行的「撤单」只撤未成交部分，已成交的股份和款项照常结算。\n\n" +
                "撤单后看上方回执，再到「最近流水」按订单号核对成交、费用和撤单。找不到挂单时先看是否已成交或已撤销。买单解冻款退回工作室，卖单解冻后可以再次委托。"),
            2 => (BusinessText("行业新闻", "Industry news"), BusinessText(
                "新闻按日期倒序列出最近 7 个游戏日发布的消息。每条先看 D 日和标题，再看「影响 D…–D…」及正负基点。发布日和开始影响行情的交易日可能不同。基点表示影响幅度，100 基点等于 1 个百分点。\n\n" +
                "顶部的「区域经济对当前板块贡献」对应你在「行情与交易」或「融资与融券」最近选中的证券板块。要看另一个板块的区域经济贡献，先去那两页之一换证券，再回来。新闻列表仍会显示各板块和个别公司的消息。\n\n" +
                "这里仅供阅读。打开新闻不会产生账务变动。要查看实际价格、成交量和盘口，请到「行情与交易」选相应证券。",
                "Read headlines from the last seven game days, newest first. Each item lists its posting day, effective trading-day range and signed impact in basis points. The impact can start after publication.\n\nThe regional economy figure is for the sector of the last security selected in Quotes & trading or Margin & shorts. Switch security there to check another sector. This tab is read-only. Check actual prices and volume in Quotes & trading.")),
            3 => ("融资与融券",
                "选证券后，先用「转账或偿债金额」和「转入融资账户」把工作室现金划入融资账户。填整手股数（100 股一手），选 1×、1.5× 或 2×，点「融资市价买入」。融资买卖忽略限价栏，盘口须够整笔成交。卖出时用「融资市价卖出还款」，卖款先还利息和本金，余额留在融资账户。\n\n" +
                "融资日息 0.03%。开仓时担保比例至少 200%，低于 150% 会出现追保日，下个交易日仍不足可能强平。对照账户的现金、本金和利息，可用「偿还利息及本金」主动还款。要取回现金，先看可转金额再点「转回工作室」。\n\n" +
                "做融券时，先看可借股数和年费率，填股数与限价（0 为市价），点「借券卖出」。工作室缴存成交额 50% 的保证金，净卖款一并冻结。借券按自然日计费并补偿股息。点「买券归还」结算实际归还的股数，未成交部分立即撤销。净担保低于借券市值的 30% 会触发强平，强平后仍可能欠款。\n\n" +
                "成交回执显示股数、均价和费用。被拒时按回执核对交易状态、盘口深度、整手股数和资金。融资买入还要核对追保状态。融券则看可借股数、欠款和强平状态。"),
            4 => ("控股收购",
                "先选非上市标的，再填「交易后目标持股」。想把持股增至 51% 就填 51，填 0 是退出。加仓后的股比至少要达到 5%。看清现金变动和可交割日，再点「提交股权交易」。无需尽调时立即交割。\n\n" +
                "跨过 51% 控股线需尽调 3 天，现金变动达 10 万元需 5 天。待交割报价会锁定价格，款项在交割时才划转。按「待交割」给出的日期点「确认交割」，放弃可点「撤回报价」。按钮变灰或交割失败时，查报价期限、持股和可用现金。首次跨过控股线买入有溢价，减持款按估值折价 12%。\n\n" +
                "交割后核对持股和现金。新增持股在下次月结登记分红权，按「本月有分红权」判断当期份额，在月报和「累计实收」查分红。持股达到 51% 可设「下月经营政策」、立项授权续作，或在没有待交割报价且空工位足够时并入制作组并承担月薪。"),
            5 => (BusinessText("游戏公司股市", "Studio stock market"), BusinessText(
                "点「打开公司股市」查看市场指数、公司名单和市值。双击公司行打开详情。想买卖同行股份，在详情的「股份分布」找到相应股东，再点「买入」或「卖出」。成交后在那里核对持股变化，到工作室账本查买入支出或卖出收入。\n\n" +
                "要办理自己公司的 IPO 或查看发行人公告、季度财报，点「发行人治理」，到「准入与持续上市规则」查当前要求。只打开这两个入口不会下单或划款。如果同行详情没有买卖按钮，先看该公司的上市及交易状态。",
                "Select Open studio stock market to see the index and company list. Double-click a company to inspect its share distribution and find any available Buy or Sell buttons. Filled trades change your stake and studio cash. If no trade is offered, check the company’s market status.\n\nSelect Issuer governance for your own listing, issuer notices and quarterly reports. Check Eligibility & supervision for the listing requirements. Opening either screen moves no cash.")),
            _ => (BusinessText("行情与交易", "Quotes & trading"), BusinessText(
                "先从下拉框选证券，查看交易状态、价格区间和五档盘口。买入看卖盘，卖出看买盘。在「数量」填整手股数（100 股一手），「限价」填 0 按市价成交，也可填区间内的价格。对照「下单预估」的成交量、费用和需付或净收金额，再点「买入」或「卖出」。\n\n" +
                "提交后看回执里的订单号、实际成交股数、均价、费用和现金变动。买入扣成交款和费用，卖出款扣费后到账。市价余量立即撤销，限价买单余量冻结现金，限价卖单余量冻结股份。到「投资组合与委托」核对持仓、流水或撤单。\n\n" +
                "下单失败先看「下单预估」或回执的原因，核对是否休市、停牌或盘口无量，再查价格区间、整手股数、可用现金和可卖股数。当天买入的股份最快下个交易日可卖。",
                "Select a security and check trading status, price band and book depth. Enter shares in lots of 100 and set a limit within the band, or enter 0 for market. Check Order estimate before selecting Buy or Sell.\n\nThe receipt shows actual fills, fees and cash. Market remainders cancel. Limit remainders rest, reserving cash on buys or shares on sells. Check or cancel them in Portfolio & orders. Shares bought today become sellable next session. If rejected, check the receipt, your available cash or shares, and the price band and book."))
        };
        RegisterPageTutorial(host, id, title, text);
    }

    private void RegisterCompanyDetailGuide(Control host)
    {
        RegisterPageTutorial(host, "company_detail", BusinessText("公司详情", "Company details"), BusinessText(
            "先看顶部的公司状态、声望、员工、粉丝和现金。有「现金估算」标记时，金额是估计值。上市公司另显示股价和市值。有历史报价时，可将鼠标移到「股价走势」上查看各月收盘价。往下还可看已发售游戏，以及该公司有的数据和业务报告。\n\n" +
            "在「股份分布」查看股东占比，悬停占比可看股数。买入同行股份时，点卖方所在行的「买入」。卖出时，点自己所在行的「卖出」。交易完成后核对股份分布，并在工作室账本查看买入支出或卖出入账。\n\n" +
            "没有买卖按钮时，先看是否为自己的公司、股份是否可交易，以及顶部有没有停牌或退市提示。创始人一行和没有可交易股份的行不会提供买卖按钮。",
            "Review the company status, cash, reputation, staff and fans. Listed companies show their share price and market value. Hover over the price chart for monthly closes, or over a shareholder’s percentage for the share count. Release and business reports appear below when available.\n\nFor a tradeable rival, choose Buy on the seller’s row or Sell on your own row. Verify a filled trade in the share distribution and the studio cashbook. If a trade button is missing, check the company’s listing and trading status and which shareholder you selected."));
    }

    private void RegisterStudioShareOrderGuide(Control host, string title)
    {
        RegisterPageTutorial(host, "share_order", title, BusinessText(
            "先核对公司、每股报价和可交易股数。买入单还会显示卖方和最多可买股数。拖动滑块选股数，或点「全部」取本单上限。核对总价或预计实收，再点「确认买入」或「确认卖出」。点「取消」可放弃这次交易。\n\n" +
            "确认时直接按这张单的报价校验并结算，无需等待撮合。买入从工作室现金扣总价，卖款按成交额的 99% 向下取整到分。成功后委托窗关闭，「股份分布」更新。可到工作室账本查看「买入工作室股份」或「卖出工作室股份」。\n\n" +
            "「确认买入」变灰时，看金额位置显示的持股限制。若提示未成交，回公司详情核对最新报价、交易状态、持股和可用资金，再打开新单。余额很大且小额单仍失败时，可在预算和可交易股数允许的范围内增大单笔股数。",
            "Check the company, quoted price and available shares. Drag the slider or choose All, review the total cost or net proceeds, then choose Confirm buy or Confirm sell. Cancel closes the ticket without trading.\n\nA filled trade closes the ticket and updates the share distribution and studio cashbook immediately. Sell proceeds are 99% of the trade value. If confirmation is disabled, read the restriction in the total field. If the trade fails, check the latest quote, eligible shares and available cash in the company details before opening a new ticket."));
    }

    private void RegisterCompetitionGuide(Control host, int tab)
    {
        string id = $"competition_{tab}";
        if (Loc.CurrentLang != 0)
        {
            RegisterLesson(host, id, tab switch { 1 => "page.rival_history", 2 => "money.loan", _ => "tut.window.competition" });
            return;
        }
        var (title, text) = tab switch
        {
            1 => (Loc.Tr("workui.corp.history"),
                "这里倒序显示最近 10 条已记录的行动。先按年月和目标公司找到对应条目，再读结果说明。同月有多次行动时，最新的在上面。\n\n" +
                "行动记录用于查结果。行动费和可能的失败赔偿请在工作室账本核对。若刚才只打开「战略收购」的报价窗口，回报价窗口核对报价和成交条件。没有行动记录时，回「行动」确认操作是否执行，查看按钮旁的限制或弹出的反馈。\n\n" +
                "要再次行动，回「行动」查冷却、可用负责人和资金。已经执行的普通行动即使失败，也会占用该负责人当月的次数。"),
            2 => (Loc.Tr("workui.corp.credit"),
                "没有贷款时，先看可借额度。有自选报价时可设置金额和期限，有银行下拉框时可对比不同银行。勾选「浮动利率」前留意利率和月供可能随市场调整。核对报价后点带金额的「借款」按钮。直接点固定金额档位时，按该档的 12 个月方案办理。\n\n" +
                "放款成功后页面改为显示本金、利率、剩余期数和月供，现金与贷款本金同步增加。月供从工作室现金扣除，包含本金和利息，可在账本核对。已有贷款时可点带报价的「提前还款」，扣款成功后会看到还清提示。\n\n" +
                "没有借款按钮或点完未放款时，核对是否已有贷款、额度、银行风险提示，以及金额是否超出当前报价。提前还款失败时看现金是否够，或在页面刷新后核对新报价。"),
            _ => (Loc.Tr("workui.corp.actions"),
                "从上方选目标公司和行动负责人。对照各卡的费用、基础成功率、限制和可能的失败赔偿，选定后点「执行行动」。出现「战略收购」时会打开报价流程，按那里的条件继续。\n\n" +
                "普通行动执行后会弹出成败提示，也可去「行动记录」核对结果。成败都会扣行动费，部分行动失败还要付赔偿。在工作室账本查支出。执行过的负责人当月不能再负责一次。\n\n" +
                "按钮变灰先读该卡的限制。核对目标是否仍可用、行动是否在冷却、现金能否覆盖费用与可能的赔偿。没有负责人时，检查员工是否本月已执行、正在休假或外出培训。")
        };
        RegisterPageTutorial(host, id, title, text);
    }
}
