extends SceneTree

func _initialize() -> void:
	call_deferred("start")

func start() -> void:
	var host := Node.new()
	root.add_child(host)
	if "baseline-state" in OS.get_cmdline_user_args():
		host.add_child(load("res://dev_tests/r2_u08/U08BeforeState.cs").new())
		return
	host.add_child(load("res://dev_tests/r2_u08/U08Window.tscn").instantiate())

