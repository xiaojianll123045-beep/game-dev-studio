using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    // Capture only at decision time. The selectors below receive values and do not retain campaign objects.
    private readonly record struct DiplomacyDecisionTime(int Month, int Quarter, bool Staggered)
    {
        public bool Reviews(int id) => !Staggered || id % 3 == Month % 3;
    }

    private readonly record struct DiplomacyCoalitionTarget(int Id, int Dominance, int PoolClosed, int PoolStart, int AbuseUntil);
    private readonly record struct DiplomacyCoalitionPeer(int Id, bool Major, double Cash,
        double Trust, double Pain, bool Replaced, double Threat, int ComplaintUntil);
    private readonly record struct DiplomacyCoalitionRules(double PoolCost, double ComplaintCost, double Threat, bool Antitrust);

    private List<CompetitorCoalitionOrder> CaptureDiplomacyCoalitions(DiplomacyDecisionTime time)
    {
        var diplomacy = Diplomacy;
        var majors = ActiveDiplomacyMajors();
        var rules = new DiplomacyCoalitionRules(DipRule("poolQuarterCost"), DipRule("complaintCost"),
            DipRule("threatThreshold"), !UsesUnifiedPressureAntitrust && IndustryEndlessRuleEnabled("antitrust"));
        var orders = new List<CompetitorCoalitionOrder>();
        List<DiplomacyCoalitionPeer> peers = null;
        foreach (var actor in diplomacy.Actors) {
            if (!time.Reviews(actor.Id)) continue;
            var target = new DiplomacyCoalitionTarget(actor.Id, actor.DominantQuarters, actor.PoolClosed, actor.PoolStart, actor.AbuseUntil);
            if (!CanFormDiplomacyCoalition(target, time.Month)) continue;
            (peers ??= new()).Clear();
            foreach (int id in diplomacy.Peers(actor.Id)) {
                bool major = majors.Contains(id);
                if ((!major && !RuntimeFeeCoalitionVictim(actor.Id, id)) ||
                    diplomacy.Company(id) is not {} peer || diplomacy.PairById(id, actor.Id) is not {} relation ||
                    (peer.Name == RivalPlayer && !actor.JoinedPool)) continue;
                var side = DipBuyer(peer.Name, actor.Name, relation);
                double cash = DiplomacyCoalitionPeerCash(actor.Name, peer.Name);
                peers.Add(new(id, major, cash,
                    relation.Trust, side.Pain, side.Replaced, side.Threat, relation.ComplaintUntil));
            }
            var proposals = DecideDiplomacyCoalition(target, peers, rules, time.Month);
            var order = PlanResearchAlliance(actor, peers.ToArray(), proposals, time.Month);
            if (order.Complaints.Length > 0 || order.Victims.Length > 0 || order.EndResearchAlliance) orders.Add(order);
        }
        return orders;
    }

    private double DiplomacyCoalitionPeerCash(string observer, string peer) =>
        ObserveCompetitorIntelligence(observer, peer)?.EstimatedCash ?? IntelConfig.Value.PrivatePrior;

    private static bool CanFormDiplomacyCoalition(DiplomacyCoalitionTarget target, int month) =>
        !(target.PoolClosed >= 0 && target.Dominance < 2 || target.AbuseUntil <= month && target.PoolStart < 0 && target.Dominance < 2);

    private static CompetitorCoalitionOrder DecideDiplomacyCoalition(DiplomacyCoalitionTarget target,
        List<DiplomacyCoalitionPeer> peers, DiplomacyCoalitionRules rules, int month)
    {
        if (peers.Count < 2) return null;
        bool canFile = target.Dominance >= 2 && rules.Antitrust;
        bool canPool = target.PoolClosed < 0 && (target.PoolStart >= 0 || target.AbuseUntil > month);
        List<int> complaints = null, victims = null;
        foreach (var peer in peers) {
            if (canPool && (peer.Trust < 0 || peer.Pain > 0 || peer.Replaced) && peer.Cash >= rules.PoolCost)
                (victims ??= new()).Add(peer.Id);
            if (canFile && peer.Major && peer.Threat >= rules.Threat && peer.ComplaintUntil <= month && peer.Cash >= rules.ComplaintCost)
                (complaints ??= new()).Add(peer.Id);
        }
        if (complaints is not { Count: >= 2 } && victims is not { Count: >= 2 }) return null;
        return new(target.Id, complaints is { Count: >= 2 } ? complaints.ToArray() : Array.Empty<int>(),
            victims is { Count: >= 2 } ? victims.ToArray() : Array.Empty<int>());
    }

    private readonly record struct DiplomacySuitCandidate(int Id, DiplomacySuitQuote DamagesOnly, DiplomacySuitQuote? Injunction);
    private readonly record struct DiplomacySuitRules(double ProfitThreshold, double ThreatThreshold);

    private List<CompetitorSuitOrder> CaptureDiplomacySuits(DiplomacyDecisionTime time)
    {
        var diplomacy = Diplomacy;
        var rules = new DiplomacySuitRules(DipRule("suitThreshold"), DipRule("threatThreshold"));
        var orders = new List<CompetitorSuitOrder>();
        List<DiplomacySuitCandidate> candidates = null;
        foreach (var actor in diplomacy.Actors) {
            if (actor.Id == 0 || !time.Reviews(actor.Id) || !CanExecuteDiplomacyOrder(actor.Id)) continue;
            bool npe = DipNpe(actor.Name);
            if (!npe && BoardFor(actor.Id)?.Dna[3] is not >= .65) continue;
            (candidates ??= new()).Clear();
            var self = DipOpponent(actor.Name);
            var law = DiplomacyLegalPolicy(actor.Name);
            bool canSeekInjunction = CanSeekDiplomacyInjunction(actor);
            double cash = DipBalance(actor.Name);
            foreach (int id in diplomacy.Peers(actor.Id)) {
                if (diplomacy.Company(id) is not {} other || !CanExecuteDiplomacyOrder(id) ||
                    diplomacy.PairById(actor.Id, id) is not {} relation || relation.CaseUntil > 0 || relation.NextSuitMonth > time.Month ||
                    BroadPatentStandstill(actor.Name, other.Name) ||
                    npe && !NamedNpeClaimEligible(actor.Id, other, time.Quarter)) continue;
                var victim = EstimateDiplomacyOpponent(actor.Name, other.Name);
                DiplomacySuitQuote? injunction = null;
                if (canSeekInjunction && victim.EnjoinableRevenue > 0 && DipBuyer(actor.Name, other.Name, relation).Threat >= rules.ThreatThreshold)
                    injunction = DipSuitQuote(self, victim, true, law);
                // A profitable, affordable injunction takes precedence for this defendant, even over a larger damages-only quote.
                var damagesOnly = ShouldSeekDiplomacyInjunction(injunction, cash, rules) ? default : DipSuitQuote(self, victim, false, law);
                candidates.Add(new(id, damagesOnly, injunction));
            }
            if (DecideDiplomacySuit(actor.Id, cash, candidates, rules) is {} order) orders.Add(order);
        }
        return orders;
    }

    private static bool ShouldSeekDiplomacyInjunction(DiplomacySuitQuote? quote, double cash, DiplomacySuitRules rules) =>
        quote is {} terms && terms.Profit > rules.ProfitThreshold && cash >= terms.Bond + terms.FilingFee;

    private static CompetitorSuitOrder DecideDiplomacySuit(int plaintiff, double cash,
        List<DiplomacySuitCandidate> candidates, DiplomacySuitRules rules)
    {
        int target = -1;
        bool freeze = false;
        DiplomacySuitQuote best = new(rules.ProfitThreshold, false, 0, 0, 0);
        foreach (var candidate in candidates) {
            bool seek = ShouldSeekDiplomacyInjunction(candidate.Injunction, cash, rules);
            var quote = seek ? candidate.Injunction.GetValueOrDefault() : candidate.DamagesOnly;
            if (quote.Profit <= best.Profit || cash < quote.FilingFee + quote.Bond) continue;
            target = candidate.Id;
            freeze = seek;
            best = quote;
        }
        return target < 0 ? null : new(plaintiff, target, freeze) {
            Terms = best.Sign()
        };
    }

    private readonly record struct DiplomacyKnightLender(int Id, double Cash, double Threat, double ExistingLoan);
    private readonly record struct DiplomacyPlayerKnightBid(string Bidder, int BidUntil, double Bid, double Principal);

    private (CompetitorKnightOrder Order, string Bidder, int BidUntil) CaptureIndustryPlayerKnight(int month)
    {
        string bidder = Empire.Bidder;
        int until = Empire.BidUntil;
        if (!_devMgr.IsListed || until < month || string.IsNullOrEmpty(bidder) || HasOutstandingKnightLoan) return default;
        var bid = new DiplomacyPlayerKnightBid(bidder, until, Empire.BidPrice, Empire.KnightPrincipal(EmpireContext()));
        int lender = DecideDiplomacyKnight(CaptureDiplomacyKnightLenders(RivalPlayer, bid.Bidder), bid.Principal, DipRule("threatThreshold"));
        return lender < 0 ? default : (new(lender, bid.Principal, bid.Bid), bid.Bidder, bid.BidUntil);
    }

    private List<CompetitorRivalKnightOrder> CaptureIndustryRivalKnights(int month)
    {
        if (HasOutstandingKnightLoan) return null;
        List<CompetitorRivalKnightOrder> orders = null;
        foreach (var desk in Industry.Competitors.Firms) {
            if (desk.Project is not { Move: "acquire", Hostile: true, Legacy: false } bid || bid.Due != month + 1 ||
                RivalStudio(bid.Target) is not { IsListed: true } target || FindRivalFirm(desk.Name) is not {} buyer ||
                !IndependentRival(buyer) || FindRivalFirm(bid.Target) is not {} issuer || !CanBuyRival(issuer, desk.Name) ||
                RivalStudio(desk.Name) is not {} studio) continue;
            double wallet = CompetitorOperatingWallet(buyer, studio);
            if (!(bid.Bid <= wallet)) continue;
            double ask = RivalDealPrice(issuer, target, true, desk.Name);
            if (!TryPriceDiplomacyKnight(bid.Bid, ask, out double principal)) continue;
            int lender = DecideDiplomacyKnight(CaptureDiplomacyKnightLenders(target.Name, desk.Name), principal, DipRule("threatThreshold"));
            if (lender >= 0)
                (orders ??= new()).Add(new(month, CompetitorCompanyId(desk.Name), CompetitorCompanyId(target.Name),
                    bid.SignedMonth, bid.Bid, lender, principal));
        }
        return orders;
    }

    private static bool TryPriceDiplomacyKnight(double bid, double ask, out double principal)
    {
        // The takeover uses a float ask for cash settlement. Match that conversion before pricing the loan.
        principal = Math.Max(40000, (float)ask * .25);
        return bid >= ask;
    }

    private List<DiplomacyKnightLender> CaptureDiplomacyKnightLenders(string target, string bidder)
    {
        var diplomacy = Diplomacy;
        int bidderId = diplomacy.CompanyId(bidder);
        if (bidderId < 0) return null;
        int targetId = diplomacy.CompanyId(target);
        List<DiplomacyKnightLender> lenders = null;
        foreach (int id in diplomacy.Peers(bidderId)) {
            if (id == targetId || diplomacy.Company(id) is not {} actor || actor.Name == RivalPlayer ||
                !CanExecuteDiplomacyOrder(id) || diplomacy.PairById(id, bidderId) is not {} relation) continue;
            var side = DipBuyer(actor.Name, bidder, relation);
            (lenders ??= new()).Add(new(id, DipBalance(actor.Name), side.Threat, diplomacy.PairById(id, targetId)?.KnightLoan ?? 0));
        }
        return lenders;
    }

    private static int DecideDiplomacyKnight(List<DiplomacyKnightLender> lenders, double principal, double threatThreshold)
    {
        if (lenders == null) return -1;
        DiplomacyKnightLender? best = null;
        double threat = threatThreshold;
        foreach (var lender in lenders) {
            if (lender.Cash < principal || !(lender.Threat >= threat) ||
                (best is {} tied && lender.Threat == threat && lender.Id >= tied.Id)) continue;
            threat = lender.Threat;
            best = lender;
        }
        // A loan from the selected lender blocks the defense. The runner-up does not become the lender.
        return best is {} winner && !(winner.ExistingLoan > 0) ? winner.Id : -1;
    }

    private readonly record struct DiplomacySubstitutionRules(double Threshold, int MinQuarters, int MaxQuarters, int Seed, int Quarter);
    private readonly record struct DiplomacySubstitutionPair(int Buyer, int Supplier, string BuyerName, string SupplierName);

    private CompetitorSubstitutionOrder[] CaptureDiplomacySubstitutions(DiplomacyDecisionTime time)
    {
        var diplomacy = Diplomacy;
        var rules = new DiplomacySubstitutionRules(DipRule("substitutionThreshold"), (int)DipRule("researchQuartersMin"),
            (int)DipRule("researchQuartersMax"), MarketRivals.Seed, time.Quarter);
        List<CompetitorSubstitutionOrder> orders = null;
        void Capture(int buyer, int supplier, CompetitorSupplySide side) {
            if (!NeedsDiplomacySubstitution(side.Replaced, side.ResearchDue, side.Pain, rules.Threshold) || !time.Reviews(buyer) ||
                !CanExecuteDiplomacyOrder(buyer) || !CanExecuteDiplomacyOrder(supplier) ||
                diplomacy.Company(buyer) is not {} client || diplomacy.Company(supplier) is not {} vendor) return;
            (orders ??= new()).Add(DecideDiplomacySubstitution(new(buyer, supplier, client.Name, vendor.Name), rules));
        }
        foreach (var entry in diplomacy.OrderedPairs) {
            Capture(entry.Key.Lower, entry.Key.Upper, entry.Value.LowerBuys);
            Capture(entry.Key.Upper, entry.Key.Lower, entry.Value.UpperBuys);
        }
        return orders?.ToArray() ?? Array.Empty<CompetitorSubstitutionOrder>();
    }

    private static bool NeedsDiplomacySubstitution(bool replaced, int researchDue, double pain, double threshold) =>
        !replaced && researchDue == 0 && !(pain < threshold);

    private static CompetitorSubstitutionOrder DecideDiplomacySubstitution(DiplomacySubstitutionPair pair, DiplomacySubstitutionRules rules)
    {
        int duration = rules.MinQuarters + RivalDraw(rules.Seed, rules.Quarter, pair.BuyerName + "/substitute/" + pair.SupplierName,
            rules.MaxQuarters - rules.MinQuarters + 1);
        return new(pair.Buyer, pair.Supplier, duration);
    }
}
