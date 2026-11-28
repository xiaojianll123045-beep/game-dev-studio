extends SceneTree

func _initialize() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() < 3 or not ProjectSettings.load_resource_pack(args[0]):
		push_error("Could not mount the localization test pack")
		quit(1)
		return
	var failed := false
	for index in range(2, args.size()):
		var path := "res://" + args[index]
		var remap := FileAccess.file_exists(path + ".remap")
		# Follow Loc.Init's FileExists -> Open(Read) -> GetAsText path exactly.
		var file := FileAccess.open(path, FileAccess.READ) if FileAccess.file_exists(path) else null
		if file == null:
			push_error("%s unreadable by FileAccess (.remap=%s)" % [path, remap])
			failed = true
			continue
		var output := FileAccess.open(args[1].path_join("%d.json" % (index - 2)), FileAccess.WRITE)
		if output == null or not output.store_string(file.get_as_text()):
			push_error("Cannot save readback for " + path)
			failed = true
			continue
		print("%s readable (%d bytes, .remap=%s)" % [path, file.get_length(), remap])
	quit(1 if failed else 0)
