extends "res://minigames/arcade_game.gd"

var board: Array
var revealed: Array
var flagged: Array
var rows: int = 9
var cols: int = 9
var mine_count: int = 10
var cell_size: int = 32
var offset_x: int = 40
var offset_y: int = 106
var game_over: bool = false
var first_click: bool = true
var flag_mode: bool = false
var timer: float = 0.0
var mines_remaining: int = 10
var started: bool = false
var won: bool = false

var cells: Array = []
var timer_label: Label
var mine_counter: Label
var panel: Panel
var mode_btn: Button

var _pan_x: float = 0.0
var _pan_y: float = 0.0
var _dragging: bool = false
var _drag_start: Vector2 = Vector2()
var _drag_cell_r: int = -1
var _drag_cell_c: int = -1
var grid_container: Control
var _init_pw: float = 0
var _init_ph: float = 0
var _init_cs: int = 32
var title_label: Label
var diff_row: HBoxContainer
var close_x_btn: Button
var bottom_bar: HBoxContainer

var touch_context = preload("res://scripts/TouchContextInput.cs").new()

func start():
	add_child(touch_context)
	StartGame()
	var t = Timer.new()
	t.wait_time = 0.5; t.one_shot = false
	t.timeout.connect(func(): 
		if started and not game_over and not won:
			timer += 0.5
			timer_label.text = "⏱ " + str(int(timer))
	)
	add_child(t)
	if is_inside_tree(): t.start()

func StartGame():
	StartNew(9, 9, 10)

func StartNew(nr: int, nc: int, nm: int):
	rows = nr; cols = nc; mine_count = nm
	game_over = false; first_click = true; started = false; won = false
	timer = 0.0; mines_remaining = nm
	flag_mode = false
	board = []
	revealed = []
	flagged = []
	for row in range(rows):
		var reveal_row = []
		var flag_row = []
		reveal_row.resize(cols)
		flag_row.resize(cols)
		reveal_row.fill(false)
		flag_row.fill(false)
		revealed.append(reveal_row)
		flagged.append(flag_row)
	cells = []

	cell_size = clampi(520 / max(rows, cols), 20, 48)
	var pw = cols * cell_size + 80
	var ph = rows * cell_size + offset_y + 66

	if panel != null:
		for ch in panel.get_children():
			panel.remove_child(ch)
			ch.queue_free()
		panel.queue_free()

	panel = _new_frame()
	panel.set_anchors_preset(Control.PRESET_CENTER)
	panel.offset_left = -pw/2; panel.offset_top = -ph/2
	panel.offset_right = pw/2; panel.offset_bottom = ph/2
	add_child(panel)

	panel.mouse_filter = Control.MOUSE_FILTER_STOP
	_style_frame(panel, Color("e5eeea"))

	title_label = Label.new()
	title_label.text = _text("扫雷", "Minesweeper")
	title_label.add_theme_font_size_override("font_size", 22)
	title_label.add_theme_color_override("font_color", Color(0.12, 0.14, 0.18))
	title_label.position = Vector2(pw/2 - 80, 8)
	title_label.size = Vector2(160, 30)
	title_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	panel.add_child(title_label)

	mine_counter = Label.new()
	mine_counter.text = "💣 " + str(mines_remaining)
	mine_counter.add_theme_font_size_override("font_size", 16)
	mine_counter.add_theme_color_override("font_color", Color(0.8, 0.15, 0.15))
	mine_counter.position = Vector2(10, 45)
	mine_counter.size = Vector2(100, 24)
	panel.add_child(mine_counter)

	timer_label = Label.new()
	timer_label.text = "⏱ 0"
	timer_label.add_theme_font_size_override("font_size", 16)
	timer_label.add_theme_color_override("font_color", Color(0.15, 0.15, 0.8))
	timer_label.position = Vector2(pw - 110, 45)
	timer_label.size = Vector2(100, 24)
	timer_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	panel.add_child(timer_label)

	diff_row = HBoxContainer.new()
	diff_row.alignment = BoxContainer.ALIGNMENT_CENTER
	diff_row.position = Vector2(pw/2 - 140, 44)
	diff_row.size = Vector2(280, 24)

	for diff in [[_text("初级 9×9", "Easy 9×9"), 9, 9, 10], [_text("中级 16×16", "Medium 16×16"), 16, 16, 40], [_text("高级 30×16", "Expert 30×16"), 16, 30, 99]]:
		var btn = Button.new()
		btn.text = diff[0]
		btn.flat = true; btn.add_theme_font_size_override("font_size", 11)
		btn.add_theme_color_override("font_color", Color("28665b") if diff[1] == rows and diff[2] == cols else Color("405154"))
		var dr = diff[1]; var dc = diff[2]; var dm = diff[3]
		btn.pressed.connect(self._Reset.bind(dr, dc, dm))
		diff_row.add_child(btn)
	panel.add_child(diff_row)

	close_x_btn = Button.new()
	close_x_btn.text = "✕"
	close_x_btn.tooltip_text = _text("关闭（Esc）", "Close (Esc)")
	close_x_btn.flat = true
	close_x_btn.add_theme_font_size_override("font_size", 14)
	close_x_btn.add_theme_color_override("font_color", Color(0.8, 0.3, 0.3))
	close_x_btn.position = Vector2(pw - 30, 6)
	close_x_btn.size = Vector2(24, 24)
	close_x_btn.pressed.connect(self._close)
	panel.add_child(close_x_btn)
	frame_ready.emit(panel, close_x_btn)

	# 雷区容器（裁剪超出部分，保持固定尺寸）
	_init_pw = pw; _init_ph = ph; _init_cs = cell_size
	grid_container = Control.new()
	grid_container.clip_contents = true
	grid_container.mouse_filter = Control.MOUSE_FILTER_PASS
	grid_container.position = Vector2(offset_x, offset_y)
	grid_container.size = Vector2(cols * _init_cs, rows * _init_cs)
	panel.add_child(grid_container)

	for r in range(rows):
		cells.append([])
		for c in range(cols):
			var cr = ColorRect.new()
			cr.color = Color("b5ccc7")
			cr.size = Vector2(cell_size - 2, cell_size - 2)
			cr.position = Vector2(c * cell_size, r * cell_size)
			var gui = Control.new()
			gui.mouse_filter = Control.MOUSE_FILTER_STOP
			gui.set_meta("cell", Vector2i(c, r))
			touch_context.BindSurface(gui, _on_square_pointer, true)
			gui.size = cr.size
			cr.add_child(gui)
			grid_container.add_child(cr)
			cells[r].append(cr)

	bottom_bar = HBoxContainer.new()
	bottom_bar.position = Vector2(offset_x, offset_y + rows * _init_cs + 6)
	bottom_bar.size = Vector2(cols * _init_cs, 32)
	var close_txt = Button.new()
	close_txt.text = _text("✕ 关闭", "✕ Close")
	close_txt.flat = true
	close_txt.add_theme_font_size_override("font_size", 12)
	close_txt.add_theme_color_override("font_color", Color(0.6, 0.2, 0.2))
	close_txt.pressed.connect(self._close)
	bottom_bar.add_child(close_txt)
	var spacer = Control.new()
	spacer.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	bottom_bar.add_child(spacer)
	panel.add_child(bottom_bar)
	var hint = Label.new()
	if DisplayServer.is_touchscreen_available():
		hint.text = _text("轻点翻开 · 长按插旗", "Tap to reveal · Hold to flag")
	else:
		hint.text = _text("左键翻开 · 右键插旗 · 滚轮缩放", "Left: reveal · Right: flag · Wheel: zoom")
	hint.add_theme_font_size_override("font_size", 11)
	hint.add_theme_color_override("font_color", Color("405154"))
	bottom_bar.add_child(hint)

	# mode_btn 放在最后，确保在最上层可点击
	mode_btn = Button.new()
	mode_btn.text = _text("⛏ 挖掘", "⛏ Reveal")
	mode_btn.flat = true
	mode_btn.add_theme_font_size_override("font_size", 12)
	mode_btn.add_theme_color_override("font_color", Color(0.2, 0.3, 0.6))
	mode_btn.position = Vector2(pw/2 - 48, 75)
	mode_btn.size = Vector2(96, 26)
	mode_btn.pressed.connect(self._ToggleMode)
	panel.add_child(mode_btn)

	# 重置平移 & 面板输入
	_pan_x = 0; _pan_y = 0; _dragging = false
	panel.gui_input.connect(_OnPanelInput)

func _ToggleMode():
	flag_mode = not flag_mode
	mode_btn.text = _text("🚩 标记", "🚩 Flag") if flag_mode else _text("⛏ 挖掘", "⛏ Reveal")
	mode_btn.add_theme_color_override("font_color", Color(0.8, 0.5, 0.1) if flag_mode else Color(0.2, 0.3, 0.6))

func _Reset(r: int, c: int, m: int):
	StartNew(r, c, m)

func _OnPanelInput(ev: InputEvent):
	if game_over or won: return
	if ev is InputEventMouseButton and ev.pressed:
		if ev.button_index == MOUSE_BUTTON_WHEEL_UP:
			_ZoomIn(); get_viewport().set_input_as_handled()
		elif ev.button_index == MOUSE_BUTTON_WHEEL_DOWN:
			_ZoomOut(); get_viewport().set_input_as_handled()
		elif ev.button_index == MOUSE_BUTTON_RIGHT:
			_dragging = true; _drag_start = get_viewport().get_mouse_position()
			_drag_cell_r = -1
			get_viewport().set_input_as_handled()
	elif ev is InputEventMouseButton and not ev.pressed:
		if ev.button_index == MOUSE_BUTTON_RIGHT:
			_dragging = false
	elif ev is InputEventMouseMotion and _dragging:
		var mp = get_viewport().get_mouse_position()
		_pan_x += mp.x - _drag_start.x; _pan_y += mp.y - _drag_start.y
		_drag_start = mp; _RefreshLayout()

func _unhandled_input(ev: InputEvent):
	if ev is InputEventMouseButton and (ev.button_index == MOUSE_BUTTON_RIGHT or ev.button_index == MOUSE_BUTTON_WHEEL_UP or ev.button_index == MOUSE_BUTTON_WHEEL_DOWN):
		if panel != null and panel.visible:
			get_viewport().set_input_as_handled()

func _ZoomIn():
	cell_size = min(cell_size + 4, 64)
	_RefreshLayout()

func _ZoomOut():
	cell_size = max(cell_size - 4, 16)
	_RefreshLayout()

func _RefreshLayout():
	if _init_pw <= 0: return
	_pan_x = clampf(_pan_x, minf(0.0, cols * (_init_cs - cell_size)), 0.0)
	_pan_y = clampf(_pan_y, minf(0.0, rows * (_init_cs - cell_size)), 0.0)
	# 面板和 UI 固定不动
	panel.offset_left = -_init_pw/2; panel.offset_top = -_init_ph/2
	panel.offset_right = _init_pw/2; panel.offset_bottom = _init_ph/2
	# 裁剪容器固定初始尺寸，超出部分自动隐藏
	grid_container.size = Vector2(cols * _init_cs, rows * _init_cs)
	for r in range(rows):
		for c in range(cols):
			var cr = cells[r][c]
			var sz = cell_size - 2
			cr.size = Vector2(sz, sz)
			cr.position = Vector2(c * cell_size + _pan_x, r * cell_size + _pan_y)
			for ch in cr.get_children():
				if ch is Control:
					ch.size = cr.size
				if ch is Label:
					ch.size = cr.size
					ch.add_theme_font_size_override("font_size", clamp(cell_size - 12, 8, 22))
	if bottom_bar != null:
		bottom_bar.position = Vector2(offset_x, offset_y + rows * _init_cs + 6)
		bottom_bar.size = Vector2(cols * _init_cs, 32)


func _on_square_pointer(square: Control, ev: InputEvent):
	var cell: Vector2i = square.get_meta("cell")
	_OnCellInput(ev, cell.y, cell.x)

func _OnCellInput(ev: InputEvent, r: int, c: int):
	if game_over or won: return
	if ev is InputEventMouseButton:
		if not ev.pressed and ev.button_index == MOUSE_BUTTON_RIGHT:
			if _drag_cell_r >= 0 and not _dragging:
				_ToggleFlag(_drag_cell_r, _drag_cell_c)
			_dragging = false; _drag_cell_r = -1; return
		if ev.pressed:
			if ev.button_index == MOUSE_BUTTON_WHEEL_UP:
				_ZoomIn(); get_viewport().set_input_as_handled(); return
			elif ev.button_index == MOUSE_BUTTON_WHEEL_DOWN:
				_ZoomOut(); get_viewport().set_input_as_handled(); return
			if ev.button_index == MOUSE_BUTTON_LEFT:
				if flag_mode:
					_ToggleFlag(r, c)
				else:
					if not flagged[r][c] and not revealed[r][c]:
						_RevealCell(r, c)
						if not game_over and not won: _sfx("reveal")
			elif ev.button_index == MOUSE_BUTTON_RIGHT:
				_drag_cell_r = r; _drag_cell_c = c; _dragging = false
				_drag_start = get_viewport().get_mouse_position()
				get_viewport().set_input_as_handled()
	elif ev is InputEventMouseMotion and ev.button_mask & MOUSE_BUTTON_MASK_RIGHT:
		var mp = get_viewport().get_mouse_position()
		if not _dragging:
			if mp.distance_to(_drag_start) < 5.0: return
			_dragging = true
		_pan_x += mp.x - _drag_start.x; _pan_y += mp.y - _drag_start.y
		_drag_start = mp; _RefreshLayout()

func _ToggleFlag(r: int, c: int):
	if r < 0 or r >= rows or c < 0 or c >= cols: return
	if revealed[r][c]: return
	flagged[r][c] = not flagged[r][c]
	if not won: _sfx("flag")
	_UpdateCellVisual(r, c)
	mines_remaining += -1 if flagged[r][c] else 1
	mine_counter.text = "💣 " + str(mines_remaining)

func _RevealCell(r: int, c: int):
	if game_over or won or r < 0 or r >= rows or c < 0 or c >= cols: return
	if flagged[r][c] or revealed[r][c]: return

	if first_click:
		_GenerateBoard(r, c)
		first_click = false
		started = true

	revealed[r][c] = true

	if board[r][c] == -1:
		_GameOver()
		return

	_UpdateCellVisual(r, c)

	if board[r][c] == 0:
		for dr in [-1, 0, 1]:
			for dc in [-1, 0, 1]:
				if dr == 0 and dc == 0: continue
				_RevealCell(r + dr, c + dc)

	_CheckWin()

func _GenerateBoard(safe_r: int, safe_c: int):
	for row in range(rows):
		var values = []
		values.resize(cols)
		values.fill(0)
		board.append(values)

	var rng = RandomNumberGenerator.new()
	var placed = 0
	while placed < mine_count:
		var rr = rng.randi_range(0, rows - 1)
		var rc = rng.randi_range(0, cols - 1)
		if board[rr][rc] == -1: continue
		if abs(rr - safe_r) <= 1 and abs(rc - safe_c) <= 1: continue
		board[rr][rc] = -1
		placed += 1

	for r in range(rows):
		for c in range(cols):
			if board[r][c] == -1: continue
			var cnt = 0
			for dr in [-1, 0, 1]:
				for dc in [-1, 0, 1]:
					var nr = r + dr; var nc = c + dc
					if nr >= 0 and nr < rows and nc >= 0 and nc < cols and board[nr][nc] == -1:
						cnt += 1
			board[r][c] = cnt

func _UpdateCellVisual(r: int, c: int):
	var cr = cells[r][c]
	if revealed[r][c]:
		if board[r][c] == -1:
			cr.color = Color(0.9, 0.2, 0.2)
		elif board[r][c] == 0:
			cr.color = Color(0.85, 0.88, 0.9)
		else:
			cr.color = Color(0.8, 0.82, 0.85)
	elif flagged[r][c]:
		cr.color = Color(0.9, 0.5, 0.1)
	else:
		cr.color = Color("b5ccc7")

	# 移除旧 label
	for ch in cr.get_children():
		if ch is Label:
			cr.remove_child(ch); ch.queue_free()

	if revealed[r][c] and board[r][c] >= 0:
		var lbl = Label.new()
		lbl.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		lbl.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
		lbl.size = cr.size
		lbl.add_theme_font_size_override("font_size", clamp(cell_size - 12, 8, 22))
		cr.add_child(lbl)
		if board[r][c] > 0:
			var nums = [Color(0.2, 0.4, 0.9), Color(0.2, 0.7, 0.2), Color(0.9, 0.2, 0.2),
				Color(0.2, 0.2, 0.8), Color(0.7, 0.1, 0.1), Color(0.2, 0.6, 0.6),
				Color(0.3, 0.3, 0.3), Color(0.5, 0.5, 0.5)]
			lbl.text = str(board[r][c])
			lbl.add_theme_color_override("font_color", nums[board[r][c] - 1])
	elif revealed[r][c] and board[r][c] == -1:
		var lbl = Label.new()
		lbl.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		lbl.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
		lbl.size = cr.size
		lbl.add_theme_font_size_override("font_size", clamp(cell_size - 12, 8, 22))
		lbl.text = "💣"
		lbl.add_theme_color_override("font_color", Color(0, 0, 0))
		cr.add_child(lbl)
	elif flagged[r][c]:
		var flag = Label.new()
		flag.text = "⚑"
		flag.mouse_filter = Control.MOUSE_FILTER_IGNORE
		flag.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		flag.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
		flag.size = cr.size
		flag.add_theme_color_override("font_color", Color("482c0f"))
		flag.add_theme_font_size_override("font_size", clamp(cell_size - 12, 8, 22))
		cr.add_child(flag)

func _GameOver():
	_sfx("lose")
	game_over = true
	for r in range(rows):
		for c in range(cols):
			if board[r][c] == -1:
				revealed[r][c] = true
				_UpdateCellVisual(r, c)
	var msg = Label.new()
	msg.text = _text("踩雷了！选择难度重开", "Mine hit! Pick a difficulty to restart")
	msg.add_theme_font_size_override("font_size", 16)
	msg.add_theme_color_override("font_color", Color(0.9, 0.2, 0.2))
	msg.position = Vector2(offset_x, offset_y + rows * _init_cs + 34)
	msg.size = Vector2(cols * _init_cs, 30)
	msg.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	panel.add_child(msg)

func _CheckWin():
	if won: return
	var revealed_count = 0
	for r in range(rows):
		for c in range(cols):
			if revealed[r][c]: revealed_count += 1
	if revealed_count == rows * cols - mine_count:
		won = true
		_sfx("win")
		var msg = Label.new()
		msg.text = _text("清雷成功！用时 ", "Board cleared in ") + str(int(timer)) + _text(" 秒", "s")
		msg.add_theme_font_size_override("font_size", 16)
		msg.add_theme_color_override("font_color", Color(0.2, 0.7, 0.3))
		msg.position = Vector2(offset_x, offset_y + rows * _init_cs + 34)
		msg.size = Vector2(cols * _init_cs, 30)
		msg.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		panel.add_child(msg)
		for r in range(rows):
			for c in range(cols):
				if flagged[r][c] and board[r][c] != -1:
					_ToggleFlag(r, c)
