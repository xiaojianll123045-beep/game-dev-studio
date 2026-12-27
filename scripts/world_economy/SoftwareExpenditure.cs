using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using WorldEconomy;

internal readonly record struct SoftwareCustomerPayments(long BuyoutGross, long BuyoutRefunds, long Subscription, long InApp)
{
    internal static SoftwareCustomerPayments Cumulative(SoftwareRelease release) =>
        new(release.SalesIncome, release.RefundAmount, release.SubscriptionIncome, release.PurchaseIncome);

    public static SoftwareCustomerPayments operator -(SoftwareCustomerPayments a, SoftwareCustomerPayments b) =>
        new(a.BuyoutGross - b.BuyoutGross, a.BuyoutRefunds - b.BuyoutRefunds, a.Subscription - b.Subscription, a.InApp - b.InApp);

    public static SoftwareCustomerPayments operator +(SoftwareCustomerPayments a, SoftwareCustomerPayments b) =>
        new(checked(a.BuyoutGross + b.BuyoutGross), checked(a.BuyoutRefunds + b.BuyoutRefunds),
            checked(a.Subscription + b.Subscription), checked(a.InApp + b.InApp));

    internal bool Valid => BuyoutGross >= 0 && BuyoutRefunds >= 0 && Subscription >= 0 && InApp >= 0;
}

internal sealed record SoftwareExpenditureReceipt(string DesktopId, Area? BuyerArea, SoftwareCustomerPayments Payments)
{
    internal bool Valid => !string.IsNullOrWhiteSpace(DesktopId) && (BuyerArea == null || Enum.IsDefined(BuyerArea.Value)) && Payments.Valid;
}

internal sealed record SoftwareExpenditurePublication(Area DomesticArea, bool Complete, ImmutableArray<SoftwareExpenditureReceipt> Receipts);

internal sealed class SoftwareExpenditureJournal : IJsonOnDeserialized
{
    public int FirstObservedDay { get; set; }
    public Dictionary<int, Dictionary<string, SoftwareExpenditureReceipt>> Pending { get; set; } = new();

    internal void Record(int month, string desktopId, Area? buyerArea, SoftwareCustomerPayments payments)
    {
        // The supplier is the player legal entity (0). Each amount column is one business line per title and service month.
        // The trade owner advances LastTradeDay only once and supplies that invocation's actual counter changes.
        if (!Pending.TryGetValue(month, out var titles)) Pending.Add(month, titles = new());
        var receipt = new SoftwareExpenditureReceipt(desktopId, buyerArea, payments);
        if (!receipt.Valid) throw new InvalidOperationException("Invalid independent software customer spending");
        if (titles.TryGetValue(desktopId, out var previous))
        {
            if (previous.BuyerArea != buyerArea) throw new InvalidOperationException("Conflicting software receipt market");
            receipt = previous with { Payments = previous.Payments + payments };
        }
        titles[desktopId] = receipt;
    }

    internal SoftwareExpenditurePublication Seal(int month, bool complete, Area domesticArea)
    {
        var receipts = Pending.GetValueOrDefault(month);
        foreach (int closed in Pending.Keys.Where(period => period <= month).ToArray()) Pending.Remove(closed);
        return new(domesticArea, complete, receipts == null ? [] :
            receipts.Values.OrderBy(row => row.DesktopId, StringComparer.Ordinal).ToImmutableArray());
    }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (FirstObservedDay < 1 || Pending == null || Pending.Any(period => period.Key < 1 || period.Value == null ||
            period.Value.Any(item => item.Value == null || item.Key != item.Value.DesktopId || !item.Value.Valid)))
            throw new JsonException("Invalid independent software expenditure journal");
    }
}

public partial class GameManager
{
    private SoftwareExpenditurePublication CloseSoftwareExpenditure(int month)
    {
        if (_software.TerminalExpenditure is not { } journal) return null;
        // The first day of the next month can already have traded. Its receipts have a separate service month.
        bool complete = journal.FirstObservedDay <= _calendar.Start(month - 1) + 1 && _lastSoftwareDay >= _calendar.Start(month) + 1;
        return journal.Seal(month, complete, EconomyHome);
    }

    private static object SoftwareExpenditureIndicator(MonthClose close, RegionalClose region)
    {
        var software = close.SoftwareExpenditure;
        bool home = software?.DomesticArea == region.Next.Area;
        bool covered = home && software.Complete;
        var domestic = covered ? SumSoftwareExpenditure(software.Receipts, region.Next.Area) : null;
        return new {
            legacyNominal = region.NominalConsumption,
            observedNominal = domestic == null ? (decimal?)null : region.NominalConsumption + domestic.Nominal,
            softwareCoverage = software == null ? "unobserved" : !home ? "region_unobserved" : covered ? "complete" : "partial_period",
            domesticSoftware = domestic,
            overseasUnallocated = covered ? SumSoftwareExpenditure(software.Receipts, null) : null
        };
    }

    private sealed record SoftwareExpenditureTotal(decimal BuyoutGross, decimal BuyoutRefunds, decimal BuyoutNet, decimal Subscription, decimal InApp, decimal Nominal);

    private static SoftwareExpenditureTotal SumSoftwareExpenditure(ImmutableArray<SoftwareExpenditureReceipt> receipts, Area? area)
    {
        decimal buys = 0, refunds = 0, subscriptions = 0, purchases = 0;
        foreach (var row in receipts)
        {
            if (row.BuyerArea != area) continue;
            var payments = row.Payments;
            buys += payments.BuyoutGross;
            refunds += payments.BuyoutRefunds;
            subscriptions += payments.Subscription;
            purchases += payments.InApp;
        }
        return new(buys, refunds, buys - refunds, subscriptions, purchases, buys - refunds + subscriptions + purchases);
    }
}
