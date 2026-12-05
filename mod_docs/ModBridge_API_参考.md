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

### 🔬 科技
| GDScript 调用 | 说明 |
|----------|------|
| `b.all_tech_ids()` | 返回所有科技 ID 的 Array |
| `b.is_tech_researched(id)` | 检查是否已解锁 |
| `b.unlock_tech(id)` | 解锁指定科技 |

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

```gdscript
# mods/my_cheat/scripts/main.gd
extends Node

var b = null

func OnLoad(gm, bridge):
	b = bridge
	b.log("Mod 已加载！")
	b.add_money(500000)
	b.unlock_tech("3d_v1")
	gm.ShowToast("🚀", "Mod 已生效！", Color.WHITE, 6.0)

func _process(delta):
	if Input.is_key_pressed(KEY_F1) and not _f1:
		_f1 = true
		b.max_scores()
		b.zero_fatigue()
		b.get_game_manager().ShowToast("✨", "作弊已激活！", Color.WHITE, 6.0)
	elif not Input.is_key_pressed(KEY_F1):
		_f1 = false

var _f1 = false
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
