extends "res://minigames/arcade_game.gd"

var panel: Panel
var grid_container: Control

const COLS = 10
const ROWS = 20
const CELL = 28

var grid: Array = []
var current_piece = null
var next_piece = null
var piece_pos = Vector2()
var score = 0
var lines = 0
var level = 1
var game_over = false
var started = false
var paused = false
var drop_timer = 0.0
var next_blocks: Array[ColorRect] = []
var piece_bag: Array = []
var drop_interval = 0.5
var preview_cells: Array = []
var score_label: Label
var lines_label: Label
var level_label: Label
var next_label: Label
var pause_overlay: ColorRect = null

const HORIZONTAL_KEYS := {KEY_A: -1, KEY_LEFT: -1, KEY_D: 1, KEY_RIGHT: 1}
var held_horizontal_keys: Array[int] = []
var das_timer = 0.0
var das_delay = 0.17
var das_interval = 0.05
var das_dir = 0
var das_initial = true

var pieces = {
	I = {blocks = [Vector2(0,1),Vector2(1,1),Vector2(2,1),Vector2(3,1)], color = Color(0,1,1)},
	O = {blocks = [Vector2(0,0),Vector2(1,0),Vector2(0,1),Vector2(1,1)], color = Color(1,1,0)},
	T = {blocks = [Vector2(0,0),Vector2(1,0),Vector2(2,0),Vector2(1,1)], color = Color(0.5,0,0.5)},
	S = {blocks = [Vector2(1,0),Vector2(2,0),Vector2(0,1),Vector2(1,1)], color = Color(0,1,0)},
	Z = {blocks = [Vector2(0,0),Vector2(1,0),Vector2(1,1),Vector2(2,1)], color = Color(1,0,0)},
	J = {blocks = [Vector2(0,0),Vector2(0,1),Vector2(1,1),Vector2(2,1)], color = Color(0,0,1)},
	L = {blocks = [Vector2(2,0),Vector2(0,1),Vector2(1,1),Vector2(2,1)], color = Color(1,0.5,0)}
}
var piece_order = ["I","O","T","S","Z","J","L"]

func start():
	start_game()

func start_game():
	game_over = true  # 先阻止 _process 继续执行旧逻辑
	grid = []
	for r in range(ROWS):
		grid.append([])
		for c in range(COLS):
			grid[r].append(null)
	score = 0; lines = 0; level = 1; started = true; paused = false
	drop_interval = 0.5; drop_timer = 0.0
	current_piece = null; next_piece = null
	pause_overlay = null
	piece_bag.clear()
	_clear_horizontal_input()
	_build_ui()
	game_over = false  # 新游戏开始
	_spawn_piece()
	_update_ui()

func _build_ui():
	if panel != null:
		panel.queue_free()
	var pw = COLS * CELL + 210
	var ph = ROWS * CELL + 60
	panel = _new_frame()
	panel.set_anchors_preset(Control.PRESET_CENTER)
	panel.offset_left = -pw/2; panel.offset_top = -ph/2
	panel.offset_right = pw/2; panel.offset_bottom = ph/2
	panel.mouse_filter = Control.MOUSE_FILTER_STOP
	add_child(panel)
	_style_frame(panel, Color("15232c"))

	grid_container = Control.new()
	grid_container.clip_contents = true
	grid_container.mouse_filter = Control.MOUSE_FILTER_PASS
	grid_container.position = Vector2(20, 10)
	grid_container.size = Vector2(COLS * CELL, ROWS * CELL)
	panel.add_child(grid_container)

	preview_cells.clear()
	for r in range(ROWS):
		preview_cells.append([])
		for c in range(COLS):
			var cr = ColorRect.new()
			cr.color = Color(0.15, 0.15, 0.18)
			cr.size = Vector2(CELL - 1, CELL - 1)
			cr.position = Vector2(c * CELL, r * CELL)
			grid_container.add_child(cr)
			preview_cells[r].append(cr)

	var ox = COLS * CELL + 30
	var info = Label.new()
	info.text = _text("方块叠叠", "Block Stack")
	info.add_theme_font_size_override("font_size", 16)
	info.add_theme_color_override("font_color", Color(0.9, 0.9, 0.95))
	info.position = Vector2(ox, 10)
	info.size = Vector2(140, 24)
	panel.add_child(info)

	next_label = Label.new()
	next_label.text = _text("下一个", "Next")
	next_label.add_theme_font_size_override("font_size", 12)
	next_label.add_theme_color_override("font_color", Color(0.6, 0.6, 0.7))
	next_label.position = Vector2(ox, 40)
	next_label.size = Vector2(140, 20)
	panel.add_child(next_label)
	next_blocks.clear()
	for index in range(4):
		var block = ColorRect.new()
		block.size = Vector2(15, 15)
		block.mouse_filter = Control.MOUSE_FILTER_IGNORE
		panel.add_child(block)
		next_blocks.append(block)

	score_label = Label.new()
	score_label.add_theme_font_size_override("font_size", 13)
	score_label.add_theme_color_override("font_color", Color(1, 1, 1))
	score_label.position = Vector2(ox, 123)
	score_label.size = Vector2(140, 20)
	panel.add_child(score_label)

	lines_label = Label.new()
	lines_label.add_theme_font_size_override("font_size", 13)
	lines_label.add_theme_color_override("font_color", Color(1, 1, 1))
	lines_label.position = Vector2(ox, 148)
	lines_label.size = Vector2(140, 20)
	panel.add_child(lines_label)

	level_label = Label.new()
	level_label.add_theme_font_size_override("font_size", 13)
	level_label.add_theme_color_override("font_color", Color(1, 1, 1))
	level_label.position = Vector2(ox, 173)
	level_label.size = Vector2(140, 20)
	panel.add_child(level_label)

	var controls = Label.new()
	controls.text = _text("A/D 或 ←/→ 移动\nW 或 ↑ 旋转\nS、↓ 或空格 速降\nP 暂停", "A/D or ←/→ Move\nW or ↑ Rotate\nS, ↓ or Space Hard drop\nP Pause")
	controls.add_theme_font_size_override("font_size", 12)
	controls.add_theme_color_override("font_color", Color("a6bdc4"))
	controls.position = Vector2(ox, 216)
	controls.size = Vector2(140, 100)
	panel.add_child(controls)

	var close_btn = Button.new()
	close_btn.text = "✕"
	close_btn.tooltip_text = _text("关闭（Esc）", "Close (Esc)")
	close_btn.flat = true
	close_btn.add_theme_font_size_override("font_size", 14)
	close_btn.add_theme_color_override("font_color", Color(0.8, 0.3, 0.3))
	close_btn.position = Vector2(pw - 30, 6)
	close_btn.size = Vector2(24, 24)
	close_btn.pressed.connect(self._close)
	panel.add_child(close_btn)
	frame_ready.emit(panel, close_btn)

func _landing_position() -> Vector2:
	var landing: Vector2 = piece_pos
	while not _collides(current_piece.blocks, landing + Vector2.DOWN):
		landing += Vector2.DOWN
	return landing

func _draw_grid():
	for row in range(ROWS):
		for col in range(COLS):
			var background = Color("10212d") if (row + col) % 2 == 0 else Color("142631")
			preview_cells[row][col].color = background if grid[row][col] == null else grid[row][col]
	if current_piece == null or game_over: return
	var landing := _landing_position()
	for block in current_piece.blocks:
		var ghost: Vector2 = landing + block
		if ghost.y >= 0:
			preview_cells[int(ghost.y)][int(ghost.x)].color = Color("12222c").lerp(current_piece.color, 0.32)
	for block in current_piece.blocks:
		var cell: Vector2 = piece_pos + block
		if cell.y >= 0:
			preview_cells[int(cell.y)][int(cell.x)].color = current_piece.color

func _spawn_piece():
	if next_piece == null:
		next_piece = _random_piece()
	current_piece = next_piece
	next_piece = _random_piece()
	piece_pos = Vector2(3, 0)
	for index in range(next_blocks.size()):
		next_blocks[index].position = next_piece.blocks[index] * 17 + Vector2(COLS * CELL + 30, 66)
		next_blocks[index].color = next_piece.color
	if _collides(current_piece.blocks, piece_pos):
		game_over = true
		_draw_grid()
		_update_ui()
		_show_game_over()
	else:
		_draw_grid()

func _show_game_over():
	_sfx("lose")
	var pw = panel.size.x; var ph = panel.size.y
	var lbl = Label.new()
	lbl.text = _text("游戏结束", "Game over")
	lbl.add_theme_font_size_override("font_size", 22)
	lbl.add_theme_color_override("font_color", Color(1, 0.2, 0.2))
	lbl.position = Vector2(pw/2 - 80, ph/2 - 40)
	lbl.size = Vector2(160, 30); lbl.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	panel.add_child(lbl)
	var rst = Button.new()
	rst.text = _text("↻ 重新开始", "↻ Restart")
	rst.flat = true
	rst.add_theme_font_size_override("font_size", 14)
	rst.add_theme_color_override("font_color", Color(0.8, 0.8, 0.9))
	rst.position = Vector2(pw/2 - 50, ph/2)
	rst.size = Vector2(100, 28)
	rst.pressed.connect(self.start_game)
	panel.add_child(rst)

func _random_piece():
	if piece_bag.is_empty():
		piece_bag.assign(piece_order)
		piece_bag.shuffle()
	var kind = piece_bag.pop_back()
	var piece = pieces[kind]
	return {kind = kind, blocks = piece.blocks.duplicate(), color = piece.color}

func _rotate_blocks(blocks):
	var rotated = []
	for b in blocks:
		rotated.append(Vector2(-b.y, b.x))
	return rotated

func _collides(blocks, pos):
	for b in blocks:
		var bx = int(pos.x + b.x)
		var by = int(pos.y + b.y)
		if bx < 0 or bx >= COLS or by >= ROWS:
			return true
		if by >= 0 and grid[by][bx] != null:
			return true
	return false

func _lock_piece():
	for b in current_piece.blocks:
		var bx = int(piece_pos.x + b.x)
		var by = int(piece_pos.y + b.y)
		if by < 0:
			game_over = true
			_draw_grid()
			_show_game_over()
			return
		if by < ROWS and bx >= 0 and bx < COLS:
			grid[by][bx] = current_piece.color
	_clear_lines()
	_spawn_piece()
	_draw_grid()
	_update_ui()

func _clear_lines():
	var cleared = 0
	for r in range(ROWS):
		var full = true
		for c in range(COLS):
			if grid[r][c] == null:
				full = false; break
		if full:
			grid.remove_at(r)
			grid.insert(0, [])
			for c in range(COLS):
				grid[0].append(null)
			cleared += 1
	_sfx("clear" if cleared > 0 else "lock")
	if cleared > 0:
		var pts = [0, 100, 300, 500, 800]
		score += pts[min(cleared, 4)]
		lines += cleared
		level = 1 + lines / 10
		drop_interval = max(0.05, 0.5 - (level - 1) * 0.03)
		_update_ui()

func _move(dx, dy):
	var new_pos = piece_pos + Vector2(dx, dy)
	if not _collides(current_piece.blocks, new_pos):
		piece_pos = new_pos
		_draw_grid()
		return true
	return false

func _rotate():
	if current_piece.kind == "O": return
	var rotated = _rotate_blocks(current_piece.blocks)
	if not _collides(rotated, piece_pos):
		current_piece.blocks = rotated
		_sfx("turn")
	else:
		for kick in [Vector2(-1,0), Vector2(1,0), Vector2(0,-1), Vector2(-2,0), Vector2(2,0)]:
			if not _collides(rotated, piece_pos + kick):
				current_piece.blocks = rotated
				piece_pos += kick
				_sfx("turn")
				break
	_draw_grid()

func _hard_drop():
	var landing := _landing_position()
	score += 2 * int(landing.y - piece_pos.y)
	piece_pos = landing
	drop_timer = 0.0
	_lock_piece()

func _update_ui():
	score_label.text = _text("得分  ", "Score  ") + str(score)
	lines_label.text = _text("行数  ", "Lines  ") + str(lines)
	level_label.text = _text("级别  ", "Level  ") + str(level)

func _process(delta):
	if not started or game_over or paused: return
	drop_timer += delta
	if drop_timer >= drop_interval:
		drop_timer = 0.0
		if not _move(0, 1):
			_lock_piece()
			_draw_grid()
	if das_dir != 0:
		das_timer += delta
		var repeat_delay = das_delay if das_initial else das_interval
		if das_timer >= repeat_delay:
			das_initial = false
			das_timer -= repeat_delay
			_move(das_dir, 0)

func _clear_horizontal_input():
	held_horizontal_keys.clear()
	das_dir = 0
	das_timer = 0.0
	das_initial = true

func _notification(what):
	if what == NOTIFICATION_APPLICATION_FOCUS_OUT:
		_clear_horizontal_input()

func _horizontal_input(event: InputEventKey):
	if event.echo or paused:
		return
	held_horizontal_keys.erase(event.keycode)
	if event.pressed:
		held_horizontal_keys.append(event.keycode)
	var direction: int = 0 if held_horizontal_keys.is_empty() else HORIZONTAL_KEYS[held_horizontal_keys.back()]
	if direction != das_dir:
		das_dir = direction
		das_timer = 0.0
		das_initial = true
		if direction != 0:
			_move(direction, 0)

func _input(ev):
	if game_over:
		if ev is InputEventKey and ev.pressed and not ev.echo and (ev.keycode == KEY_ENTER or ev.keycode == KEY_R):
			start_game()
		return
	if not started or game_over: return
	if ev is InputEventKey and HORIZONTAL_KEYS.has(ev.keycode):
		_horizontal_input(ev)
		get_viewport().set_input_as_handled()
		return
	if ev is InputEventKey and ev.pressed and not ev.echo:
		match ev.keycode:
			KEY_UP, KEY_W:
				if not paused: _rotate()
			KEY_DOWN, KEY_S, KEY_SPACE:
				if not paused: _hard_drop()
			KEY_P:
				paused = not paused
				_clear_horizontal_input()
				if paused:
					var pw = panel.size.x; var ph = panel.size.y
					pause_overlay = ColorRect.new()
					pause_overlay.color = Color(0, 0, 0, 0.6)
					pause_overlay.size = Vector2(pw, ph)
					pause_overlay.mouse_filter = Control.MOUSE_FILTER_IGNORE
					panel.add_child(pause_overlay)
					var lbl = Label.new()
					lbl.text = _text("暂停\n按 P 继续", "Paused\nPress P to resume")
					lbl.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
					lbl.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
					lbl.add_theme_font_size_override("font_size", 24)
					lbl.add_theme_color_override("font_color", Color(1, 1, 1))
					lbl.size = Vector2(pw, ph)
					pause_overlay.add_child(lbl)
				else:
					if pause_overlay != null:
						pause_overlay.queue_free()
						pause_overlay = null
	elif ev is InputEventMouseButton and ev.pressed and not paused and panel.get_global_rect().has_point(ev.position):
		if ev.button_index == MOUSE_BUTTON_WHEEL_UP:
			_rotate()
		elif ev.button_index == MOUSE_BUTTON_WHEEL_DOWN:
			_hard_drop()
