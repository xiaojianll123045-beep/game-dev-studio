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
            cash.EarnMoney(50_000, "game_sales");
            Check((bool)Call("TryBuyStudioPack", "software"), "Could not buy software pack");
            var currentField=typeof(GameManager).GetField("_software",flags);
            SoftwareState Studio() => (SoftwareState)currentField.GetValue(gm);
            SoftwareProject Current() => Studio().Current;
            string Save() => (string)Call("SoftwareSave");
            int Day() => (int)typeof(GameManager).GetProperty("BusinessDay",flags).GetValue(gm);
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
            Side(""); Services.EmployeeManager.Employees.Remove(employee);
            allocationTrial.Allocation=new[]{60,40,0,0}; Call("SoftwareDevelop",allocationTrial);
            Check(allocationTrial.Metrics[0]>0 && allocationTrial.Metrics[1]>0 && allocationTrial.Metrics[2]==0 && allocationTrial.Metrics[3]==0,"Zero-allocation skills receive no work");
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
            float initial=cash.Money;
            Check((bool)Call("SoftwareApplyPermit",p,false) && !(bool)Call("SoftwareApplyPermit",p,false) && cash.Money<initial,"Charge license once");
            int license=p.LicenseDue;
            Check((bool)Call("SoftwareApplyPermit",p,true),"Submit copyright");
            Advance(7); Check(p.CopyrightDue==-1 && p.LicenseDue==license && p.Stage==0,"Permit calendar");
            string inDev=Save(); float balance=cash.Money;
            GameManager.ValidateSoftware(inDev); Call("SoftwareLoad",inDev); p=Current();
            Check(Save()==inDev && cash.Money==balance,"Restore in-development project without payment");
            bool stageTwo=false,stageThree=false;
            for(int i=0;i<350 && p.Progress<100;i++) {Advance(1); stageTwo|=p.Stage==1; stageThree|=p.Stage==2;}
            Check(p.Progress==100 && stageTwo && stageThree && p.LicenseDue==-1 && p.Quality>=20,"Complete all three stages and license");
            Loc.SetLang(1); Call("ShowSoftwareProduction",p);
            Press("Move to release shelf");
            Check(!gm.SoftwareProjectOccupied && (string)Call("SoftwareStartBlock",new SoftwareProject{Name=p.Name})!="","Shelf releases slot and reserves name");
            Press("Release shelf · "+p.Name);
            Press("Release setup & preflight");
            float beforeLaunch=cash.Money;
            Check(!Button("Submit for release").Disabled,"Preflight accepts domestic buyout with license");
            Press("Submit for release");
            var r=Studio().Library.Single();
            Check(!gm.SoftwareProjectOccupied && r.Users>0 && r.Orders==r.Users+r.Refunds && r.Pending>0 && r.Paid==0 && cash.Money==beforeLaunch-SoftwareMarket.Fee(p,2025),"First-day sales and one platform fee");
            Check(!(bool)Call("SoftwareSubmit",p),"Duplicate launch");
            Side(JsonSerializer.Serialize(new {Jobs=new[]{new {Kind=2,Name="Team update",Origin=r.Plan.Name}}}));
            Check(!(bool)Call("SoftwareMaintain",r,SoftwareUpdate.Stability) && r.MaintenanceDue==0,"Parallel maintenance order reserves this title");
            Side("");
            Check((bool)Call("SoftwareMaintain",r,SoftwareUpdate.Stability) && !(bool)Call("SoftwareMaintain",r,SoftwareUpdate.Content),"One maintenance slot");
            int bugs=r.Bugs; Advance(7);
            Check(r.Bugs<bugs && r.Updates==1 && r.MaintenanceDue==0,"Stability update completes");
            int untilNext=30-((Day()-1)%30); Advance(untilNext-1);
            float prePay=cash.Money, income=cash.MonthlyIncome; long receivable=r.Pending;
            long devLifetime=dev.TotalRevenue; long totalSales=dev.MonthlyRevenueLog.Sum(e=>e.revenue);
            string slot="user://software-smoke-"+Guid.NewGuid().ToString("N")+".json";
            Check((bool)Call("SaveGame",slot),"Save mother game before payout");
            Advance(1);
            Check(cash.Money==prePay+receivable && cash.MonthlyIncome==income+receivable && dev.TotalRevenue==devLifetime+receivable && dev.MonthlyRevenueLog.Sum(e=>e.revenue)==totalSales+receivable && r.Paid>=receivable,"Month-end transfer into cash and reports");
            string first=Save(); float paidBalance=cash.Money; long reported=dev.TotalRevenue;
            Check((bool)Call("LoadGame",slot) && cash.Money==prePay && Studio().Library.Single().Pending==receivable,"Load before payout");
            Advance(1);
            Check(Save()==first && cash.Money==paidBalance && dev.TotalRevenue==reported,"Exactly-once replay from full save");
            Advance(0); Check(cash.Money==paidBalance && Save()==first,"No second settlement on same day");
            var bad=JsonNode.Parse(first); bad["Library"][0]["Plan"]["Allocation"][0]=101;
            Check(Blocked(bad.ToJsonString()) && Blocked("{}") && Blocked("null") && Blocked("[]"),"Reject corrupt nested saves");
            GameManager.ValidateSoftware(""); Call("SoftwareLoad","");
            Check(!gm.SoftwareProjectOccupied && Studio().Library.Count==0 && cash.Money==paidBalance,"Legacy slot isolation");
            // Delayed mobile release with ads and purchases. Ineligible routes never charge.
            var mobile=new SoftwareProject{Name="Pocket tools",Platform=1,Overseas=true,Mode=SoftwareMode.Combined,Deal=SoftwareDeal.Joint,Delay=8,Progress=100,Metrics=new double[]{80,80,80,80}};
            Check((bool)Call("SoftwareAcceptCompleted",mobile),"Completed team delivery");
            mobile.Overseas=false; float unchanged=cash.Money;
            Check(!(bool)Call("SoftwareSubmit",mobile) && cash.Money==unchanged,"Missing permits must block submission");
            mobile.Overseas=true; mobile.Platform=0; Check(!(bool)Call("SoftwareSubmit",mobile),"Channel blocks ads");
            mobile.Platform=1; Check((bool)Call("SoftwareSubmit",mobile) && gm.SoftwareProjectOccupied,"Delayed schedule locks slot");
            int wait=mobile.LaunchDay-Day(); Advance(wait-1); Check(Studio().Library.Count==0,"No early launch");
            var frozen=Save(); Call("SoftwareLoad",frozen); Advance(1);
            var live=Studio().Library.Single(); Check(live.AdIncome>0 && live.PurchaseIncome>0 && live.SalesIncome==0 && live.Active>0,"Combined income after review");
            Check((bool)Call("SoftwareMaintain",live,SoftwareUpdate.Content),"Start content update"); Advance(21);
            Check(live.LastUpdate==SoftwareUpdate.Content && live.Rating>SoftwareMarket.Rating(live.Plan),"Content improves reviews and discovery");
            var ai=new SoftwareProject{Name="AI pilot",Year=2026,Ai=75,Progress=100,Metrics=new double[]{90,90,90,90},Overseas=true};
            Check((bool)Call("SoftwareAcceptCompleted",ai) && !(bool)Call("SoftwareApplyPermit",ai,true) && !(bool)Call("SoftwareSubmit",ai),"AI restriction and copyright");
            Call("SoftwareRework",ai); Check(ai.Ai==0 && ai.Progress==0 && ai.Metrics.Sum()==0,"Manual rebuild");
            // Use the game's actual month-end entry point for the final month and compare the operating report.
            int remainder=30-((Day()-1)%30);
            Advance(remainder-1);
            gm.GameMonth=(Day()-1)/30;
            int closingMonth=gm.GameMonth+1;
            cash.OpenMonthlyLedger();
            long priorReceipts=live.Paid, settlement=live.Pending;
            Call("OnMonthEnd");
            Check(gm.GameMonth==closingMonth && live.Paid-priorReceipts==settlement && settlement>0,"Mother calendar settled this month");
            Check(dev.MonthlyRevenueLog.Any(e=>e.month==closingMonth && e.gameName==live.Plan.Name && e.revenue==settlement) &&
                dev.MonthlyProfitLog.Any(e=>e.month==closingMonth && e.revenue>=settlement),"Operating profit and per-title sales agree on the software settlement");
            gm.QueueFree();
            for (int i=0;i<8;i++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            GD.Print($"SOFTWARE PASS ({_checks} checks)"); GetTree().Quit();
        }
        catch(Exception error) { GD.PrintErr(error); GetTree().Quit(1); }
    }
}
#endif
