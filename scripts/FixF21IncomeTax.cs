using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record CorporateTaxLoss(int Year, decimal Amount);

public sealed class CorporateIncomeTaxAccount
{
    public int Year { get; set; }
    public int ClosedMonth { get; set; }
    public decimal Profit { get; set; }
    public decimal Assessed { get; set; }
    // Positive is payable, negative is a prepaid credit from earlier profitable periods.
    public decimal Balance { get; set; }
    public List<CorporateTaxLoss> Losses { get; set; } = new();
    public decimal CarriedLossUsed { get; set; }
    public decimal ResearchDeduction { get; set; }
    public decimal ResearchTaxSavings { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<B12TaxBand> B12AssessedBands { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<B12TaxBand> B12BeforeResearchBands { get; set; }
    public decimal RemainingLoss => (Losses?.Sum(l => l.Amount) ?? 0) - CarriedLossUsed;
    public decimal CurrentYearLoss => Math.Max(0, ResearchDeduction - Profit);

    internal (decimal Assessed, decimal Paid) Close(int year, int month, double profit, decimal rate,
        Func<decimal, decimal> available, Func<decimal, bool> post, FixF21TaxPolicy policy = null,
        decimal eligibleResearch = 0, bool allowPayment = true, decimal projectDeduction = 0,
        Func<decimal, Func<decimal>, decimal> settle = null)
    {
        if (month <= ClosedMonth) return default;
        policy ??= FixF21TaxPolicy.Neutral;
        Losses ??= new();
        if (Year != year) {
            decimal used = CarriedLossUsed;
            for (int i = 0; i < Losses.Count && used > 0; i++) {
                var lot = Losses[i];
                decimal applied = Math.Min(lot.Amount, used);
                Losses[i] = lot with { Amount = lot.Amount - applied };
                used -= applied;
            }
            if (Year > 0 && Profit < ResearchDeduction) Losses.Add(new(Year, ResearchDeduction - Profit));
            Losses.RemoveAll(l => l.Amount == 0 || year - l.Year > policy.LossYears);
            Year = year;
            Profit = Assessed = CarriedLossUsed = ResearchDeduction = ResearchTaxSavings = 0;
            B12AssessedBands = [];
            B12BeforeResearchBands = [];
        }
        decimal losses = Losses.Sum(l => l.Amount);
        B12AssessedBands ??= B12IncomeTax.B12OpeningBands(Math.Max(0, Profit - ResearchDeduction - CarriedLossUsed), Assessed);
        B12BeforeResearchBands ??= B12IncomeTax.B12OpeningBands(B12IncomeTax.B12TaxableBase(Profit, losses, policy.LossShare), Assessed + ResearchTaxSavings);
        Profit += (decimal)profit;
        ResearchDeduction += eligibleResearch * policy.ResearchExtraDeduction + projectDeduction;
        decimal taxableBeforeLoss = Math.Max(0, Profit - ResearchDeduction);
        CarriedLossUsed = Math.Min(losses, taxableBeforeLoss * policy.LossShare);
        decimal total = B12IncomeTax.B12Assess(B12AssessedBands, taxableBeforeLoss - CarriedLossUsed, rate);
        decimal baseline = B12IncomeTax.B12TaxableBase(Profit, losses, policy.LossShare);
        ResearchTaxSavings = B12IncomeTax.B12Assess(B12BeforeResearchBands, baseline, rate) - total;
        decimal expense = total - Assessed;
        Assessed = total;
        Balance += expense;
        decimal Pay()
        {
            decimal amount = Balance > 0 && allowPayment ? available(Balance) : 0;
            // Settle unused overpayments at the end of the tax year.
            if (month % 12 == 0 && Balance < 0) amount = Balance;
            if (amount == 0 || !post(-amount)) return 0;
            Balance -= amount;
            return amount;
        }
        decimal payment = settle == null ? Pay() : settle(Balance, Pay);
        ClosedMonth = month;
        return (expense, payment);
    }
}
