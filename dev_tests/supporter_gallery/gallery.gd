extends Node3D

const WARM := Color("#f4b85a")
const COOL := Color("#77d6c2")
const PLAYER_RADIUS := 0.19
const PLINTH_TOP := .1915
var eye_pairs: Array[Array] = []
var entries: Array
var exhibits: Array[Dictionary] = []
var materials: Dictionary = {}
var label_font := SystemFont.new()
var camera := Camera3D.new()
var yaw := 0.0
var pitch := -0.11
var seated := false
var reference_visible := false
const ORIGINAL_EMPLOYEE := preload("res://models/EmployeeOriginal.glb")
var english := false
var selected := -1
var index_open := false
var hud := Control.new()
var status := Label.new()
var name_label := Label.new()
var help_label := Label.new()
var index_panel := PanelContainer.new()
var search := LineEdit.new()
var item_list := ItemList.new()
var index_title := Label.new()
var index_hint := Label.new()

func _ready() -> void:
	label_font.font_names = PackedStringArray(["Microsoft YaHei UI", "Noto Sans CJK SC", "Segoe UI"])
	entries = JSON.parse_string(FileAccess.get_file_as_string("res://catalog.json"))
	build_room()
	for entry: Dictionary in entries:
		add_exhibit(entry)
	camera.fov = 57
	camera.near = 0.06
	camera.far = 96
	add_child(camera)
	camera.current = true
	build_hud()
	set_seated(false)
	jump_to(0)
	refresh_language()
	Input.mouse_mode = Input.MOUSE_MODE_CAPTURED

func box(parent: Node3D, at: Vector3, size: Vector3, tint: String) -> MeshInstance3D:
	var part := MeshInstance3D.new()
	var mesh := BoxMesh.new()
	mesh.size = size
	if not materials.has(tint):
		var material := StandardMaterial3D.new()
		material.albedo_color = Color(tint)
		materials[tint] = material
	mesh.material = materials[tint]
	part.mesh = mesh
	part.position = at
	parent.add_child(part)
	return part

func sign_3d(parent: Node3D, text: String, at: Vector3, font_size: int, pixel_size: float, tint: Color) -> Label3D:
	var label := Label3D.new()
	label.text = text
	label.position = at
	label.font = label_font
	label.font_size = font_size
	label.pixel_size = pixel_size
	label.modulate = tint
	label.outline_size = 7
	label.outline_modulate = Color("273442")
	label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
	label.double_sided = true
	label.visibility_range_end = 12
	parent.add_child(label)
	return label

func build_room() -> void:
	var environment := Environment.new()
	environment.background_mode = Environment.BG_COLOR
	environment.background_color = Color("93a6aa")
	environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	environment.ambient_light_color = Color("e7eeee")
	environment.ambient_light_energy = 0.48
	var world := WorldEnvironment.new()
	world.environment = environment
	add_child(world)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-54, 31, 0)
	sun.light_energy = 0.58
	sun.shadow_enabled = true
	sun.directional_shadow_max_distance = 30.0
	add_child(sun)
	box(self, Vector3(1,-0.13,-16.5), Vector3(31,.26,49), "7f8e89")
	box(self, Vector3(2.43,.007,-16.5), Vector3(1.50,.014,47), "788d88")
	for x in [1.59,3.27]: box(self, Vector3(x,.016,-16.5), Vector3(.035,.016,47), "eed49e")
	for row in range(8):
		box(self, Vector3(1,.008,-row*5.1+1.7), Vector3(30,.015,.035), "cbd0bd")
	for x in [-14.0,16.0]:
		box(self, Vector3(x,.59,-16.5), Vector3(.19,1.18,49), "78908e")
		box(self, Vector3(x,1.20,-16.5), Vector3(.27,.08,49), "e1d9bf")
	box(self, Vector3(1,2,-40.5), Vector3(30,4,.25), "72908c")
	for n in range(11): box(self, Vector3(-13+n*2.8,2,-40.32), Vector3(.15,4,.16), "9da89a")

func add_exhibit(entry: Dictionary) -> void:
	var id: String = entry.id
	var is_person := id.begins_with("P")
	var n := int(id.substr(1))-1
	var column_count := 4 if is_person else 2
	var row := floori(float(n) / column_count)
	var x := -10.55 + (n%4)*3.24 if is_person else 6.48 + (n%2)*6.04
	var root := Node3D.new()
	root.name = id
	root.position = Vector3(x,0,-row*5.1)
	add_child(root)
	var size := Vector2(1.49,1.38) if is_person else Vector2(4.20,2.49)
	box(root, Vector3(0,.085,0), Vector3(size.x,.17,size.y), "425457")
	box(root, Vector3(0,.179,0), Vector3(size.x-.04,.025,size.y-.04), "aa9b87" if is_person else "8aa297")
	box(root, Vector3(0,.089,size.y/2+.003), Vector3(size.x*.40,.044,.012), "edb259" if is_person else "82cbb8")
	var scene: PackedScene = load("res://models/"+id+".glb")
	var model: Node3D = scene.instantiate()
	model.position.y = PLINTH_TOP if is_person else .197
	root.add_child(model)
	var number := sign_3d(root, id, Vector3(0,2.45 if is_person else 3.24,0), 50,.0058, WARM if is_person else COOL)
	var chair: Node3D
	var reference: Node3D
	if is_person:
		chair = Node3D.new()
		reference = ORIGINAL_EMPLOYEE.instantiate()
		reference.position = model.position
		root.add_child(reference)
		reference.hide()
		var eyes := []
		for character: Node3D in [model,reference]:
			for eye_name in ["LeftEye", "RightEye"]:
				eyes.append(character.find_child(eye_name,true,false))
		eye_pairs.append(eyes)
		# The original office draws employee faces without hard projected shadows.
		for figure: Node3D in [model, reference]:
			for part: MeshInstance3D in figure.find_children("*", "MeshInstance3D", true, false):
				for surface in part.mesh.get_surface_count():
					var mat := part.mesh.surface_get_material(surface) as BaseMaterial3D
					if mat: mat.disable_receive_shadows = true
		root.add_child(chair)
		box(chair,Vector3(0,-.035,.012),Vector3(.54,.070,.505),"73645d")
		box(chair,Vector3(0,.149,-.227),Vector3(.50,.31,.051),"91785f")
		for side in [-1,1]:
			for end in [-1,1]:
				var post := box(chair,Vector3(side*.207,0,end*.181),Vector3(.041,1,.041),"48565b")
				post.add_to_group("gallery_chair_leg")
		chair.hide()
	exhibits.append({"entry":entry,"root":root,"model":model,"size":size,"label":number,"chair":chair,"person":is_person,"reference":reference})

func set_seated(on: bool) -> void:
	seated = on
	for exhibit in exhibits:
		if not exhibit.person: continue
		for figure: Node3D in [exhibit.model, exhibit.reference]:
			for side in ["L","R"]:
				var outward := -1.0 if side == "L" else 1.0
				figure.find_child("Thigh"+side,true,false).rotation.x = deg_to_rad(-90 if on else 0)
				figure.find_child("Shin"+side,true,false).rotation.x = deg_to_rad(90 if on else 0)
				figure.find_child("UpperArm"+side,true,false).rotation = Vector3(deg_to_rad(-14 if on else 3), 0, outward * deg_to_rad(3))
				figure.find_child("Forearm"+side,true,false).rotation.x = deg_to_rad(-69 if on else -9)
			var sole: Node3D = figure.find_child("SoleL",true,false)
			figure.position.y += PLINTH_TOP - exhibit.root.to_local(sole.global_position).y
		if on:
			var contact: Node3D = exhibit.model.find_child("SeatContact",true,false)
			var top: float = exhibit.root.to_local(contact.global_position).y
			exhibit.chair.position.y = top
			var leg_height := top - .070 - PLINTH_TOP
			for part: Node3D in exhibit.chair.get_children():
				if part.is_in_group("gallery_chair_leg"):
					part.scale.y = leg_height
					part.position.y = -.070 - leg_height * .5
		exhibit.chair.visible = on
		exhibit.label.position.y = 2.12 if on else 2.45
	update_status()

func _process(_delta: float) -> void:
	# Same blink duration, period and phase spacing as EmployeeCharacter.UpdateFace.
	var time := Time.get_ticks_msec() * .001
	for i in eye_pairs.size():
		var phase := fposmod(time + i * 1.7, 3.7 + (i % 7) * .31)
		var height := clampf(absf(phase - .075) / .075, .16, 1.0)
		for eye: Node3D in eye_pairs[i]:
			if eye.scale.y != height: eye.scale.y = height

func compare_original() -> void:
	reference_visible = not reference_visible
	for exhibit in exhibits:
		if exhibit.person:
			exhibit.reference.visible = reference_visible
			exhibit.model.visible = not reference_visible
	update_status()

func build_hud() -> void:
	var layer := CanvasLayer.new()
	add_child(layer)
	layer.add_child(hud)
	hud.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	hud.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var theme := Theme.new()
	theme.default_font = label_font
	theme.default_font_size = 16
	hud.theme = theme
	var top := VBoxContainer.new()
	hud.add_child(top)
	top.position = Vector2(22,18)
	top.add_theme_constant_override("separation",0)
	for label in [status,name_label]:
		top.add_child(label)
		label.add_theme_constant_override("outline_size",7)
		label.add_theme_color_override("font_outline_color",Color("29363c"))
	status.add_theme_color_override("font_color",Color("ffdda1"))
	name_label.add_theme_font_size_override("font_size",26)
	var bar := PanelContainer.new()
	hud.add_child(bar)
	bar.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_WIDE)
	bar.offset_top = -46
	var style := StyleBoxFlat.new()
	style.bg_color = Color("293a41f4")
	style.content_margin_left=20
	style.content_margin_right=20
	bar.add_theme_stylebox_override("panel",style)
	bar.add_child(help_label)
	help_label.autowrap_mode=TextServer.AUTOWRAP_WORD_SMART
	hud.add_child(index_panel)
	index_panel.set_anchors_and_offsets_preset(Control.PRESET_CENTER)
	index_panel.offset_left=-236
	index_panel.offset_right=236
	index_panel.offset_top=-245
	index_panel.offset_bottom=245
	var frame:=StyleBoxFlat.new()
	frame.bg_color=Color("263940")
	frame.set_corner_radius_all(8)
	for side in [SIDE_LEFT,SIDE_TOP,SIDE_RIGHT,SIDE_BOTTOM]: frame.set_content_margin(side,18)
	index_panel.add_theme_stylebox_override("panel",frame)
	var stack:=VBoxContainer.new()
	stack.add_theme_constant_override("separation",8)
	index_panel.add_child(stack)
	stack.add_child(index_title)
	index_title.add_theme_font_size_override("font_size",22)
	stack.add_child(search)
	stack.add_child(item_list)
	item_list.size_flags_vertical=Control.SIZE_EXPAND_FILL
	stack.add_child(index_hint)
	search.text_changed.connect(func(_text): fill_index())
	search.text_submitted.connect(func(_text): open_selected())
	item_list.item_activated.connect(func(which): visit_index(which))
	index_panel.hide()

func fill_index() -> void:
	var query:=search.text.strip_edges().to_lower()
	item_list.clear()
	for n in entries.size():
		var entry: Dictionary=entries[n]
		if query!="" and not (entry.id+" "+entry.zh+" "+entry.en).to_lower().contains(query): continue
		var idx:=item_list.add_item(entry.id+"    "+(entry.en if english else entry.zh))
		item_list.set_item_metadata(idx,n)
	if item_list.item_count: item_list.select(0)

func open_selected() -> void:
	var choices:=item_list.get_selected_items()
	if not choices.is_empty(): visit_index(choices[0])

func visit_index(which: int) -> void:
	var n:=int(item_list.get_item_metadata(which))
	show_index(false)
	jump_to(n)

func show_index(on: bool) -> void:
	index_open=on
	index_panel.visible=on
	Input.mouse_mode = Input.MOUSE_MODE_VISIBLE if on else Input.MOUSE_MODE_CAPTURED
	if on:
		search.clear()
		fill_index()
		search.grab_focus()

func jump_to(n: int) -> void:
	var exhibit: Dictionary=exhibits[n]
	var root: Node3D=exhibit.root
	camera.position=root.position + (Vector3(.20,1.61,2.85) if exhibit.person else Vector3(.27,2.01,3.65))
	yaw=.065
	pitch=-.11 if exhibit.person else -.16
	camera.rotation=Vector3(pitch,yaw,0)
	selected=n
	update_status()

func update_status() -> void:
	if selected < 0:
		status.text="MODEL GALLERY" if english else "模型审查场"
		name_label.text=""
		return
	var entry: Dictionary=entries[selected]
	var section: String
	if selected<16: section="Wardrobe" if english else "开发组衣橱"
	elif selected<28: section="Launch Night outfits" if english else "首发之夜 · 特色皮肤"
	else: section="Set pieces" if english else "首发之夜 · 主题建筑"
	if selected<28: section+=(" · Seated" if english else " · 坐姿") if seated else (" · Standing" if english else " · 站姿")
	if selected<28 and reference_visible: section+=(" · Original employee" if english else " · 原版员工对照")
	status.text=section
	name_label.text=entry.id+"   "+(entry.en if english else entry.zh)

func refresh_language() -> void:
	help_label.text="WASD Move    Mouse Look    Shift Run    Tab Index    C Pose    V Original    ← → Browse    L 中文    Esc Release mouse" if english else "WASD 移动　鼠标环顾　Shift 快走　Tab 编号目录　C 坐姿　V 原版对照　← → 上下一个　L English　Esc 释放鼠标"
	index_title.text="Model index" if english else "按编号查看模型"
	search.placeholder_text="ID or name, e.g. B13" if english else "输入编号或名称，例如 B13"
	index_hint.text="Enter or double-click to visit · Esc to return" if english else "回车或双击前往展台　·　Esc 返回"
	update_status()

func _input(event: InputEvent) -> void:
	if event is InputEventKey and event.pressed and not event.echo:
		var key: Key=event.physical_keycode
		if key==KEY_ESCAPE:
			if index_open: show_index(false)
			else: Input.mouse_mode=Input.MOUSE_MODE_VISIBLE
			get_viewport().set_input_as_handled()
			return
		if key==KEY_TAB:
			show_index(not index_open)
			get_viewport().set_input_as_handled()
			return
		if index_open: return
		match key:
			KEY_C: set_seated(not seated)
			KEY_V: compare_original()
			KEY_L: english=not english; refresh_language()
			KEY_RIGHT: jump_to(posmod(selected+1,exhibits.size()))
			KEY_LEFT: jump_to(posmod(selected-1,exhibits.size()))
	if index_open: return
	if event is InputEventMouseButton and event.pressed and event.button_index==MOUSE_BUTTON_LEFT:
		Input.mouse_mode=Input.MOUSE_MODE_CAPTURED
	if event is InputEventMouseMotion and Input.mouse_mode==Input.MOUSE_MODE_CAPTURED:
		yaw-=event.screen_relative.x*.0021
		pitch=clampf(pitch-event.screen_relative.y*.0021,-1.38,1.38)
		camera.rotation=Vector3(pitch,yaw,0)

func walkable(point: Vector3) -> bool:
	if point.x < -13.64 or point.x > 15.63 or point.z < -40.12 or point.z > 7.58: return false
	for exhibit in exhibits:
		var d: Vector3=point-exhibit.root.position
		var size: Vector2=exhibit.size*.5
		if abs(d.x)<size.x+PLAYER_RADIUS and abs(d.z)<size.y+PLAYER_RADIUS: return false
	return true

func _physics_process(delta: float) -> void:
	if index_open or Input.mouse_mode!=Input.MOUSE_MODE_CAPTURED or not get_window().has_focus(): return
	var movement:=Vector3(float(Input.is_physical_key_pressed(KEY_D))-float(Input.is_physical_key_pressed(KEY_A)),0,float(Input.is_physical_key_pressed(KEY_S))-float(Input.is_physical_key_pressed(KEY_W)))
	var step:=movement.normalized().rotated(Vector3.UP,yaw) * (6.4 if Input.is_physical_key_pressed(KEY_SHIFT) else 3.15) * delta
	var next:=camera.position+Vector3(step.x,0,0)
	if walkable(next): camera.position=next
	next=camera.position+Vector3(0,0,step.z)
	if walkable(next): camera.position=next
	var closest:=-1
	var score:=INF
	var ahead:=-camera.global_basis.z
	for n in exhibits.size():
		var direction: Vector3=exhibits[n].root.position+Vector3.UP*1.18-camera.position
		var alignment:=ahead.dot(direction.normalized())
		var weight:=direction.length()*(1.0+3.5*(1.0-alignment))
		if alignment>.78 and direction.length()<8.5 and weight<score:
			closest=n
			score=weight
	if selected!=closest:
		selected=closest
		update_status()

func _notification(what: int) -> void:
	if what==NOTIFICATION_APPLICATION_FOCUS_OUT:
		Input.mouse_mode=Input.MOUSE_MODE_VISIBLE
