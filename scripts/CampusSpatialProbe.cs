#if DEBUG
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class GameManager {
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessageW(IntPtr hwnd,uint message,UIntPtr flags,IntPtr point);

    private async void RunSpatialProbe(){try{
        async Task Frames(int n=4){for(int i=0;i<n;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
        for(int i=0;i<200&&Engines.Count==0;i++)await Frames(1);
        SetProcess(false);_res.SetCashDuringPlay(1000000,"cash_adjustment");var garage=EnsureStarterGarageTitle();
        // Production buttons and viewport hit-testing receive down/motion/up. No direct draft or submit calls.
        bool held=false;void Mouse(Window w,Vector2 point,bool? press=null){if(press.HasValue)held=press.Value;var pixel=point*w.Size.X/w.GetVisibleRect().Size.X;IntPtr hwnd=(IntPtr)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle,w.GetWindowId());if(!PostMessageW(hwnd,press==null?0x200u:press.Value?0x201u:0x202u,held?1u:0u,(IntPtr)(((int)pixel.Y<<16)|((int)pixel.X&65535))))throw new Exception("Windows mouse queue failed");}
        async Task Click(Window w,Vector2 pt){Mouse(w,pt);await Frames(3);Mouse(w,pt,true);await Frames(3);Mouse(w,pt,false);await Frames();}
        if(Godot.OS.GetCmdlineUserArgs().Contains("--overlap"))throw new NotSupportedException("This checkout does not include the overlap probe.");else if(Godot.OS.GetCmdlineUserArgs().Contains("--dock-test"))await ProbeCompanyDock(Frames,Click);else await ProbeBuildOverlay(Frames,Click);GetTree().Quit();
    }catch(Exception e){GD.PrintErr("SPATIAL_FAIL "+e);GetTree().Quit(1);}}
}
#endif
