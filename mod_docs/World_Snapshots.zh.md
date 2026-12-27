# 世界状态快照 API

脚本 Mod 在当前生涯中读取世界状态。GDScript 沿用 `OnLoad(game, bridge)`，托管扩展沿用 `ModAPI`。从游戏线程调用。进档初始化或恢复完成前，查询可能返回 `not_ready`。GDScript 在 `OnLoad` 后延迟查询，托管扩展可从 `OnGameStart` 或 `OnGameLoad` 等生涯回调查询。

| GDScript | 托管扩展 | 返回值 |
| --- | --- | --- |
| `world_snapshot_api_version()` | `ModAPI.WorldSnapshotApiVersion` | 封套版本 `1` |
| `world_snapshot_domains()` | `ModAPI.GetWorldSnapshotDomains()` | 此版本识别的查询域名。可按域查询其当前状态 |
| `world_snapshot(domain, subject_id = "")` | `ModAPI.GetWorldSnapshot(domain, subjectId = "")` | `Dictionary` / `Godot.Collections.Dictionary` |

较早的本体可先用 `bridge.has_method("world_snapshot")` 检查 GDScript 功能。同一游戏版本中也可能存在接口回填前后的构建。域名和主体 ID 区分大小写，请保存稳定 ID。用空 ID 查询该域的集合或摘要。

字典固定包含 `schema`、`domain`、`subject_id` 和 `status`。`status` 为 `ok` 时还包含 `source`（稳定的数据来源 ID）、`month`（生涯月份，从 0 起。该域可使用最近已结算月份）、`data_schema`（该域的数据版本，从 1 起）和 `data`。`data` 是字典副本，可用作 Mod 自己的 UI 或缓存。保留上次结果时请在读档或月结后重新查询。

| `status` | 含义 |
| --- | --- |
| `ok` | 返回有效的数据。某些可选字段可能省略 |
| `not_ready` | 生涯或该域仍待初始化或恢复，可以稍后查询 |
| `unavailable` | 当前构建或生涯未提供该域的数据 |
| `not_found` | 域已可读，但没有此主体 |
| `unknown_domain` | 此封套版本不识别这个域名 |

## 当前数据源

以下各域的 `data_schema` 均为 `1`。

| 域 | `source` | `data` |
| --- | --- | --- |
| `world_tech` | `world_tech_state` | 空 ID 返回 `ids: PackedStringArray`，包含当前可识别的原版与 Mod 科技 ID，按 ID 排序。指定 ID 返回 `id`、`known`、`prerequisites`、`available`、`player_has_acquired`。有内置目录记录时提供 `tech_domain`、`historical_source`、`loc_key` 及已知的 `historical_year` 和 `historical_month`（日历月份 1 至 12）。有起源凭据时提供 `origin` |
| `career_calendar` | `career_calendar` | 空 ID 返回 `start_year`、`year`、`kind`（`industry` 或 `legacy`） |
| `basic_insurance` | `resource_manager` | `policies` 字典按 `legal` 和 `cyber` 编号。空 ID 返回两项，也可指定其中一项。每项含 `active`，生效时含 `expiry_month` |

世界科技 `origin` 包含 `evidence_id`、`kind`（原有 `WorldTechEvidenceKind` 枚举名称）及 `source`（凭据上的来源 ID），并在记录存在时包含 `company_id`、`source_company_id`、`month`。存档中的历史凭据可在提供该科技的 Mod 缺席时继续查询，此时 `known` 和 `available` 为 `false`。`player_has_acquired` 表示收录过玩家取得该科技的记录。许可和实际安装资格由游戏业务规则决定。标准 1980 年产业开局为 `device.Home` 和 `media.Cartridge` 登记第 0 月的 `Snapshot` 凭据。更早的标准开局依赖局内凭据。读取 1980 年及之后开局的产业存档时，只为尚无可用凭据的对应技术补登历史开局凭据。

## 章节数据源

下表各域使用 `data_schema` 版本 `1`。枚举列出可识别的域名，每次查询的 `status` 表明数据是否可用。

| 域和 `source` | `subject_id` | `data` |
| --- | --- | --- |
| `opening` / `world_opening` | 留空查询本局开局大区，或传入 `region_ids` 中的大区 ID | 读取本局开局快照、开局资金和选定大区的数据。封套的 `month` 固定为 `0`。见下方「开局快照」 |
| `climate` / `campus_climate` | 留空查 `region_ids`、`room_ids`。传大区 ID 或房间 ID `room/<编号>` | `business_day` 为从 1 起的营业日。大区含 `region_id`、`southern_hemisphere`、`monthly_normal_c`（一月至十二月）、`outdoor_c`。预报公开期内可见 `weather_event`，其中 `first_day`、`last_day` 是月内日。房间含 `room_id`、最近观测的 `air_c`、`felt_c`、`people`。温度单位为摄氏度。 |
| `economy` / `world_economy` | 留空查 `region_ids`。传大区 ID 查指标 | 首次发布前返回 `not_ready`。发布后封套的 `month` 是最新已结算月，且查询始终读取该期发布的数据。游戏财务页另有最近 12 个月实存报告的期间选择。`indicators_json` 与 `industry_economy_indicators(region)` 的发布内容一致，Mod 可用 `JSON.parse_string` 解析 |
| `insurance` / `company_insurance` | 留空查 `product_ids` 和 `policy_ids`。产品使用 `product/<id>`，保单使用 `policy/<id>` | `insurer_id`、`rules_revision`。产品给出保责 `perils`、`loss_kinds`、`annual_rate`、`limits`、`deductibles` 及中英名称。保单给出 `site_id`、`product_id`、`effective`、保额、免赔额、保费、起止月及 `claims`。`end_month_exclusive` 为不含的终止月，金额、费率及理赔金额为十进制字符串 |
| `building_preset` / `campus_preset_library` | 留空查 `ids`。内置项为 `catalog/<id>`，有效的本地或 Mod 蓝图为 `blueprint/<uuid>` | 蓝图 `blueprint_id`、`blueprint_schema`、`scope`、中英文与当前语言名称、地段 `location`、年代 `style_decade`、`scale`、`use`、`tenure`。`blueprint_json` 是同一蓝图包的 JSON。外部蓝图 UUID 有重复时，这些项不会列入查询结果 |
| `workstation` / `office_computer_catalog` | 留空查 `model_ids`、`part_ids`、`roles`。传 `model/<id>` 或 `part/<id>` | `catalog_id`、`tech_id`、中英文与当前语言名称、`role`、历史基准和资料、`prerequisites`、`world_available`。机型还提供 `rank`、`portable`、`upgradeable`，部件提供 `group`、`watts`、`base_cost`、`boost`。采购和装机资格由正式业务入口判断 |

园区保单的 `site_id` 为 `campus/<地产编号>`。同一园区的多边形办公室工位电脑按该园区的电脑设备险核对故障时保单。维修凭证取实际扣款，审核后可通过保单的 `claims` 读取理赔结果。洪水营业中断险按实际入账的加速复工款或租用园区停工期间实付的租金核算。现金损失取现金账本的实扣金额。

在 `indicators_json.markets` 中，`Chips` 行于实际到货时纳入已付款的外部代工批次。`PaidPrice` 可包括该批发票中的组装与封装成本。`ObservedLeadMonths` 取下单至收货经过的月数，按到货数量加权。设计中标供货的企业订单、实际交付与货款也纳入相应的 `Chips` 或 `Devices` 市场。企业间成交金额不计入终端消费或居民价格篮子。`Trade` 保存具有申报原产地的清关记录。

`indicators_json.terminalExpenditure` 是已封账期间的当期价格支出。`legacyNominal` 为原有的游戏与设备实销终端支出。独立软件源完整时，`observedNominal` 在这一金额上加上 `domesticSoftware.Nominal`。`NominalOutput`、不变价产出、增长、价格篮子、衰退判定与既有市场历史沿用原定义。

| `softwareCoverage` | 含义 |
|---|---|
| `complete` | 国内市场归游戏开局所属大区，已观察完整服务月。零表示无合格收费。 |
| `partial_period` | 国内源未覆盖完整服务月，例如载入旧存档后的首个不完整月份。`observedNominal` 和两份软件明细均为 `null`。 |
| `region_unobserved` | 交易源无法将买家归入该区。`observedNominal` 和两份软件明细均为 `null`。 |
| `unobserved` | 月报封账时尚无此数据源。`observedNominal` 和两份软件明细均为 `null`。 |

`domesticSoftware` 和 `overseasUnallocated` 的金额均为游戏货币的 JSON 数值。字段为 `BuyoutGross`、`BuyoutRefunds`（正数扣项）、`BuyoutNet`、`Subscription`、`InApp` 和 `Nominal`。订阅含服务月内实际新付费与续费。`overseasUnallocated` 只在国内大区的完整报告中显示一次，不计入该区合计。收款按成交日归入服务月，按工作室和作品的稳定身份归集。广告、高级支持、免费安装、平台费、发行分成、保底和运营成本均不计入客户支出。旧存档从下一个完整观察月开始发布完整的软件金额。

`indicators_json.fab` 汇总地区已记录的半导体产线月度活动。`Capacity`、`Made`、`LeasedOut` 分别为产能、自线开工量和已出租占用量，单位为游戏中的等效产品件数。`Utilization` 为开工量与已出租占用量之和除以产能，取值为 0 至 1。无产线凭证时 `fab` 为 `null`。外部订单到货由 `markets` 的 `Chips` 行记录。`Vacancy` 是已观测办公楼面的空置比例。营业 AI 的有效租约按办公地点计入所在地区的楼面及占用面积。玩家园区已签租约的楼面在装修期间计入占用面积。该地区没有已观测楼面时返回 `null`。

有明确厂址和当月实体产能的独立代工厂也在 `fab` 中。其中出租占用与自主生产各计一次。 `Unemployment` 表示游戏观测用工相对本局该地区最高观测用工数的缺口比例。地区用工包括玩家名册、玩家事业部和注册对手实际用工，按已知部门或设施地区归属，未分配人员归注册地。没有分母时为 `null`。旧档已经封账的观察值保持原口径，继续游玩后按实际名册计入下一期。

`indicators_json.contractFoundryStarts` 列出本次封账月份在该地区有明确厂址的供应商实际投入生产的批次。每行包含供应商回放键 `supplier`、玩家硬件型号键 `model`（例如 `hw/1`）、工艺档位 `process`、获批付款且已投产的件数 `units` 和等效晶圆开工量 `waferStarts`。当月没有符合条件的凭证时返回空数组，旧存档亦如此。具名照付不议协议只按实际投产的已付部分归属；匿名采购、无已知厂址、订金与未用最低额度均不产生地区开工记录。该观测没有产能分母，不计入 `fab.Utilization`。买方的 `Chips` 采购和入库在到货时记账。

地区 `confidence` 的需求项依据有订单证据的实际收缩比例。即便当前所有消费者订单都成交，若按基价计的总额仍低于上月实际消费，才计入需求萎缩。单纯限供形成的销售下滑不会抬高衰退压力。`ContractionScale` 用于计算衰退压力等级，未成交订单不会写入消费、产出或实付价格。

### 地区信贷指标

每期发布的 `credit.Drawn`、`Repaid` 和 `WrittenOff` 分别记录该地区的放款本金、实际还本和终局核销本金。月末贷款本金等于期初本金加放款，减去还本、核销及转为质押债权的本金。利息保留在企业账和合同内。玩家和 AI 的实际还本都直接取银行支付凭证中的本金，包括分期、部分支付和提前结清。已封账月份保留原记录。

`credit.CreditBook.ScheduledDue` 在分期第一次开账时计入该期应到本金，未付部分同样计入。`Accelerated` 是本月被要求立即清偿的未开账本金。`Prepaid` 是 `Repaid` 中自愿提前偿还的未到期部分，`Converted` 是转为质押债权的本金。`ClosingBilled` 为月末仍未清偿的已开账或已加速到期本金。本月清偿范围可复算为 `DefaultExposure = ClosingBilled + Repaid − Prepaid + WrittenOff + Converted`。地区 `DefaultRate` 等于核销本金除以该金额，分母为零时返回 `null`。

旧档已发布月份保留原 `Due` 和 `DefaultRate`，`CreditBook` 为 `null`。新封账月份的 `credit.Due = ScheduledDue + LegacyDue`。旧档遗留待记凭证的原应到值单列在 `LegacyDue`；这类过渡月份无法从原凭证拆分本金，`DefaultExposure` 和 `DefaultRate` 均返回 `null`。

### 开局快照

调用 `bridge.world_snapshot("opening")` 读取本局开局大区，或用 `bridge.world_snapshot("opening", "AU")` 查询同一快照中的澳大利亚。C# Mod 对应调用 `ModAPI.GetWorldSnapshot("opening", "AU")`。`world_opening` 是成功响应的 `source`。把它作为域名查询会得到 `unknown_domain`。

- `not_ready` 表示生涯尚未初始化。旧存档没有开局记录时返回 `unavailable`。开局快照可用时，未识别的大区 ID 返回 `not_found`。大区 ID 区分大小写。这三种响应均无 `data`。
- `year`、`as_of` 和 `future` 来自本局开局记录。`home_region_id` 始终是本局开局大区，`region.id` 是本次查询的大区。`region_ids` 包含 `NA`、`EU`、`EA`、`EM`、`AU`。`opening_source` 与 `economic_source` 是来源标识。
- `initial_cash` 和 `standard_initial_cash` 始终是本局开局大区的实际及标准开局资金，`custom_capital` 标记自定义资金。查询其他大区的标准开局资金用 `region.standard_cash`。这三项金额都是精确十进制字符串。
- `technology_ids` 是快照中的科技 ID。`seeded_technology_ids` 是本局生涯第 0 月 `Snapshot` 科技凭据的 ID。`assets` 的每项包含 `id`、`year` 和 `source`，有历史月份时还包含 `month`。
- `region` 返回 `market_millions`、`labor_index`、`piracy_index`、`grid_index`、`chip_cost_factor`、`extra_chip_months`、`hemisphere`、`source`、`observations` 和 `pending`，以及上述 `id` 与 `standard_cash`。`observations` 按观测 ID 索引，每条包含 `area`、`year`、`value`、`source`。仅在快照带有旧式 `Internet` 观测时，才可从 `region.observations.Internet` 读取互联网使用人口占比。

读档时接口沿用存档中的开局快照。`opening_schema` 是该快照自身的版本，历史存档可以返回 `1` 或 `2`。两者使用相同的 `data_schema = 1` 桥接结构，查询后续大区或推进月份也始终读取本局开局数据。

- `region.source_metrics` 是按存档中的指标 ID 索引的字典。每项包含 `value`（浮点数或 `null`）、`unit`（原单位字符串）、`area`（来源地区标识）、`year`（资料年份，整数或 `null`）、`sources`（按原顺序排列的来源链接字符串数组），以及 `note_en` 和 `note_zh`（英、简中说明）。`status` 保留 `observed`（观测）、`derived`（推导）、`estimate`（估算）或 `scenario`（情景）。`estimated` 为布尔值，`status` 为 `estimate` 或该条目另带估算标记时为 `true`，因此情景条目也可能是估算。
- 指标包括 `Internet`（上网人口百分比）、`FixedBroadband`、`MobileCellular`、`FixedTelephone`（按各条目的 `unit` 读取每百人线路或订阅数）、`LandPricePerM2`（有数值时以条目所列币种计每平方米地价）和 `HouseholdAdoption`（住户设备普及率百分比）。`CommercialElectricity` 的币种见原单位，`CommercialElectricityCny` 以人民币每千瓦时计。`region.commercial_electricity_cny` 是用于开局的存档商业电价基准，单位为人民币每千瓦时，类型为浮点数或 `null`。
- 存档没有来源指标时，`source_metrics` 为空字典。只保存部分指标的旧档仅返回已有条目。条目存在而数值或资料年份缺失时，相应字段为 `null`。数值 `0` 保留原义。`sources` 可以为空数组。旧档没保存开局电价时，`commercial_electricity_cny` 为 `null`。`region.pending` 仍是存档里的待查项列表。

## Mod 配置与示例

快照接口只读。通过已有 [产业情景数据 Mod](03-数据Mod/产业情景.md) 的 `openingTechnologies` 可以给新生涯添加世界科技起源记录，数据由现有加载、校验和冲突规则处理。以相同 ID 查询 `world_tech` 可读取生涯中记录的来源。现有 `campus_blueprints/*.campus_bp` 继续由蓝图工坊流程读取。第 9 章的 `campus-preset/1` 文件也由该流程读取。第 7 章和第 12 章批准的 `economy.*`、`insurance.*` 配置仍走产业情景的 `set` 白名单。电脑目录、开局和气候使用各自的快照查询域。

把整个 [世界状态快照示例](examples/09_world_snapshots/) 复制到游戏旁的 `mods/`，从主菜单启用 script Mod，进入生涯后通过 F9 查看日志。示例列出各查询域的状态，并读取生涯日历、`2d_v1`、开局所在大区和各目录的第一个条目。原有 [产业快照示例](examples/08_industry_snapshot/) 也可独立启用。
