extends Node

var bridge

func OnLoad(_game, api):
    bridge = api

func check_bindings() -> bool:
    assert(bridge == Engine.get_singleton("ModBridge"))
    assert(bridge.has_method("industry_campus_summary"))
    assert(bridge.has_method("industry_competitors"))
    assert(bridge.has_method("industry_runtime_fee_preview"))
    assert(bridge.has_method("industry_runtime_fee_receipt"))
    assert(bridge.has_method("industry_exploration_quotas"))
    assert(bridge.dlc_host_version() == "1.0.0beta1")
    return true

func check_world_snapshots(month: int, language: String, available_text: String) -> bool:
    assert(bridge.get_lang() == language)
    assert(bridge.mod_text("modui.world_snapshot.ok") == available_text)
    assert(bridge.world_snapshot_api_version() == 1)
    var domains: PackedStringArray = bridge.world_snapshot_domains()
    assert(domains == PackedStringArray(["basic_insurance", "building_preset", "career_calendar", "climate",
        "economy", "insurance", "opening", "workstation", "world_tech"]))
    var calendar: Dictionary = bridge.world_snapshot("career_calendar")
    assert(calendar.schema == 1 and calendar.data_schema == 1)
    assert(calendar.domain == "career_calendar" and calendar.subject_id == "" and calendar.status == "ok")
    assert(calendar.source == "career_calendar" and calendar.month == month and calendar.data.kind == "industry")
    var tech: Dictionary = bridge.world_snapshot("world_tech", "2d_v1")
    assert(tech.source == "world_tech_state" and tech.status == "ok" and tech.data_schema == 1)
    assert(tech.data.id == "2d_v1" and tech.data.known)
    assert(tech.data.available == bridge.is_world_tech_available("2d_v1"))
    assert(tech.data.player_has_acquired == bridge.is_tech_researched("2d_v1"))
    assert(tech.data.prerequisites == bridge.world_tech_prerequisites("2d_v1"))
    var evidence_id: String = tech.data.origin.evidence_id
    assert(not evidence_id.is_empty())
    tech.data.origin.evidence_id = "changed by GDScript"
    assert(bridge.world_snapshot("world_tech", "2d_v1").data.origin.evidence_id == evidence_id)
    var unknown: Dictionary = bridge.world_snapshot("World_Tech")
    assert(unknown.status == "unknown_domain" and unknown.size() == 4 and not unknown.has("data"))
    var missing: Dictionary = bridge.world_snapshot("world_tech", "bridge-unknown-technology")
    assert(missing.status == "not_found" and missing.size() == 4 and not missing.has("data"))
    return true

func check_world_economy() -> bool:
    var opening: Dictionary = bridge.world_snapshot("opening")
    assert(opening.status == "ok" and opening.month == 0)
    var region: String = opening.data.home_region_id
    var economy: Dictionary = bridge.world_snapshot("economy", region)
    assert(economy.status == "ok" and economy.source == "world_economy" and economy.data_schema == 1)
    assert(economy.data.region_id == region and economy.data.indicators_json == bridge.industry_economy_indicators(region))
    var indicators: Dictionary = JSON.parse_string(economy.data.indicators_json)
    var expenditure: Dictionary = indicators.terminalExpenditure
    assert(expenditure.has_all(["legacyNominal", "observedNominal", "softwareCoverage", "domesticSoftware", "overseasUnallocated"]))
    assert(expenditure.legacyNominal >= 0)
    if expenditure.softwareCoverage == "complete":
        assert(is_equal_approx(expenditure.observedNominal, expenditure.legacyNominal + expenditure.domesticSoftware.Nominal))
    else:
        assert(expenditure.softwareCoverage in ["partial_period", "unobserved"])
        assert(expenditure.observedNominal == null and expenditure.domesticSoftware == null and expenditure.overseasUnallocated == null)
    var other_region := "EU" if region != "EU" else "NA"
    var other: Dictionary = JSON.parse_string(bridge.industry_economy_indicators(other_region))
    assert(other.terminalExpenditure.softwareCoverage in ["region_unobserved", "unobserved"])
    assert(other.terminalExpenditure.observedNominal == null)
    return true

func check_roster(expected: Dictionary, total: int, require_leases: bool = false) -> bool:
    var companies: Array = bridge.industry_competitors()
    assert(companies.size() == total)
    var last_id := 0
    var seen := {}
    var leased_id := 0
    for company in companies:
        assert(company.has_all(["company_id", "name", "tier", "archetype", "strategy_month_phase"]))
        if company.has("office_leases"):
            assert(company.size() == 8 and company.has_all(["office_capacity", "office_monthly_rent"]))
            var capacity := 0
            var monthly_rent := 0.0
            for lease in company.office_leases:
                assert(lease.has_all(["region", "tier", "units", "signed_month", "capacity", "area_m2", "monthly_rent"]))
                assert(lease.region in ["NA", "EU", "EA", "EM", "AU"] and not lease.tier.is_empty())
                assert(lease.units > 0 and lease.capacity > 0 and lease.area_m2 > 0 and lease.monthly_rent >= 0)
                capacity += int(lease.capacity)
                monthly_rent += float(lease.monthly_rent)
            assert(company.office_capacity == capacity and is_equal_approx(company.office_monthly_rent, monthly_rent))
            if leased_id == 0 and not company.office_leases.is_empty():
                leased_id = company.company_id
                company.office_leases[0].area_m2 = -1.0
        else:
            assert(company.size() == 5)
        var id: int = company.company_id
        assert(id > last_id)
        assert(company.strategy_month_phase == id % 3)
        assert(company.tier == 1 or company.tier == 2)
        if expected.has(id):
            assert(company.archetype == expected[id])
            seen[id] = true
        last_id = id
    assert(seen.size() == expected.size())
    assert(not require_leases or leased_id > 0)
    companies[0].name = "changed by GDScript"
    companies.clear()
    var reread: Array = bridge.industry_competitors()
    assert(reread[0].name != "changed by GDScript")
    if leased_id > 0:
        for company in reread:
            if company.company_id == leased_id:
                assert(company.office_leases[0].area_m2 > 0)
                break
    return true

func check_preview(slot: int, customers: int, installs: int, amount: float) -> bool:
    var quote: Dictionary = bridge.industry_runtime_fee_preview(slot)
    assert(quote.engine_slot == slot)
    assert(quote.can_apply == (customers > 0))
    assert(quote.customer_count == customers)
    assert(quote.active_installs == installs)
    assert(is_equal_approx(quote.amount, amount))
    quote.amount = -123.0
    assert(is_equal_approx(bridge.industry_runtime_fee_preview(slot).amount, amount))
    return true

func check_unavailable(invalid_slot: int) -> bool:
    assert(bridge.industry_runtime_fee_preview(-1).is_empty())
    assert(bridge.industry_runtime_fee_preview(invalid_slot).is_empty())
    assert(bridge.industry_runtime_fee_receipt().is_empty())
    return true

func check_receipt(slot: int, month: int, company_id: int, published: bool) -> bool:
    var receipt: Dictionary = bridge.industry_runtime_fee_receipt()
    assert(receipt.event_id == "EVT_ENGINE_RUNTIME_FEE")
    assert(receipt.engine_slot == slot and receipt.month == month)
    assert(receipt.active_installs == 4200 and is_equal_approx(receipt.amount, 4200.0))
    assert(receipt.affected_company_ids == PackedInt32Array([company_id]))
    assert(receipt.published == published)
    var ids: PackedInt32Array = receipt.affected_company_ids
    ids[0] = -1
    receipt.affected_company_ids = ids
    assert(bridge.industry_runtime_fee_receipt().affected_company_ids[0] == company_id)
    return true

func check_quota(cap: float, locked: bool, studio_effective: float) -> bool:
    var quota: Dictionary = bridge.industry_exploration_quotas()
    assert(quota.board_kpi_locked == locked)
    assert(is_equal_approx(quota.cap, cap))
    assert(is_equal_approx(quota.divisions.Engine.configured, 0.30))
    assert(is_equal_approx(quota.divisions.Engine.effective, cap))
    assert(is_equal_approx(quota.studio.Research, studio_effective))
    quota.divisions.Engine.effective = -1.0
    assert(is_equal_approx(bridge.industry_exploration_quotas().divisions.Engine.effective, cap))
    return true

func check_campus(garage_seats: int, shell_nav: float, rent: float) -> bool:
    var campus: Dictionary = bridge.industry_campus_summary()
    var na: Dictionary = campus.regions.NA
    var eu: Dictionary = campus.regions.EU
    assert(na.company_id == 0 and na.region_id == "NA")
    assert(na.ownership_type == "FOUNDING_GARAGE" and na.total_seat_capacity == garage_seats)
    assert(eu.ownership_type == "MIXED_TENURE" and eu.floor_count == 2)
    assert(eu.total_seat_capacity == 6 and eu.division_seat_allocations.Studio.seats == 6)
    assert(campus.divisions.Studio.seats == garage_seats + 6)
    assert(is_equal_approx(eu.real_estate_book_nav_usd, shell_nav))
    assert(is_equal_approx(eu.monthly_rent_opex_usd, rent))
    assert(is_zero_approx(eu.monthly_amenity_opex_usd) and eu.monthly_facilities_opex_usd > 0)
    assert(is_zero_approx(eu.monthly_campus_depreciation_usd))
    assert(not eu.has_heritage_garage_museum and is_zero_approx(eu.landmark_rep_bonus))
    eu.division_seat_allocations.Studio.seats = -1
    campus.regions.clear()
    assert(bridge.industry_campus_summary().regions.EU.division_seat_allocations.Studio.seats == 6)
    return true

func check_legacy() -> bool:
    assert(bridge.industry_campus_summary().is_empty())
    assert(bridge.industry_competitors().is_empty())
    assert(bridge.industry_runtime_fee_preview(0).is_empty())
    assert(bridge.industry_runtime_fee_receipt().is_empty())
    assert(bridge.industry_exploration_quotas().is_empty())
    return true

var competitor_skip_token: int
var skipped_competitor_month := -1

func arm_competitor_skip() -> bool:
    competitor_skip_token = bridge.gameplay_hook("month.CompetitorTick", "before", _skip_competitor_month, 0)
    return competitor_skip_token != 0

func _skip_competitor_month(_point: String, args: Dictionary, _current):
    skipped_competitor_month = args.month
    return false

func finish_competitor_skip() -> bool:
    return bridge.gameplay_unhook(competitor_skip_token)

signal step6_capture
signal step6_csharp_write

var before_token: int
var after_token: int
var decision_started := false
var decision_finished := false
var decision_title := ""
var decision_money: float
var decision_trust: float
var decision_inspiration: float
var original_table_cell: int
var replacement_table_cell: int

func arm_step6_hook() -> bool:
    assert(bridge.get_game_manager() != null)
    assert(bridge.get_resource_manager() != null)
    original_table_cell = bridge.reflect_cell("software.Interest", 0, 0)
    var schema: Dictionary = bridge.reflect_tables()["software.Interest"]
    replacement_table_cell = int(schema.min) if original_table_cell != int(schema.min) else int(schema.max)
    assert(bridge.reflect_set_cell("software.Interest", 0, 0, replacement_table_cell))
    assert(bridge.reflect_set_cell("software.Interest", 0, 0, original_table_cell))
    assert(bridge.reflect_count("employee") > 0)
    var current_fatigue: float = bridge.reflect_get("employee", 0, "Fatigue")
    assert(bridge.reflect_set("employee", 0, "Fatigue", current_fatigue))
    before_token = bridge.gameplay_hook("rival.game_duration", "before", _before_rival_duration, 0)
    after_token = bridge.gameplay_hook("rival.game_duration", "after", _after_rival_duration, 0)
    assert(before_token != 0 and after_token != 0)
    return true

func _before_rival_duration(point: String, args: Dictionary, current):
    if decision_started:
        return null
    decision_started = true
    step6_capture.emit()
    assert(point == "rival.game_duration" and current == null and not args.name.is_empty())
    decision_title = args.name
    decision_money = bridge.get_money()
    decision_trust = bridge.get_trust()
    decision_inspiration = bridge.get_inspiration()
    assert(decision_money > 1.0)
    assert(bridge.get_game_manager() == null)
    assert(bridge.get_resource_manager() == null)
    assert(bridge.get_dev_manager() == null)
    assert(bridge.get_employee_manager() == null)
    assert(bridge.get_tech_manager() == null)
    bridge.add_money(64.0)
    bridge.set_trust(11.0)
    bridge.add_inspiration(-5.0)
    bridge.add_fans(123)
    bridge.add_diehard_fans(45)
    assert(not bridge.spend_money(1.0, "step6_probe"))
    assert(not bridge.spend_inspiration(0.0))
    assert(not bridge.studio_spend(1.0, "step6_probe", "", ""))
    assert(not bridge.reflect_set("employee", 0, "Fatigue", 55.0))
    assert(not bridge.reflect_set_cell("software.Interest", 0, 0, replacement_table_cell))
    assert(bridge.reflect_cell("software.Interest", 0, 0) == original_table_cell)
    assert(not bridge.gameplay_slot_set("industry_bridge_probe", "{}"))
    assert(bridge.gameplay_slot_get("industry_bridge_probe").is_empty())
    assert(not bridge.gameplay_unhook(after_token))
    assert(bridge.gameplay_hook("rival.game_duration", "before", _before_rival_duration, -1) == 0)
    return 20

func _after_rival_duration(point: String, args: Dictionary, value):
    if decision_finished:
        return null
    assert(point == "rival.game_duration" and args.name == decision_title and value == 20.0)
    bridge.set_money(12345600.0)
    step6_csharp_write.emit()
    bridge.add_money(512.0)
    bridge.set_trust(87.5)
    assert(bridge.get_money() == decision_money)
    assert(bridge.get_trust() == decision_trust)
    assert(bridge.get_inspiration() == decision_inspiration)
    decision_finished = true
    return 24

func finish_step6_hook() -> bool:
    assert(decision_finished)
    assert(bridge.gameplay_unhook(before_token) and bridge.gameplay_unhook(after_token))
    assert(bridge.get_game_manager() != null)
    assert(bridge.gameplay_slot_set("industry_bridge_probe", "{}"))
    assert(bridge.gameplay_slot_get("industry_bridge_probe") == "{}")
    assert(bridge.gameplay_slot_set("industry_bridge_probe", ""))
    return true
