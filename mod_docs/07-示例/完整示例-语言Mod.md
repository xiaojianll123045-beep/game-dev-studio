# 完整示例 — 中英双语文本

源码 `mods/02_chinese_mod` 提供一份语言模组。复用时保留以下结构，将整个目录放在 `mods/` 下并在主菜单启用。

```
02_chinese_mod/
├── mod.json          # type 为 language
├── mod_zh.json       # 模组列表的中文说明
├── mod_en.json       # 模组列表的英文说明
└── locale/
    ├── zh.json       # 游戏内中文文本
    └── en.json       # 游戏内英文文本
```

其 `locale/zh.json` 内容为：

```json
{
  "mod.example.title": "【Mod示例】欢迎使用 Mod 系统！",
  "mod.example.desc": "这个文本来自语言 Mod，你可以在这里添加自定义翻译。"
}
```

这些是新增文本键。可在依赖该语言模组的脚本 Mod 中显示它们，或将 `locale/` 直接放在同一个脚本 Mod 中。

```gdscript
extends Node

func OnLoad(game, bridge):
    game.ShowToast(bridge.mod_text("mod.example.title"), bridge.mod_text("mod.example.desc"), Color.WHITE, 6.0)
```

[语言包制作](../04-语言Mod/语言包制作.md)
