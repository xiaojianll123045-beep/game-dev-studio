# 声音工作室 / Sound Studio

将整个 `06_studio_content` 文件夹复制到游戏可执行文件旁的 `mods` 目录，在主菜单启用后进入游戏。从人才池抽到「现场录音师」后可在员工详情看到效率与疲劳变化。在开发中心立项时装备「现场录音套件」，项目的初始音频评分增加 14 分。办公室按钮会显示带有波形的新图标。

Copy the entire `06_studio_content` folder into `mods` beside the game executable, enable it in the main menu and enter the game. Field Recordists can appear in ordinary recruitment. Their profile shows their trait and its effects. Equip the Field Recording Kit when starting a project to add 14 points to its initial audio score. Look for the waveform inside the office button on the navigation bar.

| 文件 / File | 作用 / Use |
| --- | --- |
| `data/traits.json` | 招募池特质。Recruitable trait with efficiency, fatigue and monthly satisfaction effects. |
| `data/components.json` | 开发组件及数值。Selectable development component and its score modifier. |
| `locale/zh.json`、`locale/en.json` | 名称与效果说明。Names and descriptions in both languages. |
| `assets/icons/home.svg` | 替换游戏内办公室图标。Replaces the in-game office icon. |

素材覆盖按已应用的 Mod 顺序生效。沿用 `res://assets/` 后面的目录结构，将同名文件放在 Mod 的 `assets` 下。例如 `assets/sounds/switch6.wav` 替换点击声。支持 PNG、JPEG、WebP、SVG、WAV、Ogg Vorbis 和 MP3。图片与声音可直接使用原文件。

Use the path below `res://assets/` under your mod's `assets` directory. For example, `assets/sounds/switch6.wav` replaces the in-game click sound. Supported image and audio loaders read loose PNG, JPEG, WebP, SVG, WAV, Ogg Vorbis and MP3 files. When several applied mods replace the same path, the last one wins.
