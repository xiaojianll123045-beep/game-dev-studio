extends Node

# Each installed playlist owns its callback, including while a previous host is leaving.
class ListeningStreak extends RefCounted:
	var host: Object
	var rounds := 0

	func _init(bridge: Object) -> void:
		host = bridge

	func finished() -> void:
		if not is_instance_valid(host) or not host.studio_session_ready(): return
		rounds += 1
		if rounds == 5:
			rounds = 0
			host.unlock_achievement("easter_send_off")

var b: Object
var tracks: Array[AudioStream] = []
var use_serene := false
var streak: ListeningStreak
var last_host: Object

func configure(bridge: Object, playlist: Array[AudioStream]) -> void:
	_reset_streak()
	b = bridge
	tracks = playlist
	use_serene = b.get_setting("serene_music", "use_serene", "false") == "true"
	b.register_setting("serene_music", "安详配乐" if b.get_lang() == "zh" else "Serene Music", _render_setting)
	_apply.call_deferred()

func _process(_delta: float) -> void:
	if Engine.has_singleton("ModBridge"):
		var host := Engine.get_singleton("ModBridge")
		if host != last_host and host.has_method("dlc_api_version"):
			b = host
			_apply()

func _reset_streak() -> void:
	if streak != null:
		streak.host = null
		streak = null

func _apply() -> void:
	_reset_streak()
	if not is_instance_valid(b): return
	var success: bool
	if b.studio_session_ready():
		var selected: Array[AudioStream] = []
		var finished := Callable()
		if use_serene:
			selected = tracks
			streak = ListeningStreak.new(b)
			finished = streak.finished
		success = b.audio_set_studio_bgm(selected, finished)
	else:
		success = b.audio_set_menu_bgm(tracks[0] if use_serene else null)
	if success: last_host = b

func _render_setting(parent: Container, height: float) -> void:
	var control := CheckButton.new()
	control.text = "使用安详配乐" if b.get_lang() == "zh" else "Use Serene Music"
	control.custom_minimum_size.y = height
	var ink := Color("1d303b")
	for state: String in ["font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color"]:
		control.add_theme_color_override(state, ink)
	control.add_theme_color_override("font_disabled_color", Color("52646a"))
	control.add_theme_color_override("button_checked_color", Color("176b5e"))
	control.add_theme_color_override("button_unchecked_color", Color("677975"))
	control.button_pressed = use_serene
	control.toggled.connect(func(enabled: bool) -> void:
		use_serene = enabled
		b.set_setting("serene_music", "use_serene", "true" if enabled else "false")
		_apply())
	parent.add_child(control)
