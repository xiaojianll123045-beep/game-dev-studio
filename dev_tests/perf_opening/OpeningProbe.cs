using Godot;
using System;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Diagnostics;
using System.Threading.Tasks;

// Run via run.ps1 in a fresh isolated profile. Buffer everything until the final frame.
public partial class OpeningProbe : Node
{
    struct Frame {
        public string Phase;
        public double Begin, Pre, Post, End, Input, Query;
        public int Gc, Gen2;
        public long Bytes;
        public float Move, Angle;
        public bool Focus, Paused;
        public int Month, After;
        public double Delta, Presented, BeforeClose;
        public int Starts, Publications;
    }
    readonly Frame[] data = new Frame[8192];
    int index = -1;
    GameManager game;
    readonly (int Frame,int Phase,int Day,double Elapsed,long Allocated,int Gen0)[] samples=new (int,int,int,double,long,int)[2048];
    int used;
    readonly System.Collections.Generic.List<(int Frame, double Time)> recoveryCommits = new(2);
    void Mark(int phase){
        if(index<0)return;
        ref var f=ref data[index];
        samples[used++]=(index,phase,game.SettledBusinessDays,Now-f.Begin,GC.GetAllocatedBytesForCurrentThread()-f.Bytes,GC.CollectionCount(0)-f.Gc);
    }
    static double Now => Stopwatch.GetTimestamp() * (1000d / Stopwatch.Frequency);
    async Task Tick(int n=1){ while(n-->0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); }
    static void Require(bool ok,string reason){ if(!ok) throw new Exception(reason); }
    T Find<T>(string name) where T:Node => GetTree().Root.FindChild(name,true,false) as T;
    async Task<T> Wait<T>(string name) where T:Node {
        for(int i=0;i<360;i++){if(Find<T>(name) is T node)return node;await Tick();}
        throw new Exception(name);
    }
    static void Press(Button b) => b.EmitSignal(Button.SignalName.Pressed);
    void Pre(){ if(index>=0)data[index].Pre=Now; }
    void Post(){ if(index>=0)data[index].Post=Now; }
    void Begin(string phase){
        ref var d=ref data[++index]; d.Begin=Now; d.Phase=phase; d.Focus=GetWindow().HasFocus();
        d.Month=game.GameMonth;d.Paused=game.Paused;d.Delta=GetProcessDeltaTime();d.Gc=GC.CollectionCount(0); d.Gen2=GC.CollectionCount(2); d.Bytes=GC.GetAllocatedBytesForCurrentThread();
    }
    void End(){
        ref var d=ref data[index]; d.End=Now; d.After=game.GameMonth; d.Gc=GC.CollectionCount(0)-d.Gc; d.Gen2=GC.CollectionCount(2)-d.Gen2;
        d.Bytes=GC.GetAllocatedBytesForCurrentThread()-d.Bytes;
    }
    void Click(Button b){double t=Now;Press(b);data[index].Input=Now-t;}
    Camera3D cam;
    readonly InputEventMouseMotion[] moves=new InputEventMouseMotion[120];
    readonly InputEventMouseButton down=new(),up=new();
    void Prepare(Window root){
        var center=(Vector2)root.Size/2;
        down.Position=down.GlobalPosition=up.Position=up.GlobalPosition=center;
        down.ButtonIndex=up.ButtonIndex=MouseButton.Right;down.Pressed=true;down.ButtonMask=MouseButtonMask.Right;
        var pos=center;
        for(int i=0;i<moves.Length;i++){
            var delta=new Vector2(6,2)*(i%60<30?1:-1);pos+=delta;
            moves[i]=new InputEventMouseMotion{ButtonMask=MouseButtonMask.Right,Position=pos,GlobalPosition=pos,Relative=delta,ScreenRelative=delta};
        }
    }
    async Task Sweep(string phase,bool drag){
        var previous=cam.GlobalTransform;
        for(int i=0;i<moves.Length;i++){
            Begin(phase);double t=Now;
            if(drag){if(i==0)Input.ParseInputEvent(down);Input.ParseInputEvent(moves[i]);Input.FlushBufferedEvents();}
            data[index].Input=Now-t;await Tick();End();
            var next=cam.GlobalTransform;
            data[index].Move=previous.Origin.DistanceTo(next.Origin);
            data[index].Angle=previous.Basis.GetRotationQuaternion().AngleTo(next.Basis.GetRotationQuaternion());previous=next;
        }
        Begin(phase+"_release");if(drag){Input.ParseInputEvent(up);Input.FlushBufferedEvents();}await Tick();End();
    }
    // One down/up pair for the whole six-close window, sampling every process frame.
    async Task ContinuousDrag(){
        Require(game.GameMonth==0,"missed first month");
        var previous=cam.GlobalTransform;
        const int afterCommitFrames=12;
        try{
            for(int i=0;game.GameMonth<6 || recoveryCommits.Count<2 || index-recoveryCommits[1].Frame<afterCommitFrames;i++){
                Require(index<data.Length-3,"six settlements timed out");
                Begin("continuous_drag");double t=Now;
                if(i==0)Input.ParseInputEvent(down);
                Input.ParseInputEvent(moves[i%moves.Length]);Input.FlushBufferedEvents();
                data[index].Input=Now-t;
                await Tick();End();
                var next=cam.GlobalTransform;
                data[index].Move=previous.Origin.DistanceTo(next.Origin);
                data[index].Angle=previous.Basis.GetRotationQuaternion().AngleTo(next.Basis.GetRotationQuaternion());
                previous=next;
                if(game.GameMonth>=6)game.Paused=true;
            }
        }finally{Input.ParseInputEvent(up);Input.FlushBufferedEvents();}
        Begin("continuous_release");await Tick();End();
        Require(!Input.IsMouseButtonPressed(MouseButton.Right),"right button stuck");
        Require(recoveryCommits.Count==2&&recoveryCommits.All(save=>save.Frame>=0),"missing recovery commits");
        foreach(var (save,index) in recoveryCommits.Select((save,index)=>(save,index)))
        {
            int month=(index+1)*3;
            int crossing=Array.FindIndex(data,frame=>frame.Month==month-1&&frame.After==month);
            Require(crossing>=0&&crossing<=save.Frame,"recovery preceded its settlement");
            var commit=data[save.Frame];
            var following=data[save.Frame+1];
            var tail=data.Skip(save.Frame+1).Take(afterCommitFrames).ToArray();
            Require(tail.Length==afterCommitFrames&&tail.All(frame=>frame.Phase=="continuous_drag"&&frame.Focus&&frame.Move>.0001f),
                $"missing responsive drag frames after month {month} recovery");
            ReportWindow($"after_recovery_{month}",tail);
            GD.Print(FormattableString.Invariant($"RECOVERY month={month} frame_delay={save.Frame-crossing} elapsed_ms={save.Time-data[crossing].Begin:F3} commit_frame_ms={commit.End-commit.Begin:F3} next_frame_ms={following.End-following.Begin:F3}"));
        }
    }
    static void ReportWindow(string label,Frame[] frames){
        Require(frames.Length>0,"empty "+label);
        var times=frames.Select(f=>f.End-f.Begin).Order().ToArray();
        GD.Print($"WINDOW {label} n={times.Length} p95={times[(int)Math.Ceiling(times.Length*.95)-1]:F3} max={times[^1]:F3} over50={times.Count(x=>x>50)} over100={times.Count(x=>x>100)} over500={times.Count(x=>x>500)} moved={frames.Count(f=>f.Move>.0001f)}");
    }
    static void ReportContinuous(Frame[] all){
        var drag=all.Where(f=>f.Phase=="continuous_drag").ToArray();if(drag.Length==0)return;
        var settled=drag.Where(f=>f.Month!=f.After).ToArray();
        ReportWindow("all",drag);ReportWindow("crossing",settled);
        ReportWindow("ordinary",drag.Where(f=>f.Month==f.After).ToArray());
        var zero=drag[0].Begin;
        for(int i=0;i<drag.Length;i++){
            var f=drag[i];if(f.Month==f.After)continue;
            var before=drag[Math.Max(0,i-1)];var after=drag[Math.Min(i+1,drag.Length-1)];
            // BeforeMonthEnd is after undo capture. Whole-frame wall time includes the capture and render.
            GD.Print($"CLOSE {f.Month}->{f.After} drag_index={i} begin={f.Begin-zero:F3} before_hook={f.BeforeClose:F3} presentation={f.Presented:F3} end={f.End-zero:F3} frame_ms={f.End-f.Begin:F3} hook_to_present_ms={f.Presented-f.BeforeClose:F3} previous_ms={before.End-before.Begin:F3} next_ms={after.End-after.Begin:F3} movement={f.Move:F4} starts={f.Starts} publications={f.Publications}");
        }
        Require(settled.Select(f=>f.After).SequenceEqual(Enumerable.Range(1,6)),"month sequence");
        Require(drag.All(f=>f.Starts==f.After-f.Month&&f.Publications==f.Starts&&f.Starts is 0 or 1),"duplicate or missing settlement");
        Require(settled.All(f=>f.BeforeClose>0&&f.Presented>=f.BeforeClose&&f.Move>.0001f),"settlement timing or input");
        Require(drag.All(f=>f.Focus)&&drag.Count(f=>f.Move>.0001f)>=drag.Length*.99,"camera input loss");
    }
    void Report(){
        var all=data.Take(index+1).ToArray();ReportContinuous(all);
        GD.Print("MONTH frame segment day segment_ms allocated gen0 cumulative_ms");
        double elapsed=0;long allocated=0;int gc=0;
        for(int i=0;i<used;i++){
            var s=samples[i];if(i==0||s.Frame!=samples[i-1].Frame){elapsed=0;allocated=0;gc=0;}
            var name=s.Phase switch{-1=>"BeforeMonthEnd",-2=>"ToPresentation",_=>((MonthClosePhase)s.Phase).ToString()};
            GD.Print($"M {s.Frame} {name} {s.Day} {s.Elapsed-elapsed:F3} {s.Allocated-allocated} {s.Gen0-gc} {s.Elapsed:F3}");
            elapsed=s.Elapsed;allocated=s.Allocated;gc=s.Gen0;
        }
        foreach(var group in all.GroupBy(f=>f.Phase)){
            var frames=group.ToArray();var ms=frames.Select(f=>f.End-f.Begin).Order().ToArray();
            GD.Print($"STAT {group.Key} n={ms.Length} total={ms.Sum():F2} p50={ms[ms.Length/2]:F2} p95={ms[(int)Math.Ceiling(ms.Length*.95)-1]:F2} peak={ms[^1]:F2} over25={ms.Count(t=>t>25)} over33={ms.Count(t=>t>1000d/30)} over50={ms.Count(t=>t>50)} call={group.Sum(f=>f.Input):F3} moved={group.Count(f=>f.Move>.0001f)} path={group.Sum(f=>f.Move):F3} angle={group.Max(f=>f.Angle):F5} focusLost={group.Count(f=>!f.Focus)}");
        }
        GD.Print("TRACE id phase begin_ms wall_ms button_or_dispatch_ms lookup_ms to_pre_ms pre_post_ms post_next_ms gc0 gc2 allocated camera_step month_before month_after paused delta_s presentation_ms");
        for(int i=0;i<=index;i++){var f=data[i]; GD.Print($"F {i} {f.Phase} {f.Begin-data[0].Begin:F3} {f.End-f.Begin:F3} {f.Input:F4} {f.Query:F4} {f.Pre-f.Begin:F3} {f.Post-f.Pre:F3} {f.End-f.Post:F3} {f.Gc} {f.Gen2} {f.Bytes} {f.Move:F4} {f.Month} {f.After} {f.Paused} {f.Delta:F5} {f.Presented:F3}");}
        foreach(var phase in new[]{"early_drag","late_drag"})if(all.Any(f=>f.Phase==phase))Require(all.Count(f=>f.Phase==phase&&f.Move>.0001f)>60,"camera stationary "+phase);
        Require(all.Where(f=>f.Phase.EndsWith("drag")).All(f=>f.Focus),"drag lost focus");
    }
    string Snapshot()=>FormattableString.Invariant($"month={game.GameMonth} year={game.CalendarYearAt(game.GameMonth)} monthInYear={game.MonthInYear} days={game.SettledBusinessDays} money={game.GetNode<ResourceManager>("ResourceManager").Money:R} founder={game.Founder.Name} company={game.Founder.CompanyName} employees={game.GetNode<EmployeeManager>("EmployeeManager").Employees.Count} career={game.HasStudioClock}");
    const string Receipt="user://opening.expected";
    async Task Reload(Window root){
        GlobalSettings.EnsureLoaded();var path=GlobalSettings.GetAutoSavePath();
        GD.Print($"LOAD_PATH {path} file={FileAccess.FileExists(path)} receipt={FileAccess.FileExists(Receipt)}");Require(ProjectSettings.GlobalizePath(path).Replace((char)92,'/').StartsWith(OS.GetUserDataDir()+"/")&&FileAccess.FileExists(path)&&FileAccess.FileExists(Receipt),"no isolated autosave");
        var expected=FileAccess.GetFileAsString(Receipt);double began=Now;
        GlobalSettings.NewGame=false;GlobalSettings.LoadGame=true;GlobalSettings.CustomSavePath=path;
        StudioSaveLibrary.ActivePath=path;
        game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        root.AddChild(game);GetTree().CurrentScene=game;
        for(int i=0;i<240&&!game.HasStudioClock;i++)await Tick();
        Require(game.HasStudioClock&&game.GameMonth>0&&game.Engines.Count>0&&game.Paused,"loaded career did not start paused");
        GD.Print($"RELOAD_SCENE_READY_MS {Now-began:F2}");
        await Tick(6);string loaded=Snapshot();
        Require(game.Paused&&game.StudioMonthFraction==0,"loaded clock advanced before resume");
        GD.Print("EXPECTED "+expected);GD.Print("LOADED "+loaded);Require(loaded==expected,"recovery mismatch");
        var resume=await Wait<Button>("ToggleTime");
        Require(!resume.Disabled,"resume unavailable after load");
        float rate=game.StudioTimeRate;
        Press(resume);await Tick(6);
        Require(!game.Paused&&game.StudioTimeRate==rate&&game.StudioMonthFraction>0,"resume changed speed or left the clock stopped");
        GD.Print("OPENING_RELOAD_CLOCK_PASS");
        game.CheckTechMigrationProbe();GD.Print("PASS reload");GetTree().Quit();
    }
    public override async void _Ready(){try{
        ProcessMode=ProcessModeEnum.Always; await Tick(2);
        GD.Print("PROFILE "+OS.GetUserDataDir());Require(OS.GetUserDataDir().Contains("perf_next/work/")||OS.GetUserDataDir().Contains("perf_opening/work/"),"profile");
        var opts=OS.GetCmdlineUserArgs();var root=GetTree().Root;
        if(opts[2]=="reload"){await Reload(root);return;}
        if(opts[2]=="menu"){
            var menu=GD.Load<PackedScene>("res://scenes/menu.tscn").Instantiate();root.AddChild(menu);GetTree().CurrentScene=menu;
            await Tick(10);var times=new double[120];for(int i=0;i<times.Length;i++){double t=Now;await Tick();times[i]=Now-t;}
            Array.Sort(times);GD.Print($"MENU n=120 p95={times[113]:F2} peak={times[^1]:F2} warm={CampusPersistence.CampaignMetadataWarmed}");GetTree().Quit();return;
        }
        GlobalSettings.NewGame=true;GlobalSettings.LoadGame=false;GlobalSettings.TutorialCompleted=false;
        GlobalSettings.Language=0;GlobalSettings.DisplayMode=0;Loc.Init();Loc.SetLang(0);
        bool rapid=OS.GetEnvironment("DSH_FAST_CONFIRM")=="1";
        double launched=Now;GD.Seed(198001);game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();game.SetIndustryReplaySeed(198001);root.AddChild(game);GetTree().CurrentScene=game;
        var opening=await Wait<ConfirmationDialog>("CareerOpening");double openingMs=Now-launched;await Tick(rapid?1:6);
        root.Mode=Window.ModeEnum.Windowed;root.Borderless=true;root.Size=new(int.Parse(opts[0]),int.Parse(opts[1]));root.Position=Vector2I.Zero;
        Loc.SetLang(0);var year=Find<OptionButton>("OpeningYear");year.Select(year.GetItemIndex(1980));year.EmitSignal(OptionButton.SignalName.ItemSelected,year.Selected);await Tick(rapid?1:6);
        Require(year.GetSelectedId()==1980,"year");Press(opening.GetOkButton());await Wait<Control>("FounderCreation");await Tick(rapid?1:25);
        var start=Find<Button>("FounderStart");var dialog=Find<ConfirmationDialog>("FounderUnusedPointsConfirm");var confirm=dialog.GetOkButton();
        var stages=new System.Collections.Generic.List<(int Month,string Stage,double Ms,long Bytes)>(4096);
        bool diagnostic=OS.GetEnvironment("DSH_MONTH_UNDO_PROFILE")=="1";
        GD.Print($"MONTH_TIMING baseline={MonthTiming.UseBaseline} diagnostic={diagnostic} undo_warm={OS.GetEnvironment("DSH_MONTH_UNDO_WARM")!="0"} save_warm={OS.GetEnvironment("DSH_SKIP_SAVE_METADATA_WARMUP")!="1"} save_read_warm={OS.GetEnvironment("DSH_SKIP_SAVE_READ_METADATA_WARMUP")!="1"}");
        var undoLines=new System.Collections.Generic.List<string>(32);
        if(diagnostic)IndustryKernelMonthUndo.DiagnosticOutput=undoLines.Add;
        if(diagnostic)GameManager.RivalCloseSample=(month,name,ms,bytes)=>stages.Add((month,name,ms,bytes));
        if(diagnostic)GameManager.RecoveryBuildPhaseSample=(name,ms,bytes)=>stages.Add((game.GameMonth,name,ms,bytes));
        StudioSaveLibrary.MeasureRecoverySave=diagnostic;string saved=null;
        if(opts[2] is "tutorial" or "quick" or "continuous")ModAPI.RegisterActionHook(ModAPI.GameHook.OnSaveGame,()=>saved=Snapshot());
        if(opts[2]=="nosave")GlobalSettings.AutoSaveEnabled=false;
        bool continuous=opts[2]=="continuous";
        if(continuous||diagnostic)ModAPI.RegisterActionHook(ModAPI.GameHook.BeforeMonthEnd,()=>{
            if(index<0)return;
            data[index].Starts++;data[index].BeforeClose=Now-data[index].Begin;
            if(diagnostic)Mark(-1);
        });
        if(diagnostic)game.StudioMonthPhaseCompleted+=phase=>Mark((int)phase);
        if(continuous||diagnostic)game.TrackOpeningMonths(()=>{if(index>=0){data[index].Publications++;data[index].Presented=Now-data[index].Begin;if(!diagnostic)return;Mark(-2);if(game.GameMonth%3==0&&GlobalSettings.AutoSaveEnabled){stages.Add((game.GameMonth,"BUILD",StudioSaveLibrary.RecoveryBuildMs,0));stages.Add((game.GameMonth,"VALIDATE",StudioSaveLibrary.RecoveryValidateMs,0));stages.Add((game.GameMonth,"JOIN",StudioSaveLibrary.RecoveryCampaignJoinMs,0));stages.Add((game.GameMonth,"READ",StudioSaveLibrary.RecoveryCampaignReadMs,0));stages.Add((game.GameMonth,"READ_READY",CampusPersistence.CampaignReadMetadataWarmed?1:0,0));}}});
        Prepare(root);RenderingServer.FramePreDraw+=Pre;RenderingServer.FramePostDraw+=Post;
        GD.Print($"METADATA warmed={CampusPersistence.CampaignMetadataWarmed}");GD.Print($"RUN {root.Size} {opts[2]} 1980 {start.Text} cap={Engine.MaxFps} vsync={DisplayServer.WindowGetVsyncMode()} quality={GlobalSettings.CampusQuality} autosave={GlobalSettings.AutoSaveEnabled} save_interval={GlobalSettings.AutoSaveIntervalMonths}");
        await Tick(rapid?1:10);
        var input=Find<LineEdit>("FounderNameInput");var initial=input.Text;input.GrabFocus();
        for(int i=0;i<(rapid?2:30);i++){Begin("form");input.Text=i%2==0?initial+"A":initial;await Tick();End();}
        Begin("start");Click(start);await Tick();End();Require(dialog.Visible,"no confirm");
        for(int i=0;i<(rapid?1:15);i++){Begin("dialog");await Tick();End();}
        string ViewState(){var v=Find<Control>("CampusViewport");var w=v?.FindChildren("*","SubViewport",true,false).OfType<SubViewport>().FirstOrDefault();return $"visible={v?.IsVisibleInTree()} size={w?.Size} mode={w?.RenderTargetUpdateMode}";}
        var before=ViewState();var readyBefore=CampusPersistence.CampaignReadMetadataWarmed;double confirmFromLaunch=Now-launched;Begin("confirm");Click(confirm);double query=Now;var after=ViewState();data[index].Query=Now-query;
        SubViewport held=null;
        if(opts[2]=="defer3d"){
            held=Find<Control>("CampusViewport").FindChildren("*","SubViewport",true,false).OfType<SubViewport>().First();
            held.RenderTargetUpdateMode=SubViewport.UpdateMode.Disabled;
        }
        await Tick();End();
        if(held!=null)held.RenderTargetUpdateMode=SubViewport.UpdateMode.Always;Require(game.Founder.HasCreated,"failed start");
        Button skip=null;
        for(int i=0;i<120;i++){
            Begin("to_offer");double t=Now;skip=Find<Button>("DeclineTutorial");data[index].Query=Now-t;await Tick();End();if(skip!=null)break;
        }
        Require(skip!=null&&skip.IsVisibleInTree(),"no tutorial");
        for(int i=0;i<14;i++){Begin("offer");await Tick();End();}
        var view=Find<Control>("CampusViewport");cam=view.FindChildren("*","Camera3D",true,false).OfType<Camera3D>().First();
        Require(view.IsVisibleInTree()&&cam.Current,"no camera");
        if(opts[2]=="tutorial"){
            var accept=Find<Button>("StartTutorial");Require(accept.IsVisibleInTree(),"start tutorial");
            Begin("enter_tutorial");Click(accept);await Tick();End();
            for(int i=0;i<15;i++){Begin("inside_tutorial");await Tick();End();}
            skip=Find<Button>("SkipSpotlight");Require(skip!=null&&skip.IsVisibleInTree()&&!skip.Disabled,"skip spotlight unavailable");
        }
        Begin("skip");Click(skip);await Tick();End();Require(!IsInstanceValid(skip)||!skip.IsVisibleInTree(),"skip");
        if(opts[2]=="paused")game.Paused=true;
        if(opts[2] is "fast" or "quick"){
            GlobalSettings.AutoSaveEnabled=opts[2]=="quick";
            Require(game.StartIndustryJump(IndustryMonthJump.Budget),"jump");
        }
        if(continuous)
        {
            StudioSaveLibrary.RecoveryWriteCompleted=_=>recoveryCommits.Add((index,Now));
            try { await ContinuousDrag(); }
            finally { StudioSaveLibrary.RecoveryWriteCompleted=null; }
        }
        else{
            bool drag=opts[2]!="idle";await Sweep(drag?"early_drag":"early_idle",drag);
            for(int i=0;i<180;i++){Begin("wait");await Tick();End();}
            await Sweep("late_drag",true);
        }
        if(opts[2]=="drag")for(int j=0;j<120&&game.GameMonth<6;j++){Begin("to_six");await Tick();End();}
        if(opts[2]=="paused")for(int i=0;i<5;i++){
            Begin("manual");double t=Now;Require(game.AdvanceIndustryOneMonth(),"step");data[index].Input=Now-t;await Tick();End();
            for(int j=0;j<5;j++){Begin("after_manual");await Tick();End();}
        }
        RenderingServer.FramePreDraw-=Pre;RenderingServer.FramePostDraw-=Post;Report();
        IndustryKernelMonthUndo.DiagnosticOutput=null;
        foreach(var line in undoLines)GD.Print(line);
        foreach(var s in stages)GD.Print(FormattableString.Invariant($"SAVE_STAGE {s.Month} {s.Stage} {s.Ms:F2} {s.Bytes}"));
        if(continuous)
        {
            // Godot can load the project assembly from memory, leaving Assembly.Location empty.
            string path=ProjectSettings.GlobalizePath("res://.godot/mono/temp/bin/Debug/GameTycoon.dll");
            Require(System.IO.File.Exists(path),$"Expected Debug DLL for the performance comparison: {path}");
            using var assembly=System.IO.File.OpenRead(path);
            using var pe=new PEReader(assembly,PEStreamOptions.LeaveOpen);
            var metadata=pe.GetMetadataReader();
            Guid diskMvid=metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
            Guid loadedMvid=typeof(GameManager).Module.ModuleVersionId;
            Require(diskMvid==loadedMvid,$"Debug DLL does not match loaded game: disk={diskMvid} loaded={loadedMvid} path={path}");
            assembly.Position=0;
            GD.Print($"MONTH_TIMING_ASSEMBLY sha256={Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(assembly))} mvid={loadedMvid:D}");
        }
        GameManager.RecoveryBuildPhaseSample=null;GameManager.RivalCloseSample=null;
        GD.Print($"SAVE_TIMES build={StudioSaveLibrary.RecoveryBuildMs:F2} validate={StudioSaveLibrary.RecoveryValidateMs:F2} techRead={StudioSaveLibrary.RecoveryWorldTechReadMs:F2} techDecode={StudioSaveLibrary.RecoveryWorldTechDecodeMs:F2}");
        if(opts[2]=="paused")for(int i=0;i<2;i++){
            await Tick(15);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            using var image=GetViewport().GetTexture().GetImage();Require(image.SavePng($"user://garage{i}.png")==Error.Ok,"capture");
        }
        if(opts[2] is "tutorial" or "quick" or "continuous"){
            game.Paused=true;StudioSaveLibrary.DrainRecoveryWrites();string path=GlobalSettings.GetAutoSavePath();Require(path.StartsWith("user://"),"external save");
            for(int i=0;i<600&&!FileAccess.FileExists(path);i++)await Tick();
            Require(saved!=null&&FileAccess.FileExists(path),"save missing");
            if(continuous)
            {
                var paths=StudioSaveLibrary.RecoveryPaths();
                for(int i=0;i<2;i++)
                {
                    using var slot=SaveFileIO.Read(paths[i]);
                    int month=slot.RootElement.GetProperty("meta").GetProperty("Month").GetInt32();
                    Require(month==6-i*3,"wrong recovered month");
                    string worldHash=IndustryReplayWorld.Hash(slot.RootElement.GetRawText());
                    var layout=slot.RootElement.GetProperty("industryCampaign").GetProperty("campus_3d_scene_layout_cosmetic");
                    string campusHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(layout)));
                    GD.Print($"SLOT month={month} world_sha256={worldHash} campus_sha256={campusHash}");
                }
                Require(!FileAccess.FileExists(paths[2]),"unexpected third recovery slot");
                var latest=FileAccess.GetFileAsBytes(paths[0]);
                var previous=FileAccess.GetFileAsBytes(paths[1]);
                using var savedLatest=SaveFileIO.Read(paths[0]);
                var malformed=System.Text.Json.Nodes.JsonObject.Create(savedLatest.RootElement);
                malformed["industryCampaign"]["campus_3d_scene_layout_cosmetic"]["Version"]=99;
                bool rejected=false;
                try { StudioSaveLibrary.QueueRecoveryWrite(paths[0],stream=>System.Text.Json.JsonSerializer.Serialize(stream,malformed),()=>throw new Exception("invalid save committed")); }
                catch(JsonException) { rejected=true; }
                Require(rejected,"malformed campaign reached recovery queue");
                StudioSaveLibrary.DrainRecoveryWrites();
                Require(latest.SequenceEqual(FileAccess.GetFileAsBytes(paths[0]))&&
                    previous.SequenceEqual(FileAccess.GetFileAsBytes(paths[1]))&&
                    !FileAccess.FileExists(paths[2]),"invalid save affected recovery ring");
                GD.Print("PASS invalid recovery preserves ring");
            }
            using var receipt=FileAccess.Open(Receipt,FileAccess.ModeFlags.Write);receipt.StoreString(saved);
            GD.Print("SAVED "+saved);GD.Print("LATER "+Snapshot());
        }
        GD.Print($"BOOT rapid={rapid} opening_ms={openingMs:F2} confirm_start_ms={confirmFromLaunch:F2} read_ready_at_confirm={readyBefore}");GD.Print($"VIEW before {before} after {after}");GD.Print("PASS");GetTree().Quit();
    }catch(Exception e){GD.Print("FAILED "+e);GetTree().Quit(1);}}
}

// Test-only observer, excluded from export builds.
public partial class GameManager {
    internal void CheckTechMigrationProbe(){
        using var duplicate=JsonDocument.Parse("""{"version":1,"version":1,"evidence":[]}""");
        var json=duplicate.RootElement;
        try{WorldTechState.FromParsedSave(json,json.Deserialize<WorldTechSave>(),WorldTechCatalog.PrerequisitesFor,null);throw new Exception("duplicate accepted");}
        catch(JsonException e) when(e.Message.Contains("Duplicate world technology field")){GD.Print("PASS duplicate rejected");}
        var contract=new EngineLicense(3,EngineBizModel.Subscription,0,0,9);
        var root=JsonSerializer.SerializeToElement(new{competitors=new[]{new{name="probe",engineContract=contract}}});
        string studio=SavedRivalTechCompany(Industry,"probe");
        var row=new WorldTechEvidence("probe",studio,default,"technology_license",2,$"engine_license/{studio}/3/test");
        var old=new WorldTechSave(1,new[]{row,row with{EvidenceId="engine_license/no-match"},row with{LicenseEndMonth=27}});
        var migrated=FixLegacyEngineReceipts(root,old,Industry);
        if(!migrated.Evidence.Select(x=>x.LicenseEndMonth).SequenceEqual(new int?[]{10,3,27}))throw new Exception("wrong expiration");
        GD.Print("PASS legacy license 10 3 27");
    }
    internal void TrackOpeningMonths(Action observer)=>IndustryMonthPresentation+=observer;
}
