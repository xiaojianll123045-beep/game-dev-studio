using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class U08Window
{
    private async Task U08Desks(GameManager g,Func<string,Task> snap)
    {
        var title=g.U08SeedOperations();var server=g.GetNode<ServerManager>("ServerManager");var ops=g.GetNode<LiveOpsSystem>("LiveOpsSystem");
        async Task<Button> Button(string text,Node scope=null){await U08Frames(3);return (scope??g.U08Active).FindChildren("*","Button",true,false).OfType<Button>().First(b=>b.IsVisibleInTree() && !b.Disabled && b.Text.Contains(text));}
        async Task Focus(Control control){var p=control.GetParent();while(p!=null && p is not ScrollContainer)p=p.GetParent();if(p is ScrollContainer s)s.EnsureControlVisible(control);await U08Frames(5);}
        async Task Click(Button b){await Focus(b);b.EmitSignal(BaseButton.SignalName.Pressed);await U08Frames(4);}
        void Check(bool ok,string name,object before,object after){GD.Print($"U08 {name} before={before} after={after} pass={ok}");if(!ok)throw new InvalidOperationException(name);}
        server.ShowPanel();await U08Frames(8);var pay=(Button)g.U08Active.FindChild("U08PayServer",true,false);await Focus(pay);await snap("欠费账单");var debt=server.PreviewServerDebt();float cash=g.ResMgr.Money;await Click(pay);Check(server.F18Arrears==0 && server.FundedCapacity==debt.CapacityAfterPayment && Math.Abs(cash-g.ResMgr.Money-debt.Due)<1,"server-debt",debt.Due,server.F18Arrears);
        ops.ShowDesk();await U08Frames(8);var percent=g.U08Active.FindChildren("*","SpinBox",true,false).OfType<SpinBox>().First();percent.Value=25;var apply=await Button(Loc.Tr("set.apply"));await Focus(apply);await snap("反作弊投入");await Click(apply);Check(ops.GameMetrics.Values.Any(m=>m.F18FairPlayCoverage==25),"fair-play",100,25);
        foreach (int coverage in new[] { 0, 100 }) {
            percent=g.U08Active.FindChildren("*","SpinBox",true,false).OfType<SpinBox>().First();
            percent.Value=coverage;
            var changed=await Button(Loc.Tr("set.apply"));await Focus(changed);await snap("反作弊-"+coverage);await Click(changed);
            Check(ops.GameMetrics.Values.Any(m=>m.F18FairPlayCoverage==coverage),"fair-play-endpoint",null,coverage);
        }
        foreach(var kind in Enum.GetValues<FixF18PassKind>()) {
            var heading=g.U08Active.FindChildren("*","Label",true,false).OfType<Label>().First(l=>l.Text==Loc.Tr("r2.u08."+kind));var sale=await Button(Loc.Tr("ui.confirm"),heading.GetParent().GetParent());await Focus(sale);await snap("季票-"+kind);await Click(sale);Check(ops.GameMetrics.Values.Any(m=>m.F18Passes.Get(kind)!=null),"pass-"+kind,false,true);
        }
        g.U08OpenCommerce();await U08Frames(8);var reserve=g.U08Active.FindChildren("*","SpinBox",true,false).OfType<SpinBox>().First();reserve.Value=60;apply=await Button(Loc.Tr("set.apply"));await Focus(apply);await snap("串流预留");await Click(apply);Check(g.U08ReservePercent==60,"reserve",0,g.U08ReservePercent);
        g.ShowEmpireDesk("legal");await U08Frames(8);var file=await Button(Loc.Tr("r2.u08.file"));await Focus(file);await snap("商事起诉");await Click(file);Check(g.CareerLegalClaims().Any(c=>c.Status==F24ClaimStatus.Filed),"claim",F24ClaimStatus.Eligible,F24ClaimStatus.Filed);
        var settle=await Button(Loc.Tr("r2.u08.settle"));await Focus(settle);await snap("商事和解");await Click(settle);Check(g.CareerLegalClaims().Any(c=>c.Status==F24ClaimStatus.Settled),"settle",F24ClaimStatus.Eligible,F24ClaimStatus.Settled);
        g.U08LaborCase();g.ShowEmpireDesk("legal");await U08Frames(5);
        settle=await Button(Loc.Tr("r2.u08.settle"));await Focus(settle);await snap("欠薪和解");cash=g.ResMgr.Money;await Click(settle);
        Check(g.U08WageBalance==0 && cash-g.ResMgr.Money==3000,"wages",3000,g.U08WageBalance);
        await Click(await Button(Loc.Tr("r2.u08.privacy")));var minimize=g.U08Active.FindChildren("*","CheckBox",true,false).OfType<CheckBox>().First(c=>c.Text==Loc.Tr("r2.u08.minimize"));var container=minimize.GetParent();var service=(OptionButton)container.GetParent().GetChildren().First(n=>n is OptionButton);service.Select(3);service.EmitSignal(OptionButton.SignalName.ItemSelected,3);await U08Frames(4);
        minimize=g.U08Active.FindChildren("*","CheckBox",true,false).OfType<CheckBox>().First(c=>c.Text==Loc.Tr("r2.u08.minimize"));minimize.ButtonPressed=true;apply=await Button(Loc.Tr("set.apply"),minimize.GetParent());await Focus(apply);await snap("隐私治理");await Click(apply);Check(g.U08Minimizes,"privacy",false,g.U08Minimizes);
        var regional=g.U08Active.FindChildren("*","CheckBox",true,false).OfType<CheckBox>().First(c=>c.Text==Loc.Tr("r2.u08.regional") && c.IsVisibleInTree());
        regional.ButtonPressed=true;apply=await Button(Loc.Tr("set.apply"),regional.GetParent());await Focus(apply);await snap("区域托管");await Click(apply);
        Check(g.U08Regional,"regional-hosting",false,g.U08Regional);
        await Click(await Button(Loc.UiText("专利组合","Patent portfolio")));file=await Button(Loc.Tr("r2.u08.file")+" ·");await Focus(file);await snap("专利申请");await Click(file);Check(g.U08Patents>0,"patent",0,g.U08Patents);
        await Click(await Button(Loc.UiText("专利组合","Patent portfolio")));
        var peers=g.U08Active.FindChildren("*","OptionButton",true,false).OfType<OptionButton>().First(b=>b.IsVisibleInTree());
        var buyer=g.U08PatentBuyer();int choice=Enumerable.Range(0,peers.ItemCount).First(i=>peers.GetItemText(i)==buyer);
        peers.Select(choice);peers.EmitSignal(OptionButton.SignalName.ItemSelected,choice);await U08Frames(4);
        var transfer=await Button(" → ",peers.GetParent());cash=g.ResMgr.Money;await Focus(transfer);await snap("专利转让");await Click(transfer);
        Check(g.U08PatentTransferred && g.ResMgr.Money>cash,"patent-assignment",cash,g.ResMgr.Money);
        string target=g.U08PatentDispute(buyer);g.ShowEmpireDesk("legal");await U08Frames(4);await Click(await Button(Loc.UiText("专利组合","Patent portfolio")));
        peers=g.U08Active.FindChildren("*","OptionButton",true,false).OfType<OptionButton>().First(b=>b.IsVisibleInTree());
        choice=Enumerable.Range(0,peers.ItemCount).First(i=>peers.GetItemText(i)==target);peers.Select(choice);peers.EmitSignal(OptionButton.SignalName.ItemSelected,choice);
        var suit=await Button("ProbeCAD");cash=g.ResMgr.Money;await Focus(suit);await snap("指定产品专利诉讼");await Click(suit);
        Check(g.U08PatentSuit && g.ResMgr.Money<cash,"patent-suit",cash,g.ResMgr.Money);
        g.OpenFinancePanel(null);await Click(await Button(Loc.Tr("industry.company_finance.equity_inflow")));var confirm=await Button(Loc.Tr("ui.confirm"));await Focus(confirm);await snap("三轮股权融资");cash=g.ResMgr.Money;await Click(confirm);Check(g.PlayerCompanyEquityApplication!=null && g.ResMgr.Money==cash,"queue",cash,g.ResMgr.Money);await Click(await Button(Loc.Tr("ui.cancel")));Check(g.PlayerCompanyEquityApplication==null,"withdraw",true,false);
        await Click(await Button(Loc.Tr("industry.competition.restructuring")));var workout=g.U08Active.FindChildren("*","Button",true,false).OfType<Button>().Last(b=>b.Text==Loc.Tr("ui.confirm")&&b.IsVisibleInTree()&&!b.Disabled);await Focus(workout);await snap("申请重组");await Click(workout);g.U08WorkoutDebt();await Click(await Button(Loc.Tr("industry.competition.restructuring")));await Click(await Button(Loc.Tr("industry.competition.restructuring")));var convert=await Button(Loc.Tr("r2.u08.DebtForEquity"));await Focus(convert);await snap("重组方案");await Click(convert);Check(g.U08Plan==CompanyWorkoutPlan.DebtForEquity,"workout",null,g.U08Plan);
        foreach(var plan in new[]{CompanyWorkoutPlan.Extension,CompanyWorkoutPlan.Divestiture}) {
            g.U08PrepareWorkout(plan);g.OpenFinancePanel(null);await Click(await Button(Loc.Tr("industry.competition.restructuring")));
            workout=g.U08Active.FindChildren("*","Button",true,false).OfType<Button>().Last(b=>b.IsVisibleInTree() && !b.Disabled && b.Text==Loc.Tr("ui.confirm"));
            await Click(workout);string key=plan==CompanyWorkoutPlan.Extension?"r2.u08.Extension":"world_economy.antitrust.divest";
            var pick=await Button(Loc.Tr(key));await Focus(pick);await snap("重组-"+plan);await Click(pick);
            Check(g.U08Plan==plan && (plan!=CompanyWorkoutPlan.Extension || g.Loan.RemainingMonths>12),"workout-"+plan,null,g.U08Plan);
        }
        g.U08OpenCourt();var archive=await Button(Loc.Tr("r2.u08.archive"));await Focus(archive);await snap("法院遗产");await Click(archive);Check(g.PreviewPlayerLiquidation().LegacyLot!=null,"legacy",null,g.PreviewPlayerLiquidation().LegacyLot);
        var cancelLegacy=await Button(Loc.Tr("ui.cancel"));await Click(cancelLegacy);
        Check(g.PreviewPlayerLiquidation().LegacyLot==null,"legacy-withdraw",1,null);
        g.U08OpenReview();var remedy=await Button(Loc.Tr("industry.rivals.remedy.access"));await Focus(remedy);await snap("反垄断整改");await Click(remedy);Check(g.Pressure.Cases.Any(c=>c.ReviewUntil!=null),"remedy",null,g.Pressure.Cases.Last().ReviewUntil);
        g.U08SaleCase();var divest=await Button(Loc.Tr("world_economy.antitrust.divest")+" · AtlasOEM");
        await Focus(divest);await snap("区域OEM剥离");cash=g.ResMgr.Money;await Click(divest);
        Check(g.U08SaleRecipient!=GameManager.PlayerTechCompany && g.ResMgr.Money-cash==2000,"oem-sale",cash,g.ResMgr.Money);
        foreach (var round in Enum.GetValues<CompanyEquityRound>()) {
            g.U08PrepareRound(round);g.OpenFinancePanel(null);
            await Click(await Button(Loc.Tr("industry.company_finance.equity_inflow")));
            var rounds=g.U08Active.FindChildren("*","OptionButton",true,false).OfType<OptionButton>().First(b=>b.IsVisibleInTree() && b.GetItemText(0)==Loc.Tr("r2.u08.Angel"));
            rounds.Select((int)round);rounds.EmitSignal(OptionButton.SignalName.ItemSelected,(int)round);
            confirm=await Button(Loc.Tr("ui.confirm"));cash=g.ResMgr.Money;await Focus(confirm);await snap("融资-"+round);await Click(confirm);
            Check(g.PlayerCompanyEquityApplication?.Round==round && g.ResMgr.Money==cash,"submit-"+round,cash,g.ResMgr.Money);
            g.U08CloseRound();Check(g.PlayerCompanyEquityResult?.Round==round && g.PlayerCompanyEquityResult.Proceeds>0 && g.ResMgr.Money>cash,"close-"+round,cash,g.ResMgr.Money);
        }
    }
}
public partial class GameManager
{
    internal Panel U08Active=>_openPanels.First(p=>p.Visible&&!p.IsQueuedForDeletion());
    internal void U08PrepareRound(CompanyEquityRound round){
        if (round==CompanyEquityRound.Angel) Industry.CompanyFinance[0]=new();
        while(_empMgr.Employees.Count<(round==CompanyEquityRound.PrivateEquity?40:10)) _empMgr.Employees.Add(new Employee());
        if(Kernel.Finance.Statements.Count<12){
            Kernel.Finance.Statements.Clear();
            for(int month=1;month<=12;month++) Kernel.Finance.Statements.Add(new(month,100000,101000,2000,1000,0,0,0,0,2000,1000,100000,100000,.03,10000,false));
            GameMonth=12;
        }
    }
    internal void U08CloseRound(){GameMonth=PlayerCompanyEquityApplication.ClosingMonth;CloseF22EquityWindow();}
    internal int U08ReservePercent=>Distribution.F18StreamReservePercent;
    internal bool U08Minimizes=>Empire.F18Privacy.Policies.TryGetValue(FixF18DataService.Cloud,out var p)&&p.Minimize;
    internal void U08LaborCase(){_victoryMgr.WagesDue=3000;RecordLaborClaim(PlayerTechCompany);}
    internal float U08WageBalance=>_victoryMgr.WagesDue;
    internal bool U08Regional=>Empire.F18Privacy.Policies[FixF18DataService.Cloud].RegionalHosting;
    internal string U08PatentBuyer(){
        foreach(var studio in _competitor.OperatingStudios.Where(CanOfferRivalTechnology)) {
            studio.PostCash(1000000,StudioCashKind.Investment,"fixture");
            var quote=PreviewPatentAssignment(studio.Name,RivalPlayer,"physics_v1");
            GD.Print($"U08 patent buyer={studio.Name} fee={quote.Fee} reason={quote.Reason}");
            if(quote.Reason==null)return studio.Name;
        }
        throw new InvalidOperationException("Missing funded patent buyer");
    }
    internal string U08PatentDispute(string buyer){
        var target=_competitor.OperatingStudios.First(s=>s.Name!=buyer && CanOfferRivalTechnology(s));
        const string tech="physics_v2";
        WorldTechnology.Record(new(tech,PlayerTechCompany,WorldTechEvidenceKind.Actual,"probe-research",GameMonth,"u08/physics2"));
        if(!FileTechnologyPatent(RivalPlayer,tech,GameMonth)) throw new Exception("Second patent failed");
        WorldTechnology.Record(new(tech,PatentParty(target.Name),WorldTechEvidenceKind.Actual,SoftwareShipmentSource,GameMonth,"ProbeCAD"));
        return target.Name;
    }
    internal bool U08PatentSuit=>Empire.Cases.Any(c=>c.TechnologyClaim?.Product=="ProbeCAD");
    internal bool U08PatentTransferred=>Industry.TechnologyPatents.Any(p=>p.Technology=="physics_v1" && p.Owner!=PlayerTechCompany);
    internal int U08Patents=>Industry.TechnologyPatents?.Count??0;
    internal CompanyWorkoutPlan? U08Plan=>GetCompanyFinance().Plan;
    internal void U08PrepareWorkout(CompanyWorkoutPlan plan){
        Industry.CompanyFinance[0]=new();Loan=new();
        if (plan==CompanyWorkoutPlan.Extension){if(!Loan.TakeLoan(12000,24000,null,12,_=>(24000d,.05d),levelPayments:true))throw new Exception("Bank fixture");}
        else U08WorkoutDebt();
    }
    internal void U08WorkoutDebt()=>GetCompanyFinance().Bonds.Add(new(1000,0,36,GameMonth));
    internal void U08OpenCommerce()=>ShowIndustryDesk("commerce");
    internal void U08OpenCourt(){OpenPlayerCourtCase();_competitorSection=4;ShowIndustryDesk("rivals");}
    internal void U08OpenReview()=>U08EnterCase("NA","AtlasOS");
    private void U08EnterCase(string region,string product){
        EnableUnifiedPressureAntitrust();var market=new PressureMarketKey(region,"Computer","system");
        Pressure.Cases.Add(new(PlayerTechCompany,market,GameMonth+4,true,["Orion"],Products:[product]));
        RecordPressureInbox(new(PressureNoticeKind.AntitrustOpened,GameMonth,PlayerTechCompany,null,product,Market:market));
        GameMonth=Math.Max(GameMonth,_monthlyInbox.LastMonth+1);_monthlyInbox.Publish(GameMonth);
        OpenInboxItem(PendingInboxItems().First(item=>item.SubjectId.Contains("/"+region+"/")));
    }
    internal void U08SaleCase(){
        var market=new PressureMarketKey("EU","Computer","system");
        OsProjects.Products.Add(new(){Id="AtlasOEM",Name="Atlas OEM",CompanyId=PlayerTechCompany,License=new(OsLicensePolicy.OemLicense,2)});
        Industry.F24BundleExposure.Add(new(GameMonth,market,"Example OEM",1000,1000,PlayerTechCompany,"AtlasOEM"));
        U08EnterCase("EU","AtlasOEM");
    }
    internal string U08SaleRecipient=>F24OsRoyaltyRecipient(OsProjects.FindProduct("AtlasOEM"),OsDistributionChannel.Oem,new("EU","Computer","system"));
}
