using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    private bool DipNpe(string who) => PopulationCompany(who) is {} c && BoardFor(c.Id)?.Species == CompetitorSpecies.PURE_IP_NPE;
    private double ActualDiplomacyPatents(string who)
    {
        if (who == RivalPlayer) return Empire.Patents;
        if (DipNpe(who)) return .78;
        var firm = FindRivalFirm(who);
        return Math.Clamp(.10 + .05 * (firm?.Stage ?? 0) + .32 * (firm?.Sdk ?? 0) +
            (firm?.Asset == "patent" ? .20 : 0), 0, 1);
    }

    private EmpireOpponent DipOpponent(string who)
    {
        string id = who == RivalPlayer ? IndustryEconomicHistory.Player :
            RivalStudio(who) is {} studio ? CompetitorAI.IndustryStudioId(studio) : null;
        var revenue = id == null ? default : EconomicHistory.PatentRevenue(id, GameMonth, IntelConfig.Value.QuarterMonths);
        return new(who, ActualDiplomacyPatents(who), revenue.Exposure, revenue.Total, DipNpe(who)) {
            EnjoinableRevenue = revenue.CoveredReceipts
        };
    }

    private EmpireOpponent EstimateDiplomacyOpponent(string observer, string target)
    {
        var belief = ObserveCompetitorIntelligence(observer, target);
        var report = belief?.Accounts;
        var row = Intel.Find(CompetitorCompanyId(target));
        // A saved filing before revenue attribution only attests to its disclosed hardware segment.
        PatentRevenueWindow revenue;
        if (report?.PatentRevenue is {} disclosed) revenue = disclosed;
        else if (report != null) revenue = new(Math.Max(0, report.Revenue),
            report.Segments.Where(s => s.Division == "Hardware").Sum(s => Math.Max(0, s.Revenue)));
        else revenue = belief?.EstimatedPatentRevenue ?? default;
        int notices = row?.Signals.Count(s => s.Channel == "patent" && s.Available <= GameMonth &&
            (!s.Recipient.HasValue || s.Recipient == belief?.Observer)) ?? 0;
        double patents = Math.Clamp(.10 + .05 * notices + (string.IsNullOrEmpty(belief?.SuspectedRoute) ? 0 : .15), 0, 1);
        return new(target, patents, revenue.Exposure, revenue.Total, DipNpe(target)) {
            EnjoinableRevenue = revenue.CoveredReceipts, EstimatedCash = belief?.EstimatedCash
        };
    }

    internal static bool IsEnjoinableStudioTitle(IndustryPlatformTarget target) => target != null &&
        IndustryPatentLaw.PhysicalTitle(target.Platform, target.Specification != null && target.Specification.Medium != IndustryMedium.Digital);

    private bool CanSeekDiplomacyInjunction(CompetitorDiplomat actor) => !actor.OpenAccess &&
        PopulationById(actor.Id)?.Divisions.Find(d => d.Kind == EmpireKind.Legal)?.Staff >= IndustryPatentLaw.InjunctionStaff;

    private readonly record struct DiplomacySuitQuote(double Profit, bool Counter, double Probability, double Damages, double Bond,
        double FilingFee = 0, double CounterLethality = 0, TechnologyPatentClaim Claim = null)
    {
        internal CompetitorSuitTerms Sign() => new(Counter, Probability, Damages, Bond) { FilingFee = FilingFee, TechnologyClaim = Claim };
    }

    private static double PatentWinProbability(double plaintiff, double defendant) =>
        Math.Clamp(DipRule("winBase") + DipRule("winSlope") * (plaintiff - defendant), DipRule("winMin"), DipRule("winMax"));

    private EmpireLegalRules.Policy DiplomacyLegalPolicy(string company)
    {
        if (company == RivalPlayer)
            return EmpireLegalRules.For(IndustryYear, HomeRegion, Empire.Divisions.Sum(d => d.Staff) + _empMgr.Employees.Count);
        var studio = RivalStudio(company);
        return EmpireLegalRules.For(IndustryYear, studio == null ? null : StudioOfficeRegion(studio), studio?.EmployeeCount ?? 0);
    }

    private bool NamedNpeClaimEligible(int plaintiff, CompetitorDiplomat defendant, int quarter) =>
        EmpireState.Draw(MarketRivals.Seed ^ plaintiff, quarter, defendant.Id ^ 71) < DiplomacyLegalPolicy(defendant.Name).QuarterlyClaimProbability;

    private DiplomacySuitQuote DipSuitQuote(EmpireOpponent plaintiff, EmpireOpponent target, bool injunction,
        EmpireLegalRules.Policy? context = null) {
        var policy = context ?? DiplomacyLegalPolicy(plaintiff.Id);
        var claim = TechnologyPatentClaims(plaintiff.Id, target.Id, injunction).FirstOrDefault();
        if (claim == null) return new(double.NegativeInfinity, false, 0, 0, 0);
        double probability = claim.Probability;
        var covered = target with { WindowRevenue = claim.ProductRevenue, EnjoinableRevenue = claim.ProductRevenue };
        double threshold = DipRule("madThreshold");
        double counterLethality = IndustryPatentLaw.CounterLethality(plaintiff.Exposure, target.Patents);
        bool counter = IndustryPatentLaw.MutualDeterrence(plaintiff.Exposure, plaintiff.Patents, target, threshold);
        double estimatedCash = target.EstimatedCash ?? 0;
        double damages = Math.Min(Math.Max(0, estimatedCash), policy.Damages(covered, DipRule("damagesShare")));
        double bond = injunction ? IndustryPatentLaw.InjunctionBond(covered, DipRule("bondShare")) : 0;
        double filingFee = policy.FilingFee(false, counter, DipRule("filingCost"));
        double burn = filingFee + (counterLethality >= threshold ? DipRule("suitQuarters") * DipRule("burnQuarter") : 0);
        return new(probability * damages - (1 - probability) * bond - burn -
            (counter ? damages * DipRule("crossLicenseLoss") : 0), counter, probability, damages, bond, filingFee, counterLethality, claim);
    }
    private void SignDiplomacyLicense(string a,string b,int end) {
        DipPact(a,b,CompetitorPact.CrossLicense,end);
        if (DipPair(a, b) is {} pair) pair.BroadPatentSettlementUntil = Math.Max(end, pair.BroadPatentSettlementUntil);
        if(a==RivalPlayer || b==RivalPlayer) {string other=a==RivalPlayer?b:a;Empire.Licenses[other]=Math.Max(Empire.Licenses.GetValueOrDefault(other),end);}
    }
    private (EmpireFrame Frame, EmpireOpponent Peer) PlayerDiplomacySuit(string target)
    {
        var frame = EmpireContext();
        var peer = frame.Opponents.Find(o => o.Id == target);
        if (peer == null) {
            peer = EstimateDiplomacyOpponent(RivalPlayer, target);
            frame.Opponents.Add(peer);
        }
        return (frame, peer);
    }

    private bool FileDiplomacySuit(string plaintiff, string target, bool injunction, bool discretionary = false,
        CompetitorSuitTerms signed = null) {
        if(DipPair(plaintiff,target,discretionary) is not {} r || r.CaseUntil>0 || BroadPatentStandstill(plaintiff, target) ||
           (plaintiff==RivalPlayer || target==RivalPlayer) && (Empire.Cases.Any(c=>c.Target==(target==RivalPlayer?plaintiff:target)))) return false;
        if (!discretionary && (r.NextSuitMonth > GameMonth || signed == null)) return false;
        if(plaintiff==RivalPlayer) {
            var (frame, peer) = PlayerDiplomacySuit(target);
            return Empire.FileSuit(frame, peer, injunction);
        }
        if (signed?.TechnologyClaim is not {} claim || !TechnologyPatentClaims(plaintiff, target, injunction).Any(current =>
            current.Owner == claim.Owner && current.Technology == claim.Technology && current.Granted == claim.Granted && current.Product == claim.Product) ||
            injunction && Diplomacy.Company(Diplomacy.CompanyId(plaintiff))?.OpenAccess != false)
            return false;
        if (!DipExpense(plaintiff, (float)((signed.FilingFee ?? DipRule("filingCost")) + signed.Bond))) return false;
        r.Plaintiff = plaintiff;
        r.TechnologyClaim = claim;
        r.CaseUntil = GameMonth + 3 * (int)DipRule("suitQuarters");
        r.Counter = signed.Counter;
        r.Bond = signed.Bond;
        r.Damages = signed.Damages;
        r.Settled = 0;
        r.Win = EmpireState.Draw(MarketRivals.Seed, ++Empire.Serial, 61) < signed.Probability;
        DipBreach(plaintiff, target);
        if (target == RivalPlayer && CanHireOutsideDefense(plaintiff, r))
            ShowToast(Loc.Tr("industry.competition.defense.heading"),
                Loc.TrF("industry.competition.defense.filed", plaintiff), WorkspaceUi.Warn);
        return true;
    }
    private void ReleaseDiplomacyBond(string recipient, double released)
    {
        var pending = Empire.CourtEscrowDue;
        double due = pending.GetValueOrDefault(recipient) + released;
        if (due <= 0) return;
        pending[recipient] = due;
        if (recipient != RivalPlayer && RivalStudio(recipient) == null) return;
        float opening = DipBalance(recipient);
        float credit = (float)due;
        // A recipient crossing a power of two may round the nominal transfer above the award.
        if ((double)(opening + credit) - opening > due) {
            credit = (float)((double)MathF.BitDecrement(opening + credit) - opening);
            if ((double)(opening + credit) - opening > due) credit = MathF.BitDecrement(credit);
        }
        if (!(credit > 0) || opening + credit == opening) return;
        DipIncome(recipient, credit, "corporate_recovery");
        double remainder = due - ((double)DipBalance(recipient) - opening);
        if (remainder > 0) pending[recipient] = remainder;
        else pending.Remove(recipient);
    }
    private void CloseDiplomacyCase(string a,string b,CompetitorRelation r) {
        if(r.CaseUntil==0) return;
        string plaintiff=r.Plaintiff,target=plaintiff==a?b:a;
        if(r.Counter) foreach(string side in new[]{plaintiff,target}) DipExpense(side,(float)Math.Min(DipBalance(side),DipRule("burnQuarter")));
        if(GameMonth<r.CaseUntil || PatentReviewPending(target, plaintiff, r.TechnologyClaim)) return;
        // R3-G also applies this roll at hire time. Reusing the same roll makes
        // judgment idempotent for cases already saved after a successful defense.
        if (target == RivalPlayer && Empire.ConsumeOutsideDefense(plaintiff, r.CaseUntil) && !r.Counter && r.Win)
            r.Win = !EmpireLegalRules.OutsideDefenseSucceeds(MarketRivals.Seed, r.CaseUntil, CompetitorCompanyId(plaintiff));
        if(r.Counter) SignDiplomacyLicense(a,b,GameMonth+(int)DipRule("licenseMonths"));
        else if(r.Win) r.Settled=DipTransfer(target,plaintiff,r.Damages, operating: false);
        if(r.Bond>0) {ReleaseDiplomacyBond(r.Win || r.Counter ? plaintiff:target,r.Bond);if(!r.Win && !r.Counter) r.Settled=r.Bond;}
        r.CaseUntil=0;r.Bond=0;r.Plaintiff="";r.Counter=false;r.TechnologyClaim=null;
        r.NextSuitMonth=GameMonth+(int)DipRule("licenseMonths");
    }
    private void ConsiderDiplomacySuits(List<CompetitorSuitOrder> orders, bool staggered) {
        double threshold = DipRule("suitThreshold");
        double threatThreshold = DipRule("threatThreshold");
        foreach (var actor in Diplomacy.Actors) {
            if (actor.Id == 0 || staggered && actor.Id % 3 != GameMonth % 3 || !CanExecuteDiplomacyOrder(actor.Id)) continue;
            bool npe = DipNpe(actor.Name);
            if (!npe && BoardFor(actor.Id)?.Dna[3] is not >= .65) continue;
            var self = DipOpponent(actor.Name);
            var law = DiplomacyLegalPolicy(actor.Name);
            bool canSeekInjunction = CanSeekDiplomacyInjunction(actor);
            int target = -1;
            bool freeze = false;
            DiplomacySuitQuote best = new(threshold, false, 0, 0, 0);
            double cash = DipBalance(actor.Name);
            foreach (int id in Diplomacy.Peers(actor.Id)) {
                if (Diplomacy.Company(id) is not {} other || !CanExecuteDiplomacyOrder(id) ||
                    Diplomacy.PairById(actor.Id, id) is not {} relation || relation.CaseUntil > 0 ||
                    relation.NextSuitMonth > GameMonth || BroadPatentStandstill(actor.Name, other.Name) ||
                    npe && !NamedNpeClaimEligible(actor.Id, other, RivalQuarter)) continue;
                var victim = EstimateDiplomacyOpponent(actor.Name, other.Name);
                bool seek = false;
                DiplomacySuitQuote quote = default;
                if (canSeekInjunction && victim.EnjoinableRevenue > 0 && DipBuyer(actor.Name, other.Name, relation).Threat >= threatThreshold) {
                    quote = DipSuitQuote(self, victim, true, law);
                    seek = quote.Profit > threshold && cash >= quote.Bond + quote.FilingFee;
                }
                if (!seek) quote = DipSuitQuote(self, victim, false, law);
                if (quote.Profit <= best.Profit || cash < quote.FilingFee + quote.Bond) continue;
                target = id;
                freeze = seek;
                best = quote;
            }
            if (target >= 0) orders.Add(new(actor.Id, target, freeze) {
                Terms = best.Sign()
            });
        }
    }
    private bool SettleDiplomacyClaim(string plaintiff) {
        var r = DipPair(RivalPlayer, plaintiff);
        var collector = RivalStudio(plaintiff);
        if (r == null || r.CaseUntil <= GameMonth || r.Plaintiff != plaintiff || !DipNpe(plaintiff) || collector == null)
            return false;
        double due = Math.Ceiling(r.Damages * DipRule("settlementShare"));
        if (!(due > 0) || due > GovernanceCash) return false;
        // Regional payroll can leave a fractional collector balance that prevents a common float increment.
        // Both wallets can carry the full signed payment through their existing exact posting paths.
        if (Math.Max(Math.Abs((double)collector.Money), Math.Abs(collector.Money + due)) < (double)decimal.MaxValue &&
            due < (double)decimal.MaxValue) {
            decimal exact = (decimal)due;
            if (!_res.SpendPatentSettlement(exact)) return false;
            collector.PostCash((double)exact, StudioCashKind.Contract, RivalPlayer, exact: exact);
            RecordStudioGross(collector, (double)exact);
            r.Settled = (double)exact;
        } else {
            float paid = DipTransfer(RivalPlayer, plaintiff, due);
            if (paid <= 0) return false;
            r.Settled = paid;
        }
        EndDiplomacyClaim(plaintiff);
        return true;
    }
    private void EndDiplomacyClaim(string plaintiff) {
        var r=DipPair(RivalPlayer,plaintiff);if(r==null || r.Plaintiff!=plaintiff || r.CaseUntil==0) return;
        if(r.Bond>0) ReleaseDiplomacyBond(plaintiff,r.Bond);
        r.Bond=0;r.CaseUntil=0;r.Plaintiff="";r.TechnologyClaim=null;r.NextSuitMonth=GameMonth+(int)DipRule("licenseMonths");
        SignDiplomacyLicense(RivalPlayer,plaintiff,r.NextSuitMonth);
    }
    private bool HasOutstandingKnightLoan => Diplomacy.RescueLender.Length > 0 && Empire.RescueDebt > 0;

    private CompetitorDiplomat ReadDipKnight(string target, string bidder, double requested, bool requireIndependent)
    {
        if (HasOutstandingKnightLoan || string.IsNullOrEmpty(bidder)) return null;
        CompetitorDiplomat knight = null;
        double bestThreat = DipRule("threatThreshold");
        foreach (var actor in Diplomacy.Actors) {
            if (actor.Name == target || actor.Name == bidder || actor.Name == RivalPlayer || DipBalance(actor.Name) < requested ||
                requireIndependent && !CanExecuteDiplomacyOrder(actor.Id) || DipPair(actor.Name, bidder) is not {} relation) continue;
            double threat = DipBuyer(actor.Name, bidder, relation).Threat;
            if (!(threat >= bestThreat) || knight != null && threat == bestThreat && actor.Id >= knight.Id) continue;
            knight = actor;
            bestThreat = threat;
        }
        return knight;
    }

    private double DipKnight(string target, string bidder, double requested)
    {
        var knight = ReadDipKnight(target, bidder, requested, false);
        return knight == null ? 0 : FundDipKnight(knight.Name, target, requested);
    }

    private double FundDipKnight(string knight, string target, double requested)
    {
        int lenderId = Diplomacy.CompanyId(knight);
        int borrowerId = Diplomacy.CompanyId(target);
        if (lenderId < 0 || borrowerId < 0 || lenderId == borrowerId || HasOutstandingKnightLoan ||
            !(requested > 0) || !double.IsFinite(requested) || DipBalance(knight) < requested ||
            Diplomacy.PairById(lenderId, borrowerId) is { KnightLoan: > 0 }) return 0;
        float amount = DipTransfer(knight, target, requested, "corporate_investment", "loan");
        if (amount <= 0) return 0;
        if (target == RivalPlayer) Diplomacy.RescueLender = knight;
        else {
            var relationship = Diplomacy.PairById(lenderId, borrowerId, true);
            relationship.KnightLoan += amount;
            relationship.Borrower = target;
            relationship.LoanDue = GameMonth + (int)DipRule("licenseMonths");
        }
        DipDelivered(knight, target);
        return amount;
    }
}

