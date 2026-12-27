#if DEBUG
using Godot;
using System.Linq;
using System.Threading.Tasks;
public partial class JointCareer
{
    private async Task AboutCredits()
    {
        var menu = GD.Load<PackedScene>("res://scenes/menu.tscn").Instantiate<MenuManager>();
        await Frame();
        GetTree().Root.AddChild(menu); GetTree().CurrentScene = menu;
        for (int i=0;i<45;i++) await Frame();
        var notice = menu.FindChild("FirstLaunchNotice", true, false);
        if (notice != null) {
            var confirm = notice.FindChildren("*", "Button", true, false).OfType<Button>().Single(x => x.Text == Loc.Tr("boot.ea_notice.confirm"));
            Check(confirm.HasFocus(), "first-launch confirmation not focused");
            foreach (bool down in new[] { true, false }) {
                GetViewport().PushInput(new InputEventKey { Keycode=Key.Enter, Pressed=down }, true);
                await Frame();
            }
            for(int i=0;i<40;i++) await Frame();
        }
        var button = (Button)menu.FindChild("About", true, false);
        Check(button != null && button.IsVisibleInTree(), "About shortcut hidden");
        var point = button.GetGlobalRect().GetCenter();
        GetViewport().PushInput(new InputEventMouseMotion { Position=point, GlobalPosition=point }, true);
        await Frame();
        foreach (bool down in new[] { true, false }) {
            GetViewport().PushInput(new InputEventMouseButton { Position=point, GlobalPosition=point, ButtonIndex=MouseButton.Left, Pressed=down }, true);
            await Frame();
        }
        for (int i=0;i<10;i++) await Frame();
        var panel = (Control)menu.FindChild("AboutSheet",true,false);
        var credit = panel.FindChildren("*","RichTextLabel",true,false).OfType<RichTextLabel>().Single(x=>x.Text==Loc.Tr("about.ai_credit"));
        for(Node n=credit.GetParent();n!=null;n=n.GetParent()) if(n is ScrollContainer scroll) scroll.EnsureControlVisible(credit);
        await Frame(); await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        var text=credit.GetParsedText();
        Check(credit.IsVisibleInTree() && credit.GetGlobalRect().Intersects(GetViewport().GetVisibleRect()) && credit.BbcodeEnabled && credit.Text.Split("[url=https://").Length==5 && new[]{"DeepSeek","GPT","Claude","Gemini"}.All(s=>text.Contains(s)),"missing rendered credits");
        GD.Print($"ABOUT_RENDER {credit.GetPath()} {credit.GetGlobalRect()} {credit.Text} {text}");
    }
}
#endif
