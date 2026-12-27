#if DEBUG
using Godot;
using System;
using System.Linq;
public partial class FlowCheck:Node
{
    public override async void _Ready(){
        try {
            GlobalSettings.NewGame=GlobalSettings.TutorialCompleted=true;GlobalSettings.LoadGame=GlobalSettings.AutoSaveEnabled=false;
            var gm=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated=true;await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().Root.AddChild(gm);
            await ToSignal(GetTree().CreateTimer(.5),SceneTreeTimer.SignalName.Timeout);
            await gm.FlowCheckUi(); GetTree().Quit();
        }catch(Exception e){GD.PrintErr("FLOW_FAIL "+e);GetTree().Quit(1);}
    }
}
public partial class GameManager
{
    internal async System.Threading.Tasks.Task FlowCheckUi(){
        var page=WorkspaceUi.Stack(8);_uiLayer.AddChild(page);
        AddClimateTargets(page,null,Array.Empty<ClimateSpace>(),()=>{},true);
        var flow=WorkspaceUi.Actions();page.AddChild(flow);
        bool clicked=false;GovernanceButton(flow,GT("commission"),()=>clicked=true);
        foreach(int width in new[]{720,310,720}){
            page.Size=new(width,500);await ToSignal(GetTree().CreateTimer(.3),SceneTreeTimer.SignalName.Timeout);
            var fields=page.FindChildren("*","SpinBox",true,false).Cast<SpinBox>().ToArray();
            if(fields.Length!=2)throw new Exception("fields");
            foreach(var spin in fields){var label=spin.GetParent().GetChild<Label>(0);
                GD.Print($"FLOW_FIELD {width} {label.Text} {label.Size} {spin.GetRect()}");
                if(label.Size.X<100||label.GetRect().Intersects(spin.GetRect())||spin.Size.Y>70)throw new Exception("temperature");}
            if((fields[0].GlobalPosition.Y==fields[1].GlobalPosition.Y)!=(width>400))throw new Exception("wrapping");
            var b=flow.GetChild<Button>(0);GD.Print($"FLOW_BUTTON {width} {b.Text} {b.Size}");
            if(b.Size.X<60||b.Size.Y>70||b.Text.Length==0)throw new Exception("commission");
            b.EmitSignal(BaseButton.SignalName.Pressed);if(!clicked)throw new Exception("click");
        }
        page.Hide();_studioToasts.Clear();FinishStudioNotice();
        var entry=new IndustryMonthEvent("quarter",IndustryMonthEventCategory.Quarter,default,9);
        foreach(string message in new[]{MonthEventMessage(entry),"收入 +¥550,250 支出 -¥1,200"}){
            _studioToastCompleted=3;_studioToasts.AddLast(new StudioToast(MonthEventTitle(entry),message,Colors.Brown,30));ShowNextStudioNotice();
            await ToSignal(GetTree().CreateTimer(.6),SceneTreeTimer.SignalName.Timeout);
            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            var sc=(ScrollContainer)_noticePanel.FindChild("NoticeBody",true,false);
            using var im=GetViewport().GetTexture().GetImage();var ratio=(Vector2)im.GetSize()/GetViewport().GetVisibleRect().Size;
            var t=sc.GetGlobalTransformWithCanvas();var a=(Vector2I)(t.Origin*ratio);var end=(Vector2I)((t*sc.Size)*ratio);
            int dark=0;for(int y=a.Y;y<end.Y;y++)for(int x=a.X;x<end.X-15;x++)if(im.GetPixel(x,y).V<.7f)dark++;
            GD.Print($"FLOW_NOTICE {sc.Size} ink={dark} {message}");
            if(!sc.IsVisibleInTree()||sc.Size.Y<12||dark<60)throw new Exception("blank notice");
            DismissStudioToast(_studioToasts.First);
        }
        GD.Print("FLOW_PASS");
    }
}
#endif