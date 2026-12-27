using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record TechnologyPatent(string Owner, string Technology, int Granted, int Expires, double Validity,
    int? Invalidated = null, string Inventor = null);

public sealed record TechnologyPatentClaim(string Owner, string Technology, int Granted, string Product,
    double Probability, double ProductRevenue, bool Physical);

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<TechnologyPatent> TechnologyPatents { get; set; }
}

public partial class GameManager
{
    private sealed record F16PatentRules(int PatentMonths, double FilingCostShare, double Validity,
        double ReviewSuccessScale, int ReviewMonths, double AssignmentCostShare);

    private static readonly Lazy<F16PatentRules> F16Patents = new(() => JsonSerializer.Deserialize<F16PatentRules>(
        Godot.FileAccess.GetFileAsString("res://scripts/world_tech/fix_f16_patents.json"), new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    private static string PatentParty(string name) => name == RivalPlayer ? PlayerTechCompany : RivalTechCompany(name);

    private bool CanPayPatentFiling(AIStudio studio, decimal fee)
    {
        if (fee <= 0) return false;
        if (studio == null) {
            float due = StudioDue;
            if (!float.IsFinite(due) || (double)due >= (double)(decimal.MaxValue - fee)) return false;
            decimal required = fee + (decimal)Math.Max(0, due);
            return _res.AvailableForBank(required) >= required;
        }
        // Keep the operating/investment budget and personnel reserve. Filing has no payee.
        decimal reserve = (decimal)PopRules.ReservePerWorker * studio.EmployeeCount;
        return studio.Wallet.Available - reserve >= fee &&
            CompetitorInvestmentCash(studio) >= (double)fee;
    }

    internal (TechnologyPatent Patent, double Fee, string Reason) PreviewTechnologyPatent(string company, string tech)
    {
        AIStudio studio = company == RivalPlayer ? null : RivalStudio(company);
        if (!HasIndustryCampaign || _gameOver || ModDecisionReadOnly || (company != RivalPlayer && !CanOfferRivalTechnology(studio)))
            return (null, 0, Loc.Tr("fix.f16.unavailable"));
        string owner = PatentParty(company);
        var rows = WorldTechnology.ToSave().Evidence.Where(e => e.TechId == tech && !(e.Month > GameMonth)).ToArray();
        if (!rows.Any(e => e.CompanyId == owner && e.Kind == WorldTechEvidenceKind.Actual && WorldTechOpenSource.HasTitle(e)) ||
            rows.Any(e => WorldTechOpenSource.IsPublication(e) || e.Source is HardwareShipmentSource or SoftwareShipmentSource) ||
            (Industry.TechnologyPatents ?? []).Any(p => p.Technology == tech))
            return (null, 0, Loc.Tr("fix.f16.no_patent_basis"));
        var rules = F16Patents.Value;
        double fee = Math.Max(1, Math.Ceiling(EstimatedDevelopmentCost(tech) * rules.FilingCostShare));
        var patent = new TechnologyPatent(owner, tech, GameMonth, checked(GameMonth + rules.PatentMonths), rules.Validity);
        return (patent, fee, fee < (double)decimal.MaxValue && CanPayPatentFiling(studio, (decimal)fee)
            ? null : Loc.Tr("fix.f16.insufficient_cash"));
    }

    internal bool FileTechnologyPatent(string company, string tech, int quoteMonth)
    {
        if (quoteMonth != GameMonth) return false;
        var (patent, fee, reason) = PreviewTechnologyPatent(company, tech);
        if (reason != null || patent == null) return false;
        decimal charge = (decimal)fee;
        if (company == RivalPlayer) {
            if (!_res.PostExactCorporateCash(-charge, "research")) return false;
        } else {
            var studio = RivalStudio(company);
            if (studio == null || !CanPayPatentFiling(studio, charge)) return false;
            studio.PostCash(-fee, StudioCashKind.Expense, "patent/" + tech, exact: -charge);
        }
        (Industry.TechnologyPatents ??= []).Add(patent);
        return true;
    }

    private void PlanTechnologyPatentFilings()
    {
        if (GameMonth % 3 != 0 || _competitor == null || ModDecisionReadOnly) return;
        foreach (var group in WorldTechnology.ToSave().Evidence.Where(e => e.CompanyId != null &&
            e.CompanyId != PlayerTechCompany && e.Kind == WorldTechEvidenceKind.Actual && e.Month > GameMonth - 3 &&
            e.Month <= GameMonth && WorldTechOpenSource.HasTitle(e)).GroupBy(e => e.CompanyId)) {
            var studio = OpenSourceStudio(group.Key);
            if (!CanOfferRivalTechnology(studio)) continue;
            foreach (var e in group.OrderBy(e => e.TechId, StringComparer.Ordinal))
                if (FileTechnologyPatent(studio.Name, e.TechId, GameMonth)) break;
        }
    }

    internal (double Fee, string Reason) PreviewPatentAssignment(string buyer, string seller, string tech)
    {
        if (!HasIndustryCampaign || _gameOver || ModDecisionReadOnly || buyer == seller ||
            !OriginalPartyEligible(buyer) || !OriginalPartyEligible(seller) ||
            (Industry.TechnologyPatents ?? []).Find(p => p.Owner == PatentParty(seller) && p.Technology == tech &&
                p.Invalidated == null && p.Expires > GameMonth) is not {} patent ||
            Diplomacy.Relations.Any(r => r.CaseUntil > GameMonth && r.TechnologyClaim is {} c && c.Owner == patent.Owner && c.Technology == tech) ||
            Empire.Cases.Any(c => c.TechnologyClaim is {} right && right.Owner == patent.Owner && right.Technology == tech))
            return (0, Loc.Tr("fix.f16.no_patent_basis"));
        double fee = Math.Ceiling(EstimatedDevelopmentCost(tech) * F16Patents.Value.AssignmentCostShare);
        double quote = FrontierPatentPayment(DipBalance(buyer), DipBalance(seller), fee);
        return (fee, quote != fee || OriginalPartyCash(buyer) < fee ? Loc.Tr("fix.f16.insufficient_cash") : null);
    }

    internal bool AssignTechnologyPatent(string buyer, string seller, string tech, int quoteMonth, double fee)
    {
        if (quoteMonth != GameMonth || PreviewPatentAssignment(buyer, seller, tech) != (fee, null)) return false;
        if (DipTransfer(buyer, seller, fee, "research", "publishing_royalty") != fee) return false;
        var patents = Industry.TechnologyPatents;
        int index = patents.FindIndex(p => p.Owner == PatentParty(seller) && p.Technology == tech);
        var right = patents[index];
        patents[index] = right with { Owner = PatentParty(buyer), Inventor = right.Inventor ?? right.Owner };
        return true;
    }

    private void PlanAiPatentAssignments()
    {
        if (GameMonth % 12 != 0 || Industry.TechnologyPatents == null || ModDecisionReadOnly) return;
        foreach (var npe in Diplomacy.Actors.Where(a => a.Id != 0 && DipNpe(a.Name) && CanExecuteDiplomacyOrder(a.Id))) {
            foreach (var right in Industry.TechnologyPatents.Where(p => p.Owner != PlayerTechCompany && p.Invalidated == null &&
                p.Expires > GameMonth).ToArray()) {
                var seller = OpenSourceStudio(right.Owner);
                if (seller == null || seller.Name == npe.Name || DipNpe(seller.Name) ||
                    !WorldTechnology.ToSave().Evidence.Any(e => e.TechId == right.Technology && e.CompanyId != right.Owner &&
                        (e.Source is HardwareShipmentSource or SoftwareShipmentSource))) continue;
                var (fee, reason) = PreviewPatentAssignment(npe.Name, seller.Name, right.Technology);
                if (reason == null && fee <= OriginalPartyCash(npe.Name) * F16Development.Value.ProductCashRisk &&
                    AssignTechnologyPatent(npe.Name, seller.Name, right.Technology, GameMonth, fee)) break;
            }
        }
    }

    private TechnologyPatentClaim[] TechnologyPatentClaims(string plaintiff, string target, bool injunction)
    {
        if (!HasIndustryCampaign || plaintiff == target || string.IsNullOrEmpty(plaintiff) || string.IsNullOrEmpty(target) || Industry.TechnologyPatents is not { Count: > 0 }) return [];
        string owner = PatentParty(plaintiff), buyer = PatentParty(target);
        var evidence = WorldTechnology.ToSave().Evidence;
        var licenses = evidence.Where(e => e.CompanyId == buyer && (e.Source is "technology_license" or "cross_license" ||
            e.Source == WorldTechOpenSource.Adoption)).ToLookup(e => e.TechId, StringComparer.Ordinal);
        var patents = Industry.TechnologyPatents.Where(p => p.Owner == owner && p.Invalidated == null && p.Granted <= GameMonth)
            .ToLookup(p => p.Technology, StringComparer.Ordinal);
        var claims = new List<TechnologyPatentClaim>();
        foreach (var e in evidence.Where(e => e.CompanyId == buyer && e.Month != null && e.Month <= GameMonth &&
            e.Source is HardwareShipmentSource or SoftwareShipmentSource && patents.Contains(e.TechId))) {
            bool hardware = e.Source == HardwareShipmentSource;
            if (injunction && !hardware) continue;
            int first = e.Month.Value;
            var receipts = B08PatentProductRevenue(target, e.EvidenceId).Where(r => r.Month >= first).ToArray();
            foreach (var patent in patents[e.TechId]) {
                bool Infringes(int month) => B08PatentInfringes(patent, licenses[e.TechId], month);
                double revenue = receipts.Where(r => Infringes(r.Month)).Sum(r => r.Amount);
                if (injunction) {
                    if (!Infringes(GameMonth) || revenue <= 0) continue;
                } else if (revenue <= 0 && !Infringes(first)) continue;
                double probability = PatentWinProbability(patent.Validity, 1 - (e.RestorationGrade ?? 1));
                claims.Add(new(owner, e.TechId, patent.Granted, e.EvidenceId, probability, revenue, hardware));
            }
        }
        return claims.OrderByDescending(c => c.ProductRevenue * c.Probability).ThenByDescending(c => c.Probability)
            .ThenBy(c => c.Product, StringComparer.Ordinal).ThenBy(c => c.Technology, StringComparer.Ordinal).ToArray();
    }

    internal TechnologyPatentClaim[] ListTechnologyPatentClaims(string target, bool injunction = false) =>
        TechnologyPatentClaims(RivalPlayer, target, injunction);

    internal (EmpirePatentSuitQuote Quote, string Reason) PreviewTechnologyPatentSuit(string target, bool injunction, TechnologyPatentClaim claim)
    {
        var (frame, peer) = PlayerDiplomacySuit(target);
        var quote = Empire.QuotePatentSuit(frame, peer, injunction, claim ?? TechnologyPatentClaims(RivalPlayer, target, injunction).FirstOrDefault());
        return (quote, !quote.Eligible ? Loc.Tr("fix.f16.no_patent_basis") :
            frame.LiquidCash < quote.TotalDue ? Loc.Tr("fix.f16.insufficient_cash") : null);
    }

    internal bool StartTechnologyPatentSuit(string target, bool injunction, TechnologyPatentClaim claim)
    {
        if (claim == null || _closingMonth || _gameOver || ModDecisionReadOnly) return false;
        var (frame, peer) = PlayerDiplomacySuit(target);
        return Empire.FileSuit(frame, peer, injunction, claim);
    }

    private bool ScopedDiplomacyInjunction(string target, string product) => HasIndustryCampaign &&
        (Diplomacy.Relations.Any(r => r is { Bond: > 0 } && r.CaseUntil > GameMonth && r.Plaintiff != target &&
            DipPair(target, r.Plaintiff) == r && (r.TechnologyClaim == null || r.TechnologyClaim.Product == product)) ||
        Empire.Cases.Any(c => c.Target == target && c.Bond > 0 && c.Due > GameMonth && (c.TechnologyClaim == null || c.TechnologyClaim.Product == product)));
    private bool BroadPatentStandstill(string a, string b)
    {
        var pair = DipPair(a, b);
        if (pair?.BroadPatentSettlementUntil > GameMonth) return true;
        int pairEnd = pair?.Through[System.Numerics.BitOperations.TrailingZeroCount((uint)CompetitorPact.CrossLicense)] ?? 0;
        int playerEnd = a == RivalPlayer || b == RivalPlayer ? Empire.Licenses.GetValueOrDefault(a == RivalPlayer ? b : a) : 0;
        int end = Math.Max(pairEnd, playerEnd);
        if (end <= GameMonth) return false;
        string first = PatentParty(a), second = PatentParty(b);
        return !WorldTechnology.ToSave().Evidence.Any(e => e.Source == "cross_license" && e.LicenseEndMonth == end &&
            (e.CompanyId == first && e.SourceCompanyId == second || e.CompanyId == second && e.SourceCompanyId == first));
    }
}
