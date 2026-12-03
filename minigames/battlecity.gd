extends "res://minigames/arcade_game.gd"

var panel: Panel

const CELL = 24
const COLS = 26
const ROWS = 26
const GRID_W = COLS * CELL
const GRID_H = ROWS * CELL

enum Tile { EMPTY, WALL, BRICK, BASE }

var grid = []
var player = null
var enemies = []
var bullets = []
var explosions = []
var score = 0
var high_score = 0
var wave = 1
var enemies_per_wave = 3
var enemies_spawned = 0
var enemies_killed = 0
var game_over = false
var won = false
var wave_timer = 0.0
var spawn_timer = 0.0
var spawn_interval = 2.0
var base_alive = true

var player_label: Label
var terrain: Control
var tiles: Array[ColorRect] = []
var info_label: Label
var score_label: Label
var wave_label: Label
var high_label: Label
var enemy_labels: Dictionary = {}
var bullet_labels: Dictionary = {}
var bullet_id_counter = 0

const MOVE_KEYS := {KEY_UP: 0, KEY_W: 0, KEY_RIGHT: 1, KEY_D: 1, KEY_DOWN: 2, KEY_S: 2, KEY_LEFT: 3, KEY_A: 3}
var held_move_keys: Array[int] = []
var queued_direction := -1
var fire_held := false
var fire_buffer := 0.0
var player_motion: Tween
var shoot_timer = 0.0
var shoot_cooldown = 0.25
var move_timer = 0.0
const MOVE_INTERVAL := 0.105

var dirs = {0: Vector2(0,-1), 1: Vector2(1,0), 2: Vector2(0,1), 3: Vector2(-1,0)}
var dir_chars = {0: "▲", 1: "▶", 2: "▼", 3: "◀"}
var bullet_move_timer = 0.0
var bullet_move_interval = 0.08

var layout_templates = [
	# 标准布局
	{r = [3,4,7,8,11,12,15,16,19,20], c = [2,6,10,14,18,22]},
	# 密集布局
	{r = [2,3,6,7,10,11,14,15,18,19], c = [4,8,12,16,20]},
	# 稀疏布局
	{r = [5,6,10,11,15,16,20,21], c = [3,7,11,15,19,23]},
]

func start():
	start_game()

func start_game():
	grid = []; enemies = []; bullets = []; explosions = []
	score = 0; wave = 0; game_over = false; won = false; base_alive = true
	player = null
	enemy_labels.clear()
	bullet_labels.clear()
	bullet_id_counter = 0
	wave_timer = 0.0
	spawn_timer = 1.0
	shoot_timer = 0.0
	move_timer = 0.0
	_clear_inputs()
	bullet_move_timer = 0.0
	_build_ui(); next_wave()

func _build_ui():
	if panel != null:
		panel.hide()
		panel.queue_free()
	var pw = GRID_W + 202; var ph = GRID_H + 60
	panel = _new_frame()
	panel.set_anchors_preset(Control.PRESET_CENTER)
	panel.offset_left = -pw/2; panel.offset_top = -ph/2
	panel.offset_right = pw/2; panel.offset_bottom = ph/2
	panel.mouse_filter = Control.MOUSE_FILTER_STOP
	add_child(panel)
	_style_frame(panel, Color("15232c"))

	terrain = Control.new()
	terrain.clip_contents = true
	terrain.mouse_filter = Control.MOUSE_FILTER_IGNORE
	terrain.position = Vector2(20, 10)
	terrain.size = Vector2(GRID_W, GRID_H)
	panel.add_child(terrain)
	tiles.clear()
	for row in range(ROWS):
		for col in range(COLS):
			var tile = ColorRect.new()
			tile.size = Vector2.ONE * (CELL - 1)
			tile.position = Vector2(col, row) * CELL
			tile.mouse_filter = Control.MOUSE_FILTER_IGNORE
			terrain.add_child(tile)
			tiles.append(tile)

	var ox = GRID_W + 30
	var title = Label.new()
	title.text = _text("坦克防线", "Tank Defense")
	title.add_theme_font_size_override("font_size", 16)
	title.add_theme_color_override("font_color", Color(0.9, 0.9, 0.95))
	title.position = Vector2(ox, 10); title.size = Vector2(120, 24)
	panel.add_child(title)

	score_label = Label.new()
	score_label.position = Vector2(ox, 40); score_label.size = Vector2(120, 20)
	score_label.add_theme_font_size_override("font_size", 13)
	score_label.add_theme_color_override("font_color", Color(1,1,1))
	panel.add_child(score_label)

	high_label = Label.new()
	high_label.position = Vector2(ox, 60); high_label.size = Vector2(120, 20)
	high_label.add_theme_font_size_override("font_size", 11)
	high_label.add_theme_color_override("font_color", Color(0.7, 0.7, 0.5))
	panel.add_child(high_label)

	wave_label = Label.new()
	wave_label.position = Vector2(ox, 80); wave_label.size = Vector2(120, 20)
	wave_label.add_theme_font_size_override("font_size", 13)
	wave_label.add_theme_color_override("font_color", Color(1,1,1))
	panel.add_child(wave_label)

	info_label = Label.new()
	info_label.text = _text("方向键 / WASD 移动\n按住空格 连射\n守住下方基地", "Arrows / WASD: move\nHold Space: auto-fire\nProtect the base")
	info_label.add_theme_font_size_override("font_size", 12)
	info_label.add_theme_color_override("font_color", Color("a6bdc4"))
	info_label.position = Vector2(ox, 110); info_label.size = Vector2(158, 90)
	panel.add_child(info_label)

	var close_btn = Button.new()
	close_btn.text = "✕"; close_btn.flat = true
	close_btn.tooltip_text = _text("关闭（Esc）", "Close (Esc)")
	close_btn.add_theme_font_size_override("font_size", 14)
	close_btn.add_theme_color_override("font_color", Color(0.8, 0.3, 0.3))
	close_btn.position = Vector2(pw - 30, 6); close_btn.size = Vector2(24, 24)
	close_btn.pressed.connect(self._close)
	panel.add_child(close_btn)
	frame_ready.emit(panel, close_btn)

	player_label = Label.new()
	player_label.add_theme_font_size_override("font_size", 19)
	player_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	player_label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	player_label.size = Vector2(CELL, CELL)
	player_label.add_theme_color_override("font_color", Color(0.9, 0.8, 0.2))
	panel.add_child(player_label)

func _build_map():
	grid = []
	for r in range(ROWS):
		grid.append([])
		for c in range(COLS):
			grid[r].append(Tile.EMPTY)
	var tmpl = layout_templates[(wave - 1) % layout_templates.size()]
	for r in tmpl.r:
		for c in tmpl.c:
			if r + 0 < ROWS and c + 0 < COLS: grid[r][c] = Tile.BRICK
			if r + 0 < ROWS and c + 1 < COLS: grid[r][c+1] = Tile.BRICK
			if r + 1 < ROWS and c + 0 < COLS: grid[r+1][c] = Tile.BRICK
			if r + 1 < ROWS and c + 1 < COLS: grid[r+1][c+1] = Tile.BRICK
	var bc = COLS / 2
	grid[ROWS-1][bc-1] = Tile.BASE; grid[ROWS-1][bc] = Tile.BASE; grid[ROWS-1][bc+1] = Tile.BASE
	grid[ROWS-2][bc-1] = Tile.BASE; grid[ROWS-2][bc] = Tile.BASE; grid[ROWS-2][bc+1] = Tile.BASE
	grid[ROWS-3][bc-1] = Tile.BRICK; grid[ROWS-3][bc] = Tile.BRICK; grid[ROWS-3][bc+1] = Tile.BRICK

func _draw_map():
	for row in range(ROWS):
		for col in range(COLS):
			_draw_tile(row, col)

func _draw_tile(row: int, col: int):
	var tile := tiles[row * COLS + col]
	match grid[row][col]:
		Tile.BRICK: tile.color = Color("a0654c")
		Tile.WALL: tile.color = Color("88a0a5")
		Tile.BASE: tile.color = Color("6ed2bd")
		_: tile.color = Color("111e29") if (row + col) % 2 == 0 else Color("172631")

func _clear_inputs():
	held_move_keys.clear()
	queued_direction = -1
	fire_held = false
	fire_buffer = 0.0

func _notification(what):
	if what == NOTIFICATION_APPLICATION_FOCUS_OUT:
		_clear_inputs()

func _input(ev):
	if not ev is InputEventKey or ev.echo or panel == null:
		return
	if game_over:
		if ev.pressed and (ev.keycode == KEY_ENTER or ev.keycode == KEY_R):
			start_game()
		return
	if won:
		return
	if MOVE_KEYS.has(ev.keycode):
		held_move_keys.erase(ev.keycode)
		if ev.pressed:
			held_move_keys.append(ev.keycode)
			queued_direction = MOVE_KEYS[ev.keycode]
			player.dir = queued_direction
		elif not held_move_keys.is_empty():
			queued_direction = MOVE_KEYS[held_move_keys.back()]
			player.dir = queued_direction
		_draw_player()
	elif ev.keycode == KEY_SPACE:
		fire_held = ev.pressed
		if ev.pressed:
			fire_buffer = 0.12
	if MOVE_KEYS.has(ev.keycode) or ev.keycode == KEY_SPACE:
		get_viewport().set_input_as_handled()

func _move_player():
	var direction: int = queued_direction
	if direction < 0 and not held_move_keys.is_empty():
		direction = MOVE_KEYS[held_move_keys.back()]
	if direction < 0:
		return
	queued_direction = -1
	player.dir = direction
	var step: Vector2 = dirs[direction]
	var nx: int = player.x + int(step.x)
	var ny: int = player.y + int(step.y)
	if nx < 0 or nx >= COLS or ny < 0 or ny >= ROWS or grid[ny][nx] != Tile.EMPTY or _tank_at(nx, ny):
		return
	player.x = nx
	player.y = ny
	move_timer += MOVE_INTERVAL
	if is_instance_valid(player_motion):
		player_motion.kill()
	player_motion = create_tween()
	player_motion.tween_property(player_label, "position", _player_position(), MOVE_INTERVAL * 0.86)

func _player_position() -> Vector2:
	return Vector2(20 + player.x * CELL, 10 + player.y * CELL)

func next_wave():
	wave += 1
	if wave > 1: _sfx("clear")
	enemies_per_wave = 2 + wave * 2
	enemies_spawned = 0; enemies_killed = 0
	spawn_interval = max(0.8, 2.0 - wave * 0.08)
	_build_map(); _draw_map()
	grid[ROWS-4][COLS/2] = Tile.EMPTY
	_draw_tile(ROWS-4, COLS/2)
	var health = 3 if player == null else mini(3, player.hp + 1)
	player = {x = COLS/2, y = ROWS-4, dir = 0, hp = health, invincible_timer = 2.0}
	if is_instance_valid(player_motion):
		player_motion.kill()
	move_timer = 0.0
	player_label.position = _player_position()
	player_label.show()
	bullets.clear()
	for label in bullet_labels.values():
		label.queue_free()
	bullet_labels.clear()
	bullet_move_timer = 0.0
	_draw_player(); _update_ui()

func _physics_process(delta):
	if panel == null or game_over or won:
		return
	shoot_timer = maxf(0.0, shoot_timer - delta)
	if player != null:
		player.invincible_timer -= delta
		move_timer = maxf(-delta, move_timer - delta)
		if move_timer <= 0.0:
			_move_player()
		if fire_held or fire_buffer > 0.0:
			if shoot_timer <= 0.0:
				_player_shoot()
				fire_buffer = 0.0
		fire_buffer = maxf(0.0, fire_buffer - delta)
		_draw_player()
	spawn_timer -= delta
	if spawn_timer <= 0 and enemies_spawned < enemies_per_wave:
		spawn_timer = spawn_interval; _spawn_enemy()
	for e in enemies:
		e.move_timer -= delta; e.shoot_timer -= delta
		if e.move_timer <= 0:
			e.move_timer = 0.2 + randf() * 0.3
			if randf() < 0.4: e.dir = randi() % 4
			var d = dirs[e.dir]; var nx = e.x + d.x; var ny = e.y + d.y
			if nx >= 0 and nx < COLS and ny >= 0 and ny < ROWS and grid[ny][nx] == Tile.EMPTY:
				if not _tank_at(nx, ny): e.x = nx; e.y = ny
				else: e.dir = randi() % 4
			else: e.dir = randi() % 4
		if e.shoot_timer <= 0:
			e.shoot_timer = 0.8 + randf() * 0.8
			_fire_bullet(e, false)
		_draw_enemy(e)
	bullet_move_timer -= delta
	var bullet_ready = bullet_move_timer <= 0
	if bullet_ready: bullet_move_timer = bullet_move_interval
	var new_bullets = []
	for b in bullets:
		if bullet_ready:
			var d = dirs[b.dir]; b.x += d.x; b.y += d.y
			if bullet_labels.has(b.id): bullet_labels[b.id].position = Vector2(20 + b.x * CELL, 10 + b.y * CELL - 4)
			if b.x < 0 or b.x >= COLS or b.y < 0 or b.y >= ROWS:
				if bullet_labels.has(b.id): bullet_labels[b.id].queue_free(); bullet_labels.erase(b.id)
				continue
			if grid[b.y][b.x] == Tile.BRICK:
				grid[b.y][b.x] = Tile.EMPTY; _draw_tile(b.y, b.x); _add_explosion(b.x, b.y)
				if bullet_labels.has(b.id): bullet_labels[b.id].queue_free(); bullet_labels.erase(b.id)
				continue
			if grid[b.y][b.x] == Tile.BASE:
				if not b.is_player_bullet:
					base_alive = false; game_over = true; _add_explosion(b.x, b.y)
					_game_over_msg(_text("基地被摧毁！", "Base destroyed!"))
				if bullet_labels.has(b.id): bullet_labels[b.id].queue_free(); bullet_labels.erase(b.id)
				if game_over: break
				continue
			if b.is_player_bullet:
				var hit = false
				for e in enemies:
					if abs(e.x - b.x) < 1 and abs(e.y - b.y) < 1:
						if enemy_labels.has(e.id): enemy_labels[e.id].queue_free(); enemy_labels.erase(e.id)
						enemies.erase(e); enemies_killed += 1; score += 100 + wave * 10
						_add_explosion(e.x, e.y); hit = true; break
				if hit:
					if bullet_labels.has(b.id): bullet_labels[b.id].queue_free(); bullet_labels.erase(b.id)
					continue
			else:
				if player != null and abs(player.x - b.x) < 1 and abs(player.y - b.y) < 1:
					if player.invincible_timer <= 0:
						player.hp -= 1; player.invincible_timer = 1.5; _add_explosion(player.x, player.y)
						if player.hp <= 0:
							player = null
							player_label.hide()
							game_over = true
							_game_over_msg(_text("坦克被摧毁！", "Tank destroyed!"))
						else: _draw_player()
					if bullet_labels.has(b.id): bullet_labels[b.id].queue_free(); bullet_labels.erase(b.id)
					continue
		new_bullets.append(b)
	bullets = new_bullets
	var active_ids = []
	for b in bullets: active_ids.append(b.id)
	for bid in bullet_labels.keys():
		if not bid in active_ids: bullet_labels[bid].queue_free(); bullet_labels.erase(bid)
	if enemies_killed >= enemies_per_wave and enemies.size() == 0:
		wave_timer += delta
		if wave_timer > 1.5: wave_timer = 0; next_wave()
	_update_ui()

func _tank_at(x, y):
	if player != null and int(player.x) == int(x) and int(player.y) == int(y): return true
	for e in enemies:
		if int(e.x) == int(x) and int(e.y) == int(y): return true
	return false

func _spawn_enemy():
	var spawns = [Vector2(1,0), Vector2(COLS-2,0), Vector2(COLS/2,0)]
	var s = spawns[randi() % spawns.size()]
	if _tank_at(s.x, s.y): return
	var id = enemies_spawned
	var e = {x = s.x, y = s.y, dir = 2, hp = 1, move_timer = 0.2, shoot_timer = 1.0, id = id}
	enemies.append(e); enemies_spawned += 1
	var lbl = Label.new()
	lbl.text = dir_chars[e.dir]; lbl.position = Vector2(20 + e.x * CELL, 10 + e.y * CELL - 4)
	lbl.size = Vector2(CELL, CELL); lbl.add_theme_font_size_override("font_size", 20)
	lbl.add_theme_color_override("font_color", Color("f27f76"))
	panel.add_child(lbl); enemy_labels[id] = lbl

func _player_shoot():
	if player == null or shoot_timer > 0: return
	_sfx("shot")
	shoot_timer = shoot_cooldown; _fire_bullet(player, true)

func _fire_bullet(src, is_player):
	var b = {x = int(src.x), y = int(src.y), dir = src.dir, is_player_bullet = is_player, id = bullet_id_counter}
	bullet_id_counter += 1
	if b.x >= 0 and b.x < COLS and b.y >= 0 and b.y < ROWS:
		bullets.append(b)
		var lbl = Label.new()
		lbl.text = "●"; lbl.position = Vector2(20 + b.x * CELL, 10 + b.y * CELL - 4)
		lbl.size = Vector2(CELL, CELL); lbl.add_theme_font_size_override("font_size", 14)
		lbl.add_theme_color_override("font_color", Color(1,1,0) if is_player else Color(1,0,0))
		panel.add_child(lbl); bullet_labels[b.id] = lbl

func _add_explosion(x, y):
	_sfx("impact")
	var lbl = Label.new()
	lbl.text = "💥"; lbl.position = Vector2(20 + x * CELL, 10 + y * CELL)
	lbl.size = Vector2(CELL, CELL); lbl.add_theme_font_size_override("font_size", 18)
	panel.add_child(lbl)
	var t = Timer.new(); t.wait_time = 0.3; t.one_shot = true
	t.timeout.connect(func():
		if is_instance_valid(lbl): lbl.queue_free()
		t.queue_free()
	)
	add_child(t); t.start()

func _draw_player():
	if player == null: return
	var color = Color(0.9, 0.8, 0.2)
	if player.invincible_timer > 0:
		color = Color(1,1,1) if int(player.invincible_timer * 4) % 2 == 0 else color
	player_label.text = dir_chars.get(player.dir, "▲")
	player_label.add_theme_color_override("font_color", color)

func _draw_enemy(e):
	var lbl = enemy_labels.get(e.id)
	if lbl != null:
		lbl.position = Vector2(20 + e.x * CELL, 10 + e.y * CELL - 4)
		lbl.text = dir_chars[e.dir]

func _game_over_msg(msg):
	_sfx("lose")
	_info_msg(msg)
	if score > high_score: high_score = score
	var go = Label.new()
	go.text = _text("Enter / R 重开", "Enter / R to restart")
	go.add_theme_font_size_override("font_size", 14)
	go.add_theme_color_override("font_color", Color(0.8, 0.8, 0.8))
	go.position = Vector2(panel.size.x/2 - 100, panel.size.y/2 + 20)
	go.size = Vector2(200, 24); go.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	panel.add_child(go)

func _info_msg(msg):
	var lbl = Label.new()
	lbl.text = msg; lbl.add_theme_font_size_override("font_size", 20)
	lbl.add_theme_color_override("font_color", Color(1, 0.2, 0.2))
	lbl.position = Vector2(panel.size.x/2 - 100, panel.size.y/2 - 20)
	lbl.size = Vector2(200, 40); lbl.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	panel.add_child(lbl)

func _update_ui():
	score_label.text = _text("得分  ", "Score  ") + str(score)
	wave_label.text = _text("波次  ", "Wave  ") + str(wave)
	high_label.text = _text("最高  ", "Best  ") + str(high_score)
	if player != null: score_label.text = _text("得分  ", "Score  ") + str(score) + "  ❤x" + str(player.hp)
