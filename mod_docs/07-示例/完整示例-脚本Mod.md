# 完整示例 — 将 AI 词元抽取价格减半

发行包中的 `mod_docs/examples/04_gameplay_toolkit`（源码中的 `mod_examples/04_gameplay_toolkit`）可以直接安装。将整个文件夹复制到 `mods/`，使清单位于 `mods/04_gameplay_toolkit/mod.json`。

**mod.json**

```json
{"version":"1.0","author":"Uncle Wang Studio","type":"script","min_game_version":"0.1.0"}
```

**scripts/main.gd**

```gdscript
extends Node

func OnLoad(_game, bridge):
    bridge.gameplay_hook("research.draw_price", "after", _discount, 0)

func _discount(_point, _args, price):
    return int(price / 2.0)
```

主菜单启用本示例，确认信任后进入本体。在只有该示例影响价格时，AI 研究词元抽取实际收费 1500（原价 3000）。回调的第三个参数是当前价格，返回值成为新价格。用 F10 打开控制台，输入 `modkit points` 可查看此点的名称。

需要查看快捷键的例子时，源码中的 `mod_examples/02_dev_booster/scripts/main.gd` 演示了项目评分、员工疲劳和解锁科技。源码样例 01 和 02 的按键代码仍调用 `b.toast`，在当前 GDScript 绑定上执行到提示时会报错。改编时可使用 `b.get_game_manager().ShowToast("提示", "操作完成", Color.WHITE, 6.0)`。其他接口见 [ModBridge 参考](../ModBridge_API_参考.md)。
