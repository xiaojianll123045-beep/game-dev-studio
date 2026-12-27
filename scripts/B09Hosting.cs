using System;
using System.Linq;

internal static partial class FixF18Rules
{
    internal static bool B09HostingDelivered(double servedFraction) => servedFraction >= Rules.B09MinimumHostingFraction;

    internal static bool B09CanExpand(ServerTier tier, bool networkReady, bool broadband, int overloadMonths, long arrears) =>
        networkReady && tier.CanUpgrade() && (tier == ServerTier.None ||
            broadband && arrears == 0 && overloadMonths >= Rules.B09ExpansionOverloadMonths);

    internal static int B09ObserveServerLoad(int previous, int demand, int capacity) =>
        capacity > 0 && demand > capacity ? Math.Min(previous, Rules.B09ExpansionOverloadMonths) + 1 : 0;
}

public sealed partial class CompetitorEntrantCommerce
{
    public int B09ServerOverloadMonths { get; set; }
    public int B09LastServerDemand { get; set; }
}

public partial class GameManager
{
    internal bool HostingTierAvailable(ServerTier tier) => tier != ServerTier.Cloud ||
        EraOnline && WorldTechnology.IsAvailable("virt");

    private int B09RivalServerOrder(CompetitorEntrantCommerce commerce, double available)
    {
        if (!FixF18Rules.B09CanExpand(commerce.Server, F18NetworkGamesAvailable, EraOnline,
            commerce.B09ServerOverloadMonths, commerce.F18ServerArrears)) return 0;
        var next = ServerData.NextTier(commerce.Server);
        if (!HostingTierAvailable(next)) return 0;
        int price = ServerData.Data[next].PurchaseCost;
        if (commerce.Server == ServerTier.None) return available >= price ? price : 0;
        int nextCapacity = FixF18Rules.Capacity(next, EraOnline, IndustryYear);
        int operatingFee = ServerData.Quote(next, commerce.B09LastServerDemand, capacity: nextCapacity).Fee;
        return available >= (long)price + operatingFee ? price : 0;
    }

    private int B09RivalServerDemand(IndustryRivalFirm firm, AIStudio studio, int gameDemand)
    {
        var commerce = firm.EntrantCommerce;
        bool store = EntrantStoreOperating(commerce, GameMonth - 1);
        double extra = SoftwareHostedUnits(MarketOwner(studio.Name), GameMonth) + commerce.Channels.Trials
            .Where(pair => pair.Value.LastOperated == GameMonth - 1)
            .Sum(pair => pair.Value.Customers * FixF18Rules.CommerceLoad(pair.Key, store));
        return (int)Math.Clamp(gameDemand + Math.Ceiling(extra), 0, int.MaxValue);
    }
}
