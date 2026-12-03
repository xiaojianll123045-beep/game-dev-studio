extends RefCounted

var _language: Callable
var _en: Dictionary
var _zh: Dictionary


func _init(dlc_folder: String, get_language: Callable) -> void:
	_language = get_language
	var folder := dlc_folder.path_join("locales")
	_en = _read(folder.path_join("en.json"))
	_zh = _read(folder.path_join("zh.json"))


func text(key: String) -> String:
	if _language.call() == "zh" and _zh.has(key):
		return _zh[key]
	if _en.has(key):
		return _en[key]
	if _zh.has(key):
		return _zh[key]
	push_warning("Unknown group management text key: " + key)
	return key


func _read(path: String) -> Dictionary:
	var file := FileAccess.open(path, FileAccess.READ)
	if file == null:
		push_warning("Cannot open %s: %s" % [path, error_string(FileAccess.get_open_error())])
		return {}
	var json := JSON.new()
	var error := json.parse(file.get_as_text())
	if error != OK:
		push_warning("%s:%d: %s" % [path, json.get_error_line(), json.get_error_message()])
		return {}
	if not json.data is Dictionary:
		push_warning("Expected a translation dictionary in " + path)
		return {}
	var entries: Dictionary = json.data
	for key in entries.keys():
		if not entries[key] is String or entries[key].strip_edges().is_empty():
			push_warning("Invalid group management text in %s: %s" % [path, key])
			entries.erase(key)
	return entries
