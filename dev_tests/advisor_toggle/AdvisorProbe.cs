#if DEBUG
using Godot;
using System;
using System.Threading.Tasks;
public partial class AdvisorProbe : Node {
    async Task Frames(){for(int i=0;i<12;i++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
    public override async void _Ready(){try{
        if(!SteamManager.QaIsolationActive) throw new Exception("isolation");
        GlobalSettings.EnsureLoaded(); GlobalSettings.Language=0; Loc.Init();
        GlobalSettings.NewGame=GlobalSettings.IndustryCareerStarted=GlobalSettings.TutorialCompleted=true;
        GlobalSettings.LoadGame=GlobalSettings.AutoSaveEnabled=GlobalSettings.WindowGuidesEnabled=GlobalSettings.ReportPopupsEnabled=false;
        var game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.SetIndustryReplaySeed(701); game.Founder.HasCreated=true; game.Paused=true;
        await Frames(); GetTree().Root.AddChild(game); GetTree().CurrentScene=game; await Frames(); game.CloseAll(); await Frames();
        Control Find(string n)=>game.UiLayer.FindChild(n,true,false) as Control;
        async Task Press(string name){var b=Find(name) as Button; if(b==null || !b.IsVisibleInTree())throw new Exception("missing "+name); GD.Print("ACTION "+name+" "+b.GetGlobalRect()); b.EmitSignal(Button.SignalName.Pressed); await Frames();}
        await Press("DesktopWorldDirectory"); if(Find("WorldDirectoryDesk")==null) throw new Exception("open");
        await Press("DesktopWorldDirectory"); if(Find("WorldDirectoryDesk")!=null) throw new Exception("close");
        await Press("DesktopMarketAdvisor"); if(Find("MarketAdvisorReport")==null) throw new Exception("report");
        GD.Print("ADVISOR PASS");GetTree().Quit(0);
    }catch(Exception e){GD.Print("ADVISOR FAIL "+e);GetTree().Quit(1);}}
}
#endif