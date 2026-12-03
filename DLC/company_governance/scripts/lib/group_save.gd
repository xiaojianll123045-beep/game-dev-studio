extends RefCounted

# Schema 1 used the same ledgers, with departments, market and board fields added over time.
const SCHEMA := 2
const MAX_EXACT := 9007199254740991 # Godot JSON numbers are doubles on read.
const MAX_ID := 2147483647


func decode(raw: String, defaults: Dictionary, rules: RefCounted) -> Dictionary:
	var json := JSON.new()
	if json.parse(raw) != OK or not json.data is Dictionary:
		return {"error": "invalid_save"}
	return validate(json.data, defaults, rules)


# Validate a detached candidate. Never expose a partially migrated ledger to the model.
func validate(data: Dictionary, defaults: Dictionary, rules: RefCounted) -> Dictionary:
	if not _ints(data, "schema", 1):
		return {"error": "invalid_save"}
	if data.schema > SCHEMA:
		return {"error": "future_schema"}
	var legacy: bool = data.schema == 1
	if legacy:
		data.merge(defaults.duplicate(true))
	for field: String in defaults:
		if not data.has(field):
			return {"error": "invalid_save"}
		var expected := typeof(defaults[field])
		if expected != TYPE_INT and field != "guide" and typeof(data[field]) != expected:
			return {"error": "invalid_save"}
	if data.structure not in rules.STRUCTURES or not _ints(data, "last_month", -1, MAX_ID) or not _ints(data, "authority", 0, 10000000) or not _ints(data, "reserve", 1, 12) or not _ints(data, "payout", 0, 100) or not _ints(data, "board_threshold", 1, 50000000):
		return {"error": "invalid_save"}
	var guide: Dictionary = data.guide if data.guide is Dictionary else {}
	data.guide = {"seen": guide.get("seen") if guide.get("seen") is bool else false,
		"hints": guide.get("hints") if guide.get("hints") is bool else true}
	var appointments := {}
	if not _organization(data, defaults, rules, legacy, appointments):
		return {"error": "invalid_save"}
	var studios := {}
	var names := {}
	var market_keys := {}
	for studio in data.studios:
		if not studio is Dictionary or not _studio(studio, rules, legacy) or studios.has(studio.id):
			return {"error": "invalid_save"}
		studios[studio.id] = studio
		var titles: Array = studio.releases.duplicate()
		if not studio.project.is_empty(): titles.append(studio.project)
		for title: Dictionary in titles:
			var key: String = title.get("market_id", "%s/%d" % [studio.id, title.serial])
			if market_keys.has(key): return {"error": "invalid_save"}
			market_keys[key] = true
		if not studio.closed:
			var name_key: String = studio.name.to_lower()
			if names.has(name_key) or not _appointments(studio, appointments):
				return {"error": "invalid_save"}
			names[name_key] = true
		# A division can be removed after a studio closes. An absent division has no authority.
		if not data.divisions.has(studio.division):
			studio.division = ""
	if not _merge_chains(studios):
		return {"error": "invalid_save"}
	var votes := {}
	if not _board(data, studios, votes) or not _reports(data, rules, legacy):
		return {"error": "invalid_save"}
	for pair: Array in [["next_studio", studios], ["next_division", data.divisions], ["next_resolution", votes]]:
		if not _ints(data, pair[0], 1, MAX_ID):
			return {"error": "invalid_save"}
		for id in pair[1]:
			data[pair[0]] = maxi(data[pair[0]], int(id) + 1)
	data.schema = SCHEMA
	return {"state": data}


func _ints(row: Dictionary, keys: String, low := 0, high := MAX_EXACT) -> bool:
	for key in keys.split(" "):
		var value: Variant = row.get(key)
		if not (value is int or value is float) or not is_finite(value) or value != floor(value) or value < low or value > high:
			return false
		row[key] = int(value)
	return true


func _real(row: Dictionary, key: String) -> bool:
	var value: Variant = row.get(key)
	return (value is int or value is float) and is_finite(value) and value >= 0 and value <= MAX_EXACT


func _text(row: Dictionary, key: String) -> bool:
	return row.get(key) is String and not str(row[key]).strip_edges().is_empty()


func _id(value: Variant) -> bool:
	return value is String and value.length() <= 10 and value.is_valid_int() and int(value) > 0 and int(value) < MAX_ID and str(int(value)) == value


func _appointments(row: Dictionary, assigned: Dictionary) -> bool:
	if not _ints(row, "lead deputy", 0, MAX_ID):
		return false
	for id: int in [row.lead, row.deputy]:
		if id > 0:
			if assigned.has(id):
				return false
			assigned[id] = true
	# A manager who left the HQ roster is still a legitimate saved appointment.
	return true


func _organization(data: Dictionary, defaults: Dictionary, rules: RefCounted, legacy: bool, assigned: Dictionary) -> bool:
	if legacy:
		data.departments.merge(defaults.departments.duplicate(true))
	if data.departments.size() != rules.DEPARTMENTS.size():
		return false
	for job: String in rules.DEPARTMENTS:
		var row: Variant = data.departments.get(job)
		if not row is Dictionary:
			return false
		if legacy:
			row.merge(defaults.departments[job])
		if not _appointments(row, assigned) or not _ints(row, "budget spent", 0, 10000000) or not _ints(row, "mode", 0, 2):
			return false
	var names := {}
	for id in data.divisions:
		var row: Variant = data.divisions[id]
		if not _id(id) or not row is Dictionary or not _text(row, "name") or not _appointments(row, assigned) or not _ints(row, "budget spent", 0, 10000000):
			return false
		var name_key: String = row.name.to_lower()
		if names.has(name_key):
			return false
		names[name_key] = true
	for name in data.holdings:
		if not name is String or name.strip_edges().is_empty():
			return false
		var ledger := {"amount": data.holdings[name]}
		if not _ints(ledger, "amount"):
			return false
		data.holdings[name] = ledger.amount
	return true


func _studio(row: Dictionary, rules: RefCounted, legacy: bool) -> bool:
	if legacy:
		row.merge({"division": "", "deputy": 0, "unpaid_at_closure": 0})
	if not _id(row.get("id")) or not _text(row, "name") or not row.get("closed") is bool or not row.get("release_review") is bool or not row.get("division") is String or row.get("plan") not in rules.PROJECTS:
		return false
	if not _ints(row, "cash capital dividends fans wages_due unpaid_at_closure") or not _ints(row, "profit quarter_profit", -MAX_EXACT) or not _ints(row, "lead deputy launches", 0, MAX_ID - 1) or not _ints(row, "mode", 0, 2) or not _ints(row, "staff", 0 if row.closed else 1, MAX_ID):
		return false
	for key in ["pending_income", "pending_expenses", "pending_dividend", "next_genre"]:
		if row.has(key) and not _ints(row, key):
			return false
	if row.has("recovered") and not row.recovered is bool:
		return false
	if not row.get("project") is Dictionary or not row.get("releases") is Array:
		return false
	var serials := {}
	for game in row.releases:
		if not game is Dictionary or not _release(game, rules) or serials.has(game.serial):
			return false
		serials[game.serial] = true
		row.launches = maxi(row.launches, game.serial)
	# The catalog uses newest-first traversal with an early exit at the requested month.
	row.releases.sort_custom(func(a: Dictionary, b: Dictionary) -> bool: return a.month > b.month if a.month != b.month else a.serial > b.serial)
	if not row.project.is_empty():
		return not row.closed and _project(row.project, rules) and row.project.serial > row.launches
	return true


func _market_id(value: Variant) -> bool:
	if not value is String or value.length() > 21: return false
	var parts: PackedStringArray = value.split("/")
	return parts.size() == 2 and _id(parts[0]) and _id(parts[1])


func _project(row: Dictionary, rules: RefCounted) -> bool:
	# Staff counts and project duration were fixed under the balance in force when the action ran.
	if row.get("plan") not in rules.PROJECTS or not _ints(row, "serial", 1, MAX_ID - 1) or not _ints(row, "remaining staff_months", 0, MAX_ID) or not _real(row, "quality"):
		return false
	if row.has("market_id") and not _market_id(row.market_id):
		return false
	if row.has("publishing_sum") and not _real(row, "publishing_sum"):
		return false
	if row.has("ship_after") and not _ints(row, "ship_after", 0, MAX_ID):
		return false
	# Untitled legacy projects are named by the normal release path. Partial title metadata is unsafe.
	if row.has("title_zh") or row.has("title_en") or row.has("genre") or row.has("theme"):
		return _text(row, "title_zh") and _text(row, "title_en") and _ints(row, "genre theme", 0, MAX_ID)
	return true


func _release(row: Dictionary, rules: RefCounted) -> bool:
	if row.get("plan") not in rules.PROJECTS or not _ints(row, "serial", 1, MAX_ID - 1) or not _ints(row, "month sales", 0, MAX_ID) or not _ints(row, "score", 0, 100) or not _ints(row, "revenue"):
		return false
	if not row.has("market_id"):
		# Old games received their entire revenue on release. Never restart their sales clock.
		return not row.has("selling") and not row.has("last_receipt") and not row.has("last_month") and not row.has("demand")
	if not _market_id(row.market_id) or not row.get("selling") is bool or not _text(row, "title_zh") or not _text(row, "title_en") or not _ints(row, "genre", 0, MAX_ID) or not _real(row, "demand") or not _ints(row, "price", 1):
		return false
	if not row.has("last_receipt"):
		return row.sales == 0 and row.revenue == 0 and not row.has("last_month")
	var receipt: Variant = row.last_receipt
	if not receipt is Dictionary or not _ints(receipt, "month", row.month, MAX_ID) or not _ints(receipt, "units rivals", 0, MAX_ID) or not _ints(receipt, "net") or not _real(receipt, "competition") or not _real(receipt, "season"):
		return false
	if not row.has("last_month"):
		row.last_month = receipt.month
	return _ints(row, "last_month", row.month, MAX_ID) and row.last_month == receipt.month and receipt.units <= row.sales and receipt.net <= row.revenue


func _merge_chains(studios: Dictionary) -> bool:
	var checked := {}
	for start in studios:
		var path := {}
		var id: String = start
		while not checked.has(id):
			if path.has(id) or not studios.has(id):
				return false
			path[id] = true
			var row: Dictionary = studios[id]
			if not row.has("merged_into"):
				break
			if not row.closed or not _id(row.merged_into):
				return false
			id = row.merged_into
		checked.merge(path)
	return true


func _board(data: Dictionary, studios: Dictionary, ids: Dictionary) -> bool:
	if data.board_history.size() > 12 or (not data.board_enabled and not data.resolutions.is_empty()):
		return false
	var pending := {}
	for history: bool in [false, true]:
		for row in (data.board_history if history else data.resolutions):
			if not row is Dictionary or not _vote(row, history, studios) or ids.has(row.id):
				return false
			ids[row.id] = true
			if not history:
				var key: Array = [row.action, row.target.to_lower()]
				if pending.has(key):
					return false
				pending[key] = true
	return true


func _vote(row: Dictionary, history: bool, studios: Dictionary) -> bool:
	if not _ints(row, "id", 1, MAX_ID - 1) or not _text(row, "target") or not row.get("destination") is String or not _ints(row, "amount"):
		return false
	if row.has("submitted") or not history:
		if not _ints(row, "submitted", 0, MAX_ID):
			return false
	var action: Variant = row.get("action")
	match action:
		"incorporate":
			if row.amount < 120000 or row.amount > 50000000: return false
		"holding", "capital":
			if row.amount < 1 or (action == "capital" and not studios.has(row.target)): return false
		"merge":
			if not studios.has(row.target) or not studios.has(row.destination) or row.target == row.destination: return false
		"liquidate":
			if not studios.has(row.target): return false
		_: return false
	if row.has("review_month") and not _ints(row, "review_month", int(row.get("submitted", 0)) + 1, MAX_ID):
		return false
	if history:
		if not row.get("approved") is bool or not _ints(row, "decided", int(row.get("submitted", 0)), MAX_ID):
			return false
		var outcome: Variant = row.get("outcome", "approved" if row.approved else "rejected")
		if outcome not in ["approved", "rejected", "completed", "cancelled", "expired"] or row.approved != (outcome in ["approved", "completed"]) or row.has("paid") != (outcome in ["completed", "cancelled", "expired"]):
			return false
	elif row.has("approved") or row.has("decided") or row.has("outcome"):
		return false
	if not row.has("paid"):
		return not row.has("payee") and not row.has("paid_month")
	if action not in ["incorporate", "capital", "holding"] or not _ints(row, "paid", 1, row.amount) or not _ints(row, "paid_month", int(row.get("submitted", 0)), MAX_ID - 1) or row.get("review_month") != row.paid_month + 1:
		return false
	if row.get("outcome") == "completed":
		if row.paid != row.amount: return false
	else:
		var first := floori(row.amount / 2.0)
		if action == "incorporate": first = maxi(120000, first)
		if row.paid >= row.amount or row.paid != first: return false
	if action == "incorporate":
		return _id(row.get("payee")) and studios.has(row.payee) and studios[row.payee].name == row.target
	return row.get("payee") == row.target


func _reports(data: Dictionary, rules: RefCounted, legacy: bool) -> bool:
	if not _work(data.department_work, rules) or not _mergers(data.reorganizations) or data.reports.size() > 12:
		return false
	var months := {}
	for report in data.reports:
		if not report is Dictionary or not _ints(report, "month", 0, MAX_ID) or months.has(report.month) or report.month > data.last_month:
			return false
		months[report.month] = true
		if legacy:
			report.merge({"divisions": [], "mergers": []})
		if not _work(report.get("departments"), rules) or not _mergers(report.get("mergers")) or not report.get("studios") is Array or not report.get("divisions") is Array:
			return false
		for row in report.studios:
			if not row is Dictionary or not _text(row, "name") or not _ints(row, "income expenses dividend"): return false
		for row in report.divisions:
			if not row is Dictionary or not _text(row, "name") or not _ints(row, "budget spent"): return false
	return true


func _work(rows: Variant, rules: RefCounted) -> bool:
	if not rows is Array: return false
	for row in rows:
		if not row is Dictionary or row.get("job") not in rules.DEPARTMENTS or not row.get("subject") is String or not _ints(row, "cost"): return false
	return true


func _mergers(rows: Variant) -> bool:
	if not rows is Array: return false
	for row in rows:
		if not row is Dictionary or not _text(row, "source") or not _text(row, "destination") or not _ints(row, "cash staff arrears"): return false
	return true
