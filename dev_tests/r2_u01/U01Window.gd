extends SceneTree

var language: String
var shots: String
var menu: Node
var game: Node
var fixture: Node

func _initialize() -> void:
	create_timer(90).timeout.connect(func(): quit(90))
	call_deferred("run")

func wait_for(base: Node, item: String) -> Node:
	for attempt in range(480):
		if is_instance_valid(base):
			var found = base.find_child(item, true, false)
			if found != null and (not found is CanvasItem or found.is_visible_in_tree()) and (not found is Window or found.visible):
				return found
		await process_frame
	push_error("U01 TIMEOUT " + item)
	return null

func pause(seconds: float) -> void:
	await create_timer(seconds).timeout

func capture(view: String, source: Node) -> void:
	if view not in ["06-development", "07-project-wizard", "14-project-technology", "15-project-budget"]:
		return
	var wanted = {"lzh": "06-development", "ar": "07-project-wizard", "ja": "15-project-budget", "meow_zh": "15-project-budget"}
	if view != wanted.get(language, "14-project-technology"):
		return
	await pause(0.24)
	await RenderingServer.frame_post_draw
	var image = root.get_texture().get_image()
	var file = shots.path_join(language + "-" + view + ".png")
	print("U01 SCREEN ", language, " ", view, " ", image.get_size(), " ", image.save_png(file))
	for label in source.find_children("*", "Label", true, false):
		if not label.is_visible_in_tree() or label.text.strip_edges().is_empty():
			continue
		var lines = label.get_line_count()
		var visible = label.get_visible_line_count()
		if visible < lines:
			print("U01 CLIP ", view, " ", label.name, " ", visible, "/", lines, " ", label.get_global_rect(), " ", label.text.replace("\n", " "))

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
		push_error("U01 MISSING METHOD " + method)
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
		push_error("U01 USER DIRECTORY NOT ISOLATED " + user_path)
		quit(2)
		return
	print("U01 USERDIR ", user_path)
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
	await capture("03-opening", game)
	if "经营" in shots:
		var year = opening.find_child("OpeningYear", true, false)
		var index = year.get_item_index(2000)
		year.select(index)
		year.item_selected.emit(index)
	opening.get_ok_button().pressed.emit()
	var founder = await wait_for(game, "FounderStart")
	if founder == null:
		quit(7)
		return
	await pause(1.5)
	await capture("04-founder", game)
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
	if "复验" in shots:
		fixture = load("res://dev_tests/r2_u01/U01Fixture.cs").new()
		root.add_child(fixture)
		fixture.U01Prepare(game)
	await panel("ShowDevCenterPanel", "06-development")
	if await press(game, "DevelopmentNewProject"):
		await capture("07-project-wizard", game)
		await press(game, "WizardPrimary")
		await capture("14-project-technology", game)
		if "对照" in shots:
			await baseline_wizard()
		elif "经营" in shots:
			await wizard_actions()
		await press(game, "WizardPrimary")
		await capture("15-project-budget", game)
		if "补充" in shots:
			print("U01 START BEFORE ", fixture.U01Values())
			await press(game, "WizardPrimary")
			await pause(0.3)
			print("U01 START AFTER ", fixture.U01Values())
	if "经营" in shots and language in ["zh", "en", "de", "ar"]:
		await close_panels()
		if "对照" in shots:
			await baseline_operations()
			quit()
			return
		if "补充" in shots:
			fixture.U01Delay()
			await action(fixture, "DelayMonths", "delay-preview")
			await close_panels()
			fixture.U01Followups()
			await action(fixture, "U01SystemPortTerms", "ports")
			await close_panels()
			fixture.U01Status()
			var audience = game.find_child("U01Audience", true, false)
			if audience is OptionButton:
				audience.select(4)
				audience.item_selected.emit(4)
				await action(fixture, "U01AdConfirm", "ad-audience")
			await close_panels()
			fixture.U01MediaStock()
			fixture.U01Price()
			await action(fixture, "U01ScrapPC", "stock-disposal")
			quit()
			return
		await operations()
	quit()

func shot_control(item: Control, view: String) -> void:
	var ancestor = item.get_parent()
	while ancestor != null:
		if ancestor is ScrollContainer:
			ancestor.ensure_control_visible(item)
		ancestor = ancestor.get_parent()
	await pause(0.35)
	await RenderingServer.frame_post_draw
	var img = root.get_texture().get_image()
	print("U01 SCREEN ", view, " ", img.get_size(), " ", img.save_png(shots.path_join(language + "-" + view + ".png")))

func action(fixture: Node, pattern: String, view: String) -> void:
	await pause(0.4)
	for node in game.find_children(pattern, "Control", true, false):
		if not node.is_visible_in_tree():
			continue
		await shot_control(node, view)
		if node is BaseButton and not node.disabled:
			print("U01 BEFORE ", view, " ", fixture.U01Values())
			node.pressed.emit()
			await process_frame
			print("U01 AFTER ", view, " ", fixture.U01Values())
		return
	print("U01 CONTROL UNAVAILABLE ", pattern)

func operations() -> void:
	if fixture == null:
		fixture = load("res://dev_tests/r2_u01/U01Fixture.cs").new()
		root.add_child(fixture)
		fixture.U01Prepare(game)
	fixture.U01Announce()
	fixture.U01Status()
	await action(fixture, "U01QA", "QA-report")
	await action(fixture, "U01Fix*", "QA-assignment")
	for label in game.find_children("*", "Label", true, false):
		if label.is_visible_in_tree() and "Horizon" in label.text:
			print("U01 PUBLIC WINDOW ", label.text.replace("\n", " / "))
			break
	await action(fixture, "U01Calendar", "release-calendar")
	for label in game.find_children("*", "Label", true, false):
		if label.is_visible_in_tree() and "Horizon" in label.text:
			await shot_control(label, "announced-games")
			var month = game.find_child("U01Calendar", true, false)
			month.value = 6
			print("U01 SUMMER WINDOW ", label.text.replace("\n", " / "))
			await shot_control(label, "summer-window")
			break
	var mix = game.find_child("U01Mix", true, false)
	if mix is OptionButton:
		mix.select(1)
		mix.item_selected.emit(1)
		game.find_child("U01Replenish", true, false).button_pressed = false
		await action(fixture, "U01SaveMix", "release-mix")
	await action(fixture, "U01OrderPC", "media-order")
	print("U01 RELEASE PREVIEW ", fixture.U01Values())
	await close_panels()
	fixture.U01Certification()
	await action(fixture, "U01Certify", "certification")
	fixture.U01Revise()
	await action(fixture, "U01Certify", "certification-revised")
	await close_panels()
	fixture.U01MediaStock()
	fixture.U01Price()
	var field = await wait_for(game, "ReleasePriceValue")
	if field is LineEdit:
		field.text = "12,50" if language == "de" else "12.50"
		field.text_changed.emit(field.text)
		await action(fixture, "ReleasePriceConfirm", "release-pricing")
		var after = game.find_child("ReleasePricingNext", true, false)
		if after is Control:
			await shot_control(after, "scheduled-price")
	await close_panels()
	fixture.U01Orders()
	await pause(0.5)
	var region = game.find_child("U01Region", true, false)
	if region is OptionButton:
		region.select(1)
		region.item_selected.emit(1)
	await action(fixture, "U01Translate", "localization-order")
	await action(fixture, "U01Audio", "audio-order")
	if "结算" in shots:
		await close_panels()
		print("U01 MONTH BEFORE ", fixture.U01Values())
		fixture.U01Settle()
		print("U01 MONTH AFTER ", fixture.U01Values())

func wizard_actions() -> void:
	for pattern in ["U01Sdk_PS1", "U01Sdk_U01OS", "U01Component_*"]:
		if pattern == "U01Component_*" and fixture != null:
			var node = game.find_child("WizardPrimary", true, false)
			while node != null and (node.get_script() == null or not node.get_script().resource_path.ends_with("NewGameWizard.cs")):
				node = node.get_parent()
			if node != null:
				fixture.U01ConfigureWizard(node)
				await process_frame
		var rows = game.find_children(pattern, "BaseButton", true, false)
		if rows.is_empty():
			print("U01 NO WIZARD ROW ", pattern)
			continue
		var row = rows[0]
		for option in rows:
			if not option.disabled:
				row = option
				break
		await shot_control(row, "sdk" if pattern == "U01Sdk_PS1" else ("os-sdk" if pattern == "U01Sdk_U01OS" else "middleware"))
		if fixture != null:
			print("U01 PREVIEW STATE ", fixture.U01Values())
		if row.disabled:
			print("U01 LOCKED ", row.text)
			continue
		print("U01 WIZARD BEFORE ", row.text)
		if row is CheckBox:
			row.button_pressed = not row.button_pressed
		else:
			row.pressed.emit()
		await process_frame
		if fixture != null:
			print("U01 PURCHASE STATE ", fixture.U01Values())
		if "补充" in shots and pattern == "U01Component_*":
			for toggle in game.find_children("*", "CheckButton", true, false):
				if toggle.is_visible_in_tree():
					toggle.button_pressed = true
					for label in toggle.get_parent().find_children("*", "Label", true, false):
						if label.is_visible_in_tree() and "→" in label.text and "(+" in label.text:
							await shot_control(label, "target-reach")
							break
					break
		var matches = game.find_children(pattern, "BaseButton", true, false)
		print("U01 WIZARD AFTER ", matches.size(), " selected=", matches.any(func(x): return x.button_pressed))
		for match_row in matches:
			if match_row.button_pressed:
				await shot_control(match_row, "middleware-selected")
				break

func baseline_wizard() -> void:
	for row in game.find_children("*", "CheckBox", true, false):
		if row.is_visible_in_tree() and ("PlayStation" in row.text or "Orion OS" in row.text):
			await shot_control(row, "base-os" if "Orion OS" in row.text else "base-sdk")

func visible_button(view: String) -> void:
	await pause(0.4)
	var candidates = game.find_children("*", "BaseButton", true, false)
	for i in range(candidates.size() - 1, -1, -1):
		var btn = candidates[i]
		if btn.is_visible_in_tree() and btn.get_parent() is Container and btn.text.length() > 0:
			await shot_control(btn, view)
			return

func baseline_operations() -> void:
	fixture.U01Announce()
	fixture.U01Status()
	await visible_button("base-project")
	await close_panels()
	fixture.U01Certification()
	await visible_button("base-certification")
	await close_panels()
	fixture.U01MediaStock()
	fixture.U01Price()
	var field = await wait_for(game, "ReleasePriceValue")
	if field is LineEdit:
		field.text = "12,50" if language == "de" else "12.50"
		field.text_changed.emit(field.text)
		await shot_control(field, "base-pricing")
	await close_panels()
	fixture.U01Orders()
	var order = await wait_for(game, "CommissionLocalization")
	if order is BaseButton:
		await shot_control(order, "base-commissions")
