extends SceneTree

var language: String
var shots: String
var menu: Node
var game: Node

func _initialize() -> void:
	create_timer(240).timeout.connect(func(): quit(8))
	call_deferred("run")

func wait_for(base: Node, item: String) -> Node:
	for attempt in range(1600):
		if is_instance_valid(base):
			var found = base.find_child(item, true, false)
			if found != null and (not found is CanvasItem or found.is_visible_in_tree()) and (not found is Window or found.visible):
				return found
		await process_frame
	push_error("U07 TIMEOUT " + item)
	return null

func pause(seconds: float) -> void:
	await create_timer(seconds).timeout

func capture(view: String, source: Node) -> void:
	await pause(0.24)
	await RenderingServer.frame_post_draw
	var image = root.get_texture().get_image()
	if image.get_size() != Vector2i(1280, 720):
		push_error("U07 invalid capture size " + str(image.get_size()))
		quit(9)
		return
	var file = shots.path_join(language + "-" + view + ".png")
	print("U07 SCREEN ", language, " ", view, " ", image.get_size(), " ", image.save_png(file))
	for label in source.find_children("*", "Label", true, false):
		if not label.is_visible_in_tree() or label.text.strip_edges().is_empty():
			continue
		var lines = label.get_line_count()
		var visible = label.get_visible_line_count()
		if visible < lines:
			print("U07 CLIP ", view, " ", label.name, " ", visible, "/", lines, " ", label.get_global_rect(), " ", label.text.replace("\n", " "))

func press(base: Node, name: String) -> bool:
	var button = await wait_for(base, name)
	if not button is BaseButton:
		return false
	button.pressed.emit()
	return true

func close_panels() -> void:
	for node in game.find_children("*", "Panel", true, false):
		if node.has_method("ShowOrRestore") and node.is_visible_in_tree():
			node.hide()
	await process_frame

func panel(method: String, view: String) -> bool:
	if not game.has_method(method):
		push_error("U07 MISSING METHOD " + method)
		return false
	game.call(method)
	await capture(view, game)
	return true

func run() -> void:
	var args = OS.get_cmdline_user_args()
	if args.size() != 4:
		quit(2)
		return
	language = args[0]
	shots = args[1]
	var user_path = OS.get_user_data_dir().replace("\\", "/")
	if not user_path.to_lower().begins_with(args[2].replace("\\", "/").to_lower() + "/"):
		push_error("U07 USER DIRECTORY NOT ISOLATED " + user_path)
		quit(2)
		return
	print("U07 USERDIR ", user_path)
	var settings = FileAccess.open("user://settings_dev.json", FileAccess.WRITE)
	settings.store_string(JSON.stringify({"Language": int(args[3]), "DisplayMode": 0, "Resolution": 4, "UIScale": 1, "WindowGuidesEnabled": false, "SoundEnabled": false, "MusicEnabled": false}))
	settings.close()
	change_scene_to_file("res://scenes/menu.tscn")
	await pause(1.4)
	menu = current_scene
	if menu == null:
		quit(3)
		return
	await capture("01-menu", menu)
	if not await press(menu, "Settings"):
		quit(4)
		return
	await capture("02-settings", menu)
	menu.call("CloseTopPanel")
	if not await press(menu, "Play"):
		quit(5)
		return
	await pause(0.5)
	for i in range(300):
		if current_scene != menu and current_scene != null:
			break
		await process_frame
	game = current_scene
	var opening = await wait_for(game, "CareerOpening")
	if opening == null:
		quit(6)
		return
	opening.get_ok_button().pressed.emit()
	var founder = await wait_for(game, "FounderStart")
	if founder == null:
		quit(7)
		return
	await pause(1.5)
	founder.pressed.emit()
	await process_frame
	var confirm = game.find_child("FounderUnusedPointsConfirm", true, false)
	if confirm is ConfirmationDialog and confirm.visible:
		confirm.get_ok_button().pressed.emit()
	var guide = await wait_for(game, "DeclineTutorial")
	if guide != null:
		guide.pressed.emit()
	await pause(0.5)
	game.call("SetStudioClockPaused", true)
	await capture("05-office", game)
	var notice = game.find_child("NoticeHeading", true, false)
	if notice != null: print("U07 NOTICE ", notice.size, " ", notice.get_visible_line_count(), "/", notice.get_line_count())
	game.call("ShowIndustryStaffCapacity")
	await pause(0.4)
	var construction: BaseButton
	for name in ["CampusGarageConstruction", "CampusBuyVacantLand", "OpenOfficePlan"]:
		for node in game.find_children(name, "BaseButton", true, false):
			if node.is_visible_in_tree():
				construction = node
				break
		if construction != null:
			break
	if construction != null:
		construction.pressed.emit()
		await pause(0.4)
		var capacity = game.find_child("StudioExpansionWindow", true, false)
		if capacity != null:
			capacity.hide()
		for shade in game.find_children("*", "ColorRect", true, false):
			if shade.visible and shade.size.x >= 1100 and shade.color.a > 0 and shade.color.a < 1: shade.hide()
		await capture("11-construction-desk", game)
		var overlay = game.find_child("CampusBuildOverlay", true, false)
		if overlay != null:
			var leave = overlay.find_child("Exit", true, false)
			if leave is BaseButton: leave.pressed.emit()
		if game.has_method("CloseOfficeBuilder"):
			game.call("CloseOfficeBuilder")
	else:
		push_error("U07 CONSTRUCTION BUTTON NOT AVAILABLE")
	await close_panels()
	game.call("ShowBusinessHub")
	await pause(0.4)
	var settlement_text := "下月开始，结算软件应收款" if language == "zh" else "Next month begins and software receipts settle"
	for label in game.find_children("*", "Label", true, false):
		if label.is_visible_in_tree() and (label.name == "U07CalendarEvents" or settlement_text in label.text or "32" in label.text and "    " in label.text):
			print("U07 CALENDAR ", label.text)
			var parent = label.get_parent()
			while parent != null and not parent is ScrollContainer:
				parent = parent.get_parent()
			if parent is ScrollContainer:
				parent.ensure_control_visible(label)
			await capture("13-business-calendar", game)
			break
	if not ("候选版" in shots or "改前" in shots):
		var cls = load("res://dev_tests/r2_u07/U07Fixture.cs")
		if cls != null and cls.can_instantiate():
			await feature_windows(cls.new())
	print("U07 COMPLETE ", language)
	quit()

func reveal(control: Control) -> void:
	await process_frame
	await process_frame
	var parent = control.get_parent()
	while parent != null:
		if parent is ScrollContainer:
			parent.ensure_control_visible(control)
			parent.scroll_vertical += roundi(control.global_position.y - parent.global_position.y - parent.size.y + control.size.y + 16)
		parent = parent.get_parent()
	await pause(0.24)

func choose(option: OptionButton, index: int) -> void:
	option.select(index)
	option.item_selected.emit(index)

func feature_windows(fixture: Node) -> void:
	root.add_child(fixture)
	fixture.U07Prepare(game)
	game.call("QuickSave")
	await close_panels()
	game.call("OpenTalentHrDesk")
	await pause(0.35)
	var mode = game.find_child("U07LeanMode", true, false)
	if mode != null: choose(mode, 2)
	await capture("20-management", game)
	if mode != null:
		print("U07 BEFORE LEAN ", fixture.U07ReadState())
		await press(game, "U07LeanApply")
		await process_frame
		for dialog in game.find_children("*", "ConfirmationDialog", true, false):
			if dialog.visible: dialog.confirmed.emit(); dialog.hide()
		await pause(0.3)
		print("U07 AFTER LEAN ", fixture.U07ReadState())
	await close_panels()
	fixture.U07OpenTraining()
	await pause(0.25)
	await capture("21-training", game)
	var training = game.find_child("U07TrainingApply", true, false)
	if training != null:
		print("U07 BEFORE TRAINING ", fixture.U07ReadState())
		training.pressed.emit()
		print("U07 AFTER TRAINING ", fixture.U07ReadState())
	await close_panels()
	game.call("ShowProjectPanel")
	await pause(0.35)
	var toggle = game.find_child("U07PlanFold", true, false)
	if toggle != null:
		toggle.button_pressed = true
		game.find_child("U07PlanEnable", true, false).button_pressed = true
		game.find_child("U07Date", true, false).value = 5
		game.find_child("U07Priority", true, false).value = 3
		await reveal(game.find_child("U07PlanApply", true, false))
	await capture("22-game-target", game)
	if toggle != null:
		print("U07 BEFORE PLAN ", fixture.U07ReadState())
		await press(game, "U07PlanApply")
		print("U07 AFTER PLAN ", fixture.U07ReadState())
	await close_panels()
	game.call("ShowAutomationDesk")
	await pause(0.4)
	var fold = game.find_child("U07ProductFold", true, false)
	if fold != null:
		fold.get_parent().get_child(fold.get_index()-1).button_pressed = true
		await pause(0.3)
		game.find_child("U07StaffAuto", true, false).button_pressed = false
		game.find_child("U07StaffCount", true, false).value = 3
		await reveal(game.find_child("U07StaffApply", true, false))
	await capture("23-staffing", game)
	if fold != null:
		print("U07 BEFORE STAFFING ", fixture.U07ReadState())
		await press(game, "U07StaffApply")
		await pause(0.25)
		print("U07 AFTER STAFFING ", fixture.U07ReadState())
		var person = game.find_child("U07Trainee", true, false)
		for i in person.item_count:
			if person.get_item_text(i) == "Atlas 06": choose(person, i)
		var role = game.find_child("U07Role", true, false)
		var rotate = game.find_child("U07Rotate", true, false)
		for i in role.item_count:
			choose(role, i)
			if not rotate.disabled: break
		await reveal(rotate)
		await capture("24-rotation", game)
		print("U07 ROTATION enabled=", not rotate.disabled)
		if not rotate.disabled: rotate.pressed.emit()
		await pause(0.25)
		print("U07 AFTER ROTATION ", fixture.U07ReadState())
	await close_panels()
	fixture.U07Fault()
	await pause(0.25)
	await capture("26-clock-checkpoint", game)
	game.call("TogglePauseMenu")
	await pause(0.35)
	await capture("25-checkpoint", game)
	var retry = game.find_child("U07Retry", true, false)
	if retry != null and not retry.disabled:
		retry.pressed.emit()
		await pause(1.5)
		print("U07 AFTER RETRY ", fixture.U07ReadState())
	fixture.U07VerifyRotation()
