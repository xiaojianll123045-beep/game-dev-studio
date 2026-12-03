# 联机数据同步 · Multiplayer mod sync

[文档首页 / Documentation home](README.md)

## 简体中文

默认经营模式的 `mode` 为 `career`。进入本体办公室后 `phase` 为 `office`，没有结算回合。成员可中途加入，`peers` 随连接变化。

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

The default `career` mode enters the regular office (`phase = office`) with no match rounds. Participants may join in progress. Read `peers` again when the room changes.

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
