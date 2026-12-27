extends SceneTree
var icons = {}
var files = 0
func collect(path):
    for dir in DirAccess.get_directories_at(path):
        collect(path.path_join(dir))
    var re = RegEx.create_from_string("[\\x{2190}-\\x{2bff}\\x{1f000}-\\x{1faff}]")
    for name in DirAccess.get_files_at(path):
        if not name.ends_with(".json"): continue
        files += 1
        for m in re.search_all(FileAccess.get_file_as_string(path.path_join(name))):
            icons[m.get_string()] = true
func _initialize():
    collect("res://locales")
    call_deferred("verify")
func verify():
    var menu = load("res://scenes/menu.tscn").instantiate()
    root.add_child(menu)
    await process_frame
    var font = root.theme.default_font
    var preview = Label.new()
    preview.text = "⚖ 平衡    ⚙ 设置    📂 文件    🔎 搜索    🚀 发行"
    preview.add_theme_font_size_override("font_size", 26)
    var panel = PanelContainer.new()
    panel.add_child(preview)
    var layer = CanvasLayer.new()
    layer.layer = 120
    root.add_child(layer)
    panel.theme = root.theme
    layer.add_child(panel)
    panel.position = Vector2(40,60)
    await process_frame
    await RenderingServer.frame_post_draw
    await RenderingServer.frame_post_draw
    var missing = ""
    for icon in icons:
        if not font.has_char(icon.unicode_at(0)): missing += icon
    print("UI_THEME ",font.get_font_name()," FILES=",files," ICONS=",icons.size()," MISSING=",missing.length()," ",missing)
    if DisplayServer.get_name() != "headless":
        root.get_texture().get_image().get_region(Rect2i(32,48,800,95)).save_png("res://agent_logs/ui-symbols-preview.png")
        await create_timer(3).timeout
    quit(0 if files > 0 and icons.has("⚖") and missing.is_empty() else 1)
