# Industry Scenario Data Mods

In **beta1** and **beta2**, add a `mod.json` with `"type": "data"` and put your patch in `data/industry_scenario.json`. The mod's folder name is its ID. Copy it to `mods/` and enable it from the main menu.

```json
{"schema": 1, "startYear": 1975}
```

Set `schema` to the JSON integer `1`. The patch accepts `startYear`, `set`, `addProducts`, `openingTechnologies`, and `addEconomicEvents`. Supply at least one change. `startYear` is a whole year from `1` through `9999` and applies to new careers. The game preserves the scenario kind and start year in existing saves. For the eight built-in era presets (1960 through 2030 in ten-year steps), the founding form initially selects the configured year. Players can choose a different preset, home region, or opening balance. Other years use the custom scenario founding path. `set` accepts the fields in the [complete patch allowlist and configuration guide (Chinese)](03-数据Mod/产业情景.md). Add-on software uses `addProducts` to define a `prototype` and its `workload`. The [original game data](03-数据Mod/产业情景原版数据.json) shows the six source domains and their structure.

| Domain | Editable categories |
| --- | --- |
| `empire` | Products, regional settings, supported fields of existing entrants and the cycle table |
| `technology` | Supported research balance fields, architecture growth and wall difficulty settings, wall and review milestones, route costs and durations |
| `kernel` | Supported market lifecycle, funding and research balance fields |
| `hardware` | Supported hardware, supply and operating-system balance fields |
| `crisis` | Supported crisis balance fields |
| `market` | Supported market growth fields |
| `economy` | Numeric fields from `scripts/world_economy/provisional_rules.json`, with `Version` reserved |
| `insurance` | Quotation settings and product parameters from `scripts/company_insurance.json` |

The table covers the editable balance domains. The game defines the seven competitor archetypes, Step 6 scheduling, Runtime Fee pricing and the KPI cap. Competition has no fixed population cap. Players set exploration quotas in the in-game policy controls. Step 6 decisions enter the next tick’s execution queue and take effect when their execution conditions are met. Scripts can read active company identities and strategy phases, the Runtime Fee preview and receipt, and live exploration quotas. [ModBridge industry API](ModBridge_API_Reference.md#industry-campaign)

Household HD display adoption follows the career’s world technology ledger and eligible consumer product shipments. `HdDisplayTransitionMonths` controls how quickly adoption rises after shipments begin.

## Architecture growth and wall difficulty

Use the following paths in the schema 1 `set` object.

| Path | Accepted values | Default | Effect |
| --- | --- | --- | --- |
| `technology.ArchitectureGrowthMonths` | JSON integer from 1 through 2,147,483,647 | 96 | Fixed divisor for architecture performance growth, in months. Larger values produce slower growth for the same investment. |
| `technology.WallIntervalReferenceMonths` | JSON integer from 1 through 2,147,483,647 | 96 | Reference interval, in months, for the time between breakthroughs in the current career. |
| `technology.WallIntervalDifficultyWeight` | Finite number from 0 through 1 | 0.5 | Weight of the relative difference between the actual and reference intervals. A value of 0 sets the difficulty multiplier to 1. |
| `technology.WallIntervalMaxAdjustment` | Finite number greater than or equal to 0 and less than 1 | 0.25 | Maximum adjustment in either direction. The default multiplier ranges from 0.75 to 1.25. A value of 0 sets the multiplier to 1. |

Players and AI companies share the same interval multiplier. An interval shorter than the reference makes the next wall harder, and a longer interval makes it easier. Without a reliable record of completed breakthroughs, the multiplier is 1. Historical benchmark years still inform the historical curve and opening snapshots.

## Opening technologies

Use `openingTechnologies` to seed individual entries in the world technology ledger at month `0` of a new career. For example, this patch establishes `3d_v1` in the world.

```json
{
  "schema": 1,
  "openingTechnologies": [{ "id": "3d_v1" }]
}
```

- The field is an array of objects. Each object accepts a required `id` and an optional `owner`. The ID must match a technology already in the active world catalog, with exact case. The game validates this patch before loading the same mod’s `techs.json`. For custom IDs, declare a dependency on the provider so it loads first.
- Omit `owner` or set it to `null` for a world origin without a holder. A company ID adds that company’s holding. Use `"owner": "player"` for the player’s company. The loader checks the ID’s string format and accepts company IDs that have no registered company yet. Both `id` and a non-null `owner` must be non-blank strings of at most 160 UTF-16 code units, with no leading or trailing whitespace or control characters.
- A repeated ID within the patch or across successfully applied mods rejects the entire later patch. Duplicate JSON keys, unknown fields, and wrong types also reject the patch. Check the Mod log for the path of the failing entry. An empty array by itself supplies no change.
- Each row records a `Snapshot` with `source = "scenario_mod"`. It seeds the specified technology independently of its prerequisites. Existing careers restore their saved technology ledger. [World availability and player holdings](ModBridge_API_Reference.md#world-technology)

[中文开局科技校验规则](Gameplay_Mod_Kit.zh.md#开局科技)

Read `Population` (people), `MarketMillions` (millions of people) and `HouseholdAdoption` (household device adoption rate) separately. For example, the 1980 North American opening uses a 1979 population of 249,310,061. With no comparable household adoption figure, `MarketMillions` retains the earlier estimate of 18, representing a market of 18 million people. This estimate alone cannot establish the number of households that own devices, channel reach or paid orders.

New careers default to 44 specialist slots (`population.initialSpecialists`), bringing the starting roster to about 50 AI companies including other initial businesses. These slots do not limit the number of firms operating later. Candidates still need staff and enough cash for an office. Loading an existing active roster does not fill extra slots.

Regional hardware markets divide the combined performance and experience pools by 950 to obtain the scale `s`. New-buyer reach is `1% × s` for `s ≤ 1` and `0.1% × s + 0.9%` for `s > 1`, capped at 100%. Hardware venture estimates use the same reach. Retry buyers count once in the live market only. Store limits, stock and remaining household demand still constrain sales.

Hardware ventures price each founder’s work at the local market wage in the proposed office region or their previous wage, whichever is higher. Applicants without a wage record use the local market wage. The estimate includes employer social insurance. A funding commitment does not reserve applicants. At entry, the venture selects the team again and checks its costs. It cannot open with too few founders or if it needs more than the agreed funding.

After starting the career, query `world_snapshot("world_tech", id)` to read the settled origin receipt. See [World snapshot API](World_Snapshots.en.md) for receipt fields and domain availability.

Use `world_snapshot("world_tech", "commerce.digital_payments")` to check the origin of digital payment technology. After a successful query, check `data.available` for world availability. If present, `data.origin` identifies the first recorded evidence. Regional paid download reach depends on eligible subscribers, connection quality and the content payment share in the previous network settlement. Publishers also need regional access. To verify actual payments, check sales, refunds and buyer debits.

Check the digital distribution medium separately with `world_snapshot("world_tech", "media.Digital")`. Even when digital payments are available, a title must meet the applicable medium, platform licensing and regional rating requirements. Historical dates determine which technologies are available at the start. An earlier career continues to use its own technology records after those dates pass.

For direct digital sales with verified first purchases, excluding preorders, the game applies regional reach once. It allocates the resulting units in proportion to remaining first-purchase demand in each income band, subject to available funds and purchase opportunities. To reconcile a sales voucher, add delivered units across the bands and subtract units refunded immediately.

At month close, direct local sales of physical games from the publisher’s own stock are capped by available inventory before checking affordability by income band. This applies to verified first purchases and excludes preorders. For example, if buyers request eight copies, five are in stock and buyers can pay for three, record three stockouts and two unpaid copies. Immediate refunds reduce both net payments and net inventory use. When a sale posts in a later month, use the business month to find the debit and the posting month to find its voucher. Count the sale once.

## Commercial insurance

Use the existing schema 1 `set` object in `data/industry_scenario.json`. The `insurance` domain reads `scripts/company_insurance.json`. Product IDs are `property`, `computer`, `interruption`, and `injury`. Each accepts `AnnualRate`, `Limits`, `Deductibles`, `Perils`, `LossKinds`, `UnprotectedFireShare` and `UnprotectedTheftShare`. Price choices are whole currency units. All limits must exceed every deductible on the same product. Shares range from 0 (exclude) to 1 (indemnify after the usual deductible and limit).

```json
{"schema":1,"set":{"insurance.Products.property.AnnualRate":0.019,"insurance.Products.property.Deductibles":[0,2500,10000],"insurance.Products.property.UnprotectedTheftShare":0.4,"insurance.ClaimLoading":0.22}}
```

The scalar fields in the JSON govern the term, renewal history window, risk loadings, premium floor, deductible credit, clean-year discount and sanctions. The schema protects the insurer and product IDs. Enabling or disabling a Mod changes new quotations. Issued policies retain their signed terms and declarations in the career save. Experience uses the same location and product, counting each covered occurrence once regardless of how many claims were filed.

## Historical economic events

Add an event to `addEconomicEvents` using the same `Fact`, `Exposure`, and `Source` shape as `scripts/world_economy/history.json`. IDs are unique across the built-in registry and all enabled mods. `Effective` is a calendar date in `YYYY-MM-DD` format. The game applies an event once, when the career crosses its effective month. Valid channels are `Credit`, `EnergySupply`, `DeliverableCapacity`, `OnsiteDemand`, and `TradeAccess`. Use `NA`, `EU`, `EA`, `EM`, or `AU` as `Origin` and include all five keys in `Exposure`. `Impulse` and exposure weights range from 0 to 1. Keep historical evidence in `Source` and calibrate the simulated weights separately.

Published data is available through `industry_economy_indicators(region)` and `world_snapshot("economy", region)`. It includes historical notices and dynamically observed crisis transitions for the settled month, as well as the regional energy price and onsite demand multipliers.

The built-in `openworld_fatigue` story becomes eligible once at least three distinct, full-length original open-world works have recorded paid sales. Player and rival works contribute to the same total. Ports, add-ons, and legacy rival records without an explicit open-world marker are excluded. The story uses the regular Black Swan selection cycle.
