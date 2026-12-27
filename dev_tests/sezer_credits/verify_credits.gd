extends SceneTree

const URL := "https://m.youtube.com/@sezerbeyTV"
const SCREEN := Vector2i(1280, 720)
const ROLES := {
	"zh": "帮助宣传和测试",
	"en": "Helped promote and test the game",
	"tr": "Oyunun tanıtımına ve test edilmesine yardımcı oldu",
}

var failed := false

func _initialize() -> void:
	call_deferred("run")

func check(condition: bool, message: String) -> bool:
	if not condition:
		failed = true
		push_error("CREDITS_QA " + message)
	return condition

func settle() -> void:
	for frame in range(8):
		await process_frame

func button_by_text(owner: Node, caption: String) -> Button:
	for button in owner.find_children("*", "Button", true, false):
		if button.text == caption and button.is_visible_in_tree():
			return button
	return null

func displayed_text(node: Node) -> String:
	if node is Label or node is Button or node is LinkButton:
		return node.text
	if node is RichTextLabel:
		return node.get_parsed_text()
	return ""

func rect_inside(inner: Rect2, outer: Rect2) -> bool:
	return inner.has_area() and outer.grow(1).encloses(inner)

func run() -> void:
	var args := OS.get_cmdline_user_args()
	if not check(args.size() == 2 and args[0] in ROLES, "expected locale and isolated user:// profile"):
		quit(2)
		return
	var locale := args[0]
	var profile := args[1].replace(char(92), "/").trim_suffix("/").to_lower()
	var actual := OS.get_user_data_dir().replace(char(92), "/").to_lower()
	if not check(actual.begins_with(profile + "/") and OS.get_environment("GDT_QA_NO_STEAM") == "1", "unsafe user path: " + actual):
		quit(2)
		return
	var translations: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://locales/" + locale + ".json"))
	root.mode = Window.MODE_WINDOWED
	root.size = SCREEN
	if not check(change_scene_to_file("res://scenes/menu.tscn") == OK, "menu scene could not be loaded"):
		quit(2)
		return
	await settle()
	if not check(is_instance_valid(current_scene), "main menu did not load"):
		quit(2)
		return
	var about := button_by_text(current_scene, translations["menu.about"])
	if not check(is_instance_valid(about), "localized About button missing for " + locale):
		quit(2)
		return
	about.pressed.emit()
	await settle()
	var about_sheet := current_scene.find_child("AboutSheet", true, false) as Control
	if not check(is_instance_valid(about_sheet) and about_sheet.is_visible_in_tree(), "About sheet did not open"):
		quit(2)
		return
	var thanks := button_by_text(about_sheet, translations["about.thanks"])
	if not check(is_instance_valid(thanks), "localized Special Thanks button is missing"):
		quit(2)
		return
	thanks.pressed.emit()
	await settle()
	var panel := current_scene.find_child("SpecialThanks", true, false) as Control
	if not check(is_instance_valid(panel) and panel.is_visible_in_tree(), "Special Thanks sheet did not open"):
		quit(2)
		return
	var viewport := root.get_visible_rect()
	check(viewport.size == Vector2(SCREEN), "unexpected viewport " + str(viewport))
	check(rect_inside(panel.get_global_rect(), viewport), "credit panel outside viewport")
	var matches := panel.find_children("*", "Control", true, false).filter(func(node):
		return node.is_visible_in_tree() and displayed_text(node).contains("Sezerbey"))
	if not check(matches.size() == 1 and matches[0] is LinkButton, "expected one visible Sezerbey LinkButton"):
		quit(2)
		return
	var link := matches[0] as LinkButton
	check(link.text == "Sezerbey" and link.uri == URL, "wrong visible name or native LinkButton.uri")
	check(not link.disabled and link.mouse_filter != Control.MOUSE_FILTER_IGNORE and link.focus_mode == Control.FOCUS_ALL, "link cannot be focused or clicked")
	var roles := link.get_parent().get_children().filter(func(node): return displayed_text(node) == ROLES[locale])
	var role: Label = roles[0] as Label if roles.size() == 1 else null
	if not check(role is Label and role.is_visible_in_tree(), "missing localized role beside the link"):
		quit(2)
		return
	var scroll := panel.find_children("*", "ScrollContainer", true, false)[0] as ScrollContainer
	scroll.ensure_control_visible(role)
	await settle()
	var visible_rect := viewport.intersection(panel.get_global_rect()).intersection(scroll.get_global_rect())
	check(rect_inside(link.get_global_rect(), visible_rect), "link cannot be fully scrolled into view")
	check(rect_inside(role.get_global_rect(), visible_rect), "role cannot be fully scrolled into view")
	check(role.get_minimum_size().y <= role.size.y + 1, "role text is vertically clipped")
	var original_uri := link.uri
	var click_signals := 0
	if not failed:
		click_signals = await verify_mouse_click(link)
		check(click_signals == 1, "viewport mouse press/release did not activate the name exactly once")
	print("CREDITS_QA locale=", locale, " viewport=", viewport.size, " panel=", panel.size,
		" scroll=", scroll.scroll_vertical, " link=", link.get_global_rect(), " role=", displayed_text(role),
		" visible_names=", matches.size(), " type=", link.get_class(), " uri=", original_uri,
		" click_signals=", click_signals, " passed=", not failed)
	quit(1 if failed else 0)

func verify_mouse_click(link: LinkButton) -> int:
	# LinkButton::pressed returns early for an empty URI. Keep it empty until exit.
	link.uri = ""
	if not check(link.uri.is_empty(), "refusing to inject a click with a live URI"):
		return 0
	var presses: Array[bool] = []
	link.pressed.connect(func(): presses.append(true))
	var point := link.get_global_transform_with_canvas() * (link.size / 2.0)
	var move := InputEventMouseMotion.new()
	move.position = point
	move.global_position = point
	root.push_input(move, true)
	await process_frame
	if not check(root.gui_get_hovered_control() == link, "link is not the topmost mouse target"):
		return 0
	for down: bool in [true, false]:
		var event := InputEventMouseButton.new()
		event.button_index = MOUSE_BUTTON_LEFT
		event.pressed = down
		event.button_mask = MOUSE_BUTTON_MASK_LEFT if down else 0
		event.position = point
		event.global_position = point
		root.push_input(event, true)
		await process_frame
	return presses.size()
