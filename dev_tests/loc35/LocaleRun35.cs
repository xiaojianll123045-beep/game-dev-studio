#if DEBUG
using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
public partial class LocaleRun35 : Node
{
    static Dictionary<string,string> LoadTable(string path) => JsonSerializer.Deserialize<Dictionary<string,string>>(Godot.FileAccess.GetFileAsString("res://locales/"+path+".json"));
    public override void _Ready()
    {
        try {
            if (!SteamManager.QaIsolationActive || Loc.LangNames.Length != 35) throw new Exception("isolation or language count");
            GlobalSettings.EnsureLoaded();
            Loc.Init();
            for (int i=0; i<35; i++) {
                Loc.SetLang(i);
                string code=Loc.LangNames[i];
                if (Loc.CurrentLangCode!=code) throw new Exception(code);
                var table=LoadTable("ui_dynamic/"+code);
                if(table.Count!=73) throw new Exception(code);
                foreach(var (key,value) in table) {
                    var args=new object[]{12,34,56,78,90,123,456,789,10,11,12,13,14,15,16,17};
                    if (Loc.Tr(key)!=value || Loc.TrF(key,args)!=string.Format(value,args)) throw new Exception(code+key);
                }
                int count=0;
                if(i>1) foreach(var (key,value) in LoadTable("inline_"+code)) {
                    if(Loc.Inline(key)!=value) throw new Exception(code+key);
                    count++;
                }
                if(i>1 && count<4314) throw new Exception(code+count);
                GD.Print($"LANG {code} dynamic={table.Count} inline={count} {Loc.TrF("ui.company_progress",7,13)}");
            }
            GD.Print("LOCALE35 PASS"); GetTree().Quit(0);
        } catch(Exception e) { GD.Print("LOCALE35 FAIL "+e); GetTree().Quit(1); }
    }
}
#endif
