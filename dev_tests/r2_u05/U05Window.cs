using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;

public partial class U05Window : Node
{
    public override async void _Ready()
    {
        var tree = GetTree();
        tree.CreateTimer(90).Timeout += () => tree.Quit(2);
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (!System.IO.Path.GetFullPath(OS.GetUserDataDir()).StartsWith(System.IO.Path.GetFullPath(".r2-test") + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new Exception("user dir");
            GlobalSettings.EnsureLoaded(); Loc.Init(); Loc.CurrentLang = Array.IndexOf(Loc.LangNames,args[0]);
            GetWindow().Mode=Window.ModeEnum.Windowed; GetWindow().Size=new Vector2I(1280,720); UiTheme.Attach(GetWindow());
            var game = new GameManager();
            void Set(string field,object value) => typeof(GameManager).GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(game,value);
            Set("_calendar", new StudioCalendar(0,0,2020,StudioScenarioKind.Industry));
            Set("_res", new ResourceManager()); Set("_empMgr",new EmployeeManager()); Set("_devMgr",new GameDevManager()); Set("_competitor",new CompetitorAI());
            game.ResMgr.Money = 50000000;
            game.TechAvailability.InitializeNewCareer(2020);
            foreach(string tech in new[]{"network.fixed_broadband","media.Digital","commerce.digital_payments","device.Desktop"})game.WorldTechnology.Record(new(tech,"player",WorldTechEvidenceKind.Snapshot,"U05",0,"U05/"+tech));
            var product = new OsProduct { Id="u05-os",CompanyId="player",Name="Helios",License=new(OsLicensePolicy.Retail,60), Versions=new(){new(){ Major=1,Quality=new(72,75,70,73,78),CommercialOffer=new(true,20,60,15,36), Maintenance=new(.12,12000,.1,.1), Hardware=new(){new("H1",OsHardwareKind.HomeComputer,32,8388608,true)}}}};
            game.OsProjects.Products.Add(product); game.TechAvailability.PublishSystem("player",product.Id);
            if(args[1]=="after") game.U05SeedEcosystem(product);
            var plate = new ColorRect{Color=new Color("ece9e1")}; AddChild(plate); plate.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var scroll = new ScrollContainer{HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};plate.AddChild(scroll);scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);scroll.OffsetLeft=44;scroll.OffsetRight=-44;scroll.OffsetTop=22;scroll.OffsetBottom=-22;
            var page=new VBoxContainer{SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};scroll.AddChild(page);IndustryWorkspaceTheme.Apply(page);
            var method=typeof(GameManager).GetMethod("BuildPlayerOsLifecycle",BindingFlags.Instance|BindingFlags.NonPublic);
            method.Invoke(game,new object[]{page,(Action<Action>)(action=>action()),Array.Empty<(OsHardwareTarget,string)>()});
            async Task Snap(string tag){ for(int i=0;i<4;i++) await ToSignal(tree,SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);var image=GetViewport().GetTexture().GetImage();if(image.SavePng(System.IO.Path.Combine(args[2],tag+"-"+args[0]+".png"))!=Error.Ok)throw new Exception("png"); }
            if(args[1]=="after"){
                var toggle=page.FindChild("U05VersionDetails",true,false) as CheckBox;toggle.ButtonPressed=true;
            }
            await Snap(args[1]);
            if(args[1]=="after"){
                var picker=(OptionButton)page.FindChild("U05Section",true,false);
                var form=picker.GetParent().GetChild<VBoxContainer>(1);
                void Confirm(){var b=form.FindChildren("*","Button",true,false).OfType<Button>().Last(b=>b.Text==Loc.Tr("ui.confirm"));if(b.Disabled)throw new Exception("disabled: "+b.TooltipText);b.EmitSignal(BaseButton.SignalName.Pressed);}
                var prices=form.FindChildren("*","SpinBox",true,false).OfType<SpinBox>().ToArray();prices[1].Value=68;prices[3].Value=42;Confirm();if(product.LatestVersion.CommercialOffer.RetailFee!=68||product.LatestVersion.CommercialOffer.EnterpriseSeatFee!=42)throw new Exception("prices");GD.Print("U05 retail 60 -> 68, enterprise 36 -> 42");
                string[] tags={"offer","store","sdk","patch","certification","port","compatibility","export"};
                for(int i=1;i<picker.ItemCount;i++){
                    picker.Select(i);picker.EmitSignal(OptionButton.SignalName.ItemSelected,(long)i);
                    if(i==1){var check=form.FindChildren("*","CheckBox",true,false).OfType<CheckBox>().Single();check.ButtonPressed=true;await Snap(tags[i]);var cash=game.ResMgr.Money;Confirm();if(product.LatestVersion.StoreTerms==null||game.ResMgr.Money>=cash)throw new Exception("store");GD.Print($"U05 store {cash} -> {game.ResMgr.Money}");check.ButtonPressed=false;Confirm();}
                    else if(i==2){form.FindChildren("*","SpinBox",true,false).OfType<SpinBox>().First().Value=125;await Snap(tags[i]);Confirm();var sdk=game.PreviewPlatformSdkOffer("player",new(PlatformSdkTargetKind.System,product.Id,1),new(0,0));if(sdk.Previous.KitPrice!=125)throw new Exception("sdk");GD.Print("U05 SDK -> 125");}
                    else if(i==3){form.FindChildren("*","SpinBox",true,false).OfType<SpinBox>().First().Value=.24;await Snap(tags[i]);Confirm();if(product.LatestVersion.Maintenance.MonthlyPersonYears!=.24)throw new Exception("patch");GD.Print("U05 patch 0.12 -> 0.24");}
                    else if(i==4){var auto=form.FindChildren("*","CheckBox",true,false).OfType<CheckBox>().Last();auto.ButtonPressed=false;form.FindChildren("*","SpinBox",true,false).OfType<SpinBox>().First().Value=240;await Snap(tags[i]);Confirm();if(product.LatestVersion.CertificationPolicy.Fee!=240)throw new Exception("cert");GD.Print("U05 lab fee -> 240");}
                    else if(i==5){await Snap(tags[i]);var cash=game.ResMgr.Money;Confirm();if(game.F05ActiveSoftwarePorts.Count!=1||game.ResMgr.Money>=cash)throw new Exception("port");GD.Print($"U05 port {cash} -> {game.ResMgr.Money}, due day {game.F05ActiveSoftwarePorts[0].DueDay}");}
                    else if(i==7){var choices=form.FindChildren("*","OptionButton",true,false).OfType<OptionButton>().ToArray();var engines=TechHistoryCatalog.Current.EngineVersionsByYear(2020);int e=engines.ToList().FindIndex(x=>x.Id=="commercial_native_1998");choices[0].Select(e);choices[0].EmitSignal(OptionButton.SignalName.ItemSelected,(long)e);int l=Enumerable.Range(0,choices[1].ItemCount).First(j=>choices[1].GetItemText(j)=="C");choices[1].Select(l);choices[1].EmitSignal(OptionButton.SignalName.ItemSelected,(long)l);await Snap(tags[i]);Confirm();if(!game.OsProjects.FollowUps.Any(w=>w.EngineExport!=null))throw new Exception("export");GD.Print("U05 C engine export queued");}
                    else {await Snap(tags[i]);if(i==6){Confirm();if(!game.OsProjects.FollowUps.Any(w=>w.CompatibilityTargetId!=null))throw new Exception("compat");GD.Print("U05 compatibility queued");}}
                }
                var schedule=page.FindChildren("*","Button",true,false).OfType<Button>().First(b=>b.Name=="U05Schedule");if(schedule.Disabled)throw new Exception("disabled schedule");schedule.EmitSignal(BaseButton.SignalName.Pressed);GD.Print("U05 schedule null -> "+product.LatestVersion.ScheduledSupportEndMonth);if(product.LatestVersion.ScheduledSupportEndMonth!=1)throw new Exception("schedule");
            }
            if(args[1]=="after"){
                WorkspaceUi.Clear(page); var driver=WorkspaceUi.Card(page);typeof(GameManager).GetMethod("U05Driver",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(game,new object[]{driver,(Action<Action>)(a=>a())});await Snap("driver-submit");var button=driver.FindChildren("*","Button",true,false).OfType<Button>().Single(b=>b.Text==Loc.Tr("ui.confirm"));if(button.Disabled)throw new Exception("driver "+button.TooltipText);var cash=game.ResMgr.Money;button.EmitSignal(BaseButton.SignalName.Pressed);if(product.LatestVersion.DriverCertificates.Count!=1)throw new Exception("driver missing");GD.Print($"U05 driver certificates 0 -> 1, {cash} -> {game.ResMgr.Money}");
                WorkspaceUi.Clear(page);var software=WorkspaceUi.Card(page);game.U05TestSoftwareStore(software,a=>a());var accept=software.FindChildren("*","CheckBox",true,false).OfType<CheckBox>().Single();accept.ButtonPressed=false;await Snap("application-store");software.FindChildren("*","Button",true,false).OfType<Button>().Single(b=>b.Text==Loc.Tr("ui.confirm")).EmitSignal(BaseButton.SignalName.Pressed);if(!game.U05TestSoftwareClosed())throw new Exception("app opt-out");GD.Print("U05 subscription app opts out");
            }
            WorkspaceUi.Clear(page);
            const string lid="U05_LANG";game.TechAvailability.PublishLanguage("player",lid);
            var project=new LanguageResearchProject{Id="Lumen",LanguageId=lid,CompanyId="player",Plan=new(){Name="Lumen",Tier=LanguageResearchTier.Complete,InitialSystemId="DOS",Quality=new(75,72,68,73)},State=LanguageResearchState.Completed,RaisedYear=2018,CompletedYear=2019,RequiredPersonMonths=640};
            var records=(System.Collections.Generic.Dictionary<string,LanguageResearchProject>)typeof(LanguageResearchPortfolio).GetField("_projects",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(game.LanguageResearch);records[project.Id]=project;
            var foreign=args[1]=="after"?game.U05SeedLanguageBusiness(lid):null;
            var languageCard=WorkspaceUi.Card(page);var langMethod=typeof(GameManager).GetMethod("BuildPlayerLanguageToolchain",BindingFlags.Instance|BindingFlags.NonPublic);langMethod.Invoke(game,new object[]{languageCard,(Action<Action>)(action=>action())});
            if(args[1]=="after"){
                var pick=(OptionButton)page.FindChild("U05Language",true,false);var index=Enumerable.Range(0,pick.ItemCount).First(i=>pick.GetItemText(i)=="Lumen");pick.Select(index);pick.EmitSignal(OptionButton.SignalName.ItemSelected,(long)index);
                var op=(OptionButton)page.FindChild("U05Operation",true,false);var controls=op.GetParent().GetChild<VBoxContainer>(op.GetIndex()+1);
                async Task Execute(int i,string tag,Action configure=null){op.Select(i);op.EmitSignal(OptionButton.SignalName.ItemSelected,(long)i);configure?.Invoke();await Snap(tag);var apply=controls.FindChildren("*","Button",true,false).OfType<Button>().Single(b=>b.Text==Loc.Tr("ui.confirm"));if(apply.Disabled)throw new Exception(tag+" disabled: "+apply.TooltipText);var cash=game.ResMgr.Money;apply.EmitSignal(BaseButton.SignalName.Pressed);GD.Print($"U05 {tag} {cash} -> {game.ResMgr.Money}");}
                await Execute(0,"language-0");await Execute(4,"language-open");await Execute(6,"language-6");await Execute(7,"language-7");await Execute(8,"language-conference");await Execute(9,"language-education");await Execute(10,"language-10");await Execute(11,"language-11");
                await Execute(op.ItemCount-1,"language-binding",()=>{var fields=controls.FindChildren("*","OptionButton",true,false).OfType<OptionButton>().ToArray();var engines=TechHistoryCatalog.Current.EngineVersionsByYear(2020);int e=engines.ToList().FindIndex(engine=>game.PreviewPlayerLanguageBinding(lid,engine.Id,"DOS").Allowed);if(e<0)throw new Exception("binding fixture");fields[0].Select(e);fields[0].EmitSignal(OptionButton.SignalName.ItemSelected,(long)e);int target=Enumerable.Range(0,fields[1].ItemCount).First(j=>fields[1].GetItemText(j)==Loc.Tr(TechHistoryCatalog.Current.FindSystem("DOS").NameKey));fields[1].Select(target);fields[1].EmitSignal(OptionButton.SignalName.ItemSelected,(long)target);});
                game.U05SeedPeerCertificate(lid);await Execute(1,"language-breaking");await Execute(2,"language-lts");await Execute(14,"language-project");
                int foreignIndex=Enumerable.Range(0,pick.ItemCount).First(i=>pick.GetItemText(i)==foreign);pick.Select(foreignIndex);pick.EmitSignal(OptionButton.SignalName.ItemSelected,(long)foreignIndex);op=(OptionButton)page.FindChild("U05Operation",true,false);controls=op.GetParent().GetChild<VBoxContainer>(op.GetIndex()+1);await Execute(1,"language-12");await Execute(2,"language-13");
                WorkspaceUi.Clear(page);var draft=project with{Id="Lumen 2",State=LanguageResearchState.Developing,CompletedPersonMonths=100};records[draft.Id]=draft;var scope=WorkspaceUi.Card(page);scope.AddChild(WorkspaceUi.Text(draft.Id));typeof(GameManager).GetMethod("U05Reduce",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(game,new object[]{scope,(Action<Action>)(a=>a()),draft});await Snap("scope");var reduce=scope.FindChildren("*","Button",true,false).OfType<Button>().Single(b=>b.Text==Loc.Tr("ui.confirm"));reduce.EmitSignal(BaseButton.SignalName.Pressed);if(records[draft.Id].Plan.Tier!=LanguageResearchTier.Lightweight||records[draft.Id].CompletedPersonMonths!=100)throw new Exception("scope");GD.Print("U05 scope Complete -> Lightweight; 100 person-months retained");
            }else await Snap("language-before");
            if(args[1]=="after"){
                WorkspaceUi.Clear(page);var desk=typeof(GameManager).GetMethod("BuildPlayerProductResearchDesk",BindingFlags.Instance|BindingFlags.NonPublic);
                desk.Invoke(game,new object[]{page,(Action<Action>)(a=>a())});
                var name=page.FindChildren("*","LineEdit",true,false).OfType<LineEdit>().Last(n=>n.MaxLength==60);name.Text="Helios Mobile";name.EmitSignal(LineEdit.SignalName.TextChanged,name.Text);
                var launch=name.GetParent();var architecture=launch.GetChildren().OfType<OptionButton>().ElementAt(1);architecture.Select((int)OsArchitecture.Microkernel);architecture.EmitSignal(OptionButton.SignalName.ItemSelected,(long)architecture.Selected);
                var submit=launch.GetChildren().OfType<Button>().Last();if(submit.Disabled)throw new Exception("launch unavailable");for(int frame=0;frame<5;frame++)await ToSignal(tree,SceneTree.SignalName.ProcessFrame);scroll.EnsureControlVisible(launch.GetParent().GetChild<Control>(launch.GetIndex()+1));await Snap("launch-preview");submit.EmitSignal(BaseButton.SignalName.Pressed);if(!game.OsProjects.Projects.Any(pr=>pr.Name==name.Text))throw new Exception("launch failed");GD.Print("U05 OS first release queued");
                var abi=page.FindChildren("*","OptionButton",true,false).OfType<OptionButton>().First(o=>o.AccessibilityName=="ABI");abi.Select(2);abi.EmitSignal(OptionButton.SignalName.ItemSelected,2L);var major=abi.GetParent().GetChildren().OfType<Button>().Last();scroll.EnsureControlVisible(major);await Snap("abi-preview");if(major.Disabled)throw new Exception("major unavailable");major.EmitSignal(BaseButton.SignalName.Pressed);if(!game.OsProjects.FollowUps.Any(w=>w.Kind==OsWorkKind.MajorVersion && w.Version?.BreaksAbi==true))throw new Exception("major missing");GD.Print("U05 major ABI break queued");
            }
            tree.Quit();
        }catch(Exception e){GD.PushError(e.ToString());tree.Quit(1);}
    }
}
