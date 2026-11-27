extends SceneTree

class FakeBridge extends Node:
    var awards = []
    func unlock_achievement(id): awards.append(id)

func _initialize():
    call_deferred("run")

func run():
    var music = load("res://DLC/serene_music/scripts/lib/serene_manager.gd").new()
    var bridge = FakeBridge.new()
    var studio = Node.new()
    var sound = Node.new()
    sound.name = "SoundManager"
    studio.add_child(sound)
    root.add_child(studio)
    root.add_child(bridge)
    root.add_child(music)
    music.b = bridge
    music._gm = studio
    music.serene_tracks = [AudioStreamGenerator.new()]
    music.use_serene = true
    for i in 4: music._on_serene_track_finished()
    if not bridge.awards.is_empty(): quit(1); return
    # Switching the music off breaks the consecutive listening streak.
    music._gm = null
    music.use_serene = false
    music._stop_serene()
    music._on_serene_track_finished()
    music._gm = studio
    music.use_serene = true
    for i in 4: music._on_serene_track_finished()
    if not bridge.awards.is_empty(): quit(1); return
    music._on_serene_track_finished()
    if bridge.awards != ["easter_send_off"]: quit(1); return
    print("SERENE ACHIEVEMENT PASS")
    quit()
