# 完整示例 — 声音工作室

将发行包 `mod_docs/examples/06_studio_content` 或源码 `mod_examples/06_studio_content` 的整个文件夹复制到 `mods/`。在主菜单启用并进入本体。目录中有以下可逐项验证的内容。

| 文件 | 游戏中的效果 |
| --- | --- |
| `mod.json`、`mod_zh.json`、`mod_en.json` | `type` 为 `data`，模组列表按当前语言显示名称与说明。 |
| `data/components.json` | 立项时装备「现场录音套件」，初始音频评分增加 14。 |
| `data/traits.json` | 普通招募有机会抽到「现场录音师」，员工详情中可见其特质。 |
| `locale/zh.json`、`locale/en.json` | 提供特质与组件的游戏内文本。 |
| `assets/icons/home.svg` | 办公室按钮换成带波形的图标。 |

可以先只试组件。以下是示例中 `components.json` 的条目，顶层是数组。

```json
[{"id":"field_recording_kit","name":"Field Recording Kit","category":"Audio","synergy_tags":["sound"],"effects":[{"attr":"audio","bonus":14}]}]
```

[组件字段](../03-数据Mod/自定义组件.md) · [特质字段](../03-数据Mod/自定义特质.md)
