# DLC 制作接口 · DLC authoring interfaces

## 中文

DLC 使用 `DLC/<包 ID>/dlc.json`。本体在读取入口脚本、场景或装饰目录之前检查 `min_game_version`、`api_version` 和 `required_interfaces`。缺少有效的最低版本、宿主版本过低、接口版本不受支持或缺少所需接口时，DLC 列表会显示原因，包内资源不会启用。官方包的最低本体版本为 `0.2.1`，当前接口版本为 `1`。已并入本体的街机游戏由本体管理。

```json
{
  "type": "script",
  "version": "1.0.0",
  "min_game_version": "0.2.1",
  "api_version": 1,
  "required_interfaces": ["dlc_api_version", "studio_register_panel"],
  "entry": "example.gd"
}
```

入口位于 `scripts/example.gd`。对应的 `dlc_zh.json` 和 `dlc_en.json` 提供 `name` 和 `description`。装饰包在清单的 `catalog` 字段指定相对于包目录的文件名。脚本用 `OnLoad(game, bridge)` 接收接口对象。主菜单的注册阶段 `game` 为 `null`。实际对局的注册阶段本体管理器已初始化，存档可能仍在读取。玩法扩展在 `bridge` 上调用公开接口，通过 `dlc_host_version()`、`dlc_api_version()` 和 `dlc_interfaces()` 查询宿主能力。

`corporate_employees()` 与 `corporate_employee_profile(id)` 返回的 `display_name` 可直接显示姓名和同工同酬词条。`matched_pay_rank` 的 0 表示无词条，1 至 4 对应 R、SR、SSR、UR。用 `id` 标识员工，`name` 为原名。

## English

The host reads `DLC/<package ID>/dlc.json` before loading any scripts, scenes, or cosmetic catalog. It validates `min_game_version`, `api_version`, and `required_interfaces`. A rejected package appears in the DLC list with the reason and remains inactive. All official packages require base game `0.2.1` and interface version `1`. Arcade games that shipped in the base game use the base-game lifecycle.

`corporate_employees()` and `corporate_employee_profile(id)` return `display_name` for localized staff labels. `matched_pay_rank` is 0 for an unmarked employee or 1–4 for R, SR, SSR and UR. Use `id` for identity. `name` contains the original name.

The sample declares an entry at `scripts/example.gd`. The matching `dlc_en.json` and `dlc_zh.json` files contain `name` and `description`. A cosmetic package names its package-relative catalog via `catalog`. Scripts receive `OnLoad(game, bridge)`. `game` is null during menu registration. In a live session, the host managers are initialized and the slot may still be loading. Use the public `bridge` methods, including `dlc_host_version()`, `dlc_api_version()` and `dlc_interfaces()` for capability discovery.

## 工作室接口 · Studio interfaces

| Bridge method | 中文 | English |
| --- | --- | --- |
| `studio_session_ready()` | 判断接口是否绑定到对局。 | Returns whether the bridge belongs to a live session. |
| `studio_register_desktop_app(id, name_zh, name_en, open)` | 注册工作室桌面应用。`id` 用模组命名空间，`open` 是无参数回调。首次注册时在「工作室工具」放入快捷方式，玩家可移动或删除。兼容旧本体时先用 `has_method` 检查。 | Register a desktop app using a stable, namespaced ID, Chinese and English names, and a no-argument callback. Its initial shortcut appears in Studio tools. Players can move or delete it and find the app again in Start. Check `has_method` on older hosts. |
| `studio_register_panel(id, surface, render)` | 注册 `more`、`project`、`sales` 或 `calendar` 插槽。渲染回调接收 `(parent, project)`。 | Adds content to More, project details, sales statements or the development overview. The renderer receives `(parent, project)`. |
| `studio_open_panel(title)` | 创建带滚动的游戏窗口，返回内容容器。 | Creates a scrollable game window and returns its content container. |
| `studio_page_tutorial(page, id, title, instructions)` | 在当前页面注册可重看的教程弹窗。ID 使用稳定的 `扩展名/页面名`，标题和说明传当前语言。首次阅读和开关随存档保存。 | Registers a replayable page tutorial. Use a stable `extension/page` ID and localized text. First visits and preferences belong to the current save. |
| `studio_close_panel(content)` | 关闭内容容器所在的游戏窗口。 | Closes the game window containing the supplied control. |
| `studio_on_restore(id, restore)` | 读取新存档后调用无参数回调。扩展初次挂载时可自行读取 `gameplay_slot_get(id)`。 | Runs a no-argument callback after slot restore. A freshly mounted extension can read `gameplay_slot_get(id)` directly. |
| `studio_queue_notice(id, title, text, action, pending, resolve, important)` | 消息去重，无参数 `pending` 判定是否有效，`resolve` 返回 `true` 表示办结。重要消息弹窗并暂停，普通消息进入右侧列表。 | Queues a keyed notice. `pending()` returns whether it is still relevant. `resolve()` returns true to dismiss it. An important notice opens a pausing modal. Other notices go to the inbox. |
| `studio_claim_profile_event(id)` | 按玩家档案领取全局仅一次的事件资格。成功写入后才返回 `true`。 | Claims a once-per-profile event. Returns true only after persisting the claim. |
| `studio_games(released)` / `studio_rival_releases()` | 返回项目或近期竞品的字典副本。项目 ID 跨存读档稳定。 | Returns project or recent rival-release snapshots. Project IDs persist across saves. |
| `studio_set_launch_price(id, expected, price)` | 修改在研买断制作品的首发定价。必须符合本体价格范围，且 `expected` 等于当前定价。项目快照提供 `paid`、`price_min`、`price_max`。 | Changes the launch price of an unreleased premium game when the expected price still matches. Uses the base-game price bounds, which are reported in the snapshot as `price_min` and `price_max`, alongside `paid`. |
| `studio_rival_calendar()` | 返回近五个月已发售及在研竞品。含 `studio`、`strategy`、`name`、`genre`、`theme`、`month`、`score`、`sales`、`upcoming`。在研项目的 `sales` 为 0。 | Returns recent and scheduled rival releases. Contains `studio`, `strategy`, `name`, `genre`, `theme`, `month`, `score`, `sales`, and `upcoming`. Scheduled rows report zero sales. |
| `studio_spend(amount, category, detail, reason)` | 按正金额支出并写入账本。`reason` 是可选的本地化键，留空走默认科目。 | Charges a positive amount to the cashbook. Pass an empty reason to use the default category label. |
| `studio_sales_pending(id)` / `studio_last_operating_cost()` | 查询标题待到账金额，空 ID 查全工作室。运营成本为上月实付工资与租金。 | Queries pending payout for a title or the entire studio with an empty ID. Operating cost is cash payroll and rent from the last month. |
| `studio_quote_sales_advance(id)` / `studio_advance_sales(id, expected)` | 读取下月应收折价 10% 后的到账额，并按报价执行。报价变化则拒绝交易。空 ID 表示工作室全部游戏，已提前结清的应收不会重复到账。 | Quotes and advances next month’s receivables at a 10% discount. If the quote changes, the transaction fails. An empty ID covers the studio. Advanced receivables cannot be paid again. |
| `audio_set_studio_bgm(tracks, finished)` / `audio_set_menu_bgm(track)` | 在游戏或菜单换配乐。游戏传空数组清除，菜单传 `null` 清除。`finished` 在游戏曲目结束时调用。 | Overrides studio or menu music. An empty track array or null menu track clears the override. `finished` fires at a studio track boundary. |

通过接口传入具名 GDScript 方法作为 `Callable`。可用 RefCounted 对象封装回调所需参数，在回调有效期间由扩展保留该对象。`project` 是字典快照，通常含 `id`、`name`、`genre`、`theme`、`platform`、`price`、`score`、`age`、`month`、`progress`、`phase` 和 `released`。非项目入口收到空字典。

Pass named GDScript methods as `Callable` arguments. Keep a RefCounted callback context alive on the extension when it needs parameters. `project` is a snapshot and usually includes `id`, `name`, `genre`, `theme`, `platform`, `price`, `score`, `age`, `month`, `progress`, `phase`, and `released`. Surfaces outside project views pass an empty dictionary.

## 玩法拦截点 · Gameplay hooks

产业 Step 6 同步采纳 `rival.game_duration` 的数值返回。通过接口提交的受支持写入在下一 Tick 执行。详见[产业 Step 6 的写入规则](ModBridge_API_参考.md#产业-step-6-的写入规则)。

Industry Step 6 uses the synchronous return from `rival.game_duration`. Supported writes through the API apply on the next Tick. See [writes inside industry Step 6](ModBridge_API_Reference.md#writes-inside-industry-step-6).

`gameplay_hook(point, "after", callback, priority)` 接收 `(point, args, value)`。数值策略回调返回新的数值。通知回调只读，返回值被忽略。`gameplay_slot_set` 可保存扩展自己的 JSON。`game.sales_payout_delay` 产生的应收款由本体独立保存，到期时写入账本。

Hooks receive `(point, args, value)`. Numeric hooks may return a revised value. Notification return values are ignored. Use `gameplay_slot_set` for package state. The base game persists receivables created by `game.sales_payout_delay` and posts them to the ledger when due.

| Point | 中文 | English |
| --- | --- | --- |
| `game.production_speed` | 影响正常月度开发产能。 | Scales regular monthly production output. |
| `game.review` | 评价定稿前的分数，现含完整项目快照。 | Review score before publication, now with the project snapshot. |
| `game.monthly_demand` | 本体游戏月度订单倍率，含发售年龄和结算月。 | Monthly order multiplier for base-game projects, with market age and settlement month. |
| `game.refund_rate` | 付费游戏当月订单的退款比例，上限 0.95。 | Refund share of paid orders for the month, capped at 0.95. |
| `game.sales_payout_delay` | 净销售款延后 0–12 个月到账。 | Delays net store payouts by 0–12 months. |
| `game.release_hold` | 返回 `1` 让原版发行入口暂停上架。适用于可销售作品。 | Return `1` to hold a marketable game in the standard release gate. |
| `game.marketing_applied` | 通知。参数含实际执行的 `action`、`hype` 和 `month`。 | Notification with the applied `action`, `hype`, and `month`. |
| `game.sales_booked` | 通知。含实际结算的订单月龄、净额、订单份数（含退款）、退款份数和每份净额。 | Notification with settled age, net amount, gross orders, refunds and net per copy. |
| `rival.game_duration` / `rival.release_demand` | 竞品研发时长和发售销量。参数含 `studio`、`strategy`、`genre`、`theme`、`month`、`cash`。 | Rival production duration and launch sales. Arguments include `studio`, `strategy`, `genre`, `theme`, `month`, and `cash`. |
| `month.CompetitorTick` | 原版竞品月结前后触发。后置回调可从竞品日历读取已结算销量。 | Runs before and after the rival monthly tick. Postfixes can read settled rival sales from the calendar. |

## 世界状态查询 / World snapshot queries

GDScript DLC 扩展可复用 `world_snapshot(domain, subject_id)`，托管扩展可用 `ModAPI.GetWorldSnapshot(domain, subjectId)`。按 [世界状态快照 API](World_Snapshots.zh.md) 处理版本和可用状态。

GDScript DLC extensions can call `world_snapshot(domain, subject_id)`. Managed extensions use `ModAPI.GetWorldSnapshot(domain, subjectId)`. See [World snapshot API](World_Snapshots.en.md) for versioning and availability.
