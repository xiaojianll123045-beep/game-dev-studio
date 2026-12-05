extends RefCounted

const INK := Color("243b33")
const MUTED := Color("51655d")
const ACCENT := Color("2e674f")
const DARK := Color("183b30")
const PAPER := Color("fbf8ed")
const BORDER := Color("ccd6c8")
const ERROR := Color("9c4835")

var host: Node
var model: RefCounted
var bridge: Node
var window: VBoxContainer
var status_label: Label
var live_label: Label
var cash_label: Label
var headquarters: Texture2D
var desk_art: TextureRect
var page_art := {}
const PAGE_ART := ["headquarters.png", "departments.png", "studios.png", "reports.png", "divisions.png", "board.png", "reorganization.png", "market.png", "guide.png"]
var badges: Array[AtlasTexture] = []
var selected_department := "technical"
var page := 0
var selected_studio := ""
var selected_division := ""
var merger_source := ""
var merger_destination := ""

const PAGE_GUIDE := 8
const PAGE_DEPARTMENTS := 1
var guide: RefCounted
var body: VBoxContainer
var navigation: GridContainer
var retry_button: Button
var page_scroll := {}
var pending_scroll := false
signal refreshed

const PAGE_SUBSIDIARIES := 2
const PAGE_REPORTS := 3
const PAGE_DIVISIONS := 4
const PAGE_BOARD := 5
const PAGE_REORGANIZATION := 6
const PAGE_MARKET := 7
var chart_group_only := false
var chart_offset := 0
var feedback := ""
var feedback_ok := true


func _init(session: Node, game_model: RefCounted, api: Node) -> void:
	host = session
	model = game_model
	bridge = api
	var guide_path: String = get_script().resource_path.get_base_dir().path_join("group_guide.gd")
	if FileAccess.file_exists(guide_path):
		guide = load(guide_path).new()
	headquarters = read_art("headquarters.png")
	var sheet := read_art("desk_badges.png")
	for index in 12:
		var badge := AtlasTexture.new()
		badge.atlas = sheet
		badge.region = Rect2((index % 6) * 20, floori(index / 6.0) * 20, 20, 20)
		badges.append(badge)


func read_art(file_name: String) -> Texture2D:
	# DLC can be installed loose beside the executable, without Godot import metadata.
	var path: String = host.dlc_folder.path_join("art").path_join(file_name)
	var image := Image.new()
	if FileAccess.file_exists(path) and image.load_png_from_buffer(FileAccess.get_file_as_bytes(path)) == OK:
		return ImageTexture.create_from_image(image)
	push_warning("Missing group management artwork: " + path)
	return null


func set_window(content: VBoxContainer) -> void:
	window = content
	body = null
	desk_art = null
	navigation = null
	retry_button = null
	live_label = null
	cash_label = null
	status_label = null
	feedback = ""
	pending_scroll = false
	if content != null:
		content.tree_exiting.connect(_window_exiting.bind(content), CONNECT_ONE_SHOT)


func _window_exiting(content: VBoxContainer) -> void:
	if window == content:
		set_window(null)


func reset_slot() -> void:
	set_window(null)
	page = 0
	selected_department = "technical"
	selected_studio = ""
	selected_division = ""
	merger_source = ""
	merger_destination = ""
	chart_group_only = false
	chart_offset = 0
	page_scroll.clear()


func is_open() -> bool:
	if not is_instance_valid(window) or not window.is_inside_tree():
		return false
	var parent: Node = window
	while parent != null:
		if parent.is_queued_for_deletion():
			return false
		parent = parent.get_parent()
	return true


func _current(node: Node) -> bool:
	return is_open() and window.is_ancestor_of(node) and node.is_inside_tree()


func clear_section(section: Container) -> void:
	for child in section.get_children():
		section.remove_child(child)
		child.queue_free()


# Section callbacks expire as soon as their controls leave the current page.
func on_refresh(section: Control, update: Callable) -> void:
	var callback := func() -> void:
		if _current(section):
			update.call()
	refreshed.connect(callback)
	section.tree_exiting.connect(func() -> void: refreshed.disconnect(callback), CONNECT_ONE_SHOT)


func t(key: String) -> String:
	return model.get_locale().text(key)


func surface(fill: Color, border: Color, vertical: int = 10, horizontal: int = 12) -> StyleBoxFlat:
	var style := StyleBoxFlat.new()
	style.bg_color = fill
	style.border_color = border
	style.set_border_width_all(1)
	style.set_corner_radius_all(8)
	style.content_margin_left = horizontal
	style.content_margin_right = horizontal
	style.content_margin_top = vertical
	style.content_margin_bottom = vertical
	return style


func label(parent: Container, text: String, size := 15, color := INK) -> Label:
	var node := Label.new()
	node.text = text
	node.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	node.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	node.add_theme_font_size_override("font_size", size)
	node.add_theme_color_override("font_color", color)
	parent.add_child(node)
	return node


func card(parent: Container) -> VBoxContainer:
	var panel := PanelContainer.new()
	panel.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	if parent is GridContainer:
		panel.size_flags_vertical = Control.SIZE_SHRINK_BEGIN
	panel.add_theme_stylebox_override("panel", surface(PAPER, BORDER, 12, 15))
	parent.add_child(panel)
	var content := VBoxContainer.new()
	content.add_theme_constant_override("separation", 7)
	panel.add_child(content)
	return content


func heading(parent: Container, title: String, badge_index: int) -> void:
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 9)
	parent.add_child(row)
	var icon := TextureRect.new()
	icon.texture = badges[badge_index]
	icon.texture_filter = CanvasItem.TEXTURE_FILTER_NEAREST
	icon.custom_minimum_size = Vector2(24, 24)
	icon.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	icon.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	icon.mouse_filter = Control.MOUSE_FILTER_IGNORE
	row.add_child(icon)
	label(row, title, 19)


func adaptive_grid(parent: Container, max_columns: int, cell_width: int) -> GridContainer:
	var grid := GridContainer.new()
	grid.add_theme_constant_override("h_separation", 8)
	grid.add_theme_constant_override("v_separation", 6)
	parent.add_child(grid)
	var fit := func() -> void:
		var width := floori(grid.size.x)
		grid.columns = clampi(floori((width + 8.0) / (cell_width + 8.0)), 1, max_columns)
	grid.resized.connect(fit)
	fit.call()
	return grid


func field_group(grid: GridContainer, title: String) -> VBoxContainer:
	var box := VBoxContainer.new()
	box.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	grid.add_child(box)
	var caption := label(box, title, 14, MUTED)
	caption.size_flags_vertical = Control.SIZE_EXPAND_FILL
	caption.vertical_alignment = VERTICAL_ALIGNMENT_BOTTOM
	return box


func flow(parent: Container) -> HFlowContainer:
	var row := HFlowContainer.new()
	row.add_theme_constant_override("h_separation", 7)
	row.add_theme_constant_override("v_separation", 6)
	parent.add_child(row)
	return row


func button(parent: Container, text: String, action: Callable, strong := false, enabled := true, read_only := false) -> Button:
	var item := Button.new()
	item.text = text
	item.custom_minimum_size.y = 34
	item.add_theme_font_size_override("font_size", 15)
	if parent is not FlowContainer:
		item.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		item.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	item.disabled = not enabled or (not read_only and model.save_blocked)
	item.add_theme_stylebox_override("normal", surface(ACCENT if strong else Color("e9efe5"), ACCENT if strong else BORDER, 6, 11))
	item.add_theme_stylebox_override("pressed", surface(DARK if strong else Color("d7e2d6"), ACCENT, 6, 11))
	item.add_theme_stylebox_override("hover", surface(Color("377a5f") if strong else Color("dde9de"), ACCENT, 6, 11))
	item.add_theme_stylebox_override("disabled", surface(Color("ebeae4"), BORDER, 6, 11))
	item.add_theme_stylebox_override("focus", surface(Color(0, 0, 0, 0), ACCENT, 6, 11))
	for theme_name: String in ["font_color", "font_hover_color", "font_pressed_color", "font_focus_color"]:
		item.add_theme_color_override(theme_name, PAPER if strong else INK)
	item.add_theme_color_override("font_disabled_color", MUTED)
	item.pressed.connect(func() -> void:
		if action.is_valid() and not item.disabled and _current(item):
			if not read_only and _save_failed():
				_show_status(true)
			else:
				action.call())
	parent.add_child(item)
	return item


func tab(parent: Container, text: String, action: Callable, badge_index: int, active: bool) -> void:
	var item := button(parent, text, action, active, true, true)
	item.icon = badges[badge_index]
	item.texture_filter = CanvasItem.TEXTURE_FILTER_NEAREST
	item.alignment = HORIZONTAL_ALIGNMENT_LEFT
	item.add_theme_constant_override("h_separation", 8)
	item.add_theme_font_size_override("font_size", 14)
	if active:
		var marked := surface(ACCENT, ACCENT, 6, 11)
		marked.border_color = Color("e4b76b")
		marked.border_width_left = 3
		item.add_theme_stylebox_override("normal", marked)


func input_style(node: Control) -> void:
	node.add_theme_stylebox_override("normal", surface(Color("edf2e9"), BORDER, 5, 9))
	node.add_theme_stylebox_override("focus", surface(Color("f1f5ee"), ACCENT, 5, 9))
	node.add_theme_color_override("font_color", INK)
	node.add_theme_color_override("font_placeholder_color", MUTED)


func picker(parent: Container, options: Array, selected: int) -> OptionButton:
	var select := OptionButton.new()
	select.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	select.fit_to_longest_item = false
	select.add_theme_constant_override("modulate_arrow", 1)
	select.custom_minimum_size.y = 32
	select.clip_text = true
	input_style(select)
	for key: String in ["font_hover_color", "font_pressed_color", "font_focus_color"]:
		select.add_theme_color_override(key, INK)
	for key: String in ["hover", "pressed"]:
		select.add_theme_stylebox_override(key, surface(Color("dde9de"), ACCENT, 5, 9))
	for option: String in options:
		select.add_item(option)
	select.select(selected if selected >= 0 and selected < options.size() else -1)
	parent.add_child(select)
	return select


func number(parent: Container, value: int, min_value: int, max_value: int, step: int = 1) -> SpinBox:
	var field := SpinBox.new()
	field.min_value = min_value
	field.max_value = max_value
	field.step = step
	field.value = value
	field.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	field.custom_minimum_size.y = 32
	for direction: String in ["up", "down"]:
		field.add_theme_color_override(direction + "_icon_modulate", MUTED)
		field.add_theme_color_override(direction + "_hover_icon_modulate", ACCENT)
		field.add_theme_color_override(direction + "_pressed_icon_modulate", DARK)
	input_style(field.get_line_edit())
	parent.add_child(field)
	return field


func cash(value: int) -> String:
	var digits := str(absi(value))
	var grouped := ""
	for index in digits.length():
		if index > 0 and (digits.length() - index) % 3 == 0:
			grouped += ","
		grouped += digits[index]
	return ("−¥" if value < 0 else "¥") + grouped


func period(month: int) -> String:
	return t("common.period") % [floori(float(month) / 12.0) + 1, month % 12 + 1]


func structure_title(id: String) -> String:
	match id:
		"functional": return t("structure.functional")
		"divisional": return t("structure.divisional")
		"group": return t("structure.group")
	return t("structure.founder")


func department_title(job: String) -> String:
	match job:
		"technical": return t("department.technical")
		"quality": return t("department.quality")
		"personnel": return t("department.personnel")
		"publishing": return t("department.publishing")
	return job


func project_title(id: String) -> String:
	match id:
		"premium": return t("project.premium")
		"flagship": return t("project.flagship")
	return t("project.indie")


func notice_text(reason: String) -> String:
	match reason:
		"arrears": return t("notice.arrears")
		"lead": return t("notice.lead")
		"release": return t("notice.release")
		"staff": return t("notice.staff")
		"cash": return t("notice.cash")
		"division_lead": return t("notice.division_lead")
		"division_budget": return t("notice.division_budget")
		"approval": return t("notice.approval")
	return ""


func refresh_month() -> void:
	if not is_open() or not is_instance_valid(live_label):
		return
	live_label.text = period(bridge.get_month())
	cash_label.text = t("desk.available_cash") % cash(bridge.corporate_cash_available())
	if is_instance_valid(navigation):
		_update_tabs()
		refreshed.emit()
		_show_status()


func render_banner() -> void:
	var frame := PanelContainer.new()
	frame.add_theme_stylebox_override("panel", surface(DARK, DARK, 6, 14))
	window.add_child(frame)
	var row := HBoxContainer.new()
	frame.add_child(row)
	var titles := VBoxContainer.new()
	titles.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	titles.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	titles.add_theme_constant_override("separation", 3)
	row.add_child(titles)
	live_label = label(titles, "", 13, Color("e9c282"))
	label(titles, t("desk.banner"), 24, PAPER)
	cash_label = label(titles, "", 15, Color("d1e6d9"))
	desk_art = TextureRect.new()
	var illustration := desk_art
	illustration.name = "HeadquartersArt"
	illustration.texture = headquarters
	illustration.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	illustration.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	illustration.texture_filter = CanvasItem.TEXTURE_FILTER_NEAREST
	illustration.mouse_filter = Control.MOUSE_FILTER_IGNORE
	row.add_child(illustration)
	var fit := func() -> void:
		var w := clampf((row.size.x - 300) * 0.7, 90, 320)
		illustration.custom_minimum_size = Vector2(w, maxf(78, w * 88 / 256))
	row.resized.connect(fit)
	fit.call()


func render() -> void:
	if not is_open():
		return
	if not is_instance_valid(body):
		render_banner()
		navigation = adaptive_grid(window, 4, 156)
		navigation.name = "DeskNavigation"
		var pages := [t("tab.charter"), t("tab.departments"), t("tab.subsidiaries"),
			t("tab.reports"), t("tab.divisions"), t("tab.board"), t("tab.reorganization")]
		for index in pages.size():
			tab(navigation, pages[index], _switch_page.bind(index), index, false)
		tab(navigation, t("tab.guide"), _switch_page.bind(PAGE_GUIDE), 7, false)
		button(flow(window), t("tab.refresh"), refresh_month, false, true, true)
		status_label = label(window, "", 14)
		retry_button = button(window, t("save.retry"), _retry_save, false, true, true)
		body = VBoxContainer.new()
		body.name = "DeskBody"
		window.add_child(body)
	_render_page()


func _update_tabs() -> void:
	var board := navigation.get_child(PAGE_BOARD) as Button
	board.text = t("tab.board") if model.state.resolutions.is_empty() else t("tab.board_pending") % model.state.resolutions.size()
	for index in 8:
		var active := (index == page if index < 7 else page == PAGE_GUIDE) or (index == PAGE_REPORTS and page == PAGE_MARKET)
		var item := navigation.get_child(index) as Button
		var style := surface(ACCENT if active else Color("e9efe5"), Color("e4b76b") if active else BORDER, 6, 11)
		style.border_width_left = 3 if active else 1
		item.add_theme_stylebox_override("normal", style)
		item.add_theme_color_override("font_color", PAPER if active else INK)


func _render_page() -> void:
	if page != 0 and not page_art.has(page):
		var file: String = PAGE_ART[page]
		var texture: Texture2D
		if FileAccess.file_exists(host.dlc_folder.path_join("art").path_join(file)):
			texture = read_art(file)
		page_art[page] = texture if texture != null else headquarters
	desk_art.texture = page_art.get(page, headquarters)
	clear_section(body)
	if guide != null and bridge.has_method("studio_page_tutorial"):
		var lesson: Array = guide.topic(self, page) if page != PAGE_GUIDE else [t("guide.title"), t("guide.charter.help")]
		bridge.studio_page_tutorial(body, "company_governance/" + str(page), lesson[0], lesson[1])
	if page != PAGE_GUIDE and guide != null:
		guide.context(self, body)
	if page == 0 and guide != null and not model.state.get("guide", {}).get("seen", false):
		var invitation := flow(body)
		button(invitation, t("desk.open_guide"), _switch_page.bind(PAGE_GUIDE), true, true, true)
		button(invitation, t("desk.dismiss_guide"), func() -> void:
			_mark_guide_seen()
			invitation.hide()
			_show_status(true))
	match page:
		PAGE_GUIDE:
			if guide != null:
				guide.render(self, body)
		PAGE_DEPARTMENTS: render_departments()
		PAGE_SUBSIDIARIES: render_studios()
		PAGE_REPORTS, PAGE_MARKET:
			var section := VBoxContainer.new()
			body.add_child(section)
			on_refresh(section, func() -> void:
				clear_section(section)
				if page == PAGE_REPORTS:
					render_reports(section)
				else:
					render_market(section))
		PAGE_DIVISIONS: render_divisions()
		PAGE_BOARD: render_board()
		PAGE_REORGANIZATION: render_reorganization()
		_: render_charter()
	refresh_month()


func _mark_guide_seen() -> void:
	if not _save_failed() and not model.state.guide.seen:
		model.state.guide.seen = true
		model.persist()


func _switch_page(index: int) -> void:
	if not is_open() or index < 0 or index > PAGE_GUIDE or page == index:
		return
	var scroll := window.get_parent() as ScrollContainer
	if scroll != null and not pending_scroll:
		page_scroll[page] = scroll.scroll_vertical
	page = index
	if page == PAGE_GUIDE and guide != null:
		_mark_guide_seen()
	feedback = ""
	_render_page()
	if scroll != null:
		pending_scroll = true
		var frame := window.get_tree().process_frame
		if not frame.is_connected(_restore_scroll):
			frame.connect(_restore_scroll, CONNECT_ONE_SHOT | CONNECT_DEFERRED)


func _restore_scroll() -> void:
	if pending_scroll and is_open():
		(window.get_parent() as ScrollContainer).scroll_vertical = int(page_scroll.get(page, 0))
		pending_scroll = false


func _save_failed() -> bool:
	return model.save_blocked or not model.save_error.is_empty()


func _show_status(reveal := false) -> void:
	if not is_open() or not is_instance_valid(status_label):
		return
	var blocked: bool = model.save_blocked
	var failed := _save_failed()
	retry_button.visible = failed and not blocked
	var message := feedback
	if failed:
		message = t("save.protected") if blocked else t("save.retry_help")
		if model.save_error == "future_schema":
			message = t("save.future_schema")
		elif model.save_error == "invalid_save":
			message = t("save.invalid_ledger")
	status_label.text = message
	status_label.visible = not message.is_empty()
	status_label.add_theme_color_override("font_color", ERROR if failed or not feedback_ok else ACCENT)
	if reveal and status_label.visible:
		_reveal_status.call_deferred(status_label.get_instance_id(), page)


func _reveal_status(label_id: int, expected_page: int) -> void:
	if page == expected_page and is_instance_valid(status_label) and status_label.get_instance_id() == label_id and _current(status_label) and window.get_parent() is ScrollContainer:
		window.get_parent().ensure_control_visible(status_label)


func _retry_save() -> void:
	if not model.save_blocked and _save_failed():
		finish(model.persist(), t("save.saved"), t("save.failed"))


func finish(ok: bool, success: String, failure: String) -> void:
	feedback_ok = ok
	feedback = success if ok else failure
	if not is_open():
		return
	refresh_month()
	_show_status(not ok or _save_failed())
	if ok and not _save_failed():
		host.defer_notices()


func render_charter() -> void:
	var form := card(body)
	heading(form, t("charter.title"), 0)
	label(form, t("charter.template_help"), 14, MUTED)
	var names := []
	for id: String in model.STRUCTURES:
		names.append(structure_title(id))
	var template := picker(form, names, model.STRUCTURES.find(model.state.structure))
	var fields := adaptive_grid(form, 3, 210)
	var limit_field := field_group(fields, t("charter.spending_limit"))
	var cap := number(limit_field, int(model.state.authority), 0, 10000000)
	var reserve_field := field_group(fields, t("charter.reserve_months"))
	var reserve := number(reserve_field, int(model.state.reserve), 1, 12)
	var payout_field := field_group(fields, t("charter.payout_percent"))
	var payout := number(payout_field, int(model.state.payout), 0, 100)
	button(form, t("charter.apply_template"), func() -> void:
		model.select_structure(model.STRUCTURES[template.selected])
		cap.value = model.state.authority
		reserve.value = model.state.reserve
		finish(true, t("charter.applied"), ""))
	button(form, t("charter.save"), func() -> void:
		model.configure_charter(int(cap.value), int(reserve.value), int(payout.value))
		finish(true, t("charter.saved"), ""), true)
	var connections := card(body)
	heading(connections, t("charter.capital_and_ownership"), 2)
	var shortcuts := flow(connections)
	button(shortcuts, t("charter.shareholders"), func() -> void: bridge.corporate_market(true), false, true, true)
	button(shortcuts, t("charter.companies"), func() -> void: bridge.corporate_market(false), false, true, true)


# Option metadata carries the domain ID. A missing choice remains visible until explicitly replaced.
func _choices(select: OptionButton, options: Dictionary, wanted: Variant) -> void:
	var names := options.duplicate()
	if wanted != null and not names.has(wanted):
		names[wanted] = t("appointment.unavailable_name") % str(wanted)
	var keys := names.keys()
	if select.get_meta("choices", {}) != names or select.get_meta("order", []) != keys:
		select.clear()
		for id: Variant in keys:
			select.add_item(names[id])
			var index := select.item_count - 1
			select.set_item_metadata(index, id)
			select.set_item_disabled(index, not options.has(id))
		select.set_meta("choices", names)
		select.set_meta("order", keys)
	select.select(keys.find(wanted))


func _choice(select: OptionButton) -> Variant:
	return select.get_item_metadata(select.selected) if select.selected >= 0 else null


func appointments(parent: Container, entry: Dictionary, purpose: String = "") -> Array:
	var fields := adaptive_grid(parent, 2, 185)
	var roles := []
	for key: String in ["lead", "deputy"]:
		var title := t("appointment.manager") if key == "lead" else t("appointment.deputy")
		var field := field_group(fields, title)
		var select := picker(field, [], -1)
		var update := func() -> void:
			var wanted: int = int(entry[key]) if select.item_count == 0 else int(_choice(select))
			var used: Dictionary = model.managers(entry)
			var people: Dictionary = model.staff()
			var options := {0: t("appointment.unassigned")}
			for id: int in people:
				if not used.has(id):
					options[id] = people[id]
			_choices(select, options, wanted)
		update.call()
		if parent.is_inside_tree():
			on_refresh(select, update)
		if not purpose.is_empty():
			_candidate_details(field, select, purpose)
		roles.append(select)
	if not purpose.is_empty():
		label(parent, _appointment_basis(purpose), 14, MUTED)
		label(parent, t("appointment.help"), 14, MUTED)
	return roles


func _candidate_details(field: Container, select: OptionButton, purpose: String) -> void:
	var details := label(field, "", 14, MUTED)
	var refresh := func(index: int) -> void:
		if index < 0 or select.is_item_disabled(index):
			details.text = t("appointment.replace")
			return
		var profile: Dictionary = model.manager_profile(int(_choice(select)), purpose)
		if profile.is_empty():
			details.text = t("appointment.vacant")
			return
		var skills := t("appointment.skills") % [
			int(profile.program), int(profile.art), int(profile.audio), int(profile.network), int(profile.ai)]
		var record := t("appointment.record") % [
			int(profile.projects), int(profile.high_scores), int(profile.mentorships)]
		var talent := t("appointment.talent") % profile.trait_name
		var effects := PackedStringArray()
		if purpose != "publishing":
			effects.append(t("appointment.quality") % [
				float(profile.quality_factor), 100.0 * float(profile.quality_talent_bonus)])
		if purpose in ["studio", "publishing"]:
			effects.append(t("appointment.sales") % [
				float(profile.publishing_factor), 100.0 * float(profile.publishing_talent_bonus)])
		details.text = "\n".join([skills, record, talent, "\n".join(effects)])
	select.item_selected.connect(refresh)
	refresh.call(select.selected)
	if field.is_inside_tree():
		on_refresh(details, func() -> void: refresh.call(select.selected))


func _appointment_basis(purpose: String) -> String:
	match purpose:
		"technical": return t("appointment.basis.technical")
		"quality": return t("appointment.basis.quality")
		"personnel": return t("appointment.basis.personnel")
		"publishing": return t("appointment.basis.publishing")
	return t("appointment.basis.studio")


func modes(parent: Container, current: int) -> OptionButton:
	label(parent, t("delegation.title"))
	return picker(parent, [t("delegation.inactive"), t("delegation.approval"), t("delegation.autonomous")], current)


func _manager_status(form: Container, entry: Dictionary) -> void:
	var status := label(form, "", 14)
	var update := func() -> void:
		var people: Dictionary = model.staff()
		var acting: int = model.active_lead(entry, people)
		status.visible = (acting == 0 and int(entry.mode) > 0) or (acting != 0 and acting != int(entry.lead))
		status.text = notice_text("lead") if acting == 0 else t("delegation.acting_manager") % str(people.get(acting, ""))
		status.add_theme_color_override("font_color", ERROR if acting == 0 else ACCENT)
	on_refresh(status, update)
	update.call()


func render_departments() -> void:
	label(body, t("departments.intro"), 15, MUTED)
	var units := adaptive_grid(body, 4, 178)
	for index in model.DEPARTMENTS.size():
		var job: String = model.DEPARTMENTS[index]
		tab(units, department_title(job), _select_department.bind(job), 8 + index, selected_department == job)
	_render_department(selected_department)


func _select_department(job: String) -> void:
	if job == selected_department:
		return
	selected_department = job
	feedback = ""
	render()


func _render_department(job: String) -> void:
	var entry: Dictionary = model.state.departments[job]
	var form := card(body)
	heading(form, department_title(job), 8 + model.DEPARTMENTS.find(job))
	match job:
		"technical": label(form, t("department.work.technical"), 14, MUTED)
		"quality": label(form, t("department.work.quality"), 14, MUTED)
		"personnel": label(form, t("department.work.personnel"), 14, MUTED)
		"publishing": label(form, t("department.work.publishing"), 14, MUTED)
	_manager_status(form, entry)
	var roles := appointments(form, entry, job)
	var mode := modes(form, int(entry.mode))
	var spent := label(form, "")
	on_refresh(spent, func() -> void: spent.text = t("department.budget") % cash(int(entry.spent)))
	var budget := number(form, int(entry.budget), 0, 10000000)
	button(form, t("department.save"), func() -> void:
		var ok: bool = model.configure_department(job, int(_choice(roles[0])), int(_choice(roles[1])), int(budget.value), mode.selected)
		finish(ok, t("department.saved"), t("department.invalid_appointments")), true)
	var section := VBoxContainer.new()
	form.add_child(section)
	on_refresh(section, func() -> void:
		clear_section(section)
		_render_quote(section, job, entry))


func _render_quote(section: Container, job: String, entry: Dictionary) -> void:
	var quote: Dictionary = model.budget_quote(job)
	if not quote.is_empty() and int(entry.mode) != 0:
		var subject := " · " + str(quote.get("display_subject", quote.subject)) if not str(quote.subject).is_empty() else ""
		button(section, t("department.approve") % [cash(int(quote.cost)), subject], func() -> void:
			var ok: bool = model.execute_department(job, int(quote.cost), str(quote.subject))
			finish(ok, t("department.completed"), t("department.quote_changed")))


func render_studios() -> void:
	var overview := card(body)
	heading(overview, t("incorporation.title"), 2)
	label(overview, t("incorporation.help") % cash(model.INCORPORATION_FEE), 14, MUTED)
	var name_field := LineEdit.new()
	name_field.placeholder_text = t("incorporation.company_name")
	name_field.max_length = 44
	input_style(name_field)
	overview.add_child(name_field)
	label(overview, t("incorporation.capital"))
	var capital := number(overview, 280000, 120000, 50000000)
	var preview := label(overview, "", 14, MUTED)
	var update_preview := func() -> void:
		var amount := int(capital.value)
		var data: Dictionary = model.incorporation_preview(amount)
		var lines := PackedStringArray([
			_board_cash_line(t("incorporation.before_funding"), data.available, data.payroll),
			_board_cash_line(t("incorporation.after_funding"), data.after, data.payroll),
			t("incorporation.setup_estimate") % [
				cash(data.fee), cash(data.operating_cash), cash(data.overhead), floori(float(data.operating_cash) / int(data.overhead))],
			t("incorporation.first_project") % [
				cash(data.project_cost), cash(data.reserve), cash(data.project_gap)]])
		if model.needs_board("incorporate", amount):
			lines.append(t("incorporation.board_required"))
		elif int(data.after) >= 0:
			lines.append(t("incorporation.immediate"))
		if int(data.after) < 0:
			lines.append(t("incorporation.cash_shortfall") % cash(-int(data.after)))
		preview.text = "\n".join(lines)
	capital.value_changed.connect(func(_value: float) -> void: update_preview.call())
	on_refresh(overview, update_preview)
	_board_watch_finances(overview, update_preview)
	update_preview.call()
	button(overview, t("incorporation.submit"), func() -> void:
		var result: String = model.request_resolution("incorporate", name_field.text, int(capital.value))
		if result == "done":
			selected_studio = model.state.studios.back().id
		finish_resolution(result, t("incorporation.created")), true)
	var caption := label(body, t("studio.select"))
	var selector := picker(body, [], -1)
	selector.name = "SubsidiarySelector"
	var detail := VBoxContainer.new()
	body.add_child(detail)
	var update := func() -> void:
		var options := _studio_options(false)
		if selected_studio.is_empty() and not options.is_empty():
			selected_studio = options.keys()[0]
		_choices(selector, options, selected_studio if not selected_studio.is_empty() else null)
		caption.visible = selector.item_count > 0
		selector.visible = caption.visible
		var studio: Dictionary = model.find_studio(selected_studio)
		var previous: Dictionary = detail.get_meta("studio", {})
		if not is_same(previous, studio) or detail.get_meta("closed", false) != studio.get("closed", false):
			clear_section(detail)
			detail.set_meta("studio", studio)
			detail.set_meta("closed", studio.get("closed", false))
			if not studio.is_empty():
				_render_studio(detail, studio)
	selector.item_selected.connect(func(index: int) -> void:
		if _current(selector):
			selected_studio = str(selector.get_item_metadata(index))
			feedback = ""
			refresh_month())
	on_refresh(selector, update)
	_render_holdings()


func _studio_options(active_only: bool) -> Dictionary:
	var options := {}
	for studio: Dictionary in model.state.studios:
		if not active_only or not studio.closed:
			options[studio.id] = studio.name + studio_suffix(studio)
	return options


func _render_studio(section: Container, studio: Dictionary) -> void:
	var form := card(section)
	heading(form, studio.name, 2)
	if studio.closed:
		if studio.has("merged_into"):
			label(form, t("studio.merged") % studio_name(studio.merged_into), 15, MUTED)
		else:
			label(form, t("studio.closed") % cash(int(studio.unpaid_at_closure)), 15, ERROR)
		_render_release_archive(form, studio)
		return
	var summary := VBoxContainer.new()
	form.add_child(summary)
	var update := func() -> void:
		clear_section(summary)
		_render_studio_summary(summary, studio)
	on_refresh(summary, update)
	update.call()
	_render_studio_policy(form, studio)
	_render_studio_finance(section, studio)


func _render_studio_summary(form: Container, studio: Dictionary) -> void:
	var division: Dictionary = model.state.divisions.get(studio.get("division", ""), {})
	var division_name: String = t("studio.direct_report") if division.is_empty() else division.name
	label(form, t("studio.reporting_line") % division_name, 14, MUTED)
	label(form, t("studio.finances").format({
		"cash": cash(int(studio.cash)), "payroll": cash(model.payroll(studio)), "profit": cash(int(studio.profit))}))
	label(form, t("studio.capital_history") % [cash(int(studio.capital)), cash(int(studio.dividends))], 14, MUTED)
	var reason: String = model.notice(studio, model.staff())
	if not reason.is_empty():
		label(form, notice_text(reason), 14, ACCENT if reason in ["approval", "release"] else ERROR)
	_manager_status(form, studio)
	if not studio.project.is_empty():
		var remaining := int(studio.project.remaining)
		label(form, t("studio.in_production") % [project_title(studio.project.plan), remaining])
		label(form, model.title_of(studio.project), 16)
		var now: int = bridge.get_month()
		var serial := int(studio.project.serial)
		label(form, t("studio.calendar_help"), 14, MUTED)
		var dates := {}
		for delay in 13:
			dates[now + delay] = period(now + delay)
		var date := picker(form, [], -1)
		var wanted := maxi(now, int(studio.project.get("ship_after", now)))
		if form.get_meta("serial", -1) == serial:
			wanted = int(form.get_meta("date", wanted))
		_choices(date, dates, wanted)
		date.item_selected.connect(func(index: int) -> void:
			form.set_meta("serial", serial)
			form.set_meta("date", date.get_item_metadata(index)))
		button(form, t("studio.set_window"), func() -> void:
			var current: Dictionary = model.find_studio(studio.id)
			var valid := int(current.get("project", {}).get("serial", -1)) == serial and now == int(bridge.get_month())
			finish(valid and model.schedule(current, int(_choice(date))), t("studio.window_updated"), t("studio.month_changed")))
		if remaining <= 0:
			button(form, t("studio.approve_release"), func() -> void:
				var current: Dictionary = model.find_studio(studio.id)
				_finish_studio_action(int(current.get("project", {}).get("serial", -1)) == serial and model.release(current, bridge.get_month())), true, model.can_release(studio))
	elif int(studio.mode) != 0:
		var plan: String = studio.plan
		var launches := int(studio.launches)
		var cost := int(model.PROJECTS[plan].cost)
		button(form, t("studio.approve_project") % cash(cost), func() -> void:
			var current: Dictionary = model.find_studio(studio.id)
			_finish_studio_action(current.get("plan") == plan and int(current.get("launches", -1)) == launches and model.start_project(current)), true,
			model.active_lead(studio, model.staff()) > 0 and model.project_problem(studio).is_empty())
	if not studio.releases.is_empty():
		var last: Dictionary = studio.releases[0]
		label(form, t("studio.latest_release") % model.title_of(last), 16)
		label(form, t("studio.sales_summary") % [int(last.score), int(last.sales), cash(int(last.revenue))], 14, MUTED)
		if last.has("last_receipt"):
			var receipt: Dictionary = last.last_receipt
			label(form, t("studio.competition") % [period(int(receipt.month)), int(receipt.units), int(receipt.rivals), float(receipt.competition)], 14, MUTED)



func _render_studio_policy(form: Container, studio: Dictionary) -> void:
	var roles := appointments(form, studio, "studio")
	var mode := modes(form, int(studio.mode))
	label(form, t("studio.staffing"))
	var headcount := number(form, int(studio.staff), 1, model.MAX_SUBSIDIARY_STAFF)
	label(form, t("studio.next_scope"))
	var plans: Array = model.PROJECTS.keys()
	var names := []
	for plan: String in plans:
		var spec: Dictionary = model.PROJECTS[plan]
		names.append(t("studio.scope_requirements") % [project_title(plan), cash(int(spec.cost)), int(spec.staff)])
	var scope := picker(form, names, plans.find(studio.plan))
	label(form, t("studio.next_genre"))
	var genre_picker := picker(form, [], -1)
	var update_genres := func() -> void:
		var options := {}
		for item: Dictionary in model.available_genres():
			options[int(item.id)] = item.name
		var wanted: Variant = _choice(genre_picker)
		if wanted == null:
			wanted = studio.get("next_genre", options.keys().front() if not options.is_empty() else null)
		_choices(genre_picker, options, wanted)
	on_refresh(genre_picker, update_genres)
	update_genres.call()
	var release_policy := picker(form, [t("studio.review_release"), t("studio.independent_release")], 0 if studio.release_review else 1)
	button(form, t("studio.save"), func() -> void:
		var genre: Variant = _choice(genre_picker)
		if genre != null and not model.available_genres().any(func(item: Dictionary) -> bool: return int(item.id) == genre):
			finish(false, "", t("studio.genre_unavailable"))
			return
		# The policy and its genre share one persistence attempt. configure_studio validates
		# appointments before mutating the policy and saving the live ledger.
		var current: Dictionary = model.find_studio(studio.id)
		if current.is_empty() or current.closed:
			finish(false, "", resolution_error("closed"))
			return
		var old_genre: Variant = current.get("next_genre")
		if genre != null:
			current.next_genre = genre
		var ok: bool = model.configure_studio(studio.id, int(_choice(roles[0])), int(_choice(roles[1])), int(headcount.value), plans[scope.selected], mode.selected, release_policy.selected == 0)
		if not ok:
			if old_genre != null:
				current.next_genre = old_genre
			else:
				current.erase("next_genre")
		finish(ok, t("studio.saved"), t("department.invalid_appointments")), true)


func _render_studio_finance(section: Container, studio: Dictionary) -> void:
	var finance := card(section)
	heading(finance, t("studio.funding.title"), 3)
	var balance := label(finance, "", 14, MUTED)
	var amount := number(finance, 50000, 1, 50000000)
	var actions := flow(finance)
	button(actions, t("studio.funding.contribute"), func() -> void:
		finish_resolution(model.request_resolution("capital", studio.id, int(amount.value)), t("studio.funding.contributed")))
	var dividend := button(actions, t("studio.funding.pay_dividend"), func() -> void:
		_finish_studio_action(model.dividends(model.find_studio(studio.id), int(amount.value))), false, model.distributable(studio) > 0)
	var confirm := label(finance, t("studio.funding.liquidation_help"), 14, ERROR)
	confirm.hide()
	var reviewed := []
	var confirm_button := button(finance, "", func() -> void:
		if not confirm.visible or reviewed != _exit_terms(studio.id):
			confirm.hide()
			finish(false, "", t("studio.funding.liquidation_changed"))
			return
		finish_resolution(model.request_resolution("liquidate", studio.id), t("studio.funding.liquidated")))
	confirm_button.hide()
	button(actions, t("studio.funding.liquidate"), func() -> void:
		reviewed.assign(_exit_terms(studio.id))
		confirm.show()
		confirm_button.show())
	var update := func() -> void:
		balance.text = t("studio.funding.distributable") % cash(model.distributable(studio))
		confirm_button.text = t("studio.funding.propose_liquidation") if model.needs_board("liquidate") else t("studio.funding.confirm_liquidation")
		dividend.disabled = model.save_blocked or model.distributable(studio) <= 0
		if not confirm.visible or reviewed != _exit_terms(studio.id):
			confirm.hide()
			confirm_button.hide()
	on_refresh(finance, update)
	update.call()


func _exit_terms(id: String) -> Array:
	var studio: Dictionary = model.find_studio(id)
	return [id, bridge.get_month(), model.needs_board("liquidate"), studio.get("closed"), studio.get("cash"),
		studio.get("staff"), studio.get("wages_due"), studio.get("project", {}).get("serial")]


func _finish_studio_action(ok: bool) -> void:
	finish(ok, t("studio.completed"),
		t("studio.action_failed"))


func _render_holdings() -> void:
	var holding_card := card(body)
	heading(holding_card, t("holdings.title"), 2)
	var empty := label(holding_card, t("holdings.help"), 14, MUTED)
	var controls := flow(holding_card)
	button(controls, t("holdings.open_list"), func() -> void: bridge.corporate_market(false), false, true, true)
	var rows := {}
	on_refresh(holding_card, func() -> void:
		var holdings: Array = bridge.corporate_holdings()
		var active := {}
		empty.visible = holdings.is_empty()
		for company: Dictionary in holdings:
			var name: String = company.name
			active[name] = true
			if not rows.has(name):
				var row := VBoxContainer.new()
				holding_card.add_child(row)
				rows[name] = row
				label(row, name, 16)
				label(row, "", 14, MUTED).name = "Accounts"
				var amount := number(row, 50000, 1, 50000000)
				button(row, t("holdings.fund"), func() -> void:
					finish_resolution(model.request_resolution("holding", name, int(amount.value)), t("holdings.funded")))
			var accounts: Label = rows[name].get_node("Accounts")
			accounts.text = t("holdings.finances") % [cash(int(company.cash)), int(company.staff), int(company.releases), cash(int(company.quarter)), cash(int(model.state.holdings.get(name, 0)))]
		_remove_missing_rows(holding_card, rows, active))


func _remove_missing_rows(section: Container, rows: Dictionary, active: Dictionary) -> void:
	for id: String in rows.keys():
		if not active.has(id):
			section.remove_child(rows[id])
			rows[id].queue_free()
			rows.erase(id)


func render_market(section: Container) -> void:
	var chart := card(section)
	heading(chart, t("chart.title"), 3)
	label(chart, t("chart.ranking"), 14, MUTED)
	var filters := flow(chart)
	button(filters, t("chart.all_studios"), _chart_filter.bind(false), not chart_group_only, true, true)
	button(filters, t("chart.subsidiaries"), _chart_filter.bind(true), chart_group_only, true, true)
	var ranking: Array = bridge.corporate_sales_chart()
	var matches := []
	for index in ranking.size():
		if not chart_group_only or ranking[index].subsidiary:
			matches.append(index)
	chart_offset = clampi(chart_offset, 0, maxi(0, floori((matches.size() - 1) / 12.0) * 12))
	if matches.is_empty():
		label(chart, t("chart.empty"), 14, MUTED)
	for i in range(chart_offset, mini(chart_offset + 12, matches.size())):
		var place: int = matches[i]
		var game: Dictionary = ranking[place]
		label(chart, t("chart.ranked_title") % [place + 1, game.title], 16, ACCENT if game.subsidiary else INK)
		label(chart, t("chart.row") % [game.brand, int(game.sales), int(game.score)], 14, MUTED)
	if matches.size() > 12:
		var pages := flow(chart)
		button(pages, t("chart.previous"), _chart_step.bind(-12), false, chart_offset > 0, true)
		button(pages, t("chart.next"), _chart_step.bind(12), false, chart_offset + 12 < matches.size(), true)
	var calendar := card(section)
	heading(calendar, t("calendar.title"), 4)
	var slots: Array = model.release_calendar()
	slots.sort_custom(func(a: Dictionary, b: Dictionary) -> bool: return int(a.month) < int(b.month))
	if slots.is_empty():
		label(calendar, t("calendar.empty"), 14, MUTED)
	for slot: Dictionary in slots:
		label(calendar, t("calendar.row") % [period(int(slot.month)), slot.studio, slot.title], 14)


func _chart_filter(group_only: bool) -> void:
	chart_group_only = group_only
	chart_offset = 0
	refresh_month()


func _chart_step(offset: int) -> void:
	chart_offset += offset
	refresh_month()


func render_reports(section: Container) -> void:
	button(section, t("chart.title"), _switch_page.bind(PAGE_MARKET), false, true, true)
	label(section, t("reports.intro"), 15, MUTED)
	if model.state.reports.is_empty():
		label(section, t("reports.empty"), 15, MUTED)
	for report: Dictionary in model.state.reports:
		var content := card(section)
		heading(content, period(int(report.month)), 3)
		if report.departments.is_empty() and report.studios.is_empty() and report.get("divisions", []).is_empty() and report.get("mergers", []).is_empty():
			label(content, t("reports.month_empty"), 14, MUTED)
		for action: Dictionary in report.departments:
			var subject := " · " + str(action.get("display_subject", action.subject)) if not str(action.subject).is_empty() else ""
			label(content, t("reports.department") % [department_title(action.job), cash(int(action.cost)), subject])
		for row: Dictionary in report.studios:
			var net := int(row.income) - int(row.expenses)
			label(content, t("reports.profit") % [row.name, cash(net)], 16, ERROR if net < 0 else ACCENT)
			label(content, t("reports.cash_flow") % [cash(int(row.income)), cash(int(row.expenses)), cash(int(row.dividend))], 14, MUTED)

		for division: Dictionary in report.get("divisions", []):
			label(content, t("reports.division_allocation") % [division.name, cash(int(division.spent)), cash(int(division.budget))], 14, MUTED)
		for merger: Dictionary in report.get("mergers", []):
			label(content, t("reports.merger") % [merger.source, merger.destination, cash(int(merger.cash)), int(merger.staff), cash(int(merger.arrears))], 14, MUTED)


func studio_suffix(studio: Dictionary) -> String:
	if studio.has("merged_into"):
		return t("reports.merged_suffix")
	return t("reports.closed_suffix") if studio.closed else ""


func studio_name(id: String) -> String:
	var studio: Dictionary = model.find_studio(id)
	return str(studio.get("name", id))


func _render_release_archive(form: Container, studio: Dictionary) -> void:
	for released: Dictionary in studio.releases:
		label(form, t("reports.release") % [
			period(int(released.month)), int(released.serial), model.title_of(released), int(released.score), int(released.sales)], 14, MUTED)


func render_divisions() -> void:
	var overview := card(body)
	heading(overview, t("division.title"), 4)
	label(overview, t("division.help"), 14, MUTED)
	var selector := picker(overview, [], -1)
	var section := VBoxContainer.new()
	body.add_child(section)
	selector.item_selected.connect(func(index: int) -> void:
		if _current(selector):
			selected_division = str(selector.get_item_metadata(index))
			feedback = ""
			refresh_month())
	on_refresh(selector, func() -> void:
		var choices := _division_options(t("division.new"))
		_choices(selector, choices, selected_division)
		if section.get_meta("editing", "unset") != selected_division or section.get_meta("exists", false) != choices.has(selected_division):
			clear_section(section)
			section.set_meta("editing", selected_division)
			section.set_meta("exists", choices.has(selected_division))
			if choices.has(selected_division):
				_render_division_editor(section, selected_division))
	_render_reporting_lines()


func _division_options(first: String) -> Dictionary:
	var choices := {"": first}
	for id: String in model.state.divisions:
		choices[id] = model.state.divisions[id].name
	return choices


func _render_division_editor(section: Container, id: String) -> void:
	var entry: Dictionary = model.state.divisions.get(id, {"lead": 0, "deputy": 0, "budget": 180000, "spent": 0})
	var editor := card(section)
	label(editor, t("division.name"))
	var name_field := LineEdit.new()
	name_field.text = str(entry.get("name", ""))
	name_field.max_length = 36
	input_style(name_field)
	editor.add_child(name_field)
	var roles := appointments(editor, entry)
	var manager := label(editor, "", 14)
	manager.visible = not id.is_empty()
	var spent := label(editor, "")
	var update := func() -> void:
		var people: Dictionary = model.staff()
		var acting: int = model.active_lead(entry, people)
		manager.text = notice_text("division_lead") if acting == 0 else t("division.acting_manager") % people[acting]
		manager.add_theme_color_override("font_color", ERROR if acting == 0 else ACCENT)
		spent.text = t("division.budget") % cash(int(entry.spent))
	on_refresh(editor, update)
	update.call()
	var budget := number(editor, int(entry.budget), 0, 10000000)
	var actions := flow(editor)
	button(actions, t("division.save"), func() -> void:
		var ok: bool = model.configure_division(id, name_field.text, int(_choice(roles[0])), int(_choice(roles[1])), int(budget.value))
		if ok and id.is_empty():
			selected_division = str(int(model.state.next_division) - 1)
		finish(ok, t("division.saved"),
			t("division.invalid") % model.MAX_DIVISIONS), true)
	if not id.is_empty():
		button(actions, t("division.remove"), func() -> void:
			var ok: bool = model.remove_division(id)
			if ok:
				selected_division = ""
			finish(ok, t("division.removed"),
				t("division.remove_blocked")))


func _render_reporting_lines() -> void:
	var form := card(body)
	heading(form, t("reporting.title"), 4)
	var empty := label(form, t("reporting.empty"), 14, MUTED)
	var rows := {}
	on_refresh(form, func() -> void:
		var active := _studio_options(true)
		var options := _division_options(t("studio.direct_report"))
		empty.visible = active.is_empty()
		_remove_missing_rows(form, rows, active)
		for id: String in active:
			if not rows.has(id):
				var row := VBoxContainer.new()
				rows[id] = row
				form.add_child(row)
				label(row, active[id], 16)
				var selector := picker(row, [], -1)
				selector.name = "Division"
				button(row, t("reporting.apply"), func() -> void:
					finish(model.assign_division(id, _choice(selector)), t("reporting.updated"), t("reporting.changed")))
			var select: OptionButton = rows[id].get_node("Division")
			_choices(select, options, _choice(select) if select.item_count else model.find_studio(id).get("division", "")))


func finish_resolution(result: String, success: String) -> void:
	if result == "pending":
		finish(true, t("board.submitted"), "")
		return
	finish(result == "done", success, resolution_error(result))


func resolution_error(reason: String) -> String:
	match reason:
		"name_or_capital": return t("resolution.error.incorporation")
		"hq_cash": return t("resolution.error.cash")
		"studio_limit": return t("resolution.error.studio_limit") % model.MAX_STUDIOS
		"closed": return t("resolution.error.invalid_studios")
		"control": return t("resolution.error.control")
		"merger_staff": return t("resolution.error.staff_limit") % model.MAX_SUBSIDIARY_STAFF
		"merger_projects": return t("resolution.error.projects")
		"duplicate": return t("resolution.error.duplicate")
		"queue_full": return t("resolution.error.queue_full") % model.MAX_RESOLUTIONS
		"transfer": return t("resolution.error.transaction")
		"too_early": return t("resolution.error.too_early")
		"expired": return t("resolution.error.expired")
		"already_deferred": return t("resolution.error.deferred")
		"cannot_split": return t("resolution.error.installment")
	return t("resolution.error.changed")


func proposal_title(resolution: Dictionary) -> String:
	match resolution.action:
		"incorporate": return t("proposal.incorporate") % [resolution.target, cash(int(resolution.amount))]
		"capital": return t("proposal.contribute") % [studio_name(resolution.target), cash(int(resolution.amount))]
		"holding": return t("proposal.fund") % [resolution.target, cash(int(resolution.amount))]
		"liquidate": return t("proposal.liquidate") % studio_name(resolution.target)
		"merge": return t("proposal.merge") % [studio_name(resolution.target), studio_name(resolution.destination)]
	return ""


func render_board() -> void:
	var form := card(body)
	heading(form, t("board.policy.title"), 5)
	label(form, t("board.policy.help"), 14, MUTED)
	var policy := picker(form, [t("board.policy.enabled"), t("board.policy.disabled")], 0 if model.state.board_enabled else 1)
	label(form, t("board.policy.threshold"))
	var threshold := number(form, int(model.state.board_threshold), 1, 50000000)
	button(form, t("board.policy.save"), func() -> void:
		finish(model.configure_board(policy.selected == 0, int(threshold.value)), t("board.policy.saved"),
			t("board.policy.pending")), true)
	var agenda := VBoxContainer.new()
	body.add_child(agenda)
	var update_agenda := func() -> void:
		for child in agenda.get_children():
			agenda.remove_child(child)
			child.queue_free()
		_render_board_agenda(agenda)
	on_refresh(form, update_agenda)
	_board_watch_finances(form, update_agenda)
	update_agenda.call()


func _board_watch_finances(section: Container, update: Callable) -> void:
	# The desk stays open across month-end. Keep unfinished form inputs when a review opens.
	var watch := Timer.new()
	watch.wait_time = 1.0
	var snapshot := func() -> Array:
		var data: Dictionary = model.board_cash_preview(0)
		return [bridge.get_month(), data.available, data.payroll]
	var last: Array = snapshot.call()
	watch.timeout.connect(func() -> void:
		if not _current(section):
			return
		var current: Array = snapshot.call()
		if current != last:
			last.assign(current)
			update.call())
	section.add_child(watch)
	watch.start()


func _board_cash_line(option: String, balance: int, monthly: int) -> String:
	var runway: String
	if monthly < 0:
		runway = t("board.cash.unknown_payroll")
	elif monthly == 0:
		runway = t("board.cash.no_payroll")
	else:
		# Use named placeholders so the languages can present the figures in their natural order.
		runway = t("board.cash.runway").format({
			"cost": cash(monthly), "months": floori(float(maxi(0, balance)) / monthly)})
	return t("board.cash.estimate") % [option, cash(balance), runway]


func _render_board_agenda(section: Container) -> void:
	var agenda := card(section)
	heading(agenda, t("board.agenda.title"), 5)
	if model.state.resolutions.is_empty():
		label(agenda, t("board.agenda.empty"), 14, MUTED)
	for row: Dictionary in model.state.resolutions:
		_render_board_vote(agenda, row)
	_render_board_calendar(section)
	if model.state.board_history.is_empty():
		return
	var history := card(section)
	heading(history, t("board.agenda.history"), 5)
	for row: Dictionary in model.state.board_history:
		var decision := t("board.agenda.approved") if row.approved else t("board.agenda.rejected")
		match row.get("outcome", ""):
			"completed": decision = t("board.agenda.completed")
			"expired": decision = t("board.agenda.expired")
			"cancelled": decision = t("board.agenda.cancelled")
		var text := t("board.agenda.row") % [decision, period(int(row.decided)), proposal_title(row)]
		if row.has("paid"):
			text += t("board.agenda.paid_suffix") % cash(int(row.paid))
		label(history, text, 14, MUTED)


func _render_board_vote(agenda: Container, row: Dictionary) -> void:
	var id := int(row.id)
	var total := int(row.amount)
	label(agenda, proposal_title(row), 16)
	label(agenda, t("board.vote.submitted") % period(int(row.submitted)), 14, MUTED)
	var data: Dictionary = model.board_cash_preview(0)
	label(agenda, _board_cash_line(t("board.vote.hold"), data.available, data.payroll), 14, MUTED)
	var open: bool = model.board_review_problem(row).is_empty()
	if row.has("paid"):
		var balance := total - int(row.paid)
		label(agenda, t("board.vote.installment_review").format({
				"date": period(int(row.paid_month)), "paid": cash(int(row.paid)), "balance": cash(balance), "review": period(int(row.review_month))}), 14, MUTED)
		label(agenda, _board_cash_line(t("board.vote.after_balance"), int(data.available) - balance, data.payroll), 14)
		var problem: String = model.installment_problem(row)
		if not problem.is_empty():
			label(agenda, resolution_error(problem), 14, ERROR)
		var actions := flow(agenda)
		button(actions, t("board.vote.pay_balance"), func() -> void:
			finish_resolution(model.review_installment(id, true), t("board.vote.balance_paid")), true, open and problem.is_empty())
		button(actions, t("board.vote.cancel_balance"), func() -> void:
			finish_resolution(model.review_installment(id, false), t("board.vote.balance_cancelled")), false, open)
		return
	if row.has("review_month"):
		label(agenda, t("board.vote.deferred_until") % period(int(row.review_month)), 14, MUTED)
	var outflow := total
	if row.action == "liquidate":
		var studio: Dictionary = model.find_studio(row.target)
		outflow = -maxi(0, int(studio.get("cash", 0)) - int(studio.get("wages_due", 0)))
	label(agenda, _board_cash_line(t("board.vote.after_approval"), int(data.available) - outflow, data.payroll), 14)
	var full_problem: String = model.resolution_problem(row.action, row.target, total, row.destination)
	if not full_problem.is_empty():
		label(agenda, resolution_error(full_problem), 14, ERROR)
	var first: int = model.board_first_installment(row.action, total)
	if first > 0:
		label(agenda, _board_cash_line(t("board.vote.split_amounts") % [cash(first), cash(total - first)],
			int(data.available) - first, data.payroll), 14)
	var actions: Container = adaptive_grid(agenda, 2, 260) if first > 0 else flow(agenda)
	button(actions, t("board.vote.approve"), func() -> void:
		finish_resolution(model.decide_resolution(id, true), t("board.vote.approved")), true, open and full_problem.is_empty())
	if first > 0:
		var first_ok: bool = model.resolution_problem(row.action, row.target, first, row.destination).is_empty()
		button(actions, t("board.vote.approve_installment"), func() -> void:
			finish_resolution(model.stage_resolution(id), t("board.vote.installment_paid")), false, open and first_ok)
	button(actions, t("board.vote.defer"), func() -> void:
		finish_resolution(model.defer_resolution(id), t("board.vote.deferred")), false, not row.has("review_month"))
	button(actions, t("board.vote.reject"), func() -> void:
		finish_resolution(model.decide_resolution(id, false), t("board.vote.rejected")), false, open)


func _render_board_calendar(section: Container) -> void:
	var calendar := card(section)
	heading(calendar, t("board.calendar.title"), 5)
	var conflicts: Dictionary = model.board_release_conflicts()
	if conflicts.is_empty():
		label(calendar, t("board.calendar.empty"), 14, MUTED)
	for month: int in conflicts:
		var titles := PackedStringArray()
		var genres := {}
		var same_genre := false
		for item: Dictionary in conflicts[month]:
			titles.append(t("board.calendar.studio_title") % [item.studio, item.title])
			var genre := int(item.genre)
			if genre >= 0:
				same_genre = same_genre or genres.has(genre)
				genres[genre] = true
		var warning := t("board.calendar.same_genre") if same_genre else ""
		label(calendar, t("board.calendar.launch") % [period(month), ", ".join(titles)] + warning, 14, ERROR)
		for item: Dictionary in conflicts[month]:
			var studio: Dictionary = model.find_studio(item.studio_id)
			if studio.is_empty() or month + 1 > int(bridge.get_month()) + 12:
				continue
			var serial := int(studio.project.serial)
			button(calendar, t("board.calendar.move") % item.studio, func() -> void:
				finish(model.defer_board_release(studio.id, serial, month), t("board.calendar.moved"),
					t("board.calendar.changed")))


func render_reorganization() -> void:
	var form := card(body)
	heading(form, t("merger.title"), 6)
	label(form, t("merger.help"), 14, MUTED)
	var insufficient := label(form, t("merger.insufficient_studios"), 14, MUTED)
	label(form, t("merger.source"))
	var source := picker(form, [], -1)
	source.name = "MergerSource"
	label(form, t("merger.destination"))
	var destination := picker(form, [], -1)
	destination.name = "MergerDestination"
	var preview := label(form, "", 14, MUTED)
	var reviewed := []
	var submit := button(form, "", func() -> void:
		var from_id := str(_choice(source))
		var to_id := str(_choice(destination))
		if reviewed != _merger_terms(from_id, to_id):
			finish(false, "", t("merger.changed"))
			return
		var result: String = model.request_resolution("merge", from_id, 0, to_id)
		if result == "done":
			selected_studio = to_id
		finish_resolution(result, t("merger.completed")), true)
	var update := func() -> void:
		var options := _studio_options(true)
		if merger_source.is_empty() and options.size() >= 2:
			merger_source = options.keys()[0]
			merger_destination = options.keys()[1]
		_choices(source, options, merger_source if merger_source != "" else null)
		_choices(destination, options, merger_destination if merger_destination != "" else null)
		var outgoing: Dictionary = model.find_studio(merger_source)
		var incoming: Dictionary = model.find_studio(merger_destination)
		var problem: String = model.merge_problem(outgoing, incoming)
		insufficient.visible = options.size() < 2
		submit.disabled = model.save_blocked or not problem.is_empty()
		submit.text = t("merger.propose") if model.needs_board("merge") else t("merger.confirm")
		preview.text = resolution_error(problem) if not problem.is_empty() else t("merger.preview") % [outgoing.name, incoming.name, cash(int(outgoing.cash)), int(outgoing.staff), cash(int(outgoing.wages_due))]
		reviewed.assign(_merger_terms(merger_source, merger_destination))
	for selector: OptionButton in [source, destination]:
		selector.item_selected.connect(func(_index: int) -> void:
			if _current(selector):
				merger_source = str(_choice(source))
				merger_destination = str(_choice(destination))
				update.call())
	on_refresh(form, update)


func _merger_terms(from_id: String, to_id: String) -> Array:
	return [_exit_terms(from_id), _exit_terms(to_id), model.needs_board("merge")]
