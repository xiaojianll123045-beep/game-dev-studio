extends RefCounted

const Supply = preload("supply.gd")
const STEP_COUNT := 4

static func next_step(state: Dictionary, month: int) -> Dictionary:
	if not state.store:
		return _step(1, "launch", "store", "store")
	if int(state.totals.sales) > 0:
		return _step(STEP_COUNT, "ledger", "reports", "complete", [int(state.totals.sales)])
	var prototype: Dictionary = {}
	var live: Array[Dictionary] = []
	for machine: Dictionary in state.models:
		if machine.status == "prototype": prototype = machine
		elif machine.status == "live": live.append(machine)
	if live.is_empty():
		if prototype.is_empty(): return _step(2, "hardware", "design", "design")
		if month < int(prototype.ready):
			return _step(3, "hardware", "lineup", "prototype", [prototype.name, int(prototype.ready) - month])
		return _step(3, "hardware", "batch", "launch", [prototype.name])
	var supply: Dictionary = state.supply
	var active_markets: Array = supply.markets.keys().filter(func(region: String) -> bool: return bool(supply.markets[region].enabled))
	if active_markets.is_empty():
		return _step(4, "regions", "markets", "closed")
	var warehouse := 0
	var in_production := 0
	var in_transit := 0
	var on_shelves := 0
	for machine in live:
		var line: Dictionary = supply.lines.get(str(int(machine.id)), {})
		if line.is_empty(): continue
		warehouse += Supply.warehouse_total(line)
		for region in active_markets:
			on_shelves += int(line.retail.get(region, 0))
		for job: Dictionary in line.jobs:
			if job.stage == "build": in_production += int(job.units)
			elif job.to in active_markets: in_transit += int(job.units)
	if on_shelves > 0: return _step(4, "regions", "markets", "shelves", [on_shelves])
	if in_transit > 0: return _step(4, "regions", "markets", "transit", [in_transit])
	if warehouse > 0: return _step(4, "regions", "markets", "warehouse", [warehouse])
	if in_production > 0: return _step(4, "factories", "queue", "production", [in_production])
	return _step(4, "lifecycle", "", "stock_empty")

static func _step(index: int, target_page: String, section: String, key: String, values: Array = []) -> Dictionary:
	return {"index": index, "page": target_page, "section": section, "key": key, "values": values}
