extends RefCounted

var _host: Object


func _init(host: Object = null) -> void:
	_host = host


func supports(method: StringName) -> bool:
	return is_instance_valid(_host) and _host.has_method(method)


# In particular, a void result from an older writer is not an acknowledgement.
func _read(method: StringName, args: Array, missing: Variant) -> Variant:
	if supports(method):
		var result: Variant = _host.callv(method, args)
		if typeof(result) == typeof(missing):
			return result
	return missing


func gameplay_slot_get(slot: String) -> String:
	return _read(&"gameplay_slot_get", [slot], "")


func gameplay_slot_set(slot: String, json: String) -> bool:
	return _read(&"gameplay_slot_set", [slot, json], false)


func get_lang() -> String:
	return _read(&"get_lang", [], "")


func get_month() -> int:
	return _read(&"get_month", [], -1)


func corporate_cash_available() -> int:
	return _read(&"corporate_cash_available", [], 0)


func corporate_hq_payroll() -> int:
	return _read(&"corporate_hq_payroll", [], -1)


func corporate_employees() -> Array:
	return _read(&"corporate_employees", [], [])


func corporate_employee_profile(id: int) -> Dictionary:
	# The management profile adds its computed factors to this snapshot.
	var profile: Dictionary = _read(&"corporate_employee_profile", [id], {})
	return profile.duplicate()


func corporate_holdings() -> Array:
	return _read(&"corporate_holdings", [], [])


func corporate_quote(job: String) -> Dictionary:
	return _read(&"corporate_quote", [job], {})


func corporate_execute(job: String, cap: int) -> bool:
	return _read(&"corporate_execute", [job, cap], false)


func corporate_transfer(amount: int, company: String, kind: String) -> int:
	return _read(&"corporate_transfer", [amount, company, kind], 0)


func corporate_genres() -> Array:
	return _read(&"corporate_genres", [], [])


func corporate_game_title(seed: int) -> Dictionary:
	return _read(&"corporate_game_title", [seed], {})


func corporate_hq_calendar() -> Array:
	# release_calendar appends subsidiary rows, leaving the host's calendar intact.
	var rows: Array = _read(&"corporate_hq_calendar", [], [])
	return rows.duplicate()


func corporate_demand_factor(genre: int, theme: int, price: float, score: int, scale: float, month: int = -1) -> float:
	if month < -1:
		return 0.0
	var args := [genre, theme, price, score, scale]
	var result: Variant
	if supports(&"corporate_demand_at_month"):
		var requested := get_month() if month == -1 else month
		if requested < 0:
			return 0.0
		args.append(requested)
		result = _host.callv(&"corporate_demand_at_month", args)
	elif supports(&"corporate_demand_factor"):
		if month != -1:
			var now := get_month()
			if now < 0 or month > now:
				return 0.0
			if month < now:
				return 1.0
		result = _host.callv(&"corporate_demand_factor", args)
	if (result is float or result is int) and is_finite(float(result)):
		return maxf(0.0, float(result))
	return 0.0


func corporate_sales_receipt(game: Dictionary, month: int) -> Dictionary:
	return _read(&"corporate_sales_receipt", [game, month], {})


func corporate_release_news(title: String, brand: String, score: int) -> void:
	if supports(&"corporate_release_news"):
		_host.call(&"corporate_release_news", title, brand, score)


func corporate_award(id: String) -> void:
	if supports(&"corporate_award"):
		_host.call(&"corporate_award", id)
