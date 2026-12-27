# ModBridge API 参考 —— GDScript Mod 开发

[官方玩法 Mod 工具](Gameplay_Mod_Kit.zh.md) · [文档首页](README.md)

脚本 Mod 在 `OnLoad(game, bridge)` 中收到当前游戏管理器及其桥接对象。可直接通过 `bridge` 注册钩子、读取玩法数据。[DLC 制作接口](DLC_API.md)列出了版本校验、工作室界面插槽和市场拦截点。

```gdscript
extends Node

func OnLoad(_game, bridge):
    bridge.log("Mod 已加载")
```

联机房间使用单独的 `multiplayer.gd` 入口和专用接口，参见[联机数据同步](MULTIPLAYER_SYNC.md)。

---

世界科技、开局、气候、经济、保险和目录的版本化查询见[世界状态快照 API](World_Snapshots.zh.md)。

## 产业职业

这些接口从 **beta1** 起可用。只依赖这些接口时，清单的 `min_game_version` 可保留为 `1.0.0beta1`。在 beta2 中，`b.dlc_host_version()` 返回 `1.0.0beta2`，Windows 文件版本为 `1.0.0.2`。

在职业初始化或读档完成后读取。脚本可在 `OnLoad` 中用 `call_deferred` 延后首次调用。每次调用都返回独立副本，月结或切换存档后应重新读取。新档尚在登记竞争公司时，列表可能为空。旧版职业模式的公司列表返回空数组，其余接口返回空字典。

| GDScript | 返回值 |
| --- | --- |
| `b.industry_campus_summary()` | 当前产业生涯的园区快照。`book_nav` 为现有账面净值，`floor_count` 含创始车库。`preferred_build_freedom_tier` 是建造档位，`divisions` 按 `Studio` 或事业部名称提供 `seats`、`crowding_ratio`、`lab_infra`、`collaboration_ratio`、`amenity_score`、`monthly_upkeep`（设施维护，不含租金）和 `connectivity_factor`。旧版非产业生涯返回 `{}`。 |
| `b.industry_economy_indicators(region)` | 最新已封账地区指标的 JSON 字符串。首次发布前或地区无效时返回 `"{}"`。`terminalExpenditure` 提供当期价格支出及覆盖状态，字段见[世界快照](World_Snapshots.zh.md)。 |
| `b.industry_competitors()` | 当前活跃且已登记的竞争公司 `Array[Dictionary]`，按 `company_id` 升序排列。各行包含 `company_id`（存档内稳定的正整数）、`name`（显示名）、`tier`（`1` 全量公司，`2` 专业公司）、`archetype`（字符串）及 `strategy_month_phase`（`0`、`1`、`2` 之一）。原型字符串为空表示该公司尚未建立董事会原型。竞争公司数量无固定硬上限。 首次签租后，`office_leases` 列出每笔租约的地区 `region`、目录房型 `tier`、处数 `units`、签约月 `signed_month`、设计容量 `capacity`、面积 `area_m2` 和合计月租 `monthly_rent`。`office_capacity` 和 `office_monthly_rent` 汇总全部已签租约。尚无已知租约时省略这三个字段。裁员后，已签月租继续应付。 |
| `b.industry_runtime_fee_preview(engine_slot)` | `Dictionary`，含 `engine_slot`、`can_apply`、`customer_count`、`active_installs`、`amount`（游戏货币）。引擎槽位为玩家引擎列表的从零开始索引。无效槽位返回 `{}`，引擎当前不满足条件时返回 `can_apply == false` 和零汇总值。 |
| `b.industry_runtime_fee_receipt()` | 追征前返回 `{}`。已发生的回执随存档保存，含 `event_id`（`EVT_ENGINE_RUNTIME_FEE`）、`month`（追征发生的职业月）、`engine_slot`、`active_installs`、`amount`、`affected_company_ids`（升序 `PackedInt32Array`）和 `published`（Step 7 收集事件后为 `true`）。受影响公司退出后，回执仍保留其 ID。 |
| `b.industry_exploration_quotas()` | `Dictionary`，含 `board_kpi_locked`、`cap`（`0.15` 或 `0.30`）、`divisions`（以 `Engine`、`Hardware` 等已持有的集团部门为键，各含 `configured` 存档比例和 `effective` 生效比例）、`studio`（`Production`、`Plant`、`Research` 三类工作室部门当前生效的比例）。某些公司章程下，工作室部门共用一项全公司政策。 |

`industry_campus_summary().regions` 按已设立枢纽或已有楼层的大区 ID 索引（`NA`、`EU`、`EA`、`EM`）。每区提供 `company_id`（玩家为 `0`）、`region_id`、`floor_count`、`ownership_type`、`total_seat_capacity` 与 `division_seat_allocations`。后者是按部门索引的字典，与公司级 `divisions` 使用相同字段。创始车库的实际工位归入北美。`ownership_type` 的值为 `FOUNDING_GARAGE`、`OWNED_CAMPUS`、`LEASED`、`MIXED_TENURE` 或 `UNDEVELOPED`。售后回租楼层计为租用。

每区还提供 `amenity_score`、`landmark_rep_bonus`、`has_heritage_garage_museum`、`monthly_rent_opex_usd`、`monthly_facilities_opex_usd`、`monthly_amenity_opex_usd`、`real_estate_book_nav_usd` 与 `monthly_campus_depreciation_usd`。福利运营费已计入设施运营费。地区不动产抵押净值涵盖自有土地的当期市价和楼壳的剩余账面价值，公司级 `book_nav` 保留所有园区资本项目的账面值。金额使用游戏账本的同一货币单位。

七种原型键为 `PERF_HARDWARE_JUNKIE`、`BLUE_OCEAN_TOYMASTER`、`ECOSYSTEM_HEGEMON`、`FAST_FOLLOWER_CLONER`、`IDM_SILICON_TITAN`、`PURE_FOUNDRY_GIANT`、`PURE_IP_NPE`。公司列表只提供身份字段。Mod 存档要引用竞争公司时，请存 `company_id`。

满足资格的 AI 按 **从零开始的职业月** 执行季度错峰。`month % 3 == strategy_month_phase` 时进入轮值，日常月度微调可以发生在其他月份。Step 6 依据 Step 1～5 已结算的结果规划，订单、立项、调价、竞价和外交动作进入下一 Tick 执行队列。预警和编年史事件在 Step 7 收集。错峰值仅表示排期，是否行动还取决于当月业务条件。

Runtime Fee 预览复用引擎商业确认页的资格和计价。追征需要持有引擎部门、选中满足条件的引擎并有活跃外部商业授权方。原版将使用该引擎、发行时间距今 0 至 23 个职业月的作品销量相加，估算活跃安装量，每份计 1 单位游戏货币。实际的一次性追征由引擎商业页确认执行。以上两个接口只读取报价或回执。

探索配额使用 `0.0`、`0.15`、`0.30` 三档。先预留 KTLO 人力，再用生效比例分流净研发人数。可用的月度研发预算也按该比例分流。上市公司在董事会强制执行短期 KPI 下限期间，上限为 `0.15`，其他情况为 `0.30`。当前效果取 `effective`，展示存档中的集团部门选择取 `configured`。修改配额请使用游戏内相应的政策界面。

将示例文件夹复制到 `mods/` 并在主菜单启用，按 F9 查看 Mod 日志。[产业快照示例](examples/08_industry_snapshot/)

数据模组可编辑的平衡字段见[产业情景](03-数据Mod/产业情景.md)。开局科技字段见[开局科技校验规则](Gameplay_Mod_Kit.zh.md#开局科技)。

---

### 产业 Step 6 的写入规则

`rival.game_duration` 在产业 Step 6 同步返回数值。`before` 和 `after` 仍按原有顺序执行，最终结果限制在 2–24 个月，作为竞品下一 Tick 的立项时长。

| 在 Step 6 调用 | 结果 |
|---|---|
| `set_money`、`add_money`、`add_inspiration`、`set_trust`、`add_fans`、`add_diehard_fans` | 有效数值按调用顺序排队，在次月开盘、发薪和其他月结阶段之前执行。回调中的读取仍返回已结算值。待执行命令随职业存档保存。 |
| 支出、销售款提前结算、DLC 交易、反射模型或平衡表修改、`gameplay_slot_set` 等即时模拟写入 | Step 6 拒绝写入。布尔方法返回 `false`，交易或注册的数字方法返回 `0`，未纳入队列的无返回值写入不生效。请在 Step 6 之外的玩法节点调用。 |
| `gameplay_hook`、`gameplay_unhook` 和 C# 玩法修改器注册 | Step 6 拒绝注册或移除。请在 `OnLoad` 注册钩子。已有钩子照常执行并返回数值。 |
| `get_*_manager()` | Step 6 返回 `null`。请使用桥接层的标量或数据副本接口。 |

C# `ModAPI` 遵循同一规则。`SetMoney`、`AddMoney`、`AddInspiration`、`SetInspiration`、`SetPlayerTrust`、`AddCasualFans`、`AddDiehardFans` 与 GDScript 共用一条按顺序执行的队列。Step 6 之外沿用各调用的原有行为。

如需职业回放可复现，请用钩子参数、已结算数据和可复现的 Mod 状态计算时长及队列值。游戏保留钩子执行顺序，Mod 使用的时钟、外部输入和随机源由 Mod 自己管理。

`OnLoad(game, api)` 仍提供旧版游戏节点。之前持有的节点或 C# 对象、场景树访问和脚本延迟调用可以绕过这些检查。请在决策钩子内把这些引用视为只读，通过桥接层提交模拟写入。

## 常用 Bridge 方法

下表的 `b` 是 `OnLoad` 收到的 `bridge`。

### 🌐 语言
| GDScript 调用 | 说明 |
|----------|------|
| `b.get_lang()` | 返回当前语言代码 (如 `"zh"`、`"en"`、`"ru"`) |
| `b.mod_text(key)` | 返回当前语言的文本，查找与回退规则同 `Loc.Tr`。 |

### 💰 资金
| GDScript 调用 | 说明 |
|----------|------|
| `b.get_money()` | 获取当前资金 |
| `b.set_money(v)` | 设置资金为指定值 |
| `b.add_money(v)` | 增加资金 |
| `b.spend_money(v, cat)` | 消费资金，未指定分类时传 `""` |

### ⚡ 灵感
| GDScript 调用 | 说明 |
|----------|------|
| `b.get_inspiration()` | 当前灵感值 |
| `b.get_max_inspiration()` | 灵感上限 |
| `b.add_inspiration(v)` | 增加灵感 |
| `b.spend_inspiration(v)` | 消耗灵感 |

### 世界科技
| GDScript 调用 | 说明 |
|----------|------|
| `b.world_tech_ids()` | 返回 `PackedStringArray`，包含内置世界科技和当前有效的工作室科技 ID，也包含尚未可用的科技。列表去重，按 `StringComparer.Ordinal` 排序。 |
| `b.world_tech_prerequisites(id)` | 返回直接前置 ID 的 `PackedStringArray`。未知 ID 和没有前置的科技均返回空数组。 |
| `b.is_world_tech_available(id)` | 返回 `bool`。科技当前有效且有世界来源记录时为 `true`。 |
| `b.world_tech_origin(id)` | 返回包含最早世界来源记录的 `Dictionary`。科技不可用或 ID 未知时返回空字典。 |
| `b.is_tech_researched(id)` | 返回 `bool`。科技在世界中可用且玩家公司已持有时为 `true`。 |
| `b.all_tech_ids()` | 返回工作室科技定义 ID 的 `Array`。查询完整的世界科技目录用 `world_tech_ids()`。 |
| `b.unlock_tech(id)` | 无返回值。目标须为当前有效的已知科技，所有直接前置科技须在世界中可用，满足条件后授予玩家。 |

来源字典包含 `kind`（`Actual`、`Legacy` 或 `Snapshot`）和 `source`（稳定的来源方式 ID）。有对应记录时还包含 `company_id` 和 `month`。`month` 从开局月 `0` 起算。`Snapshot`、`Legacy` 中的 `company_id` 表示记录中的持有方。用 `is_tech_researched(id)` 单独检查玩家持有状态。

玩家已持有、ID 未知或失效、任一直接前置不可用，或在 Step 6 中调用时，`unlock_tech(id)` 无效果。授予可建立 `kind = "Actual"`、`source = "mod"` 的来源记录。已有来源时，`world_tech_origin(id)` 继续返回最早的记录。用 `is_tech_researched(id)` 确认授予结果。

新建或载入职业完成后再查询和授予科技。要在新职业的第 0 月预置科技，参见[开局科技](Gameplay_Mod_Kit.zh.md#开局科技)中的 `openingTechnologies` JSON 和校验规则。

### 📊 项目
| GDScript 调用 | 说明 |
|----------|------|
| `b.project_count()` | `GameDevManager.Projects` 中的项目数（可含已发行项目） |
| `b.clear_bugs()` | 清空所有项目的 Bug |
| `b.max_scores()` | 全部 6 项分数设 100 + 清 Bug |

### 👥 员工
| GDScript 调用 | 说明 |
|----------|------|
| `b.employee_count()` | 员工总数 |
| `b.zero_fatigue()` | 所有员工疲劳归零 |
| `b.max_skills()` | 全部六项员工技能升到 10 级 |

### 🎮 粉丝与信任
| GDScript 调用 | 说明 |
|----------|------|
| `b.add_fans(v)` | 增加路人粉 |
| `b.add_diehard_fans(v)` | 增加死忠粉 |
| `b.get_trust()` | 玩家信任度 (0-100) |
| `b.set_trust(v)` | 设置玩家信任度 |

### ⏱ 时间与速度
| GDScript 调用 | 说明 |
|----------|------|
| `b.get_month()` | 当前游戏月份 |
| `b.get_year()` | 当前游戏年份 |
| `b.set_speed(speed)` | 设置游戏速度（0.1、0.25、0.5、1–8） |
| `b.is_paused()` | 是否暂停 |
| `b.set_paused(v)` | 暂停/继续 |

### 界面通知

使用 `OnLoad` 的 `game` 参数或 `b.get_game_manager()` 取得游戏管理器。当前 GDScript 绑定提供 `game.ShowToast(title, message, color, duration)` 和 `game.ShowPopup(title, message, color)`，调用时传齐参数。C# `ModBridge.toast` 和 `popup` 的颜色参数为 `Color?`，当前未导出到 GDScript。

### 🛠 获取原始管理器
| GDScript 调用 | 说明 |
|----------|------|
| `b.get_game_manager()` | GameManager 节点 |
| `b.get_resource_manager()` | ResourceManager 节点 |
| `b.get_dev_manager()` | GameDevManager 节点 |
| `b.get_employee_manager()` | EmployeeManager 节点 |
| `b.get_tech_manager()` | TechManager 节点 |

### 🎮 自定义小游戏
| GDScript 调用 | 说明 |
|----------|------|
| `b.register_minigame("名称", Callable)` | 注册一个小游戏，出现在小游戏菜单中 |
| `b.unregister_minigame("名称")` | 取消注册小游戏 |
在 `OnLoad` 中注册，`Callable` 会在用户点击启动时调用。示例：
```gdscript
extends Node

func OnLoad(_game, bridge):
	bridge.register_minigame("我的小游戏", self._my_minigame)
func _my_minigame():
	print("小游戏启动！")
	# 在这里创建你的游戏 UI
```

### ⌨ 自定义按键
| GDScript 调用 | 说明 |
|----------|------|
| `b.register_key(KEY_F1, Callable)` | 注册按键回调（按键名为 Godot Key 枚举值） |
| `b.unregister_key(KEY_F1)` | 取消注册按键 |
回调无参数，在本体常规输入处理前运行。文本输入焦点等情况会先行处理。同一按键后注册的回调覆盖先前的回调。

### 🏆 成就
| GDScript 调用 | 说明 |
|----------|------|
| `b.unlock_achievement(achievement_id)` | 解锁指定成就 |
仅在成就 ID 已在 `AchievementManager` 中注册时有效。

### 📻 音源加载（绕过导入系统）
| GDScript 调用 | 说明 |
|----------|------|
| `b.load_mp3("res://path.mp3")` | 从 MP3 文件直接创建 AudioStream（不用 import） |

### 📛 节点命名空间（避免命名冲突）
| GDScript 调用 | 说明 |
|----------|------|
| `b.node_name("mod_id", "suffix")` | 返回 `Mod_modId_suffix`，相同参数产生相同的名字 |

### ⚙ 自定义设置项
| GDScript 调用 | 说明 |
|----------|------|
| `b.register_setting("id", "显示名称", Callable)` | 在音效设置下方添加选项。名称可用文本或语言词条；渲染回调归当前菜单或游戏会话所有，请在每次 `OnLoad` 时注册 |
| `b.unregister_setting("id")` | 移除自定义设置项 |
`Callable` 接收两个参数：`(VBoxContainer root, float rowH)`，你可以在 `root` 中添加 UI 控件（CheckBox、OptionButton 等）。示例：
```gdscript
extends Node

func OnLoad(_game, bridge):
	bridge.register_setting("my_setting", "我的设置", self._render)

func _render(root, rowH):
	var hb = HBoxContainer.new()
	hb.add_theme_constant_override("separation", 8)
	hb.custom_minimum_size = Vector2(0, rowH)
	var label = Label.new()
	label.text = "开关选项"
	label.add_theme_font_size_override("font_size", 11)
	label.custom_minimum_size = Vector2(130, rowH)
	hb.add_child(label)
	var cb = CheckBox.new()
	cb.text = "启用"
	cb.toggled.connect(func(on): print("开关:", on))
	hb.add_child(cb)
	var spacer = Control.new()
	spacer.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	hb.add_child(spacer)
	root.add_child(hb)
```

### 📋 日志与配置
| GDScript 调用 | 说明 |
|----------|------|
| `b.log(msg)` | 写入 Godot 标准输出 |
| `b.log_err(msg)` | 输出错误日志 |
| `b.get_setting(mod_id, key, fallback)` | 读取字符串设置，默认值也是字符串 |
| `b.set_setting(mod_id, key, value)` | 写入字符串设置 |

### 🔗 Mod 间通信
| GDScript 调用 | 说明 |
|----------|------|
| `b.register_endpoint(mod_id, endpoint, Callable)` | 注册通信端点，供其他 Mod 调用 |
| `b.send_message(target_mod_id, endpoint, args)` | 向指定 Mod 发送消息，返回结果 |
| `b.broadcast_message(endpoint, args)` | 向所有注册了该端点的 Mod 广播消息，返回字典 |
| `b.has_endpoint(mod_id, endpoint)` | 检查某 Mod 是否注册了端点 |
| `b.get_mods_with_endpoint(endpoint)` | 列出所有注册了某端点的 Mod ID |

Mod A 的脚本注册端点。

```gdscript
extends Node

func OnLoad(_game, bridge):
    bridge.register_endpoint("mod_a", "get_data", _get_data)

func _get_data(_args):
    return {"value": 42}
```

Mod B 在清单中声明对 `mod_a` 的依赖后，可在自己的入口调用该端点。

```gdscript
extends Node

func OnLoad(_game, bridge):
    var result = bridge.send_message("mod_a", "get_data", [])
    bridge.log("Got: " + str(result))
```

---

## 完整工作示例

进入职业后按 F1。示例按原版目录的前置顺序授予科技，再用持有状态确认结果。

```gdscript
# mods/my_cheat/scripts/main.gd
extends Node

var b
var _f1 := false

func OnLoad(_game, bridge):
    b = bridge
    b.log("Mod 已加载！")

func _process(_delta):
    var pressed := Input.is_key_pressed(KEY_F1)
    if pressed and not _f1 and b != null:
        # 新职业开局已有 2d_v1。
        b.unlock_tech("2d_v2")
        b.unlock_tech("3d_v1")
        b.log("玩家持有 3d_v1 = %s" % b.is_tech_researched("3d_v1"))
    _f1 = pressed
```

## 数据 Mod（无需脚本）

平衡调整放在 `data/balance.json`。源码示例见 `mod_examples/03_balance_tweaker/`。

## 注意事项

- Godot 4 中没有 `Input.is_key_just_pressed()`。请用 `_process` + `is_key_pressed` + 防抖标志。
- C# 静态类（`ModAPI`、`TechTreeData`）**无法从 GDScript 访问**。通过 `OnLoad` 收到的 bridge 和游戏管理器访问相应接口。
- 将含有 `mod.json` 的 Mod 文件夹放入游戏程序旁的 `mods/`。
- **调试日志**：游戏中按 F9 查看加载器日志。`DlcManager.Log` 也写入 `user://mod_log.txt`。脚本的 `b.log` 和 `b.log_err` 也会出现在游戏内 `C:\StudioOS\Logs\mod.log`。错误同时进入 `diagnostics.log`。
- **控制台**：全局按 **F10** 打开控制台。旧入口 **F12** 仍可使用，非文本输入时也可按反引号。主菜单只允许全局命令，包括 `version`、`where`、`find <text>`。输入 `help` 查看命令，玩法命令请进入本体后使用。

  | 命令 | 说明 |
  |------|------|
  | `help [命令名]` | 显示帮助 |
  | `version` | 显示游戏版本。 |
  | `where` | 显示当前场景文件路径。 |
  | `find <text>` | 在命令名和帮助描述中查找文本，忽略大小写。 |
  | `mod_log` | 查看加载日志的最后 3000 个字符 |
  | `save_log` | 显示已写入的日志文件位置 |
  | `status` | 查看游戏全局状态 |
  | `list_mods` | 列出发现的 Mod 及其状态 |
  | `projects` | 查看所有项目 |
  | `money [金额]` | 设置/查看资金 |
  | `inspiration [值]` | 设置/查看灵感 |
  | `unlock_tech <ID>` / `unlock_tech all` | 解锁科技 |
  | `add_fans <数量>` | 增加粉丝 |
  | `god` | 一次性设置资金、灵感、信任并清零疲劳 |
  | `set_speed [0.1 / 0.25 / 0.5 / 1–8]` | 设置游戏速度（0.1、0.25、0.5、1–8） |
  | `save [槽位]` | 手动保存 |
  | `load <槽位>` | 读取存档 |
  | `reset_mods` | 清除状态、错误和日志 |
  | `clear` / `cls` | 清除控制台 |
