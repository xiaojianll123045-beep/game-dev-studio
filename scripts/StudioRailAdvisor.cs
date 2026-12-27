using System;
using System.Linq;

public partial class GameManager
{
    private IndustryCampaignData _railAdvisorDismissedCampaign;
    private int _railAdvisorDismissedMonth;

    private RailItem BuildRailAdvisor()
    {
        if (!HasIndustryCampaign || Kernel.InFlight.HasValue || Kernel.Interrupted || Kernel.Month <= 0 ||
            Kernel.Month != GameMonth) return null;

        var campaign = Industry;
        int month = Kernel.Month;
        bool Valid() => HasIndustryCampaign && ReferenceEquals(Industry, campaign) &&
            !Kernel.InFlight.HasValue && !Kernel.Interrupted && Kernel.Month == month && GameMonth == month &&
            (!ReferenceEquals(_railAdvisorDismissedCampaign, campaign) || _railAdvisorDismissedMonth != month);
        if (!Valid()) return null;

        var accounts = ReadAdvisorMarketAccounts(month);
        double total = accounts.Sum(row => row.Investment);
        var evidence = accounts.Where(row => row.WarrantsAlert(total))
            .OrderBy(row => row.Profit).ThenBy(row => row.Genre).FirstOrDefault();
        if (evidence == null) return null;

        var name = StoreprodText.GenreName(evidence.Genre);
        return new RailItem(("market-advisor", month), false, "advisor", "warning",
            Loc.TrF("rail.advisor_bubble_title", name), Summary, ShowDesktopMarketAdvisor, Valid, Dismiss);

        string Summary() => string.Join("\n",
            Loc.TrF("rail.advisor_accounts", MarketAdvisorDate(month), evidence.Titles,
                evidence.Investment, evidence.NetReceipts, evidence.Profit),
            Loc.Tr("rail.advisor_accounts_scope"),
            Loc.Tr("rail.advisor_bubble_cautious"),
            Loc.Tr("rail.advisor_bubble_aggressive"));

        void Dismiss()
        {
            if (!Valid()) return;
            _railAdvisorDismissedCampaign = campaign;
            _railAdvisorDismissedMonth = month;
            StudioMessagesChanged();
        }
    }
}
