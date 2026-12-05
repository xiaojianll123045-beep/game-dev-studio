# 游戏外部控制台 · Game console

按 **F10** 打开游戏控制台，输入 `bridge on`。关闭 F10 后，外部工具仍可连接。输入 `bridge off` 即时关闭接口。也可以给游戏加启动参数 `-- --game-console`，在启动时开启。接口默认关闭，开关只对本次运行有效。开启期间，同一 Windows 用户权限下的工具可以运行游戏命令，包括修改经营数据和覆盖手动存档。

Open **F10**, enter `bridge on`, then close F10 if desired. Use `bridge off` to disconnect tools. To enable the bridge at launch, pass `-- --game-console`. Access is opt-in for each game process. While enabled, tools running as the same Windows account can change game state and overwrite manual saves.

## PowerShell

在游戏目录执行以下命令。Run these commands in the game's installation folder.

```powershell
.\mod_docs\game-console.ps1 commands
.\mod_docs\game-console.ps1 errors error 10
.\mod_docs\game-console.ps1 errors warning 20
.\mod_docs\game-console.ps1 status
.\mod_docs\game-console.ps1 staff
.\mod_docs\game-console.ps1 modkit schema employee
.\mod_docs\game-console.ps1 modkit get employee 0 Satisfaction
.\mod_docs\game-console.ps1 -List
```

`commands` 提供命令名、用法、描述、是否需要经营中存档，以及来源。`errors` 记录控制台初始化以来最近 512 条引擎错误、标准错误输出和警告，每次最多查询 100 条。`status`、`projects`、`staff`、`techs` 和 `slots` 提供结构化数据。`pause`、`resume` 和 `set_speed` 控制经营时间。`set_speed 0.25` 将时间调为四分之一倍速，单独输入 `set_speed` 可查询当前倍率。`test` 在 F10 中显示每项检查，报告保存在当前存档的 `C:\StudioOS\Logs`。`modkit` 列出可查询的游戏模型，`modkit schema` 给出字段名、写权限与范围。例如 `modkit set employee 0 Satisfaction 77` 会修改当前列表里第一名员工的满意度。读档和名单变化后应重新查询行号。`save 5` 和 `load 5` 返回实际存读档结果。自定义命令随 Mod 加载，从 `commands` 查询。

`commands` returns names, usage, descriptions, source and studio requirements. `errors` covers up to 512 recent engine errors, stderr messages and warnings since console initialization. Each query returns up to 100 entries. `status`, `projects`, `staff`, `techs` and `slots` return structured data. `pause`, `resume` and `set_speed` control the studio clock. Use `set_speed 0.25` for quarter speed and `set_speed` to read the current rate. `test` prints each check to F10 and saves its report under `C:\StudioOS\Logs` in the current career. Run `modkit` to discover models and `modkit schema MODEL` for field names, write access and bounds. For example, `modkit set employee 0 Satisfaction 77` changes the first employee's satisfaction. Recheck row indices after roster changes or loads. `save 5` and `load 5` report the actual operation result. Loaded Mods can add commands to the catalog.

## AI / IPC v1

AI 工具可以直接运行上面的脚本读取 JSON，也可以实现以下协议。`-List` 返回已启用的进程号，多开时传 `-GamePid 12345`。退出码 `0` 表示成功，`1` 表示游戏拒绝或命令失败，`2` 表示连接或协议错误。修改类命令超时后，先查询实际状态再决定是否重试。切换连接权限须在 F10 中操作。

Tools can run the script and parse stdout as JSON, or implement the protocol directly. List active instances with `-List` and select one with `-GamePid 12345`. Exit code `0` indicates success, `1` a command failure and `2` a connection or protocol error. Check game state before retrying a change after a timeout. Manage connection access in F10.

| 协议 / Protocol | 格式 / Format |
| --- | --- |
| 地址 / Endpoint | Windows named pipe `\\.\pipe\GameTycoon.Console.<PID>` |
| 帧 / Framing | One UTF-8 JSON line ending in LF per direction. Open a fresh connection per request and close it after reading the response. |
| 请求 / Request | `{"v":1,"id":"req-42","args":["errors","error","10"]}` |
| 参数 / Arguments | 1–64 strings including the command name. Request ID length 1–96. Up to 8192 bytes including LF. |
| 响应示例 / Response example | `{"v":1,"id":"req-42","ok":true,"code":"ok","output":[],"data":[]}` |
| 数据 / Data | `output` contains localized display lines. `data` contains structured results when supported and `null` otherwise. Log timestamps use UTC. |
| 生命周期 / Lifetime | One active client at a time. The server allows 15 seconds per connection. Requests execute on the game thread. A lost response does not imply a rollback. |
| 常见失败 / Failures | `bad_request`, `unknown_command`, `no_studio`, `invalid_args`, `local_only`, `not_found`, `write_rejected`, `save_failed`, `load_failed`, `command_error`. |
