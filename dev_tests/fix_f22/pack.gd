extends SceneTree

func _initialize():
	var args = OS.get_cmdline_user_args()
	var files = FileAccess.get_file_as_string(args[0]).split("\n", false)
	var packer = PCKPacker.new()
	if packer.pck_start(args[1]) != OK:
		quit(1)
		return
	for file in files:
		if packer.add_file("res://" + file, args[2] + "/" + file) != OK:
			printerr(file)
			quit(2)
			return
	quit(packer.flush())
