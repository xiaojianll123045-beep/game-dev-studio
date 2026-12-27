using System;
using System.Collections.Generic;
using System.Linq;

internal enum SoftwareContractStatus { Active, Lost, Breached }

internal sealed class SoftwareBatchContract
{
    public SoftwareBatchTerms Terms { get; set; }
    public int StartMonth { get; set; }
    public int EndMonth { get; set; }
    public int LastSettledMonth { get; set; } = -1;
    public SoftwareContractStatus Status { get; set; }
    public bool F09DeploymentPending { get; set; }
    public long B05ServiceCredits { get; set; }
}

// Pricing and renewal terms come from the procurement event, including the negotiated penalty.
internal sealed record SoftwareBatchTerms(string Id, string Region, long Seats, int Years, decimal ListUnitPrice,
    decimal Discount, SoftwareSystemSupport RequiredSystem, string ExtensionLanguage, bool RequiresCompliance, long BreachCharge,
    SoftwareContractPricing Pricing = SoftwareContractPricing.Seats, long Sites = 0, int SeatsPerSite = 0,
    MarketBuyer? Buyer = null, string RequiredFormat = null, SoftwareSupportTier MinimumSupport = SoftwareSupportTier.Standard, MarketDeviceForm? Form = null);
internal sealed record SoftwareContractEntry(string ContractId, long Receipts, long BreachCharge, bool Renewed, SoftwareContractStatus Status);

internal static class SoftwareBatchContracts
{
    internal static bool Qualifies(SoftwareRelease release, SoftwareBatchTerms terms, string standardFormat, Func<SoftwareRelease, SoftwareSystemSupport, bool> canRun = null, int month = 0)
    {
        if (release.F09ServiceEnded || release.F09Support < terms.MinimumSupport ||
            release.ProductLine is not { Retired: false } line || !line.Reads(terms.Buyer == null ? standardFormat : terms.RequiredFormat) ||
            !(canRun?.Invoke(release, terms.RequiredSystem) ?? line.Supports(terms.RequiredSystem.SystemId, terms.RequiredSystem.MajorVersion))) return false;
        var plan = release.Plan.ProductLine;
        return (!terms.RequiresCompliance || FixF08SoftwareTerms.Compliant(plan, terms.Region, month)) &&
            (string.IsNullOrEmpty(terms.ExtensionLanguage) || plan.ExtensionLanguages.Contains(terms.ExtensionLanguage));
    }

    internal static bool TrySign(SoftwareRelease release, SoftwareBatchTerms terms, string standardFormat, int month, Func<SoftwareRelease, SoftwareSystemSupport, bool> canRun = null)
    {
        if (!ValidTerms(terms, month) || !FixF09SoftwareBusiness.PaidEnterpriseProduct(release.Plan) ||
            !B05SoftwareContracts.B05AcceptsOrder(release, terms) || !Qualifies(release, terms, standardFormat, canRun, month) ||
            release.ProductLine.Contracts.Any(c => c.Terms.Id == terms.Id)) return false;
        release.ProductLine.Contracts.Add(new()
        {
            Terms = terms, StartMonth = month, EndMonth = month + terms.Years * 12, F09DeploymentPending = true
        });
        return true;
    }

    internal static IReadOnlyList<SoftwareContractEntry> Close(SoftwareRelease release, int month, string standardFormat,
        Func<SoftwareBatchTerms, SoftwareBatchTerms> renewal, Func<SoftwareRelease, SoftwareSystemSupport, bool> canRun = null)
    {
        var entries = new List<SoftwareContractEntry>();
        if (release.ProductLine is not { } line) return entries;
        foreach (var contract in line.Contracts)
        {
            if (contract.Status != SoftwareContractStatus.Active || month < contract.StartMonth || month <= contract.LastSettledMonth) continue;
            var terms = contract.Terms;
            bool renewed = false;
            long penalty = 0, income = 0;
            // A stop between two closes happened before contracts due at this close expired.
            if (month <= contract.EndMonth && (line.Retired || release.F09ServiceEnded || !GameManager.B07SoftwareDistributionAllowed(release, month)) ||
                month < contract.EndMonth && !Qualifies(release, terms,
                    terms.Buyer == null ? null : standardFormat, canRun, month))
            {
                contract.Status = SoftwareContractStatus.Breached;
                penalty = terms.BreachCharge;
            }
            else if (month >= contract.EndMonth)
            {
                var next = B05SoftwareContracts.B05AcceptsOrder(release, terms) ? renewal?.Invoke(terms) : null;
                if (next?.Id == terms.Id && ValidTerms(next, month) && B05SoftwareContracts.B05AcceptsOrder(release, next) && Qualifies(release, next, standardFormat, canRun, month))
                {
                    contract.Terms = terms = next;
                    contract.StartMonth = month;
                    contract.EndMonth = month + terms.Years * 12;
                    renewed = true;
                }
                else contract.Status = SoftwareContractStatus.Lost;
            }
            if (contract.Status == SoftwareContractStatus.Active)
            {
                // Allocate the discounted contract total over the term, carrying fractional yuan exactly.
                income = B05SoftwareContracts.B05MonthlyInstallment(contract, month);
            }
            contract.LastSettledMonth = month;
            entries.Add(new(terms.Id, income, penalty, renewed, contract.Status));
        }
        return entries;
    }

    private static bool ValidTerms(SoftwareBatchTerms terms, int month) => terms != null && month >= 0 &&
        !string.IsNullOrWhiteSpace(terms.Id) && RegionalMarket.Regions.Contains(terms.Region) &&
        terms.RequiredSystem != null && !string.IsNullOrWhiteSpace(terms.RequiredSystem.SystemId) && terms.RequiredSystem.MajorVersion >= 0 &&
        terms.Seats > 0 && terms.Years > 0 && terms.Years <= (int.MaxValue - month) / 12 && terms.BreachCharge >= 0 &&
        Enum.IsDefined(terms.MinimumSupport) && (terms.Buyer == null || FixF09SoftwareBusiness.IsOrganization(terms.Buyer.Value)) &&
        (terms.Pricing == SoftwareContractPricing.Seats && terms.Sites == 0 && terms.SeatsPerSite == 0 ||
            terms.Pricing == SoftwareContractPricing.Sites && terms.Sites > 0 && terms.SeatsPerSite > 0 &&
            terms.Sites == 1 + (terms.Seats - 1) / terms.SeatsPerSite) &&
        terms.ListUnitPrice >= 0 && terms.ListUnitPrice <= long.MaxValue /
            (decimal)(terms.Pricing == SoftwareContractPricing.Seats ? terms.Seats : terms.Sites) &&
        terms.Discount is >= 0 and <= 1;
}
