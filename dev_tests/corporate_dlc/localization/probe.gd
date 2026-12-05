extends Node

var dlc_folder: String
var language := "en"


func get_lang() -> String:
	return language


func _ready() -> void:
	var external := OS.get_cmdline_user_args().has("external")
	var source := "res://DLC/company_governance"
	dlc_folder = OS.get_executable_path().get_base_dir().path_join("DLC/company_governance") if external else source
	if external and not FileAccess.get_file_as_string(source.path_join("locales/en.json")).contains("probe.decoy"):
		fail("External probe did not mount the decoy catalog")
		return
	var lib := dlc_folder.path_join("scripts/lib")
	var model_script := load(lib.path_join("group_model.gd")) as Script
	var desk_script := load(lib.path_join("group_desk.gd")) as Script
	if model_script == null or desk_script == null or not model_script.can_instantiate() or not desk_script.can_instantiate():
		fail("Cannot load DLC scripts from " + lib)
		return
	var model: RefCounted = model_script.new(self)
	if not model.has_method("get_locale"):
		fail("DLC model predates the shared reader: " + lib)
		return
	var locale: RefCounted = model.get_locale()
	var desk: RefCounted = desk_script.new(self, model, self)
	var guide: RefCounted = desk.guide
	var entry: Node = load(dlc_folder.path_join("scripts/company_governance.gd")).new()
	add_child(entry)
	entry.model = model
	var release := {"serial": 17, "plan": "indie", "month": 2, "score": 71, "sales": 200, "revenue": 3500}
	var studio := {"id": "1", "name": "Old Studio", "plan": "indie", "closed": false, "release_review": true,
		"cash": 0, "capital": 0, "dividends": 0, "fans": 0, "wages_due": 0, "profit": 0, "quarter_profit": 0,
		"lead": 0, "staff": 3, "mode": 0, "launches": 1, "project": {}, "releases": [release]}
	model.restore(JSON.stringify({"schema": 1, "studios": [studio]}))
	if model.save_blocked:
		fail("Could not restore the schema 1 release")
		return
	var legacy: Dictionary = model.find_studio("1").releases[0]
	var named := {"serial": 18, "title_en": "A {name} 100%", "title_zh": "100% 的{name}"}
	var partial := {"serial": 19, "title_zh": "旧作"}
	for lang: String in ["en", "zh", "en"]:
		language = lang
		var entries: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(dlc_folder.path_join("locales/%s.json" % lang)))
		for key: String in entries:
			if locale.text(key) != entries[key]:
				fail("Incorrect lookup: %s %s" % [lang, key])
				return
		if entry.translate("desk.title") != entries["desk.title"] or desk.t("desk.dismiss_guide") != entries["desk.dismiss_guide"]:
			fail("Wrong entry or desk text for " + lang)
			return
		var topic: Array = guide.topic(desk, 0)
		if topic != [entries["guide.charter.title"], entries["guide.charter.help"]] or guide.instruction(desk, "fund") != entries["guide.step.fund"]:
			fail("Wrong guide text for " + lang)
			return
		if guide.instruction(desk, "division_lead") != entries["notice.division_lead"]:
			fail("Dynamic notice routing failed")
			return
		var formatted: String = locale.text("appointment.quality") % [1.25, 3.0]
		var runway: String = locale.text("board.cash.runway").format({"cost": "900", "months": 4})
		if model.get_locale() != locale:
			fail("Model created a second reader")
			return
		var template: String = entries["work.fallback_title"]
		if model.market_catalog(-1)[0].title != template % 17 or model.title_of(named) != named["title_" + lang]:
			fail("Wrong legacy or stored title in " + lang)
			return
		if model.title_of(partial) != partial.title_zh:
			fail("Wrong title for a partially named legacy release in " + lang)
			return
		if not formatted.contains("1.25") or not formatted.contains("+3.0%") or not runway.contains("900") or not runway.contains("4"):
			fail("Cannot format DLC text for " + lang)
			return
	var custom := {"serial": 20, "title_zh": "我的 {1}%", "title_en": "My {0}%", "title_es_419": "Mi obra {1}%"}
	for lang: String in ["zh_TW", "es_ES", "es_419", "pt_PT", "pt_BR", "ko", "tr", "ja", "de"]:
		language = lang
		var expected: String = custom.title_zh if lang == "zh_TW" else custom.get("title_" + lang, custom.title_en)
		if model.title_of(custom) != expected or model.title_of(partial) != partial.title_zh:
			fail("Stored title changed for " + lang)
			return
	if legacy != release or partial.has("title_en"):
		fail("Displaying a fallback modified a legacy record")
		return
	print("GROUP LOCALIZATION PROBE PASS " + dlc_folder)
	get_tree().quit()


func fail(message: String) -> void:
	push_error(message)
	get_tree().quit(1)
