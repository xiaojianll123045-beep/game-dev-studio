extends RefCounted

# Authoring dimensions in millimetres. Bake once, one surface per finish.
static var _mesh: ArrayMesh
static var _batches: Dictionary = {}
static var _frame := Transform3D.IDENTITY
const GOLD := "mffc451"
const LIGHT := "mffe9a5"
const STEEL := "mcadce1"
const INK := "s192332"
const FACE := Vector3(90, 0, 0)

static func visual_bounds() -> Vector3:
	return _baked_mesh().get_aabb().size

static func _baked_mesh() -> ArrayMesh:
	if _mesh == null:
		_sculpt()
		_mesh = ArrayMesh.new()
		for key: String in _batches:
			var mat := StandardMaterial3D.new()
			mat.albedo_color = Color.from_string(key.substr(1), Color.WHITE)
			mat.roughness = 0.29 if key[0] == "m" else 0.52
			mat.metallic = 0.63 if key[0] == "m" else 0.0
			if key[0] == "g":
				mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
				mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
				mat.roughness = 0.14
				mat.metallic_specular = 0.12
				mat.depth_draw_mode = BaseMaterial3D.DEPTH_DRAW_DISABLED
			if key[0] == "e":
				mat.emission_enabled = true
				mat.emission = mat.albedo_color
				mat.emission_energy_multiplier = 0.62
			var batch: SurfaceTool = _batches[key]
			batch.set_material(mat)
			batch.commit(_mesh)
		_batches.clear()
	return _mesh

static func build_node(ctx: Dictionary) -> Node3D:
	var node := MeshInstance3D.new()
	node.mesh = _baked_mesh()
	var bounds := node.mesh.get_aabb()
	node.position = -Vector3(bounds.get_center().x, bounds.position.y, bounds.get_center().z)
	node.name = "PixelVault"
	node.set_meta("anchor_tag", ctx.get("anchor_tag", ""))
	return node

static func _put(key: String, mesh: Mesh, p: Vector3, rot: Vector3) -> void:
	if not _batches.has(key):
		var fresh := SurfaceTool.new()
		fresh.begin(Mesh.PRIMITIVE_TRIANGLES)
		_batches[key] = fresh
	var t := _frame * Transform3D(Basis.from_euler(rot * (PI / 180.0)), p)
	t.origin *= 0.001
	var batch: SurfaceTool = _batches[key]
	# Uniform bake keeps the contact plane at zero and the host transform free.
	batch.append_from(mesh, 0, t.scaled(Vector3.ONE * 0.79))

static func _box(k: String, p: Vector3, size: Vector3, r := Vector3.ZERO) -> void:
	var b := BoxMesh.new()
	b.size = size * 0.001
	_put(k, b, p, r)

static func _oval(k: String, p: Vector3, size: Vector3, r := Vector3.ZERO) -> void:
	var s := SphereMesh.new()
	s.radius = 0.5
	s.height = 1.0
	s.radial_segments = 24
	s.rings = 12
	var data := s.get_mesh_arrays()
	var verts: PackedVector3Array = data[Mesh.ARRAY_VERTEX]
	var norms: PackedVector3Array = data[Mesh.ARRAY_NORMAL]
	for i in verts.size():
		verts[i] *= size * 0.001
		norms[i] = (norms[i] / size).normalized()
	data[Mesh.ARRAY_VERTEX] = verts
	data[Mesh.ARRAY_NORMAL] = norms
	var o := ArrayMesh.new()
	o.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, data)
	_put(k, o, p, r)

static func _disc(k: String, p: Vector3, radius: float, h: float, r := Vector3.ZERO, top := -1.0, sides := 32) -> void:
	var c := CylinderMesh.new()
	c.bottom_radius = radius * 0.001
	c.top_radius = (radius if top < 0 else top) * 0.001
	c.height = h * 0.001
	c.radial_segments = sides
	_put(k, c, p, r)

static func _rod(k: String, a: Vector3, b: Vector3, radius: float) -> void:
	_disc(k, (a + b) * 0.5, radius, a.distance_to(b), Quaternion(Vector3.UP, a.direction_to(b)).get_euler() * (180.0 / PI), -1, 12)

static func _sculpt() -> void:
	var ivory := "seadbb7"
	_box(INK,Vector3(0,45,0),Vector3(940,90,640))
	_box(GOLD,Vector3(0,98,0),Vector3(910,16,612))
	_box("s754530",Vector3(0,199,0),Vector3(880,186,590))
	_box(INK,Vector3(0,312,0),Vector3(934,40,632))
	# Keep the overhead sight line open through the single convex glazing shell.
	for edge: int in [-1,1]:
		_box(STEEL,Vector3(0,1040,edge*291),Vector3(920,20,34))
		_box(STEEL,Vector3(edge*443,1040,0),Vector3(34,20,548))
	_box("gb0f5ff0e",Vector3(0,681,0),Vector3(900,698,596))
	for s: int in [-1,1]:
		for z: int in [-294,294]:
			_box(STEEL,Vector3(s*448,681,z),Vector3(9,698,9))
		_box(GOLD,Vector3(0,681+s*341,300),Vector3(890,12,10))
		_box(INK,Vector3(s*207,200,297),Vector3(374,126,6))
		_box(GOLD,Vector3(s*207,223,308),Vector3(120,16,16))
	_disc(ivory,Vector3(-76,381,-88),183,98,Vector3.ZERO,145)
	_box("sada082",Vector3(-76,679,-168),Vector3(498,410,220))
	_box(ivory,Vector3(-76,697,-12),Vector3(622,534,202))
	for i in 11:
		_box(INK,Vector3(-290+i*42,965,-44),Vector3(11,2,70))
	_box("s716964",Vector3(-76,727,99),Vector3(552,406,20))
	_box(INK,Vector3(-76,727,112),Vector3(512,366,10))
	_oval("e094859",Vector3(-76,727,115),Vector3(500,352,64))
	# Narrow chords follow the convex phosphor surface.
	for row in range(-8,9,2):
		var dy := row*16.0
		var arc := sqrt(1.0-pow(dy/176.0,2.0))
		for col in range(-3,4):
			var u := col*0.24
			_box("e105062",Vector3(-76+250*u*arc,727+dy,115+32*arc*sqrt(1.0-u*u)),Vector3(60*arc,4,4),Vector3(0,u*10,0))
	for i in 4:
		_box("e95ffe3",Vector3(-148+i*30,855,141),Vector3(22,11,14))
	var sprite := ["01100110","11111111","11111111","01111110","00111100","00011000"]
	for y in 6:
		for x in 8:
			if sprite[y][x] == "1":
				_box("eff5664",Vector3(-188+x*32,807-y*32,148),Vector3(32,32,20))
	for i in 3:
		_disc(INK,Vector3(58+i*54,483,100),19,22,FACE)
	_disc("e50ff9a",Vector3(-312,483,94),9,10,FACE)
	_box(INK,Vector3(-87,371,207),Vector3(370,78,78))
	_frame = Transform3D(Basis(Vector3.RIGHT,-0.6),Vector3(-87,429,209))
	_box(ivory,Vector3(0,0,0),Vector3(364,145,36))
	_box(INK,Vector3(0,0,21),Vector3(345,118,6))
	_box("s84909a",Vector3(-107,0,30),Vector3(88,28,12))
	_box("s84909a",Vector3(-107,0,31),Vector3(28,88,14))
	for s: int in [-1,1]:
		_disc("sef3844" if s > 0 else "s398bff",Vector3(108+s*27,s*12,30),22,12,FACE)
		_box(STEEL,Vector3(s*18,-22,27),Vector3(23,9,6))
	_frame = Transform3D.IDENTITY
	_box("s697184",Vector3(326,447,121),Vector3(176,230,52))
	_box("sffa232",Vector3(326,480,149),Vector3(138,122,4))
	_box(INK,Vector3(326,507,152),Vector3(122,28,4))
	_box("s398bff",Vector3(326,458,152),Vector3(122,43,4))
	_box(ivory,Vector3(326,507,155),Vector3(78,8,3))
	for i in 5:
		_box(INK,Vector3(326,355+i*11,149),Vector3(142,5,4))
