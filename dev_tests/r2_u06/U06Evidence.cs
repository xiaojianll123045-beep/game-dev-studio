using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

// The fixture supplies campaign history. Every displayed control and quote comes from GameManager.
public partial class U06Evidence : Node
{
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private GameManager game;
    private VBoxContainer sheet;
    private string folder, language;
    private int failures;
    private IndustryHardwareProduct model, donor;
    private IndustryChipProject vendorChip, own, ready;
    private Action refresh = () => {};
    private object Call(string method, params object[] args) => typeof(GameManager).GetMethods(Members).Single(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(game,args);
    private T Get<T>(string prop) => (T)typeof(GameManager).GetProperty(prop,Members).GetValue(game);
    private async Task Frames(int n) { for (int i=0;i<n;i++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); }
    private T[] Fields<T>() where T:Control => sheet.FindChildren("*",owned:false).OfType<T>().ToArray();
    private static void Choose(OptionButton field,int index) { field.Select(index); field.EmitSignal(OptionButton.SignalName.ItemSelected,index); }
    private static void Press(Button button) { if (button.Disabled) throw new Exception("Disabled: " + button.Text); button.EmitSignal(BaseButton.SignalName.Pressed); }
    private Button Action(string key,int index=0) => Fields<Button>().Where(b => b.Text == Loc.Tr(key)).ElementAt(index);
    private static void Check(bool ok,string message) { GD.Print($"U06 CHECK {ok} {message}"); if (!ok) throw new Exception(message); }

    public override async void _Ready()
    {
        try {
            var args=OS.GetCmdlineUserArgs(); language=args[0];folder=args[1];
            if (!System.IO.Path.GetFullPath(OS.GetUserDataDir()).StartsWith(System.IO.Path.GetFullPath(args[2])+System.IO.Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) throw new Exception("User directory not isolated");
            GetTree().CreateTimer(150).Timeout += () => GetTree().Quit(2);
            GlobalSettings.EnsureLoaded(); GlobalSettings.Language=Array.IndexOf(Loc.LangNames,language); Loc.Init();
            GlobalSettings.LoadGame=false; GlobalSettings.NewGame=GlobalSettings.IndustryCareerStarted=GlobalSettings.TutorialCompleted=true;
            GlobalSettings.CustomSavePath=""; GlobalSettings.AutoSaveEnabled=GlobalSettings.WindowGuidesEnabled=GlobalSettings.ReportPopupsEnabled=false;
            GlobalSettings.MusicEnabled=GlobalSettings.SoundEnabled=false; GlobalSettings.DisplayMode=0; GlobalSettings.UIScale=1;
            GetWindow().Size=new(1280,720);
            game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetCareerOpening(2000,"NA",WorldOpening.For(2000).Area("NA").StandardCash);
            game.SetIndustryReplaySeed(1211);game.Founder.CompanyName="Atlas";game.Founder.HasCreated=true;game.Paused=true;
            await Frames(1); GetTree().Root.AddChild(game);
            await Frames(12); game.SetStudioClockPaused(true);game.GameMonth=1;
            game.ResMgr.SetCashDuringPlay(100_000_000,"cash_adjustment");
            typeof(GameManager).GetField("_hardwareReport",Members).SetValue(game,71);
            var world=Get<WorldTechState>("WorldTechnology");
            foreach(string tech in new[]{"asic","hardware_design","process.250nm","fab.wafer_6in","fab.wafer_8in","risc","device.Home","media.Cartridge"})
                if (!world.IsAvailable(tech)) world.Record(new(tech,null,WorldTechEvidenceKind.Snapshot,"U06",0,"U06/"+tech));
            var hardware=Get<IndustryHardwareState>("Hardware");
            model=new(){Id=71,Name="Atlas 16",Blueprint=new(){Form=IndustryDevice.Home,Binning=true,Price=400,Asic=true},Inventory=80};
            model.F13Service.Incident=new(game.GameMonth,false);model.F13Service.AddRetail(1,"NA",120,50,.01);
            donor=new(){Id=72,Name="Atlas 8",Blueprint=model.Blueprint with {},F13Components=new(){Memory=200,Media=180}};
            hardware.Products.Add(model);hardware.Products.Add(donor);hardware.Draft.Form=IndustryDevice.Home;
            var ai=game.GetNode<CompetitorAI>("CompetitorAI").OperatingStudios.First(s => (bool)Call("CanOfferRivalTechnology",s));
            world.Record(new("eda",GameManager.RivalTechCompany(ai.Name),WorldTechEvidenceKind.Actual,"U06",game.GameMonth,"U06/EDA"));
            IndustryChipProject Chip(string id,string owner,bool published) {
                var project=game.HardwareDevelopment.TryStartChip(new(id,id,owner,IndustryChipKind.FlagshipCpu,new(id+"-arch",0,false),new(id+"-isa",IndustryInstructionSetMode.New),1,true),8);
                project.AdvanceDesign(project.DesignPersonYears);
                if(published) {project.PublishedMonth=0;project.Stock=new(){Blueprint=model.Blueprint with {},Inventory=400,InventoryValue=8000};project.SupplyTerms=new(32,24,1);}return project;
            }
            own=Chip("Atlas C1","player",true);vendorChip=Chip("Mercury R1",GameManager.RivalTechCompany(ai.Name),true);ready=Chip("Atlas C2","player",false);
            var layer=new CanvasLayer{Layer=110};AddChild(layer);
            var bg=new ColorRect{Color=WorkspaceUi.Paper};layer.AddChild(bg);bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var scroll=new ScrollContainer{Position=new(26,16),Size=new(1228,688),HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};layer.AddChild(scroll);
            var stack=WorkspaceUi.Stack();stack.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;scroll.AddChild(stack);sheet=WorkspaceUi.Card(stack);
            if(typeof(GameManager).GetMethod("U06ChipPlan",Members)==null) await Before();else await After();
            GD.Print($"U06 COMPLETE {language} failures={failures}");GetTree().Quit(failures==0?0:1);
        }catch(Exception e){GD.PushError("U06 BOOT "+e);GetTree().Quit(1);}
    }
    private async Task View(string name,Action build,Action verify=null) {
        try {
            WorkspaceUi.Clear(sheet);build();await Frames(3);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            using var image=GetViewport().GetTexture().GetImage();
            Check(image.GetSize()==new Vector2I(1280,720) && image.SavePng(System.IO.Path.Combine(folder,language+"-"+name+".png"))==Error.Ok,name+" screenshot");verify?.Invoke();
        }catch(Exception e){failures++;GD.PrintErr("U06 VIEW "+name+" "+e);}
    }
    private async Task Before() {
        await View("research",()=>Call("BuildHardwareResearchProjects",sheet,refresh));
        await View("binning",()=>Call("EngineeringCutLedger",sheet,model));
        await View("supply",()=>Call("EngineeringSupply",sheet));
        await View("capacity",()=>Call("DrawHardwareLines",sheet));
        typeof(GameManager).GetField("_hardwareReport",Members).SetValue(game,model.Id);
        await View("recall",()=>Call("DrawHardwareSales",sheet));
        Get<IndustryHardwareState>("Hardware").Draft.Form=IndustryDevice.Peripheral;
        await View("peripheral",()=>Call("DrawHardwareDesign",sheet));
    }
    private async Task After() {
        var engineering=Get<HardwareEngineeringState>("Engineering");
        engineering.DesignWinBuyer="Orion";engineering.DesignWinUnits=250;engineering.DesignWinReceipts=6250;engineering.ContractStart=1;engineering.ContractEnd=7;engineering.ContractUnit=12;
        await View("research",()=>Call("BuildHardwareResearchProjects",sheet,refresh));
        await View("binning",()=>Call("EngineeringCutLedger",sheet,model),()=>{
            var price=Fields<SpinBox>().Single();price.Value=1;Check(Action("set.apply").Disabled,"below floor");price.Value=888;Press(Action("set.apply"));Check(model.Blueprint.CutRetail==888,"cut price 888");});
        await View("component-contract",()=>Call("U06Components",sheet,model,refresh),()=>{
            Fields<SpinBox>()[0].Value=2;Fields<CheckButton>()[0].ButtonPressed=true;Press(Action("set.apply"));Check(model.F13Components.TargetMonths==2 && model.F13Components.AutoReplenish,"reserve months and automation");
            var balance=game.ResMgr.Money;Press(Action("r2.u06.sign"));Check(model.F13Components.Contracts.Count==1 && game.ResMgr.Money<balance,$"component contract {balance} -> {game.ResMgr.Money}");
            var old=donor.F13Components.Memory;Press(Action("r2.u06.transfer"));Check(donor.F13Components.Memory==old-1 && model.F13Components.Memory==1,"component transfer");});
        var hardware=Get<IndustryHardwareState>("Hardware");hardware.Draft.Form=IndustryDevice.Peripheral;
        await View("peripheral",()=>{Call("U06Peripheral",sheet,refresh);Choose(Fields<OptionButton>().Single(),1);},()=>{Press(Action("set.apply"));Check(hardware.Draft.F13PeripheralTarget==71,"peripheral target 71");});
        hardware.Draft.Form=IndustryDevice.Home;
        await View("recall",()=>Call("U06Service",sheet,model.Id,refresh),()=>{var before=game.ResMgr.Money;Press(Action("r2.u06.recall"));Check(model.F13Service.RecallBatches!=null && game.ResMgr.Money<before,$"recall {before} -> {game.ResMgr.Money}");});
        game.GameMonth++;Call("AdvanceHardwareRecall",model,true);Check(model.F13Service.RecallBatches.Sum(b=>b.Repaired)>0,"first monthly recall allocation");game.GameMonth--;
        await View("recall-progress",()=>Call("U06Service",sheet,model.Id,refresh));
        await View("ip-list",()=>Call("U06IpMarket",sheet,refresh),()=>{
            Fields<CheckButton>()[0].ButtonPressed=true;Press(Action("set.apply"));Check(game.HardwareDevelopment.PlayerChipIpListings.Count>0,"listed player IP");});
        foreach (bool core in new[]{false,true}) await View(core ? "ip-core" : "ip-isa",()=>{
            Call("U06IpMarket",sheet,refresh);var pick=Fields<OptionButton>()[0];
            Choose(pick,Enumerable.Range(0,pick.ItemCount).First(i=>pick.GetItemText(i).StartsWith(vendorChip.Spec.Name) && pick.GetItemText(i).Contains(core ? "CPU" : "ISA")));
            Fields<CheckButton>()[0].ButtonPressed=core;
        },()=>{var balance=game.ResMgr.Money;Press(Action("ui.buy"));Check(game.ResMgr.Money<balance,$"IP payment {balance} -> {game.ResMgr.Money}");});
        await View("chip-plan",()=>{var n=new LineEdit{Text="Atlas M3"};sheet.AddChild(n);Call("U06ChipPlan",sheet,n,refresh);var mode=Fields<OptionButton>()[0];Choose(mode,mode.ItemCount-1);Fields<SpinBox>()[0].Value=1;},()=>{
            Press(Action("development.post.start"));var spec=game.HardwareDevelopment.Chips.Last().Spec;Check(spec.InstructionSet.Mode==IndustryInstructionSetMode.LicensedCore && spec.InstructionSet.CoreId==vendorChip.Id,"licensed core project");});
        await View("chip-isa",()=>{var n=new LineEdit{Text="Atlas M4"};sheet.AddChild(n);Call("U06ChipPlan",sheet,n,refresh);var mode=Fields<OptionButton>()[0];Choose(mode,mode.ItemCount-2);},()=>{
            Press(Action("development.post.start"));Check(game.HardwareDevelopment.Chips.Last().Spec.InstructionSet.Mode==IndustryInstructionSetMode.LicensedImplementation,"licensed ISA project");});
        if (game.ChipEdaOffers().Any()) await View("eda",()=>Call("U06Tapeout",sheet,ready,refresh),()=>{
            var quote=game.PreviewPlayerChipTapeout(ready);var balance=game.ResMgr.Money;
            Press(Fields<Button>().First(b=>b.Text=="EDA · " + Loc.Tr("ui.buy")));
            var fresh=game.PreviewPlayerChipTapeout(ready);Check(game.ResMgr.Money<balance && fresh.Eda>quote.Eda,$"EDA {quote.Eda} -> {fresh.Eda}, cash {balance} -> {game.ResMgr.Money}");});
        await View("tapeout",()=>{Call("U06Tapeout",sheet,ready,refresh);Choose(Fields<OptionButton>()[0],0);Fields<SpinBox>()[0].Value=2;},()=>{var before=game.ResMgr.Money;Press(Action("ui.confirm"));Check(ready.ValidationRounds==2 && ready.TapeoutDueMonth.HasValue && game.ResMgr.Money<before,$"tape-out {before} -> {game.ResMgr.Money}, due {ready.TapeoutDueMonth}");});
        await View("chip-prices",()=>Call("U06ChipSales",sheet,own,refresh),()=>{Choose(Fields<OptionButton>()[0],(int)IndustryChipManufacturing.FoundryOnly);Press(Action("set.apply"));Check(own.OperatingPolicy.Manufacturing==IndustryChipManufacturing.FoundryOnly,"production policy saved");Fields<SpinBox>()[0].Value=48;Press(Action("set.apply",1));Check(own.SupplyTerms.WholesaleUnitPrice==48,"wholesale 32 -> 48");});
        await View("chip-foundry",()=>Call("U06ChipContract",sheet,own,refresh),()=>{Fields<CheckButton>()[0].ButtonPressed=true;Press(Action("r2.u06.sign"));Check(engineering.FoundryCommitments.Any(c=>c.ChipId==own.Id && c.ForeignUnit==null),"chip fixed-price commitment");});
        await View("foundry",()=>{var vendors=Call("RegionalFoundries");Call("DrawFoundryCommitmentOffer",sheet,model,vendors,refresh,null);var options=Fields<OptionButton>()[0];if(options.ItemCount>1)Choose(options,1);Fields<CheckButton>()[0].ButtonPressed=true;},()=>{var before=game.ResMgr.Money;Press(Fields<Button>().Single(b=>b.Text.StartsWith(Loc.Tr("r2.u06.sign")+" ·")));Check(game.ResMgr.Money<before,$"foundry {before} -> {game.ResMgr.Money}");});
        void SystemForm() {var n=new LineEdit{Text="Atlas Station"};sheet.AddChild(n);Call("U06SystemSource",sheet,n,refresh);var options=Fields<OptionButton>()[0];Choose(options,Enumerable.Range(0,options.ItemCount).First(i=>options.GetItemText(i)==vendorChip.Spec.Name));}
        await View("system-no-capacity",SystemForm,()=>Check(Action("r2.u06.sign").Disabled,"no upstream monthly capacity"));
        engineering.FoundryCommitments.Add(new(){Foundry="ea",Region="EA",ChipId=vendorChip.Id,OwnerId=vendorChip.Spec.OwnerId,Process=1,Start=game.GameMonth+1,End=game.GameMonth+7,Units=20,Lead=3,LockedUnitPrice=5,PrepaidShare=.2m,MinimumShare=.4m});
        await View("system",SystemForm,()=>{Press(Action("r2.u06.sign"));Check(game.HardwareDevelopment.ChipAgreements.Any(a=>a.ChipId==vendorChip.Id),"external supply agreement");});
        await View("factory",()=>Call("DrawHardwareLines",sheet));
        await View("region-price",()=>Call("DrawRegionalPriceEditor",sheet,"NA",(Action<bool>)(_=>{})));
        await View("supply-summary",()=>Call("EngineeringSupply",sheet),()=>Check(Fields<Label>().Any(l=>l.Text.Contains("¥6,250") || l.Text.Contains("¥6250")),"design win receipts in CNY"));
    }
}
