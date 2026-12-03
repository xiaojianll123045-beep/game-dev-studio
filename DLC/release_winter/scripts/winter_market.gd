extends RefCounted

const PLATFORMS := ["PC", "Console", "Mobile"]
const PRICES := ["budget", "standard", "premium"]
const CATALOGUE_SHARE := [1.0, 0.69, 0.36]
const UNIT_VALUE := [9.5, 21.0, 37.0]

# Each storefront and price band tracks active studios, their two-month pipeline,
# and releases still competing for attention. Returns influence the next cohort.
static func initial() -> Dictionary:
	return {"producers": 6.0, "active": 5.0, "pipeline": 2.0, "starts": 1.2, "entries": 0.0,
		"exits": 0.0, "margin": 1.0, "releases": 0.0, "stress": 0.0}

static func restore(value: Variant) -> Dictionary:
	var cells := {}
	for platform: String in PLATFORMS:
		for band in range(PRICES.size()):
			var id := key(platform, band)
			var cell := initial()
			var saved: Variant = value.get(id) if value is Dictionary else null
			if saved is Dictionary:
				for field in cell:
					var number: Variant = saved.get(field)
					if (number is float or number is int) and is_finite(float(number)):
						cell[field] = clampf(float(number), 0.0, 10000.0)
			cells[id] = cell
	return cells

static func price_band(price: float) -> int:
	if price < 30.0: return 0
	return 1 if price < 85.0 else 2

static func key(platform: String, band: int) -> String:
	return platform + "/" + PRICES[band]

static func wave(month: int) -> float:
	return float([0.86, 0.85, 0.95, 1.02, 0.96, 1.08, 1.00, 0.92, 1.05, 1.12, 1.25, 1.33][posmod(month, 12)])

static func roll(seed: String) -> float:
	return float(seed.sha256_buffer().decode_u32(0)) / 4294967296.0

static func feedback(rows: Array, month: int) -> float:
	var returns := 0.0
	var samples := 0
	for r: Dictionary in rows:
		if r.upcoming or int(r.month) != month: continue
		returns += clampf(float(r.sales) / (float(r.score) * 650.0 + 2000.0), 0.0, 1.65)
		samples += 1
	return returns / samples if samples > 0 else 1.0

static func advance(cells: Dictionary, month: int, rival_return: float) -> void:
	# Tool availability changes first. Capital only continues to enter if launches pay.
	var availability := clampf((month - 2.0) / 18.0, 0.0, 1.0)
	for platform: String in PLATFORMS:
		var traffic: float = {"PC": 1.0, "Console": 0.58, "Mobile": 1.13}[platform]
		for band in range(PRICES.size()):
			var id := key(platform, band)
			var cell: Dictionary = cells[id]
			var launches := float(cell.pipeline)
			var active := float(cell.active) * 0.77 + launches
			var demand := 34000.0 * traffic * float(CATALOGUE_SHARE[band]) * wave(month) * lerpf(0.73, 1.08, rival_return / 1.65)
			var per_release := demand / (8.0 + active + launches * 1.9)
			var cost := (5600.0 + band * 4300.0) * lerpf(1.0, 0.52, availability)
			var margin := clampf(per_release * float(UNIT_VALUE[band]) / cost, 0.0, 4.0)
			var stress := lerpf(float(cell.stress), clampf(1.0 - margin, 0.0, 1.0), 0.47)
			var studios := float(cell.producers)
			var exits := minf(studios, studios * (0.025 + 0.54 * stress))
			var entries := (0.18 + 7.6 * availability) * traffic * float(CATALOGUE_SHARE[band]) * clampf(margin - 0.60, 0.0, 1.40)
			studios = clampf(studios + entries - exits, 0.0, 180.0)
			var starts := studios * lerpf(0.20, 0.64, availability) * (0.82 + 0.36 * roll(id + str(month)))
			cell.merge({"producers": studios, "active": active, "pipeline": float(cell.starts), "starts": starts, "entries": entries,
				"exits": exits, "margin": margin, "releases": launches, "stress": stress}, true)

static func quote(cells: Dictionary, project: Dictionary, month: int, calendar: Array, imitators: float) -> Dictionary:
	var platform := str(project.get("platform", "PC"))
	var band := price_band(float(project.get("price", 50.0)))
	var channels: Array = PLATFORMS if platform == "All" else [platform if platform in PLATFORMS else "PC"]
	var season := wave(month)
	var crowd := 0.0
	var entries := 0.0
	var exits := 0.0
	var margin := 0.0
	var popularity := lerpf(0.69, 1.47, roll(str(project.genre))) * lerpf(0.87, 1.18, roll(str(project.theme)))
	for channel: String in channels:
		var cell: Dictionary = cells[key(channel, band)]
		for competing_band in range(PRICES.size()):
			var competing: Dictionary = cells[key(channel, competing_band)]
			var price_overlap := float([1.0, 0.29, 0.07][absi(band - competing_band)])
			crowd += (float(competing.active) * 0.34 + float(competing.releases) * 0.66) * price_overlap * popularity
		entries += float(cell.entries)
		exits += float(cell.exits)
		margin += float(cell.margin)
	var direct := 0.0
	for rival: Dictionary in calendar:
		if rival.studio == project.get("studio", "") and rival.name == project.get("name", ""): continue
		var age := month - int(rival.month)
		if age < -1 or age > 4 or rival.genre != project.genre: continue
		# The host records rival genre/theme and dates. No platform or price is assumed for a named release.
		var strength := 1.0 if rival.theme == project.theme else 0.27
		direct += strength * (0.5 if age == -1 else 1.0 / (1.0 + age * 0.65))
	crowd = crowd / channels.size() + direct * 2.6 + imitators
	return {"crowd": roundi(crowd), "reach": clampf(season / (1.0 + crowd * 0.23), 0.06, 1.09),
		"entries": entries / channels.size(), "exits": exits / channels.size(), "margin": margin / channels.size(), "direct": direct}
