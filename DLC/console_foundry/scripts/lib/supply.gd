extends RefCounted

# Fictional market parameters. Weight is total demand share before local price and product fit.
const REGIONS := {
	"east_asia": {"weight": 20, "area": "asia", "price": 108, "elastic": 1.04, "portable": 1.32, "premium": 1.02, "duty": 4, "cost": 93, "season": 1},
	"southeast_asia": {"weight": 9, "area": "asia", "price": 81, "elastic": 1.50, "portable": 1.35, "premium": 0.76, "duty": 8, "cost": 84, "season": 10},
	"south_asia": {"weight": 7, "area": "asia", "price": 74, "elastic": 1.63, "portable": 1.16, "premium": 0.72, "duty": 13, "cost": 81, "season": 9},
	"central_asia": {"weight": 4, "area": "eurasia", "price": 79, "elastic": 1.34, "portable": 1.12, "premium": 0.83, "duty": 9, "cost": 86, "season": 2},
	"western_europe": {"weight": 16, "area": "eu", "price": 116, "elastic": 1.05, "portable": 1.01, "premium": 1.20, "duty": 6, "cost": 116, "season": 11},
	"eastern_europe": {"weight": 6, "area": "eurasia", "price": 85, "elastic": 1.47, "portable": 1.07, "premium": 0.95, "duty": 8, "cost": 92, "season": 11},
	"north_america": {"weight": 17, "area": "americas", "price": 120, "elastic": 0.94, "portable": 0.91, "premium": 1.33, "duty": 5, "cost": 117, "season": 10},
	"latin_america": {"weight": 8, "area": "americas", "price": 77, "elastic": 1.48, "portable": 1.12, "premium": 0.81, "duty": 14, "cost": 90, "season": 11},
	"middle_east": {"weight": 5, "area": "eurasia", "price": 103, "elastic": 1.10, "portable": 0.91, "premium": 1.24, "duty": 7, "cost": 96, "season": 3},
	"africa": {"weight": 5, "area": "africa", "price": 69, "elastic": 1.66, "portable": 1.21, "premium": 0.73, "duty": 12, "cost": 85, "season": 11},
	"oceania": {"weight": 3, "area": "oceania", "price": 114, "elastic": 1.02, "portable": 1.04, "premium": 1.09, "duty": 5, "cost": 112, "season": 11},
}
const PLANTS := {
	"pilot": {"cap": 650, "months": 2, "price": 470000, "fixed": 16000, "savings": 0.87},
	"standard": {"cap": 1700, "months": 3, "price": 1070000, "fixed": 35500, "savings": 0.77},
	"volume": {"cap": 3500, "months": 4, "price": 2150000, "fixed": 67000, "savings": 0.70},
}
const CHANNELS := {
	"direct": {"margin": 0.06, "reach": 0.81, "fixed": 2500},
	"retail": {"margin": 0.18, "reach": 1.13, "fixed": 4600},
	"hybrid": {"margin": 0.13, "reach": 1.27, "fixed": 8800},
}
const FREIGHT := ["economy", "express"]
const FACTORY_MAX := 8
const SERVICE_FEES := [0, 3400, 8700]
const PROMO_FEES := [0, 6500, 16000]
const OEM_ORIGIN := "east_asia"
const DEFAULT_MARKET := {"enabled": false, "channel": "direct", "price": 100, "promo": 0, "service": 0, "route": "economy", "coverage": 120}

static func empty() -> Dictionary:
	var starter := DEFAULT_MARKET.duplicate()
	starter.enabled = true
	return {"factories": [], "markets": {OEM_ORIGIN: starter}, "lines": {}, "last": {}}

static func migrate(state: Dictionary) -> void:
	state.supply = empty()
	for machine: Dictionary in state.models:
		if int(machine.stock) > 0:
			line(state.supply, int(machine.id)).warehouse[OEM_ORIGIN] = int(machine.stock)

static func market(data: Dictionary, key: String) -> Dictionary:
	return data.markets.get(key, DEFAULT_MARKET)

static func line(data: Dictionary, id: int) -> Dictionary:
	var key := str(id)
	if not data.lines.has(key):
		data.lines[key] = {"plant": 0, "warehouse": {}, "retail": {}, "jobs": []}
	return data.lines[key]

static func factory(data: Dictionary, id: int) -> Dictionary:
	for plant: Dictionary in data.factories:
		if int(plant.id) == id: return plant
	return {}

static func plant_quote(region: String, tier: String) -> int:
	return roundi(int(PLANTS[tier].price) * int(REGIONS[region].cost) / 100.0)

static func throughput(plant: Dictionary) -> int:
	return roundi(int(PLANTS[plant.tier].cap) * (0.7 + 0.30 * int(plant.shifts)))

static func available(plant: Dictionary, month: int) -> int:
	if plant.is_empty() or not plant.active or month < int(plant.ready): return 0
	var used := int(plant.get("ordered", 0)) if int(plant.get("ordered_month", -1)) == month else 0
	return maxi(0, throughput(plant) - used)

static func reserve(plant: Dictionary, month: int, units: int) -> void:
	if plant.is_empty(): return
	var used := int(plant.get("ordered", 0)) if int(plant.get("ordered_month", -1)) == month else 0
	plant.ordered_month = month
	plant.ordered = used + units

static func order_quote(machine: Dictionary, plant: Dictionary, chips: bool) -> Dictionary:
	var cost := float(machine.bom)
	var lead := 1
	var scrap := 0.035
	var origin := OEM_ORIGIN
	if not plant.is_empty():
		origin = plant.region
		cost *= float(PLANTS[plant.tier].savings) * float(REGIONS[origin].cost) / 100.0 + 0.023 * int(plant.quality)
		scrap = clampf(0.059 + 0.020 * (int(plant.shifts) - 1) - 0.018 * int(plant.quality), 0.008, 0.14)
	else:
		cost *= 1.08
		lead = 2
	if chips: cost *= 1.25
	return {"cost": maxi(1, roundi(cost)), "lead": lead, "scrap": scrap, "origin": origin}

static func route_quote(origin: String, destination: String, mode: String, bom: int) -> Dictionary:
	if origin == destination: return {"lead": 1, "cost": 15}
	var nearby: bool = REGIONS[origin].area == REGIONS[destination].area
	var ground: bool = nearby or (origin == OEM_ORIGIN and destination == "central_asia") or (origin == "central_asia" and destination == OEM_ORIGIN)
	var lead := (1 if ground else 3) if mode == "economy" else 1
	var freight := (30 if ground else 59) if mode == "economy" else (56 if ground else 113)
	if origin == destination:
		return {"lead": 1, "cost": 14 if mode == "economy" else 30}
	return {"lead": lead, "cost": freight + roundi(bom * float(REGIONS[destination].duty) / 100.0)}

static func price(machine: Dictionary, region: Dictionary, policy: Dictionary) -> int:
	return maxi(1, roundi(int(machine.price) * int(region.price) * int(policy.price) / 10000.0))

static func demand(global_demand: float, machine: Dictionary, region_key: String, policy: Dictionary, month: int) -> int:
	var region: Dictionary = REGIONS[region_key]
	var fit := float(region.portable) if machine.kind == "handheld" else (float(region.premium) if machine.kind == "enthusiast" else 1.0)
	var price_fit := pow(100.0 / int(policy.price), float(region.elastic))
	var seasonal: bool = posmod(month, 12) + 1 == int(region.season)
	var result := global_demand * int(region.weight) / 100.0 * fit * price_fit * float(CHANNELS[policy.channel].reach)
	result *= (1.0 + 0.13 * int(policy.promo) + 0.06 * int(policy.service)) * (1.30 if seasonal else 1.0)
	return clampi(roundi(result), 0, 4500)

static func take_stock(pool: Dictionary, key: String, units: int) -> void:
	var remaining := int(pool.get(key, 0)) - units
	if remaining == 0: pool.erase(key)
	else: pool[key] = remaining

static func arrive(data: Dictionary, month: int) -> void:
	for book: Dictionary in data.lines.values():
		var pending := []
		for job: Dictionary in book.jobs:
			if int(job.arrive) > month:
				pending.append(job)
				continue
			var pool: Dictionary = book.warehouse if job.stage == "build" else book.retail
			pool[job.to] = int(pool.get(job.to, 0)) + int(job.units)
		book.jobs = pending

static func market_placement(book: Dictionary, region: String) -> int:
	var placed := int(book.retail.get(region, 0))
	for job: Dictionary in book.jobs:
		if job.stage == "ship" and job.to == region: placed += int(job.units)
	return placed

static func monthly_fees(data: Dictionary, month: int) -> int:
	var fees := 0
	for region: String in data.markets:
		var policy := market(data, region)
		if policy.enabled:
			fees += int(CHANNELS[policy.channel].fixed) + PROMO_FEES[int(policy.promo)] + SERVICE_FEES[int(policy.service)]
	for plant: Dictionary in data.factories:
		if month >= int(plant.ready):
			var full := int(PLANTS[plant.tier].fixed) * (0.8 + 0.2 * int(plant.shifts))
			fees += roundi(full * (1.0 if plant.active else 0.25))
	return fees

static func warehouse_total(book: Dictionary) -> int:
	var units := 0
	for amount in book.warehouse.values(): units += int(amount)
	return units

static func valid(data: Variant, models: Array) -> bool:
	if not data is Dictionary or not data.get("factories") is Array or data.factories.size() > FACTORY_MAX: return false
	if not data.get("markets") is Dictionary or not data.get("lines") is Dictionary or not data.get("last") is Dictionary: return false
	for index in data.factories.size():
		var plant: Variant = data.factories[index]
		if not plant is Dictionary or not plant.get("name") is String or plant.name.length() > 36 or not plant.get("active") is bool: return false
		if not REGIONS.has(plant.get("region")) or not PLANTS.has(plant.get("tier")): return false
		if not integer_between(plant.get("id"), index + 1, index + 1) or not integer_between(plant.get("ready"), 0, 1_000_000): return false
		if not integer_between(plant.get("shifts"), 1, 3) or not integer_between(plant.get("quality"), 0, 2): return false
		if not integer_between(plant.get("ordered_month", -1), -1, 1_000_000) or not integer_between(plant.get("ordered", 0), 0, 5600): return false
	for key in data.markets:
		if not REGIONS.has(key) or not valid_market(data.markets[key]): return false
	for key in data.last:
		var row: Variant = data.last[key]
		if not REGIONS.has(key) or not row is Dictionary: return false
		for metric in ["demand", "sold", "returns", "revenue", "shipped", "warranty"]:
			if not integer_between(row.get(metric), 0, 100_000_000): return false
	var machine_ids := {}
	for machine: Dictionary in models: machine_ids[str(int(machine.id))] = int(machine.stock)
	for key in data.lines:
		var book: Variant = data.lines[key]
		if not machine_ids.has(key) or not book is Dictionary or not integer_between(book.get("plant"), 0, data.factories.size()): return false
		if not book.get("jobs") is Array or book.jobs.size() > 4 * REGIONS.size() * REGIONS.size() + 6: return false
		var units := 0
		for pool in [book.get("warehouse"), book.get("retail")]:
			if not pool is Dictionary: return false
			for region in pool:
				if not REGIONS.has(region) or not integer_between(pool[region], 1, 12000): return false
				units += int(pool[region])
		for job in book.jobs:
			if not job is Dictionary or job.get("stage") not in ["build", "ship"] or not REGIONS.has(job.get("to")): return false
			if job.has("origin") and not REGIONS.has(job.origin): return false
			if not integer_between(job.get("units"), 1, 12000) or not integer_between(job.get("arrive"), 0, 1_000_000): return false
			units += int(job.units)
		if units != machine_ids[key]: return false
	for key in machine_ids:
		if machine_ids[key] > 0 and not data.lines.has(key): return false
	return true

static func valid_market(policy: Variant) -> bool:
	return policy is Dictionary and policy.get("enabled") is bool and CHANNELS.has(policy.get("channel")) and FREIGHT.has(policy.get("route")) and integer_between(policy.get("price"), 65, 155) and integer_between(policy.get("promo"), 0, 2) and integer_between(policy.get("service"), 0, 2) and integer_between(policy.get("coverage"), 50, 250)

static func integer_between(value: Variant, low: int, high: int) -> bool:
	return (value is int or value is float) and is_finite(float(value)) and float(value) >= low and float(value) <= high and floorf(float(value)) == float(value)
