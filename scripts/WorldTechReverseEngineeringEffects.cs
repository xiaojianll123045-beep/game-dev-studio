using System;
using System.Collections.Generic;
using System.Linq;

public partial class IndustryCampaignData
{
    public Dictionary<string, SortedDictionary<string, double>> ProjectSoftwareImplementations { get; set; } = new(StringComparer.Ordinal);
}

public partial class GameManager
{
    private double BoardRestorationGrade(string company, IndustryHardwareBlueprint board)
    {
        double grade = 1;
        foreach (string tech in ShippedHardwareTechnologies(board)) {
            double acquired = WorldTechnology.UsableRestorationGrade(company, tech);
            if (acquired > 0) grade = Math.Min(grade, acquired);
        }
        return grade;
    }

    internal double PlayerSoftwareTechnologyGrade(GameProject project, string tech)
    {
        if (AppliedResearchCatalog.Find(tech) != null && !CanDeployAppliedTechnology(tech)) return 0;
        double grade = OwnedSoftwareTechnologyGrade(PlayerTechCompany, tech);
        if (grade <= 0) return 0;
        if (HasIndustryCampaign) {
            if (!Industry.ProjectSoftwareImplementations.TryGetValue(project.DesktopId, out var technologies))
                Industry.ProjectSoftwareImplementations.Add(project.DesktopId, technologies = new(StringComparer.Ordinal));
            technologies[tech] = grade;
        }
        return grade;
    }

    private void RecordPlayerSoftwareShipment(GameProject project)
    {
        if (Industry.ProjectSoftwareImplementations.Remove(project.DesktopId, out var technologies))
            RecordSoftwareSample(PlayerTechCompany, "game/" + project.DesktopId, technologies);
    }

    internal void SignRivalSoftwareImplementation(AIStudio studio, ref AIStudio.AIGameRelease game)
    {
        if (!HasIndustryCampaign || game.SoftwareImplementations != null) return;
        string company = RivalTechCompany(studio.Name);
        var technologies = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (string id in WorldTechnology.UsableTechIds(company)) {
            if (!IsSoftwareTeardownTechnology(id)) continue;
            double grade = OwnedSoftwareTechnologyGrade(company, id);
            if (grade > 0) technologies[id] = grade;
        }
        game.SoftwareImplementations = technologies;
        if (technologies.Count == 0) return;
        double bonus = RivalSoftwareScoreBonus(technologies.Values);
        if (game.Score < 95) game.Score = (float)Math.Min(95, game.Score + bonus);
    }

    internal static double RivalSoftwareScoreBonus(IEnumerable<double> grades)
    {
        double fullBonus = ReverseEngineeringBalance.Value.RivalSoftwareTechScore;
        // Apply each implementation's contribution before capping the game's software bonus.
        return Math.Min(fullBonus, grades.Sum(grade => SoftwareTechnologyEffect.AtGrade(0, fullBonus, grade)));
    }

    internal void RecordRivalSoftwareShipment(AIStudio studio, AIStudio.AIGameRelease game)
    {
        if (!HasIndustryCampaign) return;
        if (game.MarketSales?.FreeToPlay == true)
            RecordFundedRivalDateAsset(studio, "billing", CompetitorAI.GetRivalWorkId(studio, game), game.Name);
        if (game.SoftwareImplementations is { Count: > 0 } technologies)
            RecordSoftwareSample(RivalTechCompany(studio.Name),
                FormattableString.Invariant($"game/{game.WorkSerial}/{GameMonth}/{game.Name}"), technologies);
    }

    private void RecordEnterpriseSoftwareShipment(string company, EmpireSoftware product, string technology)
    {
        if (!HasIndustryCampaign || product.TechRestorationGrade is not double grade || !WorldTechnology.IsAvailable(technology)) return;
        var release = FormattableString.Invariant($"enterprise/{product.Id}/{product.Launch}/{grade:R}");
        RecordSoftwareSample(company, release, new(StringComparer.Ordinal) { [technology] = grade });
    }

    private static bool IsSoftwareTeardownTechnology(string id) => TechTreeData.AllTech.ContainsKey(id) &&
        WorldTechCatalog.BuiltIn.Find(id)?.Domain is "software_engineering_methods" or "compilers_and_development_tools" or
            "operating_systems" or "display_and_graphics" or "wired_networking" or "wireless_networking" or
            "artificial_intelligence" or "audio" or "security" or "cloud_and_virtualization";

    private void RecordSoftwareSample(string company, string release, SortedDictionary<string, double> technologies)
    {
        if (technologies.Count == 0 || Industry.SoftwareSamples.Any(s => s.CompanyId == company && s.ReleaseId == release)) return;
        var productTechnologies = new SortedDictionary<string, double>(technologies, StringComparer.Ordinal);
        int number = checked(Industry.SoftwareSamples.Count + 1);
        string receipt = SoftwareShipmentReceiptId(number);
        foreach (var (id, grade) in productTechnologies)
        {
            var implementation = new WorldTechEvidence(id, company, WorldTechEvidenceKind.Actual, SoftwareShipmentSource, GameMonth, receipt,
                RestorationGrade: grade < 1 ? grade : null);
            // A shipped implementation does not convert leased prerequisites into permanent holdings.
            if (AppliedResearchCatalog.Find(id) != null) WorldTechnology.Record(implementation);
            else WorldTechnology.RecordSoftwareShipment(implementation);
        }
        Industry.SoftwareSamples.Add(new(company, number, GameMonth, release, productTechnologies));
    }
}
