extends SceneTree

# Run twice with -- fresh, then -- restart, in the same disposable QA profile.
var failed := false
var sheet: Control
var entry: Button

func _initialize():
    run.call_deferred()

func check(ok: bool, label: String):
    print("PASS " if ok else "FAIL ", label)
    failed = failed or not ok

func settle():
    for i in 14:
        await process_frame

func choose(id: String):
    entry.pressed.emit()
    await settle()
    var button: Button = sheet.find_child(id, true, false)
    var scroll: ScrollContainer = sheet.find_child("ResolutionScroll", true, false)
    scroll.ensure_control_visible(button)
    await settle()
    check(button.is_visible_in_tree() and not button.disabled and scroll.get_global_rect().has_point(button.get_global_rect().get_center()), id + " reachable")
    print("select=", button.text)
    button.pressed.emit()
    await settle()
    print(id, " entry=", entry.text, " client=", root.size, " decorated=", root.get_size_with_decorations(), " viewport=", root.get_visible_rect().size)

func settings() -> Dictionary:
    return JSON.parse_string(FileAccess.get_file_as_string("user://settings_dev.json"))

func run():
    var profile := ProjectSettings.globalize_path("res://.godot/sezer-display/")
    if OS.get_environment("GDT_QA_NO_STEAM") != "1" or not OS.get_user_data_dir().begins_with(profile) or DisplayServer.get_name() != "Windows":
        print("QA profile or native driver mismatch: ", OS.get_user_data_dir(), " ", DisplayServer.get_name())
        quit(78)
        return
    create_timer(40).timeout.connect(func(): quit(90))
    change_scene_to_file("res://scenes/menu.tscn")
    await settle()
    sheet = root.find_child("SettingsSheet", true, false)
    sheet.show()
    await settle()
    entry = sheet.find_child("SettingsResolution", true, false)
    print("driver=", DisplayServer.get_name(), " count=", DisplayServer.get_screen_count(), " current=", root.current_screen, " dpi=", DisplayServer.screen_get_dpi(root.current_screen), " scale=", DisplayServer.screen_get_scale(root.current_screen))
    var screen := DisplayServer.screen_get_size(root.current_screen)
    var area := DisplayServer.screen_get_usable_rect(root.current_screen)
    var desktop := "%dx%d" % [screen.x, screen.y]
    print("screen=", screen, " work=", area, " viewport=", root.get_visible_rect().size, " entry=", entry.text, " client=", root.size)
    check(not entry.disabled, "resolution enabled")
    check(sheet.find_child("Mode0", true, false).text == "Pencere modu" and sheet.find_child("Mode2", true, false).text == "Tam ekran", "Turkish display modes")
    if "restart" in OS.get_cmdline_user_args():
        check(root.mode == Window.MODE_WINDOWED and settings().Resolution == 4 and entry.text.begins_with("1280x720"), "restore manual 720p")
        check(root.content_scale_factor == 1.5, "restore scale")
        await choose("ResolutionFullscreen")
        check(entry.text == desktop and settings().Resolution == 4, "fullscreen preserves manual size")
        sheet.find_child("Mode0", true, false).button_pressed = true
        await settle()
        check(entry.text.begins_with("1280x720") and root.mode == Window.MODE_WINDOWED, "return to manual preset")
    else:
        check(entry.text == desktop and root.mode == Window.MODE_FULLSCREEN and root.size == screen, "desktop fullscreen")
        await choose("Resolution11")
        check(root.mode == Window.MODE_WINDOWED and settings().Resolution == 11 and entry.text.begins_with("1920x1080"), "manual FHD")
        check(area.encloses(Rect2i(root.get_position_with_decorations(),root.get_size_with_decorations())), "frame within work area")
        await choose("ResolutionAuto")
        check(settings().Resolution == -1 and root.size.x > 0 and root.size.y > 0, "automatic")
        await choose("Resolution0")
        check(root.size == Vector2i(800,600), "small window")
        var scale: OptionButton = sheet.find_child("SettingsUiScale", true, false)
        scale.item_selected.emit(scale.item_count - 1)
        await settle()
        print("scale=", root.content_scale_factor, " sheet=", sheet.get_global_rect(), " viewport=", root.get_visible_rect())
        check(root.content_scale_factor == 1.5 and root.get_visible_rect().encloses(sheet.get_global_rect()), "small window 150% sheet fits")
        await choose("Resolution4")
        check(settings().Resolution == 4 and settings().DisplayMode == 0, "save explicit 720p")
    print("DISPLAY_FAILED" if failed else "DISPLAY_OK")
    quit(1 if failed else 0)
