using Godot;
using System;
using System.Linq;
public partial class GameManager {
    private Label _hudHint;
    private Button _hintOwner;
    private void HudHint(Button b,bool side=false){
        string saved="";int generation=0;
        var window = GetWindow();
        b.MouseEntered+=async ()=>{
            if (!window.HasFocus() || _hintOwner == b) return;
            var token=++generation;saved=b.TooltipText;b.TooltipText="";_hintOwner=b;
            await ToSignal(GetTree().CreateTimer(.4,true,false,true),SceneTreeTimer.SignalName.Timeout);
            if(token!=generation||!Alive(b)||!b.IsVisibleInTree()||_hintOwner!=b||string.IsNullOrWhiteSpace(saved))return;
            if (!window.HasFocus() || _campusView is { IsCameraDragging: true }) { End(); return; }
            if(!Alive(_hudHint)){_hudHint=WorkspaceUi.Text("",14,WorkspaceUi.Ink);_hudHint.Name="HudHover";_hudHint.MouseFilter=Control.MouseFilterEnum.Ignore;_hudHint.ZIndex=64;var bg=Theme.Panel(WorkspaceUi.Paper,new Color("bda788"),5,1);bg.ContentMarginLeft=bg.ContentMarginRight=8;bg.ContentMarginTop=bg.ContentMarginBottom=5;_hudHint.AddThemeStyleboxOverride("normal",bg);_uiLayer.AddChild(_hudHint);}
            var screen=b.GetViewportRect();var r=b.GetGlobalRect();_hudHint.Text=saved;_hudHint.AutowrapMode=TextServer.AutowrapMode.WordSmart;float w=Math.Min(screen.Size.X-16,Math.Clamp(_hudHint.GetThemeFont("font").GetStringSize(saved,fontSize:14).X+22,90,284));_hudHint.Size=new(w,1);_hudHint.Size=new(w,_hudHint.GetMinimumSize().Y);var sz=_hudHint.Size;
            var avoid=_uiLayer.FindChildren("*","Control",true,false).OfType<Control>().Where(c=>c.IsVisibleInTree()&&(c is BaseButton or ScrollBar || c==_noticePanel || c is Label&&c!=_hudHint)).Select(c=>c.GetGlobalRect().Grow(4)).ToArray();
            var right=new Vector2(r.End.X+8,r.GetCenter().Y-sz.Y/2);var left=new Vector2(r.Position.X-sz.X-8,right.Y);var above=new Vector2(r.GetCenter().X-sz.X/2,r.Position.Y-sz.Y-8);var below=new Vector2(above.X,r.End.Y+8);
            var starts=side?new[]{right,left,above,below}:new[]{above,below,right,left};_hudHint.Hide();for(int d=0;d<Math.Max(screen.Size.X,screen.Size.Y);d+=8)foreach(var start in starts)for(int sign=1;sign>=-1;sign-=2){var axis=start==right||start==left?Vector2.Down:Vector2.Right;var pt=start+axis*d*sign;var q=new Rect2(pt.Clamp(screen.Position+Vector2.One*4,screen.End-sz-Vector2.One*4),sz);if(!screen.Encloses(q)||avoid.Any(x=>x.Intersects(q)))continue;_hudHint.GlobalPosition=q.Position;_hudHint.Show();return;}
        };
        void End(){generation++;if(_hintOwner==b){_hintOwner=null;if(Alive(_hudHint))_hudHint.Hide();}if(Alive(b)&&!string.IsNullOrEmpty(saved))b.TooltipText=saved;saved="";}
        void Recheck()
        {
            if (!Alive(b) || !b.IsInsideTree() || !window.HasFocus()) return;
            var hover = window.GuiGetHoveredControl();
            if (hover != b && (hover == null || !b.IsAncestorOf(hover))) End();
        }
        void OnFocus()
        {
            if (_hintOwner == b || !string.IsNullOrEmpty(saved)) Callable.From(Recheck).CallDeferred();
        }
        window.FocusEntered += OnFocus;
        b.MouseExited += () => { if (window.HasFocus()) End(); };
        b.TreeExiting += () => { window.FocusEntered -= OnFocus; End(); };
        b.VisibilityChanged += () => { if (!b.IsVisibleInTree()) End(); };
    }
}