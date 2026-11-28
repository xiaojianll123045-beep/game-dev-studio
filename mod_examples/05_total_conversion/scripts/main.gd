extends Node

var chinese: bool

func OnLoad(_game, bridge):
    chinese = bridge.get_lang() == "zh"
    bridge.gameplay_scene(make_stage)

func make_stage():
    var stage = Studio.new()
    stage.name = "BeatStudio"
    stage.chinese = chinese
    return stage

class Studio extends CenterContainer:
    var chinese: bool
    var recorded := 0
    var tally := Label.new()
    var take := Button.new()
    func _ready():
        set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
        var column := VBoxContainer.new()
        add_child(column)
        var title := Label.new()
        title.text = "节拍工作室" if chinese else "Beat Studio"
        title.add_theme_font_size_override("font_size", 28)
        column.add_child(title)
        column.add_child(tally)
        column.add_child(take)
        take.name = "RecordBeat"
        take.text = "录一拍" if chinese else "Record a beat"
        take.pressed.connect(record)
        var back := Button.new()
        back.name = "ReturnToMenu"
        back.text = "返回主菜单" if chinese else "Return to menu"
        back.pressed.connect(func(): get_tree().change_scene_to_file("res://scenes/menu.tscn"))
        column.add_child(back)
        refresh()
    func record():
        recorded += 1
        refresh()
    func refresh():
        tally.text = ("已录制 %d / 4 拍" if chinese else "Recorded %d / 4 beats") % recorded
        if recorded == 4:
            tally.text = "录音完成" if chinese else "Take complete"
            take.disabled = true
