#if DEBUG
using System;
using System.IO;
using System.Linq;
using Godot;

public partial class GameManager
{
    internal void CheckPaidTechnologyDeals(string output)
    {
        const string id = "genre_hor";
        static void Require(bool ok, string label) { if (!ok) throw new InvalidOperationException(label); }
        _tutorialMgr.SkipAll();
        _res.Money = 5_000_000;
        OnMonthEnd();
        var parties = _competitor.OperatingStudios.Where(CanOfferRivalTechnology).OrderBy(TechParty, StringComparer.Ordinal)
            .Where(s => CanPayTechnologyQuote(s, null, RivalTechnologyPrice(id))).Take(2).Select(s => s.Name).ToArray();
        Require(parties.Length == 2 && !WorldTechnology.IsAvailable(id), "two independent buyers and unopened title");
        string buyerKey = RivalTechCompany(parties[0]), sellerKey = RivalTechCompany(parties[1]);
        AIStudio Buyer() => _competitor.Studios.Single(s => s.Name == parties[0]);
        AIStudio Seller() => _competitor.Studios.Single(s => s.Name == parties[1]);
        string opening = Path.Combine(output, "opening.json");
        Require(SaveGame(opening), "opening save");
        float price = RivalTechnologyPrice(id);
        var terms = TechnologyTrade.Value;
        Require(price == (float)Math.Ceiling(terms.BaseLicenseFee + (double)terms.FeePerResearchManMonth * TechTreeData.AllTech[id].RequiredManMonths), "player price");
        void Invent() => WorldTechnology.Record(new(id, sellerKey, WorldTechEvidenceKind.Actual, "ai_research", GameMonth, "fixture/independent-research"));
        Invent();
        var offer = RivalTechnologyQuotes(Seller()).Single(q => q.TechId == id);
        float player = _res.Money, ai = Seller().Money;
        _victoryMgr.WagesDue = player - price + 1;
        Require(!BuyRivalTechnology(offer) && _res.Money == player && Seller().Money == ai, "player due has priority");
        _victoryMgr.WagesDue = 0;
        Require(!BuyRivalTechnology(offer with { Price = price - 1 }) && !BuyRivalTechnology(offer with { Month = GameMonth - 1 }), "reject altered or expired desk quotes");
        Require(BuyRivalTechnology(offer) && _res.Money == player - price && Seller().Money == ai + price && !BuyRivalTechnology(offer), "desk cash and duplicate");
        var bought = Industry.TechnologyLicenses.Single(c => c.TechId == id);
        Require(_res.Cashbook.Last().Amount == -price && WorldTechnology.ToSave().Evidence.Contains(PaidTechnologyLicenseEvidence(bought)) && !SetTechnologyListing(id, true), "desk receipt and sublicense refusal");
        GD.Print($"TECH_DEALS_TRANSFER {bought.Seller} {bought.Buyer} {price} {bought.Month} {LicenseReceiptId(bought)}");

        foreach (bool fromPlayer in new[] { true, false }) {
            Require(LoadGame(opening), "reload opening");
            if (fromPlayer) Require(ModAPI.TryUnlockTech(id), "player technology origin"); else Invent();
            var origin = WorldTechnology.FirstEvidence(id);
            if (fromPlayer) Require(SetTechnologyListing(id, true), "player consent to sell");
            PlanTechnologyCatchUpOrders();
            Require(Industry.TechnologyOrders?.Any(o => o.Quote.Buyer == buyerKey && o.Quote.TechId == id) != true, "no purchase without relevant work");
            var customer = Buyer();
            var title = new AIStudio.AIGameRelease { Name = "Paid license fixture", Genre = GameGenre.HOR, Theme = GameTheme.Modern,
                Sales = 40_000, Score = 70, EngineSlot = -1, ReleaseMonth = GameMonth + 8, WorkSerial = ++customer.LastWorkSerial };
            PayCompetitorTitle(customer, ref title, DesignBlueprint.Rules.ArtCost(DesignBlueprint.Rules.Starter));
            _competitor.UpcomingReleases.Add((customer, title, 8));
            OnMonthEnd();
            var signed = Industry.TechnologyOrders?.SingleOrDefault(o => o.Quote.Buyer == buyerKey && o.Quote.TechId == id);
            Require(signed != null && signed.Quote.Price == price && signed.Quote.Month == GameMonth && signed.Work == $"title/{title.WorkSerial}" &&
                signed.Quote.Seller == (fromPlayer ? PlayerTechCompany : sellerKey) && !WorldTechnology.HasAcquired(buyerKey, id), "ordinary monthly planner signed motivated order");
            string slot = Path.Combine(output, fromPlayer ? "player-sale.json" : "peer-sale.json");
            Require(SaveGame(slot), "save signed order");
            int signedMonth = GameMonth;
            float buyerCash = Buyer().Money;
            float SellerCash() => fromPlayer ? _res.Money : Seller().Money;
            float sellerCash = SellerCash();
            PlanTechnologyCatchUpOrders(); SettleTechnologyCatchUpOrders();
            Require(Buyer().Money == buyerCash && SellerCash() == sellerCash && Industry.TechnologyOrders.Count(o => o.Quote.Buyer == buyerKey) == 1, "same month is queue only");
            void Restore() => Require(LoadGame(slot) && Industry.TechnologyOrders.Contains(signed), "signed order survives production reload");
            void Rejected(string why, int gap = 1) {
                float before = Buyer().Money, other = SellerCash(); GameMonth += gap;
                SettleTechnologyCatchUpOrders();
                Require(Buyer().Money == before && SellerCash() == other && !Industry.TechnologyLicenses.Any(c => c.Buyer == buyerKey && c.TechId == id) &&
                    !WorldTechnology.HasAcquired(buyerKey, id) && Industry.TechnologyOrders?.Contains(signed) != true, why);
                Restore();
            }
            Restore();
            Buyer().PostCash(price - Buyer().Money, StudioCashKind.Expense, "fixture/reserve");
            Rejected("reserved AI funds");
            Buyer().IsAcquired = true; Rejected("buyer controlled");
            if (fromPlayer) { SetTechnologyListing(id, false); Rejected("withdrawn listing"); }
            else { Seller().IsAcquired = true; Rejected("seller controlled"); }
            Rejected("missed month expires", 2);
            _competitor.UpcomingReleases.RemoveAll(x => x.studio == Buyer() && x.game.WorkSerial == title.WorkSerial);
            Rejected("canceled underlying title");
            GameMonth++;
            SettleTechnologyCatchUpOrders(); SettleTechnologyCatchUpOrders();
            var settled = Industry.TechnologyLicenses.Single(c => c.TechId == id && c.Buyer == buyerKey);
            Require(Buyer().Money == buyerCash - price && SellerCash() == sellerCash + price && settled.Paid == price &&
                !TechnologyQuotes(Buyer(), Seller()).Any(q => q.TechId == id), "exact two-sided transfer, single acquisition, no sublicense");
            Restore();
            KernelAfterFinanceProbe = () => throw new InvalidOperationException("license fault");
            try { OnMonthEnd(); throw new InvalidOperationException("fault did not run"); }
            catch (InvalidOperationException e) when (e.Message == "license fault") { }
            finally { KernelAfterFinanceProbe = null; }
            Require(GameMonth == signedMonth && Buyer().Money == buyerCash && SellerCash() == sellerCash && Industry.TechnologyOrders.Contains(signed) &&
                !WorldTechnology.HasAcquired(buyerKey, id), "monthly rollback restores both wallets, order and rights");
            OnMonthEnd();
            Require(GameMonth == signedMonth + 1 && Industry.TechnologyLicenses.Count(c => c == settled) == 1 &&
                WorldTechnology.FirstEvidence(id) == origin && WorldTechnology.ToSave().Evidence.Contains(PaidTechnologyLicenseEvidence(settled)), "normal month retry delivers matching receipt and preserves origin");
            string closed = Path.Combine(output, fromPlayer ? "player-closed.json" : "peer-closed.json");
            Require(SaveGame(closed) && LoadGame(closed) && Industry.TechnologyLicenses.Contains(settled), "settled slot validates");
            GD.Print($"TECH_DEALS_TRANSFER {settled.Seller} {settled.Buyer} {price} {settled.Month} {LicenseReceiptId(settled)} {signed.Work}");
        }
    }
}
#endif
