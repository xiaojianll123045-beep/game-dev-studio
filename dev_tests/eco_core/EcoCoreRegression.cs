#if DEBUG
using System;
using System.Linq;
using WorldEconomy;

public partial class GameManager
{
    // Run only from the isolated replay after the transaction has committed.
    internal int EcoCoreAssertMonth(int expectedMonth)
    {
        var book = Industry.Economy;
        var closed = book?.Published;
        if (!HasIndustryCampaign || GameMonth != expectedMonth || Industry.LastMonth != expectedMonth ||
            Kernel.Month != expectedMonth || Kernel.InFlight.HasValue || Kernel.Interrupted ||
            closed?.Next.Closed != expectedMonth)
            throw new InvalidOperationException($"Incomplete industry month {expectedMonth}");

        var areas = EconomicRegionCatalog.ActiveIds.Select(Enum.Parse<WorldEconomy.Area>).ToArray();
        if (closed.Regions.Length != areas.Length || closed.Next.Regions.Length != areas.Length ||
            areas.Any(a => closed.Regions.Count(r => r.Next.Area == a) != 1 ||
                           closed.Next.Regions.Count(r => r.Area == a) != 1))
            throw new InvalidOperationException($"Missing or duplicated regional close in {expectedMonth}");
        if (book.Pending.Any(v => v.Id.Close <= expectedMonth) ||
            closed.Applied.Any(v => v.Id.Close != expectedMonth) ||
            closed.Applied.Select(v => v.Id).Distinct().Count() != closed.Applied.Length)
            throw new InvalidOperationException($"Unsettled or duplicate regional receipts in {expectedMonth}");

        int pending = book.Pending.Count, news = book.News.Count;
        CloseWorldEconomy();
        if (!ReferenceEquals(closed, book.Published) || pending != book.Pending.Count || news != book.News.Count)
            throw new InvalidOperationException($"Repeated regional settlement in {expectedMonth}");
        return areas.Length;
    }
}
#endif
