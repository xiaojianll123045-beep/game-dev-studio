extends RefCounted

const Balance = preload("balance.gd")
const Supply = preload("supply.gd")
const SLOT := "console_foundry"
const SCHEMA := 1

var bridge: Object
var state: Dictionary = {}
var error := ""
var blocked := false
var _raw := ""
var _loaded := false

func _init(host: Object) -> void:
	bridge = host

func sync() -> void:
	var raw: String = bridge.gameplay_slot_get(SLOT)
	if _loaded and raw == _raw:
		return
	_loaded = true
	_raw = raw
	blocked = false
	error = ""
	state = {"schema": SCHEMA, "last_month": -1, "store": false, "fee": 24, "trust": 64, "catalog": [],
		"models": [], "partners": [], "incident": {}, "reports": [], "arrears": 0, "supply": Supply.empty(), "totals": {"sales": 0, "income": 0, "expense": 0}, "milestones": [], "region_units": {}}
	if raw.is_empty():
		return
	var parsed: Variant = JSON.parse_string(raw)
	if _valid_save(parsed):
		state = parsed
		if not state.has("supply"): Supply.migrate(state)
		if not state.has("milestones"): state.milestones = []
		if not state.has("region_units"):
			state.region_units = {}
			for region: String in state.supply.last:
				state.region_units[region] = int(state.supply.last[region].get("sold", 0))
	else:
		blocked = true
		error = "save"

func _valid_save(data: Variant) -> bool:
	if not data is Dictionary or data.get("schema") != SCHEMA:
		return false
	if not _numbers(data, ["last_month", "fee", "trust", "arrears"]) or not data.get("store") is bool:
		return false
	if int(data.fee) not in range(10, 36) or data.trust < 0 or data.trust > 100 or data.arrears < 0:
		return false
	if not _strings(data.get("catalog"), Balance.CATALOG_MAX) or not _numbers(data.get("totals"), ["sales", "income", "expense"]):
		return false
	if not data.get("incident") is Dictionary or not data.get("reports") is Array or data.reports.size() > 36:
		return false
	if not data.incident.is_empty() and (not Balance.INCIDENTS.has(data.incident.get("kind")) or not _numbers(data.incident, ["model", "month"])):
		return false
	if not data.get("models") is Array or data.models.size() > Balance.MODEL_MAX or not data.get("partners") is Array or data.partners.size() > Balance.PARTNER_MAX:
		return false
	for model in data.models:
		if not _numbers(model, ["id", "parent", "power", "cooling", "quality", "price", "ready", "since", "stock", "production", "units", "bom", "returns", "repair_until", "research", "inventory_cost", "compatibility"]):
			return false
		if not model.get("name") is String or not Balance.MODELS.has(model.get("kind")) or model.get("status") not in ["prototype", "live", "retired"]:
			return false
		if not _strings(model.get("titles"), 5) or not model.get("shipped") is Dictionary or not model.get("exclusive") is bool:
			return false
		if not Supply.integer_between(model.get("street_month", -1), -1, 1_000_000): return false
		if model.bom <= 0 or model.price < 199 or model.price > 4999 or model.stock < 0 or model.stock > Balance.STOCK_MAX or model.production < 0 or model.production > Balance.PRODUCTION_MAX:
			return false
		if int(model.compatibility) not in [0, 1] or int(model.power) not in range(1, 6) or int(model.cooling) not in range(1, 6) or int(model.quality) not in range(1, 6):
			return false
		for id in model.shipped:
			if not id is String or not _numbers(model.shipped, [id]):
				return false
	for partner in data.partners:
		if not _numbers(partner, ["signed", "ready", "end", "fee", "reputation", "fans", "unit_price"]) or not partner.get("id") is String or not Balance.DEALS.has(partner.get("deal")):
			return false
	for report in data.reports:
		if not _numbers(report, ["month", "units", "demand", "stock", "hardware", "software", "commissions", "income", "cost", "paid", "arrears", "production", "warranty", "operations", "cost_of_goods", "cost_of_sales", "profit"]):
			return false
	if not _strings(data.get("milestones", []), 7): return false
	var regional: Variant = data.get("region_units", {})
	if not regional is Dictionary or regional.size() > Supply.REGIONS.size(): return false
	for region: Variant in regional:
		if not Supply.REGIONS.has(region) or not _numbers(regional, [region]) or regional[region] < 0: return false
	return not data.has("supply") or Supply.valid(data.supply, data.models)

func _numbers(data: Variant, keys: Array) -> bool:
	if not data is Dictionary:
		return false
	for key in keys:
		var value: Variant = data.get(key)
		if not (value is int or value is float) or not is_finite(float(value)) or absf(float(value)) > 1.0e15:
			return false
	return true

func _strings(data: Variant, limit: int) -> bool:
	if not data is Array or data.size() > limit:
		return false
	for item in data:
		if not item is String or item.is_empty():
			return false
	return true

func _working() -> Dictionary:
	sync()
	error = "save" if blocked else str(bridge.foundry_dependency())
	return state.duplicate(true) if error.is_empty() else {}

func _deny(key: String) -> bool:
	error = key
	return false

func _commit(next: Dictionary, income: int = 0, expense: int = 0) -> bool:
	if expense > int(bridge.foundry_cash()) + income:
		return _deny("cash")
	if income > 0 or expense > 0:
		next.totals.income = int(next.totals.income) + income
		next.totals.expense = int(next.totals.expense) + expense
	_record_milestones(next)
	var encoded := JSON.stringify(next, "", true, true)
	if not bridge.foundry_commit(_raw, encoded, income, expense):
		return _deny("write")
	_raw = encoded
	state = next
	error = ""
	award_milestones()
	return true

func current_month() -> int:
	return int(bridge.get_month())

func catalog() -> Dictionary:
	var result := {}
	for row: Dictionary in bridge.foundry_catalog():
		result[row.id] = row
	return result

func studios() -> Array:
	var result: Array = []
	for row: Dictionary in bridge.foundry_partners():
		result.append(row)
	return result

func model_by_id(models: Array, id: int) -> Dictionary:
	for machine: Dictionary in models:
		if int(machine.id) == id:
			return machine
	return {}

func store_open() -> bool:
	var next := _working()
	if next.is_empty(): return false
	if next.store: return _deny("already")
	next.store = true
	return _commit(next, 0, Balance.STORE_COST)

func set_fee(fee: int) -> bool:
	var next := _working()
	if next.is_empty(): return false
	if not next.store or fee < 10 or fee > 35: return _deny("invalid")
	next.fee = fee
	return _commit(next)

func store_title(id: String, listed: bool) -> bool:
	var next := _working()
	if next.is_empty(): return false
	if not next.store: return _deny("store")
	if listed:
		var game: Dictionary = catalog().get(id, {})
		if game.is_empty() or not game.ready: return _deny("not_ready")
		if id in next.catalog: return _deny("already")
		if next.catalog.size() >= Balance.CATALOG_MAX: return _deny("limit")
		next.catalog.append(id)
	else:
		next.catalog.erase(id)
	return _commit(next)

func start(spec: Dictionary, predecessor: int, backward: bool) -> bool:
	var next := _working()
	if next.is_empty(): return false
	if not next.store: return _deny("store")
	if next.models.size() >= Balance.MODEL_MAX: return _deny("limit")
	var active := 0
	for machine: Dictionary in next.models:
		if machine.status == "prototype": return _deny("prototype")
		if machine.status == "live": active += 1
		if str(machine.name).nocasecmp_to(str(spec.name).strip_edges()) == 0: return _deny("name")
	if active >= 3: return _deny("generations")
	if str(spec.name).strip_edges().is_empty() or str(spec.name).length() > 42 or not Balance.MODELS.has(spec.kind): return _deny("name")
	if predecessor > 0 and model_by_id(next.models, predecessor).is_empty(): return _deny("invalid")
	var compat := backward and predecessor > 0
	if int(spec.price) not in range(199, 5000) or int(spec.power) not in range(1, 6) or int(spec.cooling) not in range(1, 6) or int(spec.quality) not in range(1, 6): return _deny("invalid")
	if int(spec.price) not in range(199, 5000) or int(spec.power) not in range(1, 6) or int(spec.cooling) not in range(1, 6) or int(spec.quality) not in range(1, 6): return _deny("invalid")
	var q := Balance.hardware_quote(spec, compat)
	var year := current_month()
	var record := {"id": next.models.size() + 1, "name": str(spec.name).strip_edges(), "kind": spec.kind,
		"power": int(spec.power), "cooling": int(spec.cooling), "quality": int(spec.quality), "parent": predecessor,
		"compatibility": int(compat), "bom": q.bom, "returns": q.returns, "research": q.research,
		"price": int(spec.price), "status": "prototype", "ready": year + int(q.months), "since": -1, "stock": 0,
		"production": 0, "units": 0, "titles": [], "exclusive": false, "shipped": {}, "repair_until": -1, "inventory_cost": 0}
	next.models.append(record)
	return _commit(next, 0, int(q.research))

func slate(id: int, title_ids: Array, exclusive: bool) -> bool:
	var next := _working()
	if next.is_empty(): return false
	var machine := model_by_id(next.models, id)
	if machine.is_empty() or machine.status != "prototype": return _deny("invalid")
	return _set_slate(machine, title_ids, exclusive, catalog()) and _commit(next)

func _set_slate(machine: Dictionary, title_ids: Array, exclusive: bool, games: Dictionary) -> bool:
	if title_ids.size() > 5: return _deny("invalid")
	var unique := []
	for title in title_ids:
		if not games.has(title) or title in unique: return _deny("invalid")
		unique.append(title)
	machine.titles = unique
	machine.exclusive = exclusive
	return true

func launch(id: int, units: int, wait_for_games: bool, current_lineup: Variant = null, exclusive: bool = false) -> bool:
	var next := _working()
	if next.is_empty(): return false
	var machine := model_by_id(next.models, id)
	if machine.is_empty() or machine.status != "prototype" or units < 100 or units > Balance.PRODUCTION_MAX: return _deny("invalid")
	var month := current_month()
	if month < int(machine.ready): return _deny("not_ready")
	var games := catalog()
	if current_lineup is Array and not _set_slate(machine, current_lineup, exclusive, games): return false
	for title in machine.titles:
		if wait_for_games and (not games.has(title) or not games[title].ready): return _deny("slate_wait")
	machine.status = "live"
	machine.since = month
	var line := Supply.line(next.supply, id)
	var plant := Supply.factory(next.supply, int(line.plant))
	if int(line.plant) != 0 and Supply.available(plant, month) < 100: return _deny("plant_unavailable")
	var starting_units := mini(units, Supply.available(plant, month)) if not plant.is_empty() else units
	var quote := Supply.order_quote(machine, plant, false)
	var cost := starting_units * int(quote.cost)
	if int(bridge.foundry_cash()) < cost + 50000: return _deny("cash")
	_order_batch(machine, line, starting_units, plant, false, month, cost)
	machine.production = units
	return _commit(next, 0, cost + 50000)

func operations(id: int, price: int, production: int) -> bool:
	var next := _working()
	if next.is_empty(): return false
	var machine := model_by_id(next.models, id)
	if machine.is_empty() or machine.status != "live" or price < 199 or price > 4999 or production < 0 or production > Balance.PRODUCTION_MAX: return _deny("invalid")
	machine.price = price
	machine.production = production
	return _commit(next)

func stock_units(id: int, amount: int) -> bool:
	var next := _working()
	if next.is_empty(): return false
	var machine := model_by_id(next.models, id)
	if machine.is_empty() or machine.status != "live" or amount < 100 or amount > Balance.PRODUCTION_MAX or int(machine.stock) + amount > Balance.STOCK_MAX: return _deny("invalid")
	var chips: bool = next.incident.get("kind") == "chips" and int(next.incident.model) == id
	var line := Supply.line(next.supply, id)
	var quote := Supply.order_quote(machine, {}, chips)
	if int(bridge.foundry_cash()) < int(quote.cost) * amount: return _deny("cash")
	var cost := _order_batch(machine, line, amount, {}, chips, current_month(), int(bridge.foundry_cash()))
	return _commit(next, 0, cost)

func quote_shipment(id: int, origin: String, region: String, units: int) -> Dictionary:
	var machine := model_by_id(state.models, id)
	if machine.is_empty() or machine.status != "live": return {}
	if not Supply.REGIONS.has(origin) or not Supply.REGIONS.has(region) or units <= 0: return {}
	var policy := Supply.market(state.supply, region)
	var quote := Supply.route_quote(origin, region, policy.route, int(machine.bom))
	return {"cost": int(quote.cost) * units, "arrive": current_month() + int(quote.lead)}

func ship_to_market(id: int, origin: String, region: String, units: int) -> bool:
	var next := _working()
	if next.is_empty(): return false
	var quote := quote_shipment(id, origin, region, units)
	if quote.is_empty() or not Supply.market(next.supply, region).enabled: return _deny("invalid")
	var book := Supply.line(next.supply, id)
	if int(book.warehouse.get(origin, 0)) < units: return _deny("no_stock")
	var cost := _ship(model_by_id(next.models, id), book, origin, region, units, current_month(), Supply.market(next.supply, region).route)
	return _commit(next, 0, cost)

func build_factory(name: String, region: String, tier: String) -> bool:
	var next := _working()
	if next.is_empty(): return false
	name = name.strip_edges()
	if name.is_empty() or name.length() > 36: return _deny("factory_name")
	if not next.store or not Supply.REGIONS.has(region) or not Supply.PLANTS.has(tier): return _deny("invalid")
	if next.supply.factories.size() >= Supply.FACTORY_MAX: return _deny("limit")
	for plant: Dictionary in next.supply.factories:
		if str(plant.name).nocasecmp_to(name) == 0: return _deny("factory_name")
	var ready := current_month() + int(Supply.PLANTS[tier].months)
	next.supply.factories.append({"id": next.supply.factories.size() + 1, "name": name, "region": region,
		"tier": tier, "ready": ready, "shifts": 1, "quality": 1, "active": true})
	return _commit(next, 0, Supply.plant_quote(region, tier))

func configure_factory(id: int, active: bool, shifts: int, quality: int) -> bool:
	var next := _working()
	if next.is_empty(): return false
	var plant := Supply.factory(next.supply, id)
	if plant.is_empty() or shifts not in range(1, 4) or quality not in range(3): return _deny("invalid")
	plant.active = active
	plant.shifts = shifts
	plant.quality = quality
	return _commit(next)

func assign_factory(machine_id: int, plant_id: int) -> bool:
	var next := _working()
	if next.is_empty(): return false
	var machine := model_by_id(next.models, machine_id)
	if machine.is_empty() or machine.status == "retired" or plant_id < 0: return _deny("invalid")
	if plant_id != 0 and Supply.factory(next.supply, plant_id).is_empty(): return _deny("invalid")
	Supply.line(next.supply, machine_id).plant = plant_id
	return _commit(next)

func set_market(region: String, policy: Dictionary) -> bool:
	var next := _working()
	if next.is_empty(): return false
	if not next.store or not Supply.REGIONS.has(region) or not Supply.valid_market(policy): return _deny("invalid")
	var clean := Supply.DEFAULT_MARKET.duplicate()
	for key: String in clean: clean[key] = policy[key]
	var fee := 0
	if not next.supply.markets.has(region) and clean.enabled:
		fee = roundi(25000 * int(Supply.REGIONS[region].cost) / 100.0)
	if not clean.enabled and not next.supply.markets.has(region): return true
	next.supply.markets[region] = clean
	return _commit(next, 0, fee)

func liquidate_market(region: String) -> bool:
	var next := _working()
	if next.is_empty(): return false
	if not Supply.REGIONS.has(region): return _deny("invalid")
	var receipts := 0
	var total := 0
	for machine: Dictionary in next.models:
		var book: Dictionary = next.supply.lines.get(str(int(machine.id)), {})
		if book.is_empty(): continue
		var stock := int(book.retail.get(region, 0))
		if stock == 0: continue
		var writeoff := _inventory_used(machine, stock)
		Supply.take_stock(book.retail, region, stock)
		receipts += roundi(writeoff * 0.35)
		total += stock
	if total == 0: return _deny("no_stock")
	return _commit(next, receipts)

func _order_batch(machine: Dictionary, line: Dictionary, units: int, plant: Dictionary, chips: bool, month: int, budget: int) -> int:
	var quote := Supply.order_quote(machine, plant, chips)
	var cap := Supply.available(plant, month) if not plant.is_empty() else Balance.PRODUCTION_MAX
	var ordered := mini(mini(units, cap), mini(Balance.STOCK_MAX - int(machine.stock), budget / int(quote.cost)))
	if ordered <= 0: return 0
	Supply.reserve(plant, month, ordered)
	var accepted := ordered - roundi(ordered * float(quote.scrap))
	var cost := int(quote.cost) * ordered
	line.jobs.append({"stage": "build", "to": quote.origin, "arrive": month + int(quote.lead), "units": accepted, "owned": not plant.is_empty()})
	machine.stock += accepted
	machine.inventory_cost += cost
	return cost

func _inventory_used(machine: Dictionary, units: int) -> int:
	if units <= 0: return 0
	var used := roundi(float(machine.inventory_cost) * units / int(machine.stock))
	machine.stock -= units
	machine.inventory_cost -= used
	return used

func _ship(machine: Dictionary, book: Dictionary, origin: String, region: String, units: int, month: int, mode: String) -> int:
	var quote := Supply.route_quote(origin, region, mode, int(machine.bom))
	var due := month + int(quote.lead)
	var cost := units * int(quote.cost)
	Supply.take_stock(book.warehouse, origin, units)
	machine.inventory_cost += cost
	for job: Dictionary in book.jobs:
		if job.stage == "ship" and job.to == region and job.get("origin", "") == origin and int(job.arrive) == due:
			job.units += units
			return cost
	book.jobs.append({"stage": "ship", "origin": origin, "to": region, "arrive": due, "units": units})
	return cost

func _dispatch(machine: Dictionary, book: Dictionary, data: Dictionary, targets: Dictionary, month: int, budget: int) -> int:
	var remaining := budget
	var deficits := {}
	var total_needed := 0
	for region: String in targets:
		var needed := int(targets[region]) - Supply.market_placement(book, region)
		if needed <= 0: continue
		deficits[region] = needed
		total_needed += needed
	var shippable := mini(total_needed, Supply.warehouse_total(book))
	if shippable <= 0: return 0
	# Divide the stock by unmet need, then assign rounding remainders deterministically.
	var regions := deficits.keys()
	var shares := {}
	var remainders := {}
	var assigned := 0
	for region: String in regions:
		var weighted := shippable * int(deficits[region])
		shares[region] = weighted / total_needed
		remainders[region] = weighted % total_needed
		assigned += int(shares[region])
	regions.sort_custom(func(a: String, b: String) -> bool:
		return int(remainders[a]) > int(remainders[b]) if remainders[a] != remainders[b] else a < b)
	for index in shippable - assigned:
		shares[regions[index]] += 1
	for region: String in regions:
		var needed := int(shares[region])
		if needed == 0: continue
		var mode: String = Supply.market(data, region).route
		var origins: Array = book.warehouse.keys()
		origins.sort_custom(func(a: String, b: String) -> bool:
			var quote_a := Supply.route_quote(a, region, mode, int(machine.bom))
			var quote_b := Supply.route_quote(b, region, mode, int(machine.bom))
			if quote_a.lead != quote_b.lead: return int(quote_a.lead) < int(quote_b.lead)
			return int(quote_a.cost) < int(quote_b.cost) if quote_a.cost != quote_b.cost else a < b)
		for origin: String in origins:
			var quote := Supply.route_quote(origin, region, mode, int(machine.bom))
			var units := mini(needed, mini(int(book.warehouse[origin]), remaining / int(quote.cost)))
			if units <= 0: continue
			remaining -= _ship(machine, book, origin, region, units, month, mode)
			data.last[region].shipped += units
			needed -= units
	return budget - remaining

func retire(id: int) -> bool:
	var next := _working()
	if next.is_empty(): return false
	var machine := model_by_id(next.models, id)
	if machine.is_empty() or machine.status == "retired": return _deny("invalid")
	machine.status = "retired"
	var salvage := int(mini(int(machine.inventory_cost), int(machine.stock) * int(machine.bom)) * 0.35)
	machine.stock = 0
	machine.inventory_cost = 0
	machine.production = 0
	next.supply.lines.erase(str(id))
	if int(next.incident.get("model", -1)) == id: next.incident = {}
	return _commit(next, salvage)

func partner_interest(studio: Dictionary, deal: String) -> int:
	var plan: Dictionary = Balance.DEALS[deal]
	return clampi(34 + int(studio.reputation) / 4 + int(plan.boost) + int(state.trust) / 5
		+ mini(18, total_installed(state) / 2400) - (int(state.fee) - 10) * 2, 5, 100)

func sign(id: String, deal: String) -> bool:
	var next := _working()
	if next.is_empty(): return false
	if not next.store or not Balance.DEALS.has(deal): return _deny("store")
	if next.partners.size() >= Balance.PARTNER_MAX: return _deny("limit")
	for partner: Dictionary in next.partners:
		if partner.id == id: return _deny("already")
	var studio := {}
	for candidate: Dictionary in studios():
		if candidate.id == id: studio = candidate
	if studio.is_empty(): return _deny("invalid")
	if partner_interest(studio, deal) < (52 if deal == "exclusive" else 48): return _deny("interest")
	var plan: Dictionary = Balance.DEALS[deal]
	var first := current_month() + int(plan.months)
	next.partners.append({"id": id, "deal": deal, "signed": current_month(), "ready": first, "end": first + 18,
		"fee": int(next.fee), "unit_price": 36 + int(studio.reputation) / 5, "fans": int(studio.fans), "reputation": int(studio.reputation)})
	return _commit(next, 0, int(plan.cost))

func resolve_incident(mitigate: bool) -> bool:
	var next := _working()
	if next.is_empty(): return false
	if next.incident.is_empty(): return _deny("invalid")
	var incident: Dictionary = Balance.INCIDENTS[next.incident.kind]
	var machine := model_by_id(next.models, int(next.incident.model))
	if mitigate and not machine.is_empty() and next.incident.kind == "defect":
		machine.repair_until = current_month() + 6
	if not mitigate:
		next.trust = maxi(5, int(next.trust) - int(incident.damage))
	elif next.incident.kind in ["defect", "demand"]:
		next.trust = mini(100, int(next.trust) + 3)
	next.incident = {}
	return _commit(next, 0, int(incident.cost) if mitigate else 0)

func total_installed(data: Dictionary) -> int:
	var installed := 0
	for machine: Dictionary in data.models:
		if machine.status != "prototype": installed += int(machine.units)
	return installed

func in_exclusive_window(machine: Dictionary, title: String, month: int) -> bool:
	return bool(machine.exclusive) and machine.shipped.has(title) and month < int(machine.shipped[title]) + 6

func _exclusive_elsewhere(data: Dictionary, title: String, month: int, id: int = -1) -> bool:
	for machine: Dictionary in data.models:
		if machine.status == "live" and int(machine.id) != id and in_exclusive_window(machine, title, month): return true
	return false

func _available_titles(machine: Dictionary, data: Dictionary, games: Dictionary, month: int) -> Array:
	var result := []
	var generation := machine
	while not generation.is_empty():
		for title in generation.titles:
			if games.has(title) and games[title].ready and title not in result and not _exclusive_elsewhere(data, title, month, int(generation.id)):
				result.append(title)
		generation = model_by_id(data.models, int(generation.parent)) if int(generation.compatibility) > 0 and int(generation.parent) < int(generation.id) else {}
	return result

func _change_policy_events(next: Dictionary, month: int, active: Array) -> void:
	if not next.incident.is_empty() and int(next.incident.month) + 2 <= month:
		next.trust = maxi(5, int(next.trust) - int(Balance.INCIDENTS[next.incident.kind].damage))
		next.incident = {}
	if active.is_empty() or not next.incident.is_empty(): return
	var seed := absi(hash("%d/%d/%s" % [month, next.models.size(), active.back().name]))
	if seed % 100 >= 29: return
	var machine: Dictionary = active[seed % active.size()]
	var kinds := ["chips", "defect", "demand", "good"]
	var incident: String = "defect" if float(machine.returns) > 0.1 and seed % 3 == 0 else kinds[(seed / 100) % 4]
	next.incident = {"kind": incident, "model": int(machine.id), "month": month}

func close_month(month: int) -> bool:
	var next := _working()
	if next.is_empty(): return false
	if month <= int(next.last_month) or not next.store: return false
	next.last_month = month
	var supply: Dictionary = next.supply
	for entry: Dictionary in supply.lines.values():
		for job: Dictionary in entry.jobs:
			if job.stage == "build" and job.get("owned", false) == true and int(job.arrive) <= month and int(job.units) > 0:
				_milestone(next, "ACH_FOUNDRY_OWN_FACTORY")
	Supply.arrive(supply, month)
	supply.last = {}
	for region: String in supply.markets:
		if Supply.market(supply, region).enabled:
			supply.last[region] = {"demand": 0, "sold": 0, "returns": 0, "revenue": 0, "shipped": 0, "warranty": 0}
	var restock := {}
	var games := catalog()
	var active: Array = next.models.filter(func(m: Dictionary) -> bool: return m.status == "live")
	_change_policy_events(next, month, active)
	var report := {"month": month, "units": 0, "demand": 0, "stock": 0, "hardware": 0, "software": 0, "commissions": 0,
		"income": 0, "cost": 0, "paid": 0, "arrears": 0, "production": 0, "warranty": 0, "operations": 12500,
		"cost_of_goods": 0, "cost_of_sales": 0, "profit": 0, "rival_units": 0,
		"freight": 0, "channel_fees": 0, "network_cost": Supply.monthly_fees(supply, month)}
	report.operations += int(report.network_cost)
	for machine: Dictionary in active:
		var line := Supply.line(supply, int(machine.id))
		var on_sale := int(machine.units) > 0
		for region: String in supply.last:
			if int(line.retail.get(region, 0)) > 0:
				on_sale = true
				break
		if not on_sale: continue
		if not machine.has("street_month"):
			machine.street_month = int(machine.since) if int(machine.units) > 0 else month
		for title in machine.titles:
			if games.has(title) and games[title].ready and not machine.shipped.has(title) and not _exclusive_elsewhere(next, title, month, int(machine.id)):
				machine.shipped[title] = month
	for listed in next.catalog:
		if not games.has(listed) or not games[listed].ready or _exclusive_elsewhere(next, listed, month): continue
		report.software += _digital_receipt(games[listed], month, int(next.trust))
	var rivals := {}
	for studio: Dictionary in studios(): rivals[studio.id] = true
	var previous_partners: Array = next.partners
	next.partners = previous_partners.filter(func(p: Dictionary) -> bool: return int(p.end) > month and rivals.has(p.id))
	var available_partners := 0
	var exclusive_partners := 0
	for partner: Dictionary in next.partners:
		if month < int(partner.ready): continue
		available_partners += 1
		var age := month - int(partner.ready)
		var units := maxf(70, (220 + int(partner.reputation) * 8 + mini(800, int(partner.fans) / 95) + mini(1200, total_installed(next) / 48)) / (1.0 + age * 0.11))
		if month < int(partner.ready) + int(Balance.DEALS[partner.deal].exclusive):
			units *= 1.34
			exclusive_partners += 1
		report.commissions += roundi(units * int(partner.unit_price) * int(partner.fee) / 100.0)
	var affected := int(next.incident.get("model", -1))
	var incident: String = next.incident.get("kind", "")
	var market := Balance.market(month)
	for rival: Dictionary in market.values(): report.rival_units += int(rival.units)
	for machine: Dictionary in active:
		var titles := _available_titles(machine, next, games, month)
		var age := month - int(machine.get("street_month", month))
		var family: Dictionary = Balance.MODELS[machine.kind]
		var library := 0.61 + mini(12, available_partners) * 0.05
		for title in titles:
			library += 0.065 + float(games[title].score) / 425.0
			if in_exclusive_window(machine, title, month): library += 0.16
		var price_ratio := int(machine.price) / float(family.target)
		var rival: Dictionary = market[machine.kind]
		var value_ratio := int(machine.price) / float(rival.price)
		var competition := clampf((1.06 - (value_ratio - 1.0) * 0.29) * float(rival.pressure) + mini(4, exclusive_partners) * 0.045, 0.49, 1.28)
		var relative_price := pow(clampf(price_ratio, 0.35, 5.0), -1.34) * competition
		var generation_drag := 1.0
		for newer: Dictionary in active:
			if newer.kind == machine.kind and int(newer.id) > int(machine.id): generation_drag *= 0.72
		var demand := float(family.audience) * library * relative_price * generation_drag * (0.65 + int(next.trust) / 130.0)
		demand *= (0.76 + 0.10 * int(machine.power)) / (1.0 + maxi(0, age - 2) * float(family.age_loss))
		if age <= 2: demand *= 1.28
		if month % 12 == 0: demand *= 1.36
		if affected == int(machine.id):
			if incident == "demand": demand *= 0.53
			if incident == "good": demand *= 1.41
		var machine_id := int(machine.id)
		var line := Supply.line(supply, machine_id)
		var targets := {}
		restock[machine_id] = targets
		var plant := Supply.factory(supply, int(line.plant))
		var origin := str(plant.get("region", Supply.OEM_ORIGIN))
		var wanted := 0
		var sold := 0
		var returned := 0
		var return_rate := float(machine.returns)
		if month <= int(machine.repair_until): return_rate *= 0.60
		if affected == machine_id and incident == "defect": return_rate = minf(0.34, return_rate + 0.115)
		for region: String in supply.last:
			var market_policy := Supply.market(supply, region)
			var metrics: Dictionary = supply.last[region]
			var regional_wanted := Supply.demand(demand, machine, region, market_policy, month)
			var fulfilled := mini(regional_wanted, int(line.retail.get(region, 0)))
			var lead := int(Supply.route_quote(origin, region, market_policy.route, int(machine.bom)).lead)
			var forecast := Supply.demand(demand, machine, region, market_policy, month + lead)
			targets[region] = ceili(maxi(forecast, regional_wanted) * (int(market_policy.coverage) / 100.0 + lead - 1))
			wanted += regional_wanted
			metrics.demand += regional_wanted
			if fulfilled == 0: continue
			var service := int(market_policy.service)
			var retail_price := Supply.price(machine, Supply.REGIONS[region], market_policy)
			var refunds := mini(fulfilled, roundi(return_rate * (1.0 - 0.15 * service) * fulfilled))
			var service_cost := refunds * (retail_price + 37 - 8 * service) + (fulfilled - refunds) * service * 2
			var value := fulfilled * retail_price
			var channel_fee := roundi((fulfilled - refunds) * retail_price * float(Supply.CHANNELS[market_policy.channel].margin))
			Supply.take_stock(line.retail, region, fulfilled)
			report.cost_of_goods += _inventory_used(machine, fulfilled)
			report.hardware += value
			report.warranty += service_cost
			report.channel_fees += channel_fee
			metrics.sold += fulfilled - refunds
			metrics.returns += refunds
			metrics.revenue += value - refunds * retail_price - channel_fee
			metrics.warranty += service_cost - refunds * retail_price
			sold += fulfilled
			returned += refunds
		machine.units += sold - returned
		report.units += sold - returned
		report.demand += wanted
		report.operations += 25400 + int(machine.power) * 2900 + int(machine.cooling) * 1100
		for title in titles:
			var audience := mini(12500, sold - returned + int(machine.units) / 21)
			var conversion := 0.055 + float(games[title].score) / 510.0
			var listed_price := clampf(float(games[title].get("price", 36)), 0.3, 250.0)
			report.software += roundi(audience * conversion * _price_yield(listed_price))
		if wanted > sold and sold > 0 and int(machine.production) > 0: next.trust = maxi(5, int(next.trust) - 1)
		if returned * 10 > sold and sold > 0: next.trust = maxi(5, int(next.trust) - 2)
	report.income = int(report.hardware) + int(report.software) + int(report.commissions)
	report.operations += int(report.channel_fees)
	var mandatory := int(report.warranty) + int(report.operations)
	var available_cash := int(bridge.foundry_cash()) + int(report.income)
	var old_arrears := int(next.arrears)
	var paid_mandatory := mini(available_cash, mandatory + old_arrears)
	next.arrears = mandatory + old_arrears - paid_mandatory
	var production_budget := available_cash - paid_mandatory
	for machine: Dictionary in active:
		var book := Supply.line(supply, int(machine.id))
		var freight := _dispatch(machine, book, supply, restock[int(machine.id)], month, production_budget)
		production_budget -= freight
		report.freight += freight
	for machine: Dictionary in active:
		var book := Supply.line(supply, int(machine.id))
		var plant_id := int(book.plant)
		var desired := int(machine.production)
		var chips := affected == int(machine.id) and incident == "chips"
		if chips: desired = roundi(desired * 0.42)
		var plant := Supply.factory(supply, plant_id)
		var cost := _order_batch(machine, book, desired, plant, chips, month, production_budget)
		production_budget -= cost
		report.production += cost
		report.stock += int(machine.stock)
	var inventory_cash := int(report.production) + int(report.freight)
	report.cost = mandatory + inventory_cash
	report.paid = paid_mandatory + inventory_cash
	report.arrears = int(next.arrears)
	report.cost_of_sales = mandatory + int(report.cost_of_goods)
	report.profit = int(report.income) - int(report.cost_of_sales)
	next.totals.sales += int(report.units)
	for region: String in supply.last:
		next.region_units[region] = int(next.region_units.get(region, 0)) + int(supply.last[region].sold)
	if available_partners >= 3 and int(report.commissions) > 0:
		_milestone(next, "ACH_FOUNDRY_ECOSYSTEM")
	if int(report.profit) > 0 and int(next.arrears) == 0 and not active.is_empty(): next.trust = mini(100, int(next.trust) + 1)
	next.reports.push_front(report)
	if next.reports.size() > 36: next.reports.pop_back()
	return _commit(next, int(report.income), int(report.paid))

func _digital_receipt(game: Dictionary, month: int, trust: int) -> int:
	var age := maxi(0, month - int(game.get("released_month", month)))
	var audience := (120 + int(game.score) * 7 + trust * 4) / (1.0 + 0.045 * age)
	return roundi(audience * _price_yield(clampf(float(game.get("price", 36)), 0.3, 250.0)))

func _price_yield(price: float) -> float:
	return price / (1.0 + pow(maxf(0.0, (price - 30.0) / 32.0), 1.45))


static func _milestone(data: Dictionary, id: String) -> void:
	if not id in data.milestones: data.milestones.append(id)

func _record_milestones(data: Dictionary) -> void:
	if data.store and not data.catalog.is_empty():
		var titles := catalog()
		if data.catalog.any(func(id: String) -> bool: return titles.has(id) and titles[id].ready):
			_milestone(data, "ACH_FOUNDRY_STOREFRONT")
	if int(data.totals.sales) > 0 or data.models.any(func(machine: Dictionary) -> bool: return int(machine.units) > 0):
		_milestone(data, "ACH_FOUNDRY_FIRST_UNIT")
	if data.region_units.values().filter(func(value: Variant) -> bool: return int(value) >= 1000).size() >= 3:
		_milestone(data, "ACH_FOUNDRY_THREE_MARKETS")
	for machine: Dictionary in data.models:
		if int(machine.units) <= 0 or int(machine.parent) <= 0 or int(machine.compatibility) == 0: continue
		var previous := model_by_id(data.models, int(machine.parent))
		if not previous.is_empty() and int(previous.units) > 0: _milestone(data, "ACH_FOUNDRY_SECOND_GEN")
	if data.reports.size() < 6: return
	var month: int = int(data.reports[0].month)
	for index in range(6):
		var report: Dictionary = data.reports[index]
		if int(report.month) != month - index or int(report.profit) <= 0 or int(report.arrears) != 0 or int(report.units) <= 0: return
	_milestone(data, "ACH_FOUNDRY_PROFIT")

func restore_milestones() -> void:
	if blocked: return
	_record_milestones(state)
	award_milestones()

func award_milestones() -> void:
	if bridge.has_method("foundry_award"):
		for id: String in state.milestones: bridge.foundry_award(id)
