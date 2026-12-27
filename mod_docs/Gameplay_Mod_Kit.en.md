# Gameplay mod kit

[Documentation home](README.md) · [中文](Gameplay_Mod_Kit.zh.md)

The bundled [World Snapshots sample](examples/09_world_snapshots/) demonstrates versioned career reads and how to handle domains that are still loading. See the [World snapshot API](World_Snapshots.en.md) for the payloads.

## Start with a working mod

In the installed game, copy a whole sample folder from `mod_docs/examples/` to `mods/` beside the executable. When running from source, copy from `mod_examples/` (04–07) or `mod_docs/examples/` (08–09) into the project’s `mods/` directory. For example, the manifest should be at `mods/04_gameplay_toolkit/mod.json`. Enable the mod in the main menu, confirm trust if prompted, and choose **New Game**.

| Sample | What to try |
| --- | --- |
| `04_gameplay_toolkit` | An AI research token draw costs 1500 instead of 3000. The hook changes the fee used by the game. |
| `05_total_conversion` | A new game opens Beat Studio. Record four beats to complete the take, then return to the menu. Loading a base-game save still opens the original studio. |
| `06_studio_content` | Recruit a Field Recordist, equip the Field Recording Kit for +14 initial audio score, and look for the waveform on the office button. |
| `07_employee_portraits` | Find the robot portraits in the employee roster, employee details and occupied workstations. |
| `08_industry_snapshot` | Open the F9 Mod log to see world technology, competitors, quotas and Runtime Fee data. |
| `09_world_snapshots` | Open the F9 Mod log to see the status of each snapshot domain. Load a career with a published monthly report to also read the economy snapshot. |

A local mod’s folder name is its ID. See the [bundled example index](README.md#随包示例--bundled-examples) for manifest types and minimum game versions. Put display text in `mod_en.json` and `mod_zh.json`. For a script mod, the loader attaches each `.gd` directly inside `scripts/` to a new node, then calls `OnLoad(game, bridge)`. Use the bridge passed to that method.

## Change a number or skip a monthly phase

```gdscript
extends Node

func OnLoad(_game, bridge):
    var token = bridge.gameplay_hook("research.draw_price", "after", _half_price, 0)
    if token == 0:
        push_error("research.draw_price")

func _half_price(_point, _args, price):
    return int(price / 2.0)
```

`gameplay_points()` lists **95 points** in this build, comprising **51 numeric rules and 44 monthly phases**. Each point supports `before` and `after`. In the base game, press **F10** and enter `modkit points` for the full, case-sensitive list. Examples include `dev.speed`, `exchange.fee`, `employee.training_cooldown` and `month.PayRent`.

- `gameplay_hook(point, phase, callback, priority)` returns a positive token on success or `0` on failure. Within a phase, lower priorities run first. Registration order breaks ties. Call `gameplay_unhook(token)` to remove a hook early. Leaving the base scene clears its hooks.
- Callbacks receive `(point, args, result)`. Each gets its own copy of `args`. A numeric `before` receives `null`. The first finite number returned replaces the original calculation. Return `null` to pass. Each `after` sees the current result and may replace it. Replacements are clamped to that point's limits.
- Skipping `month.CompetitorTick` expires any unexecuted studio title, strategy and securities orders due that month. Step 6 can plan again for the following month.
- For `month.*`, `args.month` is the current game month. Returning the boolean `false` from `before` skips that phase's original logic. The first `false` stops the `before` chain. Each `after` receives whether the phase was allowed to run. Its return value is ignored. Re-entering the same point from a callback runs the original logic directly.

Industry Step 6 evaluates `rival.game_duration` synchronously. Use its return value to change the AI title duration. Supported scalar writes queue for the next industry Tick, and immediate simulation writes are rejected. See [the Step 6 write rules](ModBridge_API_Reference.md#writes-inside-industry-step-6).

## Read world technology

After starting or loading a career, use `bridge.world_tech_ids()` to list known IDs. For each ID, check world availability and the player’s holding independently. A technology can be available if a rival established its origin or a scenario seeded it without an owner.

```gdscript
func read_world_tech(bridge, id: String) -> Dictionary:
    return {
        "available": bridge.is_world_tech_available(id),
        "held": bridge.is_tech_researched(id),
        "prerequisites": bridge.world_tech_prerequisites(id),
        "origin": bridge.world_tech_origin(id),
    }
```

`origin` is empty for an unavailable technology. When present, it contains `kind` and `source`, with optional `company_id` and `month`. Use `origin.get("company_id")` and `origin.get("month")` when reading those optional fields. The month starts at `0`. The [Industry Snapshot example](examples/08_industry_snapshot/) logs these checks for `2d_v1` and `3d_v1`. Press F9 to view its log.

To grant `3d_v1` from a script, first make its prerequisite `2d_v2` available. In the base new career, call `bridge.unlock_tech("2d_v2")` and then `bridge.unlock_tech("3d_v1")`. Verify the grant with `bridge.is_tech_researched("3d_v1")`. [ModBridge technology API and runnable example](ModBridge_API_Reference.md#world-technology)

## Opening technologies

In `data/industry_scenario.json`, this patch makes `3d_v1` available at the start of a new career. The player only holds it if the patch assigns `"owner": "player"` or the player acquires it in play.

```json
{
  "schema": 1,
  "openingTechnologies": [{ "id": "3d_v1" }]
}
```

Set `schema` to the JSON integer `1`. Each row requires a known, case-sensitive `id`. `owner` may be omitted, `null`, or a stable company ID. Duplicate IDs fail the patch, including IDs claimed by an earlier enabled mod. To seed a custom ID from `techs.json`, load its provider first as a dependency. [Full opening technology validation rules](Industry_Scenario.en.md#opening-technologies)

## Inspect and edit base-game data

| Data | API and limits |
| --- | --- |
| Live models | `reflect_models()` lists names. `reflect_schema(model)` reports field types, `writable` and write bounds. `reflect_count(model)` gives the current row count. Read scalar fields with `reflect_get(model, row, field)` and write allowed fields with `reflect_set(model, row, field, value)`. Rows start at zero. Query again after a list change or a load. Invalid reads return `null` and rejected writes return `false`. |
| Model names | `employee`, `project`, `team` and `software` expose writable fields such as `Salary`, `SuggestedPrice`, `ProdSlider` and `Price`. `released`, `stock`, `furniture` and `software_release` are read-only. Released games are also protected through `project`. `software` contains the active main software project and has zero rows when idle. |
| Software balance tables | `reflect_tables()` lists 10 tables with dimensions, element types and bounds. Read with `reflect_cell(table, row, col)` and write with `reflect_set_cell(table, row, col, value)`. Use column `0` for a one-dimensional table. Integer cells require whole values. The original cells are restored when the base scene exits. |

Model, field and table names are case-sensitive. Enum fields read as strings. Writable fields accept finite numbers within their declared bounds. Fractional writes to integer fields and out-of-range values return `false`. An unknown model has an empty schema and zero rows. Invalid cell reads return `null` and rejected cell writes return `false`.

In the console, `modkit` lists models, `modkit schema team` shows the bounds for `ProdSlider`, and `modkit tables` lists table schemas. To see a table in use, read `reflect_cell("software.Interest", 0, 0)`, write an integer within its range, and compare the software audience forecast.

## Save progress or replace the scene

- **Base-game slots.** Pass a valid JSON string to `gameplay_slot_set(mod_id, json)`, for example `JSON.stringify({"beats": 4})`. Use your mod's own ID. An empty string removes the key. Invalid JSON returns `false`. `gameplay_slot_get(mod_id)` returns the stored string or `""` for a missing key. Data reaches disk when the game saves that slot. Script `OnLoad` runs before the slot is restored, so read existing progress after the base game finishes loading. C# `IModEntry` uses `OnSave(BinaryWriter)` and `OnLoadSave(BinaryReader)` for binary data.
- **Total conversion.** Call `gameplay_scene(factory)` in `OnLoad`. The first valid registration owns the slot for this scene. Further registrations return `false`. After normal new-game initialization, the game calls the factory with no arguments. Return a fresh, unparented `Node`. When the base scene exits, the new root owns its controls and state. Sample 05's `Studio` owns the buttons and keeps the beat count for the current take.

[ModBridge API reference](ModBridge_API_Reference.md)


## Employee portraits

Copy `07_employee_portraits` from the [bundled examples](README.md#随包示例--bundled-examples) into `mods/` beside the executable, enable it in the main menu and enter a save. Look at the employee roster, employee details or an occupied workstation. The optional Launch Night DLC group photo uses the same portraits.

```json
{
  "type": "data",
  "min_game_version": "1.0.0beta1",
  "employee_portraits": {
    "default": "portraits/desk_robot.png",
    "founder": "portraits/robot_founder.png"
  }
}
```

Data and script mods can declare either slot. `default` applies to all employees. A `founder` portrait takes precedence for the founder. For each slot, the last valid PNG in mod load order wins. Employees without an override use the enabled supporter wardrobe rotation. Re-enter a save from the main menu after editing or disabling a mod.

Use PNG files up to 512 × 512 pixels and 2 MiB each. Transparency is supported. Paths are relative to `mod.json`. Use letters, numbers, spaces, dots, hyphens and underscores in file and directory names. Absolute paths, parent directories, hidden components and links are rejected. An invalid file preserves the last valid portrait for its slot and is reported in the mod load log.
