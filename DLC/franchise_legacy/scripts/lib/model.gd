extends RefCounted

const B = preload("balance.gd")
var bridge: Object
var state := fresh()
var error := ""
var _read := ""
var _work_index := {}

func _init(host: Object) -> void:
	bridge = host

static func fresh() -> Dictionary:
	return {"schema": 1, "last": -1, "serial": 0, "series": [], "journal": [], "ending": {}}

func sync() -> void:
	var packed := str(bridge.gameplay_slot_get(B.SLOT))
	if packed == _read: return
	_read = packed
	error = ""
	state = fresh()
	if not packed.is_empty():
		var value: Variant = JSON.parse_string(packed)
		if valid_state(value):
			state = value
			for series: Dictionary in state.series:
				if not series.has("media_finished"):
					series.media_finished = _legacy_media_dates(series, false)
				if not series.has("media_profitable"):
					series.media_profitable = _legacy_media_dates(series, true)
		else: error = "bad_save"
	_reindex()

func _reindex() -> void:
	_work_index.clear()
	for series: Dictionary in state.series:
		for work: Dictionary in series.works:
			_work_index[work.id] = [series, work]

static func ints(row: Dictionary, fields: Array, min_value: int = 0) -> bool:
	for field: String in fields:
		var value: Variant = row.get(field)
		if not (value is int or value is float) or not is_finite(float(value)) or value != floorf(value) or value < min_value or value > 1e13:
			return false
	return true

static func strings(row: Dictionary, fields: Array) -> bool:
	for field: String in fields:
		if not row.get(field) is String or str(row[field]).length() > 240: return false
	return true

static func _legacy_media_dates(series: Dictionary, profitable: bool) -> Dictionary:
	var dates := {}
	for deal: Dictionary in series.deals:
		if not B.FAMILY.has(deal.kind) or deal.phase != "settled" or int(deal.period) < 3: continue
		if profitable and int(deal.cash_in) <= int(deal.cash_out): continue
		var family: String = B.FAMILY[deal.kind]
		var estimated_close := int(deal.due) + 2
		dates[family] = mini(int(dates.get(family, estimated_close)), estimated_close)
	return dates

static func valid_state(value: Variant) -> bool:
	if not value is Dictionary or value.get("schema") != 1 or not ints(value, ["last"], -1) or not ints(value, ["serial"]): return false
	if not value.get("series") is Array or value.series.size() > B.MAX_SERIES or not value.get("journal") is Array or value.journal.size() > 180 or not value.get("ending") is Dictionary: return false
	for id: String in value.ending:
		if not id in B.ENDINGS or not value.ending[id] is String: return false
	var ids := {}
	var works := {}
	for s: Variant in value.series:
		if not s is Dictionary or not strings(s, ["id", "name"]) or ids.has(s.id): return false
		ids[s.id] = true
		if not ints(s, ["born", "seen", "fans", "trust", "buzz", "fatigue", "cash_in", "cash_out", "game_net", "game_cost", "promo_until", "boost", "best_fans", "returned", "revived"], -1): return false
		if not s.get("resting") is bool or not s.get("audience") is Dictionary or not ints(s.audience, B.AUDIENCE): return false
		if not s.get("works") is Array or s.works.is_empty() or s.works.size() > B.MAX_WORKS or not s.get("deals") is Array or s.deals.size() > B.MAX_DEALS or not s.get("years") is Dictionary or not s.get("media") is Dictionary: return false
		for year: Variant in s.years.values():
			if not (year is int or year is float) or not is_finite(float(year)): return false
		for family: Variant in s.media:
			if not family in ["screen", "print", "tabletop"] or not ints(s.media, [family]): return false
		for field: String in ["media_finished", "media_profitable"]:
			if not s.has(field): continue
			if not s[field] is Dictionary: return false
			for family: Variant in s[field]:
				if not s.media.has(family) or not ints(s[field], [family]): return false
		for work: Variant in s.works:
			if not work is Dictionary or not strings(work, ["id", "title", "source", "kind", "focus"]) or works.has(work.id): return false
			works[work.id] = true
			if not ints(work, ["month", "target", "seen_net", "seen_cost", "score", "units", "fit"], -1) or not work.get("tested") is bool: return false
			if not work.kind in B.KIND + ["original"] or not work.focus in B.AUDIENCE: return false
		var contracts := {}
		for deal: Variant in s.deals:
			if not deal is Dictionary or not strings(deal, ["id", "kind", "mode", "region", "partner", "focus", "phase"]): return false
			if contracts.has(deal.id) or not deal.kind in B.RIGHTS + B.GOODS or not deal.mode in ["license", "joint", "sale", "stock", "preorder"] or not deal.region in B.REGION or not deal.partner in B.PARTNER or not deal.focus in B.AUDIENCE: return false
			contracts[deal.id] = true
			if not deal.phase in ["plan", "review", "scheduled", "selling", "settled", "cancelled", "sold", "returned"] or not ints(deal, ["signed", "due", "expiry", "rate", "advance", "cash_in", "cash_out", "quality", "quantity", "stock", "unit", "price", "gross", "period", "earned", "buyback", "hold"], -1): return false
			for field: String in ["exclusive", "approval", "reworked", "recall"]:
				if not deal.get(field) is bool: return false
			if deal.has("batch_receipts") and not ints(deal, ["batch_receipts"]): return false
	for row: Variant in value.journal:
		if not row is Dictionary or not strings(row, ["series", "type"]) or not ints(row, ["month", "income", "expense"]): return false
	return true

func _save(next: Dictionary, income: int = 0, expense: int = 0) -> String:
	if not error.is_empty(): return error
	var packed := JSON.stringify(next)
	if not bridge.franchise_commit(_read, packed, income, expense):
		return "money" if expense > int(bridge.franchise_cash()) + income else "write_failed"
	state = next
	_read = packed
	_reindex()
	offer_endings()
	return ""

func offer_endings() -> void:
	for id: String in state.ending:
		bridge.franchise_ending(id, str(state.ending[id]))

func month() -> int:
	return int(bridge.franchise_month())

func catalog() -> Array:
	return bridge.franchise_catalog()

func catalog_lookup() -> Dictionary:
	var result := {}
	for work: Dictionary in catalog(): result[work.id] = work
	return result

static func find(rows: Array, id: String) -> Dictionary:
	for row: Dictionary in rows:
		if row.id == id: return row
	return {}

func create(name: String, title_id: String) -> String:
	sync()
	name = name.strip_edges()
	if name.length() < 1 or name.length() > 32: return "name"
	if state.series.size() >= B.MAX_SERIES: return "limit"
	for series: Dictionary in state.series:
		if str(series.name).nocasecmp_to(name) == 0: return "name_taken"
	var title := find(catalog(), title_id)
	if title.is_empty() or not title.ready or _work_index.has(title_id): return "title"
	var next := state.duplicate(true)
	next.serial = int(next.serial) + 1
	var watchers := clampi(roundi(float(title.sales) * .125) + int(title.score) * 12, 100, 2_000_000)
	var audience := {}
	for tag: String in B.AUDIENCE: audience[tag] = 45 + B.seeded(title_id + tag, 27)
	var work := _work(title, "original", "mechanics", int(title.month), 0, false)
	var s := {"id": str(next.serial), "name": name, "born": int(title.month), "seen": month(),
		"fans": watchers, "best_fans": watchers, "trust": clampi(int(title.score), 20, 95), "buzz": 34,
		"fatigue": 0, "audience": audience, "works": [work], "deals": [], "years": {}, "media": {}, "media_finished": {}, "media_profitable": {},
		"cash_in": 0, "cash_out": 0, "game_net": 0, "game_cost": 0, "promo_until": -1, "boost": 0,
		"returned": -1, "revived": -1, "resting": false}
	next.series.append(s)
	return _save(next)

static func _work(row: Dictionary, kind: String, focus: String, target: int, fit: int, tested: bool) -> Dictionary:
	return {"id": str(row.id), "title": str(row.title), "source": str(row.source), "kind": kind, "focus": focus,
		"target": target, "month": int(row.month) if row.ready else -1, "tested": tested, "fit": fit,
		"score": int(row.score) if row.ready else -1, "units": int(row.sales), "seen_net": int(row.revenue), "seen_cost": int(row.cost)}

func fit(s: Dictionary, kind: String, focus: String, target: int, tested: bool) -> int:
	if not kind in B.KIND or not focus in B.AUDIENCE: return 0
	var value: int = int(s.audience[focus]) - int(s.fatigue) / 3
	if kind == "reboot" and target - latest(s) >= 36: value += 12
	if kind == "sequel": value += (int(s.trust) - 50) / 3
	if kind == "spinoff" and focus != "mechanics": value += 9
	if kind in ["restoration", "remake"] and target - int(s.born) >= 36: value += 8
	if tested: value += 11
	return clampi(value, 10, 95)

func link(series_id: String, title_id: String, kind: String, focus: String, target: int, tested: bool) -> String:
	sync()
	var next := state.duplicate(true)
	var s := find(next.series, series_id)
	var title := find(catalog(), title_id)
	if s.is_empty() or title.is_empty() or title.ready or _work_index.has(title_id): return "title"
	if s.works.size() >= B.MAX_WORKS: return "limit"
	if not kind in B.KIND or not focus in B.AUDIENCE or target < month() or target > month() + 36: return "terms"
	if not right_open(s, "games", "worldwide", month(), true): return "rights"
	var charge := B.TEST_COST if tested else 0
	if tested and target < month() + 1: return "test_time"
	s.works.append(_work(title, kind, focus, target, fit(s, kind, focus, target, tested), tested))
	_log(next, s, "test", 0, charge, month())
	return _save(next, 0, charge)

func remove_plan(series_id: String, work_id: String) -> String:
	sync()
	var next := state.duplicate(true)
	var s := find(next.series, series_id)
	if s.is_empty(): return "title"
	var work := find(s.works, work_id)
	if work.is_empty() or int(work.month) >= 0 or bool(catalog_lookup().get(work_id, {}).get("ready", false)): return "title"
	s.works.erase(work)
	return _save(next)

func rest(series_id: String) -> String:
	sync()
	var next := state.duplicate(true)
	var s := find(next.series, series_id)
	if s.is_empty(): return "title"
	s.resting = not s.resting
	return _save(next)

static func latest(s: Dictionary) -> int:
	var last := -1
	for work: Dictionary in s.works: last = maxi(last, int(work.month))
	return last

static func right_open(s: Dictionary, kind: String, region: String, current: int, exclusive: bool) -> bool:
	for deal: Dictionary in s.deals:
		if deal.kind != kind or not B.regions_overlap(deal.region, region): continue
		if deal.phase in ["returned", "cancelled"]: continue
		if deal.mode == "sale" or (deal.mode in ["license", "joint"] and int(deal.expiry) > current and (exclusive or deal.exclusive)):
			return false
	return true

func quote(s: Dictionary, kind: String, mode: String, region: String, partner: String, focus: String,
		term: int, rate: int, approval: bool, exclusive: bool) -> Dictionary:
	if not region in B.REGION or not partner in B.PARTNER or not focus in B.AUDIENCE: return {"error": "terms"}
	if not kind in B.RIGHTS or not mode in ["license", "joint", "sale"]: return {"error": "terms"}
	if not kind in B.MEDIA and mode != "sale": return {"error": "sale_only"}
	if term < 18 or term > 96 or rate < 5 or rate > 24: return {"error": "terms"}
	if kind == "games" and (!exclusive or region != "worldwide" or s.works.any(func(work: Dictionary) -> bool: return int(work.month) < 0)):
		return {"error": "pending_work"}
	if kind == "merch" and B.regions_overlap(region, "domestic"):
		for deal: Dictionary in s.deals:
			if deal.kind in B.GOODS and deal.phase in ["plan", "selling"]: return {"error": "stock"}
	if not right_open(s, kind, region, month(), exclusive or mode == "sale"): return {"error": "rights"}
	var data: Dictionary = B.MEDIA_DATA.get(kind, {"cost": 0, "months": 0, "unlock": 5500, "base": 560000, "reach": 0})
	if kind == "merch": data = {"cost": 0, "months": 0, "unlock": 2600, "base": 150000, "reach": 0}
	var tier := B.PARTNER.find(partner)
	if int(s.fans) < int(data.unlock) * (1.0 + .30 * tier) or int(s.trust) + int(s.buzz) < 43 + 12 * tier:
		return {"error": "eligibility", "threshold": ceili(int(data.unlock) * (1.0 + .30 * tier))}
	var reach := 1.0 if region == "worldwide" else (.57 if region == "domestic" else .49)
	var appeal := clampf(.42 + int(s.fans) / 80000.0 + int(s.buzz) / 180.0, .45, 2.7)
	var base := float(data.base) * reach * appeal * (1.0 + .28 * tier)
	var money := roundi(base * (.33 + .0018 * term) * (1.0 - .019 * (rate - 5)) * (.8 if approval else 1.0) * (1.0 if exclusive else .59))
	if mode == "joint": money = 0
	if mode == "sale": money = roundi(base * (.62 if approval else .91))
	var cost := roundi(int(data.cost) * (.44 + .15 * tier)) if mode == "joint" else 0
	return {"error": "", "cost": cost, "advance": money, "expected": roundi(base),
		"due": month() + int(data.months) + tier, "expiry": month() + term,
		"rate": mini(48, rate + 22) if mode == "joint" else rate, "buyback": roundi(money * (1.46 if approval else 1.95))}

static func _deal(serial: int, kind: String, mode: String, region: String, partner: String, focus: String, current: int) -> Dictionary:
	return {"id": str(serial), "kind": kind, "mode": mode, "region": region, "partner": partner, "focus": focus,
		"signed": current, "phase": "plan", "due": current, "expiry": -1, "rate": 0, "advance": 0,
		"cash_in": 0, "cash_out": 0, "quality": 0, "quantity": 0, "stock": 0, "unit": 0, "price": 0,
		"gross": 0, "period": 0, "earned": 0, "buyback": 0, "hold": -1, "batch_receipts": 0, "exclusive": false, "approval": false, "reworked": false, "recall": false}

func sign(series_id: String, kind: String, mode: String, region: String, partner: String, focus: String,
		term: int, rate: int, approval: bool, exclusive: bool) -> String:
	sync()
	var next := state.duplicate(true)
	var s := find(next.series, series_id)
	if s.is_empty(): return "title"
	if s.deals.size() >= B.MAX_DEALS: return "limit"
	var offer := quote(s, kind, mode, region, partner, focus, term, rate, approval, exclusive)
	if offer.error != "": return offer.error
	next.serial = int(next.serial) + 1
	var d := _deal(int(next.serial), kind, mode, region, partner, focus, month())
	d.due = offer.due
	d.expiry = -1 if mode == "sale" else offer.expiry
	d.approval = approval
	d.exclusive = exclusive or mode == "sale"
	d.rate = offer.rate
	d.advance = offer.advance
	d.cash_in = offer.advance
	d.cash_out = offer.cost
	d.buyback = offer.buyback
	d.gross = offer.expected
	d.phase = "sold" if mode == "sale" else "plan"
	if mode == "sale" and kind == "games":
		s.returned = -1
		s.revived = -1
	s.deals.append(d)
	_log(next, s, "signed", int(offer.advance), int(offer.cost), month())
	return _save(next, int(offer.advance), int(offer.cost))

func goods_quote(s: Dictionary, kind: String, quantity: int, price: int, preorder: bool, quality: bool) -> Dictionary:
	if not kind in B.GOODS or quantity < 100 or quantity > 50000 or price < 10 or price > 999: return {"error": "terms"}
	var item: Dictionary = B.GOODS_DATA[kind]
	if not right_open(s, "merch", "domestic", month(), true): return {"error": "rights"}
	if int(s.fans) < 300: return {"error": "eligibility", "threshold": 300}
	var demand := maxi(50, roundi(int(s.fans) * .065 * (int(s.audience[item.focus]) + int(s.buzz)) / 120.0 * pow(int(item.price) / float(price), .9)))
	var actual := mini(quantity, maxi(100, roundi(demand * 1.15))) if preorder else quantity
	var unit := roundi(int(item.unit) * (1.24 if quality else 1.0))
	return {"error": "", "demand": demand, "quantity": actual, "unit": unit, "cost": unit * actual + int(item.overhead), "due": month() + (3 if quality else 2)}

func order_goods(series_id: String, kind: String, quantity: int, price: int, preorder: bool, quality: bool) -> String:
	sync()
	var next := state.duplicate(true)
	var s := find(next.series, series_id)
	if s.is_empty(): return "title"
	if s.deals.size() >= B.MAX_DEALS: return "limit"
	for existing: Dictionary in s.deals:
		if existing.kind == kind and (existing.phase == "plan" or (existing.phase == "selling" and int(existing.stock) > 0)): return "stock"
	var offer := goods_quote(s, kind, quantity, price, preorder, quality)
	if offer.error != "": return offer.error
	next.serial = int(next.serial) + 1
	var mode := "preorder" if preorder else "stock"
	var d := _deal(int(next.serial), kind, mode, "domestic", "boutique", B.GOODS_DATA[kind].focus, month())
	d.due = offer.due
	d.unit = offer.unit
	d.price = price
	d.quantity = offer.quantity
	d.gross = offer.demand
	d.cash_out = offer.cost
	d.approval = quality
	s.deals.append(d)
	_log(next, s, "manufacture", 0, int(offer.cost), month())
	return _save(next, 0, int(offer.cost))

static func _log(next: Dictionary, s: Dictionary, type: String, income: int, expense: int, at: int) -> void:
	if income == 0 and expense == 0: return
	s.cash_in = int(s.cash_in) + income
	s.cash_out = int(s.cash_out) + expense
	add_year(s, at, income - expense)
	next.journal.push_front({"series": s.id, "type": type, "month": at, "income": income, "expense": expense})
	if next.journal.size() > 180: next.journal.pop_back()

static func add_year(s: Dictionary, at: int, amount: int) -> void:
	var year := str(at / 12)
	s.years[year] = int(s.years.get(year, 0)) + amount

func decision(series_id: String, deal_id: String, choice: String) -> String:
	sync()
	var next := state.duplicate(true)
	var s := find(next.series, series_id)
	if s.is_empty(): return "title"
	var d := find(s.deals, deal_id)
	if d.is_empty(): return "terms"
	var at := month()
	var charge := 0
	var event := choice
	match choice:
		"approve":
			if d.phase != "review": return "terms"
			d.phase = "scheduled"
			d.due = maxi(at + 1, int(d.due))
		"rework":
			if d.phase != "review" or d.reworked or int(d.expiry) <= at + 3: return "terms"
			charge = roundi(float(B.MEDIA_DATA[d.kind].cost) * (.11 if d.mode == "joint" else .035))
			d.phase = "plan"
			d.reworked = true
			d.due = maxi(int(d.due) + 2, at + 3)
			change_stat(s, "trust", 2)
		"delay":
			if d.phase != "scheduled" or int(d.hold) >= 0 or int(d.expiry) <= int(d.due) + 2: return "terms"
			d.hold = at
			d.due = int(d.due) + 2
		"cancel":
			if not d.phase in ["plan", "review", "scheduled"] or not d.kind in B.MEDIA: return "terms"
			charge = int(d.advance) + roundi(float(d.gross) * .035)
			d.phase = "cancelled"
			change_stat(s, "trust", -4)
		"buyback":
			if d.phase != "sold" or at < int(d.signed) + (12 if d.approval else 24): return "terms"
			charge = int(d.buyback)
			d.phase = "returned"
			if d.kind == "games": s.returned = at
			change_stat(s, "trust", 4)
		"clearance":
			if d.phase != "selling" or not d.kind in B.GOODS or int(d.stock) <= 0 or d.recall or int(d.hold) >= 0: return "terms"
			d.price = maxi(10, roundi(float(d.price) * .6))
			d.hold = at
		"recall":
			if not d.recall or d.phase != "selling": return "terms"
			charge = int(d.get("batch_receipts", d.cash_in)) + int(d.stock) * 4
			d.phase = "settled"
			d.stock = 0
			d.recall = false
			change_stat(s, "trust", 6)
		"repair":
			if not d.recall or d.phase != "selling": return "terms"
			charge = roundi(int(d.unit) * int(d.quantity) * .36)
			d.recall = false
			d.quality = 66
			d.hold = -1
			d.due = at + 1
			change_stat(s, "trust", 2)
		"restock":
			if not d.kind in B.GOODS or not d.phase in ["settled", "selling"] or int(d.stock) > 0 or d.recall or int(d.period) >= 2: return "terms"
			if not right_open(s, "merch", "domestic", at, true): return "rights"
			var batch := maxi(100, int(d.quantity) / 2)
			charge = batch * int(d.unit) + int(B.GOODS_DATA[d.kind].overhead) / 2
			d.quantity = batch
			d.hold = -1
			d.batch_receipts = 0
			d.phase = "plan"
			d.due = at + 2
			d.period = int(d.period) + 1
			change_stat(s, "fatigue", 3)
		_: return "terms"
	d.cash_out = int(d.cash_out) + charge
	_log(next, s, event, 0, charge, at)
	return _save(next, 0, charge)

static func change_stat(s: Dictionary, field: String, delta: int) -> void:
	s[field] = clampi(int(s[field]) + delta, 0, 100)

func close_month(at: int) -> String:
	sync()
	if not error.is_empty() or at <= int(state.last) or state.series.is_empty(): return error
	var next := state.duplicate(true)
	next.last = at
	var lookup := catalog_lookup()
	var income := 0
	for s: Dictionary in next.series:
		var known := latest(s)
		change_stat(s, "buzz", -3 if s.resting else -2)
		change_stat(s, "fatigue", -4 if s.resting else -2)
		var fan_loss := .001 if s.resting else .0025
		s.fans = maxi(60, int(roundi(int(s.fans) * (1.0 - fan_loss))))
		if at > int(s.promo_until): s.boost = 0
		for work: Dictionary in s.works:
			var live: Dictionary = lookup.get(work.id, {})
			if live.is_empty(): continue
			var net := maxi(0, int(live.revenue) - int(work.seen_net))
			var costs := maxi(0, int(live.cost) - int(work.seen_cost))
			work.seen_net = maxi(int(work.seen_net), int(live.revenue))
			work.seen_cost = maxi(int(work.seen_cost), int(live.cost))
			s.game_net = int(s.game_net) + net
			s.game_cost = int(s.game_cost) + costs
			add_year(s, at, net - costs)
			if not live.ready: continue
			var new_units := maxi(0, int(live.sales) - int(work.units))
			work.units = int(live.sales)
			if int(work.month) < 0:
				_register_launch(s, work, live, known)
				known = maxi(known, int(work.month))
			s.fans = mini(8_000_000, int(s.fans) + roundi(new_units * (.09 + int(work.score) / 1100.0)))
		for deal: Dictionary in s.deals:
			var receipts := _advance_deal(s, deal, at)
			if receipts <= 0: continue
			income += receipts
			if deal.kind in B.GOODS:
				deal.batch_receipts = int(deal.get("batch_receipts", deal.cash_in)) + receipts
			deal.cash_in = int(deal.cash_in) + receipts
			_log(next, s, "physical_sales" if deal.kind in B.GOODS else "royalties", receipts, 0, at)
		s.best_fans = maxi(int(s.best_fans), int(s.fans))
		_check_endings(next, s, at)
	return _save(next, income, 0)

static func _register_launch(s: Dictionary, work: Dictionary, live: Dictionary, prior: int) -> void:
	work.month = int(live.month)
	work.score = int(live.score)
	var fit_outcome := int(work.fit) if not work.tested or int(work.month) >= int(work.target) else int(work.fit) - 11
	var reception := (int(work.score) - 64) / 4 + (fit_outcome - 50) / 6
	var age := maxi(0, int(work.month) - prior)
	if work.kind == "spinoff":
		reception = maxi(reception, -3)
		change_stat(s, "fatigue", 5)
	else:
		change_stat(s, "fatigue", 15 if age < 16 else 5)
	if work.kind == "reboot" and age >= 36: change_stat(s, "fatigue", -14)
	change_stat(s, "trust", reception)
	change_stat(s, "buzz", 24 + reception)
	s.audience[work.focus] = clampi(int(s.audience[work.focus]) + reception + 5, 10, 100)
	if age >= 36 and prior >= 0 and int(s.returned) >= 0 and int(work.month) >= int(s.returned) and int(work.score) >= 76:
		s.revived = int(work.month)
	s.resting = false

static func _advance_deal(s: Dictionary, d: Dictionary, at: int) -> int:
	if d.phase in ["cancelled", "sold", "returned", "settled"]: return 0
	if d.kind in B.GOODS: return _advance_goods(s, d, at)
	if d.phase == "plan" and at >= int(d.due) - 2:
		var base := 45 + B.seeded(str(s.id) + str(d.id) + d.kind, 25)
		d.quality = clampi(base + 7 * B.PARTNER.find(d.partner) + (int(s.audience[d.focus]) - 50) / 4 + (14 if d.reworked else 0), 25, 99)
		d.phase = "review" if d.approval or d.mode == "joint" else "scheduled"
		# Players have time to read the sample even after a suspended save resumes.
		d.due = maxi(int(d.due), at + 2)
		return 0
	if d.phase == "review" and at >= int(d.due): d.phase = "scheduled"
	if d.phase == "scheduled" and at >= int(d.due):
		if at >= int(d.expiry):
			d.phase = "settled"
			return 0
		d.phase = "selling"
		d.period = 0
		var appeal := .25 + float(d.quality) / 85.0 + int(s.buzz) / 260.0
		d.gross = roundi(int(d.gross) * appeal * (.6 if not d.exclusive else 1.0))
		var reach := int(B.MEDIA_DATA[d.kind].reach)
		change_stat(s, "buzz", reach)
		change_stat(s, "trust", (int(d.quality) - 70) / 8)
		s.audience[d.focus] = clampi(int(s.audience[d.focus]) + reach / 3, 10, 100)
		s.fans = mini(8_000_000, int(s.fans) + roundi(reach * maxf(22, int(s.fans) * .005) * float(d.quality) / 85.0))
		s.promo_until = at + (4 if reach > 20 else 2)
		s.boost = maxi(int(s.boost), mini(37, reach + 5))
	if d.phase != "selling": return 0
	var period := int(d.period)
	var shares := [50, 80, 100]
	var earned := int(int(d.gross) * int(d.rate) * int(shares[clampi(period, 0, 2)]) / 10000)
	var payable := maxi(0, earned - maxi(int(d.advance), int(d.earned)))
	d.earned = earned
	d.period = period + 1
	if int(d.period) >= 3:
		d.phase = "settled"
		var family: String = B.FAMILY[d.kind]
		var profit := int(d.cash_in) + payable - int(d.cash_out)
		s.media[family] = maxi(int(s.media.get(family, 0)), maxi(0, profit))
		if not s.media_finished.has(family): s.media_finished[family] = at
		if profit > 0 and not s.media_profitable.has(family): s.media_profitable[family] = at
	return payable

static func _advance_goods(s: Dictionary, d: Dictionary, at: int) -> int:
	if d.phase == "plan" and at >= int(d.due):
		d.phase = "selling"
		d.stock = d.quantity
		d.quality = (78 if d.approval else 45) + B.seeded(str(s.id) + str(d.id) + str(d.period), 29)
		if int(d.quality) < 54:
			d.recall = true
			change_stat(s, "trust", -6)
			d.hold = at
	if d.phase != "selling" or at < int(d.due): return 0
	if d.recall:
		if at > int(d.hold) + 3:
			d.phase = "settled"
			d.stock = 0
			d.recall = false
			change_stat(s, "trust", -5)
		return 0
	var age := at - int(d.due)
	if int(d.stock) <= 0:
		d.phase = "settled"
		return 0
	if age >= 12 and int(d.hold) < 0: return 0
	if int(d.hold) >= 0 and age >= 12 and at >= int(d.hold) + 3:
		d.stock = 0
		d.phase = "settled"
		return 0
	var release_lift := 1.0 + int(s.boost) / 74.0
	var markdown := 1.45 if int(d.hold) >= 0 and int(d.quality) >= 68 else 1.0
	var orders := mini(int(d.stock), roundi(maxf(1.0, (float(d.gross) * .38 * release_lift * markdown) / (1.0 + age * .45))))
	d.stock = int(d.stock) - orders
	if int(d.stock) == 0: d.phase = "settled"
	return roundi(orders * int(d.price) * .86)

static func _check_endings(next: Dictionary, s: Dictionary, at: int) -> void:
	var mainline := 0
	var latest_newcomer := -1
	for work: Dictionary in s.works:
		if int(work.month) < 0: continue
		if work.kind in ["original", "sequel", "reboot"]: mainline += 1
		if work.kind != "original" and work.focus == "newcomers" and int(work.score) >= 75:
			latest_newcomer = maxi(latest_newcomer, int(work.month))
	var continuous_profit := true
	for year in range(at / 12 - 3, at / 12):
		continuous_profit = continuous_profit and int(s.years.get(str(year), 0)) > 0
	var held_since := maxi(int(s.born), int(s.returned))
	if at - held_since >= 120 and mainline >= 3 and continuous_profit and right_open(s, "games", "worldwide", at, true):
		_award(next, s, B.ENDINGS[0])
	var profitable_before_launch: Array = s.media_profitable.values().filter(func(settled: Variant) -> bool: return int(settled) < latest_newcomer)
	if s.media_finished.size() == 3 and latest_newcomer > int(s.media_finished.values().max()) and profitable_before_launch.size() >= 2:
		_award(next, s, B.ENDINGS[1])
	if int(s.revived) >= 0 and int(s.fans) >= int(s.best_fans) * .82:
		_award(next, s, B.ENDINGS[2])

static func _award(next: Dictionary, s: Dictionary, id: String) -> void:
	if not next.ending.has(id): next.ending[id] = s.name

func sales_factor(id: String, age: int, at: int) -> float:
	sync()
	if not _work_index.has(id): return 1.0
	var pair: Array = _work_index[id]
	var s: Dictionary = pair[0]
	var work: Dictionary = pair[1]
	var promotion := float(s.boost) / 100.0 if at <= int(s.promo_until) else 0.0
	if age == 0 and work.kind != "original":
		var expected := int(work.fit)
		if work.tested and at < int(work.target): expected -= 11
		var schedule_fit := .09 if absi(at - int(work.target)) <= 1 else 0.0
		return clampf(1.0 + (expected - 50) / 195.0 + (int(s.trust) - 50) / 220.0 + schedule_fit + promotion * .56, .72, 1.55)
	return 1.0 + promotion
