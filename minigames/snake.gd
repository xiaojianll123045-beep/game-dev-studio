extends "res://minigames/arcade_game.gd"

var panel: Panel

const CELL = 24
const COLS = 20
const ROWS = 20
const GRID_W = COLS * CELL
const GRID_H = ROWS * CELL

var snake = []
var food = Vector2()
var dir = Vector2(1, 0)
var turn_queue: Array[Vector2] = []
var moving := false
var boosting := false
var score = 0
var game_over = false
var won = false
var move_timer = 0.0
var move_interval = 0.15
var food_label: Label
var score_label: Label
var board_view: Control
var segments: Array[ColorRect] = []

func start():
	start_game()

func start_game():
	snake = [Vector2(3, ROWS/2), Vector2(2, ROWS/2), Vector2(1, ROWS/2)]
	dir = Vector2.RIGHT
	turn_queue.clear()
	moving = false
	boosting = false
	score = 0; game_over = false; won = false
	move_interval = 0.15; move_timer = 0.0
	_build_ui()
	_spawn_food()
	_draw_all()

func _build_ui():
	if panel != null: panel.queue_free()
	var pw = GRID_W + 220; var ph = GRID_H + 60
	panel = _new_frame()
	panel.set_anchors_preset(Control.PRESET_CENTER)
	panel.offset_left = -pw/2; panel.offset_top = -ph/2
	panel.offset_right = pw/2; panel.offset_bottom = ph/2
	panel.mouse_filter = Control.MOUSE_FILTER_STOP
	add_child(panel)
	_style_frame(panel, Color("15232c"))

	board_view = Control.new()
	board_view.clip_contents = true
	board_view.mouse_filter = Control.MOUSE_FILTER_IGNORE
	board_view.position = Vector2(20, 10)
	board_view.size = Vector2(GRID_W, GRID_H)
	panel.add_child(board_view)
	segments.clear()
	for row in range(ROWS):
		for col in range(COLS):
			var tile = ColorRect.new()
			tile.position = Vector2(col, row) * CELL
			tile.size = Vector2.ONE * CELL
			tile.color = Color("0d1922") if (row + col) % 2 == 0 else Color("101f29")
			tile.mouse_filter = Control.MOUSE_FILTER_IGNORE
			board_view.add_child(tile)

	var ox = GRID_W + 30
	var title = Label.new()
	title.text = _text("贪吃蛇", "Snake")
	title.add_theme_font_size_override("font_size", 16)
	title.add_theme_color_override("font_color", Color(0.9, 0.9, 0.95))
	title.position = Vector2(ox, 10); title.size = Vector2(120, 24)
	panel.add_child(title)

	score_label = Label.new()
	score_label.position = Vector2(ox, 45); score_label.size = Vector2(120, 40)
	score_label.add_theme_font_size_override("font_size", 13)
	score_label.add_theme_color_override("font_color", Color(1,1,1))
	panel.add_child(score_label)

	var info = Label.new()
	info.text = _text("方向键 / WASD 转向\n按住空格加速\n方向键开始", "Arrows / WASD: steer\nHold Space to boost\nPress a direction to start")
	info.add_theme_font_size_override("font_size", 12)
	info.add_theme_color_override("font_color", Color("a6bdc4"))
	info.position = Vector2(ox, 98); info.size = Vector2(175, 80)
	panel.add_child(info)

	var close_btn = Button.new()
	close_btn.text = "✕"; close_btn.flat = true
	close_btn.tooltip_text = _text("关闭（Esc）", "Close (Esc)")
	close_btn.add_theme_font_size_override("font_size", 14)
	close_btn.add_theme_color_override("font_color", Color(0.8, 0.3, 0.3))
	close_btn.position = Vector2(pw - 30, 6); close_btn.size = Vector2(24, 24)
	close_btn.pressed.connect(self._close)
	panel.add_child(close_btn)
	frame_ready.emit(panel, close_btn)

	food_label = Label.new()
	food_label.text = "🍎"
	food_label.add_theme_font_size_override("font_size", 20)
	food_label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	food_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	food_label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	board_view.add_child(food_label)

func _spawn_food():
	var free_cells: Array[Vector2] = []
	for row in range(ROWS):
		for col in range(COLS):
			var cell = Vector2(col, row)
			if cell not in snake:
				free_cells.append(cell)
	if free_cells.is_empty():
		food_label.hide()
		return
	food = free_cells.pick_random()
	food_label.position = food * CELL
	food_label.size = Vector2.ONE * CELL

func _draw_all():
	while segments.size() < snake.size():
		var segment = ColorRect.new()
		segment.size = Vector2.ONE * (CELL - 2)
		segment.mouse_filter = Control.MOUSE_FILTER_IGNORE
		board_view.add_child(segment)
		segments.append(segment)
	for index in snake.size():
		segments[index].position = snake[index] * CELL + Vector2.ONE
		segments[index].color = Color("b7f77f") if index == 0 else Color("4dbc7d")

func _input(ev):
	if ev is not InputEventKey or ev.echo: return
	if (game_over or won) and ev.pressed and ev.keycode in [KEY_ENTER, KEY_R]:
		start_game()
		get_viewport().set_input_as_handled()
		return
	if game_over or won: return
	if ev.keycode == KEY_SPACE:
		boosting = ev.pressed
		get_viewport().set_input_as_handled()
		return
	if not ev.pressed: return
	var turn := Vector2.ZERO
	match ev.keycode:
		KEY_UP, KEY_W: turn = Vector2.UP
		KEY_DOWN, KEY_S: turn = Vector2.DOWN
		KEY_LEFT, KEY_A: turn = Vector2.LEFT
		KEY_RIGHT, KEY_D: turn = Vector2.RIGHT
	if turn == Vector2.ZERO: return
	var last_turn: Vector2 = dir if turn_queue.is_empty() else turn_queue.back()
	if turn != -last_turn:
		moving = true
		if turn != last_turn and turn_queue.size() < 2:
			turn_queue.append(turn)
	get_viewport().set_input_as_handled()

func _process(delta):
	if panel == null or not moving or game_over or won: return
	move_timer -= delta
	if move_timer > 0: return
	move_timer += move_interval * (0.45 if boosting else 1.0)
	if not turn_queue.is_empty():
		dir = turn_queue.pop_front()
		_sfx("turn")
	var head: Vector2 = snake[0] + dir
	if head.x < 0 or head.x >= COLS or head.y < 0 or head.y >= ROWS:
		game_over = true
		_info_msg(_text("撞墙了！", "Hit the wall!"))
		return
	var ate: bool = head == food
	# The tail vacates its cell on the same tick when the snake does not grow.
	var collision_length = snake.size() if ate else snake.size() - 1
	for index in collision_length:
		if snake[index] == head:
			game_over = true
			_info_msg(_text("撞到自己了！", "Hit your tail!"))
			return
	snake.push_front(head)
	if ate:
		score += 1
		_sfx("pickup")
		move_interval = max(0.065, 0.15 - score * 0.004)
		_spawn_food()
	else:
		snake.pop_back()
	_draw_all()
	_update_ui()
	if snake.size() == COLS * ROWS:
		won = true
		_info_msg(_text("满屏通关！", "Board filled!"))

func _info_msg(msg):
	_sfx("win" if won else "lose")
	var lbl = Label.new()
	lbl.text = msg
	lbl.add_theme_font_size_override("font_size", 20)
	lbl.add_theme_color_override("font_color", Color(1, 0.2, 0.2))
	lbl.position = Vector2(panel.size.x/2 - 100, panel.size.y/2 - 20)
	lbl.size = Vector2(200, 40); lbl.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	panel.add_child(lbl)
	# 重置按钮
	var rst = Button.new()
	rst.text = _text("↻ 重新开始", "↻ Restart")
	rst.flat = true
	rst.add_theme_font_size_override("font_size", 14)
	rst.add_theme_color_override("font_color", Color(0.8, 0.8, 0.9))
	rst.position = Vector2(panel.size.x/2 - 50, panel.size.y/2 + 20)
	rst.size = Vector2(100, 28)
	rst.pressed.connect(self.start_game)
	panel.add_child(rst)

func _update_ui():
	score_label.text = _text("长度  ", "Length  ") + str(snake.size()) + _text("\n得分  ", "\nScore  ") + str(score)
