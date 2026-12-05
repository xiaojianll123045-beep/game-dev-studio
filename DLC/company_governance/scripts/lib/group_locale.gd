extends RefCounted

var _language: Callable
var _folder: String
var _tables := {}


func _init(dlc_folder: String, get_language: Callable) -> void:
	_language = get_language
	_folder = dlc_folder.path_join("locales")


func text(key: String) -> String:
	var language := str(_language.call())
	var priority := ["zh", "en"] if language in ["zh", "zh_TW", "lzh"] else ["en", "zh"]
	if language not in priority: priority.push_front(language)
	for code: String in priority:
		if not _tables.has(code):
			var path := _folder.path_join(code + ".json")
			_tables[code] = _read(path) if FileAccess.file_exists(path) else {}
		if _tables[code].has(key): return _tables[code][key]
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
