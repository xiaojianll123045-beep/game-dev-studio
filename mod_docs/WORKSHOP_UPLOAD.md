# Steam 创意工坊上传 / Steam Workshop uploads

## 从游戏发布

1. 在 Steam 中登录拥有本游戏的账号，进入主菜单的 **Mod 管理 → 上传到创意工坊**。也可以只使用 `--upload-mod` 启动，直接打开同一个发布窗口。
2. 点 **浏览…** 选择自己维护的 Mod 源目录。`mod.json` 必须直接位于该目录下。上传会包含整个目录，请先移出私人文件、备份和开发工具。上传器只读取文件，无需启用或运行 Mod。
3. 首次发布时留空条目 ID。更新已有作品时，可填写其 Steam 作品页面地址中 `id=` 后的十进制数字。**提交上传** 会公开新作品。更新现有作品时保留其可见性。
4. 等待结果。成功后可通过 **打开条目页面** 查看作品。需要接受协议时，在自己的条目页面按 Steam 提示完成操作，再用同一目录重试。

标题与描述遵循游戏的 Mod 清单规则。优先使用当前语言的 `mod_<代码>.json`，缺少的名称或描述依次从 `mod_en.json` 和 `mod.json` 补齐，缺省标题使用目录名。可在根目录放一张非空、小于 1 MiB 的 `preview.png` 或 `preview.jpg`，优先使用 PNG。不提供图片会保留已有预览。请使用普通本地文件，含符号链接、联接点或位于订阅缓存的目录会被拒绝。

## 启动参数

以下 PowerShell 示例中的路径和 ID 是占位值。带目录的命令会**立即提交**，结果写入游戏日志/控制台，随后退出。Steam 启动选项可使用同样的 `-- --upload-mod …` 参数。

```powershell
# 独立发布窗口，点击提交后才开始上传
.\GameTycoon.exe -- --upload-mod

# 批处理：发布这个目录，或用其本地记录更新已有条目
.\GameTycoon.exe --headless -- --upload-mod 'D:\My Mods\Studio Pack'

# 批处理：明确更新自己的条目
.\GameTycoon.exe --headless -- --upload-mod --mod-dir 'D:\My Mods\Studio Pack' --published-id 1234567890
```

Godot 的 `--` 分隔引擎选项和游戏参数。相对路径以进程工作目录为基准。`--published-file-id` 和 `--workshop-id` 是 `--published-id` 的别名。仅传 `--upload-mod --published-id ID` 会打开预填 ID 的窗口。无窗口模式需要目录。退出码 `0` 表示提交成功，`1` 表示验证、连接或上传失败，`2` 表示启动参数错误，`3` 表示需要接受协议。

## 重试与恢复

- 同一电脑、同一游戏用户数据目录和同一源目录会复用条目 ID。上传器在创建回调返回 ID 时就保存记录，即使随后提交失败，也可直接重试。搬移或重命名目录、换电脑或清空游戏数据后，首次重传时请显式指定原 ID。
- 创建请求发出后若中断且没有收到 ID，自动重试会停止。先在当前 Steam 账号的工坊作品中查找条目，包括尚未公开的作品。找到后用该 ID 重试。**只有确认没有创建作品时**才关闭上传器，删除错误信息指出的那一个 `.state` 文件，然后重试创建。
- 记录保存在 `user://workshop_uploads/`，不会写入 Mod。对同一目录并行上传时，等待先前的上传完成即可。若 Steam 返回 `AccessDenied`，请检查当前账号是否有权编辑目标作品。

## English

Open **Mod Management → Upload to Workshop**, or launch with `--upload-mod` alone for the standalone uploader. Choose your source folder with `mod.json` at its root. Review the entire folder because all files are submitted. The uploader reads the Mod without enabling it. Optionally include `preview.png` or `preview.jpg` under 1 MiB. The active game language determines the title and description using the normal Mod manifest rules.

Leave the ID blank for a new public item. To update an existing item, enter the decimal `id` from its Workshop page. Updates preserve existing visibility. Press **Upload**, wait for the result and use **Open item page** to inspect it. If Steam requests the Workshop agreement, accept it on the item page and retry the same folder.

The commands above also work in English. Supplying a folder starts the submission immediately. `--mod-dir` accepts a folder with spaces when quoted. `--published-id`, `--published-file-id` and `--workshop-id` identify an existing item. Use Godot's `--` separator after engine options. Exit codes are `0` for success, `1` for upload or validation failure, `2` for invalid arguments and `3` for the Workshop agreement.

The uploader records the ID before submitting any content. Retries from the same folder and game profile reuse it. After moving the folder or switching computers, supply the existing ID explicitly. If creation was interrupted before Steam returned an ID, check your personal Workshop files, including unpublished items, and retry with the recovered ID. Only after confirming that no item was created, close the uploader and remove the specific `.state` file named in the error. Other folders have separate records under `user://workshop_uploads/`.

## 园区蓝图 / Campus blueprints

在园区选择「蓝图拼装」档位（其他手动档位可点「蓝图拼装」页），选择房间、整层或整栋，点「保存蓝图」。游戏将 `.campus_bp` 写入 `user://campus_blueprints/`。使用 3D 视图保存时，同目录会生成同名 PNG 预览。将蓝图复制到自己 Mod 的 `campus_blueprints/` 目录，在父目录放正常的 `mod.json`，即可通过上述上传窗口分享。订阅后启用该 Mod，进入园区建造栏即可选用。可以在 3D 楼层中点选或框住一个房间后保存。选择官方预设、自存蓝图或已启用 Mod 的蓝图，从「拖放蓝图」按钮拖到场景中。房间吸附到指针所在一侧的走廊和相邻房间边缘，整层落在所选空层，整栋落在当前大区高亮的下一块地。绿色轮廓表示可放置，报价包含相邻自有楼栋新建连廊的费用。红色表示落点或资金条件未满足。松手时重新校验并一次扣款。也可以用「应用蓝图」自动选位。

Select Blueprint snap in the campus toolbar, or open the Blueprint snap tab in another manual mode. Save room, floor and whole-building packages to `user://campus_blueprints/`. In 3D an adjacent PNG captures the view. Put the `.campus_bp` files in `campus_blueprints/` directly under the Mod root beside its `mod.json`, then use the Workshop upload window. Enabled subscriptions appear alongside local blueprints. Click a room or drag a selection around it in 3D to select it for saving. Choose an official, saved or subscribed blueprint and drag the **Drag blueprint** button into the scene. A room snaps to the corridor on the pointer’s side and to nearby room edges. A floor requires the selected floor to be empty. A building snaps to the highlighted next parcel in the region. A green outline shows the destination quote, including any new skybridges to adjoining owned buildings. A red outline indicates a blocked placement or insufficient funds. Releasing the mouse rechecks and charges once. **Apply blueprint** also supports automatic placement.

在「建筑预设库」选择已建成的地块或已承租楼层，填写名称后点「保存蓝图」。`campus-preset/1` 文件使用同一 `campus_blueprints/` 文件夹。`preset` 保存四项标签、地块和楼层轮廓、室内留空、出入口、楼层交通、连廊、遮阳棚和设备。租层装修还记录宿主楼层数、所租楼号和公共入口。整栋包按目标地段与布局报价。租层包分别显示装修费用和月租。房间、陈设与旧式单层布局继续使用 `2.3.3` 蓝图入口。

In the Building Preset Library, select a completed parcel or a leased floor, enter a name, and choose **Save blueprint**. The `campus-preset/1` file uses the same `campus_blueprints/` folder. Its `preset` contains the four tags, parcel and floor outlines, interior voids, entrances, vertical transport, bridges, canopies, and equipment. Lease fit-outs also record the host building’s storey count, the leased floor, and its public entrance. Whole-building quotes use the destination and layout. Lease fit-outs show fit-out costs and monthly rent separately. Rooms, furnishings, and legacy single-floor layouts use the `2.3.3` blueprint controls.

Schema `2.3.3` supports `SINGLE_ROOM`, `SINGLE_FLOOR` and `WHOLE_BUILDING`. `Rooms` and `Interior` hold the room or floor layout. `floors` holds the ordered storeys of a building. `blueprint_uuid`, `author_name`, `bounding_box_m`, `estimated_capex_usd` and `summary_stats` describe the source. The game validates geometry and recalculates the price before changing cash or property. A file must fit within 2,000,000 bytes. The bundled Industry Snapshot example includes a reusable office room.

### 设施目录与兼容 / Facilities and compatibility

蓝图 `Rooms[]` 中的 `Use` 决定经营用途，`FacilityId` 选择具体房间模型。可直接使用游戏导出的包作为模板。旧包省略 `FacilityId` 时沿用原外观。导入时按接收方生涯的世界科技状态、物业产权、可用空间和实际现金重新校验。EDA、动捕和先进材料设施使用本局已登记的技术。可用 `world_snapshot("world_tech", id)` 查询登记记录。

In a blueprint's `Rooms[]`, `Use` selects the simulation category and `FacilityId` selects the room model. Start from a package saved by the game. Older packages can omit `FacilityId` to retain their original appearance. Placement uses the receiving career’s WorldTechState, property tenure, available space, and cash. EDA, motion capture, and advanced materials facilities require the corresponding technology in that career. Use `world_snapshot("world_tech", id)` to read a registered technology.

| `Use` | `FacilityId` |
| --- | --- |
| `Office` | `garage_desk`, `open_studio`, `quiet_code`, `legal_wing` |
| `Collaboration` | `war_room`, `review_board`, `atrium` |
| `Lab` | `scope_lab`, `mocap_stage`, `thermal_chamber`, `eda_suite`, `materials_pilot` |
| `Amenity` | `canteen`, `coffee_bar`, `gym`, `daycare`, `central_green`, `shuttle_stop` |

游戏保存整栋蓝图时，`floors[]` 保留各层的 `Rooms` 与 `Interior`。单独的玻璃连廊由两座实际楼栋连接后计价。相同投入、相同用途与有效面积对应相同经营收益。旋转或替换装饰外观不会改变现金或生产能力。

Whole-building packages keep each level's `Rooms` and `Interior` under `floors[]`. The game prices a glass walkway when it connects two actual buildings. Equal effective floor area, use and investment give the same operating benefits. Rotating decorations or changing an item's visual style preserves cash and productive capacity.
