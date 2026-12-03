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
