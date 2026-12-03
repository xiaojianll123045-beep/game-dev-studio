extends RefCounted

const STORE_COST := 280000
const STOCK_MAX := 12000
const PRODUCTION_MAX := 4000
const PARTNER_MAX := 12
const CATALOG_MAX := 30
const MODEL_MAX := 24
const MODELS := {
	"home": {"research": 425000, "months": 3, "base_bom": 335, "target": 999, "audience": 1180, "age_loss": 0.079},
	"handheld": {"research": 345000, "months": 3, "base_bom": 270, "target": 799, "audience": 1280, "age_loss": 0.068},
	"enthusiast": {"research": 610000, "months": 4, "base_bom": 680, "target": 1699, "audience": 760, "age_loss": 0.091},
}
const DEALS := {
	"standard": {"cost": 0, "months": 3, "boost": 0, "exclusive": 0},
	"devkit": {"cost": 55000, "months": 2, "boost": 22, "exclusive": 0},
	"exclusive": {"cost": 155000, "months": 2, "boost": 32, "exclusive": 6},
}
const INCIDENTS := {
	"chips": {"cost": 58000, "damage": 0},
	"defect": {"cost": 96000, "damage": 9},
	"demand": {"cost": 39000, "damage": 5},
	"good": {"cost": 0, "damage": 0},
}

static func hardware_quote(spec: Dictionary, backward: bool) -> Dictionary:
	var family: Dictionary = MODELS[spec.kind]
	var power := int(spec.power)
	var cooling := int(spec.cooling)
	var quality := int(spec.quality)
	var strain := maxi(0, power * (2 if spec.kind == "handheld" else 1) - cooling - 1)
	return {
		"research": int(family.research) + power * 26000 + cooling * 16500 + quality * 22000 + (125000 if backward else 0),
		"months": int(family.months) + (1 if power >= 4 else 0) + (1 if backward else 0),
		"bom": int(family.base_bom) + power * 88 + cooling * 43 + quality * 32 + (27 if backward else 0),
		"watts": (7 + power * 4) if spec.kind == "handheld" else (32 + power * (22 if spec.kind == "home" else 36)),
		"returns": clampf(0.077 + 0.014 * strain - 0.011 * quality - 0.004 * cooling, 0.014, 0.21),
		"target": int(family.target), "strain": strain,
	}

static func market(month: int) -> Dictionary:
	var result := {}
	var offset := 0
	for family: String in MODELS:
		var age := posmod(month + offset * 7 + 5, 29)
		var pricing := 1.12 if age < 5 else (0.75 if age >= 22 else 0.98)
		var units_factor := 1.5 if age < 5 else (1.1 if age >= 22 else 1.22)
		result[family] = {"price": roundi(int(MODELS[family].target) * pricing), "units": roundi(int(MODELS[family].audience) * units_factor),
			"stage": "new" if age < 5 else ("sale" if age >= 22 else "steady"), "pressure": 0.85 if age < 5 else 1.0}
		offset += 1
	return result
