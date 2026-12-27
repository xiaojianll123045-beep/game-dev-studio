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
			if key in ["me42130", "m3fb7b4"]:
				mat.metallic = 0.32
				mat.roughness = 0.22
				mat.clearcoat_enabled = true
				mat.clearcoat = 0.65
				mat.clearcoat_roughness = 0.18
			if key[0] == "g":
				mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
				mat.roughness = 0.14
				mat.metallic_specular = 0.38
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
	node.name = "ScarletComet"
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
	batch.append_from(mesh, 0, t)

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
	var red := "me42130"
	var stripe := "sfff1b3"
	var axle := Vector3(0,0,90)
	_loft(red,[[155,628,-1870,1880,157],[347,660,-2036,2070,135],[542,663,-2040,2040,144],[668,677,-1960,1910,148],[716,828,-1860,1790,176],[754,788,-1610,770,185]])
	_loft("g487dab79",[[754,773,-1590,741,160],[1010,680,-1200,372,134],[1142,620,-963,181,120],[1199,594,-839,98,116]])
	_loft(red,[[1199,613,-870,128,118],[1240,582,-808,81,120],[1260,496,-699,4,120]])
	_box(INK,Vector3(0,383,2071),Vector3(889,187,32))
	_box(INK,Vector3(0,808,439),Vector3(1240,105,282))
	for gauge in 3:
		_disc(STEEL,Vector3(-419+gauge*95,856,292),44,21,FACE)
		_disc("e92d7ce",Vector3(-419+gauge*95,856,279),33,7,FACE)
	for i in 5:
		_box(STEEL,Vector3(0,310+i*36,2091),Vector3(863,10,8))
	for s: int in [-1,1]:
		_oval(red,Vector3(s*731,476,0),Vector3(376,497,2840))
		_box(red,Vector3(s*764,310,0),Vector3(261,270,1690))
		_box(INK,Vector3(s*856,192,0),Vector3(115,55,1770))
		for z: int in [-1270,1270]:
			_oval(red,Vector3(s*717,575,z),Vector3(385,390,1495))
			_disc(INK,Vector3(s*796,344,z),344,242,axle)
			_disc(STEEL,Vector3(s*919,344,z),267,6,axle)
			_disc(INK,Vector3(s*924,344,z),239,6,axle)
			_box("se04420",Vector3(s*933,344,z-157),Vector3(11,172,67))
			for i in 10:
				var a := TAU*i/10
				_rod(STEEL,Vector3(s*948,344,z),Vector3(s*948,344+235*cos(a),z+235*sin(a)),14)
			_disc(GOLD,Vector3(s*953,344,z),63,29,axle)
		_rod(red,Vector3(610*s,754,740),Vector3(481*s,1209,100),34)
		_rod(red,Vector3(610*s,754,-1573),Vector3(481*s,1209,-838),57)
		_rod(INK,Vector3(757*s,754,-596),Vector3(597*s,1205,-596),25)
		_rod(STEEL,Vector3(721*s,753,501),Vector3(844*s,839,501),16)
		_oval(STEEL,Vector3(841*s,843,501),Vector3(196,106,138))
		_oval("s582422",Vector3(s*327,877,-528),Vector3(423,500,204),Vector3(-14,0,0))
		_oval("sc8663f",Vector3(s*327,903,-453),Vector3(263,384,116),Vector3(-14,0,0))
		_oval(INK,Vector3(s*327,1059,-590),Vector3(279,205,157))
		_box(stripe,Vector3(s*133,1262,-349),Vector3(207,9,696))
		_box(stripe,Vector3(s*133,737,1280),Vector3(207,10,1020),Vector3(2.13,0,0))
		_box(stripe,Vector3(s*133,739,-1735),Vector3(207,10,252),Vector3(-8.65,0,0))
		_disc(STEEL,Vector3(s*597,517,1977),154,121,FACE)
		_disc("effe6b3",Vector3(s*597,517,2050),125,27,FACE)
		_oval("gbdecff42",Vector3(s*597,517,2064),Vector3(253,253,53))
		_disc(INK,Vector3(s*467,513,-2040),113,14,FACE)
		_disc("ee72c30",Vector3(s*467,513,-2041),98,23,FACE)
		_disc(STEEL,Vector3(s*444,244,-2000),75,250,FACE)
		_disc(INK,Vector3(s*444,244,-2124),60,16,FACE)
	_box(STEEL,Vector3(0,231,2048),Vector3(1540,68,154))
	var hub := Vector3(-322,887,168)
	_rod(INK,hub,Vector3(-322,754,380),28)
	for i in 18:
		var a := TAU*i/18
		var b := TAU*(i+1)/18
		var point := hub+Vector3(cos(a),sin(a),0.34*sin(a))*148
		_rod(INK,point,hub+Vector3(cos(b),sin(b),0.34*sin(b))*148,15)
		if i%6 == 0:
			_rod(STEEL,hub,point,10)
