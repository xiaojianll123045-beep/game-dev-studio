#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

public partial class SoftwareSmoke : Node
{
    private int _checks;
    private void Check(bool value,string label)
    {
        if (!value) throw new InvalidOperationException(label);
        _checks++;
    }
    public override async void _Ready()
    {
        try
        {
            GlobalSettings.NewGame=true; GlobalSettings.LoadGame=false; GlobalSettings.AutoSaveEnabled=false;
            GlobalSettings.TutorialCompleted=true;
            var gm=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated=true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.Paused=true;
            gm.GetNode<SoundManager>("SoundManager").StopBgm();
            gm.CloseAll();
            Services.AchievementManager.Unlocked.UnionWith(Services.AchievementManager.AllAchievements.Select(a=>a.Id));
            var cash=gm.ResMgr; var dev=Services.GameDevManager;
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            object Call(string name,params object[] args) => typeof(GameManager).GetMethods(flags).Single(m=>m.Name==name && m.GetParameters().Length==args.Length).Invoke(gm,args);
            GlobalSettings.WindowGuidesEnabled=false;
            gm.GetNode<TutorialManager>("TutorialManager").SkipAll();
            gm.GetNode<TutorialManager>("TutorialManager").PageGuidesEnabled=false;
            Call("ResetTutorialOverlaysForLoad");
            Call("ShowDevCenterPanel");
            Check(Button(Loc.Tr("proj.new_project")).GetParent() == Button(Loc.Tr("proj.develop_software")).GetParent(), "Game and software share the development toolbar");
            Press(Loc.Tr("proj.develop_software"));
            Check(Panel().FindChild("Pack_software", true, false) != null, "Locked shortcut displays the software pack");
            cash.EarnMoney(50_000, "game_sales");
            Check((bool)Call("TryBuyStudioPack", "software"), "Could not buy software pack");
            var currentField=typeof(GameManager).GetField("_software",flags);
            SoftwareState Studio() => (SoftwareState)currentField.GetValue(gm);
            SoftwareProject Current() => Studio().Current;
            string Save() => (string)Call("SoftwareSave");
            int Day() => (int)typeof(GameManager).GetProperty("BusinessDay",flags).GetValue(gm);
            var calendar = default(StudioCalendar);
            int ToClose() => calendar.Start(calendar.MonthOf(Day()) + 1) + 1 - Day();
            void Advance(int days) => Call("AdvanceBusinessThrough",Day()-1+days);
            DragPanel Panel() => gm.UiLayer.GetChildren().OfType<DragPanel>().Last(x=>!x.IsQueuedForDeletion());
            Button Button(string text) => Panel().FindChildren("*","Button",true,false).OfType<Button>().Single(b=>b.Text==text);
            void Press(string text) {var b=Button(text); Check(!b.Disabled,"Disabled: "+text); b.EmitSignal(BaseButton.SignalName.Pressed);}
            void Choose(OptionButton button,int index) {button.Select(index); button.EmitSignal(OptionButton.SignalName.ItemSelected,index);}
            bool Blocked(string json) {try { GameManager.ValidateSoftware(json); return false; } catch(JsonException) { return true; }}
            void Side(string json)
            {
                var reader=typeof(GameManager).GetMethod("ReadSide",BindingFlags.NonPublic|BindingFlags.Static);
                typeof(GameManager).GetField("_side",flags).SetValue(gm,reader.Invoke(null,new object[]{json}));
            }
            void Reserve(int founder,int helper) => Side(JsonSerializer.Serialize(new {Jobs=new[]{new {Name="Parallel lab",Allocation=new System.Collections.Generic.Dictionary<int,int>{{0,founder},{77,helper}}}}}));
            var employee=new Employee{Id=77,Name="Software tester"};
            Services.EmployeeManager.Employees.Add(employee);
            var allocationTrial=new SoftwareProject{Name="Capacity test"};
            int Eta()=>(int)Call("SoftwareDaysLeft",allocationTrial);
            int free=Eta(); Reserve(0,50); int half=Eta(); Reserve(0,100);
            Check(free<half && half<Eta(),"Helper contributes only available hours");
            allocationTrial.Leads=new[]{77,77,77}; Reserve(100,0); int lead=Eta(); Reserve(100,50);
            Check(Eta()>lead,"Part-time lead is slower than a full-time lead");
            Reserve(100,100); Call("SoftwareDevelop",allocationTrial);
            Check(Eta()==-1 && allocationTrial.Progress==0 && allocationTrial.Metrics.Sum()==0,"All available hours are assigned elsewhere");
            double FounderOrderDay(int share, bool mainActive)
            {
                Reserve(share, 0);
                Studio().Current = mainActive ? allocationTrial : null;
                Call("SideAdvanceDay");
                var workOrders = typeof(GameManager).GetField("_side",flags).GetValue(gm);
                return JsonSerializer.SerializeToNode(workOrders)["Jobs"][0]["Done"].GetValue<double>();
            }
            double fullDay = FounderOrderDay(100, false);
            foreach (int share in new[] {25, 50, 75, 100})
            {
                double idle = FounderOrderDay(share, false), busy = FounderOrderDay(share, true);
                GD.Print($"FOUNDER HOURS {share}% isolated={idle:F4} with_main={busy:F4}");
                Check(fullDay > 0 && Math.Abs(idle - fullDay * share / 100) < 1e-8 && Math.Abs(idle - busy) < 1e-8,
                    "The main software project and work orders use complementary founder allocations");
            }
            Studio().Current = null;
            Side(""); Services.EmployeeManager.Employees.Remove(employee);
            allocationTrial.Allocation=new[]{60,40,0,0}; Call("SoftwareDevelop",allocationTrial);
            Check(allocationTrial.Metrics[0]>0 && allocationTrial.Metrics[1]>0 && allocationTrial.Metrics[2]==0 && allocationTrial.Metrics[3]==0,"Zero-allocation skills receive no work");
            foreach (int language in new[] { 0, 1 })
            {
                gm.CloseAll();
                Loc.SetLang(language);
                Call("ShowProjectPanel");
                Check(Button(Loc.Tr("proj.new_project")).GetParent() == Button(Loc.Tr("proj.develop_software")).GetParent(), "Both project actions share a row");
                Press(Loc.Tr("proj.develop_software"));
                Check(Studio().Draft != null && Panel().FindChildren("*", "LineEdit", true, false).Count > 0, "Software shortcut opens the plan directly");
            }
            gm.CloseAll();
            var activeGame = new GameProject { Name = "Game in development", Phase = DevPhase.Developing };
            dev.Projects.Add(activeGame);
            Call("PresentOffice",true);
            Call("UpdateProductionBrief");
            for (int frame=0;frame<3;frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var brief = (Button)typeof(GameManager).GetField("_briefSoftware", flags).GetValue(gm);
            var gameAction = brief.GetParent().GetNode<Button>("ProductionBriefAction");
            Check(brief.Visible && !brief.GetRect().Intersects(gameAction.GetRect()), "Current game leaves a separate software action in the brief");
            brief.EmitSignal(BaseButton.SignalName.Pressed);
            Check(Panel().FindChildren("*", "LineEdit", true, false).Count > 0, "HUD software action opens the draft alongside a game");
            dev.Projects.Remove(activeGame);
            Call("VoiceLoad", JsonSerializer.Serialize(new { Releases = new[] { new { Name = "Voice trial", PhaseDays = new[] { 4, 4, 4 }, BaseQuality = 50 } } }));
            Call("ShowDevCenterPanel"); Press(Loc.Tr("proj.develop_software"));
            Check(Button("Plan new software").Disabled && !Button("Parallel teams & release shelf").Disabled, "Busy voice slot retains the alternative team workflow");
            Call("VoiceLoad", "");
            // Check fields unavailable in a first-year, founder-only game.
            int originalMonth=gm.GameMonth;
            gm.GameMonth=12;
            Services.EmployeeManager.Employees.Add(employee);
            Call("ShowSoftwarePlan");
            OptionButton LeadPick() => Panel().FindChildren("*","OptionButton",true,false).OfType<OptionButton>().ElementAt(4);
            SpinBox AiPick() => Panel().FindChildren("*","SpinBox",true,false).OfType<SpinBox>().First();
            Choose(LeadPick(),LeadPick().ItemCount-1);
            AiPick().Value=35;
            employee.OnVacation=true;
            Call("ShowSoftwareDesk"); Call("ShowSoftwarePlan");
            Check(AiPick().Value==35 && Studio().Draft.Leads[0]==employee.Id && LeadPick().IsItemDisabled(LeadPick().Selected),"Draft preserves AI share and identifies unavailable lead");
            employee.OnVacation=false;
            Call("ShowSoftwarePlan");
            Check(LeadPick().Text==employee.Name && !LeadPick().IsItemDisabled(LeadPick().Selected),"Returning lead selected by employee ID");
            Services.EmployeeManager.Employees.Remove(employee);
            gm.GameMonth=originalMonth;
            Call("SoftwareLoad", "");
            // Verify both workbench entrances and a form that remains editable as a day passes.
            Loc.SetLang(0); Call("ShowSoftwareDesk");
            Check(Button("声库制作") != null && Button("并行团队与待发行软件") != null,"Chinese desk links");
            Press("规划新软件");
            var form=Panel(); var input=form.FindChildren("*","LineEdit",true,false).OfType<LineEdit>().First();
            input.Text="账本 & Ledger \"1\""; input.EmitSignal(LineEdit.SignalName.TextChanged,input.Text);
            var genre=form.FindChildren("*","OptionButton",true,false).OfType<OptionButton>().First();
            Choose(genre,1);
            Advance(1);
            Check(Panel()==form && input.Text.Contains("Ledger") && genre.Selected==1,"Daily refresh replaced form");
            Press("确认立项"); var p=Current();
            Check(gm.SoftwareProjectOccupied && p.Genre==1 && p.Metrics.Length==4 && p.Allocation.Sum()==100,"Accepted plan");
            Check(!(bool)Call("SoftwareSubmit",p) && Studio().Library.Count == 0, "Incomplete project cannot publish");
            Call("ShowDevCenterPanel"); Press(Loc.Tr("proj.develop_software"));
            Check(Current() == p && Button("发行设置") != null, "Development shortcut resumes the existing software project");
            string inDev=Save(); float balance=cash.Money;
            GameManager.ValidateSoftware(inDev); Call("SoftwareLoad",inDev); p=Current();
            Check(Save()==inDev && cash.Money==balance,"Restore in-development project without payment");
            bool stageTwo=false,stageThree=false;
            for(int i=0;i<350 && p.Progress<100;i++) {Advance(1); stageTwo|=p.Stage==1; stageThree|=p.Stage==2;}
            Check(p.Progress==100 && stageTwo && stageThree && p.Quality>=20,"Complete all three stages");
            Loc.SetLang(1); Call("ShowSoftwareProduction",p);
            Press("Move to release shelf");
            Check(!gm.SoftwareProjectOccupied && (string)Call("SoftwareStartBlock",new SoftwareProject{Name=p.Name})!="","Shelf releases slot and reserves name");
            Press("Release shelf · "+p.Name);
            float beforeLaunch=cash.Money, revenueBeforeLaunch=cash.TotalRevenue;
            double packBeforeLaunch=cash.PackRevenue;
            int bookBeforeLaunch=cash.CashbookRevision;
            Check(!Button("Publish now").Disabled,"Completed domestic buyout can publish from the shelf");
            Press("Publish now");
            var r=Studio().Library.Single();
            Check(!gm.SoftwareProjectOccupied && r.Users>0 && r.Orders==r.Users+r.Refunds && r.Pending>0 && r.Paid==0 && cash.Money==beforeLaunch && r.Plan.LaunchDay==Day(),"Immediate sales without a release fee");
            Check(cash.CashbookRevision==bookBeforeLaunch && cash.TotalRevenue==revenueBeforeLaunch && cash.PackRevenue==packBeforeLaunch &&
                r.Pending==r.Gross-r.RefundAmount-r.PlatformFees-r.PublisherFees+r.Guarantee,"First-day receivable stays out of the company cashbook and revenue totals");
            foreach (int language in new[] { 0, 1 })
            {
                Loc.SetLang(language);
                Call("ShowSoftwareRelease",r);
                string expected = language == 0
                    ? $"累计净营收 ¥{r.Revenue:N0} · 已到账 ¥0 · 待收 ¥{r.Pending:N0}"
                    : $"Lifetime net revenue ¥{r.Revenue:N0} · Received ¥0 · Receivable ¥{r.Pending:N0}";
                Check(Panel().FindChildren("*","Label",true,false).OfType<Label>().Any(l=>l.Text.Contains(expected)),
                    "Sales report separates net revenue, cash received and pending remittance");
            }
            Check(!(bool)Call("SoftwareSubmit",p),"Duplicate launch");
            Side(JsonSerializer.Serialize(new {Jobs=new[]{new {Kind=2,Name="Team update",Origin=r.Plan.Name}}}));
            Check(!(bool)Call("SoftwareMaintain",r,SoftwareUpdate.Stability) && r.MaintenanceDue==0,"Parallel maintenance order reserves this title");
            Side("");
            Check((bool)Call("SoftwareMaintain",r,SoftwareUpdate.Stability) && !(bool)Call("SoftwareMaintain",r,SoftwareUpdate.Content),"One maintenance slot");
            int bugs=r.Bugs; Advance(7);
            Check(r.Bugs<bugs && r.Updates==1 && r.MaintenanceDue==0,"Stability update completes");
            int untilNext=ToClose(); Advance(untilNext-1);
            float prePay=cash.Money, income=cash.MonthlyIncome; long receivable=r.Pending, expense=r.Period.Service; float priorExpense=cash.MonthlyExpense;
            float revenueBeforeClose=cash.TotalRevenue; double packBeforeClose=cash.PackRevenue; long paidBeforeClose=r.Paid;
            long devLifetime=dev.TotalRevenue; long totalSales=dev.MonthlyRevenueLog.Sum(e=>e.revenue);
            string slot="user://software-smoke-"+Guid.NewGuid().ToString("N")+".json";
            Check((bool)Call("SaveGame",slot),"Save mother game before payout");
            Advance(1);
            Check(cash.Money==prePay+receivable-expense && cash.MonthlyExpense==priorExpense+expense && cash.MonthlyIncome==income+receivable && dev.TotalRevenue==devLifetime+receivable && dev.MonthlyRevenueLog.Sum(e=>e.revenue)==totalSales+receivable && r.Paid>=receivable,"Month-end transfer into cash and reports");
            var remittance=cash.Cashbook.Single(e=>e.Day==Day() && e.Category=="software");
            var service=cash.Cashbook.Single(e=>e.Day==Day() && e.Category=="software_service");
            Check(remittance.Detail==r.Plan.Name && remittance.Amount==receivable && remittance.Balance==prePay+receivable &&
                service.Detail==r.Plan.Name && service.Amount==-expense && service.Balance==cash.Money,"Separate named software receipt and service payment reconcile to cash");
            Check(remittance.ReasonKey=="cashbook.software.remittance" &&
                Loc.TrForLanguage(0,remittance.ReasonKey)=="软件渠道结算到账" && Loc.TrForLanguage(1,remittance.ReasonKey)=="Software store payout",
                "Software store payouts keep their localized reason separate from the product name");
            Check(cash.TotalRevenue==revenueBeforeClose+receivable && cash.PackRevenue==packBeforeClose+receivable &&
                r.Paid==paidBeforeClose+receivable && r.Pending==r.Revenue-r.Paid,"Only the closed period enters company revenue and pack progress");
            string first=Save(); float paidBalance=cash.Money; long reported=dev.TotalRevenue;
            Check((bool)Call("LoadGame",slot) && cash.Money==prePay && Studio().Library.Single().Pending==receivable,"Load before payout");
            Advance(1);
            Check(Save()==first && cash.Money==paidBalance && dev.TotalRevenue==reported,"Exactly-once replay from full save");
            Advance(0); Check(cash.Money==paidBalance && Save()==first,"No second settlement on same day");
            Check(cash.Cashbook.Count(e=>e==remittance)==1 && cash.Cashbook.Count(e=>e==service)==1,"Reload and replay preserve exactly one cash entry per settlement leg");
            var bad=JsonNode.Parse(first); bad["Library"][0]["Plan"]["Allocation"][0]=101;
            Check(Blocked(bad.ToJsonString()) && Blocked("{}") && Blocked("null") && Blocked("[]"),"Reject corrupt nested saves");
            GameManager.ValidateSoftware(""); Call("SoftwareLoad","");
            Check(!gm.SoftwareProjectOccupied && Studio().Library.Count==0 && cash.Money==paidBalance,"Legacy slot isolation");
            var occupied = new SoftwareProject { Name = "In development", Progress = 12 };
            Studio().Current = occupied;
            var mobile = new SoftwareProject { Name = "Pocket tools", Mode = SoftwareMode.Combined, Deal = SoftwareDeal.Joint,
                Progress = 100, Metrics = new double[] { 80, 80, 80, 80 } };
            Side(JsonSerializer.Serialize(new { Shelf = new[] { mobile } }));
            Loc.SetLang(1);
            Call("ShowSideSoftwareDesk");
            Press("Release shelf · Pocket tools");
            Press("Publish now");
            var live = Studio().Library.Single();
            Check(Studio().Current == occupied && live.Plan.LaunchDay == Day(), "Shelf release leaves occupied main slot intact");
            Check(live.AdIncome > 0 && live.PurchaseIncome > 0 && live.SalesIncome == 0 && live.Active > 0,
                "Domestic ads and purchases on PC use the normal sales simulation");
            Check((bool)Call("SoftwareMaintain",live,SoftwareUpdate.Content),"Start content update"); Advance(21);
            Check(live.LastUpdate==SoftwareUpdate.Content && live.Rating>SoftwareMarket.Rating(live.Plan),"Content improves reviews and discovery");
            var ai = new SoftwareProject { Name = "AI pilot", Year = 2026, Ai = 100, Progress = 100, Defects = 95,
                Price = 1000000, Mode = SoftwareMode.Buyout };
            Studio().Current = ai;
            float priorCash = cash.Money;
            cash.Money = 0;
            Check((bool)Call("SoftwareSubmit", ai) && Studio().Current == null && cash.Money == 0 &&
                Studio().Library.Last().Rating == 0 && Studio().Library.Last().Users == 0,
                "A fully AI-made buggy title can launch with no cash and can sell zero copies");
            cash.Money = priorCash;

            var legacy = JsonNode.Parse(JsonSerializer.Serialize(new SoftwareProject { Name = "Legacy queue", Progress = 100, LaunchDay = Day() + 7 }));
            legacy["CopyrightDue"] = 1000;
            legacy["LicenseDue"] = 1500;
            legacy["Delay"] = 7;
            var legacySave = JsonNode.Parse(Save());
            legacySave["Current"] = legacy;
            GameManager.ValidateSoftware(legacySave.ToJsonString());
            Call("SoftwareLoad", legacySave.ToJsonString());
            live = Studio().Library.Single(release => release.Plan.Name == "Pocket tools");
            Check((bool)Call("SoftwareSubmit", Current()) && Studio().Library.Last().Plan.LaunchDay == Day(),
                "Previously scheduled software can bypass its old launch date");
            // Use the game's actual month-end entry point for the final month and compare the operating report.
            int remainder=ToClose();
            Advance(remainder-1);
            gm.GameMonth=calendar.MonthOf(Day());
            int closingMonth=gm.GameMonth+1;
            cash.OpenMonthlyLedger();
            long priorReceipts=live.Paid, settlement=live.Pending;
            Call("OnMonthEnd");
            Check(gm.GameMonth==closingMonth && live.Paid-priorReceipts==settlement && settlement>0,"Mother calendar settled this month");
            Check(dev.MonthlyRevenueLog.Any(e=>e.month==closingMonth && e.gameName==live.Plan.Name && e.revenue==settlement) &&
                dev.MonthlyProfitLog.Any(e=>e.month==closingMonth && e.revenue>=settlement),"Operating profit and per-title sales agree on the software settlement");
            // Feed a real v1-shaped record through the load and settlement owners. Historical channel
            // figures were already net. Reapplying today's commission would underpay this title.
            var oldDay = Day();
            var oldSoftware = JsonSerializer.Serialize(new { Version = 1, Library = new [] { new {
                Plan = new { Name="V1 store", Progress=100, LaunchDay=oldDay-4, Mode=3 }, Audience=900L,
                Users=10, Orders=12, Refunds=2, SalesIncome=260, Guarantee=100, Paid=140, Rating=50
            } } });
            Call("SoftwareLoad",oldSoftware);
            var migrated = Studio().Library.Single();
            Check(migrated.Revenue==360 && migrated.Pending==220 && migrated.Gross==0 && migrated.LastTradeDay==oldDay,"V1 receipt and date migration");
            Advance(ToClose());
            Check(migrated.Paid==360 && migrated.LastClose.Receipts==220 && migrated.PlatformFees==0,"V1 outstanding receipt settled once at face value");

            Call("SoftwareLoad","");
            SoftwareRelease Launch(SoftwareMode mode, SoftwareDeal deal = SoftwareDeal.Self)
            {
                var plan = new SoftwareProject { Name=mode.ToString(), Mode=mode, Deal=deal, Progress=100, Platform=1,
                    Features=7, Metrics=new double[]{85,85,85,85}, MonthlyPrice=12 };
                Studio().Current = plan;
                Check((bool)Call("SoftwareSubmit", plan), "Real launch " + mode);
                return Studio().Library.Last();
            }
            var freeApp = Launch(SoftwareMode.Free);
            var adApp = Launch(SoftwareMode.Ads, SoftwareDeal.Sponsored);
            var iapApp = Launch(SoftwareMode.Purchases);
            var mixed = Launch(SoftwareMode.Combined,SoftwareDeal.Joint);
            var box = Launch(SoftwareMode.Buyout);
            var sub = Launch(SoftwareMode.Subscription);
            Check(freeApp.Active>0 && freeApp.Revenue==0 && freeApp.ServiceCosts>0 && freeApp.OperatingResult<0,"Free launch earns users, costs real service money");
            Check(adApp.Guarantee==3000 && adApp.AdIncome>0 && adApp.PurchaseIncome==0 && iapApp.PurchaseIncome>0 && iapApp.AdIncome==0 && mixed.PublisherFees>0,"Channels charge independently on actual trades");
            Check(box.SalesIncome==box.Orders*box.Plan.Price && box.RefundAmount==box.Refunds*box.Plan.Price && box.PlatformFees>0,"Buyout order, refunds and commission reconcile");
            Check(sub.Competition>freeApp.Competition && sub.Active==sub.Users && sub.SubscriptionIncome==sub.Users*12,"Competition and subscription signup");
            var segment = new SoftwareMarket.MarketDay(Day(), Studio().Library);
            var isolated = new SoftwareMarket.MarketDay(Day(), Array.Empty<SoftwareRelease>());
            SoftwareRelease Probe(SoftwareMarket.MarketDay market, int price)
            {
                var plan = sub.Plan.LaunchPreview(Day()); plan.MonthlyPrice = price;
                var release = SoftwareMarket.Forecast(plan, 2025, 0);
                SoftwareMarket.Trade(release, Day(), market, listed:false);
                return release;
            }
            Check(Probe(segment,12).Users < Probe(isolated,12).Users && Probe(segment,120).Users < Probe(segment,12).Users,
                "Matched launches lose signups to competing products and to higher pricing");
            long firstCohort=sub.Users;
            Advance(29);
            Check(sub.SubscriptionIncome==sub.Users*12 && sub.Active==sub.Users && freeApp.Active<freeApp.Users,"Retention and no early renewal");
            string renewalSlot="user://software-renewal.json";
            Check((bool)Call("SaveGame",renewalSlot),"Save before first renewal");
            Advance(1);
            long renewed=sub.SubscriptionIncome/12-sub.Users;
            Check(renewed>0 && renewed<firstCohort && sub.Active==sub.Users-(firstCohort-renewed) && sub.RenewalBuckets.Sum()==sub.Active,"Thirty-day cohort renews and churns exactly once");
            string afterRenewal=Save();
            Call("SoftwareAdvanceDay"); Call("SoftwareTrade",sub,new SoftwareMarket.MarketDay(Day(),Studio().Library));
            Check(afterRenewal==Save(),"Direct duplicate daily and trade callbacks are inert");
            Check((bool)Call("LoadGame",renewalSlot),"Reload before first renewal"); Advance(1);
            Check(afterRenewal==Save(),"All six channels, subscriber cohorts and cost carries replay exactly");
            var corrupt=JsonNode.Parse(afterRenewal); corrupt["Library"][5]["RenewalBuckets"][0]=999999999;
            Check(Blocked(corrupt.ToJsonString()),"Reject inconsistent subscriber cohorts");
            Advance(60);
            Check(Studio().Library.First().ServicePaid > 0, "Free software service bills were paid at a calendar close");
            sub=Studio().Library.Last();
            Check(SoftwareMarket.Phase(Day()-sub.Plan.LaunchDay)==3 && sub.LastClose.NewUsers<firstCohort*30 && sub.SeasonalDemand!=1.14,"Older titles reach long-tail demand");
            Call("SoftwareLoad",""); freeApp=Launch(SoftwareMode.Free);
            cash.Money=0; Advance(ToClose());
            long overdue=freeApp.Overdue;
            Check(overdue>0 && freeApp.ServicePaid==0 && cash.Money==0,"Unfunded service bill stays due");
            cash.EarnMoney(1_000_000,"game_sales"); Advance(ToClose());
            Check(freeApp.Overdue==0 && freeApp.ServicePaid>=overdue && freeApp.OperatingResult==-freeApp.ServiceCosts,"Arrears cleared by a later cash payment");
            // A scheduled legacy title can go live while its release settings are still open.
            var scheduled = new SoftwareProject { Name="Scheduled terms", Progress=100, LaunchDay=Day()+1 };
            Studio().Current=scheduled;
            Call("ShowSoftwareLaunch",scheduled);
            var oldMode=Panel().FindChildren("*","OptionButton",true,false).OfType<OptionButton>().ElementAt(1);
            Advance(1);
            var scheduledRelease=Studio().Library.Single(r=>r.Plan.Name==scheduled.Name);
            string published=Save();
            if (IsInstanceValid(oldMode)) Choose(oldMode,(int)SoftwareMode.Subscription);
            Check(scheduledRelease.Plan.Mode==SoftwareMode.Buyout && Save()==published && !Blocked(Save()),
                "Expired release form cannot change a live buyout to subscription or invalidate its save");

            // The forecast calls live Mod hooks before the release is listed.
            var hooked=new SoftwareProject { Name="Hooked guarantee", Progress=100, Deal=SoftwareDeal.Guarantee, Mode=SoftwareMode.Free };
            Studio().Current=hooked;
            var hooks=GameplayInterceptors.Active;
            int attempts=0; bool duplicate=false;
            var callback=Callable.From<string,Godot.Collections.Dictionary,Variant,Variant>((point,args,value)=>{
                attempts++; duplicate=(bool)Call("SoftwareSubmit",hooked); return value;
            });
            long token=hooks.Register(GameplayInterceptors.SoftwareAudience,"after",callback);
            try { Check(token>0 && (bool)Call("SoftwareSubmit",hooked), "Launch with forecast hook"); }
            finally { hooks.Remove(token); }
            var matching=Studio().Library.Where(r=>r.Plan.Name==hooked.Name).ToList();
            Check(attempts==1 && !duplicate && matching.Count==1 && matching.Sum(r=>r.Pending)==6000 && !Blocked(Save()),
                $"Reentrant launch must accrue one guarantee, got {matching.Count} releases / {matching.Sum(r=>r.Pending)} receivable");
            Advance(ToClose());
            Check(matching.Single().Paid==6000 && dev.MonthlyRevenueLog.Count(e=>e.gameName==hooked.Name && e.revenue==6000)==1,
                "Exactly one guarantee remitted and reported at month end");
            var guaranteeEntry=cash.Cashbook.Single(e=>e.Category=="software" && e.Detail==hooked.Name);
            Check(matching.Single().Gross==0 && guaranteeEntry.Amount==6000 && guaranteeEntry.ReasonKey==remittance.ReasonKey,
                "A free title with zero billings receives its guarantee as a store payout");
            foreach (long marketSize in new[] { 0L, 1_000_000_000_000L })
            {
                var sizeHook=Callable.From<string,Godot.Collections.Dictionary,Variant,Variant>((point,args,value)=>marketSize);
                token=hooks.Register(GameplayInterceptors.SoftwareAudience,"after",sizeHook);
                var plan=new SoftwareProject { Name="Audience "+marketSize, Progress=100, Mode=SoftwareMode.Subscription };
                Studio().Current=plan;
                try { Check((bool)Call("SoftwareSubmit",plan),"Publish in configured market"); }
                finally { hooks.Remove(token); }
                var release=Studio().Library.Last();
                Check(release.Audience==marketSize && (marketSize>0 || release.Users==0 && release.Pending==0),"Sales respect configured audience");
                var restored=SoftwareState.Parse(Save(),Day()).Library.Last();
                Check(restored.Audience==marketSize && restored.Pending==release.Pending,"Restore sales from a supported market size");
            }
            gm.QueueFree();
            for (int i=0;i<8;i++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            GD.Print($"SOFTWARE PASS ({_checks} checks)"); GetTree().Quit();
        }
        catch(Exception error) { GD.PrintErr(error); GetTree().Quit(1); }
    }
}
#endif
