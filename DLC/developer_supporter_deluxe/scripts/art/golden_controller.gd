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
				mat.metallic_specular = 0.12
				mat.depth_draw_mode = BaseMaterial3D.DEPTH_DRAW_DISABLED
			if key[0] in ["e", "j", "g"]:
				mat.emission_enabled = true
				mat.emission = mat.albedo_color
				mat.emission_energy_multiplier = 0.38 if key[0] == "j" else 0.68
				mat.roughness = 0.18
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
	node.name = "GoldenArcade"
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
	batch.append_from(mesh, 0, t.scaled(Vector3.ONE * 1.84))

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

# Stations: height, half width, rear, nose, corner cut.
static func _loft(k: String, stations: Array) -> void:
	var st := SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)
	var last: Array = []
	for row: Array in stations:
		var y: float = row[0]
		var x: float = row[1]
		var a: float = row[2]
		var b: float = row[3]
		var c: float = row[4]
		var ring := [Vector3(-x+c,y,b),Vector3(x-c,y,b),Vector3(x,y,b-c),Vector3(x,y,a+c),Vector3(x-c,y,a),Vector3(-x+c,y,a),Vector3(-x,y,a+c),Vector3(-x,y,b-c)]
		if not last.is_empty():
			for i in 8:
				var j := (i+1)%8
				for v: Vector3 in [last[i],ring[i],ring[j],last[i],ring[j],last[j]]:
					st.add_vertex(v*0.001)
		if last.is_empty() or row == stations.back():
			for i in range(1,7):
				for index: int in ([0,i,i+1] if last.is_empty() else [0,i+1,i]):
					st.add_vertex(ring[index]*0.001)
		last = ring
	st.generate_normals()
	st.index()
	_put(k,st.commit(),Vector3.ZERO,Vector3.ZERO)

static func _sculpt() -> void:
	var basalt := "s343946"
	var amber := "ma35a11"
	_loft(basalt,[[0,948,-498,498,184],[135,948,-498,498,184],[166,902,-460,460,165]])
	_loft(GOLD,[[166,902,-460,460,165],[198,902,-460,460,165]])
	_loft(INK,[[198,698,-322,322,108],[582,658,-302,302,103]])
	_loft(LIGHT,[[582,682,-315,315,124],[622,682,-315,315,124]])
	_box(GOLD,Vector3(0,392,326),Vector3(867,236,33))
	_box(amber,Vector3(0,392,346),Vector3(802,176,7))
	for i in 3:
		_box(LIGHT,Vector3(0,348+i*44,352),Vector3(383+i*105,15,6))
	_disc(basalt,Vector3(0,784,0),287,324,Vector3.ZERO,148,8)
	_disc(GOLD,Vector3(0,968,0),161,44,Vector3.ZERO,161,8)
	for s: int in [-1,1]:
		for z: int in [-298,298]:
			_disc(INK,Vector3(762*s,219,z),67,42)
			_disc("gffb84019",Vector3(762*s,470,z),46,440,Vector3.ZERO,155,20)
			_disc("effc064",Vector3(762*s,246,z),51,12)
		_rod(GOLD,Vector3(s*76,973,0),Vector3(s*481,1660,46),65)
	_frame = Transform3D(Basis(Vector3.RIGHT,deg_to_rad(-28.0)),Vector3(0,1996,-68))
	_oval(GOLD,Vector3(0,0,0),Vector3(1670,796,450))
	_oval(LIGHT,Vector3(0,263,0),Vector3(1140,271,345))
	for s: int in [-1,1]:
		_grip(s)
		_oval(amber,Vector3(517*s,317,-150),Vector3(281,275,157),Vector3(-24,0,0))
		_oval(amber,Vector3(s*477,381,-41),Vector3(423,247,275))
		_oval(LIGHT,Vector3(s*477,413,-24),Vector3(386,189,247))
		_disc(amber,Vector3(s*498,67,155),251,98,FACE)
		_disc(LIGHT,Vector3(s*498,67,210),231,18,FACE)
		_disc(amber,Vector3(s*233,-202,185),146,98,FACE)
		_disc(INK,Vector3(s*233,-202,234),123,22,FACE)
		_disc(GOLD,Vector3(s*233,-202,272),64,58,FACE)
		_oval(INK,Vector3(s*233,-202,316),Vector3(215,215,92))
		_disc(LIGHT,Vector3(s*233,-202,361),78,14,FACE)
		for notch in 12:
			var angle := TAU*notch/12.0
			_disc(INK,Vector3(s*233+62*cos(angle),-202+62*sin(angle),369),8,4,FACE,-1,8)
		_box(amber,Vector3(104*s,79,230),Vector3(113,47,31),Vector3(0,0,16))
	_disc(amber,Vector3(0,202,192),93,54,FACE)
	_disc(INK,Vector3(0,202,221),79,12,FACE)
	_disc("effebce",Vector3(0,202,231),59,10,FACE,-1,4)
	_box(INK,Vector3(-498,67,260),Vector3(368,121,82))
	_box(INK,Vector3(-498,67,261),Vector3(121,368,84))
	for i in 4:
		var a := PI*i/2
		var axis := Vector3(cos(a),sin(a),0)
		_box(INK,Vector3(-498,67,302)+axis*129,Vector3(110,116,22),Vector3(0,-11,90*i))
		var p := Vector3(498+134*cos(a),67+134*sin(a),222)
		var jewel: String = ["jef2242","j22d280","j276bff","jffcb24"][i]
		_disc(amber,p,87,46,FACE)
		_oval(jewel,p+Vector3(0,0,39),Vector3(161,161,120))
		_oval("effebce",p+Vector3(-21,26,94),Vector3(38,25,14))
	_frame = Transform3D.IDENTITY

# Sweep elliptical sections along the palm, narrowing below the thumb.
static func _grip(side: int) -> void:
	var st := SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)
	var previous := PackedVector3Array()
	for row: Vector4 in [Vector4(-821,751,0,0),Vector4(-800,751,82,77),Vector4(-746,749,142,126),Vector4(-646,740,174,159),Vector4(-462,683,194,174),Vector4(-278,625,239,194),Vector4(-61,576,282,220),Vector4(109,548,273,208),Vector4(249,520,212,151),Vector4(342,488,98,95),Vector4(360,488,0,0)]:
		var ring := PackedVector3Array()
		for i in 24:
			var angle := TAU*i/24.0
			ring.append(Vector3(side*row.y+row.z*sin(angle),row.x,row.w*cos(angle))*0.001)
		if not previous.is_empty():
			for i in 24:
				var j := (i+1)%24
				if ring[i] != ring[j]:
					st.add_vertex(previous[i])
					st.add_vertex(ring[i])
					st.add_vertex(ring[j])
				if previous[i] != previous[j]:
					st.add_vertex(previous[i])
					st.add_vertex(ring[j])
					st.add_vertex(previous[j])
		previous = ring
	st.generate_normals()
	st.index()
	_put(GOLD,st.commit(),Vector3.ZERO,Vector3.ZERO)
