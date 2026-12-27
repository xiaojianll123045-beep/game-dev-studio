using System;
using System.Collections.Generic;
using System.Linq;

public readonly record struct AdTradeTotal(decimal Gross, double Units);

public sealed class AdMarketMonth
{
    public decimal GrossReceipts { get; set; }
    public Dictionary<GameAdAudience, double> Booked { get; set; } = new();
    public Dictionary<GameGenre, AdTradeTotal> ComparableTrades { get; set; } = new();
}

public sealed class AdMarketState
{
    private const decimal ServiceCommission = .15m;
    private const decimal FixedCostPerUnit = 44_000m;
    private const decimal SetupCostPerUnit = FixedCostPerUnit;

    // Contract processing capacity, not a count of founded legal companies.
    public long ServiceCapacity { get; set; }
    public int LastSettledMonth { get; set; } = -1;
    public decimal LastRevenue { get; set; }
    public decimal LastMediaReceipts { get; set; }
    public decimal LastFixedCost { get; set; }
    public decimal LastUncoveredFixedCost { get; set; }
    public decimal LastSetupCost { get; set; }
    public decimal ServiceCash { get; set; }
    public long Entered { get; set; }
    public long Exited { get; set; }
    public Dictionary<int, AdMarketMonth> Months { get; set; } = new();
    public Dictionary<int, Dictionary<GameGenre, AdTradeTotal>> SettledTrades { get; set; } = new();

    private AdMarketMonth Book(int month)
    {
        if (!Months.TryGetValue(month, out var book)) Months.Add(month, book = new());
        return book;
    }

    internal double BookedSlots(int month, GameAdAudience audience)
    {
        if (!Months.TryGetValue(month, out var book)) return 0;
        double booked = 0;
        foreach (var pair in book.Booked)
            booked += pair.Value * (pair.Key == audience ? 1 :
                audience == GameAdAudience.Broad || pair.Key == GameAdAudience.Broad ? .55 : .2);
        return booked;
    }

    internal void Record(int paidMonth, int slotMonth, GameGenre genre, GameAdAudience audience, decimal fee, double units)
    {
        Book(paidMonth).GrossReceipts += fee;
        var slot = Book(slotMonth);
        slot.Booked[audience] = slot.Booked.GetValueOrDefault(audience) + units;
        // Benchmarks compare the same genre and standard audience across advertisers and months.
        if (audience != FixF04GamePromotion.Audience(genre)) return;
        var trade = slot.ComparableTrades.GetValueOrDefault(genre);
        slot.ComparableTrades[genre] = new(trade.Gross + fee, trade.Units + units);
    }

    internal void CloseBefore(int currentMonth)
    {
        int through = currentMonth - 1;
        if (through <= LastSettledMonth) return;
        // A legacy save starts with its latest trading month.
        if (LastSettledMonth < 0)
            LastSettledMonth = (Months.Count == 0 ? through : Math.Min(through, Months.Keys.Min())) - 1;
        for (int month = LastSettledMonth + 1; month <= through; month++)
        {
            Months.Remove(month, out var book);
            if (book?.ComparableTrades is { Count: > 0 } trades) SettledTrades[month] = trades;
            decimal gross = book?.GrossReceipts ?? 0;
            LastRevenue = gross * ServiceCommission;
            LastMediaReceipts = gross - LastRevenue;
            LastFixedCost = ServiceCapacity * FixedCostPerUnit;
            decimal available = ServiceCash + LastRevenue;
            LastUncoveredFixedCost = Math.Max(0, LastFixedCost - available);
            ServiceCash = Math.Max(0, available - LastFixedCost);
            LastSetupCost = 0;

            // Operating receipts must cover ongoing cost before expanding. Credit-free entry
            // pays the setup bill and retains one month of running costs for the added capacity.
            long selfFinancing = (long)decimal.Floor(LastRevenue / FixedCostPerUnit);
            if (selfFinancing > ServiceCapacity)
            {
                long funded = (long)decimal.Floor(ServiceCash / (SetupCostPerUnit + FixedCostPerUnit));
                long added = Math.Min(selfFinancing - ServiceCapacity, funded);
                LastSetupCost = added * SetupCostPerUnit;
                ServiceCash -= LastSetupCost;
                ServiceCapacity += added;
                Entered += added;
            }
            else if (LastRevenue < LastFixedCost)
            {
                long affordable = (long)decimal.Floor((ServiceCash + LastRevenue) / FixedCostPerUnit);
                if (affordable < ServiceCapacity)
                {
                    Exited += ServiceCapacity - affordable;
                    ServiceCapacity = affordable;
                }
            }
            LastSettledMonth = month;
        }
    }
}

public partial class IndustryCampaignData
{
    public AdMarketState AdMarket { get; set; } = new();
}

internal readonly record struct AdMarketQuote(double CostFactor, double Efficiency, double BookedSlots, double Slots);

public partial class GameManager
{
    private const double AdSlotPrice = 80_000, BaseMediaSlots = 5.5;

    internal AdMarketQuote AdMarketAt(int month, GameGenre genre, GameAdAudience audience = GameAdAudience.Automatic,
        double units = 1)
    {
        if (!HasIndustryCampaign) return new(1, 1, 0, 0);
        var state = Industry.AdMarket;
        double slots = MediaAdSlots(month);
        double booked = state?.BookedSlots(month, ResolveAdAudience(genre, audience)) ?? 0;
        double load = booked / slots;
        double premiumShare = Math.Clamp((slots - booked) / Math.Max(.01, units), 0, 1);
        // Once premium inventory is committed, later buys reach only lower-quality placements.
        double cost = 1 + .75 * Math.Log(1 + load);
        double efficiency = (.3 + .7 * premiumShare) / (1 + .35 * load);
        return new(cost, efficiency, booked, slots);
    }

    private double MediaAdSlots(int month)
    {
        double devices = 0;
        foreach (var area in Empire.Markets.Values)
        {
            if (area.Books.LastOrDefault() is not { } last || last.Month > month) continue;
            foreach (var model in area.Models.Values)
                if (model.Form is 0 or 1 or 2 && model.DeviceForm is not
                    (MarketDeviceForm.Arcade or MarketDeviceForm.Peripheral or MarketDeviceForm.BaseStation))
                    devices += MarketModelAt(model, last.Month, month);
        }
        // The available media inventory grows with the tracked gaming audience.
        return BaseMediaSlots + Math.Log(1 + Math.Max(0, devices) / 1_000_000);
    }

    internal double? SettledAdUnitPrice(int month, GameGenre genre)
    {
        if (HasIndustryCampaign && Industry.AdMarket is { } market &&
            market.SettledTrades.TryGetValue(month, out var trades) &&
            trades.TryGetValue(genre, out var trade) && trade.Units > 0)
            return (double)trade.Gross / trade.Units;
        return null;
    }

    private static GameAdAudience ResolveAdAudience(GameGenre genre, GameAdAudience audience) =>
        audience == GameAdAudience.Automatic ? FixF04GamePromotion.Audience(genre) : audience;

    internal static double AdUnits(double baseBudget) => Math.Max(0, baseBudget / AdSlotPrice);

    internal void RecordAdPurchase(int paidMonth, int slotMonth, GameGenre genre, GameAdAudience audience,
        decimal cashPaid, double baseBudget)
    {
        if (!HasIndustryCampaign || cashPaid <= 0 || !double.IsFinite(baseBudget) || baseBudget <= 0) return;
        var state = Industry.AdMarket ??= new();
        state.Record(paidMonth, slotMonth, genre, ResolveAdAudience(genre, audience), cashPaid, AdUnits(baseBudget));
    }

    internal void CloseAdMarket(int currentMonth)
    {
        if (HasIndustryCampaign) (Industry.AdMarket ??= new()).CloseBefore(currentMonth);
    }
}
