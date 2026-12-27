#if DEBUG
using Godot;
using System;
using System.Reflection;
using System.Text.Json;
public partial class InspirationSmoke : Node
{
    public override async void _Ready()
    {
        try {
            GlobalSettings.TutorialCompleted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var res=gm.GetNode<ResourceManager>("ResourceManager");
            var dev=gm.GetNode<GameDevManager>("GameDevManager");
            res.Money=500000; res.Inspiration=57;
            var project=dev.CreateProject("Asteria",GameGenre.RPG,GameTheme.Fantasy,Platform.PC,8,MarketingStrategy.Normal,30000,.6f);
            var popup=new GameDevPopup(gm); gm.SetDevPopup(popup); popup.ShowProjectStatus(project);
            float[] Values()=>new[]{project.ModuleProgressCore, project.ModuleProgressVisual, project.ModuleProgressAudio, project.ModuleProgressStory, project.ModuleProgressStability, project.ModuleProgressOnline};
            for(int i=0;i<7;i++){
                await ToSignal(GetTree().CreateTimer(.12), SceneTreeTimer.SignalName.Timeout);
                var row=(HFlowContainer)GetTree().Root.FindChild("InspirationModules",true,false);
                if(row.GetChildCount()!=6 || !row.IsVisibleInTree())throw new Exception("row");
                int m=Math.Min(i,5); var btn=row.GetChild<Button>(m);
                if(btn.Disabled || btn.Size.Y<1)throw new Exception("button");
                if(i==6)res.Inspiration=10;
                var old=Values();float cost=i==5?0:10;var cash=res.Inspiration;
                btn.EmitSignal(BaseButton.SignalName.Pressed);
                if(res.Inspiration!=cash-cost)throw new Exception("cost");
                for(int j=0;j<6;j++)if(Math.Abs(Values()[j]-old[j]-(m==j&&cost>0?.05f:0))>.0001)throw new Exception("progress");
                GD.Print($"INSPIRE_PASS {m} {cash}->{res.Inspiration} {Values()[m]}");
            }
            GetTree().Quit();
        } catch(Exception ex){GD.Print("INSPIRE_FAIL "+ex);GetTree().Quit(1);}
    }
}
#endif