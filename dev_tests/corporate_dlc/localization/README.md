# 集团 DLC 本地化接入

模型的 `get_locale()` 按需加载同目录的 `group_locale.gd`，并缓存到模型实例。读取器从该 DLC 的 `locales/en.json` 和 `locales/zh.json` 各读一次。桌面的 `t(key)` 和入口的 `translate(key)` 都使用该实例。指南通过 `d.t(key)` 读取。

```gdscript
var caption: String = model.get_locale().text("guide.next_step") % studio.name
```

每次 `text(key)` 调用都读取当前语言。`zh` 选择中文，其他语言默认英文。如果选中的词条缺失，会依次尝试另一种语言和键名。人名、公司名、作品名、金额和月份继续由调用处传入。命名占位符用 `.format({...})`，翻译可以调整顺序。`%s`、`%d`、`%.2f` 等位置占位符保留顺序和格式，格式串内的百分号写作 `%%`。

## 模型与宿主适配对接

模型仍通过 `_init(host)` 构造，并将适配器的 `get_lang` 作为读取器的语言回调。`title_of(game)` 优先返回当前语言的存档作品名，仅在该字段缺失时用 `work.fallback_title` 和历史序号生成显示名称。

## 在项目根目录验证

```powershell
python -B dev_tests/corporate_dlc/localization/check.py --external build/DLC/company_governance
python -B dev_tests/corporate_dlc/localization/test_check.py
python -B dev_tests/corporate_dlc/localization/smoke.py --external-dlc DLC/company_governance
```

`check.py` 校验双语键、格式占位符和 GDScript 调用。它会展开字符串字面量拼接的键，报告无法从源码验证的动态键、遗留双语调用和界面脚本中的中文字符串。变量值在查词后的格式化与拼接仍由调用方负责。传 `--external` 时还会扫描安装副本并逐条比对词表。上面的 `smoke.py` 命令用 Godot 运行源码夹具，再把工作区的 DLC 放在 `GameTycoon.exe` 的隔离副本旁进行实测。它恢复 schema 1 存档，并在英中切换时检查销量榜旧标题、已有作品名和指南。测试 PCK 含同名干扰词表，用于检出意外读取主包的情况。

整包同步后，直接运行 `smoke.py` 即可复测实际安装副本，默认取可执行文件旁的 `DLC/company_governance`。可用 `--godot` 和 `--game` 指定引擎及游戏程序。
