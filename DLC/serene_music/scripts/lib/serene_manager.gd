extends Node

const SETTING_TEXT := {
	"da": {"title": "Stille toner", "toggle": "Spil stille toner"},
	"nb": {"title": "Stille toner", "toggle": "Spill stille toner"},
	"sv": {"title": "Stilla toner", "toggle": "Spela stilla toner"},
	"fi": {"title": "Hiljaiset sävelet", "toggle": "Soita hiljaisia säveliä"},
	"id": {"title": "Musik Teduh", "toggle": "Putar musik teduh"},
	"ms": {"title": "Alunan Tenang", "toggle": "Mainkan alunan tenang"},
	"th": {"title": "ท่วงทำนองสงบ", "toggle": "เปิดใช้ท่วงทำนองสงบ"},
	"vi": {"title": "Giai điệu tĩnh lặng", "toggle": "Phát giai điệu tĩnh lặng"},
	"bg": {"title": "Тиха музика", "toggle": "Използвай тиха музика"},
}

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
var setting_title: String

func configure(bridge: Object, playlist: Array[AudioStream]) -> void:
	_reset_streak()
	b = bridge
	tracks = playlist
	use_serene = b.get_setting("serene_music", "use_serene", "false") == "true"
	setting_title = "set.serene_music"
	if not b.has_method("mod_text") or b.mod_text(setting_title) == setting_title:
		var lang := str(b.get_lang())
		setting_title = SETTING_TEXT[lang].title if SETTING_TEXT.has(lang) else _legacy_text("安详配乐", "Serene Music", "Умиротворяющая музыка")
	b.register_setting("serene_music", setting_title, _render_setting)
	_apply.call_deferred()

func _legacy_text(chinese: String, english: String, russian: String) -> String:
	match str(b.get_lang()):
		"zh", "zh_TW", "lzh": return chinese
		"ru": return russian
	return english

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

func _setting_text() -> String:
	if b.has_method("mod_text"):
		var label: String = b.mod_text("set.use_serene_music")
		if not label.is_empty() and label != "set.use_serene_music": return label
		# Older catalogs already localize the playlist title, which also labels the toggle.
		if b.get_lang() not in ["zh", "en", "ru"]:
			var title: String = b.mod_text("set.serene_music")
			if not title.is_empty() and title != "set.serene_music": return title
	return _legacy_text("使用安详配乐", "Use Serene Music", "Включить умиротворяющую музыку")

func _render_setting(parent: Container, height: float) -> void:
	var control := CheckButton.new()
	var lang := str(b.get_lang())
	if SETTING_TEXT.has(lang):
		control.text = SETTING_TEXT[lang].toggle
		# SettingsSheet creates the registered heading just before calling this renderer.
		var heading := parent.get_child(-1) as Label if parent.get_child_count() > 0 else null
		if heading != null and (heading.text == setting_title or (b.has_method("mod_text") and heading.text == b.mod_text(setting_title))):
			heading.text = SETTING_TEXT[lang].title
	else:
		control.text = _setting_text()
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
