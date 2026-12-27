extends SceneTree

var language: String
var shots: String
var menu: Node
var game: Node

func _initialize() -> void:
	call_deferred("run")
	create_timer(140).timeout.connect(func(): quit(2))

func wait_for(base: Node, item: String) -> Node:
	for attempt in range(480):
		if is_instance_valid(base):
			var found = base.find_child(item, true, false)
			if found != null and (not found is CanvasItem or found.is_visible_in_tree()) and (not found is Window or found.visible):
				return found
		await process_frame
	push_error("U08 TIMEOUT " + item)
	return null

func pause(seconds: float) -> void:
	await create_timer(seconds).timeout

func capture(view: String, source: Node) -> void:
	await pause(0.24)
	await RenderingServer.frame_post_draw
	var image = root.get_texture().get_image()
	var file = shots.path_join(language + "-" + view + ".png")
	print("U08 SCREEN ", language, " ", view, " ", image.get_size(), " ", image.save_png(file))
	for label in source.find_children("*", "Label", true, false):
		if not label.is_visible_in_tree() or label.text.strip_edges().is_empty():
			continue
		var lines = label.get_line_count()
		var visible = label.get_visible_line_count()
		if visible < lines:
			print("U08 CLIP ", view, " ", label.name, " ", visible, "/", lines, " ", label.get_global_rect(), " ", label.text.replace("\n", " "))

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
		push_error("U08 MISSING METHOD " + method)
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
		push_error("U08 USER DIRECTORY NOT ISOLATED " + user_path)
		quit(2)
		return
	print("U08 USERDIR ", user_path)
	var settings = FileAccess.open("user://settings_dev.json", FileAccess.WRITE)
	settings.store_string(JSON.stringify({"Language": int(args[3]), "DisplayMode": 0, "Resolution": 4, "UIScale": 1, "WindowGuidesEnabled": false, "SoundEnabled": false, "MusicEnabled": false}))
	settings.close()
	change_scene_to_file("res://scenes/menu.tscn")
	await pause(1.4)
	menu = current_scene
	if menu == null:
		quit(3)
		return
	if not await press(menu, "Settings"):
		quit(4)
		return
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
	await panel("ShowFinancePanel", "财务-改前")
	await close_panels()
	await panel("ShowServerPanel", "服务器-改前")
	await close_panels()
	game.call("ShowEmpireDesk", "legal", 0)
	await capture("法务-改前", game)
	await close_panels()
	game.call("ShowEmpireDesk", "world", 0)
	await capture("资本-改前", game)
	quit()
