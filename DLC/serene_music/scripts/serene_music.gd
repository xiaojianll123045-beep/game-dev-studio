extends Node

var dlc_folder := ""

func OnLoad(_game: Node, bridge: Object) -> void:
	if bridge == null or not bridge.has_method("dlc_api_version"): return
	var tracks: Array[AudioStream] = []
	for i in range(1, 5):
		var track: AudioStream = bridge.load_mp3(dlc_folder.path_join("assets/%d.mp3" % i))
		if track != null: tracks.append(track)
	if tracks.is_empty(): return
	var manager_name: String = bridge.node_name("serene_music", "manager")
	var root: Window = Engine.get_main_loop().root
	var manager := root.get_node_or_null(manager_name)
	if manager == null:
		manager = Node.new()
		manager.name = manager_name
		manager.set_script(load(dlc_folder.path_join("scripts/lib/serene_manager.gd")))
		root.add_child.call_deferred(manager)
	manager.configure(bridge, tracks)
