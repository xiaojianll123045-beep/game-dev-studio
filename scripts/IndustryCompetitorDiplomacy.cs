using System;
using System.Text.Json;
public partial class IndustryCampaignData { public CompetitorDiplomacyData Diplomacy { get; set; } = new(); }
public partial class GameManager
{
    private CompetitorDiplomacyData Diplomacy => Industry.Diplomacy ??= new();
    private static readonly Lazy<System.Collections.Generic.Dictionary<string,double>> DipRules = new(()=>IndustryCompetitorSpec.Section("diplomacy").Deserialize<System.Collections.Generic.Dictionary<string,double>>());
    private static double DipRule(string key) => DipRules.Value[key];
    private CompetitorRelation DipPair(string a,string b,bool create=false) => Diplomacy.PairById(Diplomacy.CompanyId(a),Diplomacy.CompanyId(b),create);
    private CompetitorSupplySide DipBuyer(string buyer,string seller,CompetitorRelation relation) =>
        Diplomacy.CompanyId(buyer)<Diplomacy.CompanyId(seller) ? relation.LowerBuys : relation.UpperBuys;
    private void DipTrust(CompetitorRelation relation,double amount) => relation.Trust=Math.Clamp(relation.Trust+amount,-1,1);
    private void DipDelivered(string a,string b) { if(HasIndustryCampaign && DipPair(a,b,true) is {} r) DipTrust(r,DipRule("trustDelivery")); }
    private void DipPact(string a,string b,CompetitorPact pact,int end) { if(HasIndustryCampaign && end>GameMonth && DipPair(a,b,true) is {} r) r.Sign(pact,end); }
    private float DipBalance(string who) => who==RivalPlayer ? _res.Money : RivalStudio(who)?.Money ?? 0;
    private bool DipExpense(string who,float amount,string category="software", string recipient=null, StudioCashKind kind=StudioCashKind.Expense) {
        if(amount<=0 || !float.IsFinite(amount) || DipBalance(who)<amount) return false;
        if(who==RivalPlayer) return PayDivisionCash(amount,category);
        RivalStudio(who).PostCash(-amount, kind, recipient ?? category); return true;
    }
    private void DipIncome(string who,float amount,string category, string source = "court-escrow", bool operating = true) {
        if (who == RivalPlayer) ReceiveDivisionCash(amount, category, 0, operating ? 1 : 0);
        else if (RivalStudio(who) is {} studio) {
            var kind = category == "loan" ? StudioCashKind.Loan : category == "corporate_recovery" ? StudioCashKind.Principal : StudioCashKind.Contract;
            ReceiveStudioRevenue(studio, amount, kind, source,
                category is "loan" or "corporate_recovery" ? 0 : amount, operating: operating);
        }
    }
    private float DipTransfer(string from,string to,double due,string debit="software",string credit="software", bool operating = true) {
        if(from==to || (to!=RivalPlayer && RivalStudio(to)==null)) return 0;
        float amount=FrontierPatentPayment(DipBalance(from),DipBalance(to),due);
        return PostDiplomacyTransfer(from, to, amount, debit, credit, operating) ? amount : 0;
    }

    private bool PostDiplomacyTransfer(string from, string to, float amount, string debit, string credit, bool operating = true)
    {
        var paymentKind = credit == "loan" ? StudioCashKind.Investment : credit == "corporate_recovery" ? StudioCashKind.Principal : StudioCashKind.Contract;
        if (from == to || to != RivalPlayer && RivalStudio(to) == null || !DipExpense(from, amount, debit, to, paymentKind)) return false;
        DipIncome(to, amount, credit, from, operating);
        MarkDmFirmTransfer(from, to);
        return true;
    }
}
