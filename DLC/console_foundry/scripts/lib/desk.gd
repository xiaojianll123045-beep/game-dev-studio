extends RefCounted

const Balance = preload("balance.gd")
const Supply = preload("supply.gd")
const FieldGuide = preload("field_guide.gd")
const GUIDE_SETTINGS := "user://console_foundry_ui.cfg"
const TOPICS := [["ecosystem", "catalog"], ["hardware", "design"], ["hardware", "lineup"],
	["ecosystem", "partners"], ["lifecycle", ""], ["ledger", "reports"], ["factories", ""],
	["regions", "markets"], ["regions", "markets"]]
const INK := Color("152b40")
const MUTED := Color("405a70")
const TEAL := Color("177568")
const AMBER := Color("975629")
const PAPER := Color("faf7f0")
const BORDER := Color("c9d5d3")
const WHITE := Color("ffffff")
const WASH := Color("e5f0ed")
const DISABLED_INK := Color("58666e")
const PAGES := ["launch", "hardware", "factories", "regions", "ecosystem", "lifecycle", "ledger", "guide"]

var bridge: Object
var model: RefCounted
var folder: String
var locale: Dictionary
var lang := ""
var _argument_slots := RegEx.create_from_string(r"\{([0-9]+)\}")
var root: VBoxContainer
var body: VBoxContainer
var metrics: Array[Label] = []
var scroll: ScrollContainer
var status: Label
var notice: Button
var tabs: GridContainer
var compact_tabs: OptionButton
var tab_buttons: Array[Button] = []
var page_banner: Control
var banner_art: TextureRect
var design_columns: BoxContainer
var design_summary: Control
var page := "launch"
var _status_key := ""
var _art := {}
var _selected_machine := -1
var _catalog_page := 0
var _partner_page := 0
var _region := "east_asia"
var _guide_enabled := true
var _guide_topic := 0
var _guide_sections: Dictionary = {}
var _guide_card: Control
var _guide_title: Label
var _guide_summary: Label
var _guide_action: Button
var _guide_progress: ProgressBar
var _guide_next: Dictionary = {}
var _production_rows: VBoxContainer

func _init(host: Object, product: RefCounted, path: String) -> void:
	bridge = host
	model = product
	folder = path

func _load_text(language: String) -> void:
	lang = language
	locale.clear()
	var priority := ["zh", "en"] if language not in ["zh", "zh_TW", "lzh"] else ["en", "zh"]
	if language not in priority: priority.append(language)
	for code: String in priority:
		var file := folder.path_join("locales/%s.json" % code)
		if not FileAccess.file_exists(file): continue
		var entries: Variant = JSON.parse_string(FileAccess.get_file_as_string(file))
		if not entries is Dictionary: continue
		for key in entries:
			if entries[key] is String and not entries[key].strip_edges().is_empty():
				locale[key] = entries[key]

func t(key: String, values: Array = []) -> String:
	var language := str(bridge.get_lang())
	if lang != language: _load_text(language)
	var template: String = locale.get(key, key)
	if values.is_empty(): return template
	# Match the template once so braces inside a player's name remain literal.
	var matches := _argument_slots.search_all(template)
	matches.reverse()
	for slot in matches:
		var index := slot.get_string(1).to_int()
		if index < values.size():
			template = template.left(slot.get_start()) + str(values[index]) + template.substr(slot.get_end())
	return template

func cash(value: int) -> String:
	var digits := str(absi(value))
	var grouped := ""
	for index in digits.length():
		if index > 0 and (digits.length() - index) % 3 == 0: grouped += ","
		grouped += digits[index]
	return ("−¥" if value < 0 else "¥") + grouped

func pct(value: float) -> String:
	return "%.1f%%" % (value * 100.0)

func when(month: int) -> String:
	return t("date", [month / 12 + 1, month % 12 + 1])

func open() -> void:
	if is_instance_valid(root) and root.is_inside_tree() and root.is_visible_in_tree(): return
	var preferences := ConfigFile.new()
	if preferences.load(GUIDE_SETTINGS) == OK:
		_guide_enabled = preferences.get_value("guide", "show_hints", true) == true
	root = bridge.foundry_open(t("title"))
	if not is_instance_valid(root): return
	var outer := root.get_parent() as ScrollContainer
	outer.vertical_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	outer.follow_focus = false
	root.size_flags_vertical = Control.SIZE_EXPAND_FILL
	root.add_theme_constant_override("separation", 8)
	_make_navigation()
	status = _label(root, "", 14, TEAL)
	status.hide()
	scroll = ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.follow_focus = true
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	root.add_child(scroll)
	body = VBoxContainer.new()
	body.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	body.add_theme_constant_override("separation", 12)
	scroll.add_child(body)
	root.resized.connect(_layout)
	_render()

func _make_navigation() -> void:
	tabs = GridContainer.new()
	tabs.columns = 4
	tabs.add_theme_constant_override("h_separation", 6)
	tabs.add_theme_constant_override("v_separation", 6)
	root.add_child(tabs)
	tab_buttons.clear()
	var group := ButtonGroup.new()
	for id: String in PAGES:
		var tab := _button(tabs, t("page." + id), func() -> void: _switch(id))
		tab.toggle_mode = true
		tab.button_group = group
		tab.add_theme_stylebox_override("pressed", _style(TEAL, TEAL, 7))
		tab.add_theme_stylebox_override("hover_pressed", _style(Color("125b52"), TEAL, 7))
		tab.add_theme_color_override("font_pressed_color", WHITE)
		tab.add_theme_color_override("font_hover_pressed_color", WHITE)
		tab_buttons.append(tab)
	compact_tabs = OptionButton.new()
	_style_picker(compact_tabs)
	for id: String in PAGES: compact_tabs.add_item(t("page." + id))
	compact_tabs.item_selected.connect(func(index: int) -> void: _switch(PAGES[index]))
	root.add_child(compact_tabs)

func _layout() -> void:
	var compact := root.size.x < 690 or root.size.y < 380
	tabs.visible = not compact
	compact_tabs.visible = compact
	if is_instance_valid(page_banner):
		page_banner.visible = not compact or page == "launch"
		banner_art.visible = not compact and banner_art.texture != null
	if is_instance_valid(design_columns):
		var stacked := root.size.x < 830
		design_columns.vertical = stacked
		design_summary.custom_minimum_size.x = 0 if stacked else 278

func month_changed() -> void:
	if not is_instance_valid(root) or not root.is_inside_tree() or not root.is_visible_in_tree(): return
	# Keep player edits intact while the studio clock runs.
	if page == "ledger": _render()
	else:
		model.sync()
		_update_summary()
		_update_production_queue()
		_refresh_guide()

func _update_summary() -> void:
	var mode: Dictionary = model.state
	if not metrics.is_empty():
		metrics[0].text = cash(int(bridge.foundry_cash()))
		metrics[1].text = t("metric.units", [model.total_installed(mode)])
		metrics[2].text = "%d / 100" % int(mode.trust)
		metrics[3].text = cash(int(mode.arrears))
		metrics[3].add_theme_color_override("font_color", AMBER if int(mode.arrears) > 0 else INK)
	if is_instance_valid(notice):
		var incident: Dictionary = mode.incident
		notice.visible = not incident.is_empty()
		if notice.visible: notice.text = t("urgent", [t("incident." + str(incident.kind))])
	status.visible = not _status_key.is_empty()
	if status.visible:
		status.text = t("result." + _status_key)
		status.add_theme_color_override("font_color", TEAL if _status_key == "done" else Color("913e22"))

func _render(reset_scroll: bool = false) -> void:
	if not is_instance_valid(body) or not body.is_inside_tree(): return
	var position := 0 if reset_scroll else scroll.scroll_vertical
	metrics.clear()
	_guide_sections.clear()
	_guide_card = null
	_production_rows = null
	notice = null
	page_banner = null
	banner_art = null
	design_columns = null
	design_summary = null
	for child in body.get_children():
		body.remove_child(child)
		child.queue_free()
	model.sync()
	var index := PAGES.find(page)
	for tab_index in tab_buttons.size():
		tab_buttons[tab_index].set_pressed_no_signal(tab_index == index)
	compact_tabs.select(index)
	var dependency: String = bridge.foundry_dependency()
	if not dependency.is_empty() or model.blocked:
		_label(_card(body), t("result." + (dependency if not dependency.is_empty() else "save")), 16, AMBER)
	else:
		_page_header()
		if bridge.has_method("studio_page_tutorial"):
			bridge.studio_page_tutorial(body, "console_foundry/" + page, t("page." + page), t("purpose." + page))
		if _guide_enabled or page == "guide": _make_guide_card()
		match page:
			"launch": _launch()
			"hardware": _hardware()
			"ecosystem": _ecosystem()
			"factories": _factories()
			"regions": _regions()
			"lifecycle": _lifecycle()
			"ledger": _ledger()
			"guide": _guide()
	_update_summary()
	_refresh_guide()
	_layout()
	scroll.set_deferred("scroll_vertical", position)

func _page_header() -> void:
	var card := _card(body, "", WASH)
	page_banner = card.get_parent() as Control
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 18)
	card.add_child(row)
	var copy := VBoxContainer.new()
	copy.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	copy.alignment = BoxContainer.ALIGNMENT_CENTER
	copy.add_theme_constant_override("separation", 5)
	row.add_child(copy)
	_label(copy, t("page." + page), 22)
	_label(copy, t("purpose." + page), 14, MUTED)
	var art: String = {"launch": "hero", "factories": "hardware", "regions": "ecosystem"}.get(page, page)
	banner_art = _image(row, art, 88)
	banner_art.custom_minimum_size.x = 240
	banner_art.size_flags_horizontal = Control.SIZE_FILL
	if page == "launch":
		var tiles := _flow(card)
		for key in ["cash", "installed", "trust", "arrears"]:
			var tile := _card(tiles, "", WHITE, 9)
			tile.get_parent().custom_minimum_size.x = 146
			_label(tile, t("metric." + key), 13, MUTED)
			metrics.append(_label(tile, "", 17))
	if page != "lifecycle":
		notice = _button(body, "", func() -> void: _switch("lifecycle"))
		notice.hide()

func _switch(id: String) -> void:
	if page == id: return
	page = id
	_status_key = ""
	_render(true)

func _result(success: bool) -> void:
	_status_key = "done" if success else model.error
	if success: call_deferred("_render")
	else: _update_summary()

func _flow(parent: Control) -> HFlowContainer:
	var flow := HFlowContainer.new()
	flow.add_theme_constant_override("h_separation", 8)
	flow.add_theme_constant_override("v_separation", 8)
	flow.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	parent.add_child(flow)
	return flow

func _style(background: Color, edge: Color, margin: int = 0) -> StyleBoxFlat:
	var style := StyleBoxFlat.new()
	style.bg_color = background
	style.border_color = edge
	style.set_border_width_all(1)
	style.set_corner_radius_all(8)
	style.content_margin_left = margin
	style.content_margin_right = margin
	style.content_margin_top = margin
	style.content_margin_bottom = margin
	return style

func _card(parent: Control, title: String = "", fill: Color = PAPER, padding: int = 13) -> VBoxContainer:
	var panel := PanelContainer.new()
	panel.add_theme_stylebox_override("panel", _style(fill, BORDER, padding))
	panel.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	parent.add_child(panel)
	var content := VBoxContainer.new()
	content.add_theme_constant_override("separation", 8)
	panel.add_child(content)
	if not title.is_empty(): _label(content, title, 17, INK)
	return content

func _label(parent: Control, text: String, size: int = 14, color: Color = INK) -> Label:
	var label := Label.new()
	label.text = text
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.add_theme_font_size_override("font_size", size)
	label.add_theme_color_override("font_color", color)
	label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	parent.add_child(label)
	return label

func _button(parent: Control, text: String, callback: Callable, primary: bool = false) -> Button:
	var button := Button.new()
	button.text = text
	button.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	button.custom_minimum_size = Vector2(116, 35)
	button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	button.add_theme_font_size_override("font_size", 14)
	_style_button(button, primary)
	button.pressed.connect(callback)
	parent.add_child(button)
	return button

func _focus_style() -> StyleBoxFlat:
	var style := _style(Color.TRANSPARENT, Color("227d72"))
	style.set_border_width_all(2)
	return style

func _style_button(button: Button, primary: bool = false) -> void:
	var fills := [TEAL, Color("19695e"), Color("125b52")] if primary else [Color("edf2f0"), Color("d8eee8"), Color("c9e4de")]
	var states := ["normal", "hover", "pressed"]
	for index in states.size():
		button.add_theme_stylebox_override(states[index], _style(fills[index], BORDER, 7))
	button.add_theme_stylebox_override("disabled", _style(Color("e5e7e4"), BORDER, 7))
	button.add_theme_stylebox_override("focus", _focus_style())
	for suffix in ["", "_hover", "_pressed", "_hover_pressed", "_focus"]:
		button.add_theme_color_override("font" + suffix + "_color", WHITE if primary else INK)
	button.add_theme_color_override("font_disabled_color", DISABLED_INK)
	button.mouse_default_cursor_shape = Control.CURSOR_POINTING_HAND

func _image(parent: Control, asset: String, height: int, height_limit: int = 0) -> TextureRect:
	var canvas := TextureRect.new()
	canvas.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	canvas.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_COVERED
	canvas.texture_filter = CanvasItem.TEXTURE_FILTER_NEAREST
	canvas.custom_minimum_size.y = height
	canvas.mouse_filter = Control.MOUSE_FILTER_IGNORE
	canvas.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	canvas.texture = _texture(asset)
	canvas.visible = canvas.texture != null
	parent.add_child(canvas)
	if height_limit > 0:
		var resize := func() -> void: canvas.custom_minimum_size.y = clampf(canvas.size.x * 0.30, height, height_limit)
		canvas.resized.connect(resize)
		resize.call_deferred()
	return canvas

func _field(parent: Control, name: String) -> VBoxContainer:
	var item := VBoxContainer.new()
	item.custom_minimum_size.x = 132
	item.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	parent.add_child(item)
	_label(item, name, 13, MUTED)
	return item

func _number(parent: Control, name: String, min_value: int, max_value: int, initial: int, step: int = 1) -> SpinBox:
	var field := _field(parent, name)
	var spinner := SpinBox.new()
	spinner.min_value = min_value
	spinner.max_value = max_value
	spinner.step = step
	spinner.value = initial
	spinner.custom_minimum_size.y = 36
	spinner.add_theme_constant_override("buttons_width", 25)
	spinner.add_theme_constant_override("field_and_buttons_separation", 3)
	for direction in ["up", "down"]:
		spinner.add_theme_color_override(direction + "_icon_modulate", MUTED)
		spinner.add_theme_color_override(direction + "_hover_icon_modulate", TEAL)
		spinner.add_theme_color_override(direction + "_pressed_icon_modulate", INK)
	_style_input(spinner.get_line_edit())
	field.add_child(spinner)
	return spinner

func _style_input(input: LineEdit) -> void:
	input.add_theme_color_override("font_color", INK)
	input.add_theme_color_override("font_placeholder_color", MUTED)
	input.add_theme_color_override("caret_color", INK)
	input.add_theme_color_override("selection_color", Color("c9e4de"))
	input.add_theme_color_override("font_selected_color", INK)
	input.add_theme_stylebox_override("normal", _style(WHITE, BORDER, 7))
	input.add_theme_stylebox_override("focus", _focus_style())

func _pick(parent: Control, name: String, entries: Array) -> OptionButton:
	var field := _field(parent, name)
	var menu := OptionButton.new()
	_style_picker(menu)
	for text in entries: menu.add_item(str(text))
	field.add_child(menu)
	return menu

func _style_picker(menu: OptionButton) -> void:
	menu.custom_minimum_size = Vector2(132, 36)
	menu.fit_to_longest_item = false
	menu.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	menu.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_style_button(menu)
	menu.add_theme_constant_override("modulate_arrow", 1)
	menu.add_theme_constant_override("arrow_margin", 9)
	var popup := menu.get_popup()
	popup.add_theme_stylebox_override("panel", _style(WHITE, BORDER, 5))
	popup.add_theme_stylebox_override("hover", _style(WASH, WASH, 5))
	popup.add_theme_color_override("font_color", INK)
	popup.add_theme_color_override("font_hover_color", INK)
	popup.add_theme_color_override("font_disabled_color", DISABLED_INK)
	popup.add_theme_constant_override("v_separation", 8)

func _check(parent: Control, name: String, value: bool) -> CheckBox:
	var control := CheckBox.new()
	control.text = name
	control.button_pressed = value
	control.custom_minimum_size.y = 38
	control.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_style_button(control)
	if bridge.has_method("foundry_style_toggle"):
		bridge.foundry_style_toggle(control, INK)
	control.add_theme_color_override("font_disabled_color", DISABLED_INK)
	parent.add_child(control)
	return control

func _action_card(parent: Control, title: String, content: String) -> VBoxContainer:
	var card := _card(parent, title)
	_label(card, content, 14, MUTED)
	return card

func _store_gate() -> bool:
	if model.state.store: return true
	var card := _action_card(body, t("store.title"), t("store.description"))
	_guide_sections["store"] = card.get_parent()
	var actions := _flow(card)
	_button(actions, t("store.open", [cash(Balance.STORE_COST)]), func() -> void: _result(model.store_open()), true)
	if page != "launch": _button(actions, t("guide.go", [t("page.launch")]), func() -> void: _jump_to("launch", "store"))
	return false

func _launch() -> void:
	if not _store_gate(): return
	var card := _action_card(body, t("launch.title"), t("launch.opened"))
	var actions := _flow(card)
	_button(actions, t("launch.digital"), func() -> void: _switch("ecosystem"))
	_button(actions, t("launch.design"), func() -> void: _switch("hardware"), true)
	for machine: Dictionary in model.state.models:
		if machine.status == "retired": continue
		var section := _card(body, str(machine.name))
		_label(section, t("launch.machine", [t("kind." + str(machine.kind)), t("state." + str(machine.status)), when(int(machine.ready)), int(machine.units)]))
		if machine.status == "prototype":
			_button(section, t("launch.manage"), func() -> void: _switch("hardware"))
		else:
			_button(section, t("life.manage"), func() -> void: _selected_machine = int(machine.id); _switch("lifecycle"))

func _hardware() -> void:
	if not _store_gate(): return
	for machine: Dictionary in model.state.models:
		if machine.status == "prototype":
			_slate(machine)
			return
	_design()

func _design() -> void:
	var card := _action_card(body, t("design.title"), t("design.help"))
	_guide_sections["design"] = card.get_parent()
	design_columns = BoxContainer.new()
	design_columns.add_theme_constant_override("separation", 12)
	card.add_child(design_columns)
	var form := VBoxContainer.new()
	form.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	form.add_theme_constant_override("separation", 8)
	design_columns.add_child(form)
	var fields := _flow(form)
	var name := LineEdit.new()
	name.max_length = 42
	name.placeholder_text = t("design.name")
	name.custom_minimum_size = Vector2(148, 34)
	_style_input(name)
	_field(fields, t("design.name")).add_child(name)
	var kinds := ["home", "handheld", "enthusiast"]
	var kind := _pick(fields, t("design.family"), kinds.map(func(key: String) -> String: return t("kind." + key)))
	var power := _number(fields, t("design.power"), 1, 5, 3)
	var cooling := _number(fields, t("design.cooling"), 1, 5, 3)
	var quality := _number(fields, t("design.quality"), 1, 5, 3)
	var price := _number(fields, t("design.price"), 199, 4999, 999)
	var predecessors := [t("design.no_parent")]
	var ancestor_ids := [0]
	for machine: Dictionary in model.state.models:
		if int(machine.since) < 0: continue
		predecessors.append(machine.name)
		ancestor_ids.append(int(machine.id))
	var parent := _pick(fields, t("design.parent"), predecessors)
	var backward := _check(form, t("design.backward"), false)
	var compat_hint := _label(form, "", 13, MUTED)
	var preview := _card(design_columns, t("design.preview"), WASH)
	design_summary = preview.get_parent() as Control
	design_summary.size_flags_horizontal = Control.SIZE_FILL
	var illustration := _image(preview, "home", 86)
	illustration.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	var type_note := _label(preview, "", 14, MUTED)
	var estimate := _label(preview, "", 15)
	var spec := func() -> Dictionary: return {"name": name.text, "kind": kinds[kind.selected], "power": int(power.value),
		"cooling": int(cooling.value), "quality": int(quality.value), "price": int(price.value)}
	var start := _button(form, "", func() -> void:
		_result(model.start(spec.call(), ancestor_ids[parent.selected], backward.button_pressed)), true)
	start.disabled = true
	name.text_changed.connect(func(value: String) -> void: start.disabled = value.strip_edges().is_empty())
	var update := func() -> void:
		var configuration: Dictionary = spec.call()
		backward.disabled = parent.selected <= 0
		if backward.disabled: backward.set_pressed_no_signal(false)
		compat_hint.text = t("design.compat_hint" if backward.disabled else "design.compat_cost")
		var quote := Balance.hardware_quote(configuration, backward.button_pressed)
		start.text = t("design.start", [cash(int(quote.research))])
		illustration.texture = _texture(str(configuration.kind))
		illustration.visible = illustration.texture != null
		type_note.text = t("family." + str(configuration.kind))
		estimate.text = t("design.quote", [cash(int(quote.research)), quote.months, cash(int(quote.bom)), cash(int(configuration.price) - int(quote.bom)), quote.watts, pct(float(quote.returns)), cash(int(quote.target))])
	kind.item_selected.connect(func(index: int) -> void:
		price.value = int(Balance.MODELS[kinds[index]].target)
		update.call())
	parent.item_selected.connect(func(_index: int) -> void: update.call())
	backward.toggled.connect(func(_toggle: bool) -> void: update.call())
	for spinner: SpinBox in [power, cooling, quality, price]:
		spinner.value_changed.connect(func(_value: float) -> void: update.call())
	update.call()

func _texture(asset: String) -> Texture2D:
	if _art.has(asset): return _art[asset]
	var file := folder.path_join("art/" + asset + ".png")
	if not FileAccess.file_exists(file): return null
	var image := Image.new()
	if image.load_png_from_buffer(FileAccess.get_file_as_bytes(file)) != OK: return null
	var texture := ImageTexture.create_from_image(image)
	_art[asset] = texture
	return texture

func _game_name(game: Dictionary) -> String:
	var from := str(game.source)
	if from.is_empty(): from = t("catalog.hq")
	return t("catalog.row", [str(game.title), from, t("state.released" if game.ready else "state.development")])

func _slate(machine: Dictionary) -> void:
	var card := _action_card(body, t("slate.title", [machine.name]), t("slate.help"))
	_guide_sections["lineup"] = card.get_parent()
	_image(card, str(machine.kind), 99).stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	_label(card, t("slate.status", [when(int(machine.ready)), cash(int(machine.bom)), pct(float(machine.returns))]))
	var games: Dictionary = model.catalog()
	var ids: Array = games.keys()
	ids.sort_custom(func(a: String, b: String) -> bool: return str(games[a].title).naturalnocasecmp_to(str(games[b].title)) < 0)
	var entries := [t("slate.empty")]
	for id in ids: entries.append(_game_name(games[id]))
	var picks: Array[OptionButton] = []
	var selectors := _flow(card)
	for index in 5:
		var pick := _pick(selectors, t("slate.slot", [index + 1]), entries)
		pick.custom_minimum_size.x = 232
		pick.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		pick.text_overrun_behavior = TextServer.OVERRUN_NO_TRIMMING
		var found: int = ids.find(machine.titles[index]) if index < machine.titles.size() else -1
		pick.select(found + 1)
		picks.append(pick)
	var exclusive := _check(card, t("slate.exclusive"), bool(machine.exclusive))
	var chosen_titles := func() -> Array:
		var chosen := []
		for pick in picks:
			if pick.selected > 0: chosen.append(ids[pick.selected - 1])
		return chosen
	_button(_flow(card), t("slate.save"), func() -> void:
		_result(model.slate(int(machine.id), chosen_titles.call(), exclusive.button_pressed)))
	var batch := _action_card(body, t("ship.title"), t("ship.help"))
	_guide_sections["batch"] = batch.get_parent()
	_factory_assignment(batch, machine)
	var units := _number(_flow(batch), t("ship.units"), 100, 4000, 600, 1)
	var ready_only := _check(batch, t("ship.wait"), true)
	var upfront := _label(batch, "")
	var estimate := func(_amount: float) -> void:
		var plant := _assigned_plant(machine)
		var quote := Supply.order_quote(machine, plant, false)
		var amount := mini(int(units.value), Supply.available(plant, model.current_month())) if not plant.is_empty() else int(units.value)
		upfront.text = t("ship.cost", [cash(amount * int(quote.cost) + 50000), amount, int(quote.lead)])
	units.value_changed.connect(estimate)
	estimate.call(units.value)
	var ship_tools := _flow(batch)
	_button(ship_tools, t("ship.go"), func() -> void:
		_result(model.launch(int(machine.id), int(units.value), ready_only.button_pressed, chosen_titles.call(), exclusive.button_pressed)), true)
	_button(ship_tools, t("ship.cancel"), func() -> void:
		_confirm(t("confirm.cancel"), func() -> void: _result(model.retire(int(machine.id)))))

func _ecosystem() -> void:
	if not _store_gate(): return
	var policy := _action_card(body, t("ecosystem.policy"), t("ecosystem.policy_help"))
	var fee := _number(_flow(policy), t("ecosystem.fee"), 10, 35, int(model.state.fee))
	_button(policy, t("ecosystem.set_fee"), func() -> void: _result(model.set_fee(int(fee.value))), true)
	_catalog()
	_partners()

func _catalog() -> void:
	var shop := _action_card(body, t("catalog.title"), t("catalog.help"))
	_guide_sections["catalog"] = shop.get_parent()
	var games: Dictionary = model.catalog()
	var all: Array = games.keys().filter(func(id: String) -> bool: return games[id].ready)
	all.sort_custom(func(a: String, b: String) -> bool: return str(games[a].title).naturalnocasecmp_to(str(games[b].title)) < 0)
	var listed: Array = model.state.catalog
	var ordered := listed.duplicate()
	for id in all:
		if id not in listed: ordered.append(id)
	var selection := _pager(shop, ordered.size(), _catalog_page, func(value: int) -> void: _catalog_page = value; _render())
	if ordered.is_empty(): _label(shop, t("catalog.none"), 14, MUTED)
	for id: String in ordered.slice(selection * 7, selection * 7 + 7):
		var name := _game_name(games[id]) if games.has(id) else t("catalog.unavailable")
		var line := _card(shop)
		_label(line, name, 14)
		var published := id in listed
		_button(line, t("catalog.remove" if published else "catalog.list"), func() -> void: _result(model.store_title(id, not published)))

func _pager(parent: Control, total: int, index: int, change: Callable) -> int:
	var pages := maxi(1, ceili(total / 7.0))
	var selected := clampi(index, 0, pages - 1)
	if pages > 1:
		var bar := _flow(parent)
		_button(bar, t("prev"), func() -> void: change.call(selected - 1)).disabled = selected <= 0
		_label(bar, t("pagination", [selected + 1, pages]), 13, MUTED)
		_button(bar, t("next"), func() -> void: change.call(selected + 1)).disabled = selected + 1 >= pages
	return selected

func _partners() -> void:
	var shelf := _action_card(body, t("partner.title"), t("partner.help"))
	_guide_sections["partners"] = shelf.get_parent()
	var signed: Array = model.state.partners
	var enrolled := []
	for partner: Dictionary in signed:
		enrolled.append(partner.id)
		_label(shelf, t("partner.signed", [partner.id, t("deal." + str(partner.deal)), int(partner.fee), when(int(partner.ready)), when(int(partner.end))]), 14, TEAL)
	var available: Array = model.studios().filter(func(studio: Dictionary) -> bool: return studio.id not in enrolled)
	var selection := _pager(shelf, available.size(), _partner_page, func(value: int) -> void: _partner_page = value; _render())
	if available.is_empty(): _label(shelf, t("partner.none"), 14, MUTED)
	for rival: Dictionary in available.slice(selection * 7, selection * 7 + 7):
		var row := _card(shelf, str(rival.id))
		var line := _flow(row)
		var deals := ["standard", "devkit", "exclusive"]
		var deal := _pick(line, t("partner.offer"), deals.map(func(key: String) -> String: return t("deal." + key)))
		var evaluation := _label(row, "", 14, MUTED)
		var update := func(index: int) -> void:
			var market: Dictionary = Balance.DEALS[deals[index]]
			evaluation.text = t("partner.quote", [model.partner_interest(rival, deals[index]), cash(int(market.cost)), market.months, market.exclusive, (52 if deals[index] == "exclusive" else 48)])
		deal.item_selected.connect(update)
		update.call(0)
		_button(line, t("partner.sign"), func() -> void: _result(model.sign(str(rival.id), deals[deal.selected])))

func _assigned_plant(machine: Dictionary) -> Dictionary:
	var supply: Dictionary = model.state.supply
	var line: Dictionary = supply.lines.get(str(int(machine.id)), {})
	return Supply.factory(supply, int(line.get("plant", 0)))

func _region_name(key: String) -> String:
	return t("region." + key)

func _factory_assignment(card: Control, machine: Dictionary) -> void:
	var supply: Dictionary = model.state.supply
	var assigned := _assigned_plant(machine)
	var options := [t("factory.oem")]
	for plant: Dictionary in supply.factories:
		options.append(t("factory.option", [plant.name, _region_name(plant.region)]))
	var fields := _flow(card)
	var pick := _pick(fields, t("factory.assignment"), options)
	pick.select(int(assigned.get("id", 0)))
	_button(fields, t("factory.assign"), func() -> void: _result(model.assign_factory(int(machine.id), pick.selected)))

func _update_production_queue() -> void:
	if not is_instance_valid(_production_rows): return
	for child in _production_rows.get_children():
		_production_rows.remove_child(child)
		child.queue_free()
	for machine: Dictionary in model.state.models:
		if machine.status != "live": continue
		var line: Dictionary = model.state.supply.lines.get(str(int(machine.id)), {})
		for job: Dictionary in line.get("jobs", []):
			if job.stage == "build":
				_label(_production_rows, t("guide.production_batch", [machine.name, int(job.units), when(int(job.arrive))]), 14, MUTED)
	var queue: Control = _guide_sections["queue"]
	queue.visible = _production_rows.get_child_count() > 0

func _factories() -> void:
	if not _store_gate(): return
	var queue := _card(body, t("guide.production_queue"))
	_guide_sections["queue"] = queue.get_parent()
	_production_rows = VBoxContainer.new()
	queue.add_child(_production_rows)
	_update_production_queue()
	var build := _action_card(body, t("factory.title"), t("factory.help"))
	var fields := _flow(build)
	var name := LineEdit.new()
	name.max_length = 36
	name.custom_minimum_size = Vector2(170, 34)
	name.add_theme_color_override("font_color", INK)
	name.add_theme_stylebox_override("normal", _style(Color("ffffff"), BORDER, 6))
	_field(fields, t("factory.name")).add_child(name)
	var regions := Supply.REGIONS.keys()
	var location := _pick(fields, t("factory.site"), regions.map(func(key: String) -> String: return _region_name(key)))
	var tiers := Supply.PLANTS.keys()
	var size := _pick(fields, t("factory.scale"), tiers.map(func(key: String) -> String: return t("factory." + key)))
	var quote := _label(build, "", 14, TEAL)
	var refresh := func(_index: int) -> void:
		var region: String = regions[location.selected]
		var tier: String = tiers[size.selected]
		var spec: Dictionary = Supply.PLANTS[tier]
		quote.text = t("factory.quote", [cash(Supply.plant_quote(region, tier)), int(spec.months), int(spec.cap), cash(int(spec.fixed))])
	location.item_selected.connect(refresh)
	size.item_selected.connect(refresh)
	refresh.call(0)
	_button(_flow(build), t("factory.build"), func() -> void:
		_result(model.build_factory(name.text, regions[location.selected], tiers[size.selected])), true)
	for plant: Dictionary in model.state.supply.factories:
		var headline := t("factory.option", [plant.name, _region_name(plant.region)])
		var standing := t("factory.building", [when(int(plant.ready))]) if model.current_month() < int(plant.ready) else t("factory.ready" if plant.active else "factory.idle")
		var card := _action_card(body, headline, t("factory.capacity", [standing, Supply.throughput(plant), Supply.available(plant, model.current_month())]))
		var controls := _flow(card)
		var shifts := _number(controls, t("factory.shifts"), 1, 3, int(plant.shifts))
		var quality := _pick(controls, t("factory.qa"), [t("tier.basic"), t("tier.standard"), t("tier.advanced")])
		quality.select(int(plant.quality))
		var active := _check(card, t("factory.active"), bool(plant.active))
		_button(_flow(card), t("factory.apply"), func() -> void:
			_result(model.configure_factory(int(plant.id), active.button_pressed, int(shifts.value), quality.selected)), true)

func _regions() -> void:
	if not _store_gate(): return
	var overview := _action_card(body, t("regions.title"), t("regions.help"))
	_guide_sections["markets"] = overview.get_parent()
	var keys := Supply.REGIONS.keys()
	var select := _pick(_flow(overview), t("factory.site"), keys.map(func(key: String) -> String: return _region_name(key)))
	select.select(keys.find(_region))
	select.item_selected.connect(func(index: int) -> void:
		_region = keys[index]
		call_deferred("_render"))
	var region := _region
	var data: Dictionary = model.state.supply
	var facts: Dictionary = Supply.REGIONS[region]
	var policy := Supply.market(data, region)
	var summary := _action_card(body, _region_name(region), t("region.detail." + region))
	_label(summary, t("regions.profile", [int(facts.weight), int(facts.price), int(facts.duty), int(facts.season)]), 14, MUTED)
	_label(summary, t("regions.fit", [pct(float(facts.portable)), pct(float(facts.premium)), "%.2f" % float(facts.elastic)]), 13, MUTED)
	var metrics: Dictionary = data.last.get(region, {})
	if not metrics.is_empty():
		_label(summary, t("regions.result", [int(metrics.demand), int(metrics.sold), int(metrics.returns), int(metrics.shipped), cash(int(metrics.revenue)), cash(int(metrics.warranty))]), 14, TEAL)
	var fields := _flow(summary)
	var channels := Supply.CHANNELS.keys()
	var routes := Supply.FREIGHT
	var channel := _pick(fields, t("regions.channel"), channels.map(func(key: String) -> String: return t("channel." + key)))
	channel.select(channels.find(policy.channel))
	var route := _pick(fields, t("regions.route"), routes.map(func(key: String) -> String: return t("route." + key)))
	route.select(routes.find(policy.route))
	var price := _number(fields, t("regions.price"), 65, 155, int(policy.price))
	var coverage := _number(fields, t("regions.coverage"), 50, 250, int(policy.coverage))
	var service := _pick(fields, t("regions.service"), [t("tier.basic"), t("tier.standard"), t("tier.advanced")])
	service.select(int(policy.service))
	var promo := _pick(fields, t("regions.promo"), [t("tier.none"), t("tier.standard"), t("tier.advanced")])
	promo.select(int(policy.promo))
	var enabled := _check(summary, t("regions.active"), bool(policy.enabled))
	var estimate := _label(summary, "", 14, MUTED)
	var show_cost := func(_index: int) -> void:
		var contract: Dictionary = Supply.CHANNELS[channels[channel.selected]]
		var fixed: int = int(contract.fixed) + Supply.PROMO_FEES[promo.selected] + Supply.SERVICE_FEES[service.selected]
		var setup := 0 if data.markets.has(region) else roundi(25000 * int(facts.cost) / 100.0)
		estimate.text = t("regions.cost", [cash(setup), cash(fixed), pct(float(contract.margin))])
	for pick: OptionButton in [channel, service, promo]: pick.item_selected.connect(show_cost)
	show_cost.call(0)
	var actions := _flow(summary)
	_button(actions, t("regions.apply"), func() -> void:
		_result(model.set_market(region, {"enabled": enabled.button_pressed, "channel": channels[channel.selected],
			"price": int(price.value), "promo": promo.selected, "service": service.selected, "route": routes[route.selected], "coverage": int(coverage.value)})), true)
	_button(actions, t("regions.clear"), func() -> void:
		_confirm(t("regions.clear_confirm"), func() -> void: _result(model.liquidate_market(region))))
	_button(actions, t("regions.refresh"), func() -> void: call_deferred("_render"))
	for machine: Dictionary in model.state.models:
		if machine.status != "live": continue
		var book: Dictionary = data.lines.get(str(int(machine.id)), {"warehouse": {}, "retail": {}, "jobs": []})
		var pending := 0
		for job: Dictionary in book.jobs:
			if job.stage == "build": pending += int(job.units)
		var shelf := int(book.retail.get(region, 0))
		var inbound := Supply.market_placement(book, region) - shelf
		var sku := _action_card(body, str(machine.name), t("regions.units", [pending, Supply.warehouse_total(book), inbound, shelf, cash(Supply.price(machine, facts, policy))]))
		for job: Dictionary in book.jobs:
			if job.stage != "ship" or job.to != region: continue
			var origin: String = job.get("origin", "")
			var message := t("regions.eta", [int(job.units), when(int(job.arrive))]) if origin.is_empty() else t("regions.route_eta", [_region_name(origin), int(job.units), when(int(job.arrive))])
			_label(sku, message, 13, MUTED)
		if policy.enabled and not book.warehouse.is_empty():
			_manual_shipment(sku, int(machine.id), region, book.warehouse)

func _manual_shipment(card: Control, id: int, region: String, warehouse: Dictionary) -> void:
	var origins := warehouse.keys()
	origins.sort()
	var fields := _flow(card)
	var source := _pick(fields, t("shipment.origin"), origins.map(func(key: String) -> String:
		return t("shipment.stock", [_region_name(key), int(warehouse[key])])))
	var units := _number(fields, t("shipment.amount"), 1, int(warehouse[origins[0]]), 1)
	var price := _label(card, "", 13, MUTED)
	var update_quote := func(_value: float) -> void:
		var quote: Dictionary = model.quote_shipment(id, origins[source.selected], region, int(units.value))
		price.text = t("shipment.quote", [cash(int(quote.cost)), when(int(quote.arrive))]) if not quote.is_empty() else ""
	source.item_selected.connect(func(index: int) -> void:
		units.max_value = int(warehouse[origins[index]])
		update_quote.call(units.value))
	units.value_changed.connect(update_quote)
	update_quote.call(units.value)
	_button(card, t("shipment.send"), func() -> void:
		_result(model.ship_to_market(id, origins[source.selected], region, int(units.value))))

func _lifecycle() -> void:
	if not _store_gate(): return
	_event()
	var competition := _action_card(body, t("market.title"), t("market.help"))
	var quotes := Balance.market(model.current_month())
	for kind: String in Balance.MODELS:
		var rival: Dictionary = quotes[kind]
		_label(competition, t("market.row", [t("rival." + kind), t("kind." + kind), cash(int(rival.price)), t("market." + str(rival.stage))]), 14, MUTED)
	var active: Array = model.state.models.filter(func(machine: Dictionary) -> bool: return machine.status == "live")
	if active.is_empty():
		_label(_card(body), t("life.no_live"), 14, MUTED)
	else:
		var selection := 0
		for index in active.size():
			if int(active[index].id) == _selected_machine: selection = index
		var menu := _pick(_flow(body), t("life.select"), active.map(func(machine: Dictionary) -> String: return str(machine.name)))
		menu.select(selection)
		menu.item_selected.connect(func(index: int) -> void: _selected_machine = int(active[index].id); _render())
		_machine(active[selection])
	for retired: Dictionary in model.state.models:
		if retired.status == "retired" and int(retired.since) >= 0:
			_label(_card(body), t("life.archive", [retired.name, t("kind." + str(retired.kind)), int(retired.units)]), 14, MUTED)

func _event() -> void:
	var incident: Dictionary = model.state.incident
	if incident.is_empty(): return
	var kind: String = incident.kind
	var machine: Dictionary = model.model_by_id(model.state.models, int(incident.model))
	var card := _action_card(body, t("incident." + kind), t("incident." + kind + ".text", [machine.get("name", ""), when(int(incident.month) + 2)]))
	_image(card, "incident_" + kind, 100, 172)
	var controls := _flow(card)
	var cost := int(Balance.INCIDENTS[kind].cost)
	_button(controls, t("incident." + kind + ".action", [cash(cost)]), func() -> void: _result(model.resolve_incident(true)), true)
	if cost > 0: _button(controls, t("incident.defer"), func() -> void: _result(model.resolve_incident(false)))

func _machine(machine: Dictionary) -> void:
	var card := _action_card(body, str(machine.name), t("life.numbers", [int(machine.units), int(machine.stock), cash(int(machine.inventory_cost)), when(int(machine.since)), pct(float(machine.returns))]))
	_image(card, str(machine.kind), 106).stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	var old: Dictionary = model.model_by_id(model.state.models, int(machine.parent))
	if int(machine.compatibility) > 0 and not old.is_empty(): _label(card, t("life.backward", [old.name]), 14, TEAL)
	var ops := _flow(card)
	var price := _number(ops, t("design.price"), 199, 4999, int(machine.price))
	var production := _number(ops, t("life.production"), 0, 4000, int(machine.production))
	_label(card, t("life.policy_help", [cash(int(machine.bom))]), 14, MUTED)
	_button(card, t("life.set"), func() -> void: _result(model.operations(int(machine.id), int(price.value), int(production.value))), true)
	_factory_assignment(card, machine)
	var reorder := _number(_flow(card), t("life.order"), 100, 4000, 300)
	var options := _flow(card)
	_button(options, t("life.buy"), func() -> void: _result(model.stock_units(int(machine.id), int(reorder.value))))
	_button(options, t("life.retire"), func() -> void:
		_confirm(t("confirm.retire"), func() -> void: _result(model.retire(int(machine.id)))))

func _confirm(text: String, callback: Callable) -> void:
	var dialog := ConfirmationDialog.new()
	dialog.dialog_text = text
	dialog.ok_button_text = t("confirm.ok")
	dialog.cancel_button_text = t("confirm.back")
	root.add_child(dialog)
	dialog.confirmed.connect(func() -> void: callback.call(); dialog.queue_free())
	dialog.canceled.connect(dialog.queue_free)
	dialog.popup_centered(Vector2i(350, 155))

func _ledger() -> void:
	if not _store_gate(): return
	var state: Dictionary = model.state
	var totals := _action_card(body, t("ledger.title"), t("ledger.totals", [cash(int(state.totals.income)), cash(int(state.totals.expense)), int(state.totals.sales)]))
	_guide_sections["reports"] = totals.get_parent()
	if state.reports.is_empty():
		_label(_card(body), t("ledger.none"), 14, MUTED)
		return
	for report: Dictionary in state.reports:
		var card := _card(body, t("ledger.month", [when(int(report.month)), cash(int(report.profit))]))
		_label(card, t("ledger.demand", [int(report.demand), int(report.units), int(report.stock)]), 14, MUTED)
		if report.has("rival_units"):
			var share := int(report.units) / float(maxi(1, int(report.units) + int(report.rival_units)))
			_label(card, t("ledger.share", [pct(share), int(report.rival_units)]), 14, MUTED)
		_label(card, t("ledger.income", [cash(int(report.hardware)), cash(int(report.software)), cash(int(report.commissions))]), 14, TEAL)
		_label(card, t("ledger.operating", [cash(int(report.cost_of_goods)), cash(int(report.warranty)), cash(int(report.operations))]), 14, AMBER)
		if report.has("freight"):
			_label(card, t("ledger.supply", [cash(int(report.freight)), cash(int(report.channel_fees)), cash(int(report.network_cost))]), 14, MUTED)
		_label(card, t("ledger.cashflow", [cash(int(report.production)), cash(int(report.paid)), cash(int(report.arrears)), cash(int(report.income) - int(report.paid))]), 14, MUTED)

func _make_guide_card() -> void:
	var card := _card(body, "", WASH)
	_guide_card = card.get_parent() as Control
	_guide_title = _label(card, "", 18)
	_guide_progress = ProgressBar.new()
	_guide_progress.max_value = FieldGuide.STEP_COUNT
	_guide_progress.show_percentage = false
	_guide_progress.custom_minimum_size.y = 5
	_guide_progress.add_theme_stylebox_override("background", _style(BORDER, BORDER))
	_guide_progress.add_theme_stylebox_override("fill", _style(TEAL, TEAL))
	card.add_child(_guide_progress)
	_guide_summary = _label(card, "", 14, MUTED)
	var actions := _flow(card)
	_guide_action = _button(actions, "", _follow_guide, true)
	if page == "launch":
		_button(actions, t("guide.settings"), func() -> void: _switch("guide"))

func _refresh_guide() -> void:
	if not is_instance_valid(_guide_card): return
	_guide_next = FieldGuide.next_step(model.state, model.current_month())
	var complete: bool = _guide_next.key == "complete"
	var is_dashboard := page == "launch" or page == "guide"
	var is_target: bool = page == _guide_next.page
	_guide_card.visible = is_dashboard or (is_target and not complete)
	if not _guide_card.visible: return
	var phase: String = t("guide.phase." + str(_guide_next.index))
	_guide_title.text = t("guide.progress", [_guide_next.index, FieldGuide.STEP_COUNT, phase]) if not complete else t("guide.finished")
	_guide_progress.visible = is_dashboard
	_guide_progress.value = FieldGuide.STEP_COUNT if complete else int(_guide_next.index) - 1
	if _guide_next.key == "store":
		var shortage := maxi(0, Balance.STORE_COST - int(bridge.foundry_cash()))
		_guide_summary.text = t("guide.step.save_up", [cash(shortage)]) if shortage > 0 else t("guide.step.store", [cash(Balance.STORE_COST)])
	else:
		_guide_summary.text = t("guide.step." + str(_guide_next.key), _guide_next.values)
	var section := str(_guide_next.section)
	_guide_action.visible = not is_target or _guide_sections.has(section)
	if _guide_action.visible:
		_guide_action.text = t("guide.section." + section) if is_target else t("guide.go", [t("page." + str(_guide_next.page))])

func _follow_guide() -> void:
	if not _guide_next.is_empty(): _jump_to(str(_guide_next.page), str(_guide_next.section))

func _jump_to(target_page: String, section: String) -> void:
	_switch(target_page)
	var target: Control = _guide_sections.get(section)
	if is_instance_valid(target): _reveal_section.call_deferred(target)

func _reveal_section(target: Control) -> void:
	if not is_instance_valid(target) or not target.is_inside_tree(): return
	await target.get_tree().process_frame
	if is_instance_valid(target) and target.is_inside_tree() and is_instance_valid(scroll):
		scroll.scroll_vertical = maxi(0, roundi(target.global_position.y - scroll.global_position.y + scroll.scroll_vertical))

func _set_guide_enabled(enabled: bool) -> void:
	var preferences := ConfigFile.new()
	preferences.set_value("guide", "show_hints", enabled)
	if preferences.save(GUIDE_SETTINGS) != OK: push_warning("Console Foundry could not save the guide preference.")
	_guide_enabled = enabled

func _guide() -> void:
	var settings := _action_card(body, t("guide.settings"), t("guide.settings_help"))
	var hints := _check(settings, t("guide.show_hints"), _guide_enabled)
	hints.toggled.connect(_set_guide_enabled)
	var reference := _card(body, t("guide.reference"))
	var topics: Array[String] = []
	for index in TOPICS.size(): topics.append(t("guide." + str(index + 1)))
	var picker := _pick(reference, t("guide.topic"), topics)
	picker.select(_guide_topic)
	var detail := _label(reference, "", 14, MUTED)
	var open_page := _button(reference, "", func() -> void: _jump_to(TOPICS[_guide_topic][0], TOPICS[_guide_topic][1]))
	var show_topic := func(index: int) -> void:
		_guide_topic = index
		detail.text = t("guide." + str(index + 1) + ".text")
		open_page.text = t("guide.go", [t("page." + str(TOPICS[index][0]))])
	picker.item_selected.connect(show_topic)
	show_topic.call(_guide_topic)
