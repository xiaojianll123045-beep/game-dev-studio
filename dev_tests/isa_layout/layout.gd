extends SceneTree

var game
var wizard
var started := false
var failed := false

func _initialize():
    if not OS.get_environment("GDT_QA_NO_STEAM") == "1" or DisplayServer.get_name() != "headless" or not OS.get_user_data_dir().replace("\\", "/").contains("/.godot/tech-realism-qa/"):
        quit(2)
        return
    node_added.connect(watch)
    launch.call_deferred()

func launch():
    print("ISA_LAYOUT launch")
    change_scene_to_file("res://dev_tests/tech_realism/TechRealismProbe.tscn")

func watch(n):
    if n.name == "WizardPrimary" and not started:
        started = true
        wizard = n.get_parent().get_parent()
        begin.call_deferred(n)

func begin(next):
    # Drive the real wizard synchronously after insertion and before the fixture resumes.
    print("ISA_LAYOUT wizard=", wizard)
    wizard.size=Vector2(1096,630)
    next.pressed.emit()
    require(wizard.find_child("WizardStep",true,false).text.begins_with("2/4") and wizard.find_child("WizardSystemSearch",true,false)!=null,"target market is step 2")
    next.pressed.emit()
    require(wizard.find_child("WizardStep",true,false).text.begins_with("3/4"),"programming and technology is step 3")
    print("ISA_LAYOUT languages asm=",wizard.find_child("Inspect_ASM",true,false))
    var asm_button = wizard.find_child("Inspect_ASM", true, false)
    if asm_button:
        asm_button.pressed.emit()
        var pick = wizard.find_child("SetPrimaryLanguage", true, false)
        if not pick.disabled: pick.pressed.emit()
    var stamp=Time.get_ticks_msec()
    var edit = wizard.find_child("EditSystemIsa",true,false)
    if not wizard.find_child("WizardSystemSearch",true,false): edit.pressed.emit()
    require(wizard.find_child("WizardStep",true,false).text.begins_with("3/4"),"editing systems stays on step 3")
    print("ISA_LAYOUT tech=",wizard.find_child("WizardSystemSearch",true,false)," ms=",Time.get_ticks_msec()-stamp)
    verify()

func require(ok, what):
    if not ok:
        print("ISA_LAYOUT FAIL ",what)
        failed = true

func isas():
    return wizard.find_children("*","CheckBox",true,false).filter(func(n): return n.has_meta("isa_id"))

func rows():
    return wizard.find_children("*","CheckBox",true,false).filter(func(n): return n.has_meta("target_id"))

func measure(width):
    wizard.size = Vector2(width,630)
    for i in 5:
        wizard.notification(Container.NOTIFICATION_SORT_CHILDREN)
        for c in wizard.find_children("*","Container",true,false):
            if c.is_visible_in_tree(): c.notification(Container.NOTIFICATION_SORT_CHILDREN)
    var engine = wizard.find_child("WizardEngine",true,false)
    var caption = engine.get_parent().get_child(0)
    var header = engine.get_parent().get_parent()
    print("ISA_LAYOUT width=",wizard.size.x," title=",caption.text," lines=",caption.get_line_count()," caption_h=",caption.size.y," header=",header.size," stacked=",header.vertical," button_h=",header.get_child(0).size.y," engine_h=",engine.size.y)
    require(caption.get_line_count()==1 and caption.size.y<46 and header.size.y<95 and engine.size.y<50 and header.get_child(0).size.y<50, "compact header")
    require(header.vertical == (width<600),"header reflow")

func verify():
    measure(1096)
    measure(460)
    measure(1096)
    var units = []
    for row in rows():
        var cells = row.get_parent().get_child(1).get_child(0)
        units.append(cells.get_child(2).text.replace(",", "").to_int())
        require(row.text == "" and row.accessibility_name != "", "clean checkbox")
    print("ISA_LAYOUT units=", units)
    require(units.size() > 1 and units[0] > units[-1], "active units")
    for i in range(1,units.size()): require(units[i-1]>=units[i], "descending")
    var match_row = rows().filter(func(r): return r.get_meta("target_id")=="annual-os/002")
    if match_row.is_empty():
        print("ISA_LAYOUT missing target ",rows().map(func(n): return n.get_meta("target_id")))
        quit(2)
        return
    var check = match_row[0]
    if not check.button_pressed: check.button_pressed = true
    focus_target("annual-os/002")
    var info = isas().map(func(n): return n.text)
    print("ISA_LAYOUT ISA=", info)
    var usable = selected()
    if usable.size()<2:
        print("ISA_LAYOUT missing multi-ISA")
        quit(2)
        return
    var card = usable[0].get_parent()
    var details = str(card.find_children("*","Label",true,false).map(func(l): return l.text))
    print("ISA_LAYOUT details=", details.left(600))
    require(not ("annual/" in details or "annual-isa/" in str(info) or "annual-os/" in details), "raw ID")
    var summaries = wizard.find_children("*","Label",true,false).filter(func(n):return "Active devices reached" in n.text)
    if summaries.is_empty():
        print("ISA_LAYOUT missing summary ",wizard.find_children("*","Label",true,false).map(func(n):return n.text).filter(func(s):return s.length()>80).slice(0,10))
        quit(2)
        return
    var notes = summaries[0]
    var metrics = notes.get_parent().get_child(1)
    print("ISA_LAYOUT quote/full=",metrics.text," notes=",notes.text)
    var before = metrics.text
    var reach = notes.text
    while selected().size()>1:
        var count = selected().size()
        selected()[-1].button_pressed = false
        if selected().size()>=count:
            require(false,"cannot narrow selection")
            break
    notes = summary_notes()
    metrics = notes.get_parent().get_child(1)
    print("ISA_LAYOUT quote/one=",metrics.text," notes=",notes.text)
    require(metrics.text!=before and notes.text.get_slice("Active devices reached",1).get_slice("\n",0)!=reach.get_slice("Active devices reached",1).get_slice("\n",0),"quote and reach change")
    var last = selected()[0]
    last.button_pressed = false
    require(last.button_pressed,"last ISA protection")
    card = selected()[0].get_parent()
    var warnings = card.find_children("*","Label",true,false).filter(func(l): return "at least" in l.text).map(func(l): return l.text)
    require(not warnings.is_empty(), "last ISA provides explanatory feedback")
    print("ISA_LAYOUT last=",last.button_pressed," warning=",warnings)
    focus_target("annual-os/003")
    focus_target("annual-os/002")
    require(selected().size()==1 and wizard.find_child("WizardStep",true,false).text.begins_with("3/4"),"ISA persists when switching OS in place")
    for isa in isas().filter(func(n): return not n.disabled).map(func(n): return n.get_meta("isa_id")):
        isas().filter(func(n): return n.get_meta("isa_id")==isa)[0].button_pressed=true
    notes = summary_notes()
    metrics = notes.get_parent().get_child(1)
    require(metrics.text==before and notes.text==reach,"restored")
    print("ISA_LAYOUT ","FAIL" if failed else "PASS")
    quit(1 if failed else 0)

func selected():
    return isas().filter(func(n): return n.button_pressed and not n.disabled)

func summary_notes():
    return wizard.find_children("*","Label",true,false).filter(func(n):return "Active devices reached" in n.text)[0]

func focus_target(id):
    var found = rows().filter(func(r):return r.get_meta("target_id")==id)
    if found.is_empty():
        require(false,"missing row "+id)
        return
    var stamp = Time.get_ticks_usec()
    found[0].get_parent().get_child(1).pressed.emit()
    print("ISA_LAYOUT inspect ",id," us=",Time.get_ticks_usec()-stamp)
