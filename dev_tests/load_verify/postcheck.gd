extends SceneTree
var start := 0
var prev := 0
var gap := 0
var state := ""
func _initialize():
    run.call_deferred()
func buttons():
    var a=[]
    for b in root.find_children("*","Button",true,false):
        if b.is_visible_in_tree() and not b.disabled: a.append(b)
    return a
func dump():
    print("UI ",buttons().map(func(b): return str(b.name)+"="+b.text).slice(0,40))
func run():
    var arg=OS.get_cmdline_user_args()[0]
    if not OS.get_user_data_dir().contains("load-verify-opt"): quit(3); return
    change_scene_to_file("res://scenes/menu.tscn")
    await create_timer(1.2).timeout
    var manual=arg.ends_with("row")
    var control="Folder" if manual else "Resume"
    var btn=root.find_child(control,true,false)
    var file="user://studios/verify.json"
    print("INPUT ",arg," sha=",FileAccess.get_sha256(file))
    if not btn or btn.disabled: print("DISABLED ",control); quit(2); return
    start=Time.get_ticks_msec(); prev=start
    var origin=start
    var frames=0
    var list_visible=false
    current_scene.tree_exiting.connect(func(): stamp("menu-exit"))
    root.child_entered_tree.connect(capture)
    btn.pressed.emit()
    print("RETURN ",control," ",Time.get_ticks_msec()-start)
    if manual:
        var ready=false
        while Time.get_ticks_msec()-start<40000:
            await process_frame
            var now=Time.get_ticks_msec(); gap=maxi(gap,now-prev); prev=now
            if not list_visible and root.find_children("*","Tree",true,false).any(func(t):return t.is_visible_in_tree()):
                list_visible=true; print("VISIBLE ",now-start)
            var close=root.find_child("PageGuideClose",true,false)
            if close and close.is_visible_in_tree(): close.pressed.emit(); continue
            for t in root.find_children("*","Tree",true,false):
                if not t.is_visible_in_tree() or not t.get_root(): continue
                var item=t.get_root().get_first_child()
                if not item or not item.get_metadata(0): continue
                if arg.contains("_deep_"):
                    while item and not str(item.get_metadata(0)).ends_with("legacy.json"): item=item.get_next()
                    if not item: continue
                item.select(0)
                var can_read=buttons().any(func(b):return b.text=="读取")
                if not can_read and not arg.contains("_bad_"): continue
                print("FOLDER ready=",now-start," gap=",gap," read=",can_read," tip=",item.get_tooltip_text(0))
                if arg.contains("_swap_"):
                    var out=FileAccess.open(file,FileAccess.WRITE); out.store_string("{"); out.close()
                start=Time.get_ticks_msec(); prev=start; gap=0
                stamp("activate")
                t.item_activated.emit()
                stamp("returned")
                print("RETURN Row ",Time.get_ticks_msec()-start)
                ready=true; break
            if ready: break
        if not ready: dump(); quit(4); return
    var retried=false
    var changed=false
    var seen=false
    while Time.get_ticks_msec()-start<50000:
        await process_frame
        var now=Time.get_ticks_msec(); gap=maxi(gap,now-prev); prev=now
        var boot=root.get_node_or_null("StudioCareerStartup")
        if boot: seen=true; frames+=1
        var title=str(current_scene.name if current_scene else "none")
        var s=str(title," boot=",boot!=null)
        if boot:
            for l in boot.find_children("*","Label",true,false):
                if l.visible: s+=" "+l.text.left(60)
        if state!=s: stamp(s)
        if state!=s: print("STATE ",now-start," ",s," gap=",gap); state=s
        if boot and title=="Menu" and frames>=2 and now-start>500 and not changed:
            stamp("swap-after-validation")
            var data=FileAccess.get_file_as_bytes("res://dev_tests/industry_strategy_views/evidence/legacy-indie-resaved.json.gz").decompress_dynamic(20000000,FileAccess.COMPRESSION_GZIP)
            var out=FileAccess.open(file,FileAccess.WRITE)
            if not out: print("SWAP FAILED"); quit(8); return
            out.store_buffer(data); out.close(); changed=true
            print("SWAPPED SHA ",FileAccess.get_sha256(file))
        if boot: continue
        if title=="Main":
            var tick=root.find_child("ToggleTime",true,false)
            if not tick or not tick.is_visible_in_tree() or tick.disabled: continue
            var old=tick.text; tick.pressed.emit(); await process_frame
            print("RESULT ms=",Time.get_ticks_msec()-start," gap=",gap," control=",old,"->",tick.text," seen=",seen," frames=",frames," total=",Time.get_ticks_msec()-origin)
            quit(0 if old!=tick.text else 5); return
        if title=="Menu" and now-start>1200:
            for d in root.find_children("*","AcceptDialog",true,false):
                if d.visible: print("DIALOG ",d.dialog_text)
            if arg.contains("_deep_row") and not retried:
                print("REJECT deep boot=false frames=",frames)
                for d in root.find_children("*","AcceptDialog",true,false):
                    if d.visible: d.hide()
                await create_timer(0.3).timeout
                for t in root.find_children("*","Tree",true,false):
                    if not t.is_visible_in_tree() or not t.get_root(): continue
                    var good=null
                    for it in t.get_root().get_children():
                        it.select(0)
                        print("REFRESH ",it.get_metadata(0)," read=",buttons().any(func(b):return b.text=="读取")," tip=",it.get_tooltip_text(0))
                        if str(it.get_metadata(0)).ends_with("verify.json"): good=it
                    if good:
                        good.select(0); retried=true; print("RETRY verify")
                        start=Time.get_ticks_msec(); prev=start; gap=0; frames=0
                        t.item_activated.emit(); break
                if not retried: dump(); quit(7); return
                continue
            if changed:
                print("REJECT menu boot=false frames=",frames," seen=",seen); quit(); return
    dump(); quit(6)
func stamp(s):
    print("EVENT ",s," frame=",Engine.get_process_frames()," elapsed=",Time.get_ticks_msec()-start)
func capture(n):
    if n.name=="Main":
        stamp("main-enter")
        n.ready.connect(func(): stamp("main-ready"))
    if n.name=="StudioCareerStartup":
        stamp("boot-enter")
        n.tree_exiting.connect(stamp.bind("boot-exit"))