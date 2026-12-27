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
	node.name = "MintExpress"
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
	batch.append_from(mesh, 0, t.scaled(Vector3.ONE * 0.96))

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
	var mint := "m3fb7b4"
	var ivory := "sfff0ce"
	var glass := "m245576"
	var axle := Vector3(0,0,90)
	_loft(mint,[[260,670,-1820,1830,168],[408,690,-1950,1940,165],[695,700,-1960,1950,155],[743,867,-1960,1950,166],[1036,865,-1950,1940,162]])
	_loft(ivory,[[1036,865,-1950,1940,162],[1120,858,-1944,1924,154],[1630,788,-1870,1750,162],[1710,783,-1860,1730,157]])
	_loft(STEEL,[[1710,817,-1900,1770,129],[1740,817,-1900,1770,129]])
	_loft(ivory,[[1740,817,-1900,1770,129],[1790,779,-1861,1732,140],[1820,621,-1750,1620,157]])
	for s: int in [-1,1]:
		_rod(STEEL,Vector3(798*s,1175,1480),Vector3(980*s,1275,1480),21)
		_oval(STEEL,Vector3(998*s,1311,1480),Vector3(167,219,92))
		_oval(glass,Vector3(998*s,1311,1448),Vector3(139,184,51))
		for handle_z: int in [-466,855]:
			_box(INK,Vector3(868*s,944,handle_z),Vector3(19,54,188))
			_box(STEEL,Vector3(887*s,948,handle_z),Vector3(32,28,151))
		for end: int in [-1,1]:
			_box(INK,Vector3(531*s,383,end*2028),Vector3(83,197,79))
		_box(ivory,Vector3(866*s,999,-10),Vector3(12,16,3530))
		_oval("gbdecff42",Vector3(s*544,681,2011),Vector3(252,252,57))
		_box("m94bbca",Vector3(s*331,1554,1808),Vector3(565,36,14),Vector3(-18.84,0,0))
		_box(mint,Vector3(764*s,497,0),Vector3(181,492,1760))
		for z: int in [-1270,1270]:
			_disc(INK,Vector3(s*791,340,z),340,182,axle)
			_disc(ivory,Vector3(s*884,340,z),272,6,axle)
			_disc(STEEL,Vector3(s*889,340,z),192,6,axle)
			_disc(mint,Vector3(s*895,340,z),110,6,axle)
			_oval(STEEL,Vector3(s*899,340,z),Vector3(49,146,146))
			_box(mint,Vector3(759*s,508,z*1.35),Vector3(165,456,158))
		_box(STEEL,Vector3(0,374,1975*s),Vector3(1650,126,150))
		_box(STEEL,Vector3(s*857,1034,-10),Vector3(32,37,3530))
		_box(glass,Vector3(s*331,1373,1846),Vector3(610,470,28),Vector3(-18.84,0,0))
		_box(glass,Vector3(s*336,1372,-1916),Vector3(611,438,23),Vector3(8.25,0,0))
		_rod(ivory,Vector3(0,615,1968),Vector3(s*701,1053,1955),44)
		_disc(STEEL,Vector3(s*544,681,1965),152,52,FACE)
		_disc("effe0a1",Vector3(s*544,681,2000),121,22,FACE)
		_disc("eff7e22",Vector3(s*632,906,1961),51,25,FACE)
		_box("ed72f2e",Vector3(s*610,692,-1971),Vector3(123,240,25))
		for i in 5:
			_box(glass,Vector3(s*832,1372,-1440+i*649),Vector3(24,442,565),Vector3(0,0,s*7.8))
		for z: int in [-1200,180,930]:
			_rod(STEEL,Vector3(602*s,1795,z),Vector3(602*s,1900,z),16)
		_rod(STEEL,Vector3(602*s,1900,-1200),Vector3(602*s,1900,930),20)
	_loft("sbf5429",[[1889,449,-819,-189,43],[2063,449,-819,-189,43],[2093,414,-785,-223,42]])
	for strap: int in [-1,1]:
		_box(INK,Vector3(strap*283,1991,-504),Vector3(79,221,641))
		_box(GOLD,Vector3(strap*283,1997,-177),Vector3(78,69,19))
	for i in 8:
		_box("s995631",Vector3(0,1871,-1175+i*296),Vector3(1210,37,112))
	_disc(STEEL,Vector3(0,703,1994),133,42,FACE)
	_disc(mint,Vector3(0,703,2020),93,10,FACE)
	_box(ivory,Vector3(0,705,2028),Vector3(90,28,6))
	_box(ivory,Vector3(0,705,2030),Vector3(28,90,6))
