using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal IEnumerable<EcoCostOffer> EcoTechOffers(string business)
    {
        if (!CanStartPlayerProductResearch) yield break;
        int month = GameMonth;
        if (business == "engine")
        {
            foreach (string language in TechAvailability.AvailableLanguageIds.OrderBy(id => id, StringComparer.Ordinal))
            {
                var quote = PreviewPlayerLanguageDeployment(language);
                if (!quote.Allowed) continue;
                long cost = (long)decimal.Ceiling(quote.Cost);
                long purchase = (long)decimal.Ceiling(quote.SupplierRevenue);
                yield return new("tech/deploy/" + language, "invest", language, cost, 0, 0,
                    Math.Max(1, quote.ReadyMonth - month), () => GameMonth == month &&
                    PreviewPlayerLanguageDeployment(language) == quote && TryDeployPlayerLanguage(language))
                { Purchase = purchase, Training = cost - purchase, Language = language };
            }
        }
        if (business != "os") yield break;
        foreach (var product in OsProjects.Products.Where(p => p.CompanyId == ProductResearchCompany))
        {
            const OsVersionFocus focus = OsVersionFocus.BugFixes;
            var quote = PreviewPlayerOsMajor(product.Id, focus);
            if (!quote.Available) continue;
            // One full-time specialist equivalent. Actual progress follows assigned portfolio labor.
            int months = Math.Max(1, (int)Math.Ceiling(12 * quote.PersonYears));
            long monthly = (long)Math.Ceiling(quote.Fee / months);
            int major = product.LatestVersion.Major;
            yield return new("tech/os/" + product.Id, "invest", product.Name, 0, monthly, 0, months,
                () => GameMonth == month && product.LatestVersion?.Major == major &&
                PreviewPlayerOsMajor(product.Id, focus) == quote && TryStartPlayerOsMajor(product.Id, focus))
            { Work = months, Payroll = (long)Math.Ceiling(quote.Fee) };
        }
    }
}
