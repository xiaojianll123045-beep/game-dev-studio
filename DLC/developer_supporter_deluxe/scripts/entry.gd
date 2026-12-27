extends Node

# The visual-only loader injects the installed package root when available.
var dlc_folder: String = ""


const DELUXE := "supporter_deluxe:"
const CAT_SHOW := DELUXE + "show_cat"
const CAT_COAT := DELUXE + "cat_coat"
const CAR_STYLE := DELUXE + "vehicle_style"
const LANDMARK_SHOW := DELUXE + "show_landmark"
const CAT_CONTROLLER_META := &"supporter_deluxe_cat_controller"
const CAT_CLEARANCE := 0.46


func OnLoad(_game, bridge) -> void:
	if bridge == null:
		return
	var scripts := _scripts_dir()
	register_basic_bundle(bridge, _basic_art_dir(scripts))
	_register_deluxe_bundle(bridge, scripts)
	bridge.visual_refresh()


func _basic_art_dir(scripts: String) -> String:
	var bundled := scripts.path_join("basic_art")
	var sibling := scripts.get_base_dir().get_base_dir().path_join("developer_supporter_basic/scripts/art")
	# Take all files from one source; never mix versions from a partial install.
	for file in BASIC_ART_FILES:
		var path := bundled.path_join(file)
		if not FileAccess.file_exists(path) and not ResourceLoader.exists(path):
			return sibling
	return bundled


func _register_deluxe_bundle(bridge, scripts: String) -> void:
	_register_toggle(bridge, CAT_SHOW, "supporter.cat.show", 50)
	_register_enum(bridge, CAT_COAT, "supporter.cat.skin", "orange", [
		_option("orange", "supporter.cat.orange"),
		_option("calico", "supporter.cat.calico"),
		_option("black", "supporter.cat.black"),
	], 51)
	_register_enum(bridge, CAR_STYLE, "supporter.vehicle.style", "classic_sports_car", [
		_option("off", "visual.off"),
		_option("retro_van", "supporter.vehicle.retro_van"),
		_option("classic_sports_car", "supporter.vehicle.classic_sports_car"),
	], 60)
	_register_toggle(bridge, LANDMARK_SHOW, "supporter.landmark.show", 70)

	var art_dir := scripts.path_join("art")
	_register_cat(bridge, art_dir, scripts.path_join("pet"))
	var van = _load_art(art_dir, "retro_van.gd")
	var sports_car = _load_art(art_dir, "classic_sports_car.gd")
	if van != null:
		var van_factory := func(ctx: Dictionary) -> Node3D:
			return van.build_node(ctx) if _pref(ctx, bridge, CAR_STYLE, "classic_sports_car") == "retro_van" else null
		bridge.visual_register_static(DELUXE + "vehicle_van", ["garage_driveway", "campus_driveway"],
			van.visual_bounds(), van_factory)
	if sports_car != null:
		var car_factory := func(ctx: Dictionary) -> Node3D:
			return sports_car.build_node(ctx) if _pref(ctx, bridge, CAR_STYLE, "classic_sports_car") == "classic_sports_car" else null
		bridge.visual_register_static(DELUXE + "vehicle", ["garage_driveway", "campus_driveway"],
			sports_car.visual_bounds(), car_factory)

	var landmark = _load_art(art_dir, "golden_controller.gd")
	if landmark != null:
		var landmark_factory := func(ctx: Dictionary) -> Node3D:
			if not bool(_pref(ctx, bridge, LANDMARK_SHOW, true)):
				return null
			var statue: Node3D = landmark.build_node(ctx)
			if statue != null:
				statue.set_meta(&"visual_label", bridge.visual_text("supporter.landmark.golden_controller"))
			return statue
		bridge.visual_register_static(DELUXE + "golden_controller", ["campus_plaza_landmark"],
			landmark.visual_bounds(), landmark_factory)


func _cat_coat(ctx: Dictionary, bridge) -> String:
	var coat := str(_pref(ctx, bridge, CAT_COAT, "orange"))
	if coat == "calico" or coat == "black":
		return coat
	return "orange"


func _register_cat(bridge, art_dir: String, pet_dir: String) -> void:
	var rig = _load_art(art_dir, "cat_rig.gd")
	var fsm_script = _load_art(pet_dir, "cat_fsm.gd")
	if rig == null or fsm_script == null:
		return
	var factory := func(ctx: Dictionary) -> Node3D:
		var coat := _cat_coat(ctx, bridge)
		var cat: Node3D = rig.build_cat(coat)
		if cat == null:
			return null
		var fsm = fsm_script.new(rig, coat)
		cat.set_meta(CAT_CONTROLLER_META, fsm)
		cat.set_meta(&"visual_label", bridge.visual_text("supporter.cat.name"))
		# Only show the rig once the first tick has found a safe floor position.
		cat.hide()
		return cat
	var tick := func(cat: Node3D, delta: float, ctx: Dictionary) -> void:
		var fsm = cat.get_meta(CAT_CONTROLLER_META)
		if not bool(_pref(ctx, bridge, CAT_SHOW, true)):
			cat.hide()
			return
		var anchor: String = ctx.get("anchor_tag", "")
		var region: Dictionary = bridge.visual_walk_region(anchor, CAT_CLEARANCE)
		fsm.advance(cat, delta, anchor, region, _cat_coat(ctx, bridge))
	bridge.visual_register_actor(DELUXE + "cat", ["garage_pet_floor", "campus_pet_floor"],
		rig.MOTION_BOUNDS, factory, tick)


# Standalone packaging fallback: same IDs and rules as the Basic entry.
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
const BASIC_ART_FILES := ["trophy.gd", "crt_display.gd", "coffee_machine.gd", "plaque.gd", "founder_outfit.gd"]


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
