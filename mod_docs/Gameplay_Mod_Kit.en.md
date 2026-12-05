# Gameplay mod kit

[Documentation home](README.md) · [中文](Gameplay_Mod_Kit.zh.md)

## Start with a working mod

In the installed game, copy a whole sample folder from `mod_docs/examples/` to `mods/` beside the executable. When running from source, copy from `mod_examples/` into the project’s `mods/` directory. For example, the manifest should be at `mods/04_gameplay_toolkit/mod.json`. Enable the mod in the main menu, confirm trust if prompted, and choose **New Game**.

| Sample | What to try |
| --- | --- |
| `04_gameplay_toolkit` | An AI research token draw costs 1500 instead of 3000. The hook changes the fee used by the game. |
| `05_total_conversion` | A new game opens Beat Studio. Record four beats to complete the take, then return to the menu. Loading a base-game save still opens the original studio. |
| `06_studio_content` | Recruit a Field Recordist, equip the Field Recording Kit for +14 initial audio score, and look for the waveform on the office button. |

A local mod’s folder name is its ID. Samples 04 and 05 use `"type": "script"`. Sample 06 uses `"type": "data"`. All three declare `0.1.0` as their minimum game version. Put display text in `mod_en.json` and `mod_zh.json`. For a script mod, the loader attaches each `.gd` directly inside `scripts/` to a new node, then calls `OnLoad(game, bridge)`. Use the bridge passed to that method.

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

`gameplay_points()` lists **86 points** in this version, comprising **42 numeric rules and 44 monthly phases**. Each point supports `before` and `after`. In the base game, press **F10** and enter `modkit points` for the full, case-sensitive list. Examples include `dev.speed`, `exchange.fee`, `employee.training_cooldown` and `month.PayRent`.

- `gameplay_hook(point, phase, callback, priority)` returns a positive token on success or `0` on failure. Within a phase, lower priorities run first. Registration order breaks ties. Call `gameplay_unhook(token)` to remove a hook early. Leaving the base scene clears its hooks.
- Callbacks receive `(point, args, result)`. Each gets its own copy of `args`. A numeric `before` receives `null`. The first finite number returned replaces the original calculation. Return `null` to pass. Each `after` sees the current result and may replace it. Replacements are clamped to that point's limits.
- For `month.*`, `args.month` is the current game month. Returning the boolean `false` from `before` skips that phase's original logic. The first `false` stops the `before` chain. Each `after` receives whether the phase was allowed to run. Its return value is ignored. Re-entering the same point from a callback runs the original logic directly.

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


## External employee models

Copy the [mechanical glove example](07-示例/employee_models) into `mods/` beside the executable, enable it in the main menu, and enter a save. Its default manifest replaces the left hand of every seated employee, including the founder.

```json
{
  "type": "data",
  "min_game_version": "0.3.1",
  "employee_models": { "HandL": "models/glove.fbx" }
}
```

To try the seated robot included in the same folder, set `employee_models` to `{ "Full": "models/desk_robot.glb" }`. Add `"HandL": "models/glove.fbx"` to this object to put the glove on the robot. Both data and script mods can load loose FBX, GLB and glTF files. Use paths relative to the manifest and include any external textures or `.bin` files at their authored relative paths. Re-enter the save from the main menu after editing.

| Slot | Authoring convention |
| --- | --- |
| `Full` | Model a seated pose in metres with the origin at the centre of the seat, +Y up, +Z facing the keyboard. An imported animation named `Typing` plays on a loop. Static models retain their authored pose. The game supplies the nameplate, click target and simulation data. |
| `HandL`, `HandR` | Place the pivot at the wrist. L and R sit on the negative and positive X sides respectively. At rest on the standard typing rig, local −Y points towards the fingertips and +Z towards the back of the hand. Both original and supporter outfits use the same part dimensions. |
| `Head`, `FootL`, `FootR` | Centre the part on the head or corresponding foot socket. A new head supplies its own hair and face. |

To accept parts on a custom full model, expose a separate 3D node with the exact slot name and put the replaceable geometry on or under it. Bone attachments can carry separate skinned pieces. A bone name alone cannot identify a removable portion of a single skinned mesh. See `desk_robot.glb` for an example hierarchy.

Mods apply in game load order. Each successfully loaded `Full` starts a new base and clears earlier part overrides. Parts from the same manifest are then applied, followed by parts from later mods. A failed file preserves the previous valid appearance and is logged. A missing socket on the chosen body skips that part.
