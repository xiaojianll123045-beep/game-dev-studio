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

For versioned reads of world technology, openings, climate, the economy, insurance, and catalogs, see [World snapshot API](World_Snapshots.en.md).

## Industry campaign

These APIs have been available since **beta1**. If your mod only requires these APIs, you can keep `min_game_version` at `1.0.0beta1`. In beta2, `b.dlc_host_version()` returns `1.0.0beta2`. The Windows file version is `1.0.0.2`.

Read these values after the career has initialized or the save has loaded. An `OnLoad` script can defer its first read with `call_deferred`. Each call returns detached data. Re-query after a month close or save change to refresh it. A new career can return an empty roster until population registration runs. Legacy careers return an empty array for the roster and empty dictionaries for the other methods.

| GDScript | Return value |
| --- | --- |
| `b.industry_campus_summary()` | Detached campus snapshot for the industry career. `book_nav` is current carrying value, `floor_count` includes the founding garage, and `preferred_build_freedom_tier` identifies the building mode. `divisions`, keyed by `Studio` or division name, contains `seats`, `crowding_ratio`, `lab_infra`, `collaboration_ratio`, `amenity_score`, `monthly_upkeep` (facilities only, before rent) and `connectivity_factor`. Legacy careers return `{}`. |
| `b.industry_economy_indicators(region)` | JSON string for the latest sealed regional indicators. Before publication or for an unknown region, returns `"{}"`. The `terminalExpenditure` fields expose current-price spending and coverage. See [World Snapshots](World_Snapshots.en.md#chapter-data-sources) for the schema. |
| `b.industry_competitors()` | `Array[Dictionary]` of active, registered rivals in `company_id` order. Each row has `company_id` (positive integer scoped to the save), `name` (display text), `tier` (`1` full or `2` specialist), `archetype` (string), and `strategy_month_phase` (`0`, `1`, or `2`). An empty `archetype` means the company has no established board identity yet. Competition has no fixed population cap. After the first signed office lease, `office_leases` lists the location (`region`), catalog `tier`, number of sites (`units`), `signed_month`, design `capacity`, `area_m2`, and contracted `monthly_rent` for each booking. `office_capacity` and `office_monthly_rent` total the bookings. These optional fields are absent for an unobserved portfolio. A staff reduction leaves the signed rent payable. |
| `b.industry_runtime_fee_preview(engine_slot)` | `Dictionary` with `engine_slot`, `can_apply`, `customer_count`, `active_installs` and `amount` in game currency. Slots are zero-based indices into the player's engine list. An invalid slot returns `{}`. An ineligible engine returns `can_apply == false` and zero totals. |
| `b.industry_runtime_fee_receipt()` | `{}` until the company charges the fee. The saved receipt contains `event_id` (`EVT_ENGINE_RUNTIME_FEE`), `month` (the charge's campaign month), `engine_slot`, `active_installs`, `amount`, `affected_company_ids` (sorted `PackedInt32Array`) and `published` (true after Step 7 collects the event). Affected IDs can outlive their roster entries. |
| `b.industry_exploration_quotas()` | `Dictionary` with `board_kpi_locked`, `cap` (`0.15` or `0.30`), `divisions` (owned corporate division keys such as `Engine` or `Hardware`, each with `configured` and `effective` fractions), and `studio` (effective `Production`, `Plant` and `Research` fractions). Studio departments can share one company-wide policy under the current charter. |

`industry_campus_summary().regions` is keyed by the region IDs containing a hub or floor (`NA`, `EU`, `EA`, `EM`). Each entry exposes `company_id` (`0` for the player), `region_id`, `floor_count`, `ownership_type`, `total_seat_capacity` and `division_seat_allocations`. The last field is keyed by department and has the same fields as company-wide `divisions`. Physical desks in the founding garage count toward North America. Tenure is `FOUNDING_GARAGE`, `OWNED_CAMPUS`, `LEASED`, `MIXED_TENURE` or `UNDEVELOPED`. Sale-and-leaseback floors count as leased.

Regional accounts also expose `amenity_score`, `landmark_rep_bonus`, `has_heritage_garage_museum`, `monthly_rent_opex_usd`, `monthly_facilities_opex_usd`, `monthly_amenity_opex_usd`, `real_estate_book_nav_usd` and `monthly_campus_depreciation_usd`. Facilities OpEx includes amenity OpEx. Regional real estate NAV covers owned land at current market value and remaining shell value. The company-wide `book_nav` retains the carrying value of all campus capital assets. Monetary fields use the game ledger's currency unit.

The seven archetype keys are `PERF_HARDWARE_JUNKIE`, `BLUE_OCEAN_TOYMASTER`, `ECOSYSTEM_HEGEMON`, `FAST_FOLLOWER_CLONER`, `IDM_SILICON_TITAN`, `PURE_FOUNDRY_GIANT`, and `PURE_IP_NPE`. The roster exposes identity fields only. Use `company_id` rather than display text when storing a reference in a mod's save data.

An eligible rival gets its staggered quarterly strategy review when the **zero-based campaign month** satisfies `month % 3 == strategy_month_phase`. Other monthly adjustments can run outside that slot. Step 6 plans from the results of Steps 1–5. Its orders, projects, price changes, bids and diplomatic actions go to the next tick for execution. Warnings and chronicle events are collected in Step 7. Order eligibility is evaluated separately from the roster phase.

The Runtime Fee preview uses the same eligibility and calculation as the Engine Business confirmation. It requires an Engine division, an eligible engine and active external commercial licensees. The base game estimates active installs by summing recorded sales of releases using that engine with an age of 0 through 23 campaign months. Each estimated install adds one unit of game currency. The Engine Business confirmation applies the one-time charge. These two bridge calls only read the quote or its receipt.

Exploration uses the `0.0`, `0.15` and `0.30` choices. The effective fraction is applied after reserving KTLO staff and also splits the available research budget. During a mandatory short-term KPI floor at a listed company, the cap is `0.15`. A company without that active restriction has a `0.30` cap. Use `effective` for current calculations and `configured` to display the saved division choice. Change the policy through the corresponding in-game controls.

Copy the example folder into `mods/`, enable it in the main menu, and open the Mod log with F9. [Industry Snapshot example](examples/08_industry_snapshot/)

The scenario index lists the data-mod configuration fields, including [opening technology validation](Industry_Scenario.en.md#opening-technologies). [Industry scenario index](Industry_Scenario.en.md)

---

### Writes inside industry Step 6

`rival.game_duration` returns its numeric override synchronously during industry Step 6. Its `before` and `after` hooks still use the normal ordering and clamp the result to 2–24 months. The chosen duration goes into the rival's next-month title plan.

| Calls made during Step 6 | Result |
|---|---|
| `set_money`, `add_money`, `add_inspiration`, `set_trust`, `add_fans`, `add_diehard_fans` | Valid scalar writes queue in call order and apply when the next month opens, before payroll and the other monthly phases. Reads in the callback still see the settled values. Pending writes are saved with the career. |
| Spending, sales advances, DLC transactions, reflected models or balance tables, `gameplay_slot_set`, and other immediate simulation writes | The write is rejected in Step 6. Boolean methods return `false`, numeric transaction or registration methods return `0`, and unsupported void mutators have no effect. Make these calls from a gameplay point outside Step 6. |
| `gameplay_hook`, `gameplay_unhook` and C# gameplay modifier registration | Registrations and removals are rejected during Step 6. Register hooks in `OnLoad`. Existing hooks still run and can return a value. |
| `get_*_manager()` | Returns `null` during Step 6. Use the bridge's scalar and copied-data readers. |

C# `ModAPI` follows the same rule. `SetMoney`, `AddMoney`, `AddInspiration`, `SetInspiration`, `SetPlayerTrust`, `AddCasualFans` and `AddDiehardFans` share the ordered queue with GDScript. Outside Step 6 the calls keep their regular behavior.

For repeatable career replays, derive the returned duration and any queued values from the supplied arguments, settled reads, and deterministic mod state. The game preserves hook order but does not normalize a mod’s clock, external input, or random source.

`OnLoad(game, api)` still supplies the legacy game node. Previously obtained node and C# object references, scene-tree traversal and deferred script calls can bypass these guards. Treat these references as read-only in decision hooks and keep simulation writes on the bridge.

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

### World technology
| GDScript | Description |
|----------|-------------|
| `b.world_tech_ids()` | `PackedStringArray` of built-in world technology IDs and active studio technology IDs, including IDs still unavailable. The list is deduplicated and sorted ordinally. |
| `b.world_tech_prerequisites(id)` | `PackedStringArray` of direct prerequisites. An unknown ID or a technology with no prerequisites gives an empty array. |
| `b.is_world_tech_available(id)` | `bool`. True when the technology is in the active catalog and has a recorded world origin. |
| `b.world_tech_origin(id)` | `Dictionary` with the earliest recorded world origin. An unavailable or unknown ID gives an empty dictionary. |
| `b.is_tech_researched(id)` | `bool`. True when the technology is available and the player’s company holds it. |
| `b.all_tech_ids()` | `Array` of studio technology definition IDs. Use `world_tech_ids()` for the combined world catalog. |
| `b.unlock_tech(id)` | `void`. Grants a known, active technology to the player if all direct prerequisites are available in the world. |

The origin dictionary contains `kind` (`Actual`, `Legacy`, or `Snapshot`) and `source` (the stable source method ID). `company_id` and `month` are present when recorded. `month` is the zero-based career month. For `Snapshot` and `Legacy`, `company_id` identifies a holder when present. Check the player’s holding separately with `is_tech_researched(id)`.

`unlock_tech(id)` has no effect if the player already holds the technology, if the ID is unknown or inactive, if any direct prerequisite is unavailable, or inside Step 6. The grant can establish an origin with `kind = "Actual"` and `source = "mod"`. If an origin already exists, `world_tech_origin(id)` still reports the earliest origin. Use `is_tech_researched(id)` to verify the grant.

Read or grant career technology after the new game or save has finished loading. To seed a new career at month 0, see [Opening technologies](Industry_Scenario.en.md#opening-technologies) for the `openingTechnologies` JSON and its validation rules.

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

Press F1 after the career opens. The example grants technologies in the base catalog’s prerequisite order and checks the player’s holdings.

```gdscript
# mods/my_cheat/scripts/main.gd
extends Node

var b
var _f1 := false

func OnLoad(_game, bridge):
    b = bridge
    b.log("My mod loaded!")

func _process(_delta):
    var pressed := Input.is_key_pressed(KEY_F1)
    if pressed and not _f1 and b != null:
        # A new career starts with 2d_v1.
        b.unlock_tech("2d_v2")
        b.unlock_tech("3d_v1")
        b.log("Player holds 3d_v1 = %s" % b.is_tech_researched("3d_v1"))
    _f1 = pressed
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
