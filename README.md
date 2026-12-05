# 游戏开发商 / Game Developer Tycoon

在这款经营模拟游戏里，你从一间车库开始经营自己的游戏公司。双击桌面上的「产品开发」，给你的第一款游戏立项。你来选题材、定平台、找策划，也得算清发售前还要发几个月工资。等第一批评价来了，是给老玩家补上他们想要的内容，还是让原班人马做续作？每一款发售过的作品，都能在「已有项目」里重新打开。

Run a game studio out of a garage in this management sim. Double-click **Product development** on your studio desktop to start your first game. Pick a theme and a platform, find a planner, and work out how many paydays you can afford before launch. When the reviews come in, will you give players the update they want or put the team to work on a sequel? Open **Released projects** to revisit any title in your catalogue.

## 在工作室里做什么 / Inside the studio

| 玩法 | 你可以做什么 |
| --- | --- |
| 游戏开发 | 给创始人分配技能点、选择特质。从类型和题材开始立项，让员工做策划或花钱外包。分配开发资源，试玩、打磨、定价，再决定哪天发售。 |
| 团队与办公室 | 招聘策划、程序、美术和音频人才，按技能指派项目负责人。有人要求加薪，也有人忙到需要放假。添置工位时留点空间，桌子挤得太近会影响满意度。 |
| 发售与市场 | 比较宣发方式，听听玩家在社交平台上说什么。打开已发售游戏就能看评分和销量，也能从原作发起补丁、扩展包、移植、重制版或续作。 |
| 技术与生意 | 让游戏内的 AI 助手挑战技术研究，把自研引擎授权给其他工作室。游戏还没回本时，可以接外包、卖软件或替同行发行作品。教程里的「赚钱方式图」会告诉你各项业务何时回款。 |
| 公司与系列 | 扩建办公室，查看工资、租金和现金流，满足条件后申请上市。如果想把一款作品经营成长期品牌，《长青系列》DLC 还能让你谈改编授权、做跨媒体作品和实体周边。 |
| 唱片与结局 | 本体有 **14 个结局**，可以在「结局图鉴」回看结局动画。唱片店抽到的新曲可以用作主菜单配乐。集齐店内曲目，就能拿到一张通往隐藏旅行结局的车票。《长青系列》另有 3 个结局。 |

**Development and people.** Give your founder a specialty, hire staff, and decide who plans each stage. A designer can shape how much fun the game is before production gets underway. Training takes people away from their desks, raises add to payroll, and even the spacing between desks affects morale.

**Launch and the long haul.** Set a price, choose a marketing campaign, and follow player feedback. Reopen a release to check its sales, patch it, port it, or start a sequel. Between launches you can take contracts, sell software, publish for other studios, or license your engine. Your in-game AI assistants can take on research, and the tutorial’s earnings guide explains when each business pays out.

**What success looks like.** You can take your company public or keep chasing a game your players will remember. The base game has **14 endings**, including a hidden trip unlocked by completing the record shop collection. *Franchise Legacy* adds screen and print adaptations, merchandise, and three endings of its own.

**界面语言 / Interface languages**　简体中文 · 繁體中文（台灣） · English · Русский · Español (España) · Español (Latinoamérica) · Português (Portugal) · Português (Brasil) · 한국어 · Türkçe · 日本語 · Deutsch · Français · Polski · Italiano · Українська。可在设置中选择语言，也可跟随 Steam 或系统语言。 Choose a language in Settings or use automatic detection.

## Mod 与联机 / Mods and multiplayer

支持数据、语言和脚本 Mod。你可以改平衡、添加事件、编写玩法，或在 Steam 创意工坊分享作品。在主菜单的 Mod 管理器启用已安装的 Mod，查看扫描提示。和朋友游玩时，可以通过局域网或 Steam 房间联机。

Create data, language, or script mods and share them on Steam Workshop. Enable installed mods and review scan results in the main menu. Multiplayer supports LAN and Steam lobbies.

| 中文 | English |
| --- | --- |
| [官方 Mod 开发文档](mod_docs/README.md) | [Official Mod Kit](mod_docs/README.md) |
| [玩法 Mod 入门](mod_docs/Gameplay_Mod_Kit.zh.md) | [Gameplay mod quick start](mod_docs/Gameplay_Mod_Kit.en.md) |
| [示例 Mod](mod_examples/) | [Example mods](mod_examples/) |

## 从源码运行 / Run from source

安装 **Godot 4.7 .NET** 和 **.NET 9 SDK**。在项目根目录编译 C#，然后用 Godot .NET 编辑器打开 `project.godot`，按 **F5** 启动游戏。

Install **Godot 4.7 .NET** and the **.NET 9 SDK**. Build the C# project from the repository root, open `project.godot` in the .NET editor, then press **F5** to start the game.

```powershell
dotnet build .\GameTycoon.csproj
```

### Windows 构建与发布 / Windows builds and releases

`release.bat -BuildOnly` 从当前 Git 提交导出 Windows 构建。导出需要对应版本的 Godot 导出模板，可通过 `GDS_GODOT_PATH` 指定 Godot .NET 控制台程序。构建暂存目录为 `%LOCALAPPDATA%\GameDeveloperStudio\Release`。

`release.bat -BuildOnly` exports the current Git commit using the matching Godot export templates. Set `GDS_GODOT_PATH` to the Godot .NET console executable if needed. Builds are staged under `%LOCALAPPDATA%\GameDeveloperStudio\Release`.

维护者获准同时发布两个平台时，在 `master` 上运行 `release.bat`。脚本可提交已暂存的更改，先上传 SteamPipe，取得 BuildID 后再推送 GitHub。使用已登录的 SteamCMD，需要时通过 `GDS_STEAMCMD_PATH` 指定路径。只推送 GitHub 时运行 `release.bat -GitHubOnly`。

For an authorized release to both platforms, run `release.bat` on `master` with a signed-in SteamCMD. The script can commit staged changes and pushes to GitHub after SteamPipe returns a BuildID. Select the build in Steamworks when ready to put it live. Use `release.bat -GitHubOnly` for a source-only push.

## 许可证 / License

游戏核心代码以 GNU GPL v3 发布。符合许可证定义的 Mod 可以自选许可证。单独复用沙箱系统时，须按条款在软件内署名并附仓库地址。分发游戏本体或其衍生版本时，须在软件内可见位置保留 **Neuro-sama** 署名。完整条款见 [LICENSE](LICENSE)。

The core code is licensed under GNU GPL v3. Qualifying mods may use a license of their author’s choice. Reuse of the sandbox system requires the specified in-app credit and repository link. Distributed copies of the game and derivative works must visibly credit **Neuro-sama** in the software. See [LICENSE](LICENSE) for the full terms and exceptions.

## 联系与致谢 / Contact and credits

| | |
| --- | --- |
| 开发 / Developer | 王大爷工作室 / Uncle Wang Studio |
| 联系人 / Contact | 小坚来了 · QQ 1099155831 |
| 邮箱 / Email | [qw123045@qq.com](mailto:qw123045@qq.com) |
| 玩家 QQ 群 / QQ group | 1126305461 |

感谢 Godot Engine、提供 AI 开发辅助的 DeepSeek、Neuro-sama，以及每位玩家、Mod 作者和贡献者。音乐署名见 [MUSIC-NOTICES.txt](MUSIC-NOTICES.txt)。

Thanks to Godot Engine, DeepSeek for AI-assisted development, Neuro-sama, and everyone who plays, makes mods, or contributes. See [MUSIC-NOTICES.txt](MUSIC-NOTICES.txt) for music credits.
