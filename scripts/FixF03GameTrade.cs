using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal enum GameTradeRoute { DirectDigital, DigitalStore, DirectPhysical, Retail }
internal enum GameTradeMix { Automatic, PhysicalOnly, DigitalOnly }

internal sealed record GameMediaTerms(double Cost, int Minimum, int Lead, double License, double PlatformRate);
internal sealed class GameTradeRules
{
    internal static GameTradeRules Settings => Loaded.Value;
    private static readonly Lazy<GameTradeRules> Loaded = new(() => JsonSerializer.Deserialize<GameTradeRules>(
        Godot.FileAccess.GetFileAsString("res://data/fix_f03_sales.json"), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
        ?? throw new JsonException("Missing game trade settings"));

    public int DigitalYear { get; init; }
    public double DigitalAdoptionYears { get; init; }
    public double MinimumPhysicalShare { get; init; }
    public double PcMinimumPhysicalShare { get; init; }
    public double RetailRate { get; init; }
    public double B01StoreDeliveryReserve { get; init; }
    public double DirectDeliveryRate { get; init; }
    public double DirectDeliveryPerCopy { get; init; }
    public double MaxPlatformRate { get; init; }
    public double DealerReserve { get; init; }
    public double DealerReturnFraction { get; init; }
    public int DealerProtectionMonths { get; init; }
    public double ReorderDemandFraction { get; init; }
    public double LaunchOrderFraction { get; init; }
    public double UsedTradeInFraction { get; init; }
    public int UsedTradeInMonths { get; init; }
    public double UsedDiscount { get; init; }
    public double UsedSubstitution { get; init; }
    public Dictionary<IndustryMedium, GameMediaTerms> Media { get; init; }
}

internal sealed record GameTradeSku(Platform Form, bool Model, IndustryMedium Medium, string ModelId = null);
internal sealed record GameMediaBatch(GameTradeSku Sku, int Ordered, int Arrives, int Units, double Manufacturing,
    double License, string Licensee);
internal sealed record GameMediaOrder(GameMediaBatch Batch, string Reason, int Revision = 0)
{
    internal double Total => Batch == null ? 0 : Batch.Manufacturing + Batch.License;
}
internal sealed record GameMediaDisposal(string ProjectId, GameTradeSku Sku, int Units, int Available, string Reason);
internal sealed record GameRoyaltyQuote(string ModelId, double Published, double Proposed, string Reason);
internal sealed record GameTradePolicyQuote(string ProjectId, GameTradeMix Mix, bool AutoReorder, string Reason);
internal sealed record GameDealerStock(GameTradeSku Sku, string Region, string Dealer, int Units, int Shipped,
    double ProtectedPrice, double WholesaleRate);
internal sealed record GameDealerAdjustment(GameTradeSku Sku, string Region, string Dealer, int Returned, double Allowance);
internal sealed record GameTradeLine(GameTradeSku Sku, string Region, GameTradeRoute Route, string ChannelOwner,
    string PlatformOwner, double ChannelRate, double PlatformRate, int Paid, int Pirated, int Refunds, int Used,
    int Stockout, double Price, double Gross, double ChannelFee, double PlatformFee, double Delivery, double Net,
    int Preorders = 0, string ImportSource = null)
{
    [JsonIgnore] internal ConsumerLineSource ConsumerSource { get; init; }
    [JsonIgnore] internal string DmOfferKey { get; init; }
    [JsonIgnore] internal DmRetailLegacyBuyer[] DmLegacyBuyers { get; init; }
    [JsonIgnore] internal ConsumerTradeAuthorization[] ConsumerAuthorizations { get; init; }
    [JsonIgnore] public int Units => Paid + Pirated;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ConsumerPaymentShortfall { get; init; }
    public decimal RetailTax { get; init; }
    public int? B01RegionalContractSigned { get; init; }
    public string B01System { get; init; }
    public int B01SystemMajor { get; init; }
    public bool B01SystemRoyalty { get; init; }
    public string B01Device { get; init; }
    public int B01StoreDelivered { get; init; }
    [JsonIgnore] public double B01DeliveryShortfall => GameTradeMath.Money(Math.Max(0,
        Delivery - (GameTradeMath.Money(Paid * Price) - (double)RetailTax - ChannelFee - PlatformFee)));
}
internal sealed record GameTradeClose(GameTradeLine[] Lines, GameDealerAdjustment[] DealerAdjustments,
    double DealerDue, double DealerPaid)
{
    [JsonIgnore] public double Net => Math.Max(0, Lines.Sum(l => l.Net) - DealerPaid);
}

internal sealed record GameUsedStock(GameTradeSku Sku, string Region, int AvailableFrom, int Units);
internal sealed record GamePhysicalStock(GameTradeSku Sku, int Units);
internal sealed record GameTradeInventory
{
    public bool AutoReorder { get; init; } = true;
    public GameTradeMix Mix { get; init; }
    public IndustryMedium? GenericConsoleMedium { get; init; }
    public IndustryMedium? GenericPcMedium { get; init; }
    public double? SignedModelRate { get; init; }
    public Dictionary<string, double> DealerBalances { get; init; } = new(StringComparer.Ordinal);
    public int PreordersFilled { get; init; }
    public List<GameMediaBatch> Orders { get; init; } = new();
    public List<GamePhysicalStock> Scrapped { get; init; } = new();
    public List<GamePhysicalStock> Stock { get; init; } = new();
    public List<GameDealerStock> Dealers { get; init; } = new();
    public List<GameUsedStock> Used { get; init; } = new();

    internal GameTradeInventory Copy() => this with { Orders = new(Orders), Stock = new(Stock), Dealers = new(Dealers),
        Used = new(Used), Scrapped = new(Scrapped), DealerBalances = new(DealerBalances, StringComparer.Ordinal) };

    internal int OnHand(GameTradeSku sku) => Stock.Find(s => s.Sku == sku)?.Units ?? 0;

    internal void MoveStock(GameTradeSku sku, int change)
    {
        int current = OnHand(sku);
        int total = checked(current + change);
        Stock.RemoveAll(s => s.Sku == sku);
        if (total > 0) Stock.Add(new(sku, total));
    }

    internal void Deliver(int month, int lastClosed)
    {
        foreach (var batch in Orders.Where(b => b.Arrives > lastClosed && b.Arrives <= month))
            MoveStock(batch.Sku, batch.Units);
    }

    internal int Pipeline(GameTradeSku sku, int month) => (int)Math.Min(int.MaxValue,
        Orders.Where(b => b.Sku == sku && b.Arrives > month).Sum(b => (long)b.Units));
}

internal static class GameTradeMath
{
    internal static double Money(double amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    internal static int[] Split(int units, IReadOnlyList<double> weights)
    {
        int[] pieces = new int[weights.Count];
        double total = weights.Sum();
        if (units <= 0 || total <= 0) return pieces;
        var quotas = weights.Select((weight, index) => (Index: index, Exact: units * (weight / total))).ToArray();
        foreach (var q in quotas) pieces[q.Index] = (int)Math.Floor(q.Exact);
        foreach (var q in quotas.OrderByDescending(q => q.Exact - pieces[q.Index]).Take(units - pieces.Sum())) pieces[q.Index]++;
        return pieces;
    }

    internal static GameTradeLine Settle(GameTradeSku sku, string region, GameTradeRoute route, string channel,
        string holder, double channelRate, double licenseRate, int paid, int piracy, int refunds, int used, int stockout,
        double price, double revenueShare, double deliveryRate, double deliveryPerCopy, int preorders = 0, decimal retailTax = 0)
    {
        double gross = Money((paid + (double)refunds) * price);
        double received = Money(paid * price) - (double)retailTax;
        double fee = Math.Min(received, Money(received * channelRate));
        double license = Math.Min(received - fee, Money((received - fee) * licenseRate));
        double delivery = Money(received * deliveryRate + paid * deliveryPerCopy);
        return new(sku, region, route, channel, holder, channelRate, licenseRate, paid, piracy, refunds, used, stockout,
            price, gross, fee, license, delivery, Money(Math.Max(0, received - fee - license - delivery) * revenueShare), preorders) { RetailTax = retailTax };
    }

    internal static GameDealerAdjustment Markdown(GameDealerStock shelf, double price, int month, GameTradeRules rules)
    {
        if (month - shelf.Shipped > rules.DealerProtectionMonths || price >= shelf.ProtectedPrice) return null;
        int returned = price == 0 ? shelf.Units : (int)Math.Floor(shelf.Units * rules.DealerReturnFraction);
        double allowance = Money((shelf.Units - returned) * (shelf.ProtectedPrice - price) * shelf.WholesaleRate);
        return new(shelf.Sku, shelf.Region, shelf.Dealer, returned, allowance);
    }

    internal static int UsedSales(int available, int demand, GameTradeRules rules) =>
        Math.Min(available, (int)Math.Floor(demand * rules.UsedSubstitution * rules.UsedDiscount));
}

internal sealed partial class GameSalesAccount
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public GameTradeInventory TradeInventory { get; set; }
}

internal sealed partial record GameSalesReceipt
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public GameTradeClose Trade { get; init; }
    [JsonIgnore] internal GameTradeInventory NextTradeInventory { get; init; }
}

public partial class GameProject
{
    internal GameTradeInventory TradeInventoryBeforeRelease { get; set; }
}

public sealed partial class IndustryRivalFirm
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<int, double> GamePlatformRates { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public GameTradeIncomeBook GameMediaIncome { get; set; }
}

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, double> GamePlatformRates { get; set; }
}

public sealed partial class GameTradeIncomeBook
{
    public GameTradeIncomeMonth Current { get; set; } = new();
    public GameTradeIncomeMonth Prior { get; set; } = new();

    internal GameTradeIncomeMonth For(int month)
    {
        if (Current.Month == month) return Current;
        Prior = Current;
        return Current = new() { Month = month };
    }

    internal GameTradeIncomeMonth Read(int month) => Current.Month == month ? Current : Prior.Month == month ? Prior : new();
}

public sealed class GameTradeIncomeMonth
{
    public int Month { get; set; } = -1;
    public double StoreFees { get; set; }
    public double MediaFees { get; set; }
    public long LicensedCopies { get; set; }
    public long StoreOrders { get; set; }
    public long ExternalStoreOrders { get; set; }
}

public sealed partial class IndustryCommerceState
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public GameTradeIncomeBook GameTradeIncome { get; set; }
}
