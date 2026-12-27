extends Node

# The baseline host was compiled before the post-startup wait existed. Skip only the
# noninteractive splash decoration while the original windows draw beneath it.
func _process(_delta: float) -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() < 2:
		set_process(false)
		return
	var layer := get_tree().root.get_node_or_null("StudioCareerStartup") as CanvasLayer
	if layer:
		layer.visible = false
	var scene := get_tree().current_scene
	if scene:
		var decline := scene.find_child("DeclineTutorial", true, false) as Button
		if decline and decline.is_visible_in_tree():
			decline.pressed.emit()
		var opening := scene.find_child("OpeningYear", true, false) as OptionButton
		if opening and opening.get_selected_id() != 2020:
			opening.select(opening.get_item_index(2020))
			opening.item_selected.emit(opening.selected)
