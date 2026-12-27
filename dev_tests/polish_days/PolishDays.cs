#if DEBUG
using Godot;
using System;
public partial class PolishDays:Node
{
    public override async void _Ready(){
        try {
            GlobalSettings.NewGame=GlobalSettings.TutorialCompleted=true;GlobalSettings.LoadGame=GlobalSettings.AutoSaveEnabled=false;
            var gm=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated=true;await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().Root.AddChild(gm);
            await ToSignal(GetTree().CreateTimer(.5),SceneTreeTimer.SignalName.Timeout);
            gm.PolishTest();GetTree().Quit();
        }catch(Exception e){GD.PrintErr("POLISH_FAIL "+e);GetTree().Quit(1);}
    }
}
public partial class GameManager
{
    internal void PolishTest(){
        _res.SetCashDuringPlay(200000);Paused=false;_industryClock.SetSpeed(1);
        GameProject Hire(){
            var p=new GameProject{Name="Test",Scale=.5f,DevProgress=1,Phase=DevPhase.Developing,StagePlan=new(){Target=PlanTarget.Polish}};
            _devMgr.Projects.Add(p);if(!_devMgr.AssignStagePlanner(p,p.StagePlan,null))throw new Exception("hire");return p;
        }
        int days=_calendar.MonthLength(GameMonth);double dt=10d/days;
        _industryClock.RestoreFraction(10.01/days);var first=Hire();
        Paused=true;FrameIndustryClock(1);Paused=false;
        for(int i=0;i<6;i++){
            if(i>0)FrameIndustryClock(dt);
            int left=first.StagePlan==null?0:GameDevManager.PlanningDays(first,null);
            GD.Print($"POLISH_DAY {i} left={left} month={GameMonth}");
            if(left!=5-i)throw new Exception("eta");
        }
        if(first.Phase!=DevPhase.Polishing)throw new Exception("phase");
        _industryClock.RestoreFraction((days-2+.01)/days);var second=Hire();FrameIndustryClock(dt);
        var saved=System.Text.Json.JsonSerializer.Serialize(second.StagePlan);second.StagePlan=System.Text.Json.JsonSerializer.Deserialize<ProjectStagePlan>(saved);
        AdvanceBusinessThrough(_calendar.Start(GameMonth+1));
        if(GameDevManager.PlanningDays(second,null)!=3)throw new Exception("double settlement");
        GD.Print("POLISH_PASS pause midmonth five days and closing day");
    }
}
#endif