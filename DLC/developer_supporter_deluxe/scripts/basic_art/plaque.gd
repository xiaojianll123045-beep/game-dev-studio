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
	node.name = "Laurel"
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
	# Uniform shelf bake keeps the contact plane at zero and the host transform free.
	batch.append_from(mesh, 0, t.scaled(Vector3.ONE * 1.05))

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
	_box("s3c2020",Vector3(0,29,0),Vector3(616,58,326))
	_box(GOLD,Vector3(0,67,0),Vector3(586,18,300))
	_box(INK,Vector3(0,96,0),Vector3(550,40,270))
	_box("s693a25",Vector3(0,270,-65),Vector3(224,308,82))
	_box(LIGHT,Vector3(0,45,0),Vector3(618,5,328))
	_box("ma35a11",Vector3(0,82,0),Vector3(564,10,283))
	# Layered shield plates with clipped shoulders and a pointed heel.
	var corners := [Vector3(0,850,0),Vector3(361,774,0),Vector3(327,427,0),Vector3(246,297,0),Vector3(0,132,0),Vector3(-246,297,0),Vector3(-327,427,0),Vector3(-361,774,0)]
	var center := Vector3(0,522,0)
	for layer in 4:
		var k: String = ["s572820",GOLD,"ma35a11",INK][layer]
		var depth := 60 if layer == 0 else 9
		var face := center+Vector3(0,0,34+9*layer)
		var back := Vector3(0,0,-depth)
		for i in 8:
			var a: Vector3 = face+(corners[i]-center)*(1.0-layer*0.066)
			var b: Vector3 = face+(corners[(i+1)%8]-center)*(1.0-layer*0.066)
			_plates(k,[face,a,b,face+back,b+back,a+back,a,a+back,b,b,a+back,b+back])
	_disc(GOLD,Vector3(0,569,72),162,22,FACE)
	_disc("s7b3020",Vector3(0,569,87),145,8,FACE)
	_disc(LIGHT,Vector3(0,569,91),136,5,FACE)
	_disc("ma35a11",Vector3(0,569,95),129,5,FACE)
	for i in 10:
		var a := TAU*i/10
		var b := TAU*(i+1)/10
		var origin := Vector3(0,569,97)
		_plates("ma35a11",[origin+Vector3(0,0,21),origin+Vector3(sin(a),cos(a),0)*(79 if i%2 else 150),origin+Vector3(sin(b),cos(b),0)*(150 if i%2 else 79)])
		_plates(GOLD if i%2 else LIGHT,[origin+Vector3(0,0,78),origin+Vector3(sin(a),cos(a),0)*(72 if i%2 else 145),origin+Vector3(sin(b),cos(b),0)*(145 if i%2 else 72)])
	for s: int in [-1,1]:
		var stem := Vector3(s*129,398,68)
		for i in 7:
			var tip := Vector3(s*(178+44*sin(i*0.47)),435+42*i,68)
			_rod(GOLD,stem,tip,5)
			_oval(GOLD,tip+Vector3(-s*19,6,-1),Vector3(22,53,12),Vector3(0,0,s*41))
			stem = tip
			_oval(LIGHT,Vector3(s*(178+44*sin(i*0.47)),435+42*i,68),Vector3(30,64,16),Vector3(0,0,s*(42-i*11)))
		_box(GOLD,Vector3(0,361+s*13,66),Vector3(235+s*40,9,10))

static func _plates(k: String, points: Array) -> void:
	var st := SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)
	for v: Vector3 in points:
		st.add_vertex(v*0.001)
	st.generate_normals()
	st.index()
	_put(k,st.commit(),Vector3.ZERO,Vector3.ZERO)
