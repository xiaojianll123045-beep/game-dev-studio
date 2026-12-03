extends Node

const Model = preload("lib/model.gd")
const Desk = preload("lib/desk.gd")

var dlc_folder := ""
var bridge: Object
var model: RefCounted
var desk: RefCounted

func OnLoad(game: Node, host: Object) -> void:
	if game == null: return
	bridge = host
	if bridge == null or not bridge.has_method("dlc_api_version"): return
	if bridge == null or not bridge.has_method("foundry_mount"):
		push_warning("Console Foundry needs a game build with the Foundry interface.")
		return
	model = Model.new(bridge)
	desk = Desk.new(bridge, model, dlc_folder)
	if not bridge.foundry_mount(Callable(self, "_open"), Callable(self, "_close_month")):
		desk = null
		model = null

func _open() -> void:
	if desk != null:
		desk.open()

func restore_achievements() -> void:
	if model != null:
		model.sync()
		model.restore_milestones()

func _close_month(month: int) -> void:
	if model == null: return
	model.close_month(month)
	if desk != null: desk.month_changed()
