extends RefCounted

const SLOT := "franchise_legacy"
const MAX_SERIES := 12
const MAX_WORKS := 100
const MAX_DEALS := 120
const TEST_COST := 4500
const KIND := ["sequel", "spinoff", "restoration", "remake", "reboot"]
const AUDIENCE := ["mechanics", "characters", "story", "newcomers"]
const REGION := ["domestic", "overseas", "worldwide"]
const PARTNER := ["boutique", "established", "major"]
const MEDIA := ["animation", "film", "books", "tabletop"]
const RIGHTS := MEDIA + ["games", "merch"]
const FAMILY := {"animation": "screen", "film": "screen", "books": "print", "tabletop": "tabletop"}
const MEDIA_DATA := {
	"animation": {"cost": 180000, "months": 8, "base": 340000, "unlock": 8500, "reach": 24},
	"film": {"cost": 520000, "months": 13, "base": 950000, "unlock": 40000, "reach": 34},
	"books": {"cost": 22000, "months": 3, "base": 47000, "unlock": 600, "reach": 9},
	"tabletop": {"cost": 58000, "months": 5, "base": 115000, "unlock": 3600, "reach": 14},
}
const GOODS := ["artbook", "figure", "soundtrack", "collector"]
const GOODS_DATA := {
	"artbook": {"unit": 22, "overhead": 4200, "price": 69, "focus": "story"},
	"figure": {"unit": 43, "overhead": 9800, "price": 129, "focus": "characters"},
	"soundtrack": {"unit": 13, "overhead": 3100, "price": 49, "focus": "newcomers"},
	"collector": {"unit": 78, "overhead": 15500, "price": 199, "focus": "mechanics"},
}
const ENDINGS := ["ending_franchise_independent", "ending_franchise_media", "ending_franchise_return"]

static func regions_overlap(a: String, b: String) -> bool:
	return a == b or a == "worldwide" or b == "worldwide"

static func seeded(key: String, range_size: int) -> int:
	return (hash(key) & 0x7fffffff) % range_size
