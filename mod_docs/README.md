# Game Developer Tycoon · Official Mod Kit

游戏开发商 · 官方玩法 Mod 工具

| 中文 | English |
| --- | --- |
| [玩法 Mod 入门与工具参考](Gameplay_Mod_Kit.zh.md) | [Gameplay mod quick start and reference](Gameplay_Mod_Kit.en.md) |
| [Mod 类型与数据文件](02-Mod类型/类型概述.md) | [Mod types and supported data files (Chinese)](02-Mod类型/类型概述.md) |
| [ModBridge 常用 API](ModBridge_API_参考.md) | [ModBridge API reference](ModBridge_API_Reference.md) |
| [F10 控制台、错误日志和外部工具](GAME_CONSOLE.md) | [F10 console, diagnostics and shell/AI access](GAME_CONSOLE.md) |
| [联机数据同步接口](MULTIPLAYER_SYNC.md) | [Multiplayer data sync API](MULTIPLAYER_SYNC.md#english) |
| [DLC 清单与制作接口](DLC_API.md) | [DLC manifest and authoring interfaces](DLC_API.md#english) |
| [工坊上传命令 `--upload-mod`](WORKSHOP_UPLOAD.md) | [Workshop upload command](WORKSHOP_UPLOAD.md) |
| [外部员工模型与部件替换](01-入门指南/mod.json格式.md#员工模型替换) | [External employee models](Gameplay_Mod_Kit.en.md#external-employee-models) |

发行包的 `mod_docs/examples/` 存放示例。复制所选示例的整个文件夹到游戏程序旁的 `mods/`，然后在主菜单启用。源码运行时从 `mod_examples/` 复制到项目根目录的 `mods/`。Steam 工坊条目由游戏直接从 Steam 报告的已安装目录发现，仍需在游戏内启用。详见[清单与加载规则](01-入门指南/mod.json格式.md)。

In the installed game, copy a whole sample folder from `mod_docs/examples/` to `mods/` beside the executable, then enable it in the main menu. In a source checkout, copy from `mod_examples/` into the project’s `mods/` directory. For a Workshop subscription, wait for Steam to finish installing the item, then enable it in the game.
