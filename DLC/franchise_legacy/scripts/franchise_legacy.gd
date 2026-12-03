extends Node

const Model = preload("lib/model.gd")
const Desk = preload("lib/desk.gd")

var dlc_folder := ""
var model: RefCounted
var desk: RefCounted
var bridge: Object

func OnLoad(game: Node, host: Object) -> void:
	bridge = host
	if bridge == null or not bridge.has_method("dlc_api_version"): return
	if bridge == null or not bridge.has_method("franchise_mount") or not bridge.franchise_mount(self):
		return
	model = Model.new(bridge)
	desk = Desk.new(bridge, model, dlc_folder)

func open_desk() -> void:
	if desk != null:
		desk.open()

func close_month(month: int) -> void:
	if model != null:
		model.close_month(month)
		_queue_decisions()
		if desk != null: desk.month_changed()

func sales_factor(id: String, age: int, month: int) -> float:
	return model.sales_factor(id, age, month) if model != null else 1.0

func restore_slot() -> void:
	if model == null: return
	model.sync()
	if model.error != "": return
	model.offer_endings()
	_queue_decisions()

func _queue_decisions() -> void:
	if model.error != "": return
	for series: Dictionary in model.state.series:
		for deal: Dictionary in series.deals:
			if deal.phase == "review" or deal.recall:
				bridge.franchise_notify(series.id, deal.id, series.name, deal.recall)

func pending_decision(series_id: String, deal_id: String, stock: bool) -> bool:
	if model == null: return false
	model.sync()
	var series: Dictionary = model.find(model.state.series, series_id)
	if series.is_empty(): return false
	var deal: Dictionary = model.find(series.deals, deal_id)
	return not deal.is_empty() and (deal.recall if stock else deal.phase == "review")

func open_production(series_id: String) -> void:
	if desk != null: desk.show_production(series_id)
