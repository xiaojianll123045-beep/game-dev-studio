# 玩法 Mod 工具

[文档首页](README.md) · [English](Gameplay_Mod_Kit.en.md)

## 从可运行示例开始

发行包中，从 `mod_docs/examples/` 复制一个完整示例文件夹到游戏程序旁的 `mods/`。运行源码时，从 `mod_examples/` 复制到项目根目录的 `mods/`。例如 `mods/04_gameplay_toolkit/mod.json`。在主菜单的 Mod 列表中启用它，按提示确认信任，再选「新游戏」。

| 示例 | 进入游戏后观察什么 |
| --- | --- |
| `04_gameplay_toolkit` | AI 研究的词元抽取费用从 3000 降到 1500。脚本改的是实际计费规则。 |
| `05_total_conversion` | 新游戏进入节拍工作室。录满四拍后按钮停用，可返回主菜单。选择读取本体存档时仍进入原工作室。 |
| `06_studio_content` | 招募现场录音师，立项时装备音频评分 +14 的现场录音套件，在办公室按钮查看带波形的新图标。 |

本地 Mod 的 ID 取自文件夹名。04 和 05 的清单使用 `"type": "script"`，06 使用 `"type": "data"`。三个示例的 `min_game_version` 都是 `0.1.0`，表示最低游戏版本。显示名和说明写入 `mod_zh.json` 和 `mod_en.json`。脚本 Mod 的 `scripts/` 直属 `.gd` 各挂到一个新节点上，加载器随后调用 `OnLoad(game, bridge)`。在这里使用传入的桥接对象。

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

`gameplay_points()` 当前列出 **86 个拦截点**，其中 **42 个数值规则、44 个月度阶段**。`before` 和 `after` 是同一点的两个时机。游戏内按 **F10**，输入 `modkit points` 获取区分大小写的完整名称，如 `dev.speed`、`exchange.fee`、`employee.training_cooldown`、`month.PayRent`。

- `gameplay_hook(point, phase, callback, priority)` 成功时返回正整数，失败返回 `0`。同一时机按优先级从小到大执行，同优先级按注册顺序。用 `gameplay_unhook(token)` 提前撤销。离开本体场景会清除这些钩子。
- 回调接收 `(point, args, result)`。`args` 是本次调用参数的副本。数值点的 `before` 接收 `null`，第一个有限数值替代原计算，返回 `null` 则继续。`after` 接收当前数值，可逐次替换。替换结果受该点范围限制。
- `month.*` 的 `args.month` 是当前游戏月份。`before` 返回布尔值 `false` 会跳过该阶段的原逻辑。首个 `false` 结束该阶段的 `before` 链。`after` 收到是否放行该阶段的布尔值，其返回值被忽略。同一点在回调内重入时直接走原逻辑。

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
