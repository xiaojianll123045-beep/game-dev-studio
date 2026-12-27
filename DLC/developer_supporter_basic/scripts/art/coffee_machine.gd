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
			if key == STEEL:
				mat.roughness = 0.38
			if key == "m4dc7a7":
				mat.metallic = 0.19
			if key[0] == "g":
				mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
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
	node.name = "Crema"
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
	batch.append_from(mesh, 0, t.scaled(Vector3.ONE * 0.90))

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
	var mint := "m4dc7a7"
	var china := "sfff2cf"
	_box(INK,Vector3(0,21,0),Vector3(680,42,524))
	_box("s65392a",Vector3(0,195,0),Vector3(654,306,500))
	for i in 20:
		_box("s945939",Vector3(i*32-304,195,254),Vector3(18,280,8))
	_box(china,Vector3(0,368,0),Vector3(698,40,548))
	_box(STEEL,Vector3(0,413,0),Vector3(614,50,444))
	_box(INK,Vector3(0,440,130),Vector3(510,4,162))
	for i in 17:
		_box(STEEL,Vector3(i*30-240,445,130),Vector3(11,6,156))
	_box(mint,Vector3(0,553,-117),Vector3(590,230,210))
	_box(STEEL,Vector3(0,543,-7),Vector3(510,180,10))
	_box(mint,Vector3(0,708,-39),Vector3(616,168,382))
	_box(STEEL,Vector3(0,786,-36),Vector3(626,18,395))
	for s: int in [-1,1]:
		var x := s*119
		_disc(STEEL,Vector3(x,599,81),59,50)
		_disc(INK,Vector3(x,562,81),43,24)
		_rod(INK,Vector3(x,564,111),Vector3(x+s*53,558,245),18)
		_disc(GOLD,Vector3(x,541,81),13,18)
		_disc(china,Vector3(x,451,91),62,6)
		_disc(china,Vector3(x,481,91),31,54,Vector3.ZERO,47)
		_disc("sbb7338",Vector3(x,509,91),44,3)
		_oval(china,Vector3(x+s*44,485,91),Vector3(36,31,12))
		for leaf: int in [-1,1]:
			_oval(china,Vector3(x+leaf*8,511,101),Vector3(14,3,29),Vector3(0,leaf*31,0))
		_disc("s562619",Vector3(x,521,81),4,23,Vector3.ZERO,6,10)
		_disc(INK,Vector3(x,704,162),37,20,FACE)
		_disc(STEEL,Vector3(x,704,180),29,16,FACE)
		_disc("effa443",Vector3(x+s*68,704,157),10,10,FACE)
		_rod(STEEL,Vector3(s*254,795,-174),Vector3(s*254,861,-174),8)
		_rod(STEEL,Vector3(s*254,861,-174),Vector3(s*254,861,76),8)
		_rod(STEEL,Vector3(s*254,861,76),Vector3(s*254,795,76),8)
	_rod(STEEL,Vector3(-254,861,-174),Vector3(254,861,-174),8)
	_disc(GOLD,Vector3(0,706,164),68,24,FACE)
	_disc(china,Vector3(0,706,178),58,4,FACE)
	for i in range(-4,5):
		var axis := Vector3(sin(i*0.51),cos(i*0.51),0)
		_rod(INK,Vector3(0,706,182)+axis*36,Vector3(0,706,182)+axis*45,2)
	_rod("sc22927",Vector3(0,706,183),Vector3(30,738,183),5)
	_rod(STEEL,Vector3(235,628,77),Vector3(278,548,169),10)
	_rod(STEEL,Vector3(278,548,169),Vector3(278,471,169),9)
	_disc("gc0e9df35",Vector3(-139,866,-35),56,142,Vector3.ZERO,88)
	_disc(INK,Vector3(-139,943,-35),90,14)
	_disc("s341a14",Vector3(-139,850,-35),52,108,Vector3.ZERO,66)
	_disc(INK,Vector3(0,706,186),7,6,FACE)
	for i in 32:
		_oval("s562619" if i%3 else "s341a14",Vector3(-139+56*cos(i*2.4),838+i*2.5,-35+56*sin(i*2.4)),Vector3(29,19,18),Vector3(0,-137*i,31))
	for x: int in [17,149]:
		for i in 2:
			var y := 829+i*69
			_disc(china,Vector3(x,y,12),31,68,Vector3.ZERO,45)
			_disc("sbb9671",Vector3(x,y+34,12),37,3)
			_oval(china,Vector3(x+45,y,12),Vector3(48,44,17))
