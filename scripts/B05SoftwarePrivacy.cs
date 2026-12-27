using System.Collections.Generic;
using System.Linq;

internal static class B05SoftwarePrivacy
{
    internal static FixF18Rules.Exposure B05Exposure(IEnumerable<SoftwareRelease> releases, string home, int month)
    {
        var regions = new Dictionary<string, double>();
        foreach (var release in releases.Distinct())
        {
            if (release.F09ServiceEnded || FixF09SoftwareBusiness.HostingWeight(release.Plan) <= 0) continue;
            if (release.ProductLine == null)
            {
                regions[home] = regions.GetValueOrDefault(home) + release.Active;
                continue;
            }
            // Region totals already aggregate the system ledgers. Enterprise seats are a separate customer population.
            foreach (var (region, account) in release.ProductLine.Regions)
                regions[region] = regions.GetValueOrDefault(region) + account.Active;
            foreach (var contract in release.ProductLine.Contracts.Where(c => c.Status == SoftwareContractStatus.Active &&
                c.StartMonth <= month && c.EndMonth > month).DistinctBy(c => c.Terms.Id))
                regions[contract.Terms.Region] = regions.GetValueOrDefault(contract.Terms.Region) + contract.Terms.Seats;
        }
        return new(FixF18DataService.B05HostedSoftware, home, regions);
    }
}

public partial class GameManager
{
    private FixF18Rules.Exposure B05RivalSoftwarePrivacy(AIStudio studio)
    {
        string company = CompetitorAI.IndustryStudioId(studio);
        return B05SoftwarePrivacy.B05Exposure(_rivalProductResearch.SoftwareLibrary.Where(p => p.CompanyId == company).Select(p => p.Release),
            StudioOfficeRegion(studio) ?? HomeRegion, GameMonth);
    }
}
