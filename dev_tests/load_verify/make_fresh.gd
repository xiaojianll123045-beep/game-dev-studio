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
    var f="legacy-indie-2225" if arg.begins_with("l") else "garage-1999"
    if arg.begins_with("r"): f="evidence/legacy-indie-resaved"
    if not arg.begins_with("n"):
        var raw=FileAccess.get_file_as_bytes("res://dev_tests/industry_strategy_views/"+f+".json.gz").decompress_dynamic(200000000,FileAccess.COMPRESSION_GZIP)
        DirAccess.make_dir_recursive_absolute("user://studios")
        var out=FileAccess.open("user://studios/verify.json",FileAccess.WRITE)
        if arg.begins_with("lplus"):
            var text=raw.get_string_from_utf8()
            var ix=text.find('"Population":{')
            assert(ix>=0)
            raw=text.insert(ix+14,'"Sectors":[{},{},{},{}],').to_utf8_buffer()
            print("only insertion Sectors x4")
        out.store_buffer(raw)
        out.close()
        print(f," bytes=",raw.size())
    change_scene_to_file("res://scenes/menu.tscn")
    await create_timer(1.2).timeout
    dump()
    for k in arg.split("_").slice(1):
        if k=="OK":
            for d in root.find_children("*","AcceptDialog",true,false):
                if d.visible and d.dialog_text.contains("技能点"): d.hide(); d.confirmed.emit()
            await create_timer(2).timeout
            continue
        if k=="Wait":
            for j in 450:
                await create_timer(0.1).timeout
                if not buttons().any(func(b): return b.text=="取消生成"): break
            await create_timer(0.6).timeout
            dump()
            continue
        if k=="Row":
            for b in buttons():
                if b.name=="PageGuideClose": b.pressed.emit(); await process_frame; break
            for t in root.find_children("*","Tree",true,false):
                if t.is_visible_in_tree():
                    var item=t.get_root().get_first_child()
                    item.select(0)
                    for col in t.columns: print("row ",item.get_text(col)," ",item.get_tooltip_text(col))
                    for ctl in root.find_children("*","Label",true,false):
                        if ctl.is_visible_in_tree() and ctl.text.length()>2: print("label ",ctl.text.left(100))
                    print("activate ",item.get_metadata(0))
                    start=Time.get_ticks_msec(); prev=start; gap=0
                    t.item_activated.emit()
                    print("returned ",Time.get_ticks_msec()-start)
                    break
            continue
        var found=false
        for b in buttons():
            if str(b.name)==k or b.text==k:
                start=Time.get_ticks_msec(); prev=start; gap=0
                print("press ",k)
                b.pressed.emit()
                print("returned ",Time.get_ticks_msec()-start)
                found=true
                break
        if not found: print("missing ",k); quit(2); return
        if k!=arg.get_slice("_",arg.count("_")): await create_timer(0.35).timeout; dump()
    for i in 4000:
        await process_frame
        var now=Time.get_ticks_msec()
        gap=maxi(gap,now-prev); prev=now
        var boot=root.get_node_or_null("StudioCareerStartup")
        var s=str(current_scene.name if current_scene else "none"," boot=",boot!=null)
        if boot:
            for l in boot.find_children("*","Label",true,false):
                if l.visible: s+=" "+l.text.left(50)
        if s!=state: print(now-start,"ms ",s," gap=",gap); state=s
        if not boot and i>40: break
    dump()
    for d in root.find_children("*","AcceptDialog",true,false):
        if d.visible: print("dialog ",d.dialog_text)
    for b in buttons():
        if b.name=="ToggleTime":
            var old=b.text
            b.pressed.emit()
            await process_frame
            print("speed ",old," -> ",b.text," ms=",Time.get_ticks_msec()-start)
    quit()