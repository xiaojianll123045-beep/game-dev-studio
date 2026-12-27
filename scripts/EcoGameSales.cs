using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

internal sealed record EcoAudienceCount(int Users, int Repeats);
internal sealed record EcoRefund(string Event, int Month, int SourceMonth, int Line, long Cents, long UnmappedCents = 0);

internal sealed partial record GameSalesReceipt
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EcoAudienceCount EcoAudience { get; init; }
    [JsonIgnore] internal Dictionary<int, int> EcoDenied { get; init; }
    [JsonIgnore] public int EcoUniqueUsers => EcoAudience?.Users ?? 0;
    [JsonIgnore] public int EcoRepeatUnits => EcoAudience?.Repeats ?? 0;
}

internal sealed partial class GameSalesAccount
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<EcoRefund> EcoRefunds { get; set; }
}

internal static class EcoGameSales
{
    // Round the cumulative estimate, so splitting a sale across months does not change its audience.
    internal static long Users(double[] counts) => (long)Math.Round(ConsumerChoice.DistinctHouseholds(
        counts[0], counts[1], counts[2]), MidpointRounding.AwayFromZero);

    internal static long Cents(int count, double price) => checked((long)decimal.Round(
        count * (decimal)price * 100, 0, MidpointRounding.AwayFromZero));

    internal static int Affordable(int requested, double price, long available)
    {
        if (requested <= 0 || available <= 0 || !double.IsFinite(price) || price <= 0 || price > int.MaxValue) return 0;
        decimal ticket = (decimal)price * 100;
        return ticket < 1 ? 0 : (int)Math.Min(requested, decimal.Floor(available / ticket));
    }

    internal static string Key(string work, int month, int line) => FormattableString.Invariant($"game/{work}/{month}/{line}");

    internal static GameProject Root(GameProject game)
    {
        for (int depth = 0; depth < 64 && game.PostRelease == PostReleaseType.Port && game.BaseProject != null; depth++)
            game = game.BaseProject;
        return game;
    }
}

public partial class GameDevManager
{
#if DEBUG
    private sealed record EcoSalesRegion(string SellerEconomy, bool HasRoute, double RouteDevices, double Population,
        double Opening, double AtlasCoverage, bool CanAdapt, double InstalledHouseholds, double RawAccess,
        double ReachLimit, double OrganicReach, double Price, double[] Funds, double[] ActiveByIncome,
        double[] AffordableByIncome, double Award = 0, int Orders = 0);

    private sealed class EcoShelfRow
    {
        public bool Listed { get; set; }
        public bool Compatible { get; set; }
        public double CompatibleDevices { get; set; }
        public bool Reachable { get; set; }
        public bool Archived { get; set; }
        public string Seller { get; set; }
        public long WorkSerial { get; set; }
        public int ReleaseMonth { get; set; }
        public string Platform { get; set; }
        public double ProductionCost { get; set; }
        public double CumulativeDeveloperCash { get; set; }
        public decimal SaleWalletCredit { get; set; }
        public decimal OriginalSharePaid { get; set; }
        public decimal EngineRoyaltyPaid { get; set; }
        public decimal WalletNet { get; set; }
        public decimal? GroupNetThisMonth { get; set; }
        public string Payee { get; set; }
        public List<int> EarnedMonths { get; set; }
        public double ReachableHouseholds { get; set; }
        public double ReachableOpportunities { get; set; }
        public double OrganicImpressions { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, EcoSalesRegion> RegionalFunnel { get; set; }
        public double ReferenceDemand { get; set; }
        public double SalePrice { get; set; }
        public long ConsolePaid { get; set; }
        public double ImmediateDeveloperCash { get; set; }
        public double DeferredNet { get; set; }
        public bool CheckedOut { get; set; }
        public double Award { get; set; }
        public long Orders { get; set; }
        public long Stockout { get; set; }
        public long Pirated { get; set; }
        public long Used { get; set; }
        public long Refunds { get; set; }
        public long HouseholdDenied { get; set; }
        public long PaymentShortfall { get; set; }
        public long LaunchOrdered { get; set; }
        public double LaunchMediaCost { get; set; }
        public long Reordered { get; set; }
        public double ReorderCost { get; set; }
        public long InTransit { get; set; }
        public long OnHand { get; set; }
        public long DealerStock { get; set; }
        public long PhysicalPaid { get; set; }
        public long Arrived { get; set; }
        public string Agreement { get; set; }
        public string Producer { get; set; }
        public string Contractor { get; set; }
        public long Paid { get; set; }
        public double Gross { get; set; }
        public double Net { get; set; }
    }
    private readonly Dictionary<int, Dictionary<string, EcoShelfRow>> _ecoShelf = new();
    private EcoShelfRow EcoShelf(int month, string work)
    {
        if (!_ecoShelf.TryGetValue(month, out var rows))
        {
            foreach (int previous in _ecoShelf.Keys.Where(m => m < month - 1 || m > month + 1).ToArray()) _ecoShelf.Remove(previous);
            _ecoShelf[month] = rows = new(StringComparer.Ordinal);
        }
        if (!rows.TryGetValue(work, out var row)) rows[work] = row = new();
        return row;
    }
    private readonly Dictionary<int, double> _ecoFrameDevices = new();
    internal void EcoObservePayout(int month, AIStudio owner, AIStudio.AIGameRelease game, int earned,
        StudioWallet opening, StudioWallet credited, StudioWallet shared)
    {
        if (CompetitorAI.GetRivalWorkId(owner, game) is not { } work) return;
        var row = EcoShelf(month, work);
        row.WorkSerial = game.WorkSerial;
        row.Payee = owner.Name;
        row.Archived = owner.HistoricalSalesBeneficiary;
        row.CumulativeDeveloperCash = game.MarketSales.Paid;
        row.SaleWalletCredit += credited.ChangeFrom(opening);
        row.OriginalSharePaid -= shared.ChangeFrom(credited);
        row.EngineRoyaltyPaid -= owner.Wallet.ChangeFrom(shared);
        row.WalletNet += owner.Wallet.ChangeFrom(opening);
        row.GroupNetThisMonth = game.MarketSales.Account?.GroupNetByMonth?.GetValueOrDefault(month);
        (row.EarnedMonths ??= new()).Add(earned);
        if (EcoChannelObservation.Enabled)
        {
            var receipt = game.MarketSales.Account?.Receipts.LastOrDefault(entry => entry.Month == earned);
            _gm.EcoChannels.Payout(work, _gm.GameRegionRivalOwner(owner.Name), earned, month,
                credited.ChangeFrom(opening), owner.Wallet.ChangeFrom(opening), receipt?.Trade);
        }
    }
    internal object EcoSalesTrace(int month) => new { month, frameOpened = _ecoFrameDevices.ContainsKey(month),
        devices = _ecoFrameDevices.TryGetValue(month, out double count) ? count : (double?)null,
        titles = _ecoShelf.GetValueOrDefault(month) };
#endif

    private double[] EcoOwnership(GameProject game, GameSalesAccount account, string region)
    {
        var counts = new double[3];
        void Include(GameSalesAccount book)
        {
            if (book == null) return;
            foreach (var receipt in book.Receipts)
            {
                if (receipt.Trade is { } trade)
                {
                    foreach (var row in trade.Lines)
                        if (row.Region == region && (uint)row.Sku.Form < 3) counts[(int)row.Sku.Form] += row.Paid + (double)row.Used;
                }
                else if (receipt.RegionalTrades != null)
                    foreach (var row in receipt.RegionalTrades)
                        if (row.Region == region && (uint)row.Platform < 3) counts[(int)row.Platform] += Math.Max(0, row.Units - row.Pirated);
            }
        }
        Include(account);
        var root = EcoGameSales.Root(game);
        if (Projects.Contains(game))
            foreach (var sibling in Projects)
                if (sibling.Market != account && EcoGameSales.Root(sibling) == root) Include(sibling.Market);
        return counts;
    }

    private EcoAudienceCount EcoAudienceDelta(GameProject game, GameSalesAccount account, GameTradeLine[] lines, PriceModel model)
    {
        int users = 0, copies = 0;
        foreach (var group in lines.Where(l => l.Paid > 0 && (uint)l.Sku.Form < 3).GroupBy(l => l.Region))
        {
            var counts = EcoOwnership(game, account, group.Key);
            long before = EcoGameSales.Users(counts);
            foreach (var line in group)
            {
                counts[(int)line.Sku.Form] += line.Paid;
                copies += line.Paid;
            }
            users += (int)(EcoGameSales.Users(counts) - before);
        }
        return new(users, model == PriceModel.BuyToPlay ? copies - users : 0);
    }

    internal static void EcoChargeGame(GameManager manager, GameProject game, GameSalesReceipt receipt)
    {
        var lines = receipt.Trade.Lines;
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (receipt.EcoDenied?.TryGetValue(i, out int denied) == true)
                manager.ObserveHouseholdDenial(line.Region, receipt.Month, HouseholdUse.Games,
                    EcoGameSales.Key(game.DesktopId, receipt.Month, i), denied, EcoGameSales.Cents(1, line.Price));
            if (line.Paid + line.Refunds == 0) continue;
            long gross = EcoGameSales.Cents(line.Paid + line.Refunds, line.Price);
            manager.ChargeHousehold(line.Region, receipt.Month, HouseholdUse.Games,
                EcoGameSales.Key(game.DesktopId, receipt.Month, i), gross, gross - EcoGameSales.Cents(line.Paid, line.Price), line.Sku.Form);
        }
    }
}

public partial class GameManager
{
    internal int EcoServiceSales(GameProject game, int requested, double price, string key, Dictionary<string, long> receipts)
    {
        if (requested <= 0) return 0;
        var regions = game.Market?.Receipts.SelectMany(r => r.RegionalTrades ?? [])
            .Where(t => t.Units > 0).GroupBy(t => t.Region).OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Sum(t => (double)t.Units)) ?? new();
        if (regions.Remove(EconomicRegionCatalog.LegacyEmergingId, out double legacyUnits))
            foreach (string region in EconomicRegionCatalog.EmergingIds)
                regions[region] = regions.GetValueOrDefault(region) +
                    legacyUnits * EmpireRegionalEconomyData.MarketShare(region, CalendarYearAt(GameMonth));
        if (regions.Count == 0) regions.Add(HomeRegion, 1);
        int[] counts = GameTradeMath.Split(requested, regions.Values.ToArray());
        int index = 0, sold = 0;
        foreach (var region in regions.Keys)
        {
            int desired = counts[index++];
            int units = EcoGameSales.Affordable(desired, price, HouseholdAvailableCents(region, GameMonth, HouseholdUse.Services));
            if (desired > units && price >= .01)
                ObserveHouseholdDenial(region, GameMonth, HouseholdUse.Services, key, desired - units, EcoGameSales.Cents(1, price));
            if (units == 0) continue;
            long cents = EcoGameSales.Cents(units, price);
            ChargeHousehold(region, GameMonth, HouseholdUse.Services, key, cents);
            receipts?.Add(region, cents);
            sold += units;
        }
        return sold;
    }

    internal float EcoRefundGame(GameProject game, string eventId, float amount)
    {
        if (!HasIndustryCampaign) return amount;
        if (game.Market is not { } book) return 0;
        var ledger = book.EcoRefunds ??= new();
        if (ledger.Any(row => row.Event == eventId)) return 0;
        long remaining = EcoGameSales.Cents(1, amount);
        // Only newly charged receipts have an audience stamp. Never credit a migrated opening balance.
        foreach (var receipt in book.Receipts.AsEnumerable().Reverse())
        {
            if (receipt.EcoAudience == null || receipt.Pricing?.Model != PriceModel.BuyToPlay || receipt.Trade == null) continue;
            var lines = receipt.Trade.Lines;
            for (int i = 0; i < lines.Length && remaining > 0; i++)
            {
                var line = lines[i];
                long available = EcoGameSales.Cents(line.Paid, line.Price) - ledger.Where(r => r.SourceMonth == receipt.Month && r.Line == i).Sum(r => r.Cents);
                if (available <= 0) continue;
                long credit = Math.Min(remaining, available);
                string key = EcoGameSales.Key(game.DesktopId, receipt.Month, i);
                RefundHousehold(line.Region, GameMonth, HouseholdUse.Games, $"{key}/refund/{eventId}", credit);
                DmRetailRefund(key, $"{key}/refund/{eventId}", credit, revoke: true);
                ledger.Add(new(eventId, GameMonth, receipt.Month, i, credit));
                remaining -= credit;
            }
            if (remaining == 0) break;
        }
        if (remaining > 0) ledger.Add(new(eventId, GameMonth, -1, -1, 0, remaining));
        return (EcoGameSales.Cents(1, amount) - remaining) / 100f;
    }
}
