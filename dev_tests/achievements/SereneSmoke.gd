extends SceneTree

class FakeBridge extends Node:
	var studio := true
	var enabled := true
	var awards: Array[String] = []
	var finished: Callable
	var render_setting: Callable

	func get_setting(_pack, _id, _fallback): return "true" if enabled else "false"
	func set_setting(_pack, _id, value): enabled = value == "true"
	func get_lang(): return "zh"
	func register_setting(_pack, _label, render): render_setting = render
	func dlc_api_version(): return 1
	func studio_session_ready(): return studio
	func audio_set_menu_bgm(_track): return true
	func audio_set_studio_bgm(_tracks, callback):
		finished = callback
		return true
	func unlock_achievement(id): awards.append(id)

class JapaneseBridge extends FakeBridge:
	var title_key := ""
	var switch_translation := ""
	func get_lang(): return "ja"
	func mod_text(key):
		if key == "set.serene_music": return "安らぎの調べ"
		if key == "set.use_serene_music" and switch_translation != "": return switch_translation
		return key
	func register_setting(_pack, label, render):
		title_key = label
		render_setting = render

func _initialize():
	run.call_deferred()

func run():
	var music = load("res://DLC/serene_music/scripts/lib/serene_manager.gd").new()
	var first := FakeBridge.new()
	var second := FakeBridge.new()
	var menu := FakeBridge.new()
	menu.studio = false
	for node in [first, second, menu, music]: root.add_child(node)
	var tracks: Array[AudioStream] = [AudioStreamGenerator.new()]
	music.configure(first, tracks)
	await process_frame
	var settings := VBoxContainer.new()
	root.add_child(settings)
	first.render_setting.call(settings, 32)
	var toggle: CheckButton = settings.get_child(0)
	if toggle.text != "使用安详配乐": return fail("legacy Chinese switch lost its label")
	var japanese := JapaneseBridge.new()
	root.add_child(japanese)
	music.configure(japanese, tracks)
	japanese.render_setting.call(settings, 32)
	if japanese.title_key != "set.serene_music" or settings.get_child(1).text != "安らぎの調べ":
		return fail("missing Japanese switch should use the localized playlist title")
	japanese.switch_translation = "安らぎの調べを使う"
	japanese.render_setting.call(settings, 32)
	if settings.get_child(2).text != japanese.switch_translation: return fail("official switch key was ignored")
	music.configure(first, tracks)
	await process_frame
	var previous := first.finished
	# Keep detached receivers alive to deliver late events from the previous player.
	var retired_receivers: Array[Object] = [previous.get_object()]
	for i in 4: previous.call()
	toggle.button_pressed = false
	previous.call()
	toggle.button_pressed = true
	previous.call()
	for i in 4: first.finished.call()
	if not first.awards.is_empty(): return fail("interrupted playlist unlocked early")
	previous = first.finished
	retired_receivers.append(previous.get_object())
	music.configure(menu, tracks)
	previous.call()
	await process_frame
	previous.call()
	if not menu.awards.is_empty() or not first.awards.is_empty(): return fail("menu counted a studio finish")
	Engine.register_singleton("ModBridge", second)
	await process_frame
	await process_frame
	previous.call()
	for i in 4: second.finished.call()
	if not second.awards.is_empty(): return fail("studio inherited an earlier finish")
	second.finished.call()
	Engine.unregister_singleton("ModBridge")
	if second.awards != ["easter_send_off"]: return fail("fifth finish in the new studio")
	print("SERENE ACHIEVEMENT PASS")
	quit()

func fail(reason: String):
	push_error(reason)
	quit(1)
