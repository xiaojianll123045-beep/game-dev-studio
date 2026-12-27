using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private readonly record struct AcquisitionEvidence(double Earnings, double DebtRatio, bool HasPerformance, int DisclosedResearchAssets);

    private readonly record struct AcquisitionBuyer(int Id, CompetitorSpecies Species, uint AllowedDepartments,
        bool AboveAntitrustLimit, double Performance, double Contribution);

    private sealed record AcquisitionIssuer(string Name, string Asset, int Id, uint RequiredDepartments, bool UnderProtection,
        bool Listed, float Price, float DividendRate, int Outstanding, int Available, Dictionary<string, int> Register,
        AcquisitionEvidence Evidence);

    private sealed record AcquisitionClose(List<AcquisitionIssuer> Issuers,
        Dictionary<string, AcquisitionBuyer> Buyers, bool Antitrust, int Seed);

    private static readonly EmpireKind[] AcquisitionDepartments = Enum.GetValues<EmpireKind>();

    private static uint AcquisitionDepartment(EmpireKind kind) => 1U << (int)kind;

    private AcquisitionClose ReadAcquisitionClose(IndustryRivalFirm[] firms)
    {
        double antitrustLimit = RivalLimit("rival_antitrust_share", .70f);
        bool poison = IndustryEndlessRuleEnabled("poison");
        var issuers = new List<AcquisitionIssuer>(firms.Length);
        var buyers = new Dictionary<string, AcquisitionBuyer>(firms.Length, StringComparer.Ordinal);
        var disclosedPatents = (Industry.TechnologyPatents ?? []).Where(p => p.Invalidated == null && p.Granted <= GameMonth && p.Expires > GameMonth)
            .ToLookup(p => p.Owner, p => p.Technology, StringComparer.Ordinal);
        foreach (var firm in firms) {
            var studio = RivalStudio(firm.Name);
            if (studio == null) continue;
            int id = CompetitorCompanyId(firm.Name);
            var company = PopulationCompany(firm.Name);
            var board = company == null ? null : BoardFor(company.Id);
            uint allowed = 0;
            foreach (var kind in AcquisitionDepartments) {
                if (company == null || company.Id == 0 || !company.InRestructuring && board != null &&
                    PermitsDepartment(board.Species, kind) && (!company.SoftwareOnly || kind == EmpireKind.Games))
                    allowed |= AcquisitionDepartment(kind);
            }
            buyers.Add(firm.Name, new(id, RivalSpecies(firm), allowed, firm.MarketShare >= antitrustLimit,
                Math.Max(1, firm.Performance), Math.Max(0, firm.RetailMargin)));

            if (RivalAcquisitionLocked(firm)) continue;
            // With neither public earnings nor credible performance, the issuer cannot return a positive bid.
            var evidence = ReadAcquisitionEvidence(id, studio.IsListed, disclosedPatents[RivalTechCompany(firm.Name)]);
            if (evidence.Earnings <= 0 && !evidence.HasPerformance && evidence.DisclosedResearchAssets == 0 || studio.IsListed && !studio.IsTradeableIssuer) continue;
            float quote = studio.IsListed ? ReadRivalDecisionQuote(studio) : 0;
            if (studio.IsListed && (quote is not (> 0 and < float.PositiveInfinity))) continue;
            bool protectedIssuer = studio.IsListed && RivalAtValidation(firm);
            if (protectedIssuer && poison) continue;
            uint required = AcquisitionDepartment(PopulationDepartment(firm.Asset));
            if (studio.IsListed) {
                required = firm.DivestedLines.Count == 0 ? 0U : AcquisitionDepartment(EmpireKind.Fab);
                foreach (var holding in firm.EmpireHoldings) required |= AcquisitionDepartment(holding.Kind);
                if (company != null) foreach (var division in company.Divisions) required |= AcquisitionDepartment(division.Kind);
            }
            var register = studio.Shareholders.Count > 0 ? new Dictionary<string, int>(studio.Shareholders, StringComparer.Ordinal) : null;
            int available = studio.Shareholders.GetValueOrDefault(StudioShares.Founder) +
                (studio.IsListed ? studio.Shareholders.GetValueOrDefault(StudioShares.Public) : 0);
            issuers.Add(new(firm.Name, firm.Asset, id, required, protectedIssuer, studio.IsListed,
                quote, studio.IsListed ? studio.DividendRate : 0, register != null ? studio.SharesOutstanding : 0, available, register,
                evidence));
        }
        return new(issuers, buyers, IndustryEndlessRuleEnabled("antitrust"), IntelSeed);
    }

    private AcquisitionEvidence ReadAcquisitionEvidence(int target, bool listed, IEnumerable<string> patents)
    {
        var rules = IntelConfig.Value;
        // Public eligibility uses the same observation as the directory. Buyer-specific research is read at bidding.
        var belief = Intel.Observe(0, target, GameMonth, IntelSeed, !listed, rules);
        var filing = belief?.Accounts;
        return new(Math.Max(0, filing?.Ebitda ?? 0), Math.Max(0, filing?.DebtRatio ?? 0),
            belief?.EstimatedPerformance.HasValue == true, patents.Distinct(StringComparer.Ordinal).Count());
    }

    // Control passes through this settlement for both tender offers and majority share purchases.
    // A subsidiary keeps its engine contract. Technology title, assignable use rights and completed reverse-engineered copies can pass here.
    private bool ControlledResearchPublisher(string companyId, string publisherId)
    {
        if (string.IsNullOrWhiteSpace(companyId) || string.IsNullOrWhiteSpace(publisherId)) return false;
        if (companyId == publisherId) return true;
        if (!HasIndustryCampaign || companyId == ProductResearchCompany || F11Studio(publisherId) is not { IsOperating: true } issuer ||
            CourtFrozen(issuer.Name) || RivalShareController(issuer) is not { Length: > 0 } owner || owner == RivalPlayer) return false;
        return RivalStudio(owner) is { } controller && CompetitorAI.IndustryStudioId(controller) == companyId;
    }

    private int TransferAcquiredTechnology(AIStudio target, string buyer)
    {
        string seller = RivalTechCompany(target.Name);
        string recipient = buyer == RivalPlayer ? PlayerTechCompany : RivalTechCompany(buyer);
        var world = WorldTechnology;
        var records = world.ToSave().Evidence.Where(row => row.CompanyId == seller && !(row.Month > GameMonth) &&
            !(row.LicenseEndMonth <= GameMonth) && world.IsAvailable(row.TechId) && world.CanUseAt(seller, row.TechId, GameMonth));
        var transfers = new List<WorldTechEvidence>();
        string control = FormattableString.Invariant($"control/{Uri.EscapeDataString(seller)}/{Uri.EscapeDataString(recipient)}/{GameMonth}");
        foreach (var group in records.GroupBy(row => row.TechId).OrderBy(group => group.Key, StringComparer.Ordinal)) {
            bool title = group.Any(WorldTechOpenSource.HasTitle);
            if (title || group.Any(row => !row.RestorationGrade.HasValue && HoldsAssignableTechnologyUse(row))) {
                string source = title ? "acquisition_title" : "acquisition_use";
                transfers.Add(new(group.Key, recipient, WorldTechEvidenceKind.Acquisition, source, GameMonth, $"{control}/{source}", seller));
            }

            // A graded use receipt is a copy inherited through an earlier takeover.
            double grade = group.Where(row => row.Kind == WorldTechEvidenceKind.Acquisition &&
                    (row.Source is TeardownSource or RestorationSource || row.Source == "acquisition_use" && row.RestorationGrade.HasValue))
                .Select(row => row.RestorationGrade ?? 1).DefaultIfEmpty().Max();
            if (grade > 0) {
                string receipt = FormattableString.Invariant($"{control}/acquisition_use/reverse/{grade:R}");
                transfers.Add(new(group.Key, recipient, WorldTechEvidenceKind.Acquisition, "acquisition_use", GameMonth, receipt, seller, grade));
            }
        }
        if (transfers.Count > 0) RecordIndustryEvidence(WorldTechnology, transfers);
        return transfers.Select(row => row.TechId).Distinct(StringComparer.Ordinal).Count();
    }

    private static bool CanQuoteCompetitorAcquisition(AcquisitionClose close, AcquisitionBuyer buyer, AcquisitionIssuer target, int held)
    {
        if (target.Id == buyer.Id || !FixF26AcquisitionRules.CanAcquireDepartments(target.RequiredDepartments, buyer.AllowedDepartments) ||
            target.UnderProtection && close.Antitrust && buyer.AboveAntitrustLimit) return false;
        return !target.Listed && target.Register == null ||
            FixF26AcquisitionRules.ControlShares(target.Outstanding, held, target.Available) > 0;
    }
}
