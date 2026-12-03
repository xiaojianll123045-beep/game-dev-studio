extends RefCounted

# Recovery values for old or incomplete loose installations. JSON is read once per model.
const DEFAULTS := {
	"limits": {"studios": 8, "divisions": 6, "subsidiary_staff": 25, "resolutions": 24},
	"incorporation_fee": 45000, "monthly_cost_per_employee": 6500, "payout_percent": 30, "board_threshold": 250000,
	"department_budgets": {"technical": 120000, "quality": 0, "personnel": 30000, "publishing": 0},
	"structures": {"studio": {"authority": 0, "reserve": 3}, "functional": {"authority": 60000, "reserve": 3},
		"divisional": {"authority": 180000, "reserve": 3}, "group": {"authority": 300000, "reserve": 4}},
	"release": {"base_score": 50, "quality_points": 16, "base_demand": 5500, "fans_weight": 0.3,
		"cost_divisor": 12, "reference_score": 72, "score_exponent": 2.6},
	"projects": {"indie": {"months": 3, "cost": 90000, "staff": 3, "price": 38, "scale": 0.35},
		"premium": {"months": 5, "cost": 220000, "staff": 6, "price": 70, "scale": 0.65},
		"flagship": {"months": 7, "cost": 480000, "staff": 10, "price": 128, "scale": 1.0}}
}


static func read(path: String) -> Dictionary:
	var config := DEFAULTS.duplicate(true)
	var file := FileAccess.open(path, FileAccess.READ)
	var json := JSON.new()
	if file == null or json.parse(file.get_as_text()) != OK or not json.data is Dictionary:
		push_warning("Cannot read group balance from %s. Using built-in defaults." % path)
		return config
	_merge(config, json.data, "")
	return config


static func _merge(config: Dictionary, source: Dictionary, parent: String) -> void:
	for key: String in config:
		if not source.has(key):
			continue
		var value: Variant = source[key]
		var field := parent.path_join(key)
		if config[key] is Dictionary and value is Dictionary:
			_merge(config[key], value, field)
			continue
		if value is int or value is float:
			var number := float(value)
			var float_max := 100.0 if key != "scale" else 1.0
			if config[key] is float and is_finite(number) and (number > 0.0 or (key == "fans_weight" and number == 0.0)) and number <= float_max:
				config[key] = number
				continue
			var minimum := 0 if parent == "department_budgets" or key in ["authority", "payout_percent", "incorporation_fee", "monthly_cost_per_employee", "base_score", "quality_points"] else 1
			var maximum := 10000000 if parent == "department_budgets" else 2147483647
			match key:
				"reserve": maximum = 12
				"payout_percent", "base_score", "quality_points", "reference_score": maximum = 100
				"authority": maximum = 10000000
				"board_threshold": maximum = 50000000
				"subsidiary_staff": minimum = 3
			if config[key] is int and number >= minimum and number <= maximum and number == floorf(number):
				config[key] = int(number)
				continue
		push_warning("Invalid group balance field %s. Using its default." % field)
