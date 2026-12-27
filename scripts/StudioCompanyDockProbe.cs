#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
public partial class GameManager {
    private async Task ProbeCompanyDock(Func<int,Task> frames,Func<Window,Vector2,Task> click){
        var root=GetWindow();async Task Shot(string name){await frames(6);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var im=root.GetTexture().GetImage();if(im.SavePng(ProjectSettings.GlobalizePath("res://../_logs/MAIN-UI-DOCK/"+name+".png"))!=Error.Ok)throw new Exception(name);}
        async Task Press(Control c){await click(root,c.GetGlobalRect().GetCenter());await frames(4);}
        async Task Group(int g){if(_dockPane!=g)await Press((Button)_desktopBar.FindChild("CompanyGroup"+g,true,false));if(_dockPane!=g)throw new Exception("group "+g);}
        await frames(10);await Shot("01-new-game");await Group(1);await Shot("02-expanded");var first=_iconGrid.GetChildren().OfType<StudioFileTile>().First(t=>t.Visible);var at=first.GetGlobalRect().GetCenter();root.PushInput(new InputEventMouseMotion{Position=at,GlobalPosition=at},true);await Shot("03-hover");await Press((Button)_desktopBar.FindChild("CompanyGroup1",true,false));await Shot("04-folded");
        var cs=root.ContentScaleSize;var mode=root.ContentScaleMode;var size=root.Size;root.ContentScaleSize=new(600,540);root.Size=new(600,540);await frames(8);await Group(1);await Shot("05-narrow");root.ContentScaleMode=Window.ContentScaleModeEnum.CanvasItems;root.ContentScaleSize=new(2560,1440);root.Size=new(3840,2160);await Shot("06-4k-150");root.ContentScaleMode=mode;root.ContentScaleSize=cs;root.Size=size;await frames(8);
        async Task Entries(string phase){foreach(var id in _files.Children("desktop").Where(VisibleFile).ToArray()){
            int g=(DisplayTarget(id)??"").StartsWith("app:")?1:2;await Group(g);var tile=_iconGrid.GetChildren().OfType<StudioFileTile>().Single(t=>t.FileId==id);_dockList.EnsureControlVisible(tile);await frames(4);await Press(tile);if(_dockPane!=0)throw new Exception("not activated: "+FileName(id));
            if(!Alive(_openPanel)||!_openPanel.IsVisibleInTree())throw new Exception("window not opened "+FileName(id)); GD.Print($"DOCK_ENTRY {phase} {FileName(id)} -> {DisplayTarget(id)} panel={_openPanel?.Name} explorer={_folder}");await Shot("entry-"+phase+"-"+Array.IndexOf(_files.Children("desktop").ToArray(),id));
            if(Alive(_openPanel))CloseManagementPanel(_openPanel);await frames(5);
        }}await Entries("new");if(!LoadGame("res://.garage-test/legacy-no-garage-marker.json"))throw new Exception("legacy");await frames(12);await Shot("07-legacy");await Entries("legacy");GD.Print("DOCK_LEGACY_PASS");_files.FullIndustryDesktop=true;RefreshGarageDesktop();await frames(6);await Entries("full");var site=Estate.Sites(HomeRegion).First(s=>s.Layout!=null);OpenSpatialDesk(site);await frames(8);if(!Alive(spatialOverlay))throw new Exception("build");GD.Print("DOCK_BUILD_PASS");
    }
}
#endif
