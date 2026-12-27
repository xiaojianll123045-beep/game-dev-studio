extends RefCounted

static func get_plaid_descriptor() -> Dictionary:
	return {
		"shirt_color": Color("ff4437"), "shirt_pattern": "plaid", "shirt_accent": Color("112e60"),
		"pants_color": Color("213653"), "jacket_color": Color("213653"), "has_jacket": false,
		"tie_color": Color.TRANSPARENT, "sunglasses": false, "sunglasses_tint": Color("182129"),
		"frame_color": Color("302620"), "metallic_frame": false
	}

static func get_gold_suit_descriptor() -> Dictionary:
	return {
		"shirt_color": Color("fff6de"), "shirt_pattern": "solid", "shirt_accent": Color("e6d7b6"),
		"pants_color": Color("141924"), "jacket_color": Color("202944"), "has_jacket": true,
		"tie_color": Color("bd2141"), "sunglasses": true, "sunglasses_tint": Color("111729"),
		"frame_color": Color("ffcf36"), "metallic_frame": true
	}
