extends Control

signal frame_ready(frame: Panel, close: Button)

var english := false
var window_factory: Callable
var sound_effect: Callable

func _sfx(cue: String):
	if sound_effect.is_valid():
		sound_effect.call(cue)

func _new_frame() -> Panel:
	return window_factory.call() if window_factory.is_valid() else Panel.new()

# The slot mirrors with the HUD. Coordinates inside it follow the board's axes,
# including key movement, collision cells and pointer hit testing.
func _playfield(frame: Panel, origin: Vector2, extent: Vector2) -> Control:
	var slot := Control.new()
	slot.mouse_filter = Control.MOUSE_FILTER_IGNORE
	frame.add_child(slot)
	slot.offset_left = origin.x
	slot.offset_right = origin.x + extent.x
	slot.offset_top = origin.y
	slot.offset_bottom = origin.y + extent.y
	var field := Control.new()
	field.layout_direction = Control.LAYOUT_DIRECTION_LTR
	field.mouse_filter = Control.MOUSE_FILTER_IGNORE
	field.clip_contents = true
	slot.add_child(field)
	field.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	return field

var localize: Callable

func _text(zh: String, en: String) -> String:
	return localize.call(zh, en) if localize.is_valid() else (en if english else zh)

func _style_frame(frame: Panel, background: Color):
	var style = StyleBoxFlat.new()
	style.bg_color = background
	style.border_color = background.lerp(Color("7da6a3"), 0.50)
	style.set_border_width_all(1)
	style.set_corner_radius_all(12)
	style.shadow_color = Color(0.02, 0.06, 0.09, 0.5)
	style.shadow_size = 10
	style.shadow_offset = Vector2(0, 4)
	frame.add_theme_stylebox_override("panel", style)
	frame.modulate.a = 0.3
	frame.create_tween().tween_property(frame, "modulate:a", 1.0, 0.16)

func _restart_prompt(frame: Panel, message: String, font_size: int, restart: Callable):
	var box := VBoxContainer.new()
	box.alignment = BoxContainer.ALIGNMENT_CENTER
	box.mouse_filter = Control.MOUSE_FILTER_IGNORE
	frame.add_child(box)
	box.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	box.offset_left = 12
	box.offset_right = -12

	var title := Label.new()
	title.text = message
	title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	title.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	title.add_theme_font_size_override("font_size", font_size)
	title.add_theme_color_override("font_color", Color(1, 0.2, 0.2))
	box.add_child(title)

	var button := Button.new()
	button.text = _text("↻ 重新开始", "↻ Restart")
	button.flat = true
	button.custom_minimum_size = Vector2(100, 28)
	button.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	button.add_theme_font_size_override("font_size", 14)
	button.add_theme_color_override("font_color", Color(0.8, 0.8, 0.9))
	button.pressed.connect(restart)
	box.add_child(button)

func _close():
	queue_free()
