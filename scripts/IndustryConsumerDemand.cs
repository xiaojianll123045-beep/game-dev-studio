using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

internal sealed record ConsumerDemandRegion(long BudgetCents, long GrossCents, long ImmediateRefundCents,
    long HeldCents, double Opportunities, double SupplyPull, double[] PlatformPull,
    long[] IncomeCents, HouseholdPart[] Parts, double Potential)
{
    [JsonIgnore] public long SpentCents => GrossCents - ImmediateRefundCents;
    public long HardwareSavingsOpeningCents { get; init; }
    public long HardwareSavingsSpentCents { get; init; }
    public long HardwareSavingsDepositedCents { get; init; }
    public long HardwareSavingsRefundedCents { get; init; }
    public long HardwareSavingsPendingRefundCents { get; init; }
    public long HardwareSavingsDeferredRefundCents { get; init; }
    public long HardwareOrdinaryRefundCents { get; init; }
    public long[] ExactOrdinaryRefundCents { get; init; }
    [JsonIgnore] public long HardwareSavingsClosingCents => checked(HardwareSavingsOpeningCents + HardwareSavingsRefundedCents -
        HardwareSavingsSpentCents + HardwareSavingsDepositedCents + HardwareSavingsPendingRefundCents + HardwareSavingsDeferredRefundCents);
    [JsonIgnore] public long HardwareSavingsWaitingAtCloseCents => checked(HardwareSavingsDepositedCents +
        HardwareSavingsPendingRefundCents + HardwareSavingsDeferredRefundCents);
    [JsonIgnore] public long HouseholdBudgetCents => IncomeCents.Sum();
    [JsonIgnore] public long HouseholdSpentCents => Parts.Sum(p => p.SpentCents);
}

internal sealed record ConsumerDemandClose(int Month, Dictionary<string, ConsumerDemandRegion> Regions);

public partial class IndustryCampaignData
{
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal ConsumerDemandClose ConsumerClose { get; set; }
}

public partial class GameManager
{
    internal ConsumerDemandRegion ClosedConsumerDemand(string region, int month) =>
        HasIndustryCampaign && month >= 0 && month <= Kernel.Month && Industry.ConsumerClose?.Month == month
            ? Industry.ConsumerClose.Regions.GetValueOrDefault(region) : null;

    internal double ClosedConsumerBudget(int month) => HasIndustryCampaign && month >= 0 && month <= Kernel.Month &&
        Industry.ConsumerClose?.Month == month ? Industry.ConsumerClose.Regions.Values.Sum(row => row.BudgetCents / 100d) : 0;

    internal double ClosedGamePull(string region, Platform platform, int month) =>
        ClosedConsumerDemand(region, month)?.PlatformPull is { Length: 3 } values && (uint)platform < 3
            ? values[(int)platform] : 0;

    internal static double DemandPull(long paid, double potential) => paid <= 0 || potential <= 0 ? 0 :
        Math.Clamp(paid / (paid + potential * 58d), 0, 1);

    internal static double ExpandConsumerOpening(ConsumerRegionDemand market, double pull, long[] income)
    {
        double beforeIncomeLimit = 0;
        // Only fresh opportunities can expand. Carry-over and the income ceiling are fixed.
        for (int band = 0; band < ConsumerChoice.IncomeBands; band++)
        {
            int start = band * ConsumerChoice.Tastes.Count;
            int end = start + ConsumerChoice.Tastes.Count;
            double cost = 0;
            for (int i = start; i < end; i++)
            {
                market.Opening[i] = Math.Min(market.Population[i] - market.Returning[i],
                    market.Opening[i] * (1 + .18 * Math.Clamp(pull, 0, 1)));
                cost += market.Opening[i] * market.Funds[i] * 100;
                beforeIncomeLimit += market.Opening[i];
            }
            double limit = income[band] / 10;
            if (cost > limit)
                for (int i = start; i < end; i++) market.Opening[i] *= limit / cost;
        }
        return beforeIncomeLimit;
    }

    internal void ApplyConsumerDemand(string region, int month, ConsumerRegionDemand market)
    {
        if (!HasIndustryCampaign) return;
        var wallet = HouseholdFor(region, month);
        double pull = ClosedConsumerDemand(region, month - 1)?.SupplyPull ?? 0;
        wallet.BaseOpening = market.Opening.Sum();
        wallet.RequestedOpening = wallet.BaseOpening * (1 + .18 * pull);
        wallet.PopulationLimitedOpening = ExpandConsumerOpening(market, pull, wallet.IncomeCents);
        wallet.FundedOpening = market.Opening.Sum();
    }

    private (double Games, double Hardware) CloseConsumerDemand()
    {
        OpenEcoConsumerBudget();
        SealDmHardwareSavings(Industry.HouseholdBook);
        var evidence = GameConsumers?.Settlement?.Read(GameMonth);
        var rows = new Dictionary<string, ConsumerDemandRegion>(StringComparer.Ordinal);
        var byRegion = evidence?.Pools.Where(p => p.Pool.BusinessMonth == GameMonth).ToLookup(p => p.Pool.Region, StringComparer.Ordinal);
        var refundByRegion = evidence?.Captures.Where(c => c.Pool.BusinessMonth == GameMonth).ToLookup(c => c.Pool.Region, StringComparer.Ordinal);
        foreach (var (region, wallet) in Industry.HouseholdBook.Regions)
        {
            var pools = byRegion?[region].ToArray() ?? [];
            long immediate = refundByRegion?[region].Sum(c => c.Delivery.ImmediateRefundCents) ?? 0;
            long net = pools.Sum(p => p.OpeningCents - p.AvailableCents - p.HeldCents);
            var games = wallet.Parts[(int)HouseholdUse.Games];
            long[] byForm = new long[3];
            foreach (var (key, payment) in wallet.Payments)
                if (payment.Form is Platform form && (uint)form < 3 && key.StartsWith("Games:", StringComparison.Ordinal))
                    byForm[(int)form] += payment.Gross - payment.Immediate;
            double opportunities = pools.Sum(p => (double)p.Funding.OpeningOpportunitiesByTaste.Sum());
            rows.Add(region, new(pools.Sum(p => p.OpeningCents), checked(net + immediate), immediate,
                pools.Sum(p => p.HeldCents), opportunities, DemandPull(games.SpentCents, wallet.Potential),
                byForm.Select(value => DemandPull(value, wallet.Potential)).ToArray(),
                (long[])wallet.IncomeCents.Clone(), (HouseholdPart[])wallet.Parts.Clone(), wallet.Potential)
            {
                HardwareSavingsOpeningCents = wallet.HardwareSavingsOpeningCents,
                HardwareSavingsSpentCents = wallet.HardwareSavingsSpentCents,
                HardwareSavingsDepositedCents = wallet.HardwareSavingsDepositedCents,
                HardwareSavingsRefundedCents = wallet.HardwareSavingsRefundedCents,
                HardwareSavingsPendingRefundCents = wallet.HardwareSavingsPendingRefundCents,
                HardwareSavingsDeferredRefundCents = wallet.HardwareSavingsDeferredRefundCents,
                HardwareOrdinaryRefundCents = wallet.HardwareOrdinaryRefundCents,
                ExactOrdinaryRefundCents = wallet.ExactOrdinaryRefunds.Count == 0 ? null :
                    Enum.GetValues<HouseholdUse>().Select(use => wallet.ExactOrdinaryRefunds.Values
                        .Where(row => row.Use == use).Sum(row => row.Cents)).ToArray()
            });
        }
        Industry.ConsumerClose = new(GameMonth, rows);
        // Potential demand is a weaker entry signal than a verified stockout. Unspent
        // balances alone are not orders and cannot create revenue or delivered units.
        double PotentialGap(HouseholdUse use, double weight)
        {
            var parts = rows.Values.Select(row => row.Parts[(int)use]);
            double budget = parts.Sum(p => (double)p.BudgetCents);
            double paid = parts.Sum(p => (double)(p.GrossCents - p.ImmediateRefundCents));
            return budget <= 0 ? 0 : weight * Math.Clamp(1 - paid / (.08 * budget), 0, 1);
        }
        return (PotentialGap(HouseholdUse.Games, .18), PotentialGap(HouseholdUse.Hardware, .12));
    }
}
