extends SceneTree

var language: String
var shots: String
var menu: Node
var game: Node

func _initialize() -> void:
	call_deferred("run")
	create_timer(210).timeout.connect(func(): quit(8))

func wait_for(base: Node, item: String) -> Node:
	for attempt in range(480):
		if is_instance_valid(base):
			var found = base.find_child(item, true, false)
			if found != null and (not found is CanvasItem or found.is_visible_in_tree()) and (not found is Window or found.visible):
				return found
		await process_frame
	push_error("U04 TIMEOUT " + item)
	return null

func pause(seconds: float) -> void:
	await create_timer(seconds).timeout

func capture(view: String, source: Node) -> void:
	await pause(0.24)
	await RenderingServer.frame_post_draw
	var image = root.get_texture().get_image()
	var file = shots.path_join(language + "-" + view + ".png")
	print("U04 SCREEN ", language, " ", view, " ", image.get_size(), " ", image.save_png(file))
	for label in source.find_children("*", "Label", true, false):
		if not label.is_visible_in_tree() or label.text.strip_edges().is_empty():
			continue
		var lines = label.get_line_count()
		var visible = label.get_visible_line_count()
		if visible < lines:
			print("U04 CLIP ", view, " ", label.name, " ", visible, "/", lines, " ", label.get_global_rect(), " ", label.text.replace("\n", " "))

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

func reveal(control: Control) -> void:
	var node = control.get_parent()
	while node != null and not node is ScrollContainer:
		node = node.get_parent()
	if node is ScrollContainer:
		node.ensure_control_visible(control)
	await process_frame

func choose(picker: OptionButton, index: int) -> void:
	picker.select(index)
	picker.item_selected.emit(index)

func visible_named(id: String) -> Control:
	for item in game.find_children(id, "Control", true, false):
		if item.is_visible_in_tree():
			return item
	return null

func section(id: String, view: String) -> Node:
	var button = visible_named("U04Open" + id)
	if button == null or not button.is_visible_in_tree():
		push_error("U04 SECTION MISSING " + id)
		return null
	var box = button.get_parent().get_node("U04" + id)
	if not box.visible:
		button.pressed.emit()
	await pause(0.2)
	await reveal(button)
	var scroller = button.get_parent()
	while scroller != null and not scroller is ScrollContainer:
		scroller = scroller.get_parent()
	if scroller != null:
		scroller.scroll_vertical += int(button.global_position.y - scroller.global_position.y) - 8
	await capture(view, game)
	return box

func release_fixture(subscription: bool = false) -> void:
	var route = {"SystemId": "PDP", "MajorVersion": 0}
	var titles = []
	for product in ["Atlas", "Ledger"]:
		var plan = {"Name": product, "Year": 2025, "Genre": 4, "Mode": 3, "Progress": 100, "LaunchDay": 1,
			"ProductLine": {"LanguageId": "ASM", "Targets": [route], "FormatId": product.to_lower()}}
		titles.append({"Plan": plan, "Rating": 75, "Bugs": 4, "LastTradeDay": 1,
			"ProductLine": {"ContentUpdates": 10, "SupportedSystems": [route], "CompatibleFormats": [product.to_lower()]}})
	if game.has_method("U04SeedMarket"):
		var extra = {"SystemId": "AtlasOS", "MajorVersion": 1}
		for title in titles:
			title.Plan.ProductLine.Targets = [route, extra]
			title.ProductLine.SupportedSystems = [route, extra]
	if subscription:
		titles[0].Plan.Mode = 5
		titles[0].ProductLine.Regions = {"NA": {"Active": 80, "Subscribers": 80}}
		titles[0].ProductLine.ActiveRetailUsers = 80
	var state = {"Version": 2, "Library": titles}
	game.call("SoftwareLoad", JSON.stringify(state))
	game.call("ShowSoftwareLibrary")
	await pause(0.3)
	for b in game.find_children("*", "Button", true, false):
		if b.is_visible_in_tree() and b.text.begins_with("Atlas"):
			b.pressed.emit()
			await process_frame
			return
	push_error("U04 fixture release not found")

func launch_fixture(view: String) -> void:
	var plan = {"Name": "Vector", "Year": 2000, "Genre": 4, "Mode": 3, "Deal": 3, "Metrics": [90,90,90,90], "Progress": 100, "LaunchDay": 1,
		"ProductLine": {"LanguageId": "ASM", "Targets": [{"SystemId": "PDP", "MajorVersion": 0}], "FormatId": "vector"}}
	game.call("SoftwareLoad", JSON.stringify({"Version": 2, "Library": [], "Current": plan}))
	game.call("OpenSoftwareDevelopment")
	await pause(0.3)
	for b in game.find_children("*", "Button", true, false):
		if b.is_visible_in_tree() and b.text in ["发行设置", "Release settings"]:
			b.pressed.emit()
			await pause(0.2)
			await capture(view + "-launch", game)
			if view == "after":
				await section("Channels", view + "-launch-channels")
			return
	push_error("U04 no release settings button")

func run() -> void:
	var args = OS.get_cmdline_user_args()
	if args.size() != 5:
		quit(2)
		return
	language = args[0]
	shots = args[1]
	var user_path = OS.get_user_data_dir().replace("\\", "/")
	if not user_path.to_lower().begins_with(args[2].replace("\\", "/").to_lower() + "/"):
		push_error("U04 USER DIRECTORY NOT ISOLATED " + user_path)
		quit(2)
		return
	print("U04 USERDIR ", user_path)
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
	var year = opening.find_child("OpeningYear", true, false)
	if year != null:
		var index = year.get_item_index(2000)
		year.select(index)
		year.item_selected.emit(index)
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
	var resources = game.get_node("ResourceManager")
	resources.set("PackRevenue", 100000.0)
	resources.call("AddCashDuringPlay", 50000.0, "test_fixture", "U04")
	game.call("TryBuyStudioPack", "software")
	if game.has_method("U04SeedMarket"):
		game.call("U04SeedMarket")
	game.call("ShowSoftwarePlan")
	await capture(args[4] + "-planning", game)
	if args[4] == "after":
		game.call("U04VerifyLockMessages")
		var category = visible_named("U04Category")
		if category == null:
			push_error("U04 planning category missing")
			quit(9)
			return
		choose(category, 1)
		var tools = visible_named("U04Tool")
		choose(tools, tools.item_count - 1)
		var suite = await section("Specs", "after-planning-IDE")
		if suite != null:
			var checks = suite.find_children("*", "CheckBox", true, false)
			var buttons = suite.find_children("*", "Button", true, false)
			var old = game.call("U04DraftState")
			checks[0].button_pressed = true
			for b in buttons:
				if b.get_class() == "Button" and b.is_visible_in_tree() and not b.disabled:
					b.pressed.emit()
					break
			print("U04 IDE ", old, " -> ", game.call("U04DraftState"))
			visible_named("U04OpenSpecs").pressed.emit()
		choose(category, 3)
		for id in ["Deployment", "Routes", "Specs", "Hosting", "Channels", "Tenders", "Format"]:
			var box = await section(id, args[4] + "-planning-" + id)
			if box != null:
				if id == "Routes":
					var selected = 0
					for c in box.find_children("*", "CheckBox", true, false):
						if not c.disabled and not c.button_pressed:
							c.button_pressed = true
							selected += 1
						if selected == 2:
							break
					print("U04 TARGETS ", game.call("U04DraftState"))
					await capture("after-planning-selected-routes", game)
				if id == "Hosting":
					var modes = box.find_children("*", "OptionButton", true, false)[0]
					choose(modes, 2)
					var apply = box.find_children("*", "Button", true, false).back()
					if not apply.disabled:
						apply.pressed.emit()
					print("U04 HOSTING ", modes.selected, " applied=", apply.disabled)
				if id == "Channels":
					var picker = box.find_children("*", "OptionButton", true, false)[0]
					choose(picker, 1)
					var apply = box.find_children("*", "Button", true, false).back()
					var old = JSON.parse_string(game.call("U04DraftState")).ChannelChoice
					if not apply.disabled:
						apply.pressed.emit()
					print("U04 CHANNEL ", old, " -> ", JSON.parse_string(game.call("U04DraftState")).ChannelChoice)
				if id == "Specs":
					var old = game.call("U04DraftState")
					var permission = box.find_children("*", "OptionButton", true, false)[0]
					if not permission.is_item_disabled(2):
						choose(permission, 2)
					var spins = box.find_children("*", "SpinBox", true, false)
					spins[0].value = 1
					spins[1].value = 32
					print("U04 HARDWARE ", old, " -> ", game.call("U04DraftState"))
				if id == "Deployment":
					var pick = box.find_children("*", "OptionButton", true, false)[0]
					var apply = null
					for b in box.find_children("*", "Button", true, false):
						if b.get_class() == "Button":
							apply = b
							break
					for i in range(pick.item_count):
						choose(pick, i)
						if not apply.disabled and not "¥0" in apply.tooltip_text.split("\n")[1]:
							await capture("after-planning-paid-SDK", game)
							var cash = resources.get("Money")
							var name = pick.get_item_text(i)
							apply.pressed.emit()
							await pause(0.3)
							print("U04 SDK ", name, " cash=", cash, " -> ", resources.get("Money"))
							break
				if id == "Deployment":
					for target_id in ["DT", "UX", "CPM", "ADOS"]:
						game.call("U04DeploySystem", target_id)
					game.call("ShowSoftwarePlan")
					await pause(0.3)
				var opener = visible_named("U04Open" + id)
				if opener != null and opener.get_parent().get_node("U04" + id).visible:
					opener.pressed.emit()
	await close_panels()
	await release_fixture()
	await capture(args[4] + "-operations", game)
	if args[4] == "after":
		for id in ["Operations", "Policy", "Importer", "OEM", "Outlets"]:
			var box = await section(id, args[4] + "-release-" + id)
			if box == null:
				continue
			if id == "OEM":
				var picks = box.find_children("*", "OptionButton", true, false)
				choose(picks[0], 1)
				var spins = box.find_children("*", "SpinBox", true, false)
				spins[1].value = 8
				var sign = box.find_children("*", "Button", true, false).back()
				await capture("after-release-OEM-quote", game)
				var before = JSON.parse_string(game.call("SoftwareSave")).Library[0].ProductLine.PreinstallContracts.size()
				if not sign.disabled:
					sign.pressed.emit()
				print("U04 OEM ", before, " -> ", JSON.parse_string(game.call("SoftwareSave")).Library[0].ProductLine.PreinstallContracts.size())
			if id == "Policy":
				var before = JSON.parse_string(game.call("SoftwareSave")).Library[0]
				var spin = box.find_children("*", "SpinBox", true, false)[0]
				spin.value = 6
				choose(box.find_children("*", "OptionButton", true, false)[0], 2)
				box.find_children("*", "CheckBox", true, false)[0].button_pressed = true
				var buttons = box.find_children("*", "Button", true, false)
				buttons.back().pressed.emit()
				var after = JSON.parse_string(game.call("SoftwareSave")).Library[0]
				print("U04 POLICY ", before.F06AutoRepairThreshold, " -> ", after.F06AutoRepairThreshold, " second=", JSON.parse_string(game.call("SoftwareSave")).Library[1].F06MaintenancePriority)
			if id == "Importer":
				var buttons = box.find_children("*", "Button", true, false)
				var apply = buttons.back()
				if not apply.disabled:
					var cash = resources.get("Money")
					apply.pressed.emit()
					await pause(0.3)
					var item = JSON.parse_string(game.call("SoftwareSave")).Library[0]
					print("U04 IMPORT cash=", cash, " -> ", resources.get("Money"), " due=", item.MaintenanceDue)
					continue
			visible_named("U04Open" + id).pressed.emit()
	if args[4] == "after":
		await close_panels()
		await release_fixture(true)
		var terms = await section("Operations", "after-release-subscription")
		if terms != null:
			terms.find_children("*", "SpinBox", true, false)[0].value = 27
			choose(terms.find_children("*", "OptionButton", true, false)[0], 1)
			var apply = terms.find_children("*", "Button", true, false).back()
			var before = JSON.parse_string(game.call("SoftwareSave")).Library[0].Plan.MonthlyPrice
			if not apply.disabled:
				apply.pressed.emit()
			var product = JSON.parse_string(game.call("SoftwareSave")).Library[0]
			print("U04 TERMS current=", before, " -> ", product.Plan.MonthlyPrice, " pending=", product.F09PendingOperatingChange)
			await capture("after-release-subscription-pending", game)
	if language in ["zh", "en"]:
		await close_panels()
		await launch_fixture(args[4])
	print("U04 COMPLETE ", language, " ", args[4])
	quit()
