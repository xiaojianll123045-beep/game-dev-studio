extends RefCounted

# Page numbers follow the desk's existing navigation order.
func topic(d: RefCounted, page: int) -> Array:
	match page:
		0: return [d.t("guide.charter.title"), d.t("guide.charter.help")]
		1: return [d.t("guide.departments.title"), d.t("guide.departments.help")]
		2: return [d.t("guide.subsidiaries.title"), d.t("guide.subsidiaries.help")]
		3: return [d.t("guide.reports.title"), d.t("guide.reports.help")]
		4: return [d.t("guide.divisions.title"), d.t("guide.divisions.help")]
		5: return [d.t("guide.board.title"), d.t("guide.board.help")]
		6: return [d.t("guide.reorganization.title"), d.t("guide.reorganization.help")]
		_: return [d.t("guide.market.title"), d.t("guide.market.help")]


func next_action(model: RefCounted) -> Dictionary:
	var current: Dictionary = {}
	var people: Dictionary = model.staff()
	var best := -1
	for studio: Dictionary in model.state.studios:
		if studio.closed:
			continue
		var rank := 0
		if int(studio.launches) > 0:
			rank = 4
		elif not studio.project.is_empty():
			rank = 3
		elif model.active_lead(studio, people) > 0 and int(studio.mode) > 0:
			rank = 2
		if rank > best:
			current = studio
			best = rank
	if current.is_empty():
		for vote: Dictionary in model.state.resolutions:
			if vote.action == "incorporate":
				return {"step": "vote", "page": 5}
		return {"step": "fund", "page": 2}
	var result := {"step": "assign", "page": 2, "id": current.id}
	if best == 4:
		result.step = "accounts"
		result.page = 3
	elif int(current.wages_due) > 0:
		result.step = "arrears"
	elif model.active_lead(current, people) <= 0 or int(current.mode) == 0:
		result.step = "assign"
	elif not current.project.is_empty():
		if model.can_release(current):
			result.step = "ship"
		elif int(current.project.remaining) > 0 and int(current.staff) < int(model.PROJECTS[current.project.plan].staff):
			result.step = "staff"
		elif int(current.project.remaining) <= 0:
			result.step = "window"
		else:
			result.step = "produce"
	else:
		var problem: String = model.project_problem(current)
		result.step = problem if not problem.is_empty() else "start"
		if problem in ["division_lead", "division_budget"]:
			result.page = 4
	return result


func instruction(d: RefCounted, step: String) -> String:
	match step:
		"fund": return d.t("guide.step.fund")
		"vote": return d.t("guide.step.vote")
		"assign": return d.t("guide.step.assign")
		"start": return d.t("guide.step.start")
		"produce": return d.t("guide.step.produce")
		"window": return d.t("guide.step.window")
		"ship": return d.t("guide.step.ship")
		"accounts": return d.t("guide.step.accounts")
		_: return d.notice_text(step)


func navigate(d: RefCounted, route: Dictionary) -> void:
	if route.has("id"):
		d.selected_studio = route.id
	d._switch_page(int(route.page))


func context(d: RefCounted, parent: Container) -> void:
	if not d.model.state.guide.hints:
		return
	var entry := topic(d, d.page)
	var box := VBoxContainer.new()
	parent.add_child(box)
	var toggle: Button = d.button(box, d.t("guide.page_help"), Callable(), false, true, true)
	var explanation: Label = d.label(box, entry[1], 14, d.MUTED)
	explanation.hide()
	toggle.toggle_mode = true
	toggle.toggled.connect(func(shown: bool) -> void: explanation.visible = shown)


func render(d: RefCounted, parent: Container) -> void:
	var lead: Container = d.card(parent)
	d.heading(lead, d.t("guide.title"), 7)
	var title: Label = d.label(lead, "", 16, d.ACCENT)
	var body: Label = d.label(lead, "")
	var update := func() -> void:
		var route := next_action(d.model)
		var studio: Dictionary = d.model.find_studio(route.get("id", ""))
		var where: String = str(studio.name) if not studio.is_empty() else d.t("guide.hq")
		title.text = d.t("guide.next_step") % where
		body.text = instruction(d, route.step)
	d.on_refresh(lead, update)
	update.call()
	var actions: Container = d.flow(lead)
	d.button(actions, d.t("guide.navigate"), func() -> void: navigate(d, next_action(d.model)), true, true, true)
	var hints: bool = d.model.state.guide.hints
	d.button(actions, d.t("guide.hide_hints") if hints else d.t("guide.show_hints"), func() -> void:
		d.model.state.guide.hints = not hints
		d.model.persist()
		d.render(), false, not d.model.save_blocked)
	var book: Container = d.card(parent)
	d.heading(book, d.t("guide.topics"), 1)
	var grid: Container = d.adaptive_grid(book, 2, 300)
	for page: int in [0, 2, 7, 3, 1, 4, 5, 6]:
		var entry := topic(d, page)
		var box: Container = d.card(grid)
		var toggle: Button = d.button(box, entry[0], Callable(), false, true, true)
		var details := VBoxContainer.new()
		box.add_child(details)
		details.hide()
		d.label(details, entry[1], 14)
		d.button(details, d.t("guide.open_page"), d._switch_page.bind(page), false, true, true)
		toggle.toggle_mode = true
		toggle.toggled.connect(func(shown: bool) -> void: details.visible = shown)
