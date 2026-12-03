extends RefCounted

const PRODUCTION := {"hand": 1.0, "code": 1.17, "art": 1.26, "core_art": 1.43}
const QUALITY := {"hand": 1.7, "code": 1.1, "art": -1.5, "core_art": -3.2}
const DETECTION := {"code": 0.002, "art": 0.075, "core_art": 0.20}
const AUDIENCES := ["players", "press", "store"]

static func restore(value: Variant) -> Dictionary:
	var group := {}
	for voice in AUDIENCES:
		var number: Variant = value.get(voice) if value is Dictionary else null
		group[voice] = clampf(float(number), 0, 100) if (number is int or number is float) and is_finite(float(number)) else 72.0
	return group

static func remember(group: Dictionary, players: float, press: float, store: float) -> void:
	group.players = clampf(float(group.players) + players, 0, 100)
	group.press = clampf(float(group.press) + press, 0, 100)
	group.store = clampf(float(group.store) + store, 0, 100)

static func has_generated_art(d: Dictionary) -> bool:
	return d.use in ["art", "core_art"]

static func conflicts(d: Dictionary) -> bool:
	return (d.pledge_made or d.disclosure == "pledge") and d.use != "hand"

static func scrutiny(d: Dictionary, memory: Dictionary, sales: int) -> float:
	if d.disclosure == "disclosed" and not conflicts(d) and (not has_generated_art(d) or d.filing == "filed"): return 0.0
	var exposure := 1.0 + minf(1.2, float(sales) / 25000) + minf(1.0, float(d.following) / 4200)
	var candid := 0.16 if d.disclosure == "disclosed" and not conflicts(d) else 1.0
	var breach := 2.3 if conflicts(d) else 1.0
	var review := 1.0 + maxf(0.0, (72.0 - float(memory.store)) / 90.0) if has_generated_art(d) and d.filing == "unfiled" else 1.0
	return minf(0.85, float(DETECTION[d.use]) * exposure * candid * breach * review)

static func conversion(d: Dictionary, memory: Dictionary) -> float:
	var value: float = {"hand": 1.12, "code": 1.07, "art": 0.97, "core_art": 0.83}[d.use]
	if has_generated_art(d) and d.disclosure != "disclosed": value += 0.03
	var strength := float(d.heat)
	value *= 1.0 - strength * (0.38 if conflicts(d) else (0.08 if d.use == "code" else 0.24))
	return value * lerpf(0.80, 1.08, float(memory.players) / 100.0)

static func coverage(d: Dictionary, memory: Dictionary) -> float:
	return lerpf(0.68, 1.12, float(memory.press) / 100.0) * (1.0 - float(d.heat) * 0.30)

static func refunds(d: Dictionary, score: float) -> float:
	var reaction := float(d.heat) * (0.14 if conflicts(d) else (0.065 if has_generated_art(d) else 0.022))
	return clampf(0.025 + (72.0 - score) / 500.0 + reaction, 0.017, 0.24)
