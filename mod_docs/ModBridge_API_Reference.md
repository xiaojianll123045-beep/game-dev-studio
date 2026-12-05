# ModBridge API Reference — GDScript Mod Development

[Official gameplay mod kit](Gameplay_Mod_Kit.en.md) · [Documentation home](README.md)

Script mods receive the active game manager and its bridge in `OnLoad(game, bridge)`. Use the bridge argument to register hooks or access live game data. See the [DLC authoring interfaces](DLC_API.md#english) for version checks, shared studio surfaces and market hooks.

```gdscript
extends Node

func OnLoad(_game, bridge):
    bridge.log("Mod loaded")
```

Multiplayer rooms use a dedicated `multiplayer.gd` entry and API. See [multiplayer data sync](MULTIPLAYER_SYNC.md#english).

---

## Common bridge methods

In the tables below, `b` is the `bridge` passed to `OnLoad`.

### 🌐 Language
| GDScript | Description |
|----------|-------------|
| `b.get_lang()` | Returns current language code (e.g. `"en"`, `"zh"`, `"ru"`) |
| `b.mod_text(key)` | Look up a localized key using the game’s language fallback. |

### 💰 Money
| GDScript | Description |
|----------|-------------|
| `b.get_money()` | Returns current money |
| `b.set_money(v)` | Set money to exact amount |
| `b.add_money(v)` | Add money |
| `b.spend_money(v, cat)` | Spend money. Pass `""` for an uncategorized expense. |

### ⚡ Inspiration
| GDScript | Description |
|----------|-------------|
| `b.get_inspiration()` | Current inspiration |
| `b.get_max_inspiration()` | Max inspiration |
| `b.add_inspiration(v)` | Add inspiration |
| `b.spend_inspiration(v)` | Spend inspiration |

### 🔬 Technology
| GDScript | Description |
|----------|-------------|
| `b.all_tech_ids()` | Returns Array of all tech IDs |
| `b.is_tech_researched(id)` | Check if tech is unlocked |
| `b.unlock_tech(id)` | Unlock a specific tech |

### 📊 Projects
| GDScript | Description |
|----------|-------------|
| `b.project_count()` | Number of entries in `GameDevManager.Projects`, including any released projects still in the list |
| `b.clear_bugs()` | Set BugCount to 0 on all projects |
| `b.max_scores()` | Set all 6 scores to 100 + clear bugs |

### 👥 Employees
| GDScript | Description |
|----------|-------------|
| `b.employee_count()` | Number of employees |
| `b.zero_fatigue()` | Set all employees' Fatigue to 0 |
| `b.max_skills()` | Set all six staff skills to level 10 |

### 🎮 Fans & Trust
| GDScript | Description |
|----------|-------------|
| `b.add_fans(v)` | Add casual fans |
| `b.add_diehard_fans(v)` | Add diehard fans |
| `b.get_trust()` | Player trust (0-100) |
| `b.set_trust(v)` | Set player trust |

### ⏱ Time & Speed
| GDScript | Description |
|----------|-------------|
| `b.get_month()` | Current game month |
| `b.get_year()` | Current game year |
| `b.set_speed(speed)` | Set game speed (0.1, 0.25, 0.5, 1–8) |
| `b.is_paused()` | Is game paused |
| `b.set_paused(v)` | Pause/unpause |

### UI notifications

Use the `game` argument to `OnLoad` or obtain it from `b.get_game_manager()`. GDScript can call `game.ShowToast(title, message, color, duration)` and `game.ShowPopup(title, message, color)` with all arguments. The C# `ModBridge.toast` and `popup` methods take a nullable `Color` and are absent from the current GDScript binding.

### 🛠 Access Raw Managers
| GDScript | Description |
|----------|-------------|
| `b.get_game_manager()` | GameManager node |
| `b.get_resource_manager()` | ResourceManager node |
| `b.get_dev_manager()` | GameDevManager node |
| `b.get_employee_manager()` | EmployeeManager node |
| `b.get_tech_manager()` | TechManager node |

### 🎮 Custom Minigame
| GDScript | Description |
|----------|-------------|
| `b.register_minigame("name", Callable)` | Register a minigame that appears in the minigame menu |
| `b.unregister_minigame("name")` | Unregister a minigame |
Register in `OnLoad`. The `Callable` is called when the user launches it. Example:
```gdscript
extends Node

func OnLoad(_game, bridge):
	bridge.register_minigame("My Minigame", self._my_minigame)
func _my_minigame():
	print("Minigame launched!")
	# Create your game UI here
```

### 🏆 Achievements
| GDScript | Description |
|----------|-------------|
| `b.unlock_achievement(achievement_id)` | Unlock an achievement by ID (must be registered in AchievementManager) |

### ⚙ Custom Settings
| GDScript | Description |
|----------|-------------|
| `b.register_setting("id", "label", Callable)` | Add an option below audio settings. The label accepts text or a translation key. Register in each `OnLoad` so the renderer belongs to the current menu or game session. |
| `b.unregister_setting("id")` | Remove custom setting |
`Callable` receives two params: `(VBoxContainer root, float rowH)`. Example:
```gdscript
extends Node

func OnLoad(_game, bridge):
	bridge.register_setting("my_setting", "My Setting", self._render)
func _render(root, rowH):
	var hb = HBoxContainer.new()
	hb.add_theme_constant_override("separation", 8)
	hb.custom_minimum_size = Vector2(0, rowH)
	var label = Label.new()
	label.text = "Toggle"
	label.add_theme_font_size_override("font_size", 11)
	label.custom_minimum_size = Vector2(130, rowH)
	hb.add_child(label)
	var cb = CheckBox.new()
	cb.text = "Enable"
	cb.toggled.connect(func(on): print("Toggle:", on))
	hb.add_child(cb)
	var spacer = Control.new()
	spacer.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	hb.add_child(spacer)
	root.add_child(hb)
```

### ⌨ Custom Key Binding
| GDScript | Description |
|----------|-------------|
| `b.register_key(KEY_F1, Callable)` | Register a key callback (key = Godot Key enum value) |
| `b.unregister_key(KEY_F1)` | Unregister a key callback |
The callback takes no arguments. It runs before normal game input, subject to earlier checks such as text-entry focus. Registering the same key replaces the previous handler.

### 📻 Audio Loading (bypass import system)
| GDScript | Description |
|----------|-------------|
| `b.load_mp3("res://path.mp3")` | Create AudioStream directly from MP3 file (no import needed) |

### 📛 Node Namespacing (avoid name conflicts)
| GDScript | Description |
|----------|-------------|
| `b.node_name("mod_id", "suffix")` | Returns `Mod_modId_suffix` for the given ID and suffix |

### 📋 Logging & Settings
| GDScript | Description |
|----------|-------------|
| `b.log(msg)` | Write to Godot standard output |
| `b.log_err(msg)` | Print error to console |
| `b.get_setting(mod_id, key, fallback)` | Read a string setting with a string fallback |
| `b.set_setting(mod_id, key, value)` | Write a string setting |

### 🔗 Mod Communication
| GDScript | Description |
|----------|-------------|
| `b.register_endpoint(mod_id, endpoint, Callable)` | Register a communication endpoint for other mods to call |
| `b.send_message(target_mod_id, endpoint, args)` | Send a message to a specific mod, returns result |
| `b.broadcast_message(endpoint, args)` | Broadcast to all mods with that endpoint, returns dict |
| `b.has_endpoint(mod_id, endpoint)` | Check if a mod has registered an endpoint |
| `b.get_mods_with_endpoint(endpoint)` | List all mod IDs that registered an endpoint |

Mod A registers the endpoint.

```gdscript
extends Node

func OnLoad(_game, bridge):
    bridge.register_endpoint("mod_a", "get_data", _get_data)

func _get_data(_args):
    return {"value": 42}
```

Mod B declares a dependency on `mod_a`, then calls the endpoint from its own script.

```gdscript
extends Node

func OnLoad(_game, bridge):
    var result = bridge.send_message("mod_a", "get_data", [])
    bridge.log("Got: " + str(result))
```

---

## Full Working Example

```gdscript
# mods/my_cheat/scripts/main.gd
extends Node

var b = null

func OnLoad(gm, bridge):
	b = bridge
	b.log("My mod loaded!")
	b.add_money(500000)
	b.unlock_tech("3d_v1")
	gm.ShowToast("🚀", "My mod is active!", Color.WHITE, 6.0)

func _process(delta):
	if Input.is_key_pressed(KEY_F1) and not _f1:
		_f1 = true
		b.max_scores()
		b.zero_fatigue()
		b.get_game_manager().ShowToast("✨", "Cheat activated!", Color.WHITE, 6.0)
	elif not Input.is_key_pressed(KEY_F1):
		_f1 = false

var _f1 = false
```

## Data Mods (no scripts)

Balance tweaks go in `data/balance.json`. In a source checkout, see `mod_examples/03_balance_tweaker/`.

## Notes

- `Input.is_key_just_pressed()` does NOT exist in Godot 4. Use `_process` + `is_key_pressed` + debounce flag.
- C# static classes (`ModAPI`, `TechTreeData`) are NOT accessible from GDScript. Use the bridge and game manager passed to `OnLoad`.
- Install the folder containing `mod.json` under `mods/` beside the executable.
- **Debug logging**: Press F9 in-game for loader messages. `DlcManager.Log` also writes them to `user://mod_log.txt`. Script calls to `b.log` and `b.log_err` also appear in `C:\StudioOS\Logs\mod.log` inside the game. Errors also appear in `diagnostics.log`.
- **Console**: Press **F10** to open the console globally. **F12** remains available, as does the backtick outside text input. The main menu accepts only global commands, including `version`, `where` and `find <text>`. Enter `help` for commands. Use gameplay commands in the base game.

  | Command | Description |
  |---------|-------------|
  | `help [cmd]` | Show help |
  | `version` | Show the game version. |
  | `where` | Show the current scene file path. |
  | `find <text>` | Search command names and help descriptions, ignoring case. |
  | `mod_log` | Show the last 3000 characters of the loader log |
  | `save_log` | Show the log file location |
  | `status` | View game state |
  | `list_mods` | List discovered mods and their status |
  | `projects` | View all projects |
  | `money [amount]` | Get/set money |
  | `inspiration [val]` | Get/set inspiration |
  | `unlock_tech <ID>` / `unlock_tech all` | Unlock tech |
  | `add_fans <count>` | Add fans |
  | `god` | Set money, inspiration and trust, and clear fatigue once |
  | `set_speed [0.1 / 0.25 / 0.5 / 1–8]` | Set game speed (0.1, 0.25, 0.5, 1–8) |
  | `save [slot]` | Save game |
  | `load <slot>` | Load save |
  | `reset_mods` | Clear mod status, errors and the log |
  | `clear` / `cls` | Clear console |
