#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Text.Json;
public partial class ExecutiveCheck : Node
{
    public override async void _Ready()
    {
        try {
            GlobalSettings.NewGame=GlobalSettings.TutorialCompleted=true; GlobalSettings.LoadGame=GlobalSettings.AutoSaveEnabled=false;
            var gm=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated=true; await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); GetTree().Root.AddChild(gm);
            await ToSignal(GetTree().CreateTimer(.6),SceneTreeTimer.SignalName.Timeout);
            await gm.CheckExecutive(); GetTree().Quit();
        } catch(Exception error){ GD.PrintErr("EXEC_FAIL "+error); GetTree().Quit(1); }
    }
}
public partial class GameManager
{
    internal async System.Threading.Tasks.Task CheckExecutive()
    {
        void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
        Paused=true; Check(ProducerAvailable,"mode"); _res.SetCashDuringPlay(5000000);
        var p=_devMgr.CreateProject("Portfolio",GameGenre.SIM,GameTheme.Modern,Platform.PC,6,MarketingStrategy.LowKey,0,.35f);
        Check(p!=null && !IsManaged(p),"legacy"); SetProducer(p,2);
        p.Producer.Spent=175; SetProducer(p,0); Check(!IsManaged(p),"manual"); SetProducer(p,2);
        var row=JsonSerializer.SerializeToElement(new {continuation=SaveProjectContinuation(p)});
        var copy=new GameProject(); RestoreProjectContinuation(row,copy);
        Check(copy.Producer is {Mode:2,Spent:175,Budget:200000},"save");
        var lower=ExecutiveCashFloor(1000); Check(lower<=ExecutiveCashFloor()-999,"cash");
        GD.Print("EXEC_SAVE_PASS mode, cash, spend");
        ProcessProducers(); var cost=p.Producer.Spent; ProcessProducers();
        Check(cost==p.Producer.Spent && p.StagePlan?.PlannerId!=0,"planner "+p.Producer.Issue);
        var popup=new GameDevPopup(this); popup.ShowProjectStatus(p);
        for(int frame=0;frame<10;frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        var labels=GetTree().Root.FindChildren("*","Label",true,false).OfType<Label>().Where(l=>l.IsVisibleInTree() && (l.Text=="制作人授权" || l.Text.Contains("不含工资"))).ToArray();
        Check(labels.Length==2 && labels.All(l=>l.Size.X>220 && l.GetLineCount()<=2),"permit layout "+string.Join(",",labels.Select(l=>l.Size)));
        GD.Print("EXEC_LAYOUT_PASS "+string.Join(",",labels.Select(l=>l.Size)));
        popup.Close(); await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        for(int i=0;i<5;i++){
            ShowExecutiveDesk(i);
            for(int frame=0;frame<5;frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            Check(_executiveWindow.IsVisibleInTree() && _executiveWindow.Size.X>300,"page "+i);
            GD.Print($"EXEC_TAB {i} {_executiveWindow.Size} brief={_executiveBrief?.Size}");
            if(i==0)GetViewport().GetTexture().GetImage().SavePng("res://.godot/executive-check/overview.png");
        }
        CloseManagementPanel(_executiveWindow); await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        StartExecutiveSkip(); Check(_industryClock.Jump==IndustryMonthJump.Executive,"skip");
        _trendMgr.ActiveTrends.Add(new MarketTrend{Name="Trigger"}); CheckExecutiveSkip(); Check(Paused && !_industryClock.Jumping,"auto stop"); _trendMgr.ActiveTrends.RemoveAt(_trendMgr.ActiveTrends.Count-1);
        GD.Print("EXEC_SKIP_PASS");
        for(int i=0;i<60 && !p.IsReleased;i++){
            Check(StepIndustryMonth(),"month close");
            GD.Print($"EXEC_MONTH {GameMonth} {p.Phase} {p.DevProgress:P1} {p.Producer.Report} {p.Producer.Issue} spent={p.Producer.Spent}");
            Check(p.Producer.Spent<=p.Producer.Budget,"budget");
        }
        Check(p.IsReleased && p.Playtest!=null,"auto launch");
        GD.Print("EXEC_PASS");
    }
}
#endif
