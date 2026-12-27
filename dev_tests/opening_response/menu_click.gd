extends SceneTree
func _initialize():
    if OS.get_environment("GDT_QA_NO_STEAM") != "1" or not OS.is_debug_build():
        quit(2)
        return
    run.call_deferred()
func run():
    change_scene_to_file("res://scenes/menu.tscn")
    for i in 5: await process_frame
    var notice = root.find_child("FirstLaunchNotice",true,false)
    if notice: notice.find_children("*", "Button",true,false).back().pressed.emit()
    for i in 90: await process_frame
    var play = root.find_child("Play", true, false)
    if not play:
        quit(3)
        return
    var p = play.get_global_transform_with_canvas() * (play.size/2)
    print("CLICK ", p, " ", play.get_path())
    for down in [true,false]:
        var ev = InputEventMouseButton.new()
        ev.position = p
        ev.global_position = p
        ev.button_index = MOUSE_BUTTON_LEFT
        ev.pressed = down
        root.push_input(ev, true)
        await process_frame
    for i in 5: await process_frame
    var dialog = root.find_child("SimulationModeDialog", true, false)
    if not dialog or not dialog.visible:
        quit(4)
        return
    print("MODE OPEN")
    var ok = dialog.get_ok_button()
    p = ok.get_global_transform_with_canvas() * (ok.size/2)
    for down in [true,false]:
        var ev = InputEventMouseButton.new()
        ev.position = p
        ev.global_position = p
        ev.button_index = MOUSE_BUTTON_LEFT
        ev.pressed = down
        if root.gui_embed_subwindows:
            ev.position += Vector2(dialog.position)
            ev.global_position = ev.position
            root.push_input(ev,true)
        else:
            dialog.push_input(ev,true)
        print("OK ", ev.position, " ", dialog.position, " ", dialog.size, " ", ok.size, " ", dialog.gui_get_hovered_control())
        await process_frame
    for i in 240:
        await process_frame
        var opening = root.find_child("CareerOpening", true, false)
        if opening and opening.visible:
            print("MENU_CLICK PASS")
            quit(0)
            return
    quit(5)