# Invoked by capture_employee.ps1 against an unchanged copy of the base game model.
# godot --headless --path <game> --script <this script> -- <absolute output.json>
extends SceneTree

func _initialize() -> void:
	var target := OS.get_cmdline_user_args()
	if target.size() != 1:
		push_error("Provide the employee template JSON destination."); quit(1); return
	var employee = load("res://CaptureEmployee.cs").new()
	employee.call("BuildReference")
	var parts := []
	var geometry := {}
	var body_index := 0
	for child in employee.get_children():
		if child is MeshInstance3D:
			capture(child, child.transform, "body_%02d" % body_index, parts, geometry)
			body_index += 1
		elif child.name == &"Face":
			for expression in child.get_children():
				capture(expression, child.transform * expression.transform, String(expression.name), parts, geometry)
		elif child.name in [&"UpperArmL", &"UpperArmR"]:
			for part: MeshInstance3D in child.find_children("*", "MeshInstance3D", true, false):
				var pose := part.transform
				var parent := part.get_parent() as Node3D
				while parent != employee:
					pose = parent.transform * pose
					parent = parent.get_parent() as Node3D
				capture(part, pose, "body_%02d" % body_index, parts, geometry)
				body_index += 1
	var file := FileAccess.open(target[0], FileAccess.WRITE)
	if file == null: push_error("Cannot write template"); quit(2); return
	file.store_string(JSON.stringify({"parts":parts, "geometry":geometry}, "", true, true))
	file.close()
	employee.free()
	print("Captured ", body_index, " body meshes and ", parts.size()-body_index, " face pieces.")
	quit()

func v(a: Vector3) -> Array:
	return [a.x,a.y,a.z]

func capture(node: MeshInstance3D, transform: Transform3D, id: String, parts: Array, geometry: Dictionary) -> void:
	var mesh = node.mesh
	var key := "sphere" if mesh is SphereMesh else "box"
	var size: Vector3 = Vector3.ONE * (2*mesh.radius) if mesh is SphereMesh else mesh.size
	if not geometry.has(key):
		var arrays: Array = mesh.surface_get_arrays(0)
		var pos := []; var normals := []
		for vertex in arrays[Mesh.ARRAY_VERTEX]: pos.append(v(vertex/size))
		for normal in arrays[Mesh.ARRAY_NORMAL]: normals.append(v(normal))
		geometry[key] = {"vertices":pos,"normals":normals,"indices":Array(arrays[Mesh.ARRAY_INDEX])}
	parts.append({"id":id,"shape":key,"size":v(size),"origin":v(transform.origin),"basis":[v(transform.basis.x),v(transform.basis.y),v(transform.basis.z)],"color":node.material_override.albedo_color.to_html(false)})

