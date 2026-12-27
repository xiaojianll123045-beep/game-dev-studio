#if DEBUG
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

public partial class IndustryReplayAssets : Node
{
    private const BindingFlags Access = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private GameManager game;
    private string dir;
    private string mode;
    private const string Slot = "user://asset-checkpoint.json";
    private StudioFiles Files => (StudioFiles)typeof(GameManager).GetField("_files", Access).GetValue(game);
    private LotteryStation Lottery => (LotteryStation)typeof(GameManager).GetProperty("Lottery", Access).GetValue(game);
    private object Call(string method, params object[] args) => typeof(GameManager).GetMethods(Access).Single(m => m.Name==method && m.GetParameters().Length==args.Length).Invoke(game,args);
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    private async Task Frame() => await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
    private void Snapshot(string stage) {
        string raw=(string)Call("BuildSaveJson");
        File.WriteAllText(Path.Combine(dir,stage+".json"),raw);
        File.WriteAllBytes(Path.Combine(dir,stage+".world"),IndustryReplayWorld.Canonical(raw));
        Check(game.IndustryWorldHash()==IndustryReplayWorld.Hash(raw),"Hashing consumed state");
    }
    private void Drag(string id,int slot) => Call("TransferFiles",new[]{id},StudioFiles.Desktop,false,slot,false,false);
    private StudioFiles.Entry Link => Files.Items.Single(i=>i.Target=="app:division/Software");
    private void DrawRecord(string phase) {
        Check(game.TryDrawRecords(out var result),"Paid record draw failed");
        File.WriteAllText(Path.Combine(dir,"record-"+phase+".json"),JsonSerializer.Serialize(result));
    }
    public override async void _Ready() {
        try {
            var args=OS.GetCmdlineUserArgs(); dir=args[0]; mode=args[1];
            bool load=mode.StartsWith("load",StringComparison.Ordinal);
            bool scope=mode is "legacy" or "multi";
            GlobalSettings.EnsureLoaded(); GlobalSettings.Language=1; Loc.Init();
            if(mode=="profile" || mode=="load-profile") RecordCollection.Merge(RecordCollection.TrackIds,RecordCollection.TrackIds[1]);
            GlobalSettings.NewGame=!load; GlobalSettings.LoadGame=load; GlobalSettings.CustomSavePath=load?Slot:"";
            StudioSaveLibrary.ActivePath=load?Slot:null; GlobalSettings.TutorialCompleted=true;
            GlobalSettings.WindowGuidesEnabled=GlobalSettings.ReportPopupsEnabled=GlobalSettings.AutoSaveEnabled=false;
            GlobalSettings.SoundEnabled=GlobalSettings.MusicEnabled=false;
            if(load) File.Copy(Path.Combine(dir,"input.json"),ProjectSettings.GlobalizePath(Slot),true);
            game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetIndustryReplaySeed(load?9342UL:mode=="different"?844UL:843UL);
            if(scope) {
                GlobalSettings.MultiplayerCareerSaves=mode=="multi";
                if(mode=="legacy") typeof(GameManager).GetField("_calendar",Access).SetValue(game,new StudioCalendar(0,0,StudioCalendar.LegacyStartYear));
                Check(game.ReplayStreams==null,"Unexpected campaign binding");
                var other=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
                other.SetIndustryReplaySeed(843);
                if(mode=="legacy") typeof(GameManager).GetField("_calendar",Access).SetValue(other,new StudioCalendar(0,0,StudioCalendar.LegacyStartYear));
                string Model(GameManager owner) => ((LotteryStation)typeof(GameManager).GetProperty("Lottery",Access).GetValue(owner)).SaveJson();
                string first=Model(game),second=Model(other);
                Check(!first.Contains("purchasePosition") && first!=second,"Lottery fallback");
                var seedProperty=typeof(GameManager).GetProperty("RecordSeed",Access);
                Check(!Equals(seedProperty.GetValue(game),seedProperty.GetValue(other)),"Record fallback");
                var files=new StudioFiles(); var item=files.Create(StudioFiles.Desktop,"text","A");
                Check(item.Id!=new StudioFiles().Create(StudioFiles.Desktop,"text","A").Id,"File fallback");
                other.Free();game.Free(); GD.Print("ASSET_REPLAY_DONE "+mode);GetTree().Quit();return;
            }
            game.Founder.HasCreated=!load; game.Paused=true;
            await Frame(); GetTree().Root.AddChild(game); GetTree().CurrentScene=game;
            for(int i=0;i<180 && (game.Engines.Count==0 || game.UiLayer.FindChild("ToggleTime",true,false)==null);i++) await Frame();
            Check(game.HasStudioClock && game.Engines.Count>0 && game.GameMonth==(load?144:0),"Career did not open");
            game.Paused=true;game.CloseAll();
            if(!load) {
                await Frame(); Call("AnswerTutorialOffer",false);
                game.GetNode<TutorialManager>("TutorialManager").SkipAll();
                game.GetNode<ResourceManager>("ResourceManager").SetCashDuringPlay(25_000_000,"cash_adjustment");
                var close=typeof(GameManager).GetMethod("OnMonthEnd",Access).CreateDelegate<Action>(game);
                for(int i=1;i<=144;i++) {
                    game.MonthProgress=0;close();Check(game.GameMonth==i && game.Kernel.Month==i,"Lost career clock");
                    if(i%12==0) {game.CloseAll();await Frame();}
                }
                Check(Lottery.NextDrawDay() > 0 && Lottery.SalesAvailable(),"Lottery calendar");
                var empire=(EmpireState)typeof(GameManager).GetProperty("Empire",Access).GetValue(game);
                Check(empire.Found((EmpireFrame)Call("EmpireContext"),EmpireKind.Software),"Could not found software division");
                Call("SyncDivisionDesktopApps",false);Call("RefreshFiles");await Frame();
                Drag(Link.Id,14); Check(Link.Row>=0 && Link.Column>=0,"Division drag failed");
                var note=Files.Create(StudioFiles.Documents,"text","Budget.txt"); note.Text="Opening plan";
                Call("TransferFiles",new[]{note.Id},StudioFiles.Desktop,true,-1,false,false);
                Check(Files.Resolve("Budget.txt",StudioFiles.Desktop)!=null,"File copy failed");
                Check(game.SaveStudioTestReport("Asset reconciliation")!=null,"Report creation failed");
                DrawRecord("first");
                Check(Lottery.BuyDraw(Lottery.QuickPick()).Ok(),"Quick pick failed");
                Check(Lottery.BuyBulk(LotteryStation.Kind.SCRATCH,40).Ok(),"Scratch order failed");
                game.MonthProgress=0; Call("RefreshStudioInboxBadge"); Snapshot("checkpoint");
                Check((bool)Call("SaveGame",Slot) && SaveFileIO.Inspect(Slot,out _,out _),"Checkpoint failed");
                File.Copy(ProjectSettings.GlobalizePath(Slot),Path.Combine(dir,"slot.json"),true);
            } else Snapshot("restored");
            var report=Files.Items.Single(i=>i.Id.StartsWith("test-report:",StringComparison.Ordinal));
            Check(report.Text=="Asset reconciliation" && Link.Row>=0 && Link.Column>=0,"Restored file identity/layout");
            Check(Files.Rename(Link.Id,"Division Q") && Files.Rename(report.Id,"Audit.txt"),"Rename failed");
            Drag(Link.Id,21);
            var noteId=Files.Resolve("Budget.txt",StudioFiles.Desktop);Check(noteId!=null,"Lost copied file");
            Check(Files.Transfer(noteId,StudioFiles.Documents,true),"Duplicate filename copy failed");
            Check(Files.Resolve("Budget (2).txt",StudioFiles.Documents)!=null,"Missing copy suffix");
            DrawRecord("next");
            var batch=Lottery.Batches(LotteryStation.Kind.SCRATCH,0,1).Single();
            Check(Lottery.ScratchBatch(batch.id).Ok(),"Reveal failed");
            var paid=Lottery.ClaimBatch(batch.id);Check(paid.Ok() && paid.payout>0,"No payout");
            Check(Lottery.BuyDraw(Lottery.QuickPick()).Ok() && Lottery.BuyBulk(LotteryStation.Kind.SCRATCH,3).Ok(),"Continuation purchase failed");
            game.MonthProgress=0;Call("OnMonthEnd");Check(game.GameMonth==145 && game.Kernel.Month==145,"Close after orders failed");
            Snapshot("final"); GD.Print("ASSET_REPLAY_DONE "+mode);GetTree().Quit();
        }catch(Exception e){GD.PrintErr("ASSET_REPLAY_ERROR "+e);GetTree().Quit(1);}
    }
}
#endif
