using System;

internal static class IndustryPaidResearch
{
    internal static float FrontierSetup(FrontierBalance rules, FrontierRoute route, bool validation, double escalation) =>
        (float)Math.Round((validation ? rules.ValidationSetup : rules.PilotSetup) * route.SetupFactor * escalation);

    internal static float FrontierMonth(FrontierBalance rules, FrontierRoute route, bool validation, int funding) =>
        (float)Math.Round((validation ? rules.ValidationMonth : rules.PilotMonth) * route.BurnFactor * funding);

    internal static double SignedDifficulty(ulong seed, string route, int companyId, int signedMonth, bool validation, FrontierBalance rules)
    {
        // The signed inputs lock each attempt before any installment is posted. Use the player's
        // configured frontier difficulty distribution for either company.
        double draw = CompetitorBoardPolicy.Draw(seed, signedMonth, companyId, 11, validation ? 3 : 2);
        int projectSeed = (int)(draw * (int.MaxValue + 1d));
        return IndustryFrontierResearch.Review(
            IndustryFrontierResearch.InitialDifficulty(projectSeed, route, rules.RouteSigma), rules.ReviewNarrowing);
    }

    internal static bool PassesFrontierReview(double signedDifficulty) =>
        signedDifficulty > 0 && signedDifficulty <= 1;

    internal static bool Qualifies(double paidWork, double requiredWork, double signedDifficulty) =>
        double.IsFinite(paidWork) && double.IsFinite(requiredWork) && requiredWork > 0 && paidWork >= requiredWork &&
        PassesFrontierReview(signedDifficulty);

    internal static double ProtectedKnowledge(double knowledge, double cash, double people, double research, double principal)
    {
        if (!(cash > 0 && people > 0 && research > 0)) return knowledge;
        double evidence = Math.Min(.006, .001 * Math.Log(1 + cash / 1000)) * Math.Min(1, people) * research * (1 + principal);
        return knowledge + (1 - knowledge) * evidence;
    }
}

public partial class GameManager
{
    private double SignedPaidFrontierDifficulty(string route, int companyId, int signedMonth, bool validation) =>
        IndustryPaidResearch.SignedDifficulty(BoardSeed, route, companyId, signedMonth, validation, FrontierConfig);

    private bool ReviewPaidPlayerFrontier(IndustryWallProject project, bool validation)
    {
        if (IndustryPaidResearch.PassesFrontierReview(project.RouteDifficulty)) return true;
        // The failed installment remains paid. Rework has a new outcome locked before its next payment.
        project.RouteDifficulty = SignedPaidFrontierDifficulty(project.Route, 0, GameMonth, validation);
        return false;
    }

    private double QuoteRivalFrontierPhase(string route, bool validation, int months)
    {
        var rules = FrontierConfig;
        return (double)FrontierSetup(route, validation) + months * (double)IndustryPaidResearch.FrontierMonth(rules, rules.Routes[route], validation, 1);
    }

    private void CreditRivalPaidResearch(string firm, string domain, double paid, double effective)
    {
        if (!(paid > 0 && effective > 0) || PopulationCompany(firm) is not { InRestructuring: false } company ||
            PopulationOperatingStudio(firm) is not { EmployeeCount: > 0 } studio) return;
        var unit = RivalPaidResearchLead(company, domain);
        if (unit == null) return;
        int staff = RivalPaidResearchStaff(company, studio, unit);
        var people = EmpireExploration.SplitStaff(staff, PopulationExplorationQuota(studio, unit));
        if (people.Protected <= 0) return;
        unit.Knowledge = Math.Min(1, IndustryPaidResearch.ProtectedKnowledge(unit.Knowledge, paid, people.Protected, effective / paid, unit.Principal));
    }

    private EmpireDivision RivalPaidResearchLead(CompetitorLegalCompany company, string domain)
    {
        if (company == null) return null;
        EmpireKind[] leads = domain switch {
            ProcessDomain => [EmpireKind.Fab, EmpireKind.Hardware],
            ToolsDomain => [EmpireKind.Compiler, EmpireKind.Engine, EmpireKind.OS, EmpireKind.Hardware],
            PackageDomain => [EmpireKind.AdvancedPackaging],
            "memory_and_storage" or "display_and_graphics" => [EmpireKind.Hardware],
            _ => [EmpireKind.ArchitectureLab, EmpireKind.Hardware]
        };
        foreach (var kind in leads)
            if (company.Divisions.Find(d => d.Kind == kind && d.Staff > 0) is { } lead) return lead;
        return company.Divisions.Find(d => d.Kind == PopulationDepartment(company.Asset) && d.Staff > 0);
    }

    private int RivalPaidResearchStaff(CompetitorLegalCompany company, AIStudio studio, EmpireDivision lead)
    {
        if (company == null || company.InRestructuring || lead == null) return 0;
        int staff = lead.Kind == EmpireKind.Legal && EmbeddedPatentLab(company) ? Math.Min(1, Math.Max(0, lead.Staff - 1)) : lead.Staff;
        return Math.Clamp(staff, 0, Math.Max(0, studio.EmployeeCount));
    }
}
