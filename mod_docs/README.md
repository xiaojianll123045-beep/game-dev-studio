# 游戏开发商 · Mod 开发指南 / Game Developer Tycoon Mod Kit

## 快速开始 / Quick start

1. 将发行包中 `mod_docs/examples/04_gameplay_toolkit` 整个文件夹复制到游戏程序旁的 `mods/`。确认 `mods/04_gameplay_toolkit/mod.json` 存在。
2. 在主菜单启用该示例。只对信任来源的脚本确认授权，然后开新档。
3. 按 F10，输入 `list_mods` 检查加载状态，输入 `modkit points` 查看玩法钩子。这个示例将 AI 词元抽取费用减半。

Copy `examples/04_gameplay_toolkit` into `mods/` beside the executable. Enable the sample in the main menu and start a new career. Only approve scripts you trust. Press F10 and run `list_mods` to verify loading. This sample halves the AI token draw price.

[离线双语手册 / Offline handbook](Mod_Documentation.html) · [已知问题](KNOWN_ISSUES.md)

## 开发参考 / Reference

| 中文 | English |
| --- | --- |
| [清单与加载规则](01-入门指南/mod.json格式.md) · [类型与数据文件](02-Mod类型/类型概述.md) | [Manifest and data files](Mod_Documentation.html) |
| [语言包与示例](04-语言Mod/语言包制作.md) · [脚本、通信与存档](05-脚本Mod/脚本开发.md) | [Language packs and scripting](Mod_Documentation.html) |
| [C# ModAPI](06-高级技巧/ModAPI参考.md) | C# reference (Chinese) |
| [玩法 Mod 入门与工具参考](Gameplay_Mod_Kit.zh.md) | [Gameplay mod quick start and reference](Gameplay_Mod_Kit.en.md) |
| [ModBridge 常用 API](ModBridge_API_参考.md) | [ModBridge API reference](ModBridge_API_Reference.md) |
| [产业情景与 ModBridge 接口](03-数据Mod/产业情景.md) | [Industry scenario and ModBridge API](Industry_Scenario.en.md) |
| [世界状态快照 API](World_Snapshots.zh.md) | [World snapshot API](World_Snapshots.en.md) |
| [F10 控制台、错误日志和外部工具](GAME_CONSOLE.md) | [F10 console, diagnostics and shell/AI access](GAME_CONSOLE.md) *(bilingual in one file)* |
| [联机数据同步接口](MULTIPLAYER_SYNC.md) | [Multiplayer data sync API](MULTIPLAYER_SYNC.md#english) *(bilingual in one file)* |
| [DLC 清单与制作接口](DLC_API.md) | [DLC manifest and authoring interfaces](DLC_API.md#english) *(bilingual in one file)* |
| [工坊上传命令 `--upload-mod`](WORKSHOP_UPLOAD.md) | [Workshop upload command](WORKSHOP_UPLOAD.md) *(bilingual in one file)* |
| [员工 2D 贴图](01-入门指南/mod.json格式.md#员工-2d-贴图) | [Employee portraits](Gameplay_Mod_Kit.en.md#employee-portraits) |

## 随包示例 / Bundled examples

工坊订阅下载完成后也需要在主菜单启用。 / Enable Workshop subscriptions in the main menu after download.

| 示例 / Sample | 清单类型 / Type | 最低游戏版本 / Minimum game version | 演示 / Demonstrates |
| --- | --- | --- | --- |
| `04_gameplay_toolkit` | `script` | `0.1.0` | 玩法钩子 / Gameplay hooks |
| `05_total_conversion` | `script` | `0.1.0` | 独立节拍工作室 / Beat Studio total conversion |
| `06_studio_content` | `data` | `0.1.0` | 特质、组件和图标 / Traits, components and icon |
| `07_employee_portraits` | `data` | `1.0.0beta1` | 员工与创始人 2D 贴图 / Employee and founder portraits |
| [`08_industry_snapshot`](examples/08_industry_snapshot/) | `script` | `1.0.0beta1` | 产业、园区与 Runtime Fee 回执 / Industry, campus and Runtime Fee receipts |
| [`09_world_snapshots`](examples/09_world_snapshots/) | `script` | `1.0.0beta1` | 生涯状态与七个设计查询域 / Career state and the seven design snapshot domains |

源码目录中，04–07 位于 `mod_examples/`，08–09 位于 `mod_docs/examples/`。这些示例可在本体中使用，08 和 09 可以分别启用。游戏版本以主菜单或 F10 控制台的 `version` 为准，源码读取 `project.godot` 中的 `application/config/version`。`min_game_version` 使用游戏版本字符串，Windows 文件属性会显示对应的数字版本（`1.0.0beta3` 对应 `1.0.0.3`）。同一游戏版本的不同构建也可能有不同接口。世界快照脚本应检查桥接方法和 API 版本。

In a source checkout, 04–07 are in `mod_examples/` and 08–09 are in `mod_docs/examples/`. The samples work with the base game, and 08 and 09 can be enabled independently. Use the version shown in the main menu or by `version` in the F10 console. Both read `application/config/version` from `project.godot`. Use the game version string for `min_game_version`. Windows file properties display the numeric equivalent (`1.0.0.3` for `1.0.0beta3`). Builds with the same game version can expose different APIs. World snapshot scripts should check for the bridge methods and the API version.
