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

func _text(zh: String, en: String) -> String:
	return en if english else zh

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

func _close():
	queue_free()
