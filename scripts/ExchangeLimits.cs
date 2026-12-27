using System;
using System.Linq;
using System.Text.Json;

internal sealed record ExchangeLimitRules(int BaseYear,int YearsPerStep,long MarketCapitalizationStep,int BaselineIssuerShares,
    int BaselineOrderShares,int BaselinePositionShares,int BaselineOpenOrders,int MaximumMultiplier,decimal WithdrawalCoverage)
{
    private const string Resource = "res://scripts/world_economy/exchange_limits.json";
    internal static readonly Lazy<ExchangeLimitRules> Config = new(() => {
        var rules = JsonSerializer.Deserialize<ExchangeLimitRules>(Godot.FileAccess.GetFileAsString(Resource));
        if (rules == null || rules.YearsPerStep <= 0 || rules.MarketCapitalizationStep <= 0 || rules.BaselineIssuerShares <= 0 ||
            rules.BaselineOrderShares <= 0 || rules.BaselinePositionShares <= 0 || rules.BaselineOpenOrders <= 0 ||
            rules.MaximumMultiplier <= 0 || rules.WithdrawalCoverage < 1.5m) throw new JsonException("Invalid exchange limits");
        return rules;
    });
}

internal sealed partial class ExchangeModel
{
    private static ExchangeLimitRules Limits => ExchangeLimitRules.Config.Value;
    private int EraMultiplier => 1+Math.Max(0,Calendar.YearAt(Calendar.MonthOf(Day))-Limits.BaseYear)/Limits.YearsPerStep;
    internal int TicketLimit(int issuer) => Limits.BaselineOrderShares * IssuerMultiplier(issuer);
    private int PositionLimit(int issuer) => Limits.BaselinePositionShares * IssuerMultiplier(issuer);
    private int OpenOrderLimit => Limits.BaselineOpenOrders * Math.Min(Limits.MaximumMultiplier,EraMultiplier +
        (int)Math.Min(Limits.MaximumMultiplier,Stocks.Select((_,issuer)=>IssuerMarketCapitalization(issuer)).Sum() /
            Limits.MarketCapitalizationStep / Stocks.Length));
    private long IssuerMarketCapitalization(int issuer) => (long)Limits.BaselineIssuerShares * Math.Max(1,Mark(issuer)) / 100;
    private int IssuerMultiplier(int issuer) => (int)Math.Min(Limits.MaximumMultiplier,
        EraMultiplier + IssuerMarketCapitalization(issuer)/Limits.MarketCapitalizationStep);
    private bool ValidTicket(int issuer,int shares) => shares >= Lot && shares <= TicketLimit(issuer) && shares % Lot == 0;
    private ExchangeText TicketError(int issuer) => new($"每单须为 {Lot:N0} 至 {TicketLimit(issuer):N0} 股的整手。",
        Loc.InlineFormat($"Enter {Lot:N0}–{TicketLimit(issuer):N0} shares in lots of {Lot:N0}."));
    internal decimal WithdrawalCoverage => Limits.WithdrawalCoverage;
    internal long WithdrawableMargin => (long)Math.Max(0, Math.Min(S.MarginCash, Assets - decimal.Ceiling(WithdrawalCoverage * Debt)));
}
