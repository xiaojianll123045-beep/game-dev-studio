#if DEBUG
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Text.Json;
public partial class StoreCapture : Node
{
    GameManager gm;
    string code, suffix;
    int count;
    string output;
    static readonly string[] probes = ["ShowTechPanel","ShowCompanyPanel","ShowRecruitPanel","ShowTeamPanel","ShowContractsPanel","ShowFinancePanel","ShowTalentTree","ShowRecordShop","ShowIndustryDistribution","ShowAutomationDesk","ShowBusinessHub","OpenInternetDesk","ShowConsoleKitDesk","OpenTalentHrDesk","OpenOfficePlan"];
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    object CallGame(string name, params object[] args) => typeof(GameManager).GetMethods(Flags).Single(m=>m.Name==name && m.GetParameters().Length==args.Length).Invoke(gm,args);
    async Task Frames(int n) { while(n-->0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); }
    async Task Capture(string name, Action action, int wait=8)
    {
        gm.CloseAll(); await Frames(3);
        action(); await Frames(wait); await ToSignal(GetTree().CreateTimer(.22),SceneTreeTimer.SignalName.Timeout);
        if(name=="Production") {
            var row=(HFlowContainer)gm.FindChild("InspirationModules",true,false);
            if(row.GetChildCount()!=6)throw new Exception("modules");
            Node p=row; while(p is not ScrollContainer)p=p.GetParent();
            var scroll=(ScrollContainer)p;
            scroll.ScrollVertical+=(int)(row.GlobalPosition.Y-scroll.GlobalPosition.Y-scroll.Size.Y*.60f);
            await Frames(6);
            if(!row.IsVisibleInTree() || !scroll.GetGlobalRect().Encloses(row.GetGlobalRect()))throw new Exception("inspiration clipped");
        }
        if(name=="OpenOfficePlan") {
            var editor=(OfficeBuildEditor)gm.FindChild("OfficeBuildLayer",true,false);
            var view=(CampusBuildViewport)gm.OfficeWorld;
            var room=gm.GetNode<RoomManager>("RoomManager");
            var target=new Vector2I(1,1);
            var piece=new OfficePlacement("snack_cart",target.X,target.Y,0);
            if(!room.PreviewOfficeEdit([], [piece]))throw new Exception("cart blocked");
            ((Button)editor.FindChild("Item_snack_cart",true,false)).EmitSignal(BaseButton.SignalName.Pressed);
            var prop=room.GarageCandidate(piece);
            var pos=view.GetGlobalTransformWithCanvas()*view.DraftCamera.UnprojectPosition(new Vector3(prop.X,0,prop.Z));
            GetViewport().PushInput(new InputEventMouseMotion{Position=pos,GlobalPosition=pos},true);
            await Frames(2);
            editor.SetProcess(false);
            typeof(OfficeBuildEditor).GetMethod("PreviewFurniture",Flags).Invoke(editor,[target]);
            await Frames(1);
            var ghost=view.FindChild("FurniturePreview",true,false) as Node3D;
            if(ghost==null || ghost.GetChildCount()<2 || !view.IsVisibleInTree())throw new Exception("preview");
        }
        if(name=="Office") {
            gm.GetNode<CanvasLayer>("TutorialLayer").Visible=false;
            await Frames(6);
        }
        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        using var img = GetViewport().GetTexture().GetImage();
        if(img.GetSize()!=new Vector2I(1920,1080) || Loc.CurrentLangCode!=code) throw new Exception(code+" "+img.GetSize()+" "+Loc.CurrentLangCode);
        string id=(++count).ToString("00");
        if(OS.GetEnvironment("CAP_BATCH31")=="1") {
            var visible = gm.FindChildren("*","Control",true,false).OfType<Control>().Where(c=>c.IsVisibleInTree() && c.GetGlobalRect().Intersects(GetViewport().GetVisibleRect())).Where(c=>{
                for(Node t=c.GetParent();t!=null;t=t.GetParent()) if(t is Control box && box.ClipContents && !box.GetGlobalRect().Intersects(c.GetGlobalRect()))return false;
                return true;
            }).Select(c=>c switch {Label l=>l.Text, Button b=>b.Text, RichTextLabel r=>r.GetParsedText(), LineEdit e=>e.Text, _=>null}).Where(v=>!string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
            GD.Print("SCREEN31 "+code+" "+id+" "+JsonSerializer.Serialize(visible,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
        }
        string dir=Path.Combine(output,id); Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,$"{id}_{suffix}.png");
        if(img.SavePng(file)!=Error.Ok) throw new IOException(file);
        if(code=="en" && OS.GetEnvironment("CAP_PROBE")=="") {
            string english=Directory.CreateDirectory(Path.Combine(output,"英语")).FullName;
            System.IO.File.Copy(file,Path.Combine(english,Path.GetFileName(file)),true);
        }
        GD.Print($"FRAME {code} {id} {name}");
    }
    public override async void _Ready()
    {
        try {
            code=OS.GetEnvironment("CAP_LANG");
            using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(ProjectSettings.GlobalizePath("res://dev_tests/steam_pack35/languages.json")));
            suffix=manifest.RootElement.GetProperty(code).GetProperty("suffix").GetString();
            output=ProjectSettings.GlobalizePath(OS.GetEnvironment("CAP_BATCH31")=="1"?"res://发行素材/多语言商店素材/本体/01-玩法截图/20261214-beta3/31":"res://"+(OS.GetEnvironment("CAP_PROBE")==""?"发行素材/多语言商店素材/本体/01-玩法截图":"dev_tests/steam_capture35/work/probe"));
            int lang=Array.IndexOf(Loc.LangNames,code); if(lang<0 || OS.GetEnvironment("GDT_QA_NO_STEAM")!="1") throw new Exception("Invalid configuration");
            GlobalSettings.EnsureLoaded(); GlobalSettings.Language=lang; Loc.SetLang(lang);
            GlobalSettings.AutoSaveEnabled=GlobalSettings.LoadGame=GlobalSettings.SoundEnabled=GlobalSettings.MusicEnabled=GlobalSettings.WindowGuidesEnabled=GlobalSettings.ReportPopupsEnabled=false;
            GlobalSettings.NewGame=GlobalSettings.TutorialCompleted=true; GlobalSettings.DisplayMode=0;GlobalSettings.Resolution=11; GlobalSettings.UIScale=1f;
            gm=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated=true; gm.Founder.CompanyName="Nova Studio"; gm.Founder.Name="Mira";
            gm.SetCareerOpening(2020,"NA",WorldOpening.For(2020).Area("NA").StandardCash);
            await Frames(1); GetTree().Root.AddChild(gm); await Frames(4); gm.Paused=true;
            GetWindow().Mode=Window.ModeEnum.Windowed; GetWindow().Borderless=true; GetWindow().Size=new(1920,1080); Input.MouseMode=Input.MouseModeEnum.Hidden;
            gm.ResMgr.SetCashDuringPlay(3800000); gm.ResMgr.EarnMoney(468500,"game_sales","Solaris");
            var employees=gm.GetNode<EmployeeManager>("EmployeeManager"); var teams=gm.GetNode<TeamManager>("TeamManager"); var room=gm.GetNode<RoomManager>("RoomManager");
            for(int i=0;i<250;i++){ if(gm.FindChild("DeclineTutorial",true,false) is Button b && b.IsVisibleInTree()){b.EmitSignal(BaseButton.SignalName.Pressed);break;} await Frames(1); }
            await Frames(18); gm.Paused=true;
            for(int i=0;i<6;i++) employees.HireEmployee(employees.GenerateRecruit());
            teams.AutoOrganize(); room.RefreshEmployees(); CallGame("RefreshOutsourcePool");
            await Frames(60);
            CallGame("PresentOffice",true);
            await ToSignal(GetTree().CreateTimer(1.15),SceneTreeTimer.SignalName.Timeout);
            CallGame("AnswerTutorialOffer",false); await Frames(10);
            if(gm.FindChild("TutorialOffer",true,false) is Control prompt && prompt.IsVisibleInTree()) throw new Exception("Guide open");
            bool refresh=OS.GetEnvironment("CAP_REFRESH")=="1";
            if(refresh){ gm.GetNode<CanvasLayer>("TutorialLayer").Visible=false;count=1; }
            else await Capture("Office",()=>{},10);
            if(OS.GetEnvironment("CAP_FIRST")=="1"){GD.Print("FIRST_OK "+code);GetTree().Quit();return;}
            var dev=Services.GameDevManager;
            var project=dev.CreateProject("Asteria",GameGenre.RPG,GameTheme.Fantasy,Platform.PC,8,MarketingStrategy.Normal,30000,.6f);
            var team=teams.Teams.OrderByDescending(t=>t.Members.Count).First();
            teams.SetPlanner(team, team.Members.OrderByDescending(e=>e.PlanningLevel).First()); dev.StartDevelopment(project,team);
            if(project.StagePlan?.PlannerId==0)dev.AssignStagePlanner(project,project.StagePlan,team.Members[0]);for(int day=0;day<55 && project.StagePlan!=null;day++)dev.AdvanceStagePlanningDay();
            project.DevProgress=.45f;project.MonthsSpent=3;project.ModuleProgressCore=.68f;project.ModuleProgressStory=.56f;project.ModuleProgressStability=.34f;project.ModuleProgressVisual=.47f;project.ModuleProgressAudio=.27f;
            await Capture("Production",()=>{var popup=new GameDevPopup(gm);gm.SetDevPopup(popup);popup.ShowProjectStatus(project);});
            if(refresh){
                count=19;
                await Capture("OpenOfficePlan",()=>CallGame("OpenOfficePlan"),20);
                GD.Print("REFRESH_OK "+code); GetTree().Quit();return;
            }
            await Capture("Leads",()=>gm.OpenGameLeads(project));
            await Capture("Wizard",()=>{var popup=new GameDevPopup(gm);gm.SetDevPopup(popup);popup.Show();popup.RenderStep0_SelectProject();});
            await Capture("Profile",()=>gm.ShowEmployeeTalent(employees.Employees.Last()));
            foreach(string page in probes) await Capture(page,()=>CallGame(page));
            if(count!=20) throw new Exception("Count "+count);
            GD.Print($"STORE_OK {code} {count}"); GetTree().Quit();
        } catch(Exception ex) { GD.PrintErr("STORE_FAILED "+ex); GetTree().Quit(1); }
    }
}
#endif
