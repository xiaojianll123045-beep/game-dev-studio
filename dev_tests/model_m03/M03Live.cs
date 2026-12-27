using System;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using Godot;
public partial class GameManager {
    internal void M03Start(){SetProcess(false);ResMgr.SetCashDuringPlay(1_000_000_000,"cash_adjustment");GameMonth=(2012-CampaignStartYear)*12;
        if(InStarterGarage && !_roomMgr.TryPurchaseStudioExpansion())throw new InvalidOperationException("garage expansion");}
    internal (CampusRenderSnapshot, CampusRenderSnapshot) M03Build(string id){
        var package=CampusPresetChoices().First(c=>c.Package.Id==id).Package;
        _campusRegion="NA";_campusGaragePreview=false;
        SubmitPresetConstruction(package,new(_campusRegion,"Studio",null,true),package.Preset.Stages(package.Scope).ToArray(),false,out int siteId,out _);
        var site=Estate.Sites().Single(s=>s.Id==siteId);int months=site.Work;
        for(int i=0;i<months && site.Work>0;i++){GameMonth++;AdvanceConstructionWork(site);}
        if(months<=0 || site.Work!=0 || site.Job!=null)throw new InvalidOperationException("work completion "+id);
        _campusFloor=Estate.Floors.First(f=>f.TitleId==siteId).Id;var floor=CampusSnapshot();
        _campusFloor=Estate.Floors.First(f=>f.Region==_campusRegion && f.TitleId==0).Id;var overview=CampusSnapshot();
        if(floor.Survey?.Level.PresetId!=id || overview.Survey!=null || overview.StarterGarage || !overview.Blocks.Any(b=>b.PresetId==id))throw new InvalidOperationException("snapshot identity "+id);
        GD.Print($"M03_LIVE {id} site={siteId} months={months} work={site.Work} level={floor.Floor} blocks={overview.Blocks.Length}");return(floor,overview);
    }
}
internal partial class CampusView {
    internal void M03Default(CampusRenderSnapshot snapshot,bool floor) {
        _yaw=.56f; _pan=_targetPan=Vector3.Zero; _zoom=_targetZoom=floor?21:StartingDistance(snapshot);
        SetInspection(true);Present(snapshot);PlaceCamera();
    }
}
public partial class M03Probe {
    private async Task M03Live(GameManager gm) {
        GlobalSettings.NewGame=GlobalSettings.IndustryCareerStarted=true;GlobalSettings.LoadGame=false;
        GlobalSettings.TutorialCompleted=true;GlobalSettings.AutoSaveEnabled=false;GlobalSettings.WindowGuidesEnabled=false;
        gm.EnableIndustryHeadless();gm.SetIndustryReplaySeed(42);gm.Founder.HasCreated=true;gm.Paused=true;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild,gm);for(int i=0;i<200 && gm.Engines.Count==0;i++)await M03Frame();
        gm.Paused=true;gm.M03Start();var v=new CampusView{Size=new(1280,720)};AddChild(v);
        foreach(string id in new[]{"BP21","BP26"}) {
            var (floor,overview)=gm.M03Build(id);
            foreach(bool close in new[]{false,true}) {v.M03Default(close?floor:overview,close);for(int i=0;i<8;i++)await M03Frame();
                using var img=v.M03Image();if(img.SavePng(Path.GetFullPath($"../../reports/M03/截图/后2-{id}-实建{(close?"施工":"总览")}.png"))!=Error.Ok)throw new IOException(id);}
        }
        GD.Print("M03_LIVE_PASS");
    }
}
