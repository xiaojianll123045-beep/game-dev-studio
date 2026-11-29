# 游戏开发商 / Game Developer Studio

一个以独立游戏开发为主题的经营模拟/沙盒策略游戏。
An indie game dev business sim / sandbox strategy game.

Built with Godot 4.7 (Mono / C# .NET 9).

---

## 开源说明 / Open Source

本游戏已开源。你可以自由地：
This game is open source. You are free to:

- ✅ **学习 / Learn** — 读代码、学 Godot C#
- ✅ **修改 / Modify** — Fork、改代码、做你自己的版本
- ✅ **分发 / Distribute** — 重新发布，只要遵守 GPL v3
- ✅ **做 Mod / Make Mods** — Mod 不需要开源（详见下方）

### 许可证 / License

游戏核心代码以 **GNU General Public License v3 (GPL v3)** 发布。

**Mod 例外：** 为本游戏制作的 Mod（脚本、数据包、资源包、插件等）**不需要开源**，可以用任何许可证发布。

**沙箱例外：** 沙箱系统（`ModSandbox.cs` 及 `extensions/mod_sandbox_native/`）可被任何人单独拿走使用，**无需开源你的项目**。唯一要求是在用户可见的位置（关于页/致谢）署名并附上本仓库地址。详见 `LICENSE`。

**附加要求：** 分发本游戏或其衍生作品时，必须在用户可见位置显示 "Neuro-sama"。Mod 不受此限。

The game's core source code is licensed under **GPL v3**.

**Mod Exception:** Mods you create do not need to be open source. Use any license.

**Sandbox Exception:** The sandbox system (`ModSandbox.cs` + `extensions/mod_sandbox_native/`) can be taken and used in any project without open-sourcing. Only attribution + repo link required. See `LICENSE`.

**Additional requirement:** If you distribute this game or derivative works, you must display "Neuro-sama" in a visible location (e.g., About page, Credits). Mods are exempt.

---

## Mod 开发 / Mod Development

Mod 系统已就绪，支持：
- **数据 Mod** — 调整平衡数值，添加开发组件、特质和事件
- **语言 Mod** — 添加/修改翻译
- **脚本 Mod** — 用 Godot GDScript 写逻辑扩展
- **Mod API** — `ModAPI` / `ModBridge` 提供丰富的交互接口

详细文档见 `mod_docs/` 目录。
Mod examples 见 `mod_examples/` 目录。

---

## 构建 / Build

```bash
# 确保安装了 .NET 9 SDK 和 Godot 4.7 Mono
# 然后用 Godot 打开 project.godot 即可
```

---

## 发布 Windows 版 / Release for Windows

在 `master` 上提交游戏改动，或先用 `git add` 暂存要提交的文件。双击 `release.bat`。有暂存文件时，脚本会显示清单并询问提交说明。随后从该提交导出 Windows 版、上传到 SteamPipe，再推送同一个提交到 GitHub。拿到 BuildID 后，在 Steamworks 后台选择要上线的构建。

首次运行请输入 Steam 登录账号。脚本会使用 SteamCMD 的登录缓存。如果需要完成登录或 Steam Guard，请先打开同一个 `steamcmd.exe` 登录一次。可用 `-SteamCmdPath` 或 `GDS_STEAMCMD_PATH` 指定 SteamCMD，使用 `-GodotPath` 或 `GDS_GODOT_PATH` 指定 Godot 4.7 Mono 的 `*_console.exe`。构建包、日志和记录 BuildID 与 Git 提交的 `release.txt` 位于 `%LOCALAPPDATA%\GameDeveloperStudio\Release`。

Commit the game changes on `master`, or stage the intended files with `git add`, then run `release.bat`. The script exports the committed source, uploads the Windows build to SteamPipe and pushes the same commit to GitHub. Select the resulting BuildID in Steamworks when ready. Use the SteamCMD installation where your Steam account is already signed in.

```powershell
# 仅构建到本地暂存目录 / Build and stage locally
powershell -ExecutionPolicy Bypass -File .\release.ps1 -BuildOnly

# Steam 已上传时仅推送源码 / Push the source after Steam upload
powershell -ExecutionPolicy Bypass -File .\release.ps1 -GitHubOnly
```

---

## 联系方式 / Contact

- 开发者 / Developer: 小坚来了
- QQ: 1099155831
- 邮箱 / Email: xjllqw@163.com
- QQ群 / Group: 495063635

---

## 致谢 / Credits

- Godot Engine — 开源游戏引擎
- **DeepSeek** — AI 辅助开发 / AI-assisted development
- **Neuro-sama** — ❤️
- 所有 Mod 作者和贡献者
- 每一位玩家 ❤️

*玩得开心！Have fun!*
