using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private IEnumerable<CompanyTechnologyValue> F21LicensedTechnology(AIStudio studio, int through, ILookup<string, CompanyTechnologyValue> published = null)
    {
        string owner = TechParty(studio);
        if (Industry.TechnologyLicenses.Count == 0) yield break;
        var evidence = WorldTechnology.RecipientEvidence(owner);
        var owned = evidence.Where(row => row.CompanyId == owner && WorldTechOpenSource.HasTitle(row) && row.Month <= through)
            .Select(row => row.TechId).ToHashSet(StringComparer.Ordinal);
        var open = evidence.Where(row => row.CompanyId == owner && WorldTechOpenSource.IsPublication(row) && row.Month <= through)
            .Select(row => row.TechId).ToHashSet(StringComparer.Ordinal);
        published ??= PublishedTechnologyEvidence(studio, through).ToLookup(t => t.Id, StringComparer.Ordinal);
        foreach (var group in Industry.TechnologyLicenses.Where(l => l.Seller == owner && (owned.Contains(l.TechId) || published.Contains(l.TechId)) &&
                     l.Month > through - 12 && l.Month <= through && l.Paid > 0).GroupBy(l => l.TechId, StringComparer.Ordinal)) {
            string key = group.Key;
            var kind = published[key].FirstOrDefault()?.Kind ?? (WorldTechCatalog.BuiltIn.Find(key)?.Domain switch {
                "processor_architecture" or "process_technology" or "semiconductor_manufacturing_equipment" => CompanyTechnologyKind.ChipArchitecture,
                "operating_systems" => CompanyTechnologyKind.OperatingSystem,
                "compilers_and_development_tools" when key.StartsWith("language.", StringComparison.Ordinal) => CompanyTechnologyKind.Language,
                _ => CompanyTechnologyKind.Engine
            });
            double paid = group.Sum(l => (double)l.Paid);
            // These contracts book a one-time license fee. Use the observed proceeds for equity and a lower basis for credit.
            yield return new(kind, key, paid, OpenSource: open.Contains(key) || published[key].Any(t => t.OpenSource)) { CollateralReceipts = paid * FixF21TaxPolicy.OneTimeLicenseCollateralShare };
        }
    }

    private double F21LicensedCollateral(int id, AIStudio studio) => CompanyFinanceTechnology(id, studio)
        .Where(t => !t.OpenSource).Sum(t => CompanyFinanceRules.CollateralValue(CompanyCollateralKind.LicensedIp,
            t.CollateralReceipts ?? t.AnnualLicenseRevenue));
}
