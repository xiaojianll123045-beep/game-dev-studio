using System;
using System.Linq;
using System.Text.Json;
using Godot;

public sealed record EmpireSaleOffer(string Buyer, double Amount, bool Negotiated = false);
internal sealed record EmpireSaleRules(double BaseMarketMultiple, double RelatedBusinessPremium, double BuyerCashShare,
    double CounterofferHeadroom, int TrailingSalesMonths)
{
    internal static readonly Lazy<EmpireSaleRules> Config = new(() => JsonSerializer.Deserialize<EmpireSaleRules>(
        FileAccess.GetFileAsString("res://scripts/world_economy/divestiture.json")));
}

public partial class GameManager
{
    private (IndustryRivalFirm Firm, double Asking, double Limit)[] EmpireBuyerOffers(EmpireFrame f, EmpireDivision division)
    {
        var policy = EmpireSaleRules.Config.Value;
        double book = Math.Max(0, Empire.SalePrice(f,division));
        double revenue = Empire.Find(division.Kind) == division ? division.Kind switch {
            EmpireKind.Software => Empire.Books.TakeLast(policy.TrailingSalesMonths).Sum(row => Math.Max(0,row.SoftwareSales - row.SoftwareCost)),
            EmpireKind.Cloud => Math.Max(0,Empire.LastCloudSales - Empire.LastCloudCost) * policy.TrailingSalesMonths,
            _ => 0
        } : 0;
        double marketValue = (book + revenue * policy.BaseMarketMultiple) * f.RegionalDemand(division.Hub);
        return MarketRivals.Firms.Where(IndependentRival).Where(firm => PopulationCanAcquire(firm.Name,division.Kind))
            .Select(firm => {
                double premium = firm.EmpireHoldings.Any(holding => holding.Kind == division.Kind) ? policy.RelatedBusinessPremium : 0;
                double liquidity = (double)RivalStudio(firm.Name).Wallet.Available * policy.BuyerCashShare;
                double demand = marketValue * (1 + premium) * f.RegionalDemand(PopulationCompany(firm.Name)?.RegisteredOffice?.Region ?? division.Hub);
                return (Firm:firm, Asking:Math.Floor(Math.Min(liquidity,demand)),
                    Limit:Math.Floor(Math.Min(liquidity,demand * (1 + policy.CounterofferHeadroom))));
            }).Where(offer => offer.Asking > 0).OrderByDescending(offer => offer.Asking)
            .ThenBy(offer => offer.Firm.Name,StringComparer.Ordinal).ToArray();
    }

    private EmpireSaleOffer[] ListEmpireOffers(EmpireFrame f, EmpireDivision division) => EmpireBuyerOffers(f,division)
        .Select(offer => division.AcceptedCounteroffer is {} counter && counter.Buyer == offer.Firm.Name && counter.Amount <= offer.Limit
            ? counter : new EmpireSaleOffer(offer.Firm.Name,offer.Asking)).ToArray();

    private bool CounterEmpireOffer(EmpireFrame f, EmpireDivision division, string buyer, double amount)
    {
        if (!Empire.Divisions.Contains(division) || division.CounterofferUsed || !double.IsFinite(amount)) return false;
        var quote = EmpireBuyerOffers(f,division).FirstOrDefault(offer => offer.Firm.Name == buyer);
        if (quote.Firm == null || amount <= quote.Asking || amount != Math.Truncate(amount)) return false;
        division.CounterofferUsed = true;
        if (amount <= quote.Limit) division.AcceptedCounteroffer = new(buyer,amount,true);
        Empire.Note(f.Month,EmpireSeverity.Chronicle,division.AcceptedCounteroffer != null ? "counter_accepted" : "counter_declined",buyer,amount);
        return true;
    }
}
