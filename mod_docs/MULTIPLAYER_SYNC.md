# 联机数据同步 · Multiplayer mod sync

[文档首页 / Documentation home](README.md)

## 公司身份 / Company identity

用 `get_company_context()` 读取房主发布的公司快照。席位未就绪返回空字典。`schema = 1` 包含 `campaign`、`revision`、`month`、`self`（本公司 ID）和 `companies`（每项含 `id`、`name`、`parent_id`）。无母公司时 `parent_id` 为空字符串。此接口不返回余额。按生涯和公司 ID 保存关联，重连后重新查询。

Read `get_company_context()` after seat assignment. An empty dictionary means the seat is unavailable. Schema 1 includes `campaign`, `revision`, `month`, `self` (local company ID) and `companies` with `id`, `name` and `parent_id` (empty for an independent company). Balances are omitted. Key records by campaign and company ID. Refresh after reconnecting.

房主使用请求回调中的连接 ID 查询实际发送公司。客机仅能查询自身。空字符串表示无法确认身份。

On the host, resolve the sender from the callback. Guests may only resolve themselves. Reject empty IDs.

```gdscript
func OnMultiplayerRequest(peer_id: String, channel: String, json: String) -> void:
    if not sync.is_host() or channel != "votes":
        return
    var actor: String = sync.company_for_peer(peer_id)
    if actor.is_empty():
        return
    print(actor, " / ", sync.get_company_context().get("month"))
```


## 简体中文

默认经营模式以 `mode = career` 和 `phase = office` 标识。局域网和 Steam 房间均由房主推进月结并保存，在保存成功后发布共享世界科技、区域经济和 AI 公司数据。房主为客机分配公司后，玩家可以通过共享世界面板提交技术许可、联合移植和竞标。游戏按房主的月结队列处理这些操作。成员可中途加入，请在房间状态更新后重新读取 `peers`。

经营模式下，房主从游戏内退房、返回主菜单或退出游戏时，会先保存本局并把恢复档发给在线客机。每台客机确认写盘后，房间才关闭并触发 `OnMultiplayerClosed()`。如果保存或交接失败，房主留在当前房间，可以重试。收到恢复档的客机可以从联机「继续」重新开房。频道状态仍只在当前房间内有效。

在脚本 Mod 根目录（和 `mod.json` 同级）放置 `multiplayer.gd`。清单继续使用 `"type": "script"`。玩家先在主菜单安装并启用 Mod，按游戏的脚本风险确认流程授权。若重启后还未在本次启动确认，可在 Mod 列表重新启用并确认，然后重新进房。加载器检查最低游戏版本、依赖和冲突。房间入口和单人 `scripts/` 入口各有自己的生命周期。

同步键由本地安装的 Mod ID、`mod.json` 的 `version`、频道名和频道协议号组成。要读写同一个频道，联机双方须启用匹配的 Mod。工坊 ID 取游戏识别的 `.workshop-<条目ID>`。普通联机仍可接纳没有对应 Mod 的玩家。频道只发送给标记为匹配的连接。请将数据视为房间成员可读，避免放入密钥、令牌或私人存档。房间不会下发脚本、资源和安装指令。

| 入口函数 | 触发时机 |
| --- | --- |
| `OnMultiplayerLoad(api)` | 创建或加入房间时调用。在这里用 `api.register_channel(name, schema)` 注册频道。 |
| `OnMultiplayerConnected()` | 首次收到房间状态，房主可在此发布初始数据。 |
| `OnMultiplayerRoomChanged()` | 房间状态更新后，读取当前回合、阶段和在线成员。 |
| `OnMultiplayerState(channel, json)` | 已安装的匹配 Mod 收到新状态。房主写入也会触发。后加入玩家会收到现值。 |
| `OnMultiplayerRequest(peer_id, channel, json)` | 房主收到客机请求。`peer_id` 是传输层识别的发送者 ID，始终为字符串。校验阶段、权限和字段后再发布状态。 |
| `OnMultiplayerClosed()` | 本机离开房间或连接中断时调用。宿主随后释放节点并清空数据。 |

表中只有 `OnMultiplayerLoad(api)` 是必需的。首次连接回调可能早于该频道的初始数据到达，客机应以 `OnMultiplayerState` 为准。重赛仍在原房间，Mod 可根据 `phase` 和 `round` 自行重置状态。

| API | 说明 |
| --- | --- |
| `register_channel(name, schema) -> bool` | 在加载回调中注册，协议号为 1–65535。频道名限 32 个 ASCII 字母、数字、`.`、`_`、`-`。Mod ID 和版本遵循同一字符规则，分别限 80 和 32 个字符。 |
| `is_host() -> bool`, `local_peer_id() -> String`, `host_peer_id() -> String` | 查询角色和连接 ID。请把 ID 当字符串存储。 |
| `get_room_info() -> Dictionary` | 返回 `round`、`rounds`、`phase`（`lobby` / `office` / `planning` / `results` / `finished`）、`mode`（`career` / `rivalry` / `cooperative` / `contracts`）和 `peers`（在线 ID 列表）。未连接时为空字典。 |
| `get_state(channel) -> String` | 读取当前 JSON。频道没有数据时返回空字符串。 |
| `set_state(channel, json) -> bool` | 房主发布一份完整状态。相同内容视为成功，免重复发送。 |
| `send_request(channel, json) -> bool` | 客机把请求提交给房主。`true` 表示本机传输接受发送，处理结果以房主随后发布的状态为准。 |

每个房间最多 12 个频道，每个 Mod 最多 4 个。消息必须是 UTF-8 JSON 对象，最大 1,024 字节，最大嵌套深度 12。每个频道两次有效写入（客机为提交）至少间隔 125 毫秒，且房主每秒最多处理每名客机的 8 个请求。只在数据变化时同步。频道状态按房间存活，退出后清空。需要持久化时由 Mod 明确决定存哪些数据。

## English

The default career mode reports `mode = career` and `phase = office`. In both LAN and Steam rooms, the host closes each month, saves the career, and publishes the shared technology, regional economy, and AI company data after a successful save. Once the host assigns a company to a guest, players can use the Shared World panel to submit technology licenses, joint ports, and bids. These actions go through the host’s month-end queue. Participants may join in progress. Read `peers` again when the room changes.

When the host leaves a career room, returns to the main menu, or quits through the game, the game saves a checkpoint and sends it to the connected guests. The room closes and calls `OnMultiplayerClosed()` after each guest confirms that it saved the checkpoint. If the save or transfer fails, the host stays in the room and can retry. A guest can host the saved career from the multiplayer Continue option. Mod channel state lasts for the current room only.

Place `multiplayer.gd` beside `mod.json` in a script mod (`"type": "script"`). Players install and enable the mod in the main menu and accept the game’s script risk confirmation. If it was enabled during a previous launch, re-enable and confirm it for this launch before entering a room. The loader checks the minimum game version, dependencies, and conflicts. The room entry has its own lifecycle alongside the single-player `scripts/` entry.

Channels match by installed mod ID, manifest `version`, channel name, and schema number. A Workshop entry uses the game-assigned `.workshop-<item ID>`. Players without the matching mod can still join the base match. The host sends channel data to connections that advertise a match. Treat it as readable by room participants and omit secrets and private save data. Rooms exchange data only and never deliver mod scripts or assets.

| Callback | When it runs |
| --- | --- |
| `OnMultiplayerLoad(api)` | A room is being created or joined. Register channels here. |
| `OnMultiplayerConnected()` | The initial room state is ready. The host can publish initial channel state. |
| `OnMultiplayerRoomChanged()` | The room snapshot has changed. Read the phase, round and peers. |
| `OnMultiplayerState(channel, json)` | New state arrives for a matching local mod. Host writes also trigger it. Late joiners receive the latest state. |
| `OnMultiplayerRequest(peer_id, channel, json)` | The host receives a guest request. `peer_id` is the sender’s transport identity as a string. Validate the phase, permissions and fields before publishing. |
| `OnMultiplayerClosed()` | The local participant leaves or loses the connection. The game then releases the node and clears the channels. |

Only `OnMultiplayerLoad(api)` is required. Guests can receive the connected callback before initial channel data, so use `OnMultiplayerState` to react to that data. A rematch uses the same room. Reset mod state using `phase` and `round` as needed.

| API | Behavior |
| --- | --- |
| `register_channel(name, schema) -> bool` | Register during the load callback, with schema 1–65535. Names use up to 32 ASCII letters, digits, `.`, `_` or `-`. Mod IDs and versions use the same characters, with limits of 80 and 32. |
| `is_host() -> bool`, `local_peer_id() -> String`, `host_peer_id() -> String` | Read the role and connection IDs. Store peer IDs as strings. |
| `get_room_info() -> Dictionary` | Returns `round`, `rounds`, `phase` (`lobby` / `office` / `planning` / `results` / `finished`), `mode` (`career` / `rivalry` / `cooperative` / `contracts`) and `peers` (connected IDs). Empty before the initial room state. |
| `get_state(channel) -> String` | Read the current JSON string. Returns `""` until a value exists. |
| `set_state(channel, json) -> bool` | Publish a full state as host. Writing the same value succeeds without resending it. |
| `send_request(channel, json) -> bool` | Send a request as guest. `true` means the local transport accepted the send. The next published state is the result. |

The room supports 12 channels total and 4 per mod. Messages must be JSON objects limited to 1,024 UTF-8 bytes and 12 levels of nesting. Each channel has a 125 ms interval between writes or requests. The host accepts up to 8 requests per peer per second. Only sync changes. Channels last for the room session, and the mod can decide what to persist independently.

## 生涯快照 / Career snapshots

`world_snapshot` 读取调用方当前挂载的生涯。房间里使用 `OnMultiplayerLoad(api)` 提供的接口处理频道和房主发布的状态。房主世界同步由本体的联机生涯协议提供。参见[世界状态快照 API](World_Snapshots.zh.md)。

`world_snapshot` reads the career loaded by the caller. In a room, use the API from `OnMultiplayerLoad(api)` for channels and host-published state. Shared world state comes from the game's multiplayer career protocol. See [World snapshot API](World_Snapshots.en.md).

## 示例 / Example

`multiplayer.gd`

```gdscript
extends Node

var sync: Node
var votes := {}

func OnMultiplayerLoad(api: Node) -> void:
    sync = api
    sync.register_channel("votes", 1)

func OnMultiplayerConnected() -> void:
    if sync.is_host():
        sync.set_state("votes", JSON.stringify({"votes": {}}))

func vote(value: String) -> bool:
    if sync.is_host():
        return _apply_vote(sync.local_peer_id(), value)
    return sync.send_request("votes", JSON.stringify({"vote": value}))

func OnMultiplayerRequest(peer_id: String, channel: String, json: String) -> void:
    if channel != "votes":
        return
    var request = JSON.parse_string(json)
    if request is Dictionary and request.get("vote") is String:
        _apply_vote(peer_id, request["vote"])

func _apply_vote(peer_id: String, value: String) -> bool:
    var room: Dictionary = sync.get_room_info()
    if room.get("phase") != "lobby" or peer_id not in room.get("peers", []):
        return false
    if value not in ["action", "strategy"]:
        return false
    var next := votes.duplicate()
    next[peer_id] = value
    return sync.set_state("votes", JSON.stringify({"votes": next}))

func OnMultiplayerState(channel: String, json: String) -> void:
    if channel != "votes":
        return
    var state = JSON.parse_string(json)
    if state is Dictionary and state.get("votes") is Dictionary:
        votes = state["votes"]
```
