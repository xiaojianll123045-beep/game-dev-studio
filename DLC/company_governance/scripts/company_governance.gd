extends Node

var dlc_folder := ""
var bridge: Node
var model: RefCounted
var desk: RefCounted
var slot_generation := 0
var notices := {}


# The managed bridge marshals standard object/method Callables. Keep bound arguments on this side.
class SlotNotice extends RefCounted:
	var test: Callable
	var navigate: Callable

	func pending() -> bool:
		return test.is_valid() and test.call()

	func open() -> void:
		if pending() and navigate.is_valid():
			navigate.call()


func OnLoad(host: Node, supplied_bridge: Node) -> void:
	# The loader also calls OnLoad without a game to discover menu settings.
	if host == null:
		return
	bridge = supplied_bridge
	if bridge == null or not bridge.has_method("dlc_api_version"): return
	if bridge == null or not bridge.has_method("corporate_open"):
		push_warning("Company governance requires a host with the corporate DLC bridge.")
		return
	var model_script := load(dlc_folder.path_join("scripts/lib/group_model.gd")) as Script
	var desk_script := load(dlc_folder.path_join("scripts/lib/group_desk.gd")) as Script
	if model_script == null or desk_script == null or not model_script.can_instantiate() or not desk_script.can_instantiate():
		push_error("Company governance scripts failed to load.")
		return
	model = model_script.new(bridge)
	desk = desk_script.new(self, model, bridge)
	restore_slot()


func translate(key: String) -> String:
	return model.get_locale().text(key)


func restore_slot() -> void:
	if model == null:
		return
	slot_generation += 1
	notices.clear()
	_close_previous_window()
	desk.reset_slot()
	model.restore(bridge.gameplay_slot_get("company_governance"))
	defer_notices()


func _ready_for_slot(generation := -1) -> bool:
	return ((generation < 0 or generation == slot_generation) and is_inside_tree() and not is_queued_for_deletion()
		and is_instance_valid(bridge) and bridge.corporate_ready() and desk != null)


func defer_notices() -> void:
	restore_notices.call_deferred(slot_generation)


func restore_notices(generation := -1) -> void:
	if _ready_for_slot(generation) and not model.save_blocked:
		_publish_notices()


func open_desk(target_page := -1) -> void:
	if not _ready_for_slot():
		return
	var content: VBoxContainer = bridge.corporate_open(translate("desk.title"))
	if content == null:
		return
	_close_previous_window()
	desk.set_window(content)
	if target_page >= 0:
		desk.page = target_page
	desk.render()


func _close_previous_window() -> void:
	if not desk.is_open():
		return
	bridge.studio_close_panel(desk.window)


func close_month(month: int) -> void:
	if not _ready_for_slot():
		return
	model.close_month(month)
	restore_notices()
	desk.refresh_month()


func _open_subsidiary(id: String, reason := "", generation := -1) -> void:
	if not _ready_for_slot(generation) or model.find_studio(id).is_empty():
		return
	if not reason.is_empty() and not _subsidiary_notice_active(id, reason, generation):
		return
	desk.selected_studio = id
	open_desk(desk.PAGE_SUBSIDIARIES)


func _open_departments(job: String, generation := -1) -> void:
	if not _ready_for_slot(generation) or not model.state.departments.has(job):
		return
	if generation >= 0 and not _department_notice_active(job, generation):
		return
	desk.selected_department = job
	open_desk(desk.PAGE_DEPARTMENTS)


func open_market() -> void:
	if _ready_for_slot():
		open_desk(desk.PAGE_MARKET)


func _open_board(generation := -1) -> void:
	if _board_notice_active(generation):
		open_desk(desk.PAGE_BOARD)


func _board_notice_active(generation := -1) -> bool:
	if not _ready_for_slot(generation) or model.save_blocked:
		return false
	for row: Dictionary in model.state.resolutions:
		if model.board_review_problem(row).is_empty():
			return true
	return false


func _subsidiary_notice_active(id: String, reason: String, generation := -1) -> bool:
	return _ready_for_slot(generation) and not model.save_blocked and not reason.is_empty() and model.notice(model.find_studio(id), model.staff()) == reason


func _department_notice_active(job: String, generation := -1) -> bool:
	if not _ready_for_slot(generation) or model.save_blocked or not model.state.departments.has(job):
		return false
	var entry: Dictionary = model.state.departments[job]
	if int(entry.mode) == 0:
		return false
	if model.active_lead(entry, model.staff()) == 0:
		return true
	var quote: Dictionary = model.budget_quote(job)
	return not quote.is_empty() and (int(entry.mode) == 1 or int(quote.cost) > int(model.state.authority) or int(quote.cost) > model.available_budget(job))


func _queue_notice(key: String, title: String, text: String, test: Callable, navigate: Callable) -> void:
	var notice: SlotNotice = notices.get(key)
	if notice == null:
		notice = SlotNotice.new()
		notice.test = test
		notice.navigate = navigate
		notices[key] = notice
	bridge.corporate_notice(key, title, text, notice.pending, notice.open)


func _publish_notices() -> void:
	for key: String in notices.keys():
		if not notices[key].pending():
			notices.erase(key)
	if _board_notice_active():
		_queue_notice("board-agenda", translate("notice.board_title"),
			translate("notice.board_body"), _board_notice_active.bind(slot_generation), _open_board.bind(slot_generation))
	for studio: Dictionary in model.state.studios:
		var reason: String = model.notice(studio, model.staff())
		if reason.is_empty():
			continue
		var id: String = studio.id
		_queue_notice("studio-%s-%s" % [id, reason], studio.name,
			desk.notice_text(reason), _subsidiary_notice_active.bind(id, reason, slot_generation), _open_subsidiary.bind(id, reason, slot_generation))
	for job: String in model.DEPARTMENTS:
		if _department_notice_active(job):
			_queue_notice("department-%s" % job, desk.department_title(job),
				translate("notice.department_body"),
				_department_notice_active.bind(job, slot_generation), _open_departments.bind(job, slot_generation))
