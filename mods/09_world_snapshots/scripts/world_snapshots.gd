extends Node

func OnLoad(_game, bridge):
    if bridge.has_method("world_snapshot") and bridge.has_method("world_snapshot_api_version"):
        _report.call_deferred(bridge)

func _report(bridge):
    await get_tree().process_frame
    if not is_instance_valid(bridge) or bridge.world_snapshot_api_version() != 1:
        return
    var calendar: Dictionary = bridge.world_snapshot("career_calendar")
    if calendar.status == "not_ready":
        await get_tree().process_frame
        if not is_instance_valid(bridge):
            return
        calendar = bridge.world_snapshot("career_calendar")

    for domain in bridge.world_snapshot_domains():
        var snapshot: Dictionary = calendar if domain == "career_calendar" else bridge.world_snapshot(domain)
        var status: String = snapshot.status
        bridge.log("%s: %s (%s)" % [domain, bridge.mod_text("modui.world_snapshot." + status), status])

    if calendar.status == "ok" and calendar.data_schema == 1:
        bridge.log("career_calendar: month=%d start_year=%d kind=%s" % [calendar.month, calendar.data.start_year, calendar.data.kind])

    var tech: Dictionary = bridge.world_snapshot("world_tech", "2d_v1")
    if tech.status == "ok" and tech.data_schema == 1:
        bridge.log("world_tech: %s available=%s origin=%s" % [tech.data.id, tech.data.available, tech.data.get("origin", {})])

    var opening: Dictionary = bridge.world_snapshot("opening")
    if opening.status == "ok" and opening.data_schema == 1:
        var home: String = opening.data.home_region_id
        _report_subject(bridge, "climate", home)
        _report_subject(bridge, "economy", home)
    _report_first(bridge, "insurance", "product_ids")
    _report_first(bridge, "building_preset", "ids")
    _report_first(bridge, "workstation", "model_ids")

func _report_first(bridge, domain: String, id_key: String):
    var snapshot: Dictionary = bridge.world_snapshot(domain)
    if snapshot.status != "ok" or snapshot.data_schema != 1:
        return
    var ids: PackedStringArray = snapshot.data.get(id_key, PackedStringArray())
    if not ids.is_empty():
        _report_subject(bridge, domain, ids[0])

func _report_subject(bridge, domain: String, id: String):
    var snapshot: Dictionary = bridge.world_snapshot(domain, id)
    if snapshot.status == "ok" and snapshot.data_schema == 1:
        bridge.log("%s/%s: %s @ %d" % [domain, id, snapshot.source, snapshot.month])
