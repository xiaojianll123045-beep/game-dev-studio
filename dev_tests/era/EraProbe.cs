#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
public partial class EraProbe : Node {
    async Task Frames(){for(int i=0;i<12;i++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
    public override async void _Ready(){try{
        if(!SteamManager.QaIsolationActive) throw new Exception("isolation");
        GlobalSettings.EnsureLoaded(); GlobalSettings.Language=0; Loc.Init();
        GlobalSettings.NewGame=GlobalSettings.IndustryCareerStarted=GlobalSettings.TutorialCompleted=true;
        GlobalSettings.LoadGame=GlobalSettings.AutoSaveEnabled=GlobalSettings.WindowGuidesEnabled=GlobalSettings.ReportPopupsEnabled=false;
        var game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.SetIndustryReplaySeed(701); game.Founder.HasCreated=true; game.Paused=true;
        game.SetCareerOpening(2010,"NA","100000");
        await Frames(); GetTree().Root.AddChild(game); GetTree().CurrentScene=game; await Frames();
        var t=game.IndustryTech;
        GD.Print($"TECH inherited={t.FoundingWallCount} proposals="+string.Join(",",t.Proposals().Select(p=>p.Id+"/"+p.Benchmark)));
        var s=game.BuildWorldDirectorySnapshot();
        GD.Print($"YEAR {s.AsOfYear} companies={s.Companies.Count} products={s.Products.Count} "+string.Join(",",s.Companies.GroupBy(c=>c.StatusKey).Select(g=>g.Key+"="+g.Count())));
        if(s.AsOfYear!=2010 || game.ProbeAlerts().Contains("address")) throw new Exception("obsolete alert");
        if(s.Companies.Count(c=>c.IsPlayer)!=1 || s.Companies.Any(c=>!c.IsOperating || c.IsHistorical || c.StatusKey is not ("active" or "controlled" or "restructuring"))) throw new Exception("company filter");
        if(!s.Products.Any(p=>p.CompanyName=="Atari")) throw new Exception("catalogue");
        GD.Print("ERA PASS");GetTree().Quit(0);
    }catch(Exception e){GD.Print("ERA FAIL "+e);GetTree().Quit(1);}}
}
public partial class GameManager { internal string[] ProbeAlerts()=>CurrentIndustryAlerts().Where(a=>a.Kind=="technology").Select(a=>a.Detail).ToArray(); }
#endif
