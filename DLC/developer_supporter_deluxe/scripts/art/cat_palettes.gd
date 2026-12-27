extends RefCounted

static func get_palette(coat_id: String) -> Dictionary:
	var fur := Color("f69936")
	var cream := Color("fff0cf")
	var stripe := Color("873313")
	var patch := stripe
	var eye := Color("ffc02d")
	match coat_id:
		"calico":
			fur = cream
			stripe = Color("ff7928")
			patch = Color("292735")
			eye = Color("44dc92")
		"black":
			fur = Color("292e3f")
			cream = Color("41485d")
			stripe = Color("313950")
			patch = Color("242937")
			eye = Color("ffdf35")
	return {
		"fur": fur, "stripe": stripe, "patch": patch, "bib": cream, "eye": eye,
		"band": stripe if coat_id != "black" else fur, "nose": Color("ff8898"), "ear": Color("f59295"), "pupil": Color("110f1b"),
		"shine": Color.WHITE, "collar": Color("ff1635"), "bell": Color("ffc43d")
	}
