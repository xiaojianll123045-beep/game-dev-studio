#if DEBUG
using Godot;
using System;
public partial class TutorialPause : Node
{
    public override async void _Ready(){
        try {
            GlobalSettings.NewGame=true;
            GlobalSettings.TutorialCompleted=GlobalSettings.LoadGame=GlobalSettings.AutoSaveEnabled=false;
            var gm=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated=true;
            await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().Root.AddChild(gm);

            float start=0f;
            await ToSignal(GetTree().CreateTimer(1.5),SceneTreeTimer.SignalName.Timeout);
            var btn=gm.FindChild("StartTutorial",true,false) as Button;
            if(btn==null||!btn.IsVisibleInTree()||!gm.Paused||gm.TutorialClockFraction!=start)throw new Exception($"offer {btn} {gm.Paused} {start} {gm.TutorialClockFraction}");
            btn.EmitSignal(BaseButton.SignalName.Pressed);
            await ToSignal(GetTree().CreateTimer(.8),SceneTreeTimer.SignalName.Timeout);
            if(!gm.Paused||gm.TutorialClockFraction!=start)throw new Exception("guide running");
            gm.SetStudioClockPaused(false);
            await ToSignal(GetTree().CreateTimer(.8),SceneTreeTimer.SignalName.Timeout);
            if(gm.Paused||gm.TutorialClockFraction<=start)throw new Exception($"resume paused={gm.Paused} progress={gm.TutorialClockFraction}");
            GD.Print($"TUTORIAL_PAUSE_PASS offer and guide={start} resumed={gm.TutorialClockFraction}");GetTree().Quit();
        } catch(Exception ex){GD.PrintErr("TUTORIAL_PAUSE_FAIL "+ex);GetTree().Quit(1);}
    }
}
public partial class GameManager { internal float TutorialClockFraction => _industryClock.MonthFraction; }
#endif