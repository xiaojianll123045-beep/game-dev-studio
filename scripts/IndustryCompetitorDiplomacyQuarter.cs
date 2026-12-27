using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal void RefreshDiplomats()
    {
        if (!HasIndustryCampaign || _competitor == null) return;
        var active=Industry.Population.Active.Where(c=>c.Name!=RivalPlayer && RivalStudio(c.Name) is {} studio && !ControlsCorporateStudio(studio))
            .OrderBy(c=>c.Id).Select(c=>(c.Id,c.Name));
        Diplomacy.RefreshCompanies(active.Prepend((0,RivalPlayer)));
    }
    private double DipShare(string who) => who==RivalPlayer ? Math.Max(IndustryRivalPlayerShare,Industry.Hardware.LastMarketShare) : MarketRivals.Firms.Find(f=>f.Name==who)?.MarketShare ?? 0;
    private bool DipReplaced(string buyer,string seller) => HasIndustryCampaign && DipPair(buyer,seller) is {} r && DipBuyer(buyer,seller,r).Replaced;
    private void DipSupply(string buyer,string supplier,double bill,double paid,double margin,bool discount=false,double undelivered=0) {
        if(!HasIndustryCampaign || bill<=0 || DipPair(buyer,supplier,true) is not {} r) return;
        var side=DipBuyer(buyer,supplier,r); if(side.Replaced) return;
        side.QuarterDue += bill;
        side.QuarterPaid += Math.Clamp(paid, 0, bill);
        side.QuarterUndelivered += Math.Clamp(undelivered, 0, bill);
        side.MarginRevenue += bill * Math.Clamp(margin, 0, 1);
        side.Discount |= discount;
    }
    private void DipBreach(string offender,string other) {
        if(DipPair(offender,other,true) is not {} r) return;
        DipTrust(r,-DipRule("trustBreach")); DipBuyer(other,offender,r).Breach=true;
        Diplomacy.Actors[Diplomacy.Slot(offender)].AbuseUntil=Math.Max(GameMonth+3,Diplomacy.Actors[Diplomacy.Slot(offender)].AbuseUntil);
    }
    private void CloseSupply(string buyer,string seller,CompetitorSupplySide s,CompetitorRelation r) {
        if(s.Replaced) return;
        double shortage = s.QuarterDue > 0 ? s.QuarterUndelivered / s.QuarterDue : 0;
        double margin=s.QuarterDue>0 ? s.MarginRevenue/s.QuarterDue : 0;
        if (s.QuarterPaid > 0 && s.QuarterPaid >= .99 * s.QuarterDue && shortage < .01) DipTrust(r, DipRule("trustDelivery"));
        if(s.QuarterDue>0) {
            double spend=buyer==RivalPlayer ? Empire.Books.TakeLast(3).Sum(book=>book.Opex) : RivalStudio(buyer)?.LastQuarterExpense??0;
            s.Dependency=Math.Clamp(s.QuarterDue/Math.Max(s.QuarterDue,spend),0,1);
        }
        else if(!s.Breach) s.Dependency=0;
        s.Pain=Math.Max(0,s.Pain+DipRule("marginPain")*Math.Max(0,margin-DipRule("marginFloor"))+DipRule("shortagePain")*shortage+
            (s.Breach?DipRule("breachPain"):0)-(s.Discount && shortage<.01?DipRule("coolPain"):0));
        if(s.ResearchDue>0 && s.Discount && s.Pain==0) {s.ResearchDue=0;s.FundedQuarters=0;}
        if(s.ResearchDue>0 && DipExpense(buyer,(float)DipRule("researchQuarterCost")) && ++s.FundedQuarters>=s.ResearchDue) {
            CompleteDiplomacySubstitution(buyer, seller, r);
            Empire.Note(GameMonth,EmpireSeverity.Chronicle,"substitute_complete",buyer);
        }
        s.QuarterPaid=s.QuarterDue=s.QuarterUndelivered=s.MarginRevenue=0;s.Discount=s.Breach=false;
    }
    internal void TickCompetitorDiplomacy() {
        CloseDiplomacyReceipts();
        PlanIndustryDiplomacyOrders();
        if (KernelPhase == null) ApplyIndustryDiplomacyOrders(true);
    }

    private void CloseDiplomacyReceipts() {
        SettleTechnologyPatentReviews();
        PlanAiPatentReviews();
        if(!HasIndustryCampaign || _competitor==null) return;
        RefreshDiplomats();
        var d=Diplomacy;
        if (d.Quarter >= RivalQuarter) return;
        d.Quarter=RivalQuarter;
        var firms = new Dictionary<string,double>(StringComparer.Ordinal);
        foreach (var firm in MarketRivals.Firms) firms.TryAdd(firm.Name,firm.MarketShare);
        var index = new Dictionary<int,(int Row,bool Hardware)>();
        var threats = new DmExposureDecision.Threat[d.Actors.Length];
        var native = DmExposureDecision.QuarterThreat;
        bool verify = DmExposureDecision.VerifySlices;
        foreach (var actor in d.Actors) {
            bool hardware = firms.TryGetValue(actor.Name,out double share);
            if (actor.Name==RivalPlayer) { share=DipShare(actor.Name); hardware=Hardware.Products.Count>0 || share>0; }
            if (verify && share!=DipShare(actor.Name)) throw new InvalidOperationException("Quarter share mismatch");
            threats[index.Count] = new() { Share=share, Last=actor.LastShare };
            index.Add(actor.Id,(index.Count,hardware));
        }
        if (native!=null && threats.Length>0 && native(ref threats[0], threats.Length, DipRule("threatShare"), DipRule("threatGrowth"))!=1)
            throw new InvalidOperationException("Invalid quarterly threat batch");
        double Share(int id) => threats[index[id].Row].Share;
        bool embargo=Empire.EmbargoStart>=0 && GameMonth>=Empire.EmbargoStart && GameMonth<Empire.EmbargoUntil;
        var majors = ActiveDiplomacyMajors();
        foreach(var a in d.Actors) {
            bool tiedServices=a.Id==0 && OsProduct.Release?.Distribution==IndustryOsDistribution.OpenCore && OsProduct.BundlePercent>100*DipRule("dominance");
            a.DominantQuarters=Share(a.Id)>DipRule("dominance") || tiedServices ? a.DominantQuarters+1 : 0;
        }
        if(embargo && d.Company(0) is {} player) {
            player.AbuseUntil = Empire.EmbargoUntil;
            foreach (int id in d.Peers(0)) {
                if (majors.Contains(id) && d.Company(id) is {} buyer && d.PairById(0,id) is {} relation &&
                    !relation.UpperBuys.Replaced && (relation.UpperBuys.Dependency > 0 || relation.UpperBuys.QuarterDue > 0) && player.PoolStart < 0)
                    DipBreach(player.Name, buyer.Name);
            }
        }
        foreach(var entry in d.OrderedPairs.ToArray()) {
                if(d.Company(entry.Key.Lower) is not {} a || d.Company(entry.Key.Upper) is not {} b) continue;
                var r=entry.Value;
                var left=index[a.Id]; var right=index[b.Id];
                bool same=left.Hardware==right.Hardware;
                double lower=same ? threats[right.Row].Same : threats[right.Row].Other;
                double upper=same ? threats[left.Row].Same : threats[left.Row].Other;
                if (native==null || verify) {
                    double overlap=DipOverlap(a.Name,b.Name);
                    double oldLower=Math.Clamp(overlap*(DipRule("threatShare")*Share(b.Id)+DipRule("threatGrowth")*Math.Max(0,Share(b.Id)-b.LastShare)),0,1);
                    double oldUpper=Math.Clamp(overlap*(DipRule("threatShare")*Share(a.Id)+DipRule("threatGrowth")*Math.Max(0,Share(a.Id)-a.LastShare)),0,1);
                    if (native!=null && (lower!=oldLower || upper!=oldUpper)) throw new InvalidOperationException("Quarter threat mismatch");
                    lower=oldLower; upper=oldUpper;
                }
                r.LowerBuys.Threat=lower; r.UpperBuys.Threat=upper;
                CloseDiplomacyContract(a.Name,b.Name,r);
                CloseSupply(a.Name,b.Name,r.LowerBuys,r);CloseSupply(b.Name,a.Name,r.UpperBuys,r);
                CloseDiplomacyCase(a.Name,b.Name,r);
        }
        foreach(var a in d.Actors) a.LastShare=Share(a.Id);
        d.ReclaimNeutralPairs(GameMonth);
        B11ReviewCommercialAlliances();
    }
    private double DipOverlap(string a,string b) {
        bool hardwareA=a==RivalPlayer ? Hardware.Products.Count>0 || DipShare(a)>0 : MarketRivals.Firms.Any(f=>f.Name==a);
        bool hardwareB=b==RivalPlayer ? Hardware.Products.Count>0 || DipShare(b)>0 : MarketRivals.Firms.Any(f=>f.Name==b);
        return hardwareA==hardwareB ? 1 : .5;
    }
    private CompetitorCoalitionOrder ReadDiplomacyCoalition(int targetId, HashSet<int> majors) {
        var d=Diplomacy;var target=d.Company(targetId); string name=target.Name;
        if(target.PoolClosed>=0 && target.DominantQuarters<2 || target.AbuseUntil<=GameMonth && target.PoolStart<0 && target.DominantQuarters<2) return null;
        var victims=new List<CompetitorDiplomat>();var filers=new List<CompetitorDiplomat>();
        foreach(int peerId in d.Peers(targetId)) {
            bool major = majors.Contains(peerId);
            if ((!major && !RuntimeFeeCoalitionVictim(targetId, peerId)) ||
                d.Company(peerId) is not { } actor || d.PairById(peerId, targetId) is not { } r) continue;
            var side = DipBuyer(actor.Name, name, r);
            if(actor.Name!=RivalPlayer || target.JoinedPool) {
                double cash = DiplomacyCoalitionPeerCash(name, actor.Name);
                if((r.Trust<0 || side.Pain>0 || side.Replaced) && cash>=DipRule("poolQuarterCost")) victims.Add(actor);
                if(major && side.Threat>=DipRule("threatThreshold") && r.ComplaintUntil<=GameMonth && cash>=DipRule("complaintCost")) filers.Add(actor);
            }
        }
        var complaints = !UsesUnifiedPressureAntitrust && target.DominantQuarters >= 2 && filers.Count >= 2 && IndustryEndlessRuleEnabled("antitrust") ? filers.Select(a => a.Id).ToArray() : Array.Empty<int>();
        var pool = target.PoolClosed < 0 && victims.Count >= 2 && (target.PoolStart >= 0 || target.AbuseUntil > GameMonth) ? victims.Select(a => a.Id).ToArray() : Array.Empty<int>();
        return complaints.Length == 0 && pool.Length == 0 ? null : new(targetId, complaints, pool);
    }

    private void CloseDiplomacyCoalitions(CompetitorCoalitionOrder order) {
        var d = Diplomacy;
        if (d.Company(order.Target) is not {} target) return;
        string name = target.Name;
        var filers = order.Complaints.Select(d.Company).Where(a => a != null && DipPair(a.Name,name) is {} r && r.ComplaintUntil <= GameMonth && (a.Id == 0 ? GovernanceCash : DipBalance(a.Name)) >= DipRule("complaintCost")).ToList();
        var victims = order.Victims.Select(d.Company).Where(a => a != null && DipPair(a.Name,name) != null).ToList();
        if(!UsesUnifiedPressureAntitrust && target.DominantQuarters>=2 && filers.Count>=2 && IndustryEndlessRuleEnabled("antitrust")) {
            foreach(var f in filers) {DipExpense(f.Name,(float)DipRule("complaintCost"));DipPair(f.Name,name).ComplaintUntil=GameMonth+12;}
            target.RegulatoryPressure=Math.Min(1,target.RegulatoryPressure+filers.Count*DipRule("complaintPressure"));
            if(name==RivalPlayer) {
                Empire.Antitrust = Math.Min(1, Empire.Antitrust + filers.Count * DipRule("complaintPressure"));
                var members = filers.Select(f => f.Name).Where(n => FindRivalFirm(n) is {} firm && IndependentRival(firm)).ToList();
                if (members.Count >= 2 && CanOpenRivalReview()) ActivateRivalReview(members);
            }
            else if(target.RegulatoryPressure>=DipRule("dominance")) target.OpenAccess=true;
        }
        if (order.EndResearchAlliance && target.PoolStart >= 0 && target.PoolClosed < 0)
        {
            target.PoolClosed = RivalQuarter;
            target.PoolMembers = null;
            target.PoolNonSolicitationUntil = 0;
            target.B11PaidNonSolicitationMembers = null;
        }
        var mode = AiDifficultyRules.For(GlobalSettings.AiDecisionDifficulty).Alliance;
        if (target.PoolClosed >= 0 || target.PoolLastPaidQuarter == RivalQuarter || victims.Count < 2 ||
            target.PoolStart < 0 && (mode == AiAllianceMode.None || target.AbuseUntil <= GameMonth &&
                (order.ResearchSponsor == null || target.DominantQuarters < 2))) return;
        if (target.PoolMembers is { } signedMembers) victims.RemoveAll(member => member.Id != 0 && !signedMembers.Contains(member.Id));
        victims.RemoveAll(member => member.Id == 0 && !target.JoinedPool);
        if (target.PoolStart < 0 && order.ResearchSponsor is int initiator && (!victims.Any(member => member.Id == initiator) ||
            initiator > 0 && (mode == AiAllianceMode.AcceptOnly ||
                mode == AiAllianceMode.InitiateOnce && Industry.InitiatedResearchAlliances.Contains(initiator)))) return;
        // The complaint above may have spent the same company's available cash this quarter.
        float dues = (float)DipRule("poolQuarterCost");
        var eligible = victims.Where(f => (f.Id == 0 ? GovernanceCash : DipBalance(f.Name)) >= dues).ToArray();
        if (eligible.Length < 2 || target.PoolStart < 0 && order.ResearchSponsor is int sponsor && !eligible.Any(member => member.Id == sponsor)) return;
        var paid = new List<CompetitorDiplomat>();
        foreach (var member in eligible) {
            float opening = DipBalance(member.Name);
            if (!DipExpense(member.Name, dues)) continue;
            double debit = (double)opening - DipBalance(member.Name);
            if (debit <= 0) continue;
            target.PoolPaid += debit;
            paid.Add(member);
        }
        if (paid.Count < 2) return;
        if (target.PoolStart < 0)
        {
            target.PoolStart = RivalQuarter;
            if (order.ResearchSponsor is > 0) Industry.InitiatedResearchAlliances.Add(order.ResearchSponsor.Value);
        }
        target.PoolSponsor ??= order.ResearchSponsor;
        target.PoolMembers ??= paid.Select(member => member.Id).ToArray();
        if (paid.Any(member => member.Id == 0) && !target.PoolMembers.Contains(0)) target.PoolMembers = target.PoolMembers.Append(0).ToArray();
        target.PoolProgress++;
        target.PoolLastPaidQuarter = RivalQuarter;
        double best=paid.Select(a=>MarketRivals.Firms.Find(f=>f.Name==a.Name)?.Sdk??IndustryTech.SdkEase).Max();
        foreach(var member in paid) {
            if(MarketRivals.Firms.Find(f=>f.Name==member.Name) is {} firm) firm.Sdk+=Math.Max(0,best-firm.Sdk)*DipRule("poolResearchShare");
            else if(member.Id==0) IndustryTech.CompilerMaturity=Math.Min(100,IndustryTech.CompilerMaturity+Math.Max(0,best-IndustryTech.SdkEase)*100*DipRule("poolResearchShare"));
            foreach(var ally in paid.Where(a=>a.Id>member.Id)) SignDiplomacyLicense(member.Name,ally.Name,GameMonth+3);
        }
        var signers = B11AllianceTerms.B11PaidPoolMembers(paid.Select(member => member.Id), target.B11PlayerNonSolicitationConsent);
        target.B11PaidNonSolicitationMembers = signers;
        target.PoolNonSolicitationUntil = signers.Length >= 2 ? GameMonth + 3 : 0;
        if(target.PoolProgress>=(int)DipRule("poolQuarters")) {
            target.PoolClosed=RivalQuarter;target.OpenAccess=true;
            if(name==RivalPlayer) {Empire.LockIn*=1-DipRule("reliefLockIn"); Empire.InjunctionBar=true;}
            Empire.Note(GameMonth,EmpireSeverity.Chronicle,"open_pool",name,target.PoolPaid);
        }
    }
}
