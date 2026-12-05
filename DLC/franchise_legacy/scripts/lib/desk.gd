extends RefCounted

const B = preload("balance.gd")
const PAGES := ["wall", "plan", "rights", "production", "calendar", "ledger", "guide"]
const INK := Color("243247")
const MUTED := Color("4c6173")
const PAPER := Color("faf6ee")
const WHITE := Color("fffdf6")
const LINE := Color("ccd5ce")
const WASH := Color("e4efea")
const TEAL := Color("226e61")
const AMBER := Color("93502b")
const RED := Color("a63d43")
const SETTINGS := "user://franchise_legacy_ui.cfg"

var bridge: Object
var model: RefCounted
var _catalog_rows: Dictionary = {}
var folder: String
var text := {}
var lang := ""
var _argument_slots := RegEx.create_from_string(r"\{([0-9]+)\}")
var art := {}
var root: VBoxContainer
var body: VBoxContainer
var scroll: ScrollContainer
var switcher: OptionButton
var nav: HFlowContainer
var compact_nav: OptionButton
var hint: Label
var prompt: Button
var notice: Button
var summary: Label
var display: Label
var selected := ""
var page := "wall"
var guide := true
var _prompt_action: Callable
var _preview: Callable

func _init(host: Object, state_model: RefCounted, path: String) -> void:
	bridge = host
	model = state_model
	folder = path

func open() -> void:
	if is_instance_valid(root) and root.is_inside_tree() and root.is_visible_in_tree(): return
	var preferences := ConfigFile.new()
	if preferences.load(SETTINGS) == OK: guide = bool(preferences.get_value("guide", "steps", true))
	var target: VBoxContainer = bridge.franchise_open()
	if not is_instance_valid(target) or target == root: return
	root = target
	root.size_flags_vertical = Control.SIZE_EXPAND_FILL
	root.add_theme_constant_override("separation", 8)
	var top := HBoxContainer.new()
	root.add_child(top)
	switcher = picker(top, [], [])
	switcher.item_selected.connect(_select_series)
	notice = button(top, t("review.queue", [0]), func() -> void: change_page("production"), true)
	notice.hide()
	summary = label(root, "", 15, MUTED)
	nav = HFlowContainer.new()
	nav.add_theme_constant_override("h_separation", 4)
	root.add_child(nav)
	var group := ButtonGroup.new()
	for id: String in PAGES:
		var tab := button(nav, t("page." + id), func() -> void: change_page(id))
		tab.text_overrun_behavior = TextServer.OVERRUN_NO_TRIMMING
		tab.name = id
		tab.toggle_mode = true
		tab.button_group = group
	compact_nav = picker(root, PAGES, PAGES.map(func(id: String) -> String: return t("page." + id)))
	compact_nav.item_selected.connect(func(index: int) -> void: change_page(PAGES[index]))
	hint = label(root, "", 14, TEAL)
	hint.hide()
	prompt = button(root, "", _confirm, true)
	prompt.hide()
	display = label(root, "", 14, TEAL)
	display.hide()
	scroll = ScrollContainer.new()
	scroll.follow_focus = true
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	root.add_child(scroll)
	body = VBoxContainer.new()
	body.add_theme_constant_override("separation", 10)
	body.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.add_child(body)
	root.resized.connect(_layout)
	_render()

func _layout() -> void:
	if not is_instance_valid(root): return
	var tabs_width := nav.get_theme_constant("h_separation") * (nav.get_child_count() - 1)
	for tab: Button in nav.get_children():
		tabs_width += ceili(tab.get_combined_minimum_size().x)
	var compact := root.size.x < maxi(700, tabs_width)
	var focus := root.get_viewport().gui_get_focus_owner()
	var move_focus := focus == compact_nav or (focus != null and nav.is_ancestor_of(focus))
	nav.visible = not compact
	compact_nav.visible = compact
	if move_focus and not focus.is_visible_in_tree():
		var target: Control = compact_nav if compact else nav.get_node(NodePath(page))
		target.grab_focus()

func _load_text(language: String) -> void:
	lang = language
	text.clear()
	var priority := ["zh", "en"] if language not in ["zh", "zh_TW", "lzh"] else ["en", "zh"]
	if language not in priority: priority.append(language)
	for code: String in priority:
		var file := folder.path_join("locales/%s.json" % code)
		if not FileAccess.file_exists(file): continue
		var entries: Variant = JSON.parse_string(FileAccess.get_file_as_string(file))
		if not entries is Dictionary: continue
		for key in entries:
			if entries[key] is String and not entries[key].strip_edges().is_empty():
				text[key] = entries[key]

func t(key: String, values: Array = []) -> String:
	var language := str(bridge.get_lang())
	if lang != language: _load_text(language)
	var template: String = text.get(key, key)
	if values.is_empty(): return template
	# Match the template once so braces inside a player's name remain literal.
	var matches := _argument_slots.search_all(template)
	matches.reverse()
	for slot in matches:
		var index := slot.get_string(1).to_int()
		if index < values.size():
			template = template.left(slot.get_start()) + str(values[index]) + template.substr(slot.get_end())
	return template

func money(value: int) -> String:
	var digits := str(absi(value))
	var result := ""
	for index in digits.length():
		if index > 0 and (digits.length() - index) % 3 == 0: result += ","
		result += digits[index]
	return ("−¥" if value < 0 else "¥") + result

func date(value: int) -> String:
	return t("date", [value / 12 + 1, value % 12 + 1]) if value >= 0 else t("unknown_date")

func style(fill: Color, border: Color, margin: int = 7) -> StyleBoxFlat:
	var result := StyleBoxFlat.new()
	result.bg_color = fill
	result.border_color = border
	result.set_border_width_all(1)
	result.set_corner_radius_all(7)
	for side: int in [SIDE_TOP, SIDE_BOTTOM, SIDE_LEFT, SIDE_RIGHT]: result.set_content_margin(side, margin)
	return result

func label(parent: Control, caption: String, size: int = 15, color: Color = INK) -> Label:
	var result := Label.new()
	result.text = caption
	result.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	result.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	result.add_theme_color_override("font_color", color)
	result.add_theme_font_size_override("font_size", size)
	parent.add_child(result)
	return result

func button(parent: Control, caption: String, action: Callable, primary: bool = false) -> Button:
	var result := Button.new()
	result.text = caption
	result.tooltip_text = caption
	result.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	result.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	result.custom_minimum_size.y = 34
	result.add_theme_font_size_override("font_size", 14)
	result.add_theme_stylebox_override("normal", style(TEAL if primary else PAPER, TEAL if primary else LINE))
	result.add_theme_stylebox_override("hover", style(Color("19584e") if primary else WASH, TEAL))
	result.add_theme_stylebox_override("pressed", style(TEAL, TEAL))
	result.add_theme_stylebox_override("hover_pressed", style(Color("19584e"), TEAL))
	result.add_theme_stylebox_override("disabled", style(PAPER, LINE))
	result.add_theme_stylebox_override("focus", style(Color(0, 0, 0, 0), Color("b97e3f"), 3))
	result.add_theme_color_override("font_color", WHITE if primary else INK)
	result.add_theme_color_override("font_hover_color", WHITE if primary else INK)
	result.add_theme_color_override("font_focus_color", WHITE if primary else INK)
	result.add_theme_color_override("font_pressed_color", WHITE)
	result.add_theme_color_override("font_hover_pressed_color", WHITE)
	result.add_theme_color_override("font_disabled_color", MUTED)
	parent.add_child(result)
	result.pressed.connect(action)
	return result

func picker(parent: Control, keys: Array, raw: Array = []) -> OptionButton:
	var result := OptionButton.new()
	result.fit_to_longest_item = false
	result.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	result.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	result.custom_minimum_size.y = 34
	for index: int in keys.size():
		result.add_item(str(raw[index]) if index < raw.size() else t(str(keys[index])))
		result.set_item_metadata(index, keys[index])
	for key: String in ["normal", "hover", "pressed", "hover_pressed", "disabled"]:
		result.add_theme_stylebox_override(key, style(WASH if key in ["hover", "pressed", "hover_pressed"] else PAPER, LINE))
	for key: String in ["font_color", "font_hover_color", "font_hover_pressed_color", "font_pressed_color", "font_focus_color", "font_disabled_color"]:
		result.add_theme_color_override(key, INK)
	var popup := result.get_popup()
	popup.add_theme_stylebox_override("panel", style(WHITE, LINE))
	popup.add_theme_stylebox_override("hover", style(WASH, LINE))
	popup.add_theme_color_override("font_color", INK)
	popup.add_theme_color_override("font_hover_color", INK)
	parent.add_child(result)
	return result

func picked(choice: OptionButton) -> String:
	return str(choice.get_selected_metadata()) if choice.selected >= 0 else ""

func options(parent: Control, caption: String, choices: Array) -> OptionButton:
	label(parent, t(caption), 13, MUTED)
	return picker(parent, choices)

func number(parent: Control, caption: String, value: int, lo: int, hi: int, step: int = 1) -> SpinBox:
	label(parent, t(caption), 13, MUTED)
	var field := SpinBox.new()
	field.min_value = lo
	field.max_value = hi
	field.step = step
	field.value = value
	field.custom_minimum_size.y = 31
	field.get_line_edit().add_theme_stylebox_override("normal", style(WHITE, LINE))
	field.get_line_edit().add_theme_color_override("font_color", INK)
	parent.add_child(field)
	return field

func card(parent: Control, title: String = "", banner: String = "") -> VBoxContainer:
	var surface := PanelContainer.new()
	surface.add_theme_stylebox_override("panel", style(PAPER, LINE, 12))
	parent.add_child(surface)
	var column := VBoxContainer.new()
	column.add_theme_constant_override("separation", 7)
	surface.add_child(column)
	if not banner.is_empty(): image(column, banner)
	if not title.is_empty(): label(column, title, 20)
	return column

func image(parent: Control, id: String, height: int = 100) -> void:
	if not art.has(id):
		var source := Image.load_from_file(folder.path_join("art/" + id + ".png"))
		if source == null or source.is_empty(): return
		art[id] = ImageTexture.create_from_image(source)
	var picture := TextureRect.new()
	picture.texture = art[id]
	picture.texture_filter = CanvasItem.TEXTURE_FILTER_NEAREST
	picture.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	picture.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_COVERED
	picture.custom_minimum_size.y = height
	picture.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(picture)
	picture.resized.connect(func() -> void:
			var minimum := clampf(picture.size.x / 5.2, height, 190.0)
			if absf(picture.custom_minimum_size.y - minimum) > 1.0:
				picture.custom_minimum_size.y = minimum)

func _series() -> Dictionary:
	return model.find(model.state.series, selected)

func _select_series(index: int) -> void:
	selected = str(switcher.get_item_metadata(index))
	_render()

func change_page(id: String) -> void:
	page = id
	_render()
	scroll.scroll_vertical = 0

func month_changed() -> void:
	if not is_instance_valid(root) or not root.is_inside_tree(): return
	_update_top()
	if page in ["wall", "calendar", "ledger", "production"] and not prompt.visible:
		var offset := scroll.scroll_vertical
		_render()
		scroll.set_deferred("scroll_vertical", offset)
	elif _preview.is_valid(): _preview.call()

func _update_top() -> void:
	model.sync()
	var s := _series()
	var cash := money(int(bridge.franchise_cash()))
	summary.text = t("summary.empty", [cash, date(model.month())]) if s.is_empty() else t("summary", [cash, s.fans, s.trust, s.buzz, s.fatigue])
	var reviews := 0
	for item: Dictionary in model.state.series:
		for deal: Dictionary in item.deals:
			if deal.phase == "review" or deal.recall: reviews += 1
	notice.visible = reviews > 0
	notice.text = t("review.queue", [reviews])
	if guide:
		var next := "start"
		if not s.is_empty():
			if s.works.size() < 2: next = "plan"
			elif s.deals.is_empty(): next = "contract"
			else: next = "ledger"
		hint.text = t("step." + next)
	hint.visible = guide

func _render() -> void:
	if not is_instance_valid(root): return
	model.sync()
	_catalog_rows = model.catalog_lookup()
	_prompt_action = Callable()
	_preview = Callable()
	prompt.hide()
	for old: Node in body.get_children():
		body.remove_child(old)
		old.queue_free()
	switcher.clear()
	for s: Dictionary in model.state.series:
		switcher.add_item(s.name)
		switcher.set_item_metadata(switcher.item_count - 1, s.id)
		if selected == s.id: switcher.select(switcher.item_count - 1)
	switcher.add_item(t("new_series"))
	switcher.set_item_metadata(switcher.item_count - 1, "")
	if _series().is_empty(): switcher.select(switcher.item_count - 1)
	for child: Button in nav.get_children(): child.set_pressed_no_signal(child.name == page)
	compact_nav.select(PAGES.find(page))
	_update_top()
	_layout()
	if bridge.has_method("studio_page_tutorial"):
		var lesson: String = {"wall": "1", "plan": "2", "rights": "3", "production": "4", "calendar": "5", "ledger": "6", "guide": "7"}[page]
		bridge.studio_page_tutorial(body, "franchise_legacy/" + page, t("page." + page), t("guide.text" + lesson))
	if not str(model.error).is_empty():
		label(card(body, t("error.bad_save")), t("bad_save_help"), 15, RED)
		return
	if page == "guide":
		_render_guide()
		return
	var s := _series()
	if s.is_empty():
		_render_start()
		return
	match page:
		"wall": _render_wall(s)
		"plan": _render_plan(s)
		"rights": _render_rights(s)
		"production": _render_production(s)
		"calendar": _render_calendar(s)
		"ledger": _render_ledger(s)

func outcome(result: String) -> void:
	var offset := scroll.scroll_vertical
	if result.is_empty(): _render()
	scroll.set_deferred("scroll_vertical", offset)
	display.text = t("saved" if result.is_empty() else "error." + result)
	display.add_theme_color_override("font_color", TEAL if result.is_empty() else RED)
	display.show()

func ask(caption: String, action: Callable) -> void:
	_prompt_action = action
	prompt.text = t("confirm", [caption])
	prompt.tooltip_text = prompt.text
	prompt.show()

func _confirm() -> void:
	if _prompt_action.is_valid():
		var action := _prompt_action
		_prompt_action = Callable()
		prompt.hide()
		action.call()

func _work_title(work: Dictionary) -> String:
	return str(_catalog_rows.get(work.id, {}).get("title", work.title))

func _catalog_options(parent: Control, released: bool) -> OptionButton:
	var ids := []
	var names := []
	var used := {}
	for s: Dictionary in model.state.series:
		for work: Dictionary in s.works: used[work.id] = true
	for work: Dictionary in _catalog_rows.values():
		if work.ready != released or used.has(work.id): continue
		ids.append(work.id)
		names.append(str(work.title) + (" · " + str(work.source) if not str(work.source).is_empty() else ""))
	return picker(parent, ids, names)

func _render_start() -> void:
	var panel := card(body, t("start.title"), "studio")
	label(panel, t("start.text"), 15, MUTED)
	var choices := _catalog_options(panel, true)
	if choices.item_count == 0:
		choices.hide()
		label(panel, t("start.no_release"), 15, AMBER)
		return
	var name := LineEdit.new()
	name.max_length = 32
	name.placeholder_text = t("start.name")
	name.add_theme_stylebox_override("normal", style(WHITE, LINE))
	name.add_theme_color_override("font_color", INK)
	name.add_theme_color_override("font_placeholder_color", MUTED)
	panel.add_child(name)
	button(panel, t("start.create"), func() -> void:
			var id := picked(choices)
			var result: String = model.create(name.text if not name.text.strip_edges().is_empty() else str(_catalog_rows[id].title).left(32), id)
			if result.is_empty():
				selected = str(model.state.series.back().id)
				page = "wall"
			outcome(result), true)

func _render_wall(s: Dictionary) -> void:
	var head := card(body, s.name, "studio")
	label(head, t("wall.state", [date(s.born), t("resting" if s.resting else "active")]), 14, MUTED)
	var badges := GridContainer.new()
	badges.columns = 2
	badges.add_theme_constant_override("h_separation", 8)
	head.add_child(badges)
	for focus: String in B.AUDIENCE: label(badges, t("wall.audience", [t(focus), s.audience[focus]]), 13, TEAL)
	var audience: Array = B.AUDIENCE.duplicate()
	audience.sort_custom(func(a: String, b: String) -> bool: return int(s.audience[a]) > int(s.audience[b]))
	label(head, t("wall.feedback", [t("feedback." + audience[0]), t("feedback." + audience[1])]), 14)
	button(head, t("resume" if s.resting else "rest"), func() -> void: outcome(model.rest(s.id)))
	for work: Dictionary in s.works:
		var visual := "cover_" + str(B.seeded(work.id, 6))
		var row := card(body, _work_title(work), visual)
		label(row, t("wall.work", [t(work.kind), date(work.month), work.units, t(work.focus)]), 14, MUTED)
		if not str(work.source).is_empty(): label(row, work.source, 13, MUTED)
		if int(work.month) < 0: label(row, t("wall.work_plan", [date(work.target), work.fit]), 14, TEAL)
		else: label(row, t("wall.work_score", [work.score, money(work.seen_net)]), 14, TEAL)

func _render_plan(s: Dictionary) -> void:
	var panel := card(body, t("plan.title"), "storyboard")
	label(panel, t("plan.text"), 15, MUTED)
	if not model.right_open(s, "games", "worldwide", model.month(), true):
		label(panel, t("error.rights"), 15, RED)
		return
	var choices := _catalog_options(panel, false)
	if choices.item_count <= 0:
		choices.hide()
		label(panel, t("plan.no_project"), 15, AMBER)
	else:
		var kind := options(panel, "plan.kind", B.KIND)
		var focus := options(panel, "plan.focus", B.AUDIENCE)
		var offset := number(panel, "plan.months", 4, 0, 36)
		var test := options(panel, "plan.test", ["plan.no_test", "plan.do_test"])
		var projection := label(panel, "", 15, TEAL)
		var refresh := func() -> void:
				var checked := test.selected == 1
				var fit: int = model.fit(_series(), picked(kind), picked(focus), model.month() + int(offset.value), checked)
				projection.text = t("plan.preview", [fit, date(model.month() + int(offset.value)), money(B.TEST_COST if checked else 0)])
		_refresh_fields([kind, focus, offset, test], refresh)
		button(panel, t("plan.link"), func() -> void:
				outcome(model.link(s.id, picked(choices), picked(kind), picked(focus), model.month() + int(offset.value), test.selected == 1)), true)
	for work: Dictionary in s.works:
		if int(work.month) >= 0: continue
		var row := card(body, _work_title(work))
		label(row, t("wall.work_plan", [date(work.target), work.fit]), 14, MUTED)
		button(row, t("plan.detach"), func() -> void: outcome(model.remove_plan(s.id, work.id)))

func _refresh_fields(fields: Array, action: Callable) -> void:
	_preview = action
	for field: Control in fields:
		if field is OptionButton: field.item_selected.connect(func(_index: int) -> void: action.call())
		if field is SpinBox: field.value_changed.connect(func(_value: float) -> void: action.call())
	action.call()

func _render_rights(s: Dictionary) -> void:
	var panel := card(body, t("rights.title"), "rights")
	label(panel, t("rights.text"), 15, MUTED)
	var kind := options(panel, "rights.kind", B.RIGHTS)
	var mode := options(panel, "rights.mode", ["license", "joint", "sale"])
	var region := options(panel, "rights.region", B.REGION)
	region.select(2)
	var partner := options(panel, "rights.partner", B.PARTNER)
	var focus := options(panel, "rights.focus", B.AUDIENCE)
	var duration := number(panel, "rights.term", 36, 18, 96, 6)
	var share := number(panel, "rights.rate", 12, 5, 24)
	var control := options(panel, "rights.control", ["no_review", "review"])
	control.select(1)
	var exclusive := options(panel, "rights.exclusive", ["nonexclusive", "exclusive"])
	exclusive.select(1)
	var result := label(panel, "", 15, TEAL)
	var signature := button(panel, t("rights.sign"), func() -> void:
			var terms := [s.id, picked(kind), picked(mode), picked(region), picked(partner), picked(focus), int(duration.value), int(share.value), control.selected == 1, exclusive.selected == 1]
			var offer: Dictionary = model.quote(_series(), terms[1], terms[2], terms[3], terms[4], terms[5], terms[6], terms[7], terms[8], terms[9])
			if offer.error != "":
				outcome(offer.error)
				return
			var committed := [int(offer.advance), int(offer.cost), int(offer.buyback)]
			ask(t("rights.confirm", [money(committed[0]), money(committed[1])]), func() -> void:
					var live: Dictionary = model.quote(_series(), terms[1], terms[2], terms[3], terms[4], terms[5], terms[6], terms[7], terms[8], terms[9])
					if live.error != "" or [int(live.advance), int(live.cost), int(live.buyback)] != committed:
						outcome("changed")
					else:
						outcome(model.callv("sign", terms))), true)
	var refresh := func() -> void:
			var offer: Dictionary = model.quote(_series(), picked(kind), picked(mode), picked(region), picked(partner), picked(focus),
					int(duration.value), int(share.value), control.selected == 1, exclusive.selected == 1)
			signature.disabled = offer.error != "" or int(offer.get("cost", 0)) > int(bridge.franchise_cash())
			if offer.error != "":
				result.text = t("rights.threshold", [offer.threshold]) if offer.has("threshold") else t("error." + str(offer.error))
			elif picked(mode) == "sale":
				result.text = t("rights.sale_quote", [money(offer.advance), money(offer.buyback), 12 if control.selected == 1 else 24])
			else:
				result.text = t("rights.quote", [money(offer.advance), money(offer.cost), offer.rate, date(offer.due), date(offer.expiry)])
	_refresh_fields([kind, mode, region, partner, focus, duration, share, control, exclusive], refresh)
	var archive := card(body, t("rights.register"))
	var shown := 0
	for deal: Dictionary in s.deals:
		if not deal.mode in ["license", "sale", "joint"]: continue
		shown += 1
		var row := card(archive, t(deal.kind) + " · " + t(deal.region))
		var right_state := t("rights.expired") if int(deal.expiry) >= 0 and int(deal.expiry) <= model.month() else phase_text(deal.phase)
		label(row, t("rights.entry", [t(deal.partner), t(deal.mode), t("exclusive" if deal.exclusive else "nonexclusive"),
				right_state, date(deal.expiry) if int(deal.expiry) >= 0 else t("permanent")]), 14, MUTED)
		if deal.phase == "sold":
			var eligible := int(deal.signed) + (12 if deal.approval else 24)
			label(row, t("rights.recover", [money(deal.buyback), date(eligible)]), 14, AMBER)
			var buy := _decision(row, s, deal, "buyback", money(deal.buyback))
			buy.disabled = model.month() < eligible or int(deal.buyback) > int(bridge.franchise_cash())
	if shown == 0: label(archive, t("empty.rights"), 15, MUTED)

func _decision(parent: Control, s: Dictionary, deal: Dictionary, action: String, detail: String = "") -> Button:
	return button(parent, t(action), func() -> void:
			ask(t(action) + (" · " + detail if not detail.is_empty() else ""), func() -> void: outcome(model.decision(s.id, deal.id, action))))

func _render_production(s: Dictionary) -> void:
	var queue := card(body, t("production.title"), "release")
	label(queue, t("production.text"), 15, MUTED)
	var deals: Array = s.deals.filter(func(d: Dictionary) -> bool: return not d.phase in ["sold", "returned", "cancelled"])
	deals.sort_custom(func(a: Dictionary, b: Dictionary) -> bool:
			var a_pending: bool = a.phase == "review" or a.recall
			var b_pending: bool = b.phase == "review" or b.recall
			return a_pending if a_pending != b_pending else int(a.id) > int(b.id))
	for deal: Dictionary in deals:
		var product: bool = deal.kind in B.GOODS
		var row := card(queue, t(deal.kind) + " · " + phase_text(deal.phase), "asset_" + str(deal.kind) if deals.size() < 9 else "")
		label(row, t("production.entry", [t(deal.mode), date(deal.due), money(deal.cash_in), money(deal.cash_out)]), 14, MUTED)
		if intent_visible(deal):
			label(row, t("production.quality", [deal.quality, t(deal.focus)]), 14, TEAL)
		if deal.phase == "review":
			label(row, t("production.review_note" if int(deal.quality) >= 72 else "production.weak_sample"), 14, AMBER)
			_decision(row, s, deal, "approve")
			if not deal.reworked and int(deal.expiry) > model.month() + 3:
				var cost := roundi(float(B.MEDIA_DATA[deal.kind].cost) * (.11 if deal.mode == "joint" else .035))
				_decision(row, s, deal, "rework", money(cost))
		if not product and deal.phase in ["plan", "review", "scheduled"]:
			if deal.phase == "scheduled" and int(deal.hold) < 0 and int(deal.expiry) > int(deal.due) + 2: _decision(row, s, deal, "delay")
			_decision(row, s, deal, "cancel", money(int(deal.advance) + roundi(float(deal.gross) * .035)))
		if product:
			label(row, t("production.inventory", [deal.stock, deal.quantity, money(deal.price)]), 14)
			if deal.recall:
				label(row, t("production.defect"), 14, RED)
				_decision(row, s, deal, "repair", money(roundi(int(deal.unit) * int(deal.quantity) * .36)))
				_decision(row, s, deal, "recall", money(int(deal.get("batch_receipts", deal.cash_in)) + int(deal.stock) * 4))
			elif deal.phase == "selling" and int(deal.stock) > 0 and int(deal.hold) < 0:
				_decision(row, s, deal, "clearance")
			if deal.phase in ["settled", "selling"] and int(deal.stock) == 0 and int(deal.period) < 2:
				var cost := maxi(100, int(deal.quantity) / 2) * int(deal.unit) + int(B.GOODS_DATA[deal.kind].overhead) / 2
				_decision(row, s, deal, "restock", money(cost))
	if deals.is_empty(): label(queue, t("empty.production"), 15, MUTED)
	var panel := card(body, t("goods.title"), "asset_figure")
	label(panel, t("goods.text"), 15, MUTED)
	var kind := options(panel, "goods.kind", B.GOODS)
	var supply := options(panel, "goods.mode", ["preorder", "stock"])
	var quality := options(panel, "goods.quality", ["goods.checked", "goods.standard"])
	var quantity := number(panel, "goods.quantity", 500, 100, 50000, 100)
	var price := number(panel, "goods.price", 69, 10, 999)
	var estimate := label(panel, "", 15, TEAL)
	kind.item_selected.connect(func(_index: int) -> void: price.value = int(B.GOODS_DATA[picked(kind)].price))
	var submit := button(panel, t("goods.order"), func() -> void:
			var terms := [s.id, picked(kind), int(quantity.value), int(price.value), supply.selected == 0, quality.selected == 0]
			var offer: Dictionary = model.goods_quote(_series(), terms[1], terms[2], terms[3], terms[4], terms[5])
			if offer.error != "":
				outcome(offer.error)
				return
			var quoted := int(offer.cost)
			ask(t("goods.confirm", [money(quoted)]), func() -> void:
					var live: Dictionary = model.goods_quote(_series(), terms[1], terms[2], terms[3], terms[4], terms[5])
					outcome("changed" if live.error != "" or int(live.cost) != quoted else model.callv("order_goods", terms))), true)
	var refresh := func() -> void:
			var offer: Dictionary = model.goods_quote(_series(), picked(kind), int(quantity.value), int(price.value), supply.selected == 0, quality.selected == 0)
			submit.disabled = offer.error != "" or int(offer.get("cost", 0)) > int(bridge.franchise_cash())
			estimate.text = t("goods.quote", [offer.demand, offer.quantity, money(offer.cost), date(offer.due)]) if offer.error == "" else t("error." + str(offer.error))
	_refresh_fields([kind, supply, quality, quantity, price], refresh)

func intent_visible(deal: Dictionary) -> bool:
	return int(deal.quality) > 0 and not deal.phase in ["plan", "sold", "returned"]

func _render_calendar(s: Dictionary) -> void:
	var panel := card(body, t("calendar.title"), "storyboard")
	label(panel, t("calendar.text"), 15, MUTED)
	var entries := []
	for work: Dictionary in s.works:
		if int(work.month) < 0: entries.append([work.target, _work_title(work), t("calendar.game")])
	for deal: Dictionary in s.deals:
		if deal.phase in ["plan", "review", "scheduled"]: entries.append([deal.due, t(deal.kind), phase_text(deal.phase)])
		if deal.mode in ["license", "joint"] and int(deal.expiry) >= model.month() and deal.phase != "cancelled": entries.append([deal.expiry, t(deal.kind), t("calendar.expiry")])
	entries.sort_custom(func(a: Array, b: Array) -> bool: return int(a[0]) < int(b[0]))
	if entries.is_empty(): label(panel, t("empty.calendar"), 15, MUTED)
	for entry: Array in entries:
		label(card(panel), t("calendar.entry", [date(entry[0]), entry[1], entry[2]]), 15, AMBER if int(entry[0]) < model.month() else INK)

func _render_ledger(s: Dictionary) -> void:
	var panel := card(body, t("ledger.title"))
	label(panel, t("ledger.text"), 15, MUTED)
	label(panel, t("ledger.games", [money(s.game_net), money(s.game_cost)]), 15)
	label(panel, t("ledger.extras", [money(s.cash_in), money(s.cash_out)]), 15)
	var profit := int(s.game_net) + int(s.cash_in) - int(s.game_cost) - int(s.cash_out)
	label(panel, t("ledger.profit", [money(profit)]), 18, TEAL if profit >= 0 else RED)
	var shown := 0
	for row: Dictionary in model.state.journal:
		if row.series != s.id: continue
		shown += 1
		label(card(panel), t("ledger.entry", [date(row.month), t(row.type), money(row.income if int(row.income) > 0 else -int(row.expense))]), 15, TEAL if int(row.income) > 0 else RED)
		if shown >= 36: break
	if shown == 0: label(panel, t("empty.ledger"), 15, MUTED)

func _render_guide() -> void:
	var panel := card(body, t("guide.title"), "studio")
	button(panel, t("guide.hide" if guide else "guide.show"), func() -> void:
			guide = not guide
			var preferences := ConfigFile.new()
			preferences.set_value("guide", "steps", guide)
			preferences.save(SETTINGS)
			_render())
	for index in range(1, 8):
		var row := card(panel, t("guide.title" + str(index)))
		label(row, t("guide.text" + str(index)), 15, MUTED)

func show_production(series_id: String) -> void:
	selected = series_id
	page = "production"
	open()
	if is_instance_valid(root): change_page(page)

func phase_text(phase: String) -> String:
	return t("phase.review" if phase == "review" else phase)
