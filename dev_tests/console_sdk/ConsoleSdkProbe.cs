using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Reflection;

public partial class ConsoleSdkProbe : Node
{
    GameManager game;
    ResourceManager wallet;
    async Task Tick(int n=1){while(n-->0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
    static void Test(bool ok,string name){if(!ok)throw new Exception(name);GD.Print("CHECK "+name);}
    T Find<T>(string name) where T:Node=>GetTree().Root.FindChild(name,true,false) as T;
    async Task<T> Wait<T>(string name) where T:Node {
        for(int n=0;n<240;n++){if(Find<T>(name) is T item)return item;await Tick();}throw new Exception(name);
    }
    static void Click(Button b){Test(!b.Disabled && b.IsVisibleInTree(),"click "+b.Name);b.EmitSignal(Button.SignalName.Pressed);}
    static void Select(OptionButton b,int index){Test(index>=0 && index<b.ItemCount,"picker index "+index);b.Select(index);b.EmitSignal(OptionButton.SignalName.ItemSelected,index);}
    async Task Capture(string name){if(DisplayServer.GetName()=="headless")return;await Tick(3);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var img=GetViewport().GetTexture().GetImage();Test(img.SavePng("user://"+name+".png")==Error.Ok,"png "+name);}
    public override async void _Ready(){try{
        ProcessMode=ProcessModeEnum.Always;await Tick(2);
        Test(OS.GetUserDataDir().Replace('\\','/').Contains("agent_logs/console_sdk/work/"),"isolated profile "+OS.GetUserDataDir());
        var args=OS.GetCmdlineUserArgs();var mode=args[0];int start=int.Parse(args[1]);
        GlobalSettings.NewGame=true;GlobalSettings.LoadGame=false;GlobalSettings.TutorialCompleted=false;GlobalSettings.Language=0;GlobalSettings.DisplayMode=0;Loc.Init();Loc.SetLang(0);
        GD.Seed(198001);var root=GetTree().Root;game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();game.SetIndustryReplaySeed(198001);root.AddChild(game);GetTree().CurrentScene=game;
        var opening=await Wait<ConfirmationDialog>("CareerOpening");await Tick(4);root.Mode=Window.ModeEnum.Windowed;root.Size=new(1280,720);Loc.SetLang(0);
        var year=Find<OptionButton>("OpeningYear");Select(year,year.GetItemIndex(start));await Tick(4);Click(opening.GetOkButton());await Wait<Control>("FounderCreation");await Tick(5);
        Click(Find<Button>("FounderStart"));await Tick(3);Click(Find<ConfirmationDialog>("FounderUnusedPointsConfirm").GetOkButton());await Tick(3);
        game.Paused=true;GlobalSettings.AutoSaveEnabled=false;
        if(start==1980){var skip=await Wait<Button>("DeclineTutorial");await Tick(3);Click(skip);}
        else {await Tick(10);if(Find<Button>("DeclineTutorial") is { } skip&&skip.IsVisibleInTree())Click(skip);}
        await Tick(3);game.Paused=true;Test(game.Founder.HasCreated&&game.HasStudioClock,"career ready");
        Test(game.GameMonth==0&&game.CampaignStartYear==start,"opening "+start);wallet=game.GetNode<ResourceManager>("ResourceManager");
        if(mode=="tape")await Tape();else if(mode=="kit")await Historical();else if(mode=="switch")await Switch();else if(mode=="empty")await Empty();else if(mode=="mix")await Mix();else if(mode=="old")await Baseline();else throw new Exception("mode");
        GD.Print("PASS SDK "+mode+" "+start);GetTree().Quit();
    }catch(Exception e){GD.PrintErr("FAIL SDK "+e);GetTree().Quit(1);}}
    async Task Tape(){
        var models=game.ConsoleKitModels();var bally=models.First(m=>m.SystemId=="BALLY");
        var q=game.ReadConsoleKit(bally).Quote;float before=wallet.Money;
        Test(q.CanBuy&&q.Terms.ProgramFee==0&&q.Due>0,"available BASIC tools");
        game.ShowConsoleKitDesk();await Tick(5);Select(Find<OptionButton>("ConsoleKitModel"),Array.IndexOf(models,bally));await Tick(3);
        Click(Find<Button>("CurrentConsoleKit"));await Tick(3);
        Test(before-wallet.Money==q.Due&&game.ReadConsoleKit(bally).Quote.HasAccess,"tool debited "+q.Due);
        Test(GameTradeRules.Settings.Media.TryGetValue(IndustryMedium.Cassette,out var terms)&&terms.Minimum>0&&terms.Cost>0,"cassette manufacturing terms");
        // A finished build is the fixture. Tool entitlement, playtest, batch payment,
        // release, order fulfilment and sales all go through production operations.
        var dev=game.GetNode<GameDevManager>("GameDevManager");
        var p=new GameProject{Name="Tape Puzzle",Platform=Platform.Console,Genre=GameGenre.PZL,
            Phase=DevPhase.ReadyToRelease,DevProgress=1,MonthsSpent=6,PriceModel=PriceModel.BuyToPlay,SuggestedPrice=9.95f,
            GameplayScore=90,GraphicsScore=84,AudioScore=80,StabilityScore=95,StoryScore=80,NetworkScore=80,
            WizardPlan=new(){LanguageId="BASIC",SystemIds=["BALLY"],BaseMonths=6,ScalePercent=50}};
        dev.Projects.Add(p);
        Test(game.HasGamePlatformSdk(p)&&dev.TryApplyPlaytest(p,PlaytestChoice.Keep),"BASIC build review");
        Test(game.PreviewGameTradePolicy(p,GameTradeMix.DigitalOnly,false).Reason!=null,"digital blocked");
        var policy=game.PreviewGameTradePolicy(p,GameTradeMix.PhysicalOnly,false);
        Test(game.ApplyGameTradePolicy(p,policy),"physical only "+policy.Reason);
        var tooSmall=game.PreviewGameMediaOrder(p,Platform.Console,9);before=wallet.Money;
        Test(terms.Minimum==10&&terms.Lead==1&&tooSmall.Reason!=null&&!game.OrderGameMedia(p,tooSmall)&&wallet.Money==before,"reject 9 copies without debit");
        int units=Math.Max(100,terms.Minimum);var order=game.PreviewGameMediaOrder(p,Platform.Console,units);
        Test(order.Reason==null&&order.Batch?.Sku.Medium==IndustryMedium.Cassette&&order.Batch.Sku.ModelId=="historical/BALLY"&&order.Total>0,"tape quote "+order);
        Test(order.Batch.Manufacturing>=1.50*units&&order.Batch.License==0&&order.Batch.Arrives==game.GameMonth+1,"cassette cost, no license fee and one month lead");
        before=wallet.Money;Test(game.OrderGameMedia(p,order),"production order accepted");
        Test(Math.Abs(before-wallet.Money-order.Total)<.06&&p.TradeInventoryBeforeRelease?.Orders.Single()==order.Batch,"batch charged and queued "+order.Total);
        var reason=dev.TryLaunchProject(p);GD.Print("TAPE launch reason="+reason);
        Test(reason==null&&p.IsReleased&&p.Market!=null,"BASIC release "+reason);
        for(int month=0;month<=terms.Lead+4;month++){
            if(month>0){Test(game.AdvanceIndustryOneMonth(),"settle "+month);await Tick(2);}
            var account=p.Market;var inv=account.TradeInventory;var sku=order.Batch.Sku;
            var lines=account.Receipts.SelectMany(r=>r.Trade?.Lines??Array.Empty<GameTradeLine>()).ToArray();
            int paid=lines.Sum(l=>l.Paid),stock=inv.OnHand(sku),dealer=inv.Dealers.Where(d=>d.Sku==sku).Sum(d=>d.Units);
            int pipeline=inv.Pipeline(sku,account.LastMonth),scrap=inv.Scrapped.Where(x=>x.Sku==sku).Sum(x=>x.Units);
            GD.Print($"TAPE m={month} last={account.LastMonth} paid={paid} stock={stock} dealer={dealer} pipeline={pipeline} scrap={scrap} gross={account.Gross} net={account.Receipts.Sum(r=>r.Net)} posted={account.Posted?.CashReceived} wallet={wallet.Money}");
            Test(inv.Orders.Count==1&&paid+stock+dealer+pipeline+scrap==units,"tape conservation");
            Test(lines.Where(l=>l.Paid>0).All(l=>l.Sku==sku&&l.Region=="NA"&&(l.Route is GameTradeRoute.DirectPhysical or GameTradeRoute.Retail)),"BASIC-only physical orders");
            Test(game.GameMonth>=order.Batch.Arrives||paid==0,"no premature sales");
            Test(paid<=Math.Ceiling(game.HistoricalBallyBasicDevices("NA",game.GameMonth)),"compatible audience bound");
        }
        Test(p.Market.Receipts.Count>1&&p.Market.Receipts.SelectMany(r=>r.Trade?.Lines??Array.Empty<GameTradeLine>()).Sum(l=>l.Paid)>0,"paid tape sales");
        Test(p.Market.Gross>0&&p.Market.Receipts.Sum(r=>r.Net)>0&&p.Market.Posted?.CashReceived>0,"positive booked receipts and posted cash");
    }
    async Task Historical(){
        var models=game.ConsoleKitModels();foreach(var model in models){var q=game.ReadConsoleKit(model);GD.Print($"MODEL {model.Name} {q.Quote?.Target} share={q.MarketShare:R} due={q.Quote?.Due} can={q.Quote?.CanBuy} block={q.Quote?.BlockKey}");}
        Test(!models.Any(m=>m.SystemId=="VCS"&&game.ReadConsoleKit(m).Quote?.CanBuy==true),"bare VCS excluded");var target=models.First(m=>m.SystemId=="BALLY");var view=game.ReadConsoleKit(target);var quote=view.Quote;
        Test(quote.Target==game.SystemSdkTarget("BALLY",0)&&quote.CanBuy&&quote.Due>0,"Bally BASIC tool");
        Test(view.MarketShare>0&&view.MarketShare<=1&&quote.Terms.ProgramFee==0,"active opening systems without publisher fee");
        var rows=RegionalMarket.Regions.SelectMany(r=>game.GameDeviceCohorts(r,Platform.Console,0)).ToArray();
        var bally=rows.Where(c=>c.System=="BALLY").ToArray();double total=bally.Sum(c=>c.Units),basic=bally.Where(c=>c.BallyBasicReady).Sum(c=>c.Units);
        Test(Math.Abs(total/rows.Sum(c=>c.Units)-view.MarketShare)<1e-9&&basic>0&&basic<total,"Bally census "+total+" BASIC "+basic+" whole "+rows.Sum(c=>c.Units));
        Test(RegionalMarket.Regions.Where(r=>r!="NA").All(r=>game.HistoricalBallyBasicDevices(r,0)==0),"no foreign BASIC pool");
        GameProject Program(string language,string engine=null)=>new(){Platform=Platform.Console,WizardPlan=new(){LanguageId=language,EngineId=engine,SystemIds=["BALLY"]}};
        foreach(var c in bally){Test(game.GameRunsInCohort(Program("BASIC"),target,Platform.Console,c,0)==c.BallyBasicReady,"BASIC compatible "+c.BallyBasicReady);Test(!game.GameRunsInCohort(Program("ASM"),target,Platform.Console,c,0)&&!game.GameRunsInCohort(Program("BASIC","engine"),target,Platform.Console,c,0),"native and engine excluded");}
        game.ShowConsoleKitDesk();await Tick(5);var picker=Find<OptionButton>("ConsoleKitModel");Select(picker,Array.IndexOf(models,target));await Tick(3);
        Test(Find<Label>("ConsoleKitSystem").Text.Contains(view.SystemName)&&Find<Label>("ConsoleKitShare").Text.Contains(view.MarketShare.ToString("P2")),"visible system share");await Capture("offer");
        float cash=wallet.Money;Click(Find<Button>("CurrentConsoleKit"));await Tick(3);Test(cash-wallet.Money==quote.Due&&game.ReadConsoleKit(target).Quote.HasAccess,"charged once and acquired tools "+quote.Due);
        Test(!game.TryBuyConsoleKit(target,quote)&&cash-wallet.Money==quote.Due,"stale receipt rejected");
        Test(game.HasGamePlatformSdk(Platform.Console,target,Program("BASIC").WizardPlan)&&!game.HasGamePlatformSdk(Platform.Console,target,Program("ASM").WizardPlan)&&!game.HasGamePlatformSdk(Platform.Console,target,Program("BASIC","engine").WizardPlan),"no ASM or engine license");
        Test(game.GameTradeMedium(new(),Platform.Console,target,0)==IndustryMedium.Cassette&&!game.CanGameTradeDigital(Platform.Console,target,IndustryMedium.Digital,0),"tape only");
        Test(quote.Due==100&&quote.Terms.ProgramFee==0,"100 hardware plus software, no publishing fee");
        foreach(var m in models){var q=game.ReadConsoleKit(m).Quote;if(q?.CanBuy==true)Test(game.TryBuyConsoleKit(m,q),"buy remaining "+m.Name);}
        Select(picker,Array.IndexOf(models,target));await Tick(3);Test(Find<Label>("ConsoleKitEmpty")==null&&Find<Button>("CurrentConsoleKit") is {Disabled:true} b&&b.Text==Loc.Tr("development.console_kit.owned"),"owned distinct from empty");await Capture("owned");
        Test(game.SdkProbePersist(),"save/load");Test(game.ReadConsoleKit(target).Quote.HasAccess,"receipt restored");
    }
    async Task Empty(){
        var models=game.ConsoleKitModels();var old=models.First(m=>m.SystemId=="BALLY");var quote=game.ReadConsoleKit(old).Quote;
        var systems=(Dictionary<string,string>)typeof(TechAvailabilityState).GetField("_systems",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(game.TechAvailability);
        foreach(string id in systems.Keys.Where(id=>GameManager.HistoricalConsoleSdk(TechHistoryCatalog.Current.FindSystem(id))).ToArray())systems.Remove(id);
        game.SdkProbeOldKit();float cash=wallet.Money;Test(!game.TryBuyConsoleKit(old,quote)&&cash==wallet.Money,"delisted no charge");
        Test(!game.HasGamePlatformSdk(Platform.Console,null)&&game.HasGamePlatformSdk(Platform.PC,null),"no generic bypass, PC available");
        game.ShowConsoleKitDesk();await Tick(5);Test(Find<Label>("ConsoleKitEmpty")?.Text=="当前市面上没有主机"&&Find<Button>("CurrentConsoleKit")==null,"empty wording");await Capture("empty");
    }
    async Task Switch(){
        var seed=game.SdkProbeSeed();var m=seed.Model;var copy=seed.Copy;var first=game.ReadConsoleKit(m);var a=first.Quote;
        Test(a?.CanBuy==true&&a.Target.Id=="QA_A"&&a.Target.Version==1,"OS A ready "+a);
        Test(Math.Abs(first.MarketShare-seed.Share)<1e-9,"share "+first.MarketShare+" expected "+seed.Share);
        game.ShowConsoleKitDesk();await Tick(5);var picker=Find<OptionButton>("ConsoleKitModel");int i=Array.FindIndex(game.ConsoleKitModels(),x=>x.ProductId==m.ProductId);Select(picker,i);await Tick(2);
        var oldButton=Find<Button>("CurrentConsoleKit");var original=wallet.Money;
        game.SdkProbeSet(m,"QA_B",1);Click(oldButton);await Tick(3);
        var b=game.ReadConsoleKit(m).Quote;Test(b?.Target.Id=="QA_B"&&wallet.Money==original&&!game.TryBuyConsoleKit(m,a),"stale UI purchase cannot charge");
        Test(Find<Label>("ConsoleKitSystem").Text.Contains("QA_B"),"UI switched to B");
        game.SdkProbeSet(m,null,0);Test(!game.TryBuyConsoleKit(m,b)&&wallet.Money==original&&!game.HasGamePlatformSdk(Platform.Console,m),"no OS invalidates B");
        Select(picker,i);await Tick(3);Test(Find<Button>("CurrentConsoleKit")==null&&Find<Label>("ConsoleKitUnsupported")!=null,"unsupported card");await Capture("unsupported");
        game.SdkProbeSet(m,"QA_A",1);Test(game.TryBuyConsoleKit(m,a)&&original-wallet.Money==a.Due,"buy A once");
        Test(game.HasGamePlatformSdk(Platform.Console,m)&&game.HasGamePlatformSdk(Platform.Console,copy)&&game.ReadConsoleKit(copy).Quote.HasAccess&&!game.TryBuyConsoleKit(copy,a),"two models share A");
        game.SdkProbeSet(m,"QA_A",2);Test(!game.HasGamePlatformSdk(Platform.Console,m),"major separation");game.SdkProbeSet(m,"QA_B",1);Test(!game.HasGamePlatformSdk(Platform.Console,m),"A cannot support B");
        Test(game.TryBuyConsoleKit(m,b)&&original-wallet.Money==a.Due+b.Due&&game.HasGamePlatformSdk(Platform.Console,m),"buy B once");
    }
    async Task Baseline(){
        for(int month=0;month<=3;month++){
            string file=month==0?"origin.json":$"fault-control-world-{month}.json";
            string old=FileAccess.GetFileAsString("res://agent_logs/perf_opening/kernel/"+file);
            Test(old.Length>10000,"baseline data "+file);
            using(var slot=FileAccess.Open("user://sdk-old.json",FileAccess.ModeFlags.Write))slot.StoreString(old);
            Test(game.SdkProbeLoadOld(),"legacy load "+file);game.Paused=true;await Tick(2);
            Test(game.GameMonth==month,"legacy month");Report();
        }
    }
    void Report(){
        var world=game.BuildWorldDirectorySnapshot();var games=world.Products.Where(x=>x.Category==WorldProductCategory.Game).ToArray();var firms=world.Companies.ToDictionary(x=>x.StableId);
        int early=games.Count(g=>g.ReleaseMonth<firms.GetValueOrDefault(g.CompanyStableId)?.FoundedMonth);
        GD.Print($"MIX year={game.CampaignStartYear} m={game.GameMonth} firms={world.Companies.Count(x=>x.IsOperating)} negative={world.Companies.Count(x=>x.IsOperating&&x.Cash<0)} bankrupt={world.Companies.Count(x=>x.StatusKey=="bankrupt")} games={games.Length} early={early} new={games.Count(x=>x.ReleaseMonth>0)} "+string.Join(" ",world.Products.GroupBy(x=>(x.Category,x.SubcategoryKey,x.StatusKey)).Select(g=>$"{g.Key}={g.Count()}")));
        if(game.GameMonth is 0 or 12)foreach(var g in games.Take(12))GD.Print($"TIMELINE {g.CompanyName} founded={firms.GetValueOrDefault(g.CompanyStableId)?.FoundedMonth} title={g.Name} release={g.ReleaseMonth} platform={g.PlatformOrTarget}");
    }
    async Task Mix(){for(int i=0;i<=12;i++){if(i>0){Test(game.AdvanceIndustryOneMonth(),"month "+i);await Tick(2);}Report();}}
}

public partial class GameManager
{
    internal bool SdkProbeLoadOld()=>LoadGame("user://sdk-old.json",true);
    internal bool SdkProbePersist()=>SaveGame("user://sdk.json")&&LoadGame("user://sdk.json");
    internal void SdkProbeOldKit(){_hasDevKitCurrent=true;MigrateConsoleSdk();}
    internal void SdkProbeSet(IndustryPlatformTarget m,string id,int major){var p=Hardware.Products.Single(p=>p.Id==m.ProductId);p.Blueprint=p.Blueprint with{Preload=id==null?null:new(id,major,RivalHardwareId(p),OsDistributionChannel.Oem)};}
    internal (IndustryPlatformTarget Model, IndustryPlatformTarget Copy, double Share) SdkProbeSeed(){
        string seller=RivalTechCompany(_competitor.OperatingStudios.First().Name);var boards=new[]{new IndustryHardwareProduct{Id=99001,Name="QA Home",Blueprint=new(){Form=IndustryDevice.Home,Price=120},ShippedUnits=100,PlayerUnits=100,FirstSale=new(){Month=GameMonth,Players=100,Units=100}},new IndustryHardwareProduct{Id=99002,Name="QA Handheld",Blueprint=new(){Form=IndustryDevice.Handheld,Price=120},ShippedUnits=100,PlayerUnits=100,FirstSale=new(){Month=GameMonth,Players=100,Units=100}}};
        Hardware.Products.AddRange(boards);var models=boards.Select(SignOwnTarget).ToArray();
        foreach(string id in new[]{"QA_A","QA_B"}){
            var os=new OsProduct{Id=id,Name=id,CompanyId=seller,Architecture=OsArchitecture.Monitor,License=new(OsLicensePolicy.OemLicense,1)};
            OsProjects.Products.Add(os);TechAvailability.PublishSystem(seller,id);
            foreach(int major in new[]{1,2}){
                var v=new OsVersion{Major=major,ReleasedMonth=GameMonth,Quality=new(75,75,75,75,75),Maintenance=new(.001,120000,.15,10),CommercialOffer=new(true,1,20,8,36)};os.Versions.Add(v);
                foreach(var product in boards){string key=RivalHardwareId(product);v.Hardware.Add(OsTargetFromBlueprint(key,product.Blueprint));v.Drivers.Add(new(key,PlayerTechCompany,OsDriverSource.HardwareMaker,90));}
                if(!TrySetPlatformSdkOffer(PreviewPlatformSdkOffer(seller,SystemSdkTarget(id,major),new(4000,0))))throw new Exception("offer");
                foreach(var product in boards)if(!SignOsOemAgreement(id,major,RivalHardwareId(product),PlayerTechCompany,new(HomeRegion,MarketForm(product.Blueprint.Form).ToString(),"system"),product.Blueprint))throw new Exception("OEM agreement "+id+major);
            }
        }
        foreach(var m in models)SdkProbeSet(m,"QA_A",1);
        double opening=RegionalMarket.Regions.Sum(r=>GameDeviceCohorts(r,Platform.Console,GameMonth).Sum(x=>x.Units));
        void Stock(string region,string key,IndustryDevice form,int units,int assigned,int major){
            if(!Empire.Markets.TryGetValue(region,out var area))Empire.Markets[region]=area=new();
            if(area.Books.LastOrDefault()?.Month!=GameMonth)area.Books.Add(new(){Month=GameMonth});
            area.Models[key]=new(){Form=form==IndustryDevice.Desktop?1:0,DeviceForm=MarketForm(form),Owned=units,Vintages=new(){{GameMonth,units}}};
            if(assigned>0)HardwareDevelopment.HardwareSystemSales.Add(new(GameMonth,"QA_A",major,key,form,region,assigned,1));
        }
        Stock("NA","hw/99001",IndustryDevice.Home,100000,50000,1);Stock("EU","hw/99002",IndustryDevice.Handheld,100000,120000,2);Stock("NA","hw/99003",IndustryDevice.Desktop,500000,500000,1);
        return(models[0],models[1],150000/(opening+200000));
    }
}
