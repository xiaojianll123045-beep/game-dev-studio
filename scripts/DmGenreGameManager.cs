using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal void FreezeDmGenre(IEnumerable<DmGenreAudience> audiences, IEnumerable<DmGenreContact> contacts = null,
        IEnumerable<DmGenreSupply> supply = null)
    {
        if (DynamicMarketMonth is { } active)
            DmGenreMarket.BeginMonth(DynamicMarket.Genre, active.Month, audiences, contacts, supply);
    }

    internal void CloseDmGenre(IEnumerable<DmGenreExperience> experiences = null, IEnumerable<DmGenreRoute> routes = null,
        IEnumerable<DmGenreTrade> trades = null)
    {
        if (DynamicMarketMonth is { } active)
            DmGenreMarket.CloseMonth(DynamicMarket.Genre, active.Month, experiences,
                routes ?? DmGenreMarket.DefaultRoutes(DynamicMarket.Genre, CalendarYearAt(active.Month),
                    active.Seed, CommercialInternetAvailable()), trades);
    }

    internal DmGenreDemand ReadDmGenreDemand(string economyId, string cohortId, string genreId) =>
        DynamicMarketMonth is { } active
            ? DmGenreMarket.ReadDemand(DynamicMarket.Genre, active.Month, economyId, cohortId, genreId) : null;

    // Updates can complete before this month’s retail shelf freezes. In that case use
    // the last closed shelf to identify a work already participating in dynamic demand.
    internal bool UsesDmGenreDemand(GameProject work)
    {
        if (!HasIndustryCampaign || work?.ExistingDesktopId is not { Length: > 0 } productId) return false;
        if (DynamicMarketMonth?.Retail is { } retail)
            return retail.Managed.Any(item => item.Product == productId);
        var state = DynamicMarket.Genre;
        return state.ClosedMonth is int closed && state.Contacts.TryGetValue(closed, out var contacts)
            && contacts.Any(c => c.ProductId == productId && c.GenreId == work.Genre.ToString());
    }
}
