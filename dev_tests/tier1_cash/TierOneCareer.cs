#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class TierOneCareer : Node
{
    private GameManager game;
    private const BindingFlags Access = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private object Call(string name, params object[] args) => typeof(GameManager).GetMethods(Access).Single(m => m.Name==name && m.GetParameters().Length==args.Length).Invoke(game,args);
    private async Task Frame() => await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
    private static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    private static void Reject(Action action, string why) {
        try { action(); } catch (InvalidOperationException e) when (e.Message.Contains("T1")) { return; }
        throw new Exception("Missed negative control " + why);
    }
    public override async void _Ready()
    {
        try {
            var args=OS.GetCmdlineUserArgs(); string dir=args[0], mode=args[2], slot="user://tier1.json";
            ulong seed=ulong.Parse(args[1]); bool load=mode=="resume" || mode=="old";
            GlobalSettings.EnsureLoaded(); GlobalSettings.Language=1; Loc.Init();
            GlobalSettings.NewGame=!load; GlobalSettings.LoadGame=load; GlobalSettings.CustomSavePath=load?slot:"";
            StudioSaveLibrary.ActivePath=load?slot:null; GlobalSettings.TutorialCompleted=true;
            GlobalSettings.WindowGuidesEnabled=GlobalSettings.ReportPopupsEnabled=GlobalSettings.AutoSaveEnabled=false;
            GlobalSettings.SoundEnabled=GlobalSettings.MusicEnabled=false;
            if(load) File.Copy(Path.Combine(dir,mode=="old"?"old.json":"slot.json"),ProjectSettings.GlobalizePath(slot),true);
            game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>(); game.SetIndustryReplaySeed(seed);
            game.Founder.HasCreated=!load; game.Paused=true; await Frame(); GetTree().Root.AddChild(game); GetTree().CurrentScene=game;
            for(int i=0;i<180 && (game.Engines.Count==0 || game.UiLayer.FindChild("ToggleTime",true,false)==null);i++) await Frame();
            Check(game.Engines.Count>0 && game.GameMonth==(load?12:0),"career did not open"); game.Paused=true; game.CloseAll();
            var data=(IndustryCampaignData)typeof(GameManager).GetProperty("Industry",Access).GetValue(game);
            var ai=game.GetNode<CompetitorAI>("CompetitorAI");
            var rows=new List<object>(); var probes=new Dictionary<string,object>();
            while(true) {
                int m=game.GameMonth; var active=game.AssertTierOneInvariants(true);
                Check(active.Count==data.Population.Active.Count(c=>c.Tier==CompetitorTier.Full && c.Id!=0),"missing T1");
                if(m==0 && !load) {
                    Check(active.Count>0,"opening T1 census");
                    foreach(var s in ai.Studios.Where(s=>s.Audited)) {
                        double sales=s.Releases.Sum(r=>(double)r.Sales*20), costs=Math.Abs(s.FoundedMonth)*s.EmployeeCount*4000d;
                        Check(s.Money==(float)((float)sales-(float)costs),"historical balance");
                    }
                    probes["openingCompanies"]=active.Count;
                }
                if(m==2 && !load) {
                    var rich=ai.Studios.Where(s=>s.Audited).OrderByDescending(s=>s.Money).First();
                    var firm=data.Rivals.Firms.Single(f=>f.Name==rich.Name);
                    float cash=rich.Money; rich.Money=MathF.BitIncrement(cash); Reject(()=>game.AssertTierOneInvariants(),"bare wallet"); rich.Money=cash;
                    bool prior=firm.ProcessDensity.TryGetValue(1,out double value); firm.ProcessDensity[1]=0; Reject(()=>game.AssertTierOneInvariants(),"low D0");
                    if(prior) firm.ProcessDensity[1]=value; else firm.ProcessDensity.Remove(1);
                    var first=rich.CashCompany.CashBook.Vouchers.First(v=>v.Kind==StudioCashKind.Sale);
                    Reject(()=>rich.PostCash(first.Amount,first.Kind,first.Source),"duplicate release");
                    var dev=game.GetNode<GameDevManager>("GameDevManager");
                    var offer=(GameDevManager.PublishedDeal)typeof(GameDevManager).GetMethod("CreatePublishingOutreachDeal",Access).Invoke(dev,new object[]{rich});
                    offer.EstReleaseMonths=1; dev.AvailableDeals.Add(offer);
                    Check(dev.AcceptPublishingDeal(offer),"publish signing");
                    probes["publisherStudio"]=rich.Name;
                    probes["negativeControls"]=new[]{"wallet","D0","duplicate release"};
                    var loan=ai.Studios.FirstOrDefault(s=>s.Audited && game.DrawCompetitorWorkingCapital(s.Name,1024)); Check(loan!=null,"no bank draw");
                    var bank=data.Liquidation.Companies[loan.CashCompany.Id]; var v=loan.CashCompany.CashBook.Vouchers.Last();
                    Check(v.Kind==StudioCashKind.Loan && v.Amount==1024 && bank.BankPrincipal>=1024,"bank debt not booked");
                    probes["bank"]=new{loan.Name,bank.BankPrincipal,v};
                    var parties=ai.Studios.Where(s=>s.Audited && s.Money>8192).Take(3).ToArray();
                    var l=parties[0]; var b=parties[1]; var dest=parties[2];
                    var d=data.Diplomacy; int ls=d.Slot(l.Name), bs=d.Slot(b.Name);
                    var pair=d.PairById(d.Actors[ls].Id,d.Actors[bs].Id,true); (ls<bs?pair.LowerBuys:pair.UpperBuys).Threat=1;
                    var opening=l.Money;var destOpen=dest.Money;
                    var due=(double)Call("DipKnight",dest.Name,b.Name,2048d);
                    Check(due==2048 && l.Money==opening-due && dest.Money==destOpen+due && d.Pair(ls,d.Slot(dest.Name)).KnightLoan==due,"knight counterparty");
                    Check((double)Call("DipKnight",dest.Name,b.Name,2048d)==0,"duplicate knight");
                    probes["rescue"]=new{lender=l.Name,borrower=dest.Name,opening,closing=l.Money,destOpen,destClose=dest.Money,principal=due};
                    var wave=new CompetitorIncubator(0,EmpireKind.Engine,m,2,.2,1);
                    var investor=(AIStudio)Call("PopulationInvestor",0); float before=investor.Money;
                    var start=(AIStudio)Call("FoundPopulationStartup",EmpireKind.Engine,wave,null,null);
                    Check(start?.CashCompany?.Funding!=null,"startup missing"); var funding=start.CashCompany.Funding;
                    Check(before-(double)investor.Money==funding.Cash && start.Money==funding.Cash && investor.Portfolio[start.Name]==start.Shareholders[investor.Name],"unsupported paid-in capital");
                    probes["birth"]=new{start.Name,funding,investor=investor.Name,before,after=investor.Money,receipt=start.CashCompany.CashBook.Vouchers.Single()};
                    active=game.AssertTierOneInvariants(true);
                }
                if(m==3 && !load) {
                    var partner=ai.Studios.Single(s=>s.Name==(string)probes["publisherStudio"]);
                    var pub=game.GetNode<GameDevManager>("GameDevManager").PublishedProjects.First(p=>p.StudioName==partner.Name && p.IsReleased);
                    var receipt=partner.CashCompany.CashBook.Vouchers.Single(v=>v.Kind==StudioCashKind.PublishedSale);
                    Check(receipt.Amount+pub.MonthlyRoyaltyHistory.Single()==pub.Sales*50d || Math.Abs(receipt.Amount+pub.MonthlyRoyaltyHistory.Single()-pub.Sales*50d)<=.1,"published copies split");
                    probes["publisherSplit"]=new{pub.Sales,gross=pub.Sales*50d,publisher=pub.MonthlyRoyaltyHistory.Single(),developer=receipt.Amount};
                    foreach(var buyer in ai.Studios.Where(s=>s.Audited).OrderByDescending(s=>s.Money)) {
                        foreach(var f in data.Rivals.Firms.Where(f=>f.Name!=buyer.Name && f.Parent.Length==0).ToArray()) {
                            var seller=ai.Studios.First(s=>s.Name==f.Name); if(!(bool)Call("CanBuyRival",f,buyer.Name)) continue;
                            float before=buyer.Money,target=seller.Money; double ask=(double)Call("RivalDealPrice",f,seller,false,buyer.Name);
                            if(!(bool)Call("BuyRival",f,buyer.Name,false))continue;
                            Check(buyer.Money==(float)(before-(float)ask) && seller.Money==target && !(bool)Call("BuyRival",f,buyer.Name,false),"duplicate tender or proceeds");
                            probes["acquisition"]=new{buyer=buyer.Name,seller=seller.Name,before,after=buyer.Money,target,ask}; break;
                        } if(probes.ContainsKey("acquisition"))break;
                    }
                }
                if(m==4 && !load) {
                    // Arrange a mature, previously announced market trigger; settle the real finite parent account.
                    const int entryKey = 2;
                    var reserve=data.Competitors.EntryFunding[entryKey]; Check(reserve.Remaining>0 && reserve.Transferred==0,"parent opening");
                    data.Competitors.ArrivalMonths[entryKey]=m;
                    Call("ObserveMarketEntrants",m-1,false);
                    var posted=data.Competitors.EntryFunding[entryKey]; Check(posted.Remaining==0 && posted.Transferred==reserve.Opening,"parent reserve consumed");
                    var entrant=data.Rivals.Firms.Single(f=>f.EntrantKey==entryKey); var s=ai.Studios.Single(s=>s.Name==entrant.Name);
                    Check(s.Money==posted.Transferred && s.CashCompany.CashBook.Vouchers.Single().Kind==StudioCashKind.PaidIn,"entrant paid-in receipt");
                    Call("ObserveMarketEntrants",m-1,false); Check(s.Money==posted.Transferred && s.CashCompany.CashBook.Vouchers.Count==1,"duplicate entrant");
                    probes["parent"]=new{entrant.Name,posted.Source,posted.Opening,posted.Transferred,posted.Remaining};
                    active=game.AssertTierOneInvariants(true);
                }
                if(m==12 && !load) {
                    Check((bool)Call("SaveGame",slot),"SaveGame"); File.Copy(ProjectSettings.GlobalizePath(slot),Path.Combine(dir,"slot.json"),true);
                    using var savedSlot = SaveFileIO.Read(slot);
                    var edited = System.Text.Json.Nodes.JsonObject.Create(savedSlot.RootElement);
                    var wallet=edited["competitors"].AsArray().First(s=>(string)s["name"]==active[0].Company);
                    wallet["money"]=(float)wallet["money"]+1024;
                    const string corrupt="user://mismatch.json";File.WriteAllText(ProjectSettings.GlobalizePath(corrupt),edited.ToJsonString());
                    Check(!SaveFileIO.Inspect(corrupt,out _,out _),"accepted altered wallet in save");
                    probes["corruptSlotRejected"]=true;
                }
                if(m>0) Check(active.Count>0,"empty T1 roster");
                var ledgers=data.Population.Active.Where(c=>c.Id!=0 && c.Tier==CompetitorTier.Full).Select(c=>new {c.Id,c.CashBook}).ToArray();
                var cashHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(ledgers)));
                rows.Add(new{month=m,companies=active,cashHash, journal=data.Population.Active.Where(c=>c.Tier==CompetitorTier.Full && c.CashBook!=null).Select(c=>new {c.Id,c.CashBook.Origin, totals=c.CashBook.Vouchers.GroupBy(v=>v.Kind).ToDictionary(g=>g.Key.ToString(),g=>new{count=g.Count(),cash=g.Sum(v=>v.Amount)} )}).ToArray()});
                if(m==48 || mode=="old" && m==13) break;
                game.MonthProgress=0; Call("OnMonthEnd"); Check(game.GameMonth==m+1 && game.Kernel.Month==m+1,"incomplete close");
                if(m%6==0){game.CloseAll(); await Frame();}
            }
            File.WriteAllText(Path.Combine(dir,mode+".jsonl"),JsonSerializer.Serialize(new{rows,probes})); GD.Print("TIER_ONE_PASS "+mode); GetTree().Quit();
        } catch(Exception e){GD.PrintErr("TIER_ONE_FAIL "+e);GetTree().Quit(1);}
    }
}
#endif
