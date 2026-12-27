extends "res://dev_tests/r2_u07/U07Window.gd"

func run() -> void:
	var args = OS.get_cmdline_user_args()
	language = args[0]
	shots = args[1]
	if not OS.get_user_data_dir().replace("\\", "/").begins_with(args[2].replace("\\", "/") + "/"):
		quit(2)
		return
	change_scene_to_file("res://scenes/menu.tscn")
	await pause(1.6)
	menu = current_scene
	await press(menu, "Resume")
	await pause(4)
	game = current_scene
	if not game.has_method("OpenTalentHrDesk"):
		push_error("U07 baseline resume failed")
		quit(3)
		return
	game.call("SetStudioClockPaused", true)
	game.call("OpenTalentHrDesk")
	await capture("20-management", game)
	await close_panels()
	game.call("ShowAllEmployeesPanel")
	await pause(0.5)
	for row in game.find_children("*", "PanelContainer", true, false):
		if row.is_visible_in_tree() and row.get_meta("_empId", -1) == 7001:
			var click = InputEventMouseButton.new()
			click.button_index = MOUSE_BUTTON_RIGHT
			click.pressed = true
			row.gui_input.emit(click)
			await process_frame
			var popup = game.find_child("_ctxMenu", true, false)
			if popup != null:
				popup.id_pressed.emit(4)
				await capture("21-training", game)
			break
	await close_panels()
	game.call("ShowProjectPanel")
	await capture("22-game-target", game)
	await close_panels()
	game.call("ShowAutomationDesk")
	await pause(0.4)
	var toggles = []
	for b in game.find_children("*", "Button", true, false):
		if b.is_visible_in_tree() and b.get_class() == "Button" and b.toggle_mode: toggles.append(b)
	if toggles.size() >= 2:
		toggles[1].button_pressed = true
		await reveal(toggles[1])
	await capture("23-staffing-and-rotation", game)
	await close_panels()
	game.call("TogglePauseMenu")
	await capture("25-pause", game)
	print("U07 BEFORE COMPLETE ", language)
	quit()
