# 证券交易所移植与回归

游戏入口为经营中心 → 证券交易所。行情页的限价用元输入，市价填 0。一手为 100 股，买入后下一交易日可以卖出。投资组合页可以撤销未成交的余量。

## 源码对照

源项目为 `E:\编程\Ai\软件开发大师`，Java 包为 `com.studiomaster.xiaojian`。

| 源文件 | Godot 实现 | 对照点 |
| --- | --- | --- |
| StockCatalog、StockExchange、StudioIndustryNews | ExchangeCatalog、ExchangeModel | 123 个稳定证券代码、12 个行业、发行价、行业及公司消息、生效窗口、上市、停复牌、除息与退市清算。交易所采用移植版的行情生成公式。 |
| StockDepth、StockExchange | ExchangeTrading、ExchangeModel | 五档量价、价格和时间优先、集合竞价、限价跨时段部分成交、冻结及撤单、市价余量撤销、T+1、按整笔累计收佣。 |
| StockCandleChart、StockMarketDialog.chart、StockExchange.baselineHour | ExchangeTape、ExchangeDeskChart | 每个交易日存开高低收和成交量，最多保存 260 日。日 K 范围 15、60、120、260，小时 K 范围 14、35、70、140。点击或方向键查看单根数据。 |
| StudioMargin、StudioShortSelling | ExchangeRisk | 融资子账户、100% / 150% / 200% 杠杆、按自然日计息、200% 开仓与 150% 维持担保要求。融券冻结卖款、50% 初始保证金、30% 维持保证金、借券费、股息补偿与强平欠款。现货、融资和融券共用对手方深度。 |
| StudioAcquisitions | ExchangeHoldings、ExchangeDeskAccounts | 十家私募标的、51% 控股、报价锁定、尽调及交割、16% 控股溢价、12% 退出折价、三种利润政策、月度派息、制作组入编与授权续作。 |

## 主游戏接入

- `ShowExchangeDesk()` 构建中英页面。`BusinessDaily` 更新价格、盘口、持仓和图表，保留订单输入框。
- `ExchangeAdvanceDay()` 使用从 1 开始的 `BusinessDay`。一个交易日到来时先处理隔夜权益，再处理开盘竞价与 09:00 至 15:00 的七个时段。新单使用最新时段的剩余深度。每根小时线由该日行情和已保存的种子确定，小时开收连续，合计成交量等于日成交量。
- `ExchangeSave()` 输出 JSON 对象文本。`ValidateExchange(json)` 与 `ExchangeLoad(json)` 共用解析器。空串在当前经营日初始化旧档。首次预览版的收盘价历史仅迁移有完整 OHLCV 的最新一根，原有资金、持仓、委托和当日已用深度一并保留。
- 工作室现金流出经 `SpendMoney(amount, "buy_stock")`，流入经 `EarnMoney(amount, "stock")`。原公司股市维护 AI 公司股东名册与玩家上市状态，其市场情绪影响新交易所的游戏内容板块。第六个子页分别连接 `ShowCompanyPanel()` 与 `ShowIssuerDesk()`。
- 经营月份按 30 天换算，以 2025 年为首年映射源目录上市日期。私募标的采用固定十家公司，大额审批门槛设为 ¥100,000。成功整合后工资及人员存档交给原游戏的员工和团队系统。

## 复跑

在此目录用 PowerShell 运行。构建和测试产物写入系统临时目录。Godot 场景使用独立的用户数据目录。

| 命令 | 覆盖 |
| --- | --- |
| `./reference.ps1` | 读取源项目 Java 代码，编译并执行原有的 PartialFill、Depth、IndustryNews、Margin、ShortSelling、Acquisition 六套回归。使用 `JAVA_HOME` 和 `ANDROID_HOME`。 |
| `./run.ps1` | .NET 9，八组独立模型回归。检查成交与资金守恒、小时盘口、新闻生效期、融资和融券强平、收购、退市与股息、读档重放、v1 迁移和日小时 K 线一致性。 |
| `./run-ui.ps1` | 编译完整游戏脚本，用 Godot 4.7 .NET 无头启动真实菜单和办公室场景，切换中英文，操作订单、图表、贷款、收购、团队及续作，保存和载入实际槽位，打开原公司股市和发行人治理页。 |
