#if DEBUG
using Godot;
using System;
using System.Threading.Tasks;
public partial class DeskCheck: Node
{
    public override async void _Ready(){
        try {
            GlobalSettings.TutorialCompleted=GlobalSettings.NewGame=true;
        GlobalSettings.NewGame=false;GlobalSettings.LoadGame=true;
        string path=GlobalSettings.GetSavePath();
        if(!ProjectSettings.GlobalizePath(path).Contains("desk-beta3"))throw new Exception("isolated profile required");
        using (var zip=System.IO.Compression.ZipFile.OpenRead(ProjectSettings.GlobalizePath("res://备份/v0.3.3beta7_已验证修复_发行快照_20261211-160016.zip"))) {
            int slot=int.Parse(OS.GetEnvironment("DESK_SLOT"));
            var entry=zip.GetEntry($"extract/dev_tests/ai_research/.runs/ai-b57f3ea1b2a6/profile/Godot/app_userdata/ai-b57f3ea1b2a6/savegame_slot{slot}.json");
            using var src=entry.Open(); using var dest=System.IO.File.Create(ProjectSettings.GlobalizePath(path));src.CopyTo(dest); GD.Print("DESK_ARCHIVE "+entry.Name);
        }
            GlobalSettings.WindowGuidesEnabled=GlobalSettings.AutoSaveEnabled=false;
            var gm=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated=true;await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().Root.AddChild(gm);
            await ToSignal(GetTree().CreateTimer(.6),SceneTreeTimer.SignalName.Timeout);
            await gm.DesktopCheck(); GetTree().Quit();
        }catch(Exception ex){GD.PrintErr("DESK_FAIL "+ex);GetTree().Quit(1);}
    }
}
public partial class GameManager
{
    internal async Task DesktopCheck(){
        var b=new Button{Text="🔍"};_uiLayer.AddChild(b);var l=new Label{Text="🎮 游戏"};_uiLayer.AddChild(l);
        if(b.Icon==null||b.Text!=""||l.Text!="游戏")throw new Exception("icons");
        l.Text="📝 速通大赛";await ToSignal(GetTree().CreateTimer(.25),SceneTreeTimer.SignalName.Timeout);
        if(l.Text!="速通大赛")throw new Exception(l.Text); GD.Print("DESK_ICONS_PASS");
        if(_uiLayer.HasNode("StudioDesk") || !_normalShelf.IsVisibleInTree())throw new Exception("new game");
        if(HasIndustryCampaign||_uiLayer.HasNode("StudioDesk"))throw new Exception("load legacy");
        GD.Print("DESK_LOAD_PASS "+GameMonth);
        GameMonth=78;GD.Print("DESK_SIMULATED_YEAR "+CalendarYearAt(GameMonth));
        _studioToasts.Clear();FinishStudioNotice();
        ShowToast("📝 速通大赛","比赛已结束，成绩已记录。",Colors.Brown,40);
        foreach(bool world in new[]{false,true}){
            PresentOffice(world);await ToSignal(GetTree().CreateTimer(.45),SceneTreeTimer.SignalName.Timeout);
            var body=(ScrollContainer)_noticePanel.FindChild("NoticeBody",true,false);
            GD.Print($"DESK_STATUS {world} old={_uiLayer.HasNode("StudioDesk")} new={_normalShelf.IsVisibleInTree()} notice={_noticePanel.GetGlobalRect()} body={body.Size} shelf={_normalShelf.GetGlobalRect()}");
            if(_uiLayer.HasNode("StudioDesk")||!_normalShelf.IsVisibleInTree()||!body.IsVisibleInTree()||body.Size.Y<10||_noticePanel.GetGlobalRect().Intersects(_normalShelf.GetGlobalRect())) throw new Exception("overlap");
        } GD.Print("DESK_PASS");
    }
}
#endif