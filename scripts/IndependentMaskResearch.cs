using System;

public sealed record SignedMaskResearch(int LegalCompanyId, string CompanyId, int SignedMonth, double Price, int LeadMonths, bool Reused)
{
    public string ProjectId => FormattableString.Invariant($"research/{LegalCompanyId}/mask/{SignedMonth}");
}

public partial class GameManager
{
    private static double ResearchMaskPrice(double baseNre, bool reused, double designFactor) =>
        (reused ? 1200 : baseNre) * designFactor;

    private bool PayMaskResearch(AIStudio studio, IndependentResearchProject project, double amount, string purpose)
    {
        if (!PostResearchCash(studio, project, GameMonth, amount, purpose)) return false;
        var debit = project.Payments[^1];
        RecordCompanyResearchDebit(project.LegalCompanyId, CpuDomain, "generation", project.SignedMonth, (double)debit.CashCharge);
        project.LastWorkedMonth = GameMonth;
        return true;
    }

    private void BeginSignedMaskResearch(IndustryRivalFirm firm, IndustryCompetitorDesk desk, IndustryCompetitorGovernance board,
        CompetitorManufacturingBook factory, SignedMaskResearch terms, double performance)
    {
        if (terms.LegalCompanyId != board.CompanyId || terms.CompanyId != RivalTechCompany(firm.Name) ||
            terms.SignedMonth != desk.Project.SignedMonth || desk.Project.Legacy || desk.Project.Budget != 0 ||
            terms.LeadMonths < 1 || !(terms.Price > 0) || !double.IsFinite(terms.Price))
            throw new InvalidOperationException("Invalid mask research contract");
        var project = ResearchBook.Open(terms.ProjectId, terms.LegalCompanyId, terms.CompanyId, "hardware_design", "custom_mask", terms.SignedMonth);
        var studio = RivalStudio(firm.Name);
        if (!PayMaskResearch(studio, project, terms.Price, terms.Reused ? "mask_reuse" : "nre")) {
            project.Status = "unfunded";
            board.PendingMask = null;
            board.PendingMaskResearch = null;
            EndCompetitorProject(firm, desk, false);
            return;
        }
        var model = new IndustryHardwareProduct {
            Id = desk.Project.Start + 1, Name = firm.Name, Blueprint = board.PendingMask,
            LaunchMonth = GameMonth + terms.LeadMonths, OriginalMaskNre = terms.Reused ? 0 : terms.Price,
            MaskResearchProjectId = project.ProjectId
        };
        if (!terms.Reused) QuoteMaskStepping(model, terms.Price, unchecked(MarketRivals.Seed * 31 + board.CompanyId),
            CompetitorMaskVerification(firm));
        factory.Mask = new(model, performance, terms.Price, true);
        firm.Due = model.LaunchMonth / 3;
    }
}
