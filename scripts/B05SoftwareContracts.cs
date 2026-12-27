using System;
using System.Linq;

internal static class B05SoftwareContracts
{
    internal static bool B05AcceptsOrder(SoftwareRelease release, SoftwareBatchTerms terms) =>
        release.F09AcceptEnterprise && (terms.Pricing != SoftwareContractPricing.Sites || release.F09AcceptSites) &&
        (release.B05HostingCapacity > 0 || FixF09SoftwareBusiness.HostingWeight(release.Plan) <= 0);

    internal static SoftwareBatchTerms B05RenewalQuote(SoftwareMarketProduct listing, SoftwareBatchTerms old, int year, int month,
        string format)
    {
        var release = listing.Release;
        if (!B05AcceptsOrder(release, old)) return null;
        // Renew the same deployment and seat band. The buyer can retender when the new price exceeds its budget.
        var buyer = old.Buyer ?? MarketBuyer.SmallBusiness;
        var request = FixF09SoftwareBusiness.Request(new(old.Region, (SoftwareCategory)release.Plan.Genre, buyer,
            old.RequiredSystem, SoftwareMarket.Count(release.Plan.Features), release.Plan.ProductLine.PriceBand, old.Form), year, month, format) with
        {
            Pricing = old.Pricing,
            SeatsPerSite = old.SeatsPerSite,
            ExtensionLanguage = old.ExtensionLanguage,
            RequiresCompliance = old.RequiresCompliance,
            MinimumSupport = old.MinimumSupport
        };
        if (!FixF09SoftwareBusiness.B05CanBid(release, request, listing.PriceTier, month)) return null;
        return FixF09SoftwareBusiness.Terms(release, request, listing.PriceTier, old.Id, old.Seats) with { Form = old.Form };
    }

    internal static long B05MonthlyInstallment(SoftwareBatchContract contract, int month)
    {
        decimal total = FixF09SoftwareBusiness.ContractValue(contract.Terms);
        int elapsed = month - contract.StartMonth;
        int duration = contract.EndMonth - contract.StartMonth;
        return (long)(decimal.Floor(total * (elapsed + 1) / duration) - decimal.Floor(total * elapsed / duration));
    }

    internal static long B05ServiceCredit(long installment, double actual, double target, double fullCreditShortfall) =>
        (long)decimal.Floor(installment * Math.Clamp(((decimal)target - (decimal)actual) / (decimal)fullCreditShortfall, 0, 1));
}

public partial class GameManager
{
    private void B05CollectSoftwareContracts(SoftwareRelease release, int month, bool player)
    {
        var line = release.ProductLine;
        bool hosted = FixF09SoftwareBusiness.HostingWeight(release.Plan) > 0;
        foreach (var contract in line.Contracts.Where(c => c.Status == SoftwareContractStatus.Active && c.LastSettledMonth == month))
        {
            long income = B05SoftwareContracts.B05MonthlyInstallment(contract, month);
            if (hosted && line.Regions.TryGetValue(contract.Terms.Region, out var account) && account.LastMonth == month)
            {
                var rules = FixF09SoftwareBusiness.Rules;
                double promised = rules.SupportTiers[(int)contract.Terms.MinimumSupport].Target;
                long credit = B05SoftwareContracts.B05ServiceCredit(income, account.F09Availability, promised, rules.B05FullCreditShortfall);
                contract.B05ServiceCredits += credit;
                income -= credit;
            }
            line.ContractReceipts += income;
            if (income > 0) RecordSoftwareLineCash(release, month, income, player, "software.line.contract_receipt",
                FormattableString.Invariant($"contract/{month}/{contract.Terms.Id}"));
        }
    }
}
