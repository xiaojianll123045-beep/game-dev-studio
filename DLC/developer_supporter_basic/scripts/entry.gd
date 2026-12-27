extends Node

# The visual-only loader injects the installed package root when available.
var dlc_folder: String = ""


func OnLoad(_game, bridge) -> void:
	if bridge == null:
		return
	register_basic_bundle(bridge, _scripts_dir().path_join("art"))
	bridge.visual_refresh()


const GROUP_KEY := "supporter.visuals.title"
const NOTE_KEY := "supporter.visuals.note"


func _register_enum(bridge, id: String, label_key: String, initial: String, options: Array, order: int) -> void:
	bridge.visual_register_preference(id, {
		"group_key": GROUP_KEY, "label_key": label_key, "note_key": NOTE_KEY,
		"kind": "enum", "default": initial, "options": options, "order": order,
	})


func _register_toggle(bridge, id: String, label_key: String, order: int) -> void:
	bridge.visual_register_preference(id, {
		"group_key": GROUP_KEY, "label_key": label_key, "note_key": NOTE_KEY,
		"kind": "bool", "default": true, "options": [], "order": order,
	})


func _option(id: String, label_key: String) -> Dictionary:
	return {"id": id, "label_key": label_key}


func _pref(ctx: Dictionary, bridge, id: String, fallback: Variant) -> Variant:
	var prefs: Dictionary = ctx.get("pref", {})
	var value: Variant = prefs.get(id)
	if value == null:
		value = bridge.visual_preference(id)
	return fallback if value == null else value


func _scripts_dir() -> String:
	if not dlc_folder.is_empty():
		return dlc_folder.path_join("scripts")
	return get_script().resource_path.get_base_dir()


func _load_art(art_dir: String, file: String) -> GDScript:
	var path := art_dir.path_join(file)
	if not FileAccess.file_exists(path) and not ResourceLoader.exists(path):
		push_warning("Supporter visual asset missing: " + path)
		return null
	return load(path) as GDScript


const BASIC := "supporter_basic:"
const GARAGE_DISPLAY := BASIC + "garage_display"
const OUTFIT_PLAID := BASIC + "outfit_plaid"
const OUTFIT_GOLD := BASIC + "outfit_gold_suit"
const PLAQUE_TOGGLE := BASIC + "show_plaque"
const BADGE_TOGGLE := BASIC + "show_badge"


func register_basic_bundle(bridge, art_dir) -> void:
	_register_enum(bridge, GARAGE_DISPLAY, "supporter.display.garage", "trophy", [
		_option("off", "visual.off"),
		_option("trophy", "supporter.decor.trophy"),
		_option("crt_display", "supporter.decor.crt_display"),
		_option("coffee_machine", "supporter.decor.coffee_machine"),
	], 10)
	_register_decoration(bridge, art_dir, "trophy", "trophy.gd", "a", "supporter.display.show_trophy", 20)
	_register_decoration(bridge, art_dir, "crt_display", "crt_display.gd", "b", "supporter.display.show_crt", 21)
	_register_decoration(bridge, art_dir, "coffee_machine", "coffee_machine.gd", "c", "supporter.display.show_coffee", 22)
	_register_enum(bridge, BASIC + "founder_outfit", "supporter.founder.outfit", OUTFIT_GOLD, [
		_option("default", "visual.default"),
		_option(OUTFIT_PLAID, "supporter.founder.plaid"),
		_option(OUTFIT_GOLD, "supporter.founder.gold_suit"),
	], 30)
	_register_toggle(bridge, PLAQUE_TOGGLE, "supporter.company.show_plaque", 40)
	_register_toggle(bridge, BADGE_TOGGLE, "supporter.badge.show", 41)

	var outfit = _load_art(art_dir, "founder_outfit.gd")
	if outfit != null:
		bridge.visual_register_avatar_skin(OUTFIT_PLAID, "founder", "supporter.founder.plaid", outfit.get_plaid_descriptor())
		bridge.visual_register_avatar_skin(OUTFIT_GOLD, "founder", "supporter.founder.gold_suit", outfit.get_gold_suit_descriptor())

	var plaque = _load_art(art_dir, "plaque.gd")
	if plaque != null:
		var plaque_factory := func(ctx: Dictionary) -> Node3D:
			if not bool(_pref(ctx, bridge, PLAQUE_TOGGLE, true)):
				return null
			var node: Node3D = plaque.build_node(ctx)
			if node != null:
				node.set_meta(&"visual_label", bridge.visual_text("supporter.company.plaque"))
			return node
		bridge.visual_register_static(BASIC + "plaque_prop", ["garage_plaque", "campus_plaque"], plaque.visual_bounds(), plaque_factory)

	_register_presentation(bridge, "badge", ["menu_corner", "company_profile", "company_card"],
		"badge", "supporter.badge.label", BADGE_TOGGLE, 10)
	_register_presentation(bridge, "plaque", ["company_profile", "company_card"],
		"plaque", "supporter.company.plaque", PLAQUE_TOGGLE, 20)
	_register_presentation(bridge, "thanks_menu", ["menu_thanks"], "thanks", "supporter.thanks.menu", "", 30)
	_register_presentation(bridge, "thanks_credits", ["credits_thanks"], "thanks", "supporter.thanks.credits", "", 31)


func _register_decoration(bridge, art_dir: String, choice: String, file: String, slot: String, label_key: String, order: int) -> void:
	var garage_tag := "garage_keepsake_" + slot
	var campus_tag := "campus_keepsake_" + slot
	var toggle := BASIC + "campus_show_" + choice
	_register_toggle(bridge, toggle, label_key, order)
	var art = _load_art(art_dir, file)
	if art == null:
		return
	var factory := func(ctx: Dictionary) -> Node3D:
		var anchor: String = ctx.get("anchor_tag", "")
		if anchor == garage_tag and _pref(ctx, bridge, GARAGE_DISPLAY, "trophy") == choice:
			return art.build_node(ctx)
		if anchor == campus_tag and bool(_pref(ctx, bridge, toggle, true)):
			return art.build_node(ctx)
		return null
	bridge.visual_register_static(BASIC + "decor_" + choice, [garage_tag, campus_tag], art.visual_bounds(), factory)


func _register_presentation(bridge, id: String, surfaces: Array, kind: String, label_key: String, toggle: String, order: int) -> void:
	bridge.visual_register_presentation(BASIC + id, surfaces, {
		"kind": kind, "label_key": label_key, "sublabel_key": "",
		"accent_color": Color("e7b855"), "pref_toggle_id": toggle, "order": order,
	})
