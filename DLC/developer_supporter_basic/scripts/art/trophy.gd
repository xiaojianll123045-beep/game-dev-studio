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
			if key in [GOLD, LIGHT, "ma35a11"]:
				mat.metallic = 0.72
				mat.roughness = 0.23 if key == LIGHT else 0.30
				mat.emission_enabled = true
				mat.emission = mat.albedo_color
				mat.emission_energy_multiplier = 0.19 if key == LIGHT else 0.12
			if key[0] == "g":
				mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
				mat.roughness = 0.14
				mat.metallic_specular = 0.72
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
	node.name = "FirstEdition"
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
	batch.append_from(mesh, 0, t.scaled(Vector3.ONE * 0.94))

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
	_box("s311c20", Vector3(0,18,0), Vector3(384,36,316))
	_box(GOLD, Vector3(0,42,0), Vector3(366,12,300))
	_box("s653426", Vector3(0,98,0), Vector3(340,100,274))
	_box("s283041", Vector3(0,165,0), Vector3(364,34,294))
	_box(LIGHT, Vector3(0,98,141), Vector3(268,74,8))
	_box(GOLD, Vector3(0,98,146), Vector3(256,62,2))
	_box("ma35a11",Vector3(0,146,0),Vector3(350,6,284))
	_box(LIGHT,Vector3(0,177,0),Vector3(366,5,296))
	_disc("ma35a11",Vector3(0,206,0),117,8,Vector3.ZERO,105)
	_disc(LIGHT,Vector3(0,612,0),166,10,Vector3.ZERO,176,48)
	_disc("ma35a11",Vector3(0,621,0),174,6)
	_disc(LIGHT,Vector3(0,548,139),61,12,FACE)
	# Pixel-cut 001 on a polished inset.
	for x: int in [-40,0]:
		for side: int in [-1,1]:
			_box(INK, Vector3(x+side*12,98,148), Vector3(6,36,2))
			_box(INK, Vector3(x,98+side*15,148), Vector3(18,6,2))
	_box(INK, Vector3(40,98,148), Vector3(8,36,2))
	_box(INK, Vector3(32,112,148), Vector3(8,8,2))
	var profile := [[182,118],[202,118],[224,69],[244,56],[282,32],[339,28],[363,51],[386,53],[418,92],[465,121],[524,141],[608,159],[623,172],[641,172],[658,142],[672,96],[681,36],[706,26]]
	for i in range(1,profile.size()):
		var a: Array = profile[i-1]
		var b: Array = profile[i]
		_disc(LIGHT if i in [1,6,12,16] else GOLD, Vector3(0,(a[0]+b[0])*0.5,0), a[1], b[0]-a[0], Vector3.ZERO, b[1], 48)
	for side: int in [-1,1]:
		var prev := Vector3(99*side,441,0)
		for i in range(1,21):
			var u := i/20.0
			var point := Vector3(side*(99+59*u+119*sin(PI*u)),441+149*u+67*sin(PI*u),0)
			_rod(GOLD,prev,point,18)
			_oval(GOLD,point,Vector3.ONE*36)
			prev = point
		_oval(LIGHT,Vector3(side*111,98,148),Vector3(12,12,6))
	_disc(INK,Vector3(0,548,145),55,18,FACE)
	_box(LIGHT,Vector3(0,548,157),Vector3(68,27,6))
	for side: int in [-1,1]:
		_oval(LIGHT,Vector3(side*29,540,157),Vector3(26,40,12),Vector3(0,0,side*24))
		_disc(INK,Vector3(side*27,548,164),6,3,FACE)
	for i in 9:
		var width: int = [1,3,3,9,7,5,7,7,7][i]
		if i < 7:
			_box(LIGHT if i < 4 else GOLD,Vector3(0,842-i*16,0),Vector3(width*19,16,62))
		else:
			for s: int in [-1,1]:
				_box(GOLD,Vector3(s*40,842-i*16,0),Vector3(32,16,62))
	_disc(GOLD,Vector3(0,719,0),25,42)
