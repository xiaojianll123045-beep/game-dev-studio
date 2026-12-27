# World snapshot API

Script mods can read world state in the active career. Use the `bridge` from `OnLoad(game, bridge)` in GDScript or `ModAPI` in a managed extension. Call from the game thread. Queries can return `not_ready` before the career is initialized or restored. Defer reads after GDScript `OnLoad`, or use a career callback such as managed `OnGameStart` or `OnGameLoad`.

| GDScript | Managed extensions | Result |
| --- | --- | --- |
| `world_snapshot_api_version()` | `ModAPI.WorldSnapshotApiVersion` | Envelope version `1` |
| `world_snapshot_domains()` | `ModAPI.GetWorldSnapshotDomains()` | Domain names recognized by this version. Query each domain for its current status |
| `world_snapshot(domain, subject_id = "")` | `ModAPI.GetWorldSnapshot(domain, subjectId = "")` | `Dictionary` / `Godot.Collections.Dictionary` |

Use `bridge.has_method("world_snapshot")` for compatibility with older hosts, including earlier builds with the same game version. Domain names and subject IDs are case-sensitive. Store stable IDs. Pass an empty subject ID for the domain's collection or summary.

Every result contains `schema`, `domain`, `subject_id`, and `status`. With `status == "ok"`, it also contains `source` (stable source ID), `month` (zero-based career month, which can be the last settled month), `data_schema` (domain payload version, starting at 1), and `data`. The returned dictionary is a copy for mod UI or caching. Refresh cached results after loading a save or settling a month.

| `status` | Meaning |
| --- | --- |
| `ok` | The result contains data. Optional fields can be absent |
| `not_ready` | The career or domain is still initializing or restoring. Retry later |
| `unavailable` | The current build or career has no data provider for this domain |
| `not_found` | The domain is readable and the requested subject is absent |
| `unknown_domain` | This envelope version does not recognize the domain |

## Current data sources

Each domain below uses `data_schema` version `1`.

| Domain | `source` | `data` |
| --- | --- | --- |
| `world_tech` | `world_tech_state` | An empty subject returns `ids: PackedStringArray` with all currently recognized built-in and mod technology IDs in ID order. A specific ID returns `id`, `known`, `prerequisites`, `available`, and `player_has_acquired`. Built-in definitions include `tech_domain`, `historical_source`, `loc_key`, and `historical_year` and `historical_month` when known (calendar month 1 to 12). Entries with an origin receipt include `origin` |
| `career_calendar` | `career_calendar` | An empty subject returns `start_year`, `year`, and `kind` (`industry` or `legacy`) |
| `basic_insurance` | `resource_manager` | The `policies` dictionary is keyed by `legal` and `cyber`. Pass an empty ID for both or specify one. Each policy reports `active`, plus `expiry_month` while active |

The world technology `origin` contains `evidence_id`, `kind` (the existing `WorldTechEvidenceKind` enum name), and `source` (the receipt's source ID). It includes `company_id`, `source_company_id`, and `month` where recorded. An archived receipt remains queryable when the mod that provided its technology is absent, in which case `known` and `available` are `false`. `player_has_acquired` reflects acquisition history. Production and installation permissions follow the game's business rules. The standard 1980 industry opening includes month-zero `Snapshot` receipts for `device.Home` and `media.Cartridge`. Earlier standard openings depend on in-game evidence. Loading a 1980 or later industry save adds these historical opening receipts if the corresponding technology has no existing evidence of availability.

## Chapter data sources

These domains use `data_schema` version `1`. Enumeration lists recognized domains. Each query reports its current availability in `status`.

| Domain and `source` | `subject_id` | `data` |
| --- | --- | --- |
| `opening` / `world_opening` | Leave empty for the career’s opening region or pass an ID from `region_ids` | Reads the career’s opening snapshot, starting capital, and selected region. The envelope month is always `0`. See Opening snapshot below |
| `climate` / `campus_climate` | Leave empty for `region_ids` and `room_ids`. Pass a region ID or a `room/<number>` ID | `business_day` is one-based. A region returns `region_id`, `southern_hemisphere`, `monthly_normal_c` (January through December), and `outdoor_c`. A published `weather_event` includes `first_day` and `last_day` within the month. Rooms provide `room_id`, the latest observed `air_c` and `felt_c`, and `people`. Temperatures are in degrees Celsius |
| `economy` / `world_economy` | Leave empty for `region_ids`. Pass a region ID for its indicators | Returns `not_ready` until the first publication. The envelope month is the latest closed month, and every query reads the data published for that period. The in-game finance window also offers saved reports from the last 12 months. `indicators_json` is the same publication as `industry_economy_indicators(region)` and can be parsed with `JSON.parse_string` |
| `insurance` / `company_insurance` | Leave empty for `product_ids` and `policy_ids`. Use `product/<id>` or `policy/<id>` | Includes `insurer_id` and `rules_revision`. A product adds `perils`, `loss_kinds`, `annual_rate`, `limits`, `deductibles`, and Chinese and English names. A policy adds `site_id`, `product_id`, `effective`, the limit, deductible, premium, start and end months, and `claims`. `end_month_exclusive` is exclusive. Money, rates, and claim amounts are decimal strings |
| `building_preset` / `campus_preset_library` | Leave empty for `ids`. Use `catalog/<id>` for built-ins and `blueprint/<uuid>` for valid local or mod blueprints | `blueprint_id`, `blueprint_schema`, `scope`, names, `location`, `style_decade`, `scale`, `use`, `tenure`, and the same blueprint package serialized as `blueprint_json`. External blueprints with ambiguous UUIDs are omitted |
| `workstation` / `office_computer_catalog` | Leave empty for `model_ids`, `part_ids`, and `roles`. Use `model/<id>` or `part/<id>` | `catalog_id`, `tech_id`, names, `role`, historical benchmark and sources, `prerequisites`, and `world_available`. Models add `rank`, `portable`, and `upgradeable`. Parts add `group`, `watts`, `base_cost`, and `boost`. The normal business rules determine purchase and installation eligibility |

A campus policy uses `campus/<property ID>` as its `site_id`. Computer breakdowns at surveyed office desks use the computer-equipment policy in force at that campus when the failure occurred. The claim uses the posted repair payment. Read the result in the policy’s `claims` after review. Business interruption claims for flooding use the posted payment for accelerated reopening or rent paid while the leased site was closed. Cash-loss claims use the debit recorded in the cashbook.

In `indicators_json.markets`, the `Chips` row includes paid outside-foundry batches when received. `PaidPrice` can therefore include the invoiced assembly and packaging for the batch. `ObservedLeadMonths` is weighted by units and uses the elapsed time from order to receipt. Design-win supply contracts also contribute fulfilled orders and wholesale receipts to their `Chips` or `Devices` market. These sales are excluded from household consumption and the consumer price basket. The `Trade` array records customs clearances with their declared origin.

`indicators_json.terminalExpenditure` adds a current-price spending measure for the sealed period. `legacyNominal` is the existing observed final sales of games and devices. `observedNominal` adds `domesticSoftware.Nominal` when the independent-software source has complete coverage. `NominalOutput`, constant-price output, growth, the price basket, recession signals and existing market histories keep their definitions.

| `softwareCoverage` | Meaning |
|---|---|
| `complete` | The domestic market is the studio's career home region. The full service month was observed. Zero means there were no qualifying payments. |
| `partial_period` | The home region's source did not cover the full service month, for example after loading an older slot. `observedNominal` and both software breakdowns are `null`. |
| `region_unobserved` | This source cannot assign buyers to this region. `observedNominal` and both software breakdowns are `null`. |
| `unobserved` | The sealed report predates the source. `observedNominal` and both software breakdowns are `null`. |

`domesticSoftware` and `overseasUnallocated` use JSON numbers in the game's currency. Each has `BuyoutGross`, `BuyoutRefunds` (positive deductions), `BuyoutNet`, `Subscription`, `InApp` and `Nominal`. The subscription amount includes new payments and renewals for the service period. `overseasUnallocated` is shown once, with the home region's complete report, and is excluded from that region's totals. The source records actual customer payments by transaction date and groups them by stable studio and title identity. Advertising, premium support, free installs, platform fees, publisher shares, guarantees and operating expenses are excluded from customer spending. A legacy slot gains full coverage beginning with its next fully observed month.

`indicators_json.fab` summarizes the region's recorded semiconductor production line activity for the month. `Capacity`, `Made`, and `LeasedOut` are capacity, units started on own lines, and capacity occupied by leases. All three use the game's equivalent units of production. `Utilization` is the sum of units started and capacity occupied by leases divided by capacity, from 0 to 1. `fab` is `null` when there are no line vouchers. External arrivals appear under `Chips` in `markets`. `Vacancy` is the unoccupied share of observed office floor area. Active AI office leases add their signed floor area to the region where the premises are located and count as occupied. A player campus floor under an active tenant lease counts as occupied during fit-out. The value is `null` for a region without observed premises.

`fab` also covers standalone foundries with an identified site and available physical line capacity for that month. Capacity used by leases and capacity used by own production are each counted once. `Unemployment` uses the shortfall from the highest observed employment in that region during the career, divided by that observed peak. The census includes the player roster and divisions and the current rosters of registered rivals. It assigns staff by known division or facility location and credits unassigned staff to the registered office. It returns `null` without a denominator. Previously sealed observations keep their original values, and the next close uses the current rosters.

`indicators_json.contractFoundryStarts` lists batches started at an identified supplier fab in this region during the published month. Each row contains the supplier’s replay key (`supplier`), the player’s hardware model key (`model`, e.g. `hw/1`), the process tier (`process`), the funded unit count (`units`), and the equivalent wafer starts (`waferStarts`). The array is empty when no qualifying batch was recorded, including in older saves. A named take-or-pay contract contributes only the paid portion put into production. Anonymous purchases, suppliers without a known fab location, deposits and unused minimums have no regional start. These observations provide no capacity denominator and do not affect `fab.Utilization`. The buyer’s `Chips` purchase and arrival are recorded when the batch arrives.

The demand component of regional `confidence` uses the supported fractional contraction. It counts demand loss only when filling all current consumer orders at base prices would still fall short of the prior month’s actual consumption. A sales drop caused solely by supply constraints adds no recession pressure. `ContractionScale` scales the recession pressure, and unfilled orders do not contribute to consumption, output, or paid prices.

### Regional credit indicators

For the published region and month, `credit.Drawn`, `Repaid` and `WrittenOff` track principal advanced, cash principal retired and principal lost at closure. The closing loan balance equals opening principal plus draws, less repayments, write-offs and principal converted into pledged claims. Interest stays in the underlying company accounts. Player and AI repayments both post the settled principal directly from the bank record, including partial payments and early payoff. Previously settled months keep their recorded values.

Under `credit.CreditBook`, `ScheduledDue` counts each installment’s principal when first billed, including unpaid installments. `Accelerated` is previously unbilled principal called for immediate settlement. `Prepaid` is the voluntary early portion of `Repaid`. `Converted` identifies transfers to pledged claims. `ClosingBilled` includes all billed or called principal still outstanding at month end. The monthly settlement exposure is `DefaultExposure = ClosingBilled + Repaid − Prepaid + WrittenOff + Converted`. The regional `DefaultRate` divides principal written off by this exposure and returns `null` for zero exposure.

Previously published saves retain their historical `Due` and `DefaultRate` and have a null `CreditBook`. In a newly closed month `credit.Due = ScheduledDue + LegacyDue`. A carried legacy voucher contributes its original due figure to `LegacyDue`. For such a transition month both `DefaultExposure` and `DefaultRate` are null because the old vouchers lack the principal split.

### Opening snapshot

Call `bridge.world_snapshot("opening")` for the career’s opening region or `bridge.world_snapshot("opening", "AU")` for Australia in the same snapshot. In a C# mod, call `ModAPI.GetWorldSnapshot("opening", "AU")`. Successful replies use `world_opening` as their `source`. Passing it as the domain returns `unknown_domain`.

- `not_ready` means the career has yet to initialize. An older save without an opening record returns `unavailable`. When the opening snapshot is available, an unrecognized region ID returns `not_found`. Region IDs are case-sensitive. These three replies omit `data`.
- `year`, `as_of`, and `future` come from the career’s opening record. `home_region_id` always identifies the career’s opening region. `region.id` identifies the region in the current query. `region_ids` contains `NA`, `EU`, `EA`, `EM`, and `AU`. `opening_source` and `economic_source` are source identifiers.
- `initial_cash` and `standard_initial_cash` are the actual and standard starting capital for the career’s opening region. `custom_capital` indicates custom starting capital. Use `region.standard_cash` for the queried region’s standard starting capital. All three amounts are exact decimal strings.
- `technology_ids` lists technology IDs in the snapshot. `seeded_technology_ids` lists the technologies in the career’s month-zero `Snapshot` evidence. Each `assets` entry includes `id`, `year`, and `source`, plus `month` when a historical month is recorded.
- `region` returns `market_millions`, `labor_index`, `piracy_index`, `grid_index`, `chip_cost_factor`, `extra_chip_months`, `hemisphere`, `source`, `observations`, and `pending`, along with `id` and `standard_cash`. `observations` is keyed by observation ID. Each entry contains `area`, `year`, `value`, and `source`. `region.observations.Internet` gives the share of people using the internet when the saved snapshot contains that legacy observation.

Loading a save uses its stored opening snapshot. Older saves can report `1` or `2` in `opening_schema`, the version of the stored snapshot. Both use the same bridge payload with `data_schema = 1`. Queries for other regions or after month end continue to use the career’s opening data.

- `region.source_metrics` is a dictionary keyed by the metric IDs stored in the save. Each entry contains `value` (float or `null`), `unit` (the original unit string), `area` (source area ID), `year` (source year, integer or `null`), `sources` (an array of source URL strings in their original order), and `note_en` and `note_zh` (notes in English and Simplified Chinese). `status` is `observed`, `derived`, `estimate`, or `scenario`. The `estimated` boolean is `true` when the status is `estimate` or the entry carries an explicit estimate flag, which can also apply to scenario entries.
- Metrics include `Internet` (percentage of people using the internet), `FixedBroadband`, `MobileCellular`, `FixedTelephone` (lines or subscriptions per 100 people, as specified in `unit`), `LandPricePerM2` (land price per square metre in the stated currency when a value is available), and `HouseholdAdoption` (household device adoption percentage). For `CommercialElectricity`, the unit specifies the original currency. `CommercialElectricityCny` uses CNY per kWh. `region.commercial_electricity_cny` is the saved opening commercial electricity baseline in CNY per kWh, as a float or `null`.
- Saves without source metrics return an empty `source_metrics` dictionary. Older saves with partial data return only their saved entries. When an entry exists and its reading or source year is missing, the corresponding field is `null`. A reading of `0` is preserved. `sources` can be an empty array. If the save has no opening electricity tariff, `commercial_electricity_cny` is `null`. `region.pending` still lists the items flagged as pending in the save.

## Mod configuration and sample

Snapshot methods are read-only. Use `openingTechnologies` in an [industry scenario data mod](Industry_Scenario.en.md) to add a world technology origin to a new career through the existing loading, validation, and conflict rules. Query `world_tech` with the same ID to read the recorded source. The blueprint Workshop flow still reads `campus_blueprints/*.campus_bp`. That flow also reads Chapter 9 `campus-preset/1` packages. Approved Chapter 7 `economy.*` and Chapter 12 `insurance.*` configuration uses the existing industry scenario `set` allowlist. The computer catalog, opening, and climate each have a dedicated snapshot domain.

Copy the whole [World Snapshots sample](examples/09_world_snapshots/) to `mods/` beside the executable, enable the script mod in the main menu, enter a career, and open F9 to read the log. The sample lists the status of each domain and reads the calendar, `2d_v1`, the home region and the first entry in each supported catalog. The [Industry Snapshot sample](examples/08_industry_snapshot/) can be enabled independently.
