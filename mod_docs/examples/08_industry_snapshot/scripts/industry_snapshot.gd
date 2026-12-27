extends Node

var _bridge
var _first_close := 0

func OnLoad(_game, bridge):
    if not bridge.has_method("industry_exploration_quotas"):
        return
    _bridge = bridge
    _start.call_deferred()

func _start():
    # The game initializes or restores the career after calling OnLoad.
    await get_tree().process_frame
    _show_world_tech(_bridge)
    if _bridge.industry_exploration_quotas().is_empty():
        return
    _show_industry(_bridge)
    if _bridge.industry_competitors().is_empty():
        _first_close = _bridge.gameplay_hook("month.AutoSave", "after", _refresh_after_close, 0)

func _refresh_after_close(_point, _args, _ran):
    _bridge.gameplay_unhook(_first_close)
    _show_industry.call_deferred(_bridge)

func _show_world_tech(bridge):
    var ids: PackedStringArray = bridge.world_tech_ids()
    bridge.log("[Industry Snapshot] %d known world technologies" % ids.size())
    for id in ["2d_v1", "3d_v1"]:
        var origin: Dictionary = bridge.world_tech_origin(id)
        bridge.log("[Industry Snapshot] %s available=%s held=%s prerequisites=%s origin=%s" % [
            id, bridge.is_world_tech_available(id), bridge.is_tech_researched(id),
            bridge.world_tech_prerequisites(id), origin])

func _show_industry(bridge):
    var quotas: Dictionary = bridge.industry_exploration_quotas()
    if quotas.is_empty():
        return
    bridge.log("[Industry Snapshot] exploration cap %d%%" % roundi(100.0 * quotas.cap))
    var campus: Dictionary = bridge.industry_campus_summary()
    for region in campus.get("regions", {}).values():
        bridge.log("[Industry Snapshot] %s: %d seats, rent %.2f" % [region.region_id, region.total_seat_capacity, region.monthly_rent_opex_usd])
    var companies: Array = bridge.industry_competitors()
    bridge.log("[Industry Snapshot] %d registered rivals" % companies.size())
    for index in range(mini(companies.size(), 3)):
        var company: Dictionary = companies[index]
        bridge.log("[Industry Snapshot] #%d %s | %s | phase %d" % [company.company_id, company.name,
            company.archetype if company.archetype != "" else "?", company.strategy_month_phase])
    var preview: Dictionary = bridge.industry_runtime_fee_preview(0)
    if preview.get("can_apply", false):
        bridge.log("[Industry Snapshot] Runtime Fee preview for %d installs, %.2f" % [preview.active_installs, preview.amount])
    var receipt: Dictionary = bridge.industry_runtime_fee_receipt()
    if not receipt.is_empty():
        bridge.log("[Industry Snapshot] Runtime Fee receipt for month %d, %.2f" % [receipt.month, receipt.amount])
