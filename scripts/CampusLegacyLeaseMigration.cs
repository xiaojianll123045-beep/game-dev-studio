using System.Linq;
using WorldEconomy;

public partial class GameManager
{
    private static void MigrateLegacyConstructionLets(IndustryCampaignData state, CampusTitle site, int month)
    {
        if (!site.Let && site.LetLevels.Count == 0) return;

        double rate = LegacyConstructionRentPerArea(state, site.Region);
        double location = BuildRules.Sites[site.Location];
        void AddLease(int level, double area)
        {
            var existing = site.Rentals.Find(r => r.Level == level && r.Room == 0);
            if (existing?.Active == true) return;
            if (existing != null) site.Rentals.Remove(existing);
            site.Rentals.Add(CampusLeaseTerms.FromLegacy(level, month, site.HostLeaseEnds, area * rate * location, area));
        }
        if (site.Let)
        {
            double area = site.Facts.Floors.Sum(floor => floor.Area);
            if (area <= 0) area = CampusBoundary.Area(site.Boundary);
            AddLease(0, area);
        }
        else
        {
            foreach (var floor in site.Facts.Floors.Where(floor => site.LetLevels.Contains(floor.Id)))
                AddLease(floor.Id, floor.Area);
        }
        site.Let = false;
        site.LetLevels.Clear();
    }

    private static double LegacyConstructionRentPerArea(IndustryCampaignData state, string region)
    {
        // The live GameManager still owns the previous game while the save is being validated.
        var publication = state.Economy?.Published;
        var area = EconomyArea(region);
        var close = publication?.Regions.FirstOrDefault(row => row.Next.Area == area);
        double fallback = CR.LeasePerArea * (EmpireRules.Value.Regions.First(row => row.Id == region).Labor * (double)(close?.Next.RentIndex ?? 1));
        var quote = close?.Factors.FirstOrDefault(row => row.Factor == Factor.LeaseM2Month && row.Quantity > 0 && row.UnitPrice is > 0);
        if (quote == null) return fallback;

        int period = publication.Next.Closed;
        decimal? premium = state.Campus.Construction.MarketBasis.Find(row => row.Close == period && row.Region == region && row.Kind == "lease")?.Premium;
        if (!premium.HasValue)
        {
            var locations = state.Campus.Construction.Titles.Where(title => title != null && title.Region == region)
                .GroupBy(title => "campus/" + title.Id).ToDictionary(group => group.Key, group => group.First().Location);
            premium = publication.Applied.Where(voucher => voucher.Area == area && voucher.Id.Close == period &&
                    voucher.Id.Actor == "player" && voucher.Id.Business == "lease" && voucher.Entry is FactorBill bill &&
                    bill.Factor == Factor.LeaseM2Month && locations.ContainsKey(voucher.Id.Document))
                .Sum(voucher => {
                    decimal gross = ((FactorBill)voucher.Entry).Gross;
                    return gross - gross / (decimal)BuildRules.Sites[locations[voucher.Id.Document]];
                });
        }
        decimal regional = (quote.Gross - premium.Value) / quote.Quantity;
        return regional > 0 ? (double)regional : fallback;
    }
}
