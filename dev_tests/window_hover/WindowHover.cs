#if DEBUG
using Godot;
using System;
public partial class WindowHover:Node
{
    public override async void _Ready()
    {
        try {
            await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            var panel=new DragPanel{Size=new(600,350),Position=new(60,75)}; AddChild(panel);
            WorkspaceUi.SheetBody(panel,"Test",()=>{},out var scroll);
            await ToSignal(GetTree().CreateTimer(.2),SceneTreeTimer.SignalName.Timeout);
            foreach(var name in new[]{"WindowMinimize","WindowClose"}){
                var b=panel.GetNode<Button>(name);
                foreach(var state in new[]{"icon_normal_color","icon_color","icon_hover_color","icon_focus_color"})b.AddThemeColorOverride(state,Colors.Magenta);
                Rect2I? first=null;
                foreach(bool hovering in new[]{false,true,false}){
                    var point=hovering?b.GetGlobalRect().GetCenter():new Vector2(10,10);
                    GetViewport().PushInput(new InputEventMouseMotion{Position=point,GlobalPosition=point},true);
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    if(b.IsHovered()!=hovering)throw new Exception("mouse "+name);
                    using var image=GetViewport().GetTexture().GetImage();
                    var t=b.GetGlobalTransformWithCanvas();var ratio=(Vector2)image.GetSize()/GetViewport().GetVisibleRect().Size;
                    var start=(Vector2I)(t.Origin*ratio);var end=(Vector2I)((t*b.Size)*ratio);
                    var min=end;var max=start;
                    for(int x=start.X;x<end.X;x++)for(int y=start.Y;y<end.Y;y++){
                        var c=image.GetPixel(x,y);if(c.R<.7f||c.B<.7f||c.G>.4f)continue;
                        var p=new Vector2I(x,y);min=min.Min(p);max=max.Max(p);
                    }
                    Rect2I rect=new(min,max-min+Vector2I.One);GD.Print($"ICON {name} {hovering} {rect}");
                    if(max.X<=min.X || (first!=null && first.Value!=rect))throw new Exception("icon drift");first=rect;
                }
            }
            GD.Print("ICON_PASS");GetTree().Quit();
        } catch(Exception e){GD.PrintErr("ICON_FAIL "+e);GetTree().Quit(1);}
    }
}
#endif