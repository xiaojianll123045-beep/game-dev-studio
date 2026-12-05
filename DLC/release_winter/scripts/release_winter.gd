extends Node

const Market = preload("winter_market.gd")
const Audience = preload("winter_audience.gd")

const ID := "release_winter"
const USE := ["hand", "code", "art", "core_art"]
const DISCLOSURE := ["quiet", "disclosed", "pledge"]
const FILINGS := ["unfiled", "filed"]
const PREVIEW := ["closed", "public", "late"]
const RUMOR_KEY := "release_winter.handmade_rumor"
const COST := {"budget": 7500, "verified": 13000, "replace": 11000, "showcase": 2500, "mentor": 1800}

var dlc_folder := ""
var bridge: Object
var state: Dictionary
var words: Dictionary
var notices := {}
var blocked := false

class Notice extends RefCounted:
	var owner: Node
	var id: String
	var incident: String
	func pending() -> bool:
		return is_instance_valid(owner) and owner.has_notice(id) and owner.row(id).incident == incident
	func open() -> bool:
		if not pending(): return false
		if owner.row(id).incident == "false": return owner.resolve(id, "proof")
		owner.open_desk()
		return false

func OnLoad(_game: Node, host: Object) -> void:
	if _game == null or host == null or not host.has_method("dlc_api_version") or not host.studio_session_ready(): return
	bridge = host
	for spec in [["game.review", _review], ["game.production_speed", _speed],
		["game.monthly_demand", _demand], ["game.sales_payout_delay", _payout],
		["game.marketing_applied", _marketing], ["game.sales_booked", _sales_booked], ["game.release_hold", _release_hold], ["game.refund_rate", _refunds],
		["rival.game_duration", _rival_duration], ["rival.release_demand", _rival_sales],
		["month.IndustryNews", _on_month], ["month.CompetitorTick", _on_competition]]:
		bridge.gameplay_hook(spec[0], "after", spec[1], 40)
	if bridge.has_method("studio_register_localized_app"):
		bridge.studio_register_localized_app(ID, text_for("zh", "title"), text_for("en", "title"), open_desk, desktop_title)
	elif bridge.has_method("studio_register_desktop_app"):
		bridge.studio_register_desktop_app(ID, text_for("zh", "title"), text_for("en", "title"), open_desk)
	bridge.studio_register_panel(ID, "more", _add_menu)
	bridge.studio_register_panel(ID, "project", _add_project)
	bridge.studio_register_panel(ID, "sales", _add_sales)
	bridge.studio_register_panel(ID, "calendar", _add_calendar)
	bridge.studio_on_restore(ID, restore_slot)
	restore_slot()

func desktop_title() -> String:
	return t("title")

func t(key: String) -> String:
	return text_for(str(bridge.get_lang()), key)

func text_for(language: String, key: String) -> String:
	if not words.has(language): words[language] = _load_text(language)
	return words[language].get(key, key)

func _load_text(language: String) -> Dictionary:
	var table := {}
	var priority := ["zh", "en"] if language not in ["zh", "zh_TW", "lzh"] else ["en", "zh"]
	if language not in priority: priority.append(language)
	for code: String in priority:
		var file := dlc_folder.path_join("ui_%s.json" % code)
		if not FileAccess.file_exists(file): continue
		var entries: Variant = JSON.parse_string(FileAccess.get_file_as_string(file))
		if not entries is Dictionary: continue
		for key in entries:
			if entries[key] is String and not entries[key].strip_edges().is_empty():
				table[key] = entries[key]
	return table

func defaults() -> Dictionary:
	return {"use": "hand", "disclosure": "quiet", "filing": "unfiled", "file_month": -2, "resubmit": false, "preview": "closed", "vendor": "none", "delivery": -1, "revision_until": -1, "preview_month": -1, "showcase_month": -1, "feedback": 0,
		"following": 0, "imitators": 0.0, "heat": 0.0, "pledge_made": false, "incident_loss": false,
		"first_orders": 0, "first_refunds": 0, "booked_net": 0.0, "orders": 0, "refunds": 0, "first_cover": 1.0,
		"first_followers": 0,
		"incident": "none", "probe": -1, "started": -1, "art_replaced": false, "showcase": false,
		"production_locked": false, "demo_published": false, "notice_expiry": -1, "first_month": -1, "first_supply": 0, "first_reach": 1.0, "first_conversion": 1.0, "break_even": 0, "spending": 0}

func restore_slot() -> void:
	notices.clear()
	blocked = false
	state = {"schema": 2, "last_month": -1, "mentor": false, "training": 0, "training_month": -1,
		"market_month": -1, "market": Market.restore(null), "audience": Audience.restore(null), "titles": {}}
	var raw: String = bridge.gameplay_slot_get(ID)
	if raw.is_empty(): return
	var parsed: Variant = JSON.parse_string(raw)
	if not parsed is Dictionary or not parsed.get("titles") is Dictionary:
		blocked = true
		return
	var schema: Variant = parsed.get("schema")
	if not (schema is int or schema is float) or (float(schema) != 1.0 and float(schema) != 2.0):
		blocked = true
		return
	state.last_month = saved_month(parsed.get("last_month"))
	state.mentor = parsed.get("mentor", false) == true
	state.training_month = saved_month(parsed.get("training_month"))
	state.market_month = saved_month(parsed.get("market_month"))
	state.market = Market.restore(parsed.get("market"))
	state.audience = Audience.restore(parsed.get("audience"))
	var training: Variant = parsed.get("training")
	if training is float or training is int: state.training = clampi(int(training), 0, 6)
	for id in parsed.titles:
		if not parsed.titles[id] is Dictionary: continue
		var data: Dictionary = parsed.titles[id]
		var saved := defaults()
		for k in saved.keys():
			var value: Variant = data.get(k, saved[k])
			if saved[k] is int and (value is int or value is float) and is_finite(float(value)):
				saved[k] = int(value)
			elif saved[k] is float and (value is int or value is float) and is_finite(float(value)):
				saved[k] = float(value)
			elif typeof(value) == typeof(saved[k]):
				saved[k] = value
		if str(saved.use) not in USE: saved.use = "hand"
		if str(saved.disclosure) not in DISCLOSURE: saved.disclosure = "quiet"
		if str(saved.preview) not in PREVIEW: saved.preview = "closed"
		if str(saved.filing) not in FILINGS: saved.filing = "unfiled"
		if int(schema) == 1:
			saved.pledge_made = saved.disclosure == "pledge"
			saved.heat = 0.62 if saved.incident in ["false", "confirmed"] else (0.30 if saved.incident == "question" else 0.0)
			saved.preview_month = int(saved.started) if saved.demo_published else -1
			saved.showcase_month = int(bridge.get_month()) if saved.showcase else -1
		saved.heat = clampf(float(saved.heat), 0.0, 1.0)
		saved.first_reach = clampf(float(saved.first_reach), 0.0, 1.3)
		saved.following = clampi(int(saved.following), 0, 5200)
		saved.imitators = clampf(float(saved.imitators), 0.0, 5.0)
		state.titles[id] = saved
	_restore_notices.call_deferred()

func saved_month(value: Variant) -> int:
	return clampi(int(value), -1, int(bridge.get_month())) if value is int or value is float else -1

func save_state() -> bool:
	return not blocked and bridge.gameplay_slot_set(ID, JSON.stringify(state))

func row(id: String) -> Dictionary:
	return state.titles.get(id, defaults())

func tracked(id: String) -> Dictionary:
	if not state.titles.has(id): state.titles[id] = defaults()
	return state.titles[id]

func titles() -> Array:
	return (Array(bridge.studio_games(false)) + Array(bridge.studio_games(true))).filter(func(p: Dictionary) -> bool: return p.market_title)

func chance(id: String, tag: String, month: int) -> float:
	return float(("%s|%s|%d" % [id, tag, month]).sha256_buffer().decode_u32(0)) / 4294967296.0

func market(project: Dictionary, month: int) -> Dictionary:
	var calendar := Array(bridge.studio_rival_calendar())
	var cells: Dictionary = state.market.duplicate(true)
	# A quote never advances the live economy. Long-standing saves use the mature-market regime.
	for tick in range(maxi(int(state.market_month) + 1, month - 72), month + 1):
		Market.advance(cells, tick, Market.feedback(calendar, tick) if tick < int(bridge.get_month()) else 1.0)
	var d := row(str(project.get("id", "")))
	var copycats := float(d.imitators)
	if d.demo_published and d.preview == "public" and d.preview_month >= 0 and month >= int(d.preview_month) + 2 and not project.get("released", false):
		copycats = maxf(copycats, minf(4.0, float(d.following) / 950.0))
	return Market.quote(cells, project, month, calendar, copycats)

func _on_competition(_point: String, args: Dictionary, ran: Variant) -> void:
	if blocked or not ran or int(args.month) <= int(state.market_month): return
	var calendar := Array(bridge.studio_rival_calendar())
	for tick in range(maxi(int(state.market_month) + 1, int(args.month) - 72), int(args.month) + 1):
		Market.advance(state.market, tick, Market.feedback(calendar, tick))
	state.market_month = int(args.month)
	save_state()

func _review(_point: String, p: Dictionary, score: float) -> float:
	if blocked or not p.market_title: return score
	var d := row(str(p.id))
	return clampf(score + float(Audience.QUALITY[d.use]) + minf(2.5, float(d.feedback) * 0.8), 0.0, 100.0)

func _speed(_point: String, p: Dictionary, value: float) -> float:
	if blocked or not p.market_title or value <= 0.0: return value
	var d := tracked(str(p.id))
	if not d.production_locked:
		d.production_locked = true
		save_state()
	var training_factor := 0.92 if int(state.training_month) == int(bridge.get_month()) else (1.10 if int(state.training) >= 6 else 1.0)
	return value * float(Audience.PRODUCTION[d.use]) * (1.12 if d.vendor == "accepted" else 1.0) * training_factor

func conversion(d: Dictionary) -> float:
	return Audience.conversion(d, state.audience)

func coverage(d: Dictionary, month: int) -> float:
	var slot := int(d.showcase_month) == month and not Audience.has_generated_art(d) and float(d.heat) < 0.45
	return Audience.coverage(d, state.audience) * (1.32 if slot else 1.0)

func _demand(_point: String, p: Dictionary, value: float) -> float:
	if blocked: return value
	var m := market(p, int(p.month))
	var d := row(str(p.id))
	var weight := 1.0 if int(p.age) == 0 else 0.62
	var interest := minf(0.55, float(d.following) / 8200.0) if int(p.age) == 0 else 0.0
	var reach := lerpf(1.0, float(m.reach), weight)
	var discovery := 1.0 if int(p.age) == 0 else lerpf(0.45, 1.0, sqrt(float(d.first_reach)))
	return value * discovery * (reach + interest * sqrt(reach)) * lerpf(1.0, coverage(d, int(p.month)), weight) * conversion(d)

func _payout(_point: String, p: Dictionary, value: float) -> float:
	if blocked: return value
	var d := row(str(p.id))
	var audit: bool = Audience.has_generated_art(d) and d.filing != "filed" and d.incident in ["question", "confirmed"]
	return maxf(2.0 if audit else 1.0, value)

func _sales_booked(_point: String, p: Dictionary, _value: Variant) -> void:
	if blocked: return
	var d := tracked(str(p.id))
	d.orders += int(p.orders)
	d.refunds += int(p.refunds)
	d.booked_net += float(p.net)
	if int(p.age) == 0:
		var m := market(p, int(p.month))
		d.first_month = int(p.month)
		d.first_supply = int(m.crowd)
		d.first_reach = float(m.reach)
		d.first_conversion = conversion(d)
		d.first_cover = coverage(d, int(p.month))
		d.first_orders = int(p.orders)
		d.first_refunds = int(p.refunds)
		d.first_followers = int(d.following)
		if float(p.net_per_paid_copy) > 0.0:
			d.break_even = ceili((float(p.cost) + float(p.marketing_budget) + float(d.spending)) / float(p.net_per_paid_copy))
	# A successful, verifiable launch earns back standing over multiple projects.
	if int(p.age) == 0 and int(p.orders) >= 60 and float(p.score) >= 75.0 and float(d.heat) < 0.25 and not Audience.conflicts(d):
		var credited: bool = not Audience.has_generated_art(d) or d.disclosure == "disclosed"
		if credited: Audience.remember(state.audience, 2.4, 2.0, 0.7 if d.filing == "filed" else 0.0)
	save_state()

func _release_hold(_point: String, p: Dictionary, value: float) -> float:
	if blocked: return value
	var d := row(str(p.id))
	var month := int(bridge.get_month())
	if int(d.revision_until) > month: return 1.0
	if not d.resubmit or not Audience.has_generated_art(d): return value
	return 1.0 if d.filing != "filed" or int(d.file_month) >= month else value

func _refunds(_point: String, p: Dictionary, value: float) -> float:
	return value if blocked else maxf(value, Audience.refunds(row(str(p.id)), float(p.score)))

func publish_preview(p: Dictionary, d: Dictionary, month: int) -> void:
	if d.demo_published: return
	d.demo_published = true
	d.preview_month = month
	d.started = month
	if d.disclosure == "pledge": d.pledge_made = true
	var projected := market(p, month)
	d.following = roundi(240 + 1500 * float(projected.reach) + clampf(float(p.marketing_hype), 0.0, 160.0) * 4)

func _marketing(_point: String, p: Dictionary, _value: Variant) -> void:
	if blocked or p.action != "dev.marketing_demo": return
	var d := tracked(str(p.id))
	d.preview = "public" if d.preview == "closed" else d.preview
	publish_preview(p, d, int(p.month))
	save_state()

func _rival_duration(_point: String, p: Dictionary, value: float) -> float:
	if blocked: return value
	var aggressive: bool = p.strategy in ["Aggressive", "Copycat"]
	var month := int(p.month)
	var m := market(p, month)
	var uptake := clampf(float(month) / 32.0 + (0.18 if aggressive else 0.05) - maxf(0.0, 1.0 - float(m.margin)) * 0.32, 0.0, 0.87)
	return value * 0.64 if chance(str(p.studio), "rival_uses_ai", month / 12) < uptake else value

func _rival_sales(_point: String, p: Dictionary, value: float) -> float:
	if blocked: return value
	var m := market(p, int(p.month))
	return value * lerpf(1.0, float(m.reach), 0.78)

func has_notice(id: String) -> bool:
	return not blocked and row(id).incident in ["false", "question", "confirmed"]

func _notice(p: Dictionary, important: bool) -> void:
	var id := str(p.id)
	if not has_notice(id): return
	var incident := str(row(id).incident)
	var notice_key := id + ":" + incident
	var ctx: Notice = notices.get(notice_key)
	if ctx == null:
		ctx = Notice.new()
		ctx.owner = self
		ctx.id = id
		ctx.incident = incident
		notices[notice_key] = ctx
	bridge.studio_queue_notice(ID + ":" + id + ":" + incident, t("news_" + incident), t("news_" + incident + "_detail") % p.name,
		t("proof") if incident == "false" else t("open"), ctx.pending, ctx.open, important)

func _restore_notices() -> void:
	for p: Dictionary in titles(): _notice(p, false)

func _on_month(_point: String, args: Dictionary, ran: Variant) -> void:
	if blocked or not ran: return
	var month := int(args.month)
	if month <= int(state.last_month): return
	state.last_month = month
	var projects := titles()
	if state.mentor and int(state.training) < 6 and projects.any(func(p: Dictionary) -> bool: return not p.released and p.phase == "Developing") and pay("mentor", t("training_ledger")):
		state.training = int(state.training) + 1
		state.training_month = month
	for p: Dictionary in projects:
		var d := tracked(str(p.id))
		if p.released and int(p.age) > 10 and not has_notice(str(p.id)) and float(d.heat) <= 0.01: continue
		if not p.released: advance_project(p, d, month)
		advance_incident(p, d, month)
	save_state()

func advance_project(p: Dictionary, d: Dictionary, month: int) -> void:
	var id := str(p.id)
	if int(d.delivery) >= 0 and int(d.delivery) <= month:
		d.delivery = -1
		d.vendor = "disputed" if d.vendor == "budget" and chance(id, "vendor", month) < 0.29 else "accepted"
	var progress := float(p.progress)
	if not d.demo_published:
		if (d.preview == "public" and progress >= 0.55) or (d.preview == "late" and progress >= 0.90):
			publish_preview(p, d, month)
		elif d.preview == "closed" and progress >= 0.30 and int(d.feedback) < 3:
			d.feedback = int(d.feedback) + 1
	elif month > int(d.preview_month) and int(d.following) > 0:
		var elapsed := month - int(d.preview_month)
		if elapsed <= 3 and float(d.heat) < 0.4:
			d.following = mini(5200, int(d.following) + roundi(750.0 * float(market(p, month).reach)))
		elif elapsed > 4 or float(d.heat) >= 0.4:
			d.following = roundi(float(d.following) * 0.81)
		if d.preview == "public" and elapsed >= 2:
			d.imitators = minf(5.0, float(d.imitators) + float(d.following) / 2200.0)

func advance_incident(p: Dictionary, d: Dictionary, month: int) -> void:
	var id := str(p.id)
	if d.incident == "question" and month > int(d.probe):
		var detection := 0.32 if d.use == "code" else 0.68
		if chance(id, "proof", int(d.probe)) < detection:
			d.incident = "confirmed"
			d.heat = 0.92 if Audience.conflicts(d) else (0.34 if d.use == "code" else 0.71)
			d.notice_expiry = month + (2 if d.use == "code" else 5)
			if not p.released and Audience.has_generated_art(d) and d.filing != "filed": d.resubmit = true
			remember_incident(d, 1.0)
			_notice(p, false)
		else:
			d.incident = "faded"
			d.heat *= 0.35
		return
	if d.incident != "none":
		if float(d.heat) > 0.0: d.heat = maxf(0.0, float(d.heat) - (0.085 if d.incident == "confirmed" else 0.14))
		if int(d.notice_expiry) >= 0 and month >= int(d.notice_expiry): d.incident = "faded"
		return
	if not (p.released or d.demo_published): return
	if d.use == "hand":
		if chance(id, "rumor", month) < (0.13 if d.demo_published else 0.10) and bridge.studio_claim_profile_event(RUMOR_KEY):
			d.incident = "false"
			d.heat = 0.5
			d.notice_expiry = month + 3
			save_state()
			_notice(p, true)
	elif chance(id, "inquiry", month) < Audience.scrutiny(d, state.audience, int(p.sales)):
		d.incident = "question"
		d.probe = month
		d.heat = 0.12 if d.use == "code" else 0.42
		_notice(p, false)

func remember_incident(d: Dictionary, scale: float) -> void:
	if d.incident_loss: return
	d.incident_loss = true
	var breach := Audience.conflicts(d)
	var penalty := scale * (13.0 if breach else (0.9 if d.use == "code" else 5.0))
	var store_penalty := 14.0 * scale if Audience.has_generated_art(d) and d.filing == "unfiled" else 0.0
	Audience.remember(state.audience, -penalty, -penalty * 1.3, -store_penalty)
	bridge.set_trust(maxf(0.0, float(bridge.get_trust()) - penalty * 0.48))

func resolve(id: String, action: String) -> bool:
	if blocked or not state.titles.has(id): return false
	var d := row(id)
	match action:
		"proof":
			if d.incident != "false": return false
			d.incident = "cleared"
			d.heat = 0.0
			d.notice_expiry = -1
		"disclose":
			if d.incident not in ["question", "confirmed"]: return false
			remember_incident(d, 0.50)
			d.incident = "disclosed_late"
			if Audience.has_generated_art(d) and d.filing == "unfiled": d.resubmit = true
			d.disclosure = "disclosed"
			d.heat *= 0.65
			d.notice_expiry = int(bridge.get_month()) + 3
		"replace":
			if d.incident not in ["question", "confirmed", "disclosed_late"] or not Audience.has_generated_art(d): return false
			var projects := titles().filter(func(p: Dictionary) -> bool: return p.id == id)
			if projects.is_empty() or not pay("replace", str(projects[0].name)): return false
			remember_incident(d, 0.25)
			d.spending += COST.replace
			if not projects[0].released: d.revision_until = int(bridge.get_month()) + 1
			d.use = "code"
			d.art_replaced = true
			d.incident = "replaced"
			d.heat *= 0.46
			d.notice_expiry = -1
		_:
			return false
	return save_state()

func pay(action: String, detail: String) -> bool:
	return not blocked and bridge.studio_spend(float(COST[action]), "release_winter", detail, "winter_cash." + action)

func box(parent: Container) -> VBoxContainer:
	var panel := PanelContainer.new()
	var style := StyleBoxFlat.new()
	style.bg_color = Color("e1e9e7")
	style.border_color = Color("a6b7b7")
	style.set_border_width_all(1)
	style.set_corner_radius_all(8)
	for side in [SIDE_LEFT, SIDE_TOP, SIDE_RIGHT, SIDE_BOTTOM]: style.set_content_margin(side, 10)
	panel.add_theme_stylebox_override("panel", style)
	parent.add_child(panel)
	var body := VBoxContainer.new()
	body.add_theme_constant_override("separation", 7)
	panel.add_child(body)
	return body

func text(parent: Container, value: String, size: int = 14) -> Label:
	var label := Label.new()
	label.text = value
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.add_theme_font_size_override("font_size", size)
	label.add_theme_color_override("font_color", Color("243c46"))
	parent.add_child(label)
	return label

func button(parent: Container, caption: String, action: Callable) -> Button:
	var node := Button.new()
	node.text = caption
	node.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	node.custom_minimum_size.y = 33
	node.pressed.connect(action)
	parent.add_child(node)
	return node

func choices(parent: Container, caption: String, keys: Array, current: String, action: Callable) -> OptionButton:
	text(parent, caption)
	var picker := OptionButton.new()
	picker.fit_to_longest_item = false
	picker.clip_text = true
	for key: String in keys: picker.add_item(t(key))
	picker.selected = keys.find(current)
	picker.item_selected.connect(func(index: int) -> void: action.call(keys[index]))
	parent.add_child(picker)
	return picker

func note(value: Label, success: bool) -> void:
	value.text = t("saved" if success else "unavailable")

func _add_menu(parent: Container, _p: Dictionary) -> void:
	button(parent, t("title"), open_desk)

func _add_calendar(parent: Container, _p: Dictionary) -> void:
	_add_menu(parent, {})

func forecast_text(m: Dictionary) -> String:
	return t("forecast") % [m.crowd, float(m.reach) * 100.0]

func preview_text(d: Dictionary) -> String:
	if d.demo_published: return t("preview_live") % [d.following, d.imitators]
	return t("preview_wait_" + str(d.preview)) % int(d.feedback) if d.preview == "closed" else t("preview_wait_" + str(d.preview))

func release_status(p: Dictionary, d: Dictionary) -> String:
	if int(d.revision_until) > int(bridge.get_month()): return t("revision_hold")
	if _release_hold("", p, 0.0) > 0.0: return t("filing_hold")
	if Audience.conflicts(d): return t("pledge_warning")
	return t("filing_hint")

func _add_project(parent: Container, p: Dictionary) -> void:
	if not p.market_title or p.released: return
	var body := box(parent)
	text(body, t("production"), 17)
	if blocked:
		text(body, t("bad_save"))
		return
	var id := str(p.id)
	var d := tracked(id)
	var forecast := text(body, forecast_text(market(p, int(bridge.get_month()))))
	var outcome := text(body, "")
	var details := text(body, release_status(p, d), 13)
	var refresh := func() -> void: details.text = release_status(p, d)
	var workflow := choices(body, t("usage"), USE, d.use, func(value: String) -> void:
		if d.production_locked:
			outcome.text = t("locked")
			return
		d.use = value
		refresh.call()
		note(outcome, save_state()))
	workflow.disabled = d.production_locked
	if d.production_locked: workflow.tooltip_text = t("locked")
	choices(body, t("public_position"), DISCLOSURE, d.disclosure, func(value: String) -> void:
		d.disclosure = value
		if value == "pledge": d.pledge_made = true
		refresh.call()
		note(outcome, save_state()))
	var preview_status := text(body, preview_text(d), 13)
	var preview := choices(body, t("test_policy"), PREVIEW, d.preview, func(value: String) -> void:
		d.preview = value
		preview_status.text = preview_text(d)
		note(outcome, save_state()))
	preview.disabled = d.demo_published
	choices(body, t("platform_filing"), FILINGS, d.filing, func(value: String) -> void:
		if d.filing == value: return
		d.filing = value
		d.file_month = int(bridge.get_month())
		refresh.call()
		note(outcome, save_state()))
	var extras := VBoxContainer.new()
	extras.hide()
	button(body, t("optional_actions"), func() -> void: extras.visible = not extras.visible)
	body.add_child(extras)
	if p.paid: pricing(extras, p, forecast, outcome)
	var vendor := text(extras, t("vendor_" + str(d.vendor)))
	for mode in ["budget", "verified"]:
		button(extras, t(mode) % COST[mode], func() -> void:
			if (d.vendor != "none" and not (mode == "verified" and d.vendor == "returned")) or not pay(mode, str(p.name)):
				note(outcome, false)
				return
			d.spending += COST[mode]
			d.vendor = mode
			d.delivery = int(bridge.get_month()) + 1
			vendor.text = t("vendor_" + mode)
			note(outcome, save_state()))
	if d.vendor == "disputed":
		var decision := HBoxContainer.new()
		extras.add_child(decision)
		button(decision, t("reject_vendor"), func() -> void:
			d.vendor = "returned"
			vendor.text = t("vendor_returned")
			decision.hide()
			note(outcome, save_state())).size_flags_horizontal = Control.SIZE_EXPAND_FILL
		button(decision, t("accept_vendor"), func() -> void:
			d.vendor = "accepted"
			if d.use in ["hand", "code"]: d.use = "art"
			workflow.select(USE.find(d.use))
			workflow.disabled = true
			d.production_locked = true
			vendor.text = t("vendor_accepted")
			decision.hide()
			refresh.call()
			note(outcome, save_state())).size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var showcase_slot := text(extras, "", 13)
	var slot_month := int(d.showcase_month)
	if slot_month < 0:
		var current := int(bridge.get_month())
		slot_month = current + 1 + posmod(1 - current, 3)
	var show_date := [floori(slot_month / 12.0) + 1, posmod(slot_month, 12) + 1]
	showcase_slot.text = t("showcase_booked" if d.showcase else "showcase_available") % show_date
	var reserve := button(extras, t("join_showcase") % COST.showcase, func() -> void:
		if d.showcase or Audience.has_generated_art(d) or not pay("showcase", str(p.name)):
			note(outcome, false)
			return
		d.spending += COST.showcase
		d.showcase = true
		d.showcase_month = slot_month
		showcase_slot.text = t("showcase_booked") % show_date
		note(outcome, save_state()))
	reserve.disabled = d.showcase

func pricing(parent: Container, p: Dictionary, forecast: Label, outcome: Label) -> void:
	text(parent, t("price_hint"), 13)
	var now := int(bridge.get_month())
	var analysis := text(parent, forecast_text(market(p, now)), 13)
	var controls := HBoxContainer.new()
	parent.add_child(controls)
	var price := SpinBox.new()
	price.min_value = float(p.price_min)
	price.max_value = float(p.price_max)
	price.set_value_no_signal(float(p.price))
	price.prefix = "¥"
	price.update_on_text_changed = true
	price.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	controls.add_child(price)
	price.value_changed.connect(func(new_price: float) -> void:
		var scenario := p.duplicate()
		scenario.price = new_price
		analysis.text = t("price_scenario") + forecast_text(market(scenario, now)))
	button(controls, t("apply_price"), func() -> void:
		if not bridge.studio_set_launch_price(str(p.id), float(p.price), price.value):
			note(outcome, false)
			return
		p.price = price.value
		forecast.text = forecast_text(market(p, now))
		analysis.text = forecast.text
		note(outcome, true))

func _add_sales(parent: Container, p: Dictionary) -> void:
	if blocked: return
	var id := str(p.id)
	var d := row(id)
	if int(d.first_month) < 0: return
	var body := box(parent)
	text(body, t("title"), 17)
	text(body, t("report") % [d.first_supply, float(d.first_reach) * 100.0, float(d.first_conversion) * 100.0,
		float(d.first_cover) * 100.0, d.first_followers])
	if int(d.orders) > 0:
		text(body, t("receipt") % [d.first_orders, d.first_refunds, d.orders, d.refunds, d.booked_net])
	if int(d.break_even) > 0: text(body, t("break_even") % int(d.break_even), 13)
	finance(body, id)

func finance(parent: Container, id: String) -> void:
	var waiting := text(parent, t("waiting") % bridge.studio_sales_pending(id))
	var quote: float = bridge.studio_quote_sales_advance(id)
	if quote <= 0.0: return
	var status := text(parent, t("advance_explain"), 13)
	var advance := button(parent, t("advance") % quote, func() -> void:
		if bridge.studio_advance_sales(id, quote):
			waiting.text = t("waiting") % bridge.studio_sales_pending(id)
			status.text = t("advance_done")
		else:
			status.text = t("advance_stale"))
	advance.pressed.connect(func() -> void: advance.disabled = true)

func open_desk() -> void:
	var parent: VBoxContainer = bridge.studio_open_panel(t("title"))
	if parent == null: return
	var overview := box(parent)
	if bridge.has_method("studio_page_tutorial"):
		bridge.studio_page_tutorial(parent, "release_winter/market", t("title"), t("guide"))
	text(overview, t("title"), 21)
	if blocked:
		text(overview, t("bad_save"))
		return
	text(overview, t("guide"))
	var lessons := VBoxContainer.new()
	lessons.hide()
	button(overview, t("field_guide"), func() -> void: lessons.visible = not lessons.visible)
	overview.add_child(lessons)
	for lesson: String in ["lesson_market", "lesson_preview", "lesson_trust", "lesson_cash"]:
		text(lessons, t(lesson), 13)
	text(overview, t("standing"), 17)
	text(overview, t("audiences") % [state.audience.players, state.audience.press, state.audience.store])
	finance(overview, "")
	var overhead: float = bridge.studio_last_operating_cost()
	if overhead > 0.0:
		text(overview, t("runway") % [overhead, float(bridge.get_money()) / overhead])
	text(overview, t("training") % state.training)
	if int(state.training) < 6:
		var mentor := button(overview, t("mentor_off" if state.mentor else "mentor_on"), func() -> void: pass)
		mentor.pressed.connect(func() -> void:
			state.mentor = not state.mentor
			save_state()
			mentor.text = t("mentor_off" if state.mentor else "mentor_on"))
	var now := int(bridge.get_month())
	for p: Dictionary in titles():
		var id := str(p.id)
		var d := row(id)
		if p.released and not has_notice(id) and float(d.heat) <= 0.01: continue
		var item := box(parent)
		text(item, str(p.name), 17)
		if not p.released:
			var m := market(p, now)
			text(item, forecast_text(m))
			text(item, t("flows") % [m.entries, m.exits, float(m.margin) * 100.0], 13)
			text(item, preview_text(d), 13)
			for offset in [1, 2, 3]:
				var projected := market(p, now + offset)
				text(item, t("future") % [offset, projected.crowd, float(projected.reach) * 100.0], 12)
		if d.incident == "none": continue
		var status := text(item, t("state_" + str(d.incident)))
		var actions := VBoxContainer.new()
		item.add_child(actions)
		for action: String in (["proof"] if d.incident == "false" else (["disclose", "replace"] if d.incident in ["question", "confirmed"] else (["replace"] if d.incident == "disclosed_late" else []))):
			if action == "replace" and not Audience.has_generated_art(d): continue
			button(actions, t(action) if action != "replace" else t(action) % COST.replace, func() -> void:
				if not resolve(id, action):
					status.text = t("unavailable")
					return
				status.text = t("state_" + str(row(id).incident))
				for control in actions.get_children():
					if control is Button: control.disabled = true)
