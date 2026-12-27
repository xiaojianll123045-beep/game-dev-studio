# 玩法 Mod 工具

[文档首页](README.md) · [English](Gameplay_Mod_Kit.en.md)

随包的 [世界状态快照示例](examples/09_world_snapshots/) 展示如何读取生涯数据和处理尚未就绪的查询域，接口定义见[世界状态快照 API](World_Snapshots.zh.md)。

## 从可运行示例开始

发行包中，从 `mod_docs/examples/` 复制一个完整示例文件夹到游戏程序旁的 `mods/`。运行源码时，从 `mod_examples/`（04–07）或 `mod_docs/examples/`（08–09）复制到项目根目录的 `mods/`。例如 `mods/04_gameplay_toolkit/mod.json`。在主菜单的 Mod 列表中启用它，按提示确认信任，再选「新游戏」。

| 示例 | 进入游戏后观察什么 |
| --- | --- |
| `04_gameplay_toolkit` | AI 研究的词元抽取费用从 3000 降到 1500。脚本改的是实际计费规则。 |
| `05_total_conversion` | 新游戏进入节拍工作室。录满四拍后按钮停用，可返回主菜单。选择读取本体存档时仍进入原工作室。 |
| `06_studio_content` | 招募现场录音师，立项时装备音频评分 +14 的现场录音套件，在办公室按钮查看带波形的新图标。 |
| `07_employee_portraits` | 在员工名单、员工详情和已占用的工位查看机器人贴图。 |
| `08_industry_snapshot` | 按 F9 查看 Mod 日志中的世界科技、竞争公司、探索配额和 Runtime Fee 数据。 |
| `09_world_snapshots` | 按 F9 查看各快照查询域的状态。有已发布月报的生涯还可以读取经济快照。 |

本地 Mod 的 ID 取自文件夹名。清单类型与最低游戏版本见[随包示例清单](README.md#随包示例--bundled-examples)。显示名和说明写入 `mod_zh.json` 和 `mod_en.json`。脚本 Mod 的 `scripts/` 直属 `.gd` 各挂到一个新节点上，加载器随后调用 `OnLoad(game, bridge)`。在这里使用传入的桥接对象。

## 改一个数值，或跳过一个月度阶段

```gdscript
extends Node

func OnLoad(_game, bridge):
    var token = bridge.gameplay_hook("research.draw_price", "after", _half_price, 0)
    if token == 0:
        push_error("research.draw_price")

func _half_price(_point, _args, price):
    return int(price / 2.0)
```

`gameplay_points()` 当前列出 **95 个拦截点**，其中 **51 个数值规则、44 个月度阶段**。`before` 和 `after` 是同一点的两个时机。游戏内按 **F10**，输入 `modkit points` 获取区分大小写的完整名称，如 `dev.speed`、`exchange.fee`、`employee.training_cooldown`、`month.PayRent`。

- `gameplay_hook(point, phase, callback, priority)` 成功时返回正整数，失败返回 `0`。同一时机按优先级从小到大执行，同优先级按注册顺序。用 `gameplay_unhook(token)` 提前撤销。离开本体场景会清除这些钩子。
- 回调接收 `(point, args, result)`。`args` 是本次调用参数的副本。数值点的 `before` 接收 `null`，第一个有限数值替代原计算，返回 `null` 则继续。`after` 接收当前数值，可逐次替换。替换结果受该点范围限制。
- 跳过 `month.CompetitorTick` 时，当月到期但未执行的竞品立项、策略和证券委托会过期。Step 6 可以为下月重新规划。
- `month.*` 的 `args.month` 是当前游戏月份。`before` 返回布尔值 `false` 会跳过该阶段的原逻辑。首个 `false` 结束该阶段的 `before` 链。`after` 收到是否放行该阶段的布尔值，其返回值被忽略。同一点在回调内重入时直接走原逻辑。

产业 Step 6 同步执行 `rival.game_duration`。通过返回值修改竞品研发时长。支持的标量写入排队到下一次产业 Tick，即时模拟写入会被拒绝。见 [Step 6 写入规则](ModBridge_API_参考.md#产业-step-6-的写入规则)。

## 查询世界科技

新建或载入职业后，用 `bridge.world_tech_ids()` 列出已知 ID。对每个 ID 分别查询世界可用性和玩家持有状态。竞争公司率先研发，或情景预置了没有持有方的科技时，该科技可以在世界中可用，玩家仍未持有。

```gdscript
func read_world_tech(bridge, id: String) -> Dictionary:
    return {
        "available": bridge.is_world_tech_available(id),
        "held": bridge.is_tech_researched(id),
        "prerequisites": bridge.world_tech_prerequisites(id),
        "origin": bridge.world_tech_origin(id),
    }
```

科技不可用时，`origin` 为空字典。有来源时包含 `kind` 和 `source`。用 `origin.get("company_id")` 和 `origin.get("month")` 读取可选的公司 ID 和开局起算月份，开局月为 `0`。[产业快照示例](examples/08_industry_snapshot/)会记录 `2d_v1` 和 `3d_v1` 的这些状态，按 F9 查看。

由脚本授予 `3d_v1` 前，须先让它的直接前置 `2d_v2` 在世界中可用。原版新职业中依次调用 `bridge.unlock_tech("2d_v2")`、`bridge.unlock_tech("3d_v1")`，再用 `bridge.is_tech_researched("3d_v1")` 验证。[ModBridge 科技接口与可运行示例](ModBridge_API_参考.md#世界科技)

## 开局科技

把以下内容写入数据 Mod 的 `data/industry_scenario.json`。新职业开局时，`3d_v1` 在世界中可用。需要同时让玩家持有时，在该条目中加入 `"owner": "player"`。

```json
{
  "schema": 1,
  "openingTechnologies": [{ "id": "3d_v1" }]
}
```

- `schema` 必须是 JSON 整数 `1`。`openingTechnologies` 是数组。每个条目只接受必填的 `id` 和可选的 `owner`。`id` 必须匹配当前目录中已知的科技 ID，区分大小写。同一个 Mod 里的 `techs.json` 在情景补丁之后加载。引用自定义科技时，通过依赖关系让提供者先加载。
- `owner` 省略或为 `null` 时只建立世界来源。填写公司 ID 时，该公司同时持有科技。加载器检查字符串格式，允许尚未注册的公司 ID。`id` 和非空值的 `owner` 都须为非空白字符串，长度最多 160 个 UTF-16 代码单元，无首尾空白或控制字符。
- 同一份补丁内或不同启用 Mod 间重复声明同一科技 ID 时，后一个声明所在的整份补丁会被拒绝。重复 JSON 键、未知条目字段、无效类型或未知 ID 也会使补丁失败。加载日志给出条目路径。补丁至少要提交一项有效更改，空数组本身不算更改。
- 开局条目在新职业写入第 `0` 月的 `Snapshot` 记录，`source` 为 `scenario_mod`。该条目只预置指定科技，自身直接前置无需已经可用。已有职业从存档恢复世界科技记录。

[产业情景的平衡字段](03-数据Mod/产业情景.md) · [English scenario reference](Industry_Scenario.en.md#opening-technologies)

## 查询和修改本体数据

| 要操作的数据 | 接口与边界 |
| --- | --- |
| 实时模型 | `reflect_models()` 枚举模型，`reflect_schema(model)` 给出字段类型、`writable` 和可写范围。`reflect_count(model)` 是当前行数。`reflect_get(model, row, field)` 读取标量，`reflect_set(model, row, field, value)` 写入许可字段，失败返回 `false`。行号从 0 开始，读档或列表变化后重新查询。无效读取返回 `null`。 |
| 模型种类 | `employee`、`project`、`team`、`software` 有可写字段，如 `Salary`、`SuggestedPrice`、`ProdSlider`、`Price`。`released`、`stock`、`furniture`、`software_release` 只读。已发行游戏即使仍位于 `project` 中，也受写保护。`software` 只含当前主线软件项目，空闲时为 0 行。 |
| 软件平衡表 | `reflect_tables()` 枚举 10 张表及其行列数、元素类型、上下限。`reflect_cell(table, row, col)` 读取，`reflect_set_cell(table, row, col, value)` 写入。一维表的列号为 `0`。整数单元格要求整值。离开本体场景时恢复原表值。 |

模型名、字段名和表名均区分大小写。枚举字段读作字符串。只有白名单字段接受有限数值，越界或向整数字段写入小数会返回 `false`，不会截断。未知模型的 schema 为空、行数为 0。表读取失败返回 `null`，写入失败返回 `false`。

控制台输入 `modkit` 查看模型名，`modkit schema team` 查看 `ProdSlider` 的写入范围，`modkit tables` 查看表结构。可先读 `reflect_cell("software.Interest", 0, 0)`，再写入范围内的整数，观察软件受众预测变化。

## 保存进度与替换场景

- **随本体存档保存。** `gameplay_slot_set(mod_id, json)` 接受有效 JSON 字符串，例如 `JSON.stringify({"beats": 4})`。用自己的 Mod ID 分隔数据。空字符串删除该键，非法 JSON 返回 `false`。`gameplay_slot_get(mod_id)` 返回原字符串，缺少时返回 `""`。进度在本体存档写盘时落盘。脚本的 `OnLoad` 早于存档恢复，读取已有进度要等本体完成读档。C# `IModEntry` 对应使用 `OnSave(BinaryWriter)`、`OnLoadSave(BinaryReader)`。
- **全转换。** 在 `OnLoad` 调用 `gameplay_scene(factory)`。本场景接受第一个有效注册，后续注册返回 `false`。正常新游戏初始化完成后，游戏调用无参工厂。工厂须返回一个新建、未挂树的 `Node`。旧游戏场景退出后，由新根节点持有交互和状态。05 的 `Studio` 自己处理按钮和计数，一轮录音只保留在该场景中。

[ModBridge 常用 API](ModBridge_API_参考.md)

## 员工 2D 贴图

将[随包示例](README.md#随包示例--bundled-examples)中的 `07_employee_portraits` 整个文件夹复制到游戏程序旁的 `mods/`，在主菜单启用后打开存档。在员工名单、员工详情和已占用的工位上可以看到机器人。可选的「首发之夜」DLC 合影也使用这些贴图。

```json
{
  "type": "data",
  "min_game_version": "1.0.0beta1",
  "employee_portraits": {
    "default": "portraits/desk_robot.png",
    "founder": "portraits/robot_founder.png"
  }
}
```

数据和脚本 Mod 均可在 `mod.json` 声明这两个可选槽位。`default` 用于全员，创始人优先使用 `founder`。同一槽位按 Mod 加载顺序取最后一张有效图；无有效覆盖时使用已启用支持包的轮换服装。停用或改图后，从主菜单重新进入存档。

每张 PNG 最大 512 × 512 像素、2 MiB，支持透明背景。路径相对于 `mod.json`，目录和文件名可用字母、数字、空格、点、下划线和短横线。使用普通文件及目录，避免隐藏路径、上级目录、绝对路径和符号链接。文件无效时该槽位保留上一个有效值，加载日志会注明 Mod 和槽位。
