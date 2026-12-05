extends RefCounted

const DEPARTMENTS := ["technical", "quality", "personnel", "publishing"]
const STRUCTURES := ["studio", "functional", "divisional", "group"]
var DEPARTMENT_DEFAULTS: Array[int] = []
var MAX_STUDIOS: int
var MAX_DIVISIONS: int
var MAX_SUBSIDIARY_STAFF: int
var MAX_RESOLUTIONS: int
var INCORPORATION_FEE: int
var SALARY_AND_RENT_PER_EMPLOYEE: int
var PROJECTS: Dictionary

var _balance: Dictionary
var bridge: RefCounted
var state: Dictionary
var save_error: String = ""
var save_blocked: bool = false
var _save_codec: RefCounted
var _settling_month := -1
var _management: RefCounted
var _locale: RefCounted


func _init(host: Object = null) -> void:
	var folder: String = get_script().resource_path.get_base_dir()
	bridge = load(folder.path_join("host_adapter.gd")).new(host)
	var package_root := folder.get_base_dir().get_base_dir()
	_balance = load(folder.path_join("balance_config.gd")).read(package_root.path_join("balance.json"))
	MAX_STUDIOS = _balance.limits.studios
	MAX_DIVISIONS = _balance.limits.divisions
	MAX_SUBSIDIARY_STAFF = _balance.limits.subsidiary_staff
	MAX_RESOLUTIONS = _balance.limits.resolutions
	INCORPORATION_FEE = _balance.incorporation_fee
	SALARY_AND_RENT_PER_EMPLOYEE = _balance.monthly_cost_per_employee
	PROJECTS = _balance.projects
	for job: String in DEPARTMENTS:
		DEPARTMENT_DEFAULTS.append(_balance.department_budgets[job])
	_management = load(folder.path_join("management_profile.gd")).new()
	reset()


func reset() -> void:
	if save_blocked or not save_error.is_empty():
		return
	if _save_codec == null:
		var folder: String = get_script().resource_path.get_base_dir()
		_save_codec = load(folder.path_join("group_save.gd")).new()
	state = _save_defaults()


func _save_defaults() -> Dictionary:
	var defaults := {"schema": _save_codec.SCHEMA, "last_month": maxi(0, bridge.get_month()),
		"guide": {"seen": false, "hints": true}, "next_studio": 1, "structure": "studio",
		"authority": _balance.structures.studio.authority, "reserve": _balance.structures.studio.reserve,
		"payout": _balance.payout_percent, "department_work": [],
		"departments": {}, "studios": [], "reports": [], "holdings": {},
		"divisions": {}, "next_division": 1, "board_enabled": false, "board_threshold": _balance.board_threshold,
		"resolutions": [], "next_resolution": 1, "board_history": [], "reorganizations": []}
	for index in DEPARTMENTS.size():
		defaults.departments[DEPARTMENTS[index]] = {"lead": 0, "deputy": 0, "budget": DEPARTMENT_DEFAULTS[index], "mode": 0, "spent": 0}
	return defaults


func restore(raw: String) -> void:
	# Only an explicit slot load starts a new session; never write or replay actions here.
	var defaults := _save_defaults()
	var loaded: Dictionary = {"state": defaults} if raw.is_empty() else _save_codec.decode(raw, defaults, self)
	save_error = loaded.get("error", "")
	save_blocked = not save_error.is_empty()
	state = loaded.get("state", defaults)


func persist() -> bool:
	if save_blocked:
		return false
	if _settling_month >= 0:
		return true
	var checked: Dictionary = _save_codec.validate(state.duplicate(true), _save_defaults(), self)
	if checked.has("state") and bridge.gameplay_slot_set("company_governance", JSON.stringify(checked.state, "", true, true)):
		save_error = ""
		return true
	# The transfer or gameplay action already happened. Keep all live dictionaries for a write-only retry.
	save_error = "write_failed"
	return false


func can_mutate() -> bool:
	return not save_blocked and save_error.is_empty()


func select_structure(structure: String) -> void:
	if not can_mutate():
		return
	if structure not in STRUCTURES:
		return
	state.structure = structure
	state.authority = _balance.structures[structure].authority
	state.reserve = _balance.structures[structure].reserve
	persist()


func configure_charter(cap: int, reserve_months: int, payout_percent: int) -> void:
	if not can_mutate():
		return
	state.authority = clampi(cap, 0, 10000000)
	state.reserve = clampi(reserve_months, 1, 12)
	state.payout = clampi(payout_percent, 0, 100)
	persist()


func staff() -> Dictionary:
	var people: Dictionary = {}
	for employee: Dictionary in bridge.corporate_employees():
		people[int(employee.id)] = str(employee.get("display_name", employee.name))
	return people


func active_lead(entry: Dictionary, people: Dictionary) -> int:
	for candidate: int in [int(entry.lead), int(entry.deputy)]:
		if candidate > 0 and people.has(candidate):
			return candidate
	return 0


func manager_profile(employee_id: int, purpose: String = "studio") -> Dictionary:
	if employee_id <= 0:
		return {}
	return _management.for_role(bridge.corporate_employee_profile(employee_id), purpose)


func studio_management_profile(studio: Dictionary, people: Dictionary) -> Dictionary:
	return _management.studio_month(self, studio, people)


func project_publishing_factor(project: Dictionary) -> float:
	return _management.project_publishing_factor(project)


func managers(exclude: Dictionary = {}) -> Dictionary:
	var used: Dictionary = {}
	for entry: Dictionary in state.departments.values() + state.studios + state.divisions.values():
		if is_same(entry, exclude) or entry.get("closed", false):
			continue
		for id: int in [int(entry.lead), int(entry.deputy)]:
			if id > 0:
				used[id] = true
	return used


func _valid_appointments(entry: Dictionary, lead: int, deputy: int) -> bool:
	var people := staff()
	var used := managers(entry)
	return (lead == 0 or (people.has(lead) and not used.has(lead) and lead != deputy)) and \
		(deputy == 0 or (people.has(deputy) and not used.has(deputy)))


func configure_department(job: String, lead: int, deputy: int, budget: int, mode: int) -> bool:
	if not can_mutate():
		return false
	if not state.departments.has(job):
		return false
	var entry: Dictionary = state.departments[job]
	if not _valid_appointments(entry, lead, deputy):
		return false
	entry.merge({"lead": lead, "deputy": deputy, "budget": clampi(budget, 0, 10000000), "mode": clampi(mode, 0, 2)}, true)
	persist()
	return true


func available_budget(job: String) -> int:
	var entry: Dictionary = state.departments[job]
	return mini(int(entry.budget) - int(entry.spent), bridge.corporate_cash_available())


func budget_quote(job: String) -> Dictionary:
	return bridge.corporate_quote(job) if job in DEPARTMENTS else {}


func execute_department(job: String, expected_cost: int, expected_subject: String) -> bool:
	if not can_mutate():
		return false
	if not state.departments.has(job):
		return false
	var entry: Dictionary = state.departments[job]
	var quote := budget_quote(job)
	if quote.is_empty() or int(quote.cost) != expected_cost or quote.subject != expected_subject or \
			active_lead(entry, staff()) == 0 or int(entry.mode) == 0 or expected_cost > available_budget(job):
		return false
	if not bridge.corporate_execute(job, expected_cost):
		return false
	bridge.corporate_award("ACH_CORP_DELEGATE")
	if int(entry.lead) > 0 and int(entry.deputy) > 0 and active_lead(entry, staff()) == int(entry.deputy):
		bridge.corporate_award("ACH_CORP_DEPUTY")
	entry.spent = int(entry.spent) + expected_cost
	state.department_work.append({"job": job, "subject": expected_subject, "display_subject": quote.get("display_subject", expected_subject), "cost": expected_cost})
	persist()
	return true


func division_remaining(division: Dictionary) -> int:
	return maxi(0, int(division.budget) - int(division.spent))


func configure_division(id: String, division_name: String, lead: int, deputy: int, budget: int) -> bool:
	if not can_mutate():
		return false
	var entry: Dictionary = state.divisions.get(id, {})
	var clean_name := division_name.strip_edges()
	if clean_name.is_empty() or clean_name.length() > 36 or budget < 0 or budget > 10000000:
		return false
	if (id.is_empty() and state.divisions.size() >= MAX_DIVISIONS) or (not id.is_empty() and entry.is_empty()):
		return false
	for existing: Dictionary in state.divisions.values():
		if not is_same(entry, existing) and clean_name.nocasecmp_to(str(existing.name)) == 0:
			return false
	if not _valid_appointments(entry, lead, deputy):
		return false
	if id.is_empty():
		id = str(int(state.next_division))
		state.next_division = int(state.next_division) + 1
		entry.spent = 0
		state.divisions[id] = entry
	entry.merge({"name": clean_name, "lead": lead, "deputy": deputy, "budget": budget}, true)
	persist()
	return true


func assign_division(studio_id: String, division_id: String) -> bool:
	if not can_mutate():
		return false
	var studio := find_studio(studio_id)
	if studio.is_empty() or studio.closed or (not division_id.is_empty() and not state.divisions.has(division_id)):
		return false
	studio.division = division_id
	persist()
	return true


func remove_division(id: String) -> bool:
	if not can_mutate():
		return false
	if not state.divisions.has(id):
		return false
	for studio: Dictionary in state.studios:
		if not studio.closed and studio.get("division", "") == id:
			return false
	if int(state.divisions[id].spent) > 0:
		return false
	state.divisions.erase(id)
	persist()
	return true


func configure_board(enabled: bool, threshold: int) -> bool:
	if not can_mutate():
		return false
	settle_board_deadlines(bridge.get_month())
	if not can_mutate():
		return false
	if not enabled and not state.resolutions.is_empty():
		return false
	state.board_enabled = enabled
	state.board_threshold = clampi(threshold, 1, 50000000)
	persist()
	return true


func needs_board(action: String, amount: int = 0) -> bool:
	return state.board_enabled and (action in ["liquidate", "merge"] or amount >= int(state.board_threshold))


func resolution_problem(action: String, target: String, amount: int, destination: String) -> String:
	match action:
		"incorporate":
			return _incorporation_problem(target, amount)
		"capital", "liquidate":
			var studio := find_studio(target)
			if studio.is_empty() or studio.closed:
				return "closed"
			if action == "capital" and (amount < 1 or amount > bridge.corporate_cash_available()):
				return "hq_cash"
			return ""
		"holding":
			for company: Dictionary in bridge.corporate_holdings():
				if company.name == target:
					return "" if amount > 0 and amount <= bridge.corporate_cash_available() else "hq_cash"
			return "control"
		"merge":
			return merge_problem(find_studio(target), find_studio(destination))
	return "invalid"


func request_resolution(action: String, target: String, amount: int = 0, destination: String = "") -> String:
	if not can_mutate():
		return save_error
	settle_board_deadlines(bridge.get_month())
	if not can_mutate():
		return save_error
	if action == "incorporate":
		target = target.strip_edges()
	var problem := resolution_problem(action, target, amount, destination)
	if problem == "hq_cash" and needs_board(action, amount):
		var first := board_first_installment(action, amount)
		if first > 0:
			problem = resolution_problem(action, target, first, destination)
	if not problem.is_empty():
		return problem
	for resolution: Dictionary in state.resolutions:
		if resolution.action == action and str(resolution.target).nocasecmp_to(target) == 0:
			return "duplicate"
	if not needs_board(action, amount):
		return "done" if _execute_resolution(action, target, amount, destination) else "transfer"
	if state.resolutions.size() >= MAX_RESOLUTIONS:
		return "queue_full"
	state.resolutions.append({"id": int(state.next_resolution), "action": action, "target": target,
		"amount": amount, "destination": destination, "submitted": bridge.get_month()})
	state.next_resolution = int(state.next_resolution) + 1
	persist()
	return "pending"


func find_resolution(id: int) -> Dictionary:
	for resolution: Dictionary in state.resolutions:
		if int(resolution.id) == id:
			return resolution
	return {}


func decide_resolution(id: int, approve: bool) -> String:
	if not can_mutate():
		return save_error
	var row := find_resolution(id)
	if row.is_empty() or row.has("paid"):
		return "invalid"
	var wait := board_review_problem(row)
	if not wait.is_empty():
		return wait
	return _finish_board_vote(row, "approved" if approve else "rejected", approve)


func _execute_resolution(action: String, target: String, amount: int, destination: String) -> bool:
	match action:
		"incorporate": return _incorporate(target, amount)
		"capital": return _move_cash(target, amount)
		"holding": return _fund_holding(target, amount)
		"liquidate": return _liquidate(find_studio(target))
		"merge": return _merge_studios(find_studio(target), find_studio(destination))
	return false


func board_first_installment(action: String, amount: int) -> int:
	if action not in ["incorporate", "capital", "holding"] or amount < 2:
		return 0
	var first := floori(amount / 2.0)
	if action == "incorporate":
		first = maxi(120000, first)
	return first if first < amount else 0


func board_review_problem(row: Dictionary) -> String:
	var now: int = bridge.get_month()
	if row.has("paid") and now > int(row.review_month):
		return "expired"
	if now < int(row.get("review_month", -1)):
		return "too_early"
	return ""


func defer_resolution(id: int) -> String:
	if not can_mutate():
		return save_error
	var row := find_resolution(id)
	if row.is_empty() or row.has("paid"):
		return "invalid"
	if row.has("review_month"):
		return "already_deferred"
	row.review_month = int(bridge.get_month()) + 1
	persist()
	return "done"


func stage_resolution(id: int) -> String:
	if not can_mutate():
		return save_error
	var row := find_resolution(id)
	if row.is_empty() or row.has("paid"):
		return "invalid"
	var wait := board_review_problem(row)
	if not wait.is_empty():
		return wait
	var first := board_first_installment(row.action, int(row.amount))
	if first == 0:
		return "cannot_split"
	var problem := resolution_problem(row.action, row.target, first, row.destination)
	if not problem.is_empty():
		return problem
	var staged := row.duplicate()
	staged.paid = first
	staged.paid_month = int(bridge.get_month())
	staged.review_month = staged.paid_month + 1
	# Incorporation creates this ID. A later studio with the same name cannot claim the balance.
	staged.payee = str(int(state.next_studio)) if row.action == "incorporate" else row.target
	var index: int = state.resolutions.find(row)
	state.resolutions[index] = staged
	# Each underlying transfer persists the model. Its save must already include the payment marker.
	if not _execute_resolution(row.action, row.target, first, row.destination):
		state.resolutions[index] = row
		return "transfer"
	return "done"


func installment_problem(row: Dictionary) -> String:
	if not row.has("paid"):
		return "invalid"
	var action := "holding" if row.action == "holding" else "capital"
	return resolution_problem(action, row.payee, int(row.amount) - int(row.paid), "")


func review_installment(id: int, pay: bool) -> String:
	if not can_mutate():
		return save_error
	var row := find_resolution(id)
	if row.is_empty() or not row.has("paid"):
		return "invalid"
	var wait := board_review_problem(row)
	if wait == "expired":
		settle_board_deadlines(bridge.get_month())
	if not wait.is_empty():
		return wait
	return _finish_board_vote(row, "completed" if pay else "cancelled", pay)


func _archive_board_vote(row: Dictionary, outcome: String, month: int) -> void:
	var record := row.duplicate()
	record.outcome = outcome
	record.approved = outcome in ["approved", "completed"]
	record.decided = month
	if outcome == "completed":
		record.paid = int(row.amount)
	state.resolutions.erase(row)
	state.board_history.push_front(record)
	if state.board_history.size() > 12:
		state.board_history.resize(12)


func _finish_board_vote(row: Dictionary, outcome: String, execute: bool) -> String:
	var action: String = row.action
	var target: String = row.target
	var amount := int(row.amount)
	if row.has("paid"):
		action = "holding" if action == "holding" else "capital"
		target = row.payee
		amount -= int(row.paid)
	if execute:
		var problem := resolution_problem(action, target, amount, row.destination)
		if not problem.is_empty():
			return problem
	var index: int = state.resolutions.find(row)
	var previous_history: Array = state.board_history.duplicate()
	_archive_board_vote(row, outcome, bridge.get_month())
	if execute:
		if not _execute_resolution(action, target, amount, row.destination):
			state.board_history = previous_history
			state.resolutions.insert(index, row)
			return "transfer"
	else:
		persist()
	return "done"


func settle_board_deadlines(month: int) -> void:
	if not can_mutate():
		return
	var changed := false
	for row: Dictionary in state.resolutions.duplicate():
		if row.has("paid") and month > int(row.review_month):
			_archive_board_vote(row, "expired", int(row.review_month) + 1)
			changed = true
	if changed:
		persist()


func board_cash_preview(outflow: int) -> Dictionary:
	var available: int = bridge.corporate_cash_available()
	var monthly: int = bridge.corporate_hq_payroll()
	return {"available": available, "after": available - outflow, "payroll": monthly}


func incorporation_preview(capital: int) -> Dictionary:
	var preview := board_cash_preview(capital)
	var operating_cash := capital - INCORPORATION_FEE
	var overhead := payroll({"staff": 3})
	var first_project := int(PROJECTS.indie.cost)
	preview.merge({"fee": INCORPORATION_FEE, "operating_cash": operating_cash, "overhead": overhead,
		"reserve": overhead * int(state.reserve), "project_cost": first_project,
		"project_gap": maxi(0, overhead * int(state.reserve) + first_project - operating_cash)})
	return preview


func board_release_conflicts() -> Dictionary:
	var calendar := {}
	var month: int = bridge.get_month()
	for item: Dictionary in release_calendar():
		var slot := int(item.month)
		if slot < month:
			continue
		if not calendar.has(slot):
			calendar[slot] = []
		calendar[slot].append(item)
	var conflicts := {}
	var months := calendar.keys()
	months.sort()
	for slot: int in months:
		if calendar[slot].size() > 1:
			conflicts[slot] = calendar[slot]
	return conflicts


func defer_board_release(studio_id: String, serial: int, expected_month: int) -> bool:
	var studio := find_studio(studio_id)
	if studio.is_empty() or studio.closed or int(studio.project.get("serial", -1)) != serial:
		return false
	for item: Dictionary in board_release_conflicts().get(expected_month, []):
		if item.studio_id == studio_id:
			return schedule(studio, expected_month + 1)
	return false


func _incorporation_problem(company_name: String, capital: int) -> String:
	var clean_name := company_name.strip_edges()
	if clean_name.is_empty() or clean_name.length() > 44 or capital < 120000 or capital > 50000000 or \
			capital < INCORPORATION_FEE or not clean_name.is_valid_filename():
		return "name_or_capital"
	var active := 0
	for studio: Dictionary in state.studios:
		if studio.closed:
			continue
		active += 1
		if str(studio.name).nocasecmp_to(clean_name) == 0:
			return "name_or_capital"
	for company: Dictionary in bridge.corporate_holdings():
		if str(company.name).nocasecmp_to(clean_name) == 0:
			return "name_or_capital"
	if active >= MAX_STUDIOS:
		return "studio_limit"
	return "" if capital <= bridge.corporate_cash_available() else "hq_cash"


func add_studio(company_name: String, capital: int) -> bool:
	return request_resolution("incorporate", company_name, capital) in ["done", "pending"]


func _incorporate(clean_name: String, capital: int) -> bool:
	if bridge.corporate_transfer(capital, clean_name, "invest") != capital:
		return false
	var active := 0
	for studio: Dictionary in state.studios:
		if not studio.closed:
			active += 1
	state.studios.append({"id": "%d" % int(state.next_studio), "name": clean_name, "cash": capital - INCORPORATION_FEE,
		"capital": capital, "dividends": 0, "lead": 0, "deputy": 0, "staff": 3, "plan": "indie",
		"mode": 0, "release_review": true, "closed": false, "division": "", "project": {}, "releases": [],
		"fans": 0, "profit": -INCORPORATION_FEE, "wages_due": 0, "quarter_profit": -INCORPORATION_FEE,
		"unpaid_at_closure": 0, "launches": 0, "pending_expenses": INCORPORATION_FEE})
	state.next_studio = int(state.next_studio) + 1
	bridge.corporate_award("ACH_CORP_INCORPORATE")
	if active + 1 >= 3:
		bridge.corporate_award("ACH_CORP_PORTFOLIO")
	persist()
	return true


func find_studio(id: String) -> Dictionary:
	for studio: Dictionary in state.studios:
		if studio.id == id:
			return studio
	return {}


func configure_studio(id: String, lead: int, deputy: int, headcount: int, plan: String, mode: int, release_review: bool) -> bool:
	if not can_mutate():
		return false
	var studio := find_studio(id)
	if studio.is_empty() or studio.closed or not PROJECTS.has(plan) or not _valid_appointments(studio, lead, deputy):
		return false
	studio.merge({"lead": lead, "deputy": deputy, "staff": clampi(headcount, 1, MAX_SUBSIDIARY_STAFF), "plan": plan,
		"mode": clampi(mode, 0, 2), "release_review": release_review}, true)
	persist()
	return true


func move_cash(id: String, amount: int) -> bool:
	return request_resolution("capital", id, amount) in ["done", "pending"]


func _move_cash(id: String, amount: int) -> bool:
	var studio := find_studio(id)
	if studio.is_empty() or studio.closed or amount < 1 or bridge.corporate_transfer(amount, studio.name, "invest") != amount:
		return false
	studio.cash = int(studio.cash) + amount
	studio.capital = int(studio.capital) + amount
	var had_arrears := int(studio.wages_due) > 0
	_settle_wages(studio)
	if had_arrears and int(studio.wages_due) == 0:
		studio.recovered = true
	persist()
	return true


func fund_holding(company: String, amount: int) -> bool:
	return request_resolution("holding", company, amount) in ["done", "pending"]


func _fund_holding(company: String, amount: int) -> bool:
	if bridge.corporate_transfer(amount, company, "fund") != amount:
		return false
	state.holdings[company] = int(state.holdings.get(company, 0)) + amount
	bridge.corporate_award("ACH_CORP_CONTROL")
	persist()
	return true


func payroll(studio: Dictionary) -> int:
	return int(studio.staff) * SALARY_AND_RENT_PER_EMPLOYEE


func reserve(studio: Dictionary) -> int:
	return payroll(studio) * int(state.reserve) + int(studio.wages_due)


func _settle_wages(studio: Dictionary) -> void:
	var paid := mini(int(studio.cash), int(studio.wages_due))
	studio.cash = int(studio.cash) - paid
	studio.wages_due = int(studio.wages_due) - paid


func project_problem(studio: Dictionary) -> String:
	var plan: Dictionary = PROJECTS[studio.plan]
	if int(studio.staff) < int(plan.staff):
		return "staff"
	if int(studio.cash) < reserve(studio) + int(plan.cost):
		return "cash"
	var division: Dictionary = state.divisions.get(studio.get("division", ""), {})
	if not division.is_empty():
		if active_lead(division, staff()) == 0:
			return "division_lead"
		if int(plan.cost) > division_remaining(division):
			return "division_budget"
	return ""


func start_project(studio: Dictionary) -> bool:
	if not can_mutate():
		return false
	if studio.is_empty() or studio.closed or not studio.project.is_empty() or int(studio.mode) == 0 or \
			active_lead(studio, staff()) == 0 or not project_problem(studio).is_empty():
		return false
	var plan: Dictionary = PROJECTS[studio.plan]
	var cost := int(plan.cost)
	var project := {"plan": studio.plan, "remaining": int(plan.months),
		"serial": int(studio.launches) + 1, "quality": 0, "staff_months": 0}
	if not _prepare_title(studio, project):
		return false
	var division: Dictionary = state.divisions.get(studio.get("division", ""), {})
	if not division.is_empty():
		division.spent = int(division.spent) + cost
	studio.cash = int(studio.cash) - cost
	studio.quarter_profit = int(studio.quarter_profit) - cost
	studio.profit = int(studio.profit) - cost
	studio.pending_expenses = int(studio.get("pending_expenses", 0)) + cost
	studio.project = project
	persist()
	return true


func available_genres() -> Array:
	return bridge.corporate_genres()


func set_next_genre(studio: Dictionary, genre: int) -> bool:
	if not can_mutate():
		return false
	if studio.is_empty() or studio.closed:
		return false
	for entry: Dictionary in available_genres():
		if int(entry.id) == genre:
			studio.next_genre = genre
			persist()
			return true
	return false


func _prepare_title(studio: Dictionary, project: Dictionary) -> bool:
	if project.has_all(["title_zh", "title_en", "theme", "genre"]):
		return true
	var seed := hash("%s/%s" % [studio.id, project.serial]) & 0x7fffffff
	var names: Dictionary = bridge.corporate_game_title(seed)
	if not names.has_all(["zh", "en", "theme"]):
		return false
	var genres := available_genres()
	for code in names:
		if code != "theme" and names[code] is String and not names[code].strip_edges().is_empty():
			project.get_or_add("title_" + str(code), names[code])
	project.merge({"theme": int(names.theme),
		"genre": int(studio.get("next_genre", genres[0].id if not genres.is_empty() else 0))})
	return true


func get_locale() -> RefCounted:
	if _locale == null:
		var lib: String = get_script().resource_path.get_base_dir()
		var folder := lib.get_base_dir().get_base_dir()
		_locale = load(lib.path_join("group_locale.gd")).new(folder, Callable(bridge, "get_lang"))
	return _locale


func title_of(game: Dictionary) -> String:
	var language := str(bridge.get_lang())
	var priority := ["zh", "en"] if language in ["zh", "zh_TW", "lzh"] else ["en", "zh"]
	if language not in priority: priority.push_front(language)
	for code: String in priority:
		var title: Variant = game.get("title_" + code)
		if title is String and not title.strip_edges().is_empty(): return title
	return get_locale().text("work.fallback_title") % int(game.serial)


func release_calendar() -> Array:
	var rows: Array = bridge.corporate_hq_calendar()
	var now: int = bridge.get_month()
	for studio: Dictionary in state.studios:
		var project: Dictionary = studio.project
		if studio.closed or project.is_empty():
			continue
		rows.append({"studio_id": studio.id, "studio": studio.name, "title": title_of(project), "genre": int(project.get("genre", -1)),
			"month": maxi(now + maxi(0, int(project.remaining)), int(project.get("ship_after", 0)))})
	return rows


func schedule(studio: Dictionary, month: int) -> bool:
	if not can_mutate():
		return false
	var now: int = bridge.get_month()
	if now < 0 or studio.is_empty() or studio.closed or studio.project.is_empty() or month < now or month > now + 12:
		return false
	studio.project.ship_after = month
	persist()
	return true


func can_release(studio: Dictionary) -> bool:
	var month: int = _settling_month if _settling_month >= 0 else bridge.get_month()
	return not studio.is_empty() and not studio.closed and not studio.project.is_empty() and int(studio.wages_due) == 0 and \
		int(studio.project.remaining) <= 0 and int(studio.project.get("ship_after", 0)) <= month


func market_catalog(since: int) -> Array[Dictionary]:
	var rows: Array[Dictionary] = []
	for studio: Dictionary in state.studios:
		for game: Dictionary in studio.releases:
			if int(game.month) < since:
				break
			if since >= 0 and (not game.has("market_id") or not game.get("selling", false)):
				continue
			rows.append({"key": game.get("market_id", ""), "month": int(game.month), "genre": int(game.get("genre", -1)),
				"title": title_of(game), "brand": studio.name, "sales": int(game.sales), "score": int(game.score), "subsidiary": true})
	return rows


func release(studio: Dictionary, month: int, book_now: bool = true) -> bool:
	if not can_mutate():
		return false
	var expected_month: int = _settling_month if _settling_month >= 0 else bridge.get_month()
	if not can_release(studio) or month != expected_month:
		return false
	var project: Dictionary = studio.project
	if not bridge.supports(&"corporate_sales_receipt") or not _prepare_title(studio, project):
		return false
	var plan: Dictionary = PROJECTS[project.plan]
	var quality := float(project.quality) / maxf(1.0, float(project.staff_months))
	var seed := hash("%s:%s" % [studio.id, project.serial]) & 0x7fffffff
	var market: Dictionary = _balance.release
	var score := clampi(roundi(float(market.base_score) + quality * float(market.quality_points)) + seed % 21 - 9, 30, 96)
	var demand := (float(market.base_demand) + float(studio.fans) * float(market.fans_weight) + float(plan.cost) / float(market.cost_divisor)) \
		* pow(score / float(market.reference_score), float(market.score_exponent))
	var scale := float(plan.scale)
	demand *= project_publishing_factor(project) * float(bridge.corporate_demand_factor(project.genre, project.theme, plan.price, score, scale, month))
	if demand <= 0.0:
		return false
	var game := {"market_id": project.get("market_id", "%s/%d" % [studio.id, int(project.serial)]), "serial": int(project.serial), "plan": project.plan,
		"genre": int(project.genre), "score": score,
		"sales": 0, "revenue": 0, "month": month, "demand": clampf(demand, 1, 100000000), "price": int(plan.price), "selling": true}
	for key in project:
		if str(key).begins_with("title_") and project[key] is String and not project[key].strip_edges().is_empty():
			game[key] = project[key]
	studio.launches = int(project.serial)
	studio.releases.push_front(game)
	studio.project = {}
	if book_now:
		_book_receipt(studio, game, month)
	if month == bridge.get_month():
		bridge.corporate_release_news(title_of(game), studio.name, score)
	bridge.corporate_award("ACH_CORP_FIRST_RELEASE")
	if studio.get("recovered", false):
		bridge.corporate_award("ACH_CORP_TURNAROUND")
	persist()
	return true


func _book_receipt(owner: Dictionary, game: Dictionary, month: int) -> void:
	if not game.get("selling", false) or int(game.get("last_month", -1)) >= month:
		return
	var receipt: Dictionary = bridge.corporate_sales_receipt(game, month)
	if receipt.is_empty():
		game.selling = false
		return
	var sales := int(receipt.units)
	var revenue := int(receipt.net)
	owner.fans = int(owner.fans) + floori((int(game.sales) + sales) / 11.0) - floori(int(game.sales) / 11.0)
	game.sales = int(game.sales) + sales
	game.revenue = int(game.revenue) + revenue
	game.last_receipt = receipt
	game.last_month = month
	owner.cash = int(owner.cash) + revenue
	owner.profit = int(owner.profit) + revenue
	owner.pending_income = int(owner.get("pending_income", 0)) + revenue
	owner.quarter_profit = int(owner.quarter_profit) + revenue
	_settle_wages(owner)


func _catalog_owner(brand: Dictionary) -> Dictionary:
	var owner := brand
	var visited := {}
	while owner.has("merged_into"):
		if visited.has(owner.id):
			return {}
		visited[owner.id] = true
		owner = find_studio(owner.merged_into)
	return owner


func _settle_market(month: int) -> void:
	for brand: Dictionary in state.studios:
		var owner := _catalog_owner(brand)
		for game: Dictionary in brand.releases:
			if not game.get("selling", false):
				continue
			if owner.is_empty() or owner.closed:
				game.selling = false
			else:
				_book_receipt(owner, game, month)


func distributable(studio: Dictionary) -> int:
	return maxi(0, mini(int(studio.cash) - reserve(studio), int(studio.profit) - int(studio.dividends)))


func dividends(studio: Dictionary, amount: int) -> bool:
	if not can_mutate():
		return false
	if studio.is_empty() or studio.closed or amount < 1 or amount > distributable(studio) or \
			bridge.corporate_transfer(amount, studio.name, "dividend") != amount:
		return false
	studio.cash = int(studio.cash) - amount
	studio.dividends = int(studio.dividends) + amount
	bridge.corporate_award("ACH_CORP_DIVIDEND")
	studio.pending_dividend = int(studio.get("pending_dividend", 0)) + amount
	persist()
	return true


func liquidate(studio: Dictionary) -> bool:
	return not studio.is_empty() and request_resolution("liquidate", studio.id) in ["done", "pending"]


func _liquidate(studio: Dictionary) -> bool:
	if studio.is_empty() or studio.closed:
		return false
	var recovery := maxi(0, int(studio.cash) - int(studio.wages_due))
	if recovery > 0 and bridge.corporate_transfer(recovery, studio.name, "recovery") != recovery:
		return false
	_settle_wages(studio)
	studio.unpaid_at_closure = studio.wages_due
	studio.cash = 0
	studio.closed = true
	for brand: Dictionary in state.studios:
		var owner := _catalog_owner(brand)
		if is_same(owner, studio):
			for game: Dictionary in brand.releases:
				if game.has("selling"):
					game.selling = false
	studio.project = {}
	persist()
	return true


func merge_problem(source: Dictionary, destination: Dictionary) -> String:
	if source.is_empty() or destination.is_empty() or source.closed or destination.closed or source.id == destination.id:
		return "closed"
	if int(source.staff) + int(destination.staff) > MAX_SUBSIDIARY_STAFF:
		return "merger_staff"
	if not source.project.is_empty() and not destination.project.is_empty():
		return "merger_projects"
	return ""


func _merge_studios(source: Dictionary, destination: Dictionary) -> bool:
	if not merge_problem(source, destination).is_empty():
		return false
	state.reorganizations.append({"source": source.name, "destination": destination.name,
		"cash": int(source.cash), "staff": int(source.staff), "arrears": int(source.wages_due)})
	var destination_had_arrears := int(destination.wages_due) > 0
	# Transfer balance-sheet items and earnings. Pending reporting entries stay with the studio that booked them.
	for field: String in ["cash", "wages_due", "staff", "capital", "profit", "quarter_profit", "dividends", "fans"]:
		destination[field] = int(destination[field]) + int(source[field])
		source[field] = 0
	if not source.project.is_empty():
		destination.project = source.project
		if not destination.project.has("market_id"):
			destination.project.market_id = "%s/%d" % [source.id, int(source.project.serial)]
		destination.project.serial = int(destination.launches) + 1
		source.project = {}
	_settle_wages(destination)
	if destination_had_arrears and int(destination.wages_due) == 0:
		destination.recovered = true
	source.closed = true
	source.merged_into = destination.id
	persist()
	return true


func notice(studio: Dictionary, people: Dictionary) -> String:
	if studio.is_empty() or studio.closed:
		return ""
	if int(studio.wages_due) > 0:
		return "arrears"
	if active_lead(studio, people) == 0 and int(studio.mode) > 0:
		return "lead"
	if not studio.project.is_empty() and int(studio.mode) > 0 and int(studio.project.remaining) > 0 and \
			int(studio.staff) < int(PROJECTS[studio.project.plan].staff):
		return "staff"
	if can_release(studio) and (studio.release_review or int(studio.mode) != 2):
		return "release"
	if studio.project.is_empty() and int(studio.mode) > 0:
		var problem := project_problem(studio)
		if not problem.is_empty():
			return problem
		if int(studio.mode) == 1 or int(PROJECTS[studio.plan].cost) > int(state.authority):
			return "approval"
	return ""


func _operate_studio(studio: Dictionary, month: int, people: Dictionary) -> void:
	var overhead := payroll(studio)
	studio.wages_due = int(studio.wages_due) + overhead
	studio.profit = int(studio.profit) - overhead
	studio.quarter_profit = int(studio.quarter_profit) - overhead
	studio.pending_expenses = int(studio.get("pending_expenses", 0)) + overhead
	_settle_wages(studio)
	if int(studio.wages_due) == 0 and active_lead(studio, people) > 0 and int(studio.mode) != 0:
		if not studio.project.is_empty():
			var project: Dictionary = studio.project
			var needed := int(PROJECTS[project.plan].staff)
			if int(project.remaining) > 0 and int(studio.staff) >= needed:
				project.remaining = int(project.remaining) - 1
				_management.record_month(project, float(studio.staff) / needed, studio_management_profile(studio, people))
			if int(studio.mode) == 2 and not studio.release_review:
				release(studio, month, false)
		elif int(studio.mode) == 2 and int(PROJECTS[studio.plan].cost) <= int(state.authority):
			start_project(studio)


func _quarter_payout(studio: Dictionary, month: int) -> void:
	if month % 3 == 0:
		var amount := mini(distributable(studio), int(maxi(0, int(studio.quarter_profit)) * int(state.payout) / 100.0))
		if amount > 0:
			dividends(studio, amount)
		studio.quarter_profit = 0


func close_month(month: int) -> void:
	if save_blocked or _settling_month >= 0 or month < 0 or month != bridge.get_month() or month <= int(state.last_month):
		return
	if not save_error.is_empty() and not persist():
		return
	# Old slots may have no starting month. An unseen period predating activation has no books.
	var first := int(state.last_month) + 1 if int(state.last_month) >= 0 else month
	for closing in range(first, month + 1):
		_settling_month = closing
		_settle_one_month(closing, closing == month)
		state.last_month = closing
		_settling_month = -1
	persist()


func _settle_one_month(month: int, current: bool) -> void:
	settle_board_deadlines(month)
	var people := staff()
	var report: Dictionary = {"month": month, "departments": state.department_work, "studios": [],
		"divisions": [], "mergers": state.reorganizations}
	state.reorganizations = []
	for job: String in DEPARTMENTS:
		var department: Dictionary = state.departments[job]
		if current and int(department.mode) == 2 and active_lead(department, people) > 0:
			var quote := budget_quote(job)
			if not quote.is_empty() and int(quote.cost) <= int(state.authority):
				execute_department(job, int(quote.cost), str(quote.subject))
		department.spent = 0
	state.department_work = []
	for studio: Dictionary in state.studios:
		if not studio.closed:
			_operate_studio(studio, month, people)
	# Register every automatic launch before pricing this month's orders.
	_settle_market(month)
	for studio: Dictionary in state.studios:
		if not studio.closed:
			_quarter_payout(studio, month)
		var income := int(studio.get("pending_income", 0))
		var expenses := int(studio.get("pending_expenses", 0))
		var payout := int(studio.get("pending_dividend", 0))
		if not studio.closed or income != 0 or expenses != 0 or payout != 0:
			report.studios.append({"name": studio.name, "income": income, "expenses": expenses, "dividend": payout})
		studio.pending_income = 0
		studio.pending_expenses = 0
		studio.pending_dividend = 0
	for division: Dictionary in state.divisions.values():
		report.divisions.append({"name": division.name, "budget": int(division.budget), "spent": int(division.spent)})
		division.spent = 0
	state.reports.push_front(report)
	if state.reports.size() > 12:
		state.reports.resize(12)
