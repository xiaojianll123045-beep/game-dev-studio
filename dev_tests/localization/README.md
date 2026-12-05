# 语言质量回归

在项目根目录运行。静态检查使用 Python 3.9+ 的标准库，实机冒烟使用 Windows、Godot 4.7 Mono 及项目所需的 .NET SDK。

```powershell
python dev_tests/localization/check.py
python dev_tests/localization/check_glossary.py
python dev_tests/localization/check.py --available-only
python -B -m unittest discover -s dev_tests/localization -p "test*.py"
python -B dev_tests/localization/check_pck.py build/GameTycoon.pck
./dev_tests/localization/run-smoke.ps1
./dev_tests/localization/run-smoke.ps1 -Routing
./dev_tests/localization/run-smoke.ps1 -Browser
./dev_tests/localization/run-smoke.ps1 -Catalogs
```

引擎不在 PATH 时，向 `run-smoke.ps1` 传入 `-Godot` 和控制台版引擎的完整路径。各检查分别返回退出码，有缺陷或流程未跑完时返回非零。

## 术语表

`发行素材/多语言商店素材/本地化名词表.csv` 是游戏与商店文案共用的术语表。按中英文语境区分人名、岗位、公司、财务指标和操作。固定名称、报表标签和保留原文的梗可在 `runtime_ref` 列填写 `路径/{lang}.json#词条键`。`check_glossary.py` 按游戏注册的 Steam 语言逐项比对显示文本，并检查每行的翻译和双语语境。句中的格变化、复数和自然语序依上下文处理。

## 静态检查

默认按运行时语言表检查全部正式语言的领域词典、菜单、鸣谢、百科和 `inline_{code}.json`。翻译分批交付时可用 `--available-only` 检查现有文件。繁中按简中词典的最终有效键检查，其余语言对照英文源文。inline 文件的键是英文原文或格式串，值保留源文中的格式参数。

`check.py` 读取 `Loc.LocaleSections` 的实际顺序，逐个解析主表、教程和各领域的中英文 JSON。键重复时采用最后一次赋值。按合并后的有效值检查键、英文汉字、格式串和两种语言的空选项。占位符允许调整语序和重复引用，同一个参数的对齐、数值格式及精度也纳入比较。脚本另查未注册的领域包、菜单覆盖、特别鸣谢及百科。英文只对鸣谢 `name` 字段的完整署名「砍补亲品木」放行。

输出按作用范围与键名定位。`game` 表示进游戏时重新加载后的词典，`menu` 单列菜单覆盖触及的键，包含覆盖时继承自主表的值。可用 `--root` 检查指定工作树或冒烟副本。

DLC 检查按语言读取清单、玩法界面、成就和外观目录，逐项对照格式参数。带有记录 ID 的成就和物品行用 `id_ID` 存放印尼语，文件名和运行时语言代码仍为 `id`。

`check.py` 还从 `scripts/**/*.cs` 提取 `Loc.Tr/TrF` 的完整键字面量，并按源码中的枚举、章节 ID、卡牌、科技、内置指令和资金收支类别等展开动态键。每种语言都独立对照运行时合并表，报错带产生键的文件与行号。`PlaytestText.Get` 的字面量单独对照其运行时注册的双语表。开放的 Mod 键和任意计算表达式不在静态枚举范围内。

快扫统计保留两种原始正则的口径，便于复核。首次审查中，首段字符串匹配 2,357 个，主表以外 850 个。要求字符串后跟逗号或右括号时为 2,345 / 838。两组相差 12 个拼接前缀，其中包括 `evt.streamer_meme.opt`。剔除注释示例 `ui.money_fmt` 后，实际直接引用 2,344 个。

## 独立核验导出 PCK

`check_pck.py` 接受 PCK 路径和可选的 `--godot` 控制台引擎路径。它启动空临时项目，挂载指定包，按 `Loc.Init` 的 `FileExists → Open(Read) → GetAsText` 读取每一层的原路径。每份 JSON 对照当前工作树的键和值，忽略排版差异。随后按加载顺序合并，输出各语言 `sim.release` 的速通日志、媒体评测日志和服务器过载描述。若只找到 `.json.remap`、内容缺失或与源码不同，命令返回非零。同时核对菜单、鸣谢、百科和 inline 原文件。通过时输出 `PCK PASS` 及核验文件数。

`test_pck.py` 用 Godot 实际制作正常包和缺少可读 JSON、仅含对应 `.remap` 的测试包，分别断言成功和失败。它使用临时目录。测试机没有 Godot 时只跳过此集成用例。

## 窗口冒烟

`-Catalogs` 从实际交付的文件逐语言核对主菜单、inline、百科和鸣谢。实机测量主菜单左栏、标题字形、操作按钮与右侧插画的边界，检查页脚按钮互不遮挡，并保存德语全屏和两种窗口尺寸的截图。

`-Browser` 打开实机设置中的语言页，检查两种中文、阿拉伯语和九种新增语言，验证搜索、窄窗口单列、回车选中、Esc 返回和原生文字布局。

`-Routing` 在 `.godot/localization-tests/` 的独立项目副本里写入带语言标记的测试词条，逐项操作全部已注册语言选项和自动选项，检查设置持久化、引擎 locale、ModBridge、菜单、百科、游戏内桌面、玩家文本及招聘和竞品的姓名顺序。`es_419` 在 Godot 4.7 内使用 `es_MX`，游戏数据和 Mod 接口均使用 `es_419`。

脚本复制当前源码和资源到唯一的临时项目，使用独立玩家配置、离线 Steam 环境和实际 OpenGL 视口，从产品主菜单启动。点击中英文关于页后逐字读取署名控件，核对其矩形处在可视区域，截图后点击关闭。随后从英文菜单进入新游戏，创建创始人并处理教程邀请。

测试在开局档中放入固定的开发项目与已发售项目。财务流水还会在两种语言下读取同一笔软件服务费的行标签与提示。开发中心、团队与后续开发窗口分别核对百分比、当前任务的项目名、评分和销量。通过发售事件历史排除随机池中的其他候选，从真实收件箱打开 `speedrun` 与 `major_review`，检查标题、项目名、分数和三个选项。选择 B 后检查销量、日志与弹窗关闭。最后通过游戏设置切回中文，在同一局中重新打开上述窗口和事件。

导入日志、引擎日志及所有截屏保留在运行时打印的临时目录。通过时输出 `L10N PASS`。本次移除关于页覆写后的实测记录在 `evidence/smoke.txt`，旁边保留双语关于页和两个英文事件的原始视口截屏。
