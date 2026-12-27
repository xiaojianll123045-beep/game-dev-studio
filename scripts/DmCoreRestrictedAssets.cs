using System.Linq;

public partial class GameManager
{
    // Escrow leaves the operating wallet but remains an asset of the party that funded it.
    private decimal DmCoreRestrictedAssets(string companyId)
    {
        if (!HasIndustryCampaign) return 0m;
        var business = DynamicMarket.Business;
        decimal procurement = business.Institutions.ContainsKey(companyId) ? 0m : business.Licenses.Values
            .Where(row => row.BuyerId == companyId && row.End == DmBusinessEnd.None)
            .Sum(row => (decimal)row.EscrowCents);
        return (DmSurveyRestrictedCash(companyId) + procurement) / 100m;
    }
}
