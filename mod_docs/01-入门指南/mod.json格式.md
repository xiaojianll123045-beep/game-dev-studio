# mod.json 格式参考

`mod.json` 是每个模组的配置文件，必须放置在模组文件夹的根目录。

最小清单是 `{}`（数据 Mod）。本地安装布局为 `mods/<文件夹名>/mod.json`。加载器先扫描程序旁的 `mods/`，再扫描 `res://mods/` 的直属非点号目录，同路径或同 ID 只保留首次发现者。工坊使用已安装订阅目录下的 `mod.json`，ID 为 `.workshop-<PublishedFileId>`。

## 字段说明

| 字段 | 类型 | 必填 | 描述 |
|------|------|------|------|
| `version` | String | 否 | 版本号，默认 `"1.0"` |
| `author` | String | 否 | 作者名称，默认空 |
| `type` | String | 否 | 模组类型：`data`、`script` 或 `language`，默认 `"data"` |
| `min_game_version` | String | 否 | 兼容的最低游戏版本，默认 `"0.1"` |
| `icon` | String | 否 | 模组图标路径，默认空 |
| `dependencies` | Array | 否 | 依赖的模组 ID 列表 |
| `optional_dependencies` | Array | 否 | 可选依赖的模组 ID 列表 |
| `conflicts` | Array | 否 | 冲突的模组 ID 列表 |

> **注意：** 以下字段代码当前**忽略**：
> `entry_point`、`hooks`、`tags`、`screenshots`、`license`、`repository`、`compatibility`

---

## 多语言显示名称（可选）

在 `mod.json` 同级目录下创建 `mod_{语言代码}.json` 文件来提供不同语言的显示名称和描述：

| 文件名 | 语言 |
|--------|------|
| `mod_zh.json` | 中文 |
| `mod_en.json` | English |

格式如下：

```json
{
    "name": "模组显示名称",
    "description": "模组的详细描述"
}
```

游戏按当前游戏语言选 `mod_zh.json` 或 `mod_en.json`。只有该文件不存在时，才从 `mod.json` 读取 `name` 和 `description`。语言文件存在但缺字段时保留默认值（文件夹名、空描述），不会逐字段回退或改读另一种语言。

## 完整示例

### mod.json（配置）
```json
{
  "version": "2.1.0",
  "author": "ModMaster",
  "type": "data",
  "icon": "icon.png",
  "dependencies": ["core_lib"],
  "min_game_version": "0.1"
}
```

### mod_zh.json（中文显示）
```json
{
  "name": "高级平衡调整",
  "description": "调整游戏开发的基础评分"
}
```

### mod_en.json（英文显示）
```json
{
  "name": "Advanced Balance Tweak",
  "description": "Adjusts initial game development scores"
}
```

## 模组类型

| 类型值 | 说明 |
|--------|------|
| `data` | 数据模组 — 修改游戏数值、配置和内容 |
| `script` | 脚本模组 — 添加自定义逻辑和功能 |
| `language` | 语言模组 — 提供翻译和本地化 |

## 注意事项

- `id` 字段不参与识别。依赖和冲突填写实际 ID（区分大小写）。
- `dependencies` 要求所列模组已启用且成功应用，否则跳过当前模组。硬依赖循环及等待该循环的模组也会被跳过。
- `optional_dependencies` 让可加载的可选依赖尽量先应用。可选循环会打破平局，自定义顺序只影响具备加载条件的候选项。
- `conflicts` 列出的 ID 已启用时跳过声明冲突的一方。单向声明不会自动禁用另一方。
- `min_game_version` 按点分隔逐段比较整数，缺失或不可解析的段按 0。要求高于游戏版本时跳过当前模组。
