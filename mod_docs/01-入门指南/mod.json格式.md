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
| `employee_models` | Object | 否 | 员工模型槽位到 Mod 内模型文件的映射，支持 `.fbx`、`.glb` 和 `.gltf` |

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

游戏先读当前语言的 `mod_<代码>.json`。`name` 和 `description` 各自回退到 `mod_en.json`、`mod.json`。仍缺少名称时显示文件夹名，仍缺少描述时留空。完整代码见[语言包制作](../04-语言Mod/语言包制作.md)。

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

## 员工模型替换

将[机械手套示例](../07-示例/employee_models)整个文件夹复制到游戏程序旁的 `mods/`，在主菜单启用后进入存档。默认让每位办公室员工戴上左手机械手套，创始人也适用。模型直接读取 `.fbx`、`.glb` 和 `.gltf` 原文件。外部贴图和 `.bin` 文件应按模型中记录的相对路径一起分发。更改文件后，返回主菜单再进入存档。

只换左手时，`mod.json` 可直接使用下面的配置。换右手使用 `HandR`，两只手也可以分别指定文件。

```json
{
  "type": "data",
  "min_game_version": "0.3.1",
  "employee_models": { "HandL": "models/glove.fbx" }
}
```

要试用示例内的坐姿机器人，把 `employee_models` 改成下面的对象。`Full` 单独使用即可替换整身。此例还在机器人的左腕上叠加了手套。

```json
{
  "Full": "models/desk_robot.glb",
  "HandL": "models/glove.fbx"
}
```

| 槽位（区分大小写） | 原点与用途 |
| --- | --- |
| `Full` | 椅面中心为原点，按米制作，+Y 朝上，+Z 面向键盘。按就坐姿势导出。可以使用任意骨架和材质，名为 `Typing` 的动画会循环播放，静态模型保持导出姿势。员工姓名、点击和经营数据由游戏管理。 |
| `HandL`、`HandR` | 分别对接负 X 和正 X 侧的腕部。原版静止打字姿态下，手部文件局部 −Y 指向指尖，+Z 指向手背。游戏保留关节与打字动作。原版和支持包服装共用同一套部件尺寸。 |
| `Head`、`FootL`、`FootR` | 原点分别对齐头部中心或对应脚部节点。头部一并替换头发和面部表情，可在新资源内自带五官。 |

自制整身模型如需继续挂接部件，请把对应部分拆成独立的同名 3D 节点（例如 `HandL`），将该部分可见几何放在节点自身或其子树内。蒙皮模型也可以挂在同名骨骼附件下。单一蒙皮网格里只有骨骼名时，游戏无法自动分割手部多边形。整身建模可参考随附的 `desk_robot.glb`。

路径相对于 `mod.json` 所在目录，使用 `/`。数据和脚本 Mod 都可以声明此字段。按 Mod 实际生效顺序处理，每个成功加载的 `Full` 都会重建基底并清除更早的部件覆盖，然后应用本 Mod 指定的部件。后加载的有效同槽部件优先。文件读取失败时保留该槽之前的有效外观，日志记录文件名。整身模型缺少指定挂点时跳过该部件。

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
