extends SceneTree

# Run against the frozen Debug source candidate, with its own guarded QA profile.
var script_pattern := RegEx.new()
var issues := 0
var seen := {}

func _initialize() -> void:
    script_pattern.compile("[一-鿿㐀-䶿ぁ-ヿㄱ-ㆎ가-힣Ѐ-ӿ؀-ۿݐ-ݿऀ-ॿ฀-๿א-תΑ-ω]")
    call_deferred("run")

func frames(count: int = 5) -> void:
    for frame in range(count):
        await process_frame

func check(ok: bool, description: String) -> bool:
    print("SEZER ", "OK " if ok else "FAIL ", description)
    if not ok:
        issues += 1
    return ok

func visible(node: Variant) -> bool:
    if not is_instance_valid(node) or node.is_queued_for_deletion():
        return false
    if node is CanvasItem:
        return node.is_visible_in_tree()
    if node is Window:
        return node.visible
    return true

func nodes(scope: Node) -> Array[Node]:
    return scope.find_children("*", "", true, false) if is_instance_valid(scope) else []

func named(scope: Node, id: String) -> Node:
    for node in nodes(scope):
        if node.name == id and visible(node):
            return node
    return null

func button(scope: Node, caption: String, prefix: bool = false) -> Button:
    for node in nodes(scope):
        if node is Button and visible(node) and (node.text.begins_with(caption) if prefix else node.text == caption):
            return node
    return null

func wait_for(scope: Node, id: String, count: int = 300) -> Node:
    for frame in range(count):
        var node := named(scope, id)
        if node != null:
            return node
        await process_frame
    check(false, "Timed out waiting for " + id)
    return null

func settings_file() -> Dictionary:
    var data: Variant = JSON.parse_string(FileAccess.get_file_as_string("user://settings_dev.json"))
    return data if data is Dictionary else {}

func scan(stage: String, scope: Node) -> void:
    var count := 0
    var hits := 0
    for node in nodes(scope):
        if not visible(node):
            continue
        var fields: Array[String] = []
        if node is Label or node is Button or node is RichTextLabel:
            fields.append(node.text)
        if node is LineEdit or node is TextEdit:
            fields.append(node.placeholder_text)
        if node is AcceptDialog:
            fields.append(node.dialog_text)
        if node is Window:
            fields.append(node.title)
        if node is OptionButton or node is ItemList:
            for index in range(node.item_count):
                fields.append(node.get_item_text(index))
        if node is Control and not node.tooltip_text.is_empty():
            fields.append(node.tooltip_text)
        for text in fields:
            if text.is_empty():
                continue
            count += 1
            if script_pattern.search(text) == null:
                continue
            hits += 1
            var signature := str(node.name) + "|" + text
            if not seen.has(signature):
                seen[signature] = true
                print("SEZER TEXT ", stage, " ", node.get_path(), " ", JSON.stringify(text))
    print("SEZER SCAN ", stage, " fields=", count, " non_latin=", hits)

func bounds(control: Control) -> Rect2:
    return control.get_global_transform_with_canvas() * Rect2(Vector2.ZERO, control.size)

func active_area(control: Control) -> Rect2:
    var viewport := control.get_viewport()
    var area := bounds(control).intersection(viewport.get_visible_rect())
    var ancestor := control.get_parent()
    while is_instance_valid(ancestor) and ancestor != viewport:
        if ancestor is Control and ancestor.clip_contents:
            area = area.intersection(bounds(ancestor))
        ancestor = ancestor.get_parent()
    return area

func motion(viewport: Viewport, point: Vector2, previous: Vector2, held: bool = false) -> void:
    var event := InputEventMouseMotion.new()
    var transform := viewport.get_final_transform()
    event.position = transform * point
    event.global_position = event.position
    event.relative = transform.basis_xform(point - previous)
    event.button_mask = MOUSE_BUTTON_MASK_LEFT if held else 0
    viewport.push_input(event, false)

func mouse(viewport: Viewport, point: Vector2, pressed: bool, index: MouseButton = MOUSE_BUTTON_LEFT) -> void:
    var event := InputEventMouseButton.new()
    event.position = viewport.get_final_transform() * point
    event.global_position = event.position
    event.button_index = index
    event.pressed = pressed
    if pressed and index == MOUSE_BUTTON_LEFT:
        event.button_mask = MOUSE_BUTTON_MASK_LEFT
    viewport.push_input(event, false)

func key(viewport: Viewport, code: Key) -> void:
    for pressed in [true, false]:
        var event := InputEventKey.new()
        event.keycode = code
        event.physical_keycode = code
        event.pressed = pressed
        viewport.push_input(event, false)

func click(control: Control, description: String) -> bool:
    if not check(visible(control) and (not control is BaseButton or not control.disabled), description + " enabled and visible"):
        return false
    var ancestor := control.get_parent()
    while is_instance_valid(ancestor) and ancestor != control.get_viewport():
        if ancestor is ScrollContainer:
            ancestor.ensure_control_visible(control)
        ancestor = ancestor.get_parent()
    await frames(3)
    var area := active_area(control)
    if not check(area.has_area(), description + " clipped bounds " + str(area)):
        return false
    var point := area.get_center()
    var viewport := control.get_viewport()
    if viewport is Window and viewport != root and viewport.is_embedded():
        point += Vector2(viewport.position)
        viewport = root
    motion(viewport, point, point)
    await process_frame
    print("SEZER INPUT ", description, " target=", control.name, " hovered=", viewport.gui_get_hovered_control())
    var delivery := [false, false, false]
    if control is BaseButton:
        control.button_down.connect(func(): delivery[0] = true, CONNECT_ONE_SHOT)
        control.button_up.connect(func(): delivery[1] = true, CONNECT_ONE_SHOT)
        control.pressed.connect(func(): delivery[2] = true, CONNECT_ONE_SHOT)
    motion(viewport, point, point)
    mouse(viewport, point, true)
    mouse(viewport, point, false)
    await frames(8)
    print("SEZER DELIVERY ", description, " down/up/pressed=", delivery)
    return true

func decorated() -> Rect2i:
    return Rect2i(root.get_position_with_decorations(), root.get_size_with_decorations())

func window_evidence(stage: String, wanted: Vector2i) -> void:
    var display := DisplayServer.screen_get_size(root.current_screen)
    var work := DisplayServer.screen_get_usable_rect(root.current_screen)
    print("SEZER NATIVE ", stage, " driver=", DisplayServer.get_name(), " monitor=", display, " dpi=", DisplayServer.screen_get_dpi(root.current_screen), " scale=", DisplayServer.screen_get_scale(root.current_screen), " screens=", DisplayServer.get_screen_count(), " usable=", work, " decorated=", decorated(), " client=", root.size, " logical=", root.get_visible_rect(), " focused=", root.has_focus(), " mode=", root.mode)
    var frame := (decorated().size - root.size).max(Vector2i.ZERO)
    var available := work.size - frame
    var fit := minf(1.0, minf(float(available.x) / wanted.x, float(available.y) / wanted.y))
    var expected := Vector2i((Vector2(wanted) * fit).floor())
    check(root.mode == Window.MODE_WINDOWED and root.size == expected, stage + " native client expected " + str(expected) + " requested " + str(wanted))
    check(work.encloses(decorated()), stage + " decorated bounds inside work area")

func open_settings(scope: Node, career: bool) -> Control:
    if career:
        if named(scope, "PauseSheet") == null:
            key(root, KEY_ESCAPE)
            await frames(8)
        var option := button(named(scope, "PauseSheet"), "⏰ Ayarlar")
        if option == null:
            option = button(scope, "Ayarlar")
        if option == null:
            scan("pause-menu", scope)
        if not await click(option, "career settings via Esc"):
            return null
    elif not await click(named(scope, "Settings"), "main menu settings"):
        return null
    return await wait_for(scope, "SettingsSheet", 90)

func close_settings(sheet: Control) -> void:
    var done := button(sheet, "Kapat")
    if done == null:
        done = named(sheet, "WindowClose") as Button
    if await click(done, "settings close"):
        check(not visible(sheet), "settings dismissed")

func pick_resolution(sheet: Control, label: String, index: int, size: Vector2i) -> void:
    if not is_instance_valid(sheet):
        return
    var entry := named(sheet, "SettingsResolution") as Button
    if not await click(entry, "resolution entry " + label):
        return
    var page := await wait_for(sheet, "ResolutionPage", 60) as Control
    if page == null:
        return
    scan("resolution-picker " + label, page)
    var focused := root.gui_get_focus_owner()
    check(focused != null and page.is_ancestor_of(focused), "picker focuses selected row " + str(focused))
    var choice := button(page, label, true)
    if choice == null:
        choice = named(page, "Resolution" + str(index)) as Button
    print("SEZER CHOICE ", label, " label=", choice.text if choice else "<missing>")
    if not await click(choice, "resolution row " + label):
        return
    await frames(20)
    check(not visible(page) and root.gui_get_focus_owner() == entry, "picker restored focus to resolution entry")
    check(entry.text.contains(label) and settings_file().get("Resolution") == index, "resolution label and old index persisted " + str(entry.text))
    window_evidence("selection " + label, size)
    if root.size != size:
        var measured := "%dx%d" % [root.size.x, root.size.y]
        var caption_fits := choice.text.contains(measured)
        var hint_fits := false
        for node in nodes(sheet):
            if node is Label and visible(node) and node.text.contains(measured):
                print("SEZER FIT HINT ", node.text)
                hint_fits = true
                break
        check(caption_fits and hint_fits, "window row and hint announced adjusted size " + measured)

func fullscreen_round_trip(sheet: Control) -> void:
    var entry := named(sheet, "SettingsResolution") as Button
    if not await click(entry, "open chooser for native fullscreen"):
        return
    var page := await wait_for(sheet, "ResolutionPage", 60)
    var desktop := DisplayServer.screen_get_size(root.current_screen)
    var label := "%dx%d" % [desktop.x, desktop.y]
    var option := named(page, "ResolutionFullscreen") as Button
    if not check(option != null and option.text.contains("Tam ekran") and option.text.contains(label), "Turkish native fullscreen row " + (option.text if option else "<missing>")):
        return
    await click(option, "select native fullscreen")
    await frames(25)
    print("SEZER NATIVE fullscreen client=", root.size, " desktop=", desktop, " mode=", root.mode, " window_preference=", settings_file().get("Resolution"))
    check(root.mode == Window.MODE_FULLSCREEN and root.size == desktop and settings_file().get("Resolution") == 4, "native fullscreen retains 720p window preference")
    await click(named(sheet, "Mode0"), "return to window mode")
    await frames(25)
    check(entry.text.contains("1280x720") and settings_file().get("DisplayMode") == 0, "saved window preference restored")
    window_evidence("fullscreen return", Vector2i(1280, 720))

func guide_evidence(card: Control, target: Control, stage: String) -> void:
    if not check(visible(card) and visible(target), stage + " guide and target visible"):
        return
    var card_bounds := bounds(card)
    var target_bounds := active_area(target)
    print("SEZER GUIDE ", stage, " card=", card_bounds, " target=", target_bounds, " focus=", root.gui_get_focus_owner())
    check(root.get_visible_rect().encloses(card_bounds) and target_bounds.has_area() and not card_bounds.intersects(target_bounds), stage + " guide fits and avoids target")

func drag(card: Control) -> void:
    var grip := named(card, "SpotlightDragHandle") as Control
    if not check(grip != null, "guide drag handle visible"):
        return
    var area := active_area(grip)
    var start := area.get_center()
    var before := bounds(card).position
    var delta := Vector2(165 if before.x < 300 else -165, -100 if before.y > 150 else 100)
    motion(root, start, start)
    mouse(root, start, true)
    await frames(2)
    motion(root, start + delta / 2, start, true)
    await frames(2)
    motion(root, start + delta, start + delta / 2, true)
    await frames(2)
    mouse(root, start + delta, false)
    await frames(15)
    var after := bounds(card).position
    check(before.distance_to(after) > 40 and root.get_visible_rect().encloses(bounds(card)), "drag moved card and settled within viewport " + str(before) + " => " + str(after))

func stress_scroll(card: Control) -> void:
    var scroll: ScrollContainer
    var body: Label
    for node in nodes(card):
        if node is ScrollContainer and visible(node):
            scroll = node
        if node is Label and visible(node) and (body == null or node.text.length() > body.text.length()):
            body = node
    if not check(scroll != null and body != null, "long text guide scroll and body found"):
        return
    var original := body.custom_minimum_size
    var natural_range := scroll.get_v_scroll_bar().max_value - scroll.get_v_scroll_bar().page
    if natural_range <= 1:
        print("SEZER SIMULATED enlarged text; natural scrollbar range=", natural_range)
        body.custom_minimum_size = Vector2(original.x, 1200)
        await frames(12)
    var point := active_area(scroll).get_center()
    var initial := scroll.scroll_vertical
    motion(root, point, point)
    for step in range(8):
        mouse(root, point, true, MOUSE_BUTTON_WHEEL_DOWN)
        mouse(root, point, false, MOUSE_BUTTON_WHEEL_DOWN)
        await process_frame
    check(scroll.scroll_vertical > initial, "mouse wheel scrolls guide " + str(initial) + " => " + str(scroll.scroll_vertical))
    var next := named(card, "ContinueSpotlight") as Control
    if next != null:
        scroll.ensure_control_visible(next)
        await frames(5)
        check(active_area(next).has_area(), "Next reachable in long guide")
    body.custom_minimum_size = original
    await frames(8)

func run() -> void:
    var appdata := OS.get_environment("APPDATA").replace("\\", "/").simplify_path()
    var user_path := OS.get_user_data_dir().replace("\\", "/").simplify_path()
    if not appdata.ends_with("/.godot/sezer-feedback/project/.godot/profile-sezer-check") or not user_path.begins_with(appdata + "/") or OS.get_environment("GDT_QA_NO_STEAM") != "1":
        check(false, "isolation path rejected " + user_path)
        quit(78)
        return
    if not check(settings_file().get("Language") == 9, "Turkish isolated profile " + user_path):
        quit(78)
        return
    var restart := OS.get_cmdline_user_args().has("--sezer-restart")
    if current_scene == null:
        change_scene_to_file("res://scenes/menu.tscn")
    await frames(18)
    if current_scene == null:
        check(false, "main scene missing")
        quit(1)
        return
    var intro := named(current_scene, "FirstLaunchNotice")
    if intro != null:
        scan("first-launch", intro)
        await click(button(intro, "Anladım"), "Turkish first-launch confirmation")
        await frames(20)
    var play := await wait_for(current_scene, "Play") as Button
    if play == null:
        quit(1)
        return
    check(play.text == "Yeni oyun", "main menu Turkish entry " + play.text)
    scan("main-menu", current_scene)
    if settings_file().get("Resolution") == 4 or restart:
        window_evidence("startup/restart", Vector2i(1280, 720))
    var sheet := await open_settings(current_scene, false)
    if sheet != null:
        scan("menu-settings", sheet)
        var entry := named(sheet, "SettingsResolution") as Button
        check(entry != null and not entry.disabled, "window selection enabled " + (entry.text if entry else "<missing>"))
        if restart:
            check(entry != null and entry.text.contains("1280"), "legacy 720p selection shown")
        if not restart:
            if settings_file().get("Resolution") != 4:
                await pick_resolution(sheet, "1280x720", 4, Vector2i(1280, 720))
            await fullscreen_round_trip(sheet)
            await pick_resolution(sheet, "1920x1080", 11, Vector2i(1920, 1080))
            await pick_resolution(sheet, "1280x720", 4, Vector2i(1280, 720))
        await close_settings(sheet)
    if restart:
        check(settings_file().get("Resolution") == 4 and settings_file().get("FirstLaunchEaNoticeSeen") == true, "restart retains resolution and first-launch acknowledgement")
        quit(0 if issues == 0 else 1)
        return
    await click(play, "new game")
    var opening := await wait_for(root, "CareerOpening", 900) as ConfirmationDialog
    if opening == null:
        quit(1)
        return
    scan("career-opening", opening)
    await click(opening.get_ok_button(), "confirm new career opening")
    var founder := await wait_for(root, "FounderStart", 480) as Button
    if founder == null:
        quit(1)
        return
    scan("founder-creation", current_scene)
    await frames(20)
    founder = named(root, "FounderStart") as Button
    var pressed_state := [false]
    if founder != null:
        founder.pressed.connect(func(): pressed_state[0] = true)
        await click(founder, "founder start")
        if not pressed_state[0] and visible(founder):
            print("SEZER SETUP founder click did not dispatch; invoking enabled button signal to reach guide")
            founder.pressed.emit()
            await frames(10)
    var unused := named(root, "FounderUnusedPointsConfirm") as ConfirmationDialog
    if unused != null:
        scan("founder-unused-points-dialog", unused)
        await click(unused.get_ok_button(), "confirm unused founder points")
        if visible(unused):
            print("SEZER SETUP invoking founder confirmation signal")
            unused.confirmed.emit()
            unused.hide()
    var entry := await wait_for(root, "StartTutorial", 360) as Button
    if entry == null:
        quit(1)
        return
    scan("tutorial-offer", current_scene)
    await click(entry, "accept tutorial")
    var card := await wait_for(root, "TutorialSpotlight", 180) as Control
    if card == null:
        quit(1)
        return
    scan("tutorial-resources", current_scene)
    for item in nodes(card):
        if item is Label and visible(item):
            print("SEZER RESOURCE COPY ", item.name, " ", JSON.stringify(item.text))
    var ledger := named(current_scene, "CompanyGroup3") as Control
    guide_evidence(card, ledger, "720p initial")
    for wanted in [Vector2i(1920, 1080), Vector2i(1280, 720)]:
        sheet = await open_settings(current_scene, true)
        if sheet == null:
            break
        scan("career-settings " + str(wanted), sheet)
        await pick_resolution(sheet, "%dx%d" % [wanted.x, wanted.y], 11 if wanted.x == 1920 else 4, wanted)
        await close_settings(sheet)
        if named(current_scene, "PauseSheet") != null:
            key(root, KEY_ESCAPE)
        await frames(20)
        guide_evidence(card, ledger, str(wanted) + " after settings")
        await drag(card)
    var input_case := "restored-long"
    if OS.get_cmdline_user_args().has("--no-wheel"):
        input_case = "fresh-no-wheel"
    elif OS.get_cmdline_user_args().has("--paired-wheel"):
        input_case = "normal-paired-wheel"
        var point := active_area(named(card, "SpotlightScroll")).get_center()
        motion(root, point, point)
        mouse(root, point, true, MOUSE_BUTTON_WHEEL_DOWN)
        mouse(root, point, false, MOUSE_BUTTON_WHEEL_DOWN)
    else:
        await stress_scroll(card)
    print("SEZER INPUT CASE ", input_case)
    var guide_scroll := named(card, "SpotlightScroll") as ScrollContainer
    guide_scroll.scroll_vertical = 0
    await frames(24)
    var hint := named(card, "SpotlightHint") as Label
    var previous_hint := hint.text if hint != null else ""
    await click(named(card, "ContinueSpotlight"), "guide next")
    check(hint != null and hint.text != previous_hint, "real guide next transitioned: " + (hint.text if hint else "<missing>"))
    scan("tutorial-next", current_scene)
    var speed := named(current_scene, "StudioClockSpeed") as OptionButton
    if await click(speed, "live speed popup"):
        scan("speed-popup", current_scene)
        check(speed.get_popup().visible, "native GUI speed options opened")
        key(speed.get_popup(), KEY_ESCAPE)
        await frames(5)
    var production := named(current_scene, "IndustryProductionAction") as Control
    if production == null:
        await click(named(current_scene, "CompanyGroup3"), "open business category")
        production = named(current_scene, "IndustryProductionAction") as Control
    if await click(production, "first game development entry"):
        scan("first-game-development", current_scene)
        var fresh := named(current_scene, "DevelopmentNewProject") as Button
        if fresh != null and await click(fresh, "new game project wizard"):
            scan("first-game-wizard", current_scene)
    print("SEZER DONE checks_failed=", issues)
    quit(0 if issues == 0 else 1)
