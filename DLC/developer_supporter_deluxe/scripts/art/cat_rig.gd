extends RefCounted

const Coats = preload("cat_palettes.gd")
# Local swept envelope, not the instantaneous box of a sleeping cat.
const MOTION_BOUNDS := Vector3(0.46, 0.46, 0.76)
const LEG_PATHS := [^"Leg0", ^"Leg1", ^"Leg2", ^"Leg3"]
const EAR_PATHS := [^"Ear-1", ^"Ear1"]
const EYE_PATHS := [^"Eyes-1", ^"Eyes1"]
const TAIL_PATHS := [^"Tail1", ^"Tail2"]
static var _shapes: Dictionary = {}
static var _paint: Dictionary = {}

static func _joint(parent: Node3D, label: String, p := Vector3.ZERO) -> Node3D:
	var joint := Node3D.new()
	joint.name = label
	joint.position = p * 0.001
	parent.add_child(joint)
	return joint

static func _part(parent: Node3D, slot: String, p: Vector3, size: Vector3, roll := 0.0, pointed := false) -> MeshInstance3D:
	if not _shapes.has(pointed):
		if pointed:
			var cone := CylinderMesh.new()
			cone.top_radius = 0.015
			cone.bottom_radius = 0.5
			cone.height = 1.0
			cone.radial_segments = 8
			_shapes[pointed] = cone
		else:
			var ball := SphereMesh.new()
			ball.radius = 0.5
			ball.height = 1.0
			ball.radial_segments = 16
			ball.rings = 9
			_shapes[pointed] = ball
	var piece := MeshInstance3D.new()
	piece.mesh = _shapes[pointed]
	piece.position = p*0.001
	piece.rotation.z = roll
	piece.scale = size*0.001
	piece.set_meta("paint",slot)
	parent.add_child(piece)
	return piece

static func build_cat(coat_id: String) -> Node3D:
	var root := Node3D.new()
	root.name = "Director"
	var body := _joint(root,"Spine")
	_part(body,"fur",Vector3(0,0,0),Vector3(214,205,360))
	_part(body,"bib",Vector3(0,-26,76),Vector3(170,163,217))
	_part(body,"patch",Vector3(-34,46,-69),Vector3(158,134,178))
	_part(body,"stripe",Vector3(44,47,54),Vector3(143,135,156),-0.22)
	for i in 3:
		_part(body,"band",Vector3(0,71,i*48-48),Vector3(192,89,30))
	var head := _joint(root,"Head")
	_part(head,"fur",Vector3(0,0,0),Vector3(255,204,210))
	_part(head,"collar",Vector3(0,-72,-25),Vector3(215,51,183))
	var glint := _part(head,"shine",Vector3(-6,-87,76),Vector3(9,9,5))
	glint.name = "Glint"
	_part(head,"bell",Vector3(0,-95,57),Vector3(49,49,49))
	_part(head,"pupil",Vector3(0,-100,78),Vector3(22,5,4))
	for s: int in [-1,1]:
		var mark := "patch" if s < 0 else "stripe"
		_part(head,mark,Vector3(73*s,51,-7),Vector3(107,98,132))
		var ear := _joint(head,"Ear%d" % s,Vector3(74*s,63,0))
		_part(ear,mark,Vector3(8*s,30,0),Vector3(98,112,87),-s*0.23,true)
		_part(ear,"ear",Vector3(9*s,32,20),Vector3(66,82,59),-s*0.23,true)
		_part(head,"band",Vector3(22*s,71,69),Vector3(21,58,30),s*0.29)
		var eyes := _joint(head,"Eyes%d" % s,Vector3(53*s,9,94))
		_part(eyes,"pupil",Vector3(0,0,0),Vector3(64,73,26))
		_part(eyes,"eye",Vector3(0,0,6),Vector3(59,67,23))
		_part(eyes,"pupil",Vector3(0,2,14),Vector3(23,48,13))
		_part(eyes,"shine",Vector3(-8,16,20),Vector3(14,14,6))
		_part(head,"bib",Vector3(21*s,-34,94),Vector3(58,54,41))
		_part(head,"pupil",Vector3(8*s,-42,115),Vector3(22,5,5),s*0.42)
		for i in 2:
			_part(head,"bib",Vector3(101*s,-27-i*15,79),Vector3(91,4,4),s*(0.17-i*0.36))
	_part(head,"nose",Vector3(0,-25,115),Vector3(28,20,16))
	for i in 4:
		var leg := _joint(root,"Leg%d" % i)
		_part(leg,"fur",Vector3(0,-58,0),Vector3(75 if i<2 else 92,155,86))
		var paw := _joint(leg,"Paw",Vector3(0,-125,0))
		_part(paw,"bib",Vector3(0,0,10),Vector3(78,50,93))
	var tail := root
	for i in 3:
		tail = _joint(tail,"Tail%d" % i,Vector3(0,0,-89))
		_part(tail,"bib" if i == 2 else "fur",Vector3(0,0,-45),Vector3(55-i*4,55-i*4,128))
		_part(tail,"band",Vector3(0,0,-32),Vector3(62-i*4,62-i*4,35))
	apply_coat(root,coat_id)
	apply_pose(root,"idle",0,0)
	return root

static func apply_coat(root: Node3D, coat_id: String) -> void:
	var palette := Coats.get_palette(coat_id)
	for part: MeshInstance3D in root.find_children("*","MeshInstance3D",true,false):
		if not part.has_meta("paint"):
			continue
		var slot: String = part.get_meta("paint")
		var color: Color = palette[slot]
		part.visible = (coat_id == "calico" if part.get_parent().name == &"Spine" and slot in ["patch","stripe"] else true)
		if slot == "band":
			part.visible = coat_id != "black" and coat_id != "calico"
		var finish := slot + color.to_html() + ("B" if coat_id == "black" else "")
		if not _paint.has(finish):
			var mat := StandardMaterial3D.new()
			mat.albedo_color = color
			mat.roughness = 0.21 if slot in ["eye","bell","pupil"] else 0.83
			mat.metallic = 0.71 if slot == "bell" else 0.0
			if slot in ["bell","eye","shine","collar"] or coat_id == "black":
				mat.emission_enabled = true
				mat.emission = color
				mat.emission_energy_multiplier = 0.31 if slot in ["eye","shine"] else 0.11
			_paint[finish] = mat
		part.material_override = _paint[finish]

# Phase in radians. Keep the controller-owned root transform untouched.
static func apply_pose(root: Node3D, state: String, phase: float, speed: float) -> void:
	var body: Node3D = root.get_node("Spine")
	var head: Node3D = root.get_node("Head")
	var wave := sin(phase)
	# The FSM resets phase on entry. Ease the face and breathing across that reset.
	var dt := clampf(root.get_process_delta_time(), 0.0, 0.1) if root.is_inside_tree() else 0.0
	var blend := 1.0 - exp(-16.0 * dt) if root.is_inside_tree() else 1.0
	var last_head := head.transform
	var last_body := body.transform
	var nap := state == "nap"
	var walk := state == "walk"
	var stretch := state == "stretch"
	var reach := smoothstep(0.0,1.0,0.5-0.5*cos(phase))
	var idle := not (nap or walk or stretch)
	var stride := clampf(absf(speed)*1.4,0.22,0.57)
	body.scale = Vector3.ONE
	body.position = Vector3(6*wave,180-4*cos(2*phase),0)*0.001
	body.rotation = Vector3(0,0.075*wave,-0.055*wave)
	head.position = Vector3(0,233+4*absf(wave),168)*0.001
	head.rotation = Vector3(-0.17,0.055*wave,0.044*wave)
	if nap:
		body.position = Vector3(-0.017,0.127+0.003*wave,0)
		body.rotation = Vector3(0,0.27,-1.18)
		body.scale = Vector3(1.0+0.022*wave,1.0+0.034*wave,1.0)
		head.position = Vector3(0.034,0.162+0.002*wave,0.139)
		head.rotation = Vector3(-0.19,1.89,-0.51)
	elif stretch:
		body.position = Vector3(0,0.177-0.024*reach+0.009*sin(PI*reach),0)
		body.rotation = Vector3(0.39*reach,0,0)
		head.position = Vector3(0,0.233-0.073*reach,0.168+0.023*reach)
		head.rotation = Vector3(-0.28,0.09*wave,0)
	elif idle:
		body.position = Vector3(0,0.155+0.003*wave,-0.023)
		body.rotation = Vector3(-0.54,0,0)
		head.position = Vector3(0,0.249+0.004*wave,0.116)
		head.rotation = Vector3(-0.27,0.35*wave,0.16*cos(phase))
	head.transform = last_head.interpolate_with(head.transform, blend)
	body.transform = last_body.interpolate_with(body.transform, blend)
	var blink := smoothstep(0.0,0.48 if walk else 0.19,absf(phase-3.7))
	var glint: Node3D = head.get_node("Glint")
	glint.scale = glint.scale.lerp(Vector3(0.009,0.009,0.005)*(0.3+0.9*pow(maxf(0.0,cos(phase*2)),6.0)),blend)
	for s: int in [-1,1]:
		var ear: Node3D = head.get_node(EAR_PATHS[0 if s < 0 else 1])
		var twitch := pow(maxf(0.0,cos(phase-1.5-s*0.22)),12.0)*sin(phase*8)
		ear.rotation = ear.rotation.lerp(Vector3(0,s*(0.12*wave+0.18*twitch),s*(0.08*twitch-0.22 if nap else 0.13*twitch)),blend)
		var eye: Node3D = head.get_node(EYE_PATHS[0 if s < 0 else 1])
		eye.scale.y = lerpf(eye.scale.y, 0.07 if nap else lerpf(0.08,1.0,blink), minf(1.0, blend*2.5))
	for i in 4:
		var leg: Node3D = root.get_node(LEG_PATHS[i])
		var paw: Node3D = leg.get_node("Paw")
		var side := -1 if i%2 == 0 else 1
		var front := i < 2
		var sign_step := side if front else -side
		var angle := stride*wave*sign_step
		var lift := 28.0*pow(maxf(0.0,sign_step*cos(phase)),2.0)
		var z := 103.0 if front else -103.0
		if not walk:
			lift = 0.0
			angle = 0.0
			if stretch:
				angle = (-1.15 if front else 0.32)*reach
			elif nap:
				angle = -0.97 if front else -1.1
				z = 43.0 if front else -128.0
			elif not front:
				angle = -0.96
				z = -119.0
		leg.position = Vector3(side*62+(wave*7*sign_step*side if walk else 0.0),25+125*cos(angle)+lift,z)*0.001
		leg.rotation.x = angle
		paw.rotation.x = -angle
	var tail: Node3D = root.get_node("Tail0")
	tail.position = Vector3(0,188,-136)*0.001
	if nap or idle:
		tail.position = Vector3(-18,55,-130)*0.001
	elif stretch:
		tail.position.y += 0.013*reach
	for i in 3:
		if idle or nap:
			tail.rotation = Vector3(0,(1.03 if i==0 else (1.16 if i==1 else 0.86))+wave*(0.032 if nap else 0.065),0)
		else:
			tail.rotation = Vector3(0.74 if i==0 else (0.39 if i==1 else -0.51),0.32*sin(phase-i*0.62),0)
		if nap and i == 2:
			tail.rotation.x = 0.065*sin(phase*5)*maxf(0.0,wave)
		if i < 2:
			tail = tail.get_node(TAIL_PATHS[i])
