using System;
using System.Collections.Generic;
using System.Linq;

public record EmpireValuation(double Revenue,double Ebitda,double Profit,double Nav,double Value,double Credit,double Rate,bool Stop);
public readonly record struct EmpirePatentSuitQuote(bool Eligible, bool OutsideCounsel, double Fee, double Bond,
    double Damages, double WinProbability, int MinMonths, int MaxMonths, bool Counter, double LossFee, double MonthlyCounterFee)
{
    public double TotalDue => Fee + Bond;
    public TechnologyPatentClaim Claim { get; init; }
}
public readonly record struct EmpirePatentReviewQuote(bool Eligible, bool OutsideCounsel, double Fee, bool ActiveClaim);

public sealed partial class EmpireState
{
    public int NpeDemandUntil {get;set;}=-1; public int NpeRoyaltyUntil {get;set;}=-1; public double NpeRoyalty {get;set;}
    public int LastCliffQuarter {get;set;}=-1;
    public bool LegalPrompted {get;set;}
    public bool LegalTutor {get;set;} public int Aggression {get;set;} public int Community {get;set;} public int Sep {get;set;}
    public bool StandardHolder {get;set;} public bool InjunctionBar {get;set;} public double Antitrust {get;set;}
    public int OptionVestingUntil {get;set;} public double OutstandingSbc {get;set;}
    public double Sbc {get;set;} public double Strike {get;set;} public int RetentionUntil {get;set;}
    public int DistressQuarters {get;set;} public int BidUntil {get;set;}=-1; public int DefenseUntil {get;set;}
    public string Bidder { get; set; } = "";
    public double BidPrice { get; set; }
    public double RescueDebt {get;set;} public int DefenseLosses {get;set;} public double LastFlight {get;set;}
    public double Royalty {get;set;} public int LegalCooling {get;set;} public int PoolUntil {get;set;}
    public SortedDictionary<string,double> CourtEscrowDue { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string,int> Licenses {get;set;}=new();
    public double Patents => Math.Min(1,Divisions.Sum(d=>d.PatentHistory));
    public Dictionary<string, int> OutsideDefenseUntil { get; set; } = new(StringComparer.Ordinal);
    internal double OutsideDefenseFee(EmpireFrame f) => LegalPolicy(f).DefenseFee;

    internal bool ConsumeOutsideDefense(string plaintiff, int deadline) =>
        OutsideDefenseUntil.TryGetValue(plaintiff, out int retainedUntil) && retainedUntil == deadline &&
        OutsideDefenseUntil.Remove(plaintiff);

    private EmpireLegalRules.Policy LegalPolicy(EmpireFrame f) => EmpireLegalRules.For(f.Year, f.LegalRegion, Count(f));

    public EmpirePatentSuitQuote QuotePatentSuit(EmpireFrame f, EmpireOpponent target, bool injunction, TechnologyPatentClaim selected = null)
    {
        bool outside = !Has(EmpireKind.Legal);
        if (target == null || !f.Opponents.Contains(target)) return default;
        var claims = f.PatentClaims?.Invoke(target.Id, injunction) ?? [];
        var claim = selected == null ? claims.FirstOrDefault() : claims.FirstOrDefault(c => c == selected);
        if (claim == null) return default;
        var covered = target with { WindowRevenue = claim.ProductRevenue, EnjoinableRevenue = claim.ProductRevenue };
        double bond = injunction ? f.QuoteInjunctionBond(covered) : 0;
        bool eligible = f.OpenBilateralCase?.Invoke(target.Id) != true && !Cases.Any(c => c.Target == target.Id) &&
            !(f.BroadPatentStandstill?.Invoke(target.Id) ?? Licenses.GetValueOrDefault(target.Id) > f.Month) &&
            (!injunction || !outside && !InjunctionBar && Divisions.Any(d => d.Kind == EmpireKind.Legal && d.Staff >= IndustryPatentLaw.InjunctionStaff) && bond > 0);
        double exposure = IndustryPatentLaw.Exposure(f.TotalRevenue, f.HardwareRevenue + f.PhysicalRevenue + LastCloudSales);
        bool counter = !outside && (f.MadCounter?.Invoke(target) ?? IndustryPatentLaw.MutualDeterrence(exposure, Patents, target, .15));
        var policy = LegalPolicy(f);
        var rules = EmpireLegalRules.Patent;
        return new(eligible, outside, policy.FilingFee(outside, counter, f.PatentFilingCost), bond,
            policy.Damages(covered, f.PatentDamagesShare), claim.Probability,
            outside ? rules.OutsideMonths : rules.InternalMinMonths, outside ? rules.OutsideMonths : rules.InternalMaxMonths,
            counter, policy.LossFee, policy.MonthlyCounterFee) { Claim = claim };
    }

    public bool FileSuit(EmpireFrame f, EmpireOpponent target, bool injunction, TechnologyPatentClaim selected = null)
    {
        var quote = QuotePatentSuit(f, target, injunction, selected);
        if (!quote.Eligible || !(f.PayLegalFiling?.Invoke(quote.Fee, quote.Bond) ?? f.Pay(quote.TotalDue, "software"))) return false;
        PendingOpex += quote.Fee;
        double probability = quote.WinProbability;
        int id = ++Serial;
        int term = quote.MinMonths + (int)(Draw(f.Seed, id, 62) * (quote.MaxMonths - quote.MinMonths + 1));
        Cases.Add(new(target.Id, f.Month + term, quote.Bond, Draw(f.Seed, id, 61) < probability, quote.Counter, target.Npe, quote.Damages) {
            OutsideCounsel = quote.OutsideCounsel, LossFee = quote.LossFee, MonthlyCounterFee = quote.MonthlyCounterFee, TechnologyClaim = quote.Claim
        });
        f.SuitFiled?.Invoke(target.Id);
        if (quote.Counter) f.TransferToRival?.Invoke(target.Id, -quote.Fee);
        if (!quote.OutsideCounsel) {
            Antitrust = Math.Min(1, Antitrust + .045);
            if (Antitrust > .45) PoolUntil = f.Month + 36;
        }
        Note(f.Month, EmpireSeverity.Chronicle, "filed", target.Id, quote.Bond);
        return true;
    }
    public bool SettleNpe(EmpireFrame f){
        if(NpeDemandUntil<f.Month || NpeRoyalty<=0 || !f.Pay(NpeRoyalty,"software"))return false;
        PendingOpex+=NpeRoyalty;NpeRoyaltyUntil=f.Month+12;NpeDemandUntil=-1;
        Licenses["IP Trust"]=f.Month+24;Note(f.Month,EmpireSeverity.Chronicle,"npe_license");return true;
    }
    public EmpirePatentReviewQuote QuotePatentReview(EmpireFrame f, EmpireOpponent target)
    {
        bool outside = !Has(EmpireKind.Legal);
        if (target is not { Npe: true } || !f.Opponents.Contains(target)) return default;
        var order = f.PatentReview?.Invoke(target.Id);
        return new(order != null, outside, order?.Fee ?? 0, order != null);
    }

    public bool ChallengeNpe(EmpireFrame f, EmpireOpponent target)
    {
        if (target is not { Npe: true } || !f.Opponents.Contains(target)) return false;
        return f.PatentReview?.Invoke(target.Id) is {} order && f.StartPatentReview?.Invoke(order) == true;
    }
    public bool SetLegalRules(int aggression,int community,int sep)
    {
        if(!Has(EmpireKind.Legal)||aggression is <0 or >2 || community is <0 or >3 || sep is <0 or >2) return false;
        LegalTutor=true; Aggression=aggression; Community=community; Sep=sep; return true;
    }
    private void LegalMonth(EmpireFrame f,ref double sales,ref double costs)
    {
        if (f.ReleaseBond != null) foreach (var recipient in CourtEscrowDue.Keys.ToArray()) f.ReleaseBond(recipient, 0);
        foreach(var c in Cases.Where(c=>c.Due<=f.Month).ToArray()){
            if (c.Bond > 0) {
                bool forfeit = !c.Mad && !c.Wins;
                if (forfeit) f.WriteOffBond?.Invoke(c.Bond);
                if (f.ReleaseBond != null) f.ReleaseBond(forfeit ? c.Target : EmpireFrame.Player, c.Bond);
                else if (forfeit) f.TransferToRival?.Invoke(c.Target, c.Bond);
                else f.Receive(c.Bond, "corporate_recovery");
            }
            if(c.Mad){Licenses[c.Target]=f.Month+24;}
            else if(c.Wins){if(f.CollectDamages!=null) sales+=f.CollectDamages(c.Target,c.Damages);else {sales+=c.Damages;f.TransferToRival?.Invoke(c.Target,-c.Damages);}}
            else {
                double fee = c.LossFee ?? EmpireLegalRules.Patent.LossFee;
                Arrears += fee;
                costs += fee + c.Bond;
            }
            var ruling = Note(f.Month, EmpireSeverity.Chronicle, c.Mad ? "cross_license" : c.Wins ? "won" : "lost", c.Target, c.Bond);
            Cases.Remove(c);
            f.LegalCaseSettled?.Invoke(c, ruling);
        }
        var rules = EmpireLegalRules.Patent;
        foreach (var c in Cases.Where(c => c.Mad)) {
            double fee = c.MonthlyCounterFee ?? rules.MonthlyCounterFee;
            Arrears += fee;
            costs += fee;
            f.TransferToRival?.Invoke(c.Target, -fee);
        }
        if (NpeRoyaltyUntil > f.Month) { costs += NpeRoyalty; Arrears += NpeRoyalty; }
        if (NpeDemandUntil >= 0 && f.Month > NpeDemandUntil && f.LegacyPatentReviewPending?.Invoke() != true) {
            double penalty = rules.DefaultPenaltyMultiplier * NpeRoyalty;
            Arrears += penalty;
            costs += penalty;
            Licenses["IP Trust"] = f.Month + 24;
            NpeDemandUntil = -1;
        }
        if (f.PatentClaims == null && !f.NamedNpe && f.Month % 12 == 0 && f.TotalRevenue > rules.ClaimRevenueFloor && NpeDemandUntil < 0 &&
            Licenses.GetValueOrDefault("IP Trust") <= f.Month && f.Opponents.Any(t => t.Npe)) {
            var policy = LegalPolicy(f);
            if (Draw(f.Seed, f.Month, 71) < policy.AnnualClaimProbability) {
                NpeDemandUntil = f.Month + rules.ClaimDeadlineMonths;
                NpeRoyalty = policy.ClaimRoyalty(f.TotalRevenue);
                Note(f.Month, EmpireSeverity.Brief, "npe_claim", "IP Trust", NpeRoyalty);
            }
        }
        Royalty = f.StandardRoyaltiesPaid;
        if(!Has(EmpireKind.Legal))return;
        StandardHolder|=Patents>.22 && (ActiveHook(f,"format") || Has(EmpireKind.Engine) && Find(EmpireKind.Engine).Success>=3);
        if(!LegalTutor){if(!LegalPrompted){Note(f.Month,EmpireSeverity.Brief,"legal_policy");LegalPrompted=true;} return;}
        if(StandardHolder && Sep==2){f.UnilateralTerms?.Invoke("frand");InjunctionBar=true;Sep=1;
            Antitrust=Math.Min(1,Antitrust+.22);LockIn=Math.Max(0,LockIn-.08);Note(f.Month,EmpireSeverity.Brief,"frand");}
        if(f.Month%3!=0)return;
        if(Community==1 && f.Broadband){LockIn=Math.Min(1,LockIn+.001);}
        if(Community==3){StandingDelta-=2; LockIn=Math.Max(0,LockIn-.015);}
        if(Community==2){sales+=Patents*2000;StandingDelta+=.05;}
        var law=Find(EmpireKind.Legal);
        if(Aggression>0 && f.Month>=LegalCooling && law.Staff>=5 && law.Commission==null && !IsDelegated(f,law)){
            var target=f.Opponents.Where(t => (f.ProfitableSuit?.Invoke(t) ?? true) && (Aggression == 2 || t.Patents < Patents * .60)).OrderBy(t=>t.Patents).ThenBy(t=>t.Id,StringComparer.Ordinal).FirstOrDefault(t=>QuotePatentSuit(f, t, false).Eligible);
            if(target!=null && FileSuit(f,target,false)) LegalCooling=f.Month+12;
        }
    }
    public static int Life(EmpireAssetClass cls) => cls switch {EmpireAssetClass.Shell=>180,EmpireAssetClass.Equipment=>96,EmpireAssetClass.Packaging=>84,EmpireAssetClass.Datacenter=>144,_=>36};
    public static double BookValue(EmpireAsset a,int month)=>a.Price*Math.Clamp(1-(month-a.Month)/(double)Life(a.Class),0,1);
    public EmpireValuation Value(EmpireFrame f)
    {
        if (f.CompanyValuation != null) return f.CompanyValuation();
        var year=Books.TakeLast(12).ToArray(); double revenue=year.Sum(x=>x.Sales), ebitda=revenue-year.Sum(x=>x.Opex), profit=ebitda-year.Sum(x=>x.Depreciation);
        double sw=year.Sum(x=>x.SoftwareSales), swProfit=sw-year.Sum(x=>x.SoftwareCost), hwProfit=profit-swProfit;
        double nav=Assets.Sum(x=>BookValue(x,f.Month)), swNav=Assets.Where(x=>x.Kind is EmpireKind.Cloud or EmpireKind.Software).Sum(x=>BookValue(x,f.Month));
        double growth=1; if(Books.Count>=36){double first=Books.Take(12).Sum(x=>x.Sales); if(first>0)growth=Math.Clamp(Math.Pow(revenue/first,1d/2),.65,1.6);}
        double debt=f.Debt+RescueDebt+Arrears;
        double value=Math.Max(.35*nav,( (hwProfit>0?11*hwProfit:Math.Min(Math.Max(0,revenue-sw)*1.2,nav-swNav))+
            (swProfit>0?6*sw:Math.Min(sw*1.2,swNav)) )*growth-debt);
        double avgQuarter=ebitda/4;double eff=Math.Max(avgQuarter,Math.Max(1e6,.02*revenue));double rate=avgQuarter<=0 && debt>0 ? .28 : Math.Clamp(.04*(1+Math.Pow(Math.Min(debt/eff,20),1.8)),.04,.28);
        return new(revenue,ebitda,profit,nav,value,.35*nav+2.5*Math.Max(0,avgQuarter),rate,avgQuarter<=0||debt*rate*1.2>eff);
    }
    public bool Retain(EmpireFrame f){double price=Math.Max(10000,Count(f)*150);if(!f.Listed||Math.Max(Sbc,OutstandingSbc)==0||Strike<=f.SharePrice||f.Month<RetentionUntil||!f.Pay(price,"salary"))return false;
        PendingOpex+=price;RetentionUntil=f.Month+12;return true;}
    public bool Defend(EmpireFrame f, bool knight)
    {
        if (BidUntil < f.Month) return false;
        if (knight) {
            double principal = KnightPrincipal(f);
            return DefendWithKnight(f.Month, () => {
                if (f.FundKnight != null) return f.FundKnight(Bidder, principal);
                f.Receive(principal, "loan");
                return principal;
            });
        }
        double cost = Math.Max(15000, Value(f).Value * .04);
        if (!f.Pay(cost, "buy_stock")) return false;
        StandingDelta -= 2;
        PendingOpex += cost;
        FinishDefense(f.Month, "defense");
        return true;
    }

    internal double KnightPrincipal(EmpireFrame frame) => Math.Max(40000, Value(frame).Nav * .25);

    internal bool DefendWithKnight(int month, Func<double> fund)
    {
        if (BidUntil < month) return false;
        double loan = fund();
        if (!(loan > 0) || !double.IsFinite(loan)) return false;
        RescueDebt += loan;
        FinishDefense(month, "white_knight");
        return true;
    }

    private void FinishDefense(int month, string notice)
    {
        DefenseUntil = month + 24;
        BidUntil = -1;
        Bidder = "";
        BidPrice = 0;
        DistressQuarters = 0;
        Note(month, EmpireSeverity.Chronicle, notice);
    }
    public bool Repay(EmpireFrame f){if(RescueDebt<=0||!f.Pay(RescueDebt,"corporate_investment"))return false;f.ReturnKnightPrincipal?.Invoke(RescueDebt);RescueDebt=0;return true;}
    private void CapitalMonth(EmpireFrame f){
        if(!f.Listed){ BidUntil=-1;Bidder="";BidPrice=0;DistressQuarters=0;Strike=Sbc=OutstandingSbc=0;return;}
        if(Sbc>0 && Strike<=0)Strike=f.SharePrice;
        if(Sbc>0){OutstandingSbc=Math.Max(OutstandingSbc,Sbc);OptionVestingUntil=f.Month+36;}
        if(f.Month>=OptionVestingUntil)OutstandingSbc=0;
        LastFlight=OutstandingSbc>0 && f.Month>=RetentionUntil ? Math.Clamp(.65*(Strike/Math.Max(.01,f.SharePrice)-1),0,1):0;
        if(LastFlight>0){foreach(var d in Divisions){double risk=LastFlight*(f.CampusFlightFactor?.Invoke(d)??1);int lost=(int)(d.Staff*d.Principal*risk*.18);d.Staff-=lost;d.Principal=Math.Max(.02,d.Principal*(1-.04*risk));}StandingDelta-=.5*LastFlight;}
        if (f.OutsideControl) { BidUntil = -1; Bidder = ""; BidPrice = 0; DistressQuarters = 0; return; }
        if (BidUntil >= 0 && f.Month > BidUntil) {
            // Older saves contain a deadline only. Qualify a real buyer at the current price.
            double price = string.IsNullOrEmpty(Bidder) ? Value(f).Value : BidPrice;
            string buyer = string.IsNullOrEmpty(Bidder) ? QualifiedBidder(f, price) : Bidder;
            bool settled = buyer != null && f.BuyControl?.Invoke(buyer, price) == true;
            BidUntil = -1; Bidder = ""; BidPrice = 0; DistressQuarters = 0; DefenseUntil = f.Month + 24;
            if (settled) { DefenseLosses++; StandingDelta -= 10; Note(f.Month,EmpireSeverity.Urgent,"bid_loss",buyer); }
            else Note(f.Month,EmpireSeverity.Chronicle,"bid_lapsed");
            return;
        }
        if(f.Month%3!=0)return;var v=Value(f);
        bool exposed=v.Nav>0 && v.Value<v.Nav*.7 && (f.Debt+RescueDebt+Arrears)/v.Nav>.6;
        DistressQuarters=exposed?DistressQuarters+1:0;
        if (DistressQuarters >= 2 && BidUntil < 0 && f.Month >= DefenseUntil && QualifiedBidder(f,v.Value) is {} bidder) {
            Bidder = bidder; BidPrice = v.Value; BidUntil = f.Month+3;
            Note(f.Month,EmpireSeverity.Urgent,"takeover",bidder,v.Value);
        }
    }
    private static string QualifiedBidder(EmpireFrame f, double value) => f.Opponents
        .Where(o => !o.Npe && o.WindowRevenue > value * .10 && (f.CanBuyControl?.Invoke(o.Id, value) ?? false))
        .OrderByDescending(o => o.WindowRevenue).ThenBy(o => o.Id, StringComparer.Ordinal).Select(o => o.Id).FirstOrDefault();

    public bool Close(EmpireFrame f){
        if(f.Month<=LastMonth)return false;
        if(LastMonth>=0 && f.Month!=LastMonth+1)throw new InvalidOperationException("Empire requires consecutive campaign months");
        LastMonth=f.Month;double costs=0,sales=0,softwareCosts=0;
        SoftwareMonth(f, ref sales, ref softwareCosts);
        OrganizationMonth(f, ref costs);
        double sw=sales;LegalMonth(f,ref sales,ref costs);
        AntitrustMonth(f);
        if (sales > 0) {
            if (f.ReceiveSoftwareSettlement == null) f.Receive(sales, "software");
            else f.ReceiveSoftwareSettlement(sales, sw);
        }
        if(RescueDebt>0){double interest=RescueDebt*Value(f).Rate/12;Arrears+=interest;costs+=interest;f.AccrueInterest?.Invoke(interest);}
        CloseF18Privacy(f, ref costs);
        if(Arrears>0 && f.Pay(Arrears,"software"))Arrears=0;
        foreach(var r in f.Rules.Regions){if(!Markets.TryGetValue(r.Id,out var market))Markets[r.Id]=market=new();
            market.Close(f.Month,Tam(r,f.Year+f.Month%12/12d),r,PriceIn(r.Id)*(1-GrayShare(f,r)),RegionLock,f.RegionalDemand(r.Id));}
        double depreciation=Assets.Where(a=>f.Month>a.Month && f.Month-a.Month<=Life(a.Class)).Sum(a=>a.Price/Life(a.Class));
        bool taxClosed = TaxStatementMonth == f.Month;
        Books.Add(new(f.Month,sales+f.HardwareRevenue,costs+softwareCosts+PendingOpex+f.HardwareCost,depreciation,PendingCapex,sw,softwareCosts,
            taxClosed ? LatestIncomeTax : 0, taxClosed ? LatestTaxDetails?.CustomsDuty ?? 0 : 0, taxClosed ? LatestIncomeTaxPayment : 0) {
            TaxDetails = taxClosed ? LatestTaxDetails : new()
        });

        if(Books.Count>36)Books.RemoveAt(0);PendingCapex=PendingOpex=0;
        CapitalMonth(f);return true;
    }
}

public partial class GameManager
{
    internal bool HasEmpireBreachExposure(EmpireState state, int month)
    {
        // The campaign owns both product ledgers. Standalone or stale Empire states
        // cannot borrow the current studio's users when closing a frame.
        if (!HasIndustryCampaign || GameMonth != month || !ReferenceEquals(Industry.Empire, state)) return false;

        return F18PrivacyExposure(state).Any(e => e.ByRegion.Values.Any(accounts => accounts > 0));
    }
}
