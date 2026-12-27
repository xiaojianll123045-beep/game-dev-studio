using System;
using System.Linq;
using System.Text.Json;

// Pure monthly math shared by GameManager and the headless driver. No clock, Godot or process RNG.
internal sealed record IndustryKernelRules(double[] AssetLifeYears, double[] PerformanceWeights, double[] ValueWeights,
    double[] Temperature, double[] CatalogWeights, double[] FirstHazard, double[] ReplaceHazard, double[] CrossSubstitution,
    int EligibleAge, int EndOfLifeAge, int TailAge, double TailSurvival, double[] Compatibility, double DebtExponent,
    double UserWeight, double ReferenceUsers, double BandwidthCost, double SupportCost, double TrustCost, double ServiceExponent,
    double SupportWage, int NoticeMonths, double NoticeDiscount, double EolPenalty, double EnterprisePenalty, double TopUpStart,
    double TopUpDecay, double ShiftFriction, double RdGamma, double RdLambda, double RdScale, double ProfitMultiple,
    double RecurringMultiple, double LossSalesMultiple, double AssetFloor, double EbitdaFloor, double RevenueFloorRatio,
    double BaseRate, double MaxRate, double LeverageCap, double LeverageExponent, double AssetCredit, double EbitdaCredit,
    double MinCoverage, double BaseChurn, double[] ChurnWeights, double SwitchThreshold)
{
    internal static IndustryKernelRules Read(string json)
    {
        var r = JsonSerializer.Deserialize<IndustryKernelRules>(json) ?? throw new JsonException("Missing industry kernel rules");
        var arrays = new[] { (r.AssetLifeYears, 5), (r.PerformanceWeights, 4), (r.ValueWeights, 4), (r.Temperature, 2),
            (r.CatalogWeights, 3), (r.FirstHazard, 3), (r.ReplaceHazard, 3), (r.CrossSubstitution, 9), (r.Compatibility, 3), (r.ChurnWeights, 3) };
        if (arrays.Any(a => a.Item1?.Length != a.Item2 || a.Item1.Any(v => !double.IsFinite(v) || v < 0)) ||
            r.AssetLifeYears.Any(x => x < 1 || x != Math.Floor(x)) || r.Temperature.Min() <= 0 || r.EligibleAge <= 0 ||
            r.TailAge < r.EligibleAge || r.EndOfLifeAge <= r.TailAge || r.TailSurvival is <= 0 or > 1 ||
            r.FirstHazard.Concat(r.ReplaceHazard).Any(x => x is <= 0 or > 1) || r.CrossSubstitution.Max() > 1 ||
            r.ReferenceUsers <= 0 || r.SupportWage <= 0 || r.EbitdaFloor <= 0 || r.RdGamma is <= 0 or >= 1 ||
            r.ShiftFriction is < 0 or >= 1 || r.AssetFloor is <= 0 or > 1 || r.MinCoverage <= 0 || r.BaseRate <= 0 || r.MaxRate < r.BaseRate || r.TopUpStart < r.TopUpDecay) throw new JsonException("Invalid industry kernel calibration");
        return r;
    }

    // All three owned counts come from one region at its previous close (console, PC, portable).
    internal double SubstitutedHouseholds(int form, ReadOnlySpan<double> owned)
    {
        if ((uint)form >= 3 || owned.Length != 3) throw new ArgumentException("Invalid regional form vector");
        double displaced = 0;
        for (int other = 0; other < owned.Length; other++) {
            if (!double.IsFinite(owned[other]) || owned[other] < 0) throw new ArgumentException("Invalid installed households");
            if (other != form) displaced += CrossSubstitution[form * owned.Length + other] * owned[other];
        }
        return displaced;
    }
    internal double TopUpEfficiency(int monthOfYear) => TopUpStart - TopUpDecay * (monthOfYear - 1) / 11;
    internal double ResearchGain(double monthlyBudget, double feedback, double performance, double wall) =>
        RdScale * Math.Pow(Math.Max(0, monthlyBudget + feedback), RdGamma) * Math.Pow(Math.Max(0, 1 - performance / wall), RdLambda);
    internal double RetainedAccounts(double accounts, double priceHike, double slaLoss, double techGap) => accounts *
        (1 - Math.Clamp(BaseChurn + ChurnWeights[0] * Math.Max(0, priceHike) + ChurnWeights[1] * Math.Max(0, slaLoss) +
            ChurnWeights[2] * Math.Max(0, techGap - SwitchThreshold), 0, 1));
    internal IndustryKernelLoad Maintenance(double baseHeads, double debt, int architectures, int apis, int regions, double users, double bandwidth)
    {
        double norm = users / ReferenceUsers;
        double matrix = 1 + architectures * Compatibility[0] + apis * Compatibility[1] + regions * Compatibility[2];
        double heads = baseHeads * matrix * Math.Pow(1 + debt, DebtExponent) * (1 + UserWeight * Math.Log(1 + norm));
        double expense = BandwidthCost * bandwidth * Math.Pow(norm, ServiceExponent) + (SupportCost + TrustCost) * Math.Pow(users, ServiceExponent);
        return new(heads, expense, expense / SupportWage, bandwidth * norm);
    }
    internal double ClosurePenalty(int month, int notice, bool migration, double enterpriseShare) => EolPenalty *
        (migration && notice >= 0 && month - notice >= NoticeMonths ? NoticeDiscount : 1) * (1 + EnterprisePenalty * enterpriseShare);
}
public readonly record struct IndustryKernelLoad(double LockedResearch, double SupportExpense, double SupportHeads, double Bandwidth);

internal readonly record struct IndustryKernelOffer(int Id, double PerformanceRatio, double PriceRatio, double Catalog, double Reputation, double Fatigue);
internal static class IndustryKernelMarket
{
    // Inputs are sorted by persistent product ID. The last output slot is the outside option.
    internal static void Shares(IndustryKernelRules rules, ReadOnlySpan<IndustryKernelOffer> offers, int pool, double wait, Span<double> shares)
    {
        if (shares.Length != offers.Length + 1) throw new ArgumentException("Missing wait slot");
        var w = pool == 0 ? rules.PerformanceWeights : rules.ValueWeights;
        for (int i = 0; i < offers.Length; i++)
        {
            var o = offers[i];
            if (i > 0 && o.Id <= offers[i - 1].Id || !(o.PerformanceRatio > 0 && o.PriceRatio > 0)) throw new ArgumentException("Invalid market offer");
            shares[i] = w[0] * Math.Log(o.PerformanceRatio) - w[1] * Math.Log(o.PriceRatio) + w[2] * o.Catalog + w[3] * o.Reputation - o.Fatigue;
        }
        shares[^1] = wait;
        for (int i = 0; i < shares.Length; i++) shares[i] /= rules.Temperature[pool];
        RegionalMarket.Normalize(shares);
    }
}

// One row per region and form. Cohorts count households, so exchanging an old device never adds a second household.
public sealed class IndustryKernelCohorts
{
    public double[] Cohorts { get; set; } = [];
    public int Month { get; set; }
    internal void Open(int month, IndustryKernelRules r)
    {
        if (Cohorts.Length == 0) Cohorts = new double[r.EndOfLifeAge];
        else if (month != Month + 1) throw new InvalidOperationException("Non-contiguous device cohort");
        Month = month;
        Cohorts[month % Cohorts.Length] = 0;
        for (int age = r.TailAge; age < Cohorts.Length; age++) Cohorts[Slot(age)] *= r.TailSurvival;
    }
    internal void AgeThrough(int through, IndustryKernelRules rules)
    {
        if (through - Month >= Cohorts.Length) { Array.Clear(Cohorts); Month = through; return; }
        while (Month < through) Open(Month + 1, rules);
    }
    internal static double Survival(IndustryKernelRules rules, int age) => age < 0 || age >= rules.EndOfLifeAge
        ? 0 : Math.Pow(rules.TailSurvival, Math.Max(0, age - rules.TailAge + 1));

    internal double SurvivingAt(int month, IndustryKernelRules rules)
    {
        int elapsed = month - Month;
        if (elapsed < 0 || elapsed >= Cohorts.Length) return 0;
        double active = 0;
        for (int age = 0; age < Cohorts.Length - elapsed; age++) {
            int decayMonths = Math.Max(0, age + elapsed - rules.TailAge + 1) - Math.Max(0, age - rules.TailAge + 1);
            active += Cohorts[Slot(age)] * Math.Pow(rules.TailSurvival, decayMonths);
        }
        return active;
    }

    private int Slot(int age) => (Month % Cohorts.Length + Cohorts.Length - age) % Cohorts.Length;
    internal (double First, double Replacement) Demand(IndustryKernelRules r, int form, double potential, double substitution)
    {
        double owned = 0, eligible = 0;
        for (int age = 0; age < Cohorts.Length; age++) { double units = Cohorts[Slot(age)]; owned += units; if (age >= r.EligibleAge) eligible += units; }
        return (Math.Max(0, potential - owned - substitution) * r.FirstHazard[form], eligible * r.ReplaceHazard[form]);
    }
    internal void Ship(IndustryKernelRules r, double first, double replacements)
    {
        double remaining = replacements;
        for (int age = Cohorts.Length - 1; age >= r.EligibleAge && remaining > 0; age--)
        {
            int slot = Slot(age);
            double retired = Math.Min(remaining, Cohorts[slot]);
            remaining -= retired;
            Cohorts[slot] -= retired;
        }
        Cohorts[Slot(0)] += first + replacements - remaining;
    }
    internal double Royalty(double monthlyAttach, double hwPiracy, double swArbitrage, double swPiracy, double netPrice) =>
        Cohorts.Sum() * (1 - hwPiracy) * monthlyAttach * (1 - swArbitrage) * (1 - swPiracy) * netPrice;
}
