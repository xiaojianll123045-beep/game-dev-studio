extends SceneTree
## Drives the real menu, opening and founder controls against an existing Debug DLL.

func require(condition: bool, label: String) -> bool:
	if not condition:
		printerr("LATE_OPENING FAIL ", label)
		quit(1)
	return condition

func find_named(id: String) -> Node:
	return root.find_child(id, true, false)

func wait_node(id: String, timeout_ms: int = 60000) -> Node:
	var until := Time.get_ticks_msec() + timeout_ms
	while Time.get_ticks_msec() < until:
		var candidate := find_named(id)
		if is_instance_valid(candidate) and not candidate.is_queued_for_deletion():
			return candidate
		await process_frame
	require(false, "timed out waiting for " + id)
	return null

func seed_fixture(seed: String) -> bool:
	# Match the production WAC1 default seed header and compressed JSON payload.
	# Only a seed is written, so the cold profile still has no cached opening or checkpoint.
	const PATH := "user://world_annual_cache/default-seed.wac"
	if FileAccess.file_exists(PATH):
		return true
	var header := JSON.stringify({"CacheVersion": 1, "GameVersion": "default-seed", "WorldSeed": 0, "NumericFingerprint": "seed", "ModFingerprint": "seed"}).to_utf8_buffer()
	var payload := seed.to_utf8_buffer().compress(FileAccess.COMPRESSION_GZIP)
	var hash_context := HashingContext.new()
	hash_context.start(HashingContext.HASH_SHA256)
	hash_context.update(payload)
	var error := DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path("user://world_annual_cache"))
	if error != OK:
		return false
	var file := FileAccess.open(PATH, FileAccess.WRITE)
	if file == null:
		return false
	file.store_32(0x31434157)
	file.store_32(header.size())
	file.store_buffer(header)
	file.store_buffer(hash_context.finish())
	file.store_buffer(payload)
	file.close()
	return true

func _initialize() -> void:
	call_deferred("run")

func run() -> void:
	var args := OS.get_cmdline_user_args()
	if not require(args.size() == 3 and args[0] in ["free", "historical"] and args[1].is_valid_int() and args[2].is_valid_int(), "expected MODE YEAR SEED"):
		return
	var profile := OS.get_environment("APPDATA").replace(String.chr(92), "/").trim_suffix("/")
	var allowed := ProjectSettings.globalize_path("res://.godot/late-opening-qa/").replace(String.chr(92), "/")
	if not require(OS.get_environment("GDT_QA_NO_STEAM") == "1" and profile.begins_with(allowed) and OS.get_user_data_dir().begins_with(profile + "/"), "unexpected user profile: " + OS.get_user_data_dir()):
		return
	if not require(seed_fixture(args[2]), "cannot initialize QA seed fixture"):
		return
	var year := int(args[1])
	var start := Time.get_ticks_msec()
	if not require(change_scene_to_file("res://scenes/menu.tscn") == OK, "menu scene"):
		return
	var menu := await wait_node("StudioMenu")
	if menu == null:
		return
	print("LATE_OPENING MENU ms=", Time.get_ticks_msec() - start)
	# This is the same entry point used by the new-game shortcut.
	current_scene.call("CreateAndOpenStudio")
	var simulation := (await wait_node("SimulationModeDialog")) as ConfirmationDialog
	if simulation == null:
		return
	var mode := simulation.find_child("SimulationMode", true, false) as OptionButton
	mode.select(1 if args[0] == "historical" else 0)
	start = Time.get_ticks_msec()
	simulation.confirmed.emit()
	var opening := (await wait_node("CareerOpening")) as ConfirmationDialog
	if opening == null:
		return
	print("LATE_OPENING FORM ms=", Time.get_ticks_msec() - start)
	var picker := opening.find_child("OpeningYear", true, false) as OptionButton
	var newest := 0
	for index in range(picker.item_count):
		if not picker.is_item_disabled(index):
			newest = maxi(newest, picker.get_item_id(index))
	var selected := picker.get_item_index(year)
	if not require(selected >= 0 and not picker.is_item_disabled(selected), "year available"):
		return
	start = Time.get_ticks_msec()
	picker.select(selected)
	picker.item_selected.emit(selected)
	print("LATE_OPENING PREVIEW year=", year, " max_year=", newest, " ms=", Time.get_ticks_msec() - start)
	if not require(not opening.get_ok_button().disabled, "year/economy accepted"):
		return

	start = Time.get_ticks_msec()
	opening.confirmed.emit()
	var market := -1
	var last_stage := ""
	var founder: Control
	while Time.get_ticks_msec() - start < 480000:
		var stage := find_named("AnnualStage") as Label
		if is_instance_valid(stage) and stage.text != last_stage:
			last_stage = stage.text
			var elapsed := Time.get_ticks_msec() - start
			if last_stage in ["Preparing the market…", "正在初始化市场…"]:
				market = elapsed
			print("LATE_OPENING STAGE ms=", elapsed, " text=", last_stage)
		founder = find_named("FounderCreation") as Control
		if is_instance_valid(founder) and not is_instance_valid(find_named("CareerOpening")):
			break
		await process_frame
	var founder_ms := Time.get_ticks_msec() - start
	if not require(is_instance_valid(founder) and not is_instance_valid(find_named("CareerOpening")), "founder page entered"):
		return
	print("LATE_OPENING FOUNDER mode=", args[0], " year=", year, " market_ms=", market, " total_ms=", founder_ms, " handoff_ms=", founder_ms - market if market >= 0 else -1)

	await process_frame
	var button := founder.find_child("FounderStart", true, false) as Button
	start = Time.get_ticks_msec()
	button.pressed.emit()
	var confirm := find_named("FounderUnusedPointsConfirm") as ConfirmationDialog
	if is_instance_valid(confirm) and confirm.visible:
		confirm.hide()
		confirm.confirmed.emit()
	last_stage = ""
	while Time.get_ticks_msec() - start < 240000:
		var stage := find_named("AnnualStage") as Label
		if is_instance_valid(stage) and stage.text != last_stage:
			last_stage = stage.text
			print("LATE_OPENING DESKTOP_STAGE ms=", Time.get_ticks_msec() - start, " text=", last_stage)
		if not is_instance_valid(find_named("WorldAnnualProgress")) and not is_instance_valid(founder):
			print("LATE_OPENING DESKTOP mode=", args[0], " year=", year, " ms=", Time.get_ticks_msec() - start)
			if OS.get_environment("GDT_QA_OPENING_LANGUAGES") == "1":
				var probe_script := load("res://dev_tests/atlas_year/LateOpeningLanguageProbe.cs")
				if not require(probe_script != null and probe_script.can_instantiate(), "compiled language probe available"):
					return
				var probe: Node = probe_script.new()
				root.add_child(probe)
				if not require(probe.call("RunProbe", year, args[2]), "live language diagnostics"):
					return
			if OS.get_environment("GDT_QA_OPENING_WIZARD_FIX") == "1":
				var test_script := load("res://dev_tests/atlas_year/OpeningWizardRegression.cs")
				if not require(test_script != null and test_script.can_instantiate(), "compiled wizard regression available"):
					return
				var test: Node = test_script.new()
				root.add_child(test)
				test.call_deferred("StartProbe", year, args[2], args[0])
				if not require(await Signal(test, "Finished"), "wizard regression"):
					return
			print("LATE_OPENING PASS ", " ".join(args))
			quit(0)
			return
		await process_frame
	require(false, "desktop did not complete")
