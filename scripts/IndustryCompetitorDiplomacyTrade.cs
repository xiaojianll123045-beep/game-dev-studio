using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public partial class GameManager
{
    private double DiplomacyAsk(AIStudio seller,AIStudio.AIGameRelease work,IndustryStudioPlatform chosen,IndustryStudioPlatform[] platforms,bool timed) {
        string buyer=chosen.ProductId>0 ? RivalPlayer : chosen.Maker;
        double demand=Math.Max(0,work.Sales), reach=platforms.Sum(p=>(double)Math.Max(0,p.Installed));
        double total=Math.Max(demand,reach); if(total==0) return 0;
        // Allocate one forecast across installed machines and the residual general PC market.
        double foregone=demand*Math.Max(0,total-reach)/total*20;
        foreach(var p in platforms) if(p!=chosen) foregone+=demand*p.Installed/total*20*(1-p.Fee);
        double trust=DipPair(buyer,seller.Name)?.Trust??0;
        return Math.Ceiling(foregone*(timed?DipRule("timedWeight"):1)*(1+DipRule("exclusiveRisk")*(1-trust)));
    }
    private bool DipOpenAccess(string name) => HasIndustryCampaign && Array.Exists(Diplomacy.Actors,a=>a?.Name==name && a.OpenAccess);
    private double DipVote(string sponsor,string partner) {
        double trust=DipPair(sponsor,partner)?.Trust??0;
        double installed=sponsor==RivalPlayer ? Hardware.Products.Sum(p=>(double)p.PlayerUnits) : MarketRivals.Firms.Find(f=>f.Name==sponsor)?.ShippedModels.Values.Sum(m=>(double)m.Players)??0;
        double reach=installed/Math.Max(1,installed+Math.Max(0,RivalStudio(partner)?.Fans??0));
        double switching=DipPair(sponsor,partner) is {} r ? DipBuyer(partner,sponsor,r).Dependency : 0;
        return DipRule("voteTrust")*trust+DipRule("voteInstalled")*(reach+switching-1);
    }
    private void RecordDiplomacyTerms(string subject) {
        foreach(var actor in Diplomacy.Actors) {
            if(actor==null || actor.Id==0) continue;
            if(DipPair(RivalPlayer,actor.Name) is not {} r) continue;
            if(r.UpperBuys.Dependency>0 || r.UpperBuys.QuarterDue>0 || subject=="frand" && r.Pacts(GameMonth).HasFlag(CompetitorPact.CrossLicense))
                DipBreach(RivalPlayer,actor.Name);
        }
    }
    internal float DiplomacyEnginePrice(AIStudio buyer,float fee) => HasIndustryCampaign ? (float)(fee*DipRate(buyer.Name)):fee;
    internal void DiplomacyEnginePayment(AIStudio buyer,float paid) => DipSupply(buyer.Name,RivalPlayer,paid,paid,buyer.License?.Royalty??0,HasIndustryCampaign && DipRate(buyer.Name)<1);
    internal bool DiplomacyEngineReplaced(AIStudio buyer) => DipReplaced(buyer.Name,RivalPlayer);
    private double DipRate(string buyer) => DipPair(buyer,RivalPlayer)?.DiscountUntil>GameMonth ? 1-DipRule("stableDiscount") : 1;
    private bool CanHireOutsideDefense(string plaintiff, CompetitorRelation relation) =>
        !Empire.Has(EmpireKind.Legal) && !DipNpe(plaintiff) && relation.Plaintiff == plaintiff &&
        relation.CaseUntil > GameMonth && Empire.OutsideDefenseUntil.GetValueOrDefault(plaintiff) != relation.CaseUntil;

    private bool HireOutsideDefense(string plaintiff)
    {
        var relation = DipPair(plaintiff, RivalPlayer);
        if (relation == null || !CanHireOutsideDefense(plaintiff, relation)) return false;
        double fee = Empire.OutsideDefenseFee(EmpireContext());
        if (!DipExpense(RivalPlayer, (float)fee, "software")) return false;
        Empire.OutsideDefenseUntil[plaintiff] = relation.CaseUntil;
        if (!relation.Counter && relation.Win &&
            EmpireState.Draw(MarketRivals.Seed, relation.CaseUntil, CompetitorCompanyId(plaintiff)) < EmpireLegalRules.Patent.OutsideWinProbability)
            relation.Win = false;
        return true;
    }

    private static readonly Lazy<float> SupplyRenewalMonthlyFee = new(() => System.Text.Json.JsonSerializer.Deserialize<float>(
        FileAccess.GetFileAsString("res://scripts/world_economy/supply_renewal_fee.json")));

    private void RenewSupplyDiscounts()
    {
        if (Industry?.Diplomacy is not {} diplomacy) return;
        foreach (int id in diplomacy.Peers(0)) {
            if (diplomacy.PairById(0,id) is { RenewDiscount: true, DiscountUntil: > 0 } relation &&
                relation.DiscountUntil == GameMonth && diplomacy.Company(id) is {} customer && RivalStudio(customer.Name) is {} studio &&
                CanOfferRivalTechnology(studio)) DipDiscount(customer.Name, renewal: true);
        }
    }
    private bool DipDiscount(string buyer) => DipDiscount(buyer, renewal: false);

    private bool DipDiscount(string buyer, bool renewal) {
        if(DipPair(buyer,RivalPlayer) is not {} r || r.DiscountUntil>GameMonth || r.UpperBuys.Replaced || r.UpperBuys.Dependency<=0) return false;
        if (renewal) {
            float fee = SupplyRenewalMonthlyFee.Value;
            if (fee <= 0 || GovernanceCash < fee || !_res.SpendMoney(fee, "software", buyer, "cashbook.tx.software_service")) return false;
        }
        r.DiscountUntil = GameMonth + (int)DipRule("supplyMonths");
        return true;
    }
    private bool AvailableDiplomacyFoundry(CompetitorLegalCompany company) => company is { Id: > 0 } &&
        CompetitorOperatesDepartment(company.Id, EmpireKind.Fab) && RivalStudio(company.Name) != null && !DipReplaced(RivalPlayer, company.Name);
    private string NewDiplomacyFoundry() => Industry.Population.Active.Where(AvailableDiplomacyFoundry).OrderBy(c => c.Id).FirstOrDefault()?.Name ?? "";
    private double PayableFoundryAmount(string seller,double bill) => RivalStudio(seller) is {} studio ? FrontierPatentPayment(_res.Money,studio.Money,bill) : bill;
    private void DipFoundrySigned(string seller,double deposit) {
        Diplomacy.Foundry=seller; if(seller.Length==0) return;
        DipPact(RivalPlayer,seller,CompetitorPact.TakeOrPay,Engineering.ContractEnd);
        DipFoundryReceipt(deposit);var r=DipPair(RivalPlayer,seller,true);if(r!=null) { r.ContractBuyer=RivalPlayer;r.Invoice=Engineering.ContractUnit*LegacyPlayerBookedUnits; }
    }
    private bool PayFoundryDelivery(double bill,string product) {
        string supplier=Diplomacy.Foundry;
        if (_res.Money < bill) return false;
        if (supplier.Length > 0 && (!AvailableDiplomacyFoundry(PopulationCompany(supplier)) ||
            IndustryRivalFactoryAvailability(FindRivalFirm(supplier)) == 0)) {
            DipSupply(RivalPlayer, supplier, bill, 0, 0, undelivered: bill);
            RecordFoundryDeliveryClaim(RivalPlayer, supplier, $"foundry/{Engineering.ContractStart}/{product}", bill);
            return false;
        }
        double paid=PayableFoundryAmount(supplier,bill);
        if(paid<=0 || !HardwareSpend(paid,"production",product)) return false;
        DipFoundryReceipt(paid, delivered: true);return true;
    }
    private void DipFoundryReceipt(double paid, bool delivered = false) {
        string seller=Diplomacy.Foundry;
        if(paid<=0 || seller.Length==0 || RivalStudio(seller) is not {} studio) return;
        ReceiveStudioRevenue(studio,(float)paid, StudioCashKind.Contract, RivalPlayer, enjoinable: delivered);DipSupply(RivalPlayer,seller,paid,paid,0);
    }
    private void CompleteDiplomacySubstitution(string buyer, string seller, CompetitorRelation relation)
    {
        var side = DipBuyer(buyer, seller, relation);
        if (side.Replaced) return;
        side.Replaced = true;
        side.Dependency = 0;
        if (seller == RivalPlayer) {
            if (RivalStudio(buyer) is {} studio) {
                studio.HasPlayerEngine = false;
                studio.License = null;
            }
            Empire.HostingOrders.RemoveAll(order => order.Tenant == buyer);
            if (Engineering.DesignWinBuyer == buyer) EndEngineeringDesignWin();
        }
        if (relation.ContractBuyer != buyer) return;
        if (buyer == RivalPlayer && Diplomacy.Foundry == seller && Engineering.ContractEnd > GameMonth) {
            // A substitute ends new orders. The original take-or-pay minimum remains payable.
            EndDiplomacyFoundryContract(relation);
        } else {
            relation.ContractBuyer = "";
            relation.End(CompetitorPact.TakeOrPay, GameMonth);
        }
    }

    private void EndDiplomacyFoundryContract(CompetitorRelation relation)
    {
        int months = Math.Max(0, Engineering.ContractEnd - Math.Max(GameMonth + 1, Engineering.ContractStart));
        Engineering.ContractArrears += months * relation.Invoice *
            (HardwareEngineeringBalance.Get("unusedCharge") - HardwareEngineeringBalance.Get("contractDeposit"));
        Engineering.ContractEnd = GameMonth;
        Engineering.ContractStart = Math.Min(GameMonth, Engineering.ContractStart);
        relation.End(CompetitorPact.TakeOrPay, GameMonth);
        relation.ContractBuyer = "";
    }

    private bool BreakDiplomacyContract(string other) {
        var r=DipPair(RivalPlayer,other);if(r==null) return false;
        if(r.ContractBuyer!=RivalPlayer || Diplomacy.Foundry!=other || Engineering.ContractEnd<=GameMonth) return false;
        EndDiplomacyFoundryContract(r);
        double paid=Math.Min(Engineering.ContractArrears,Math.Max(0,_res.Money));
        paid=PayableFoundryAmount(other,paid);
        if(paid>0 && HardwareSpend(paid,"production")) {Engineering.ContractArrears-=paid;DipFoundryReceipt(paid);}
        DipBreach(RivalPlayer,other);return true;
    }
    private void CloseDiplomacyContract(string a,string b,CompetitorRelation r) {
        if(r.KnightLoan>0 && r.LoanDue<=GameMonth) {
            string lender=r.Borrower==a?b:a;r.KnightLoan-=DipTransfer(r.Borrower,lender,r.KnightLoan,"corporate_investment","corporate_recovery");
        }
        if(a==RivalPlayer && Empire.Licenses.TryGetValue(b,out int until) && until>GameMonth) r.Sign(CompetitorPact.CrossLicense,until);
        if(a==RivalPlayer && r.ContractBuyer==RivalPlayer && Engineering.ContractEnd<=GameMonth) r.ContractBuyer="";
    }
    private static string DiplomacyPactNames(CompetitorPact pacts)
    {
        var names = new List<string>();
        if (pacts.HasFlag(CompetitorPact.CrossLicense)) names.Add(Loc.Tr("industry.competition.pact.cross_license"));
        if (pacts.HasFlag(CompetitorPact.TakeOrPay)) names.Add(Loc.Tr("industry.competition.pact.take_or_pay"));
        if (pacts.HasFlag(CompetitorPact.DesignWin)) names.Add(Loc.Tr("industry.competition.pact.design_win"));
        if (pacts.HasFlag(CompetitorPact.SecondSource)) names.Add(Loc.Tr("industry.competition.pact.second_source"));
        if (pacts.HasFlag(CompetitorPact.Exclusive)) names.Add(Loc.Tr("industry.competition.pact.exclusive"));
        return string.Join(" · ", names);
    }

    private string _diplomacyCompanyName;

    internal void BuildCompetitorDiplomacy(VBoxContainer body)
    {
        var data = Industry.Diplomacy;
        if (data?.Actors[0] is not {} player) return;
        var actors = data.Actors.Where(a => a is { Id: > 0 }).ToArray();
        if (actors.Length == 0) return;
        var card = WorkspaceUi.Card(body);
        RegisterLesson(card, "diplomacy", "tut.window.diplomacy");
        WorkspaceUi.Heading(card, Loc.UiText("商业外交", "Business diplomacy"));
        var list = new OptionButton { Name = "DiplomacyCompany" };
        card.AddChild(list);
        foreach (var actor in actors) list.AddItem(actor.Name);
        var panel = WorkspaceUi.Stack(6);
        card.AddChild(panel);
        void Draw(int index)
        {
            WorkspaceUi.Clear(panel);
            var a = actors[index];
            _diplomacyCompanyName = a.Name;
            // Missing bilateral history displays neutral values until the first business event.
            var r = data.Pair(0, data.Slot(a.Name)) ?? new CompetitorRelation();
            var pacts = r.Pacts(GameMonth);
            void Line(string text) => panel.AddChild(WorkspaceUi.Text(text));
            void Act(string text, Func<bool> action, bool enabled = true) => RivalButton(panel, text, () => { action(); Draw(index); }, enabled);

            Line(Loc.TrF("industry.competition.trust", r.Trust, r.LowerBuys.Threat, r.UpperBuys.Threat));
            Line(Loc.TrF("industry.competition.dependence", r.LowerBuys.Dependency, r.UpperBuys.Dependency));
            if (r.UpperBuys.Replaced) Line(Loc.UiText("客户已完成自研替代", "Customer has replaced our supply"));
            if (Empire.Cases.Find(c => c.Target == a.Name) is {} filed)
                Line(Loc.TrF(filed.Mad ? "industry.competition.countersuit" : "industry.competition.suit", filed.Bond, filed.Due));
            if (r.CaseUntil > 0)
                Line(Loc.TrF("industry.competition.plaintiff", r.Plaintiff == RivalPlayer ? StudioShares.PlayerLabel(Founder) : r.Plaintiff, r.Bond));
            if (CanHireOutsideDefense(a.Name, r)) {
                double fee = Empire.OutsideDefenseFee(EmpireContext());
                Act(Loc.TrF("world_economy.legal.outside_defense", fee), () => HireOutsideDefense(a.Name), GovernanceCash >= fee);
            }
            if (a.PoolStart >= 0) Line(Loc.TrF("industry.competition.pool", a.PoolProgress, a.PoolPaid));
            if (player.PoolStart >= 0) Line(Loc.TrF("industry.competition.target_pool", player.PoolProgress, player.PoolPaid));
            if (r.Plaintiff == a.Name && DipNpe(a.Name)) {
                double offer = Math.Ceiling(r.Damages * DipRule("settlementShare"));
                Act(Loc.TrF("industry.competition.settle", offer), () => SettleDiplomacyClaim(a.Name), GovernanceCash >= offer);
            }
            if (r.ComplaintUntil > GameMonth) Line(Loc.UiText("反垄断联合申诉审理中", "Joint antitrust complaint pending"));
            if (pacts != CompetitorPact.None) Line(Loc.TrF("industry.competition.agreements", DiplomacyPactNames(pacts)));
            Act(Loc.UiText("向客户提供长期折扣", "Offer a long-term supply discount"), () => DipDiscount(a.Name),
                r.UpperBuys.Dependency > 0 && !r.UpperBuys.Replaced && r.DiscountUntil <= GameMonth);
            if (r.DiscountUntil > GameMonth) {
                Line(Loc.TrF("world_economy.contract.supply_renewal_quote", r.DiscountUntil, (int)DipRule("supplyMonths"), SupplyRenewalMonthlyFee.Value));
                AddContractAutoRenew(panel, r.RenewDiscount, enabled => r.RenewDiscount = enabled);
            }
            if (PopulationCompany(a.Name) is {} foundryCompany && AvailableDiplomacyFoundry(foundryCompany)) {
                string area = (foundryCompany.RegisteredOffice ?? ResolveCompanyOffice(foundryCompany)).Region;
                var vendors = RegionalFoundries().Where(f => f.Region == area).ToArray();
                foreach (var product in Hardware.Products.Where(p => !p.Retired))
                    DrawFoundryCommitmentOffer(panel,product,vendors,()=>Draw(index),a.Name);
            }
            if (r.ContractBuyer == RivalPlayer) Act(Loc.UiText("解除长约并结算余款", "Terminate supply contract and settle minimum"), () => BreakDiplomacyContract(a.Name));
            Act(Loc.UiText("专利起诉", "File patent suit"), () => FileDiplomacySuit(RivalPlayer, a.Name, false, true),
                PreviewTechnologyPatentSuit(a.Name, false, null).Reason == null);
            if (a.AbuseUntil > GameMonth || a.DominantQuarters >= 2)
                Act(Loc.UiText("参加联合申诉和开放池", "Join complaint and open-pool funding"), () => { a.JoinedPool = true; return true; }, !a.JoinedPool);
            var offers = new[] { DistributionRights.Timed, DistributionRights.Exclusive }
                .SelectMany(rights => DistributionSignings(rights).Where(offer => offer.Studio == a.Name)
                    .Select(offer => (Rights: rights, Offer: offer)));
            foreach (var platform in offers.GroupBy(entry => entry.Offer.Platform.ProductId)) {
                Line(platform.First().Offer.Platform.Name);
                foreach (var (rights, offer) in platform.OrderBy(entry => entry.Offer.Launch).ThenBy(entry => entry.Offer.Key, StringComparer.Ordinal)) {
                    string caption = rights == DistributionRights.Timed ? "industry.competition.timed_exclusive" : "industry.competition.permanent_exclusive";
                    Act(Loc.TrF(caption, offer.Title, offer.Cost),
                        () => SignDistributionTitle(offer.Key, offer.Platform.ProductId, rights), GovernanceCash >= offer.Cost);
                }
            }
        }
        list.ItemSelected += i => Draw((int)i);
        int selected = Math.Max(0, Array.FindIndex(actors, actor => actor.Name == _diplomacyCompanyName));
        list.Select(selected);
        Draw(selected);
    }
}
