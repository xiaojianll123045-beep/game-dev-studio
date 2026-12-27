using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

// These are game balance assumptions for broad regions, not legal rules for individual countries.
internal static class EmpireLegalRules
{
    internal sealed record PatentRules(double OutsideFiling, double CounterFiling, double ReviewFee,
        double OutsidePremium, double LossFee, double MonthlyCounterFee, double MinimumDamages,
        double OutsideWinProbability, int OutsideMonths, int InternalMinMonths, int InternalMaxMonths,
        double AnnualClaimProbability, double ClaimRevenueFloor, double ClaimRoyaltyShare,
        int ClaimDeadlineMonths, double DefaultPenaltyMultiplier);
    private sealed record Era(int From, Factors Factors);
    private sealed record Scale(int From, Factors Factors);
    internal sealed record Factors(double LegalCost, double Damages, double ClaimRisk, double Severance, double LayoffRatio)
    {
        internal bool Valid => new[] { LegalCost, Damages, ClaimRisk, Severance, LayoffRatio }
            .All(value => double.IsFinite(value) && value > 0);
    }
    private sealed record Balance(string DefaultRegion, PatentRules Patent, int LayoffWindowMonths,
        double CompanyLayoffShare, double DivisionLayoffShare, Era[] Eras,
        Dictionary<string, Factors> Regions, Scale[] CompanyScales);
    private static readonly Lazy<Balance> Config = new(Load);

    private static Balance Load()
    {
        var data = JsonSerializer.Deserialize<Balance>(Godot.FileAccess.GetFileAsString("res://scripts/empire_legal_rules.json"));
        if (data?.Patent is not { OutsideFiling: > 0, CounterFiling: > 0, ReviewFee: > 0, OutsidePremium: > 1,
            LossFee: > 0, MonthlyCounterFee: > 0, MinimumDamages: > 0, OutsideWinProbability: > 0 and < 1,
            OutsideMonths: > 0, InternalMinMonths: > 0, InternalMaxMonths: > 0, AnnualClaimProbability: > 0 and < 1,
            ClaimRevenueFloor: > 0, ClaimRoyaltyShare: > 0 and < 1, ClaimDeadlineMonths: > 0, DefaultPenaltyMultiplier: > 0 } patent ||
            patent.InternalMaxMonths < patent.InternalMinMonths || data.LayoffWindowMonths <= 0 ||
            data.CompanyLayoffShare is <= 0 or > 1 || data.DivisionLayoffShare is <= 0 or > 1 ||
            data.Eras is not { Length: > 0 } || data.Eras.Any(era => era?.Factors?.Valid != true) ||
            !Increasing(data.Eras.Select(era => era.From)) ||
            data.Regions == null || data.DefaultRegion == null || !data.Regions.ContainsKey(data.DefaultRegion) ||
            EconomicRegionCatalog.LegacyIds.Any(region => !data.Regions.ContainsKey(region)) ||
            data.Regions.Values.Any(region => region?.Valid != true) || data.CompanyScales is not { Length: > 0 } ||
            data.CompanyScales[0]?.From != 0 || data.CompanyScales.Any(scale => scale?.Factors?.Valid != true) ||
            !Increasing(data.CompanyScales.Select(scale => scale.From)))
            throw new JsonException("Invalid empire legal and layoff rules");
        return data;
    }

    private static bool Increasing(IEnumerable<int> values) => values.SequenceEqual(values.Distinct().Order());
    internal static PatentRules Patent => Config.Value.Patent;
    internal static int LayoffWindowMonths => Config.Value.LayoffWindowMonths;

    // Use the same deterministic roll as the retainer action in the diplomacy panel.
    internal static bool OutsideDefenseSucceeds(int seed, int deadline, int plaintiffId) =>
        EmpireState.Draw(seed, deadline, plaintiffId) < Patent.OutsideWinProbability;

    internal static Policy For(int year, string region, int companyStaff)
    {
        var data = Config.Value;
        var time = (Array.FindLast(data.Eras, row => row.From <= year) ?? data.Eras[0]).Factors;
        var place = data.Regions.GetValueOrDefault(region ?? data.DefaultRegion) ??
            data.Regions.GetValueOrDefault(EconomicRegionCatalog.LegacyId(region) ?? data.DefaultRegion) ?? data.Regions[data.DefaultRegion];
        var size = (Array.FindLast(data.CompanyScales, row => row.From <= companyStaff) ?? data.CompanyScales[0]).Factors;
        return new(time, place, size);
    }

    internal readonly record struct Policy(Factors Era, Factors Region, Factors Size)
    {
        private double LegalScale => Era.LegalCost * Region.LegalCost * Size.LegalCost;
        private double DamagesScale => Era.Damages * Region.Damages * Size.Damages;
        private double LayoffScale => Era.LayoffRatio * Region.LayoffRatio * Size.LayoffRatio;
        internal double FilingFee(bool outside, bool counter, double standardFee)
        {
            double fee = Math.Ceiling(LegalScale * (counter ? Patent.CounterFiling : standardFee));
            if (!outside) return fee;
            return Math.Max(Math.Ceiling(LegalScale * Math.Max(Patent.OutsideFiling, standardFee * Patent.OutsidePremium)),
                Math.Ceiling(LegalScale * Math.Max(standardFee, Patent.CounterFiling)) + 1);
        }
        internal double DefenseFee => FilingFee(true, false, Patent.OutsideFiling);
        internal double ReviewFee(bool outside) => Math.Ceiling(Patent.ReviewFee * LegalScale * (outside ? Patent.OutsidePremium : 1));
        internal double LossFee => Math.Ceiling(Patent.LossFee * LegalScale);
        internal double MonthlyCounterFee => Math.Ceiling(Patent.MonthlyCounterFee * LegalScale);
        internal double Damages(EmpireOpponent target, double share) => target.EnjoinableRevenue > 0
            ? Math.Ceiling(Math.Max(Patent.MinimumDamages, target.WindowRevenue * share) * DamagesScale) : 0;
        internal double ClaimRoyalty(double revenue) => Math.Ceiling(revenue * Patent.ClaimRoyaltyShare * DamagesScale);
        internal double AnnualClaimProbability => Math.Clamp(Patent.AnnualClaimProbability * Era.ClaimRisk * Region.ClaimRisk * Size.ClaimRisk, 0, 1);
        internal double QuarterlyClaimProbability => 1 - Math.Pow(1 - AnnualClaimProbability, 0.25);
        internal double SeveranceScale => Era.Severance * Region.Severance * Size.Severance;
        internal bool IsCompanyWave(long cuts, int staff) => MeetsThreshold(cuts, staff, Config.Value.CompanyLayoffShare);
        internal bool IsDivisionWave(long cuts, int staff) => MeetsThreshold(cuts, staff, Config.Value.DivisionLayoffShare);
        private bool MeetsThreshold(long cuts, int staff, double ratio) => staff > 0 && cuts >= Math.Ceiling(staff * Math.Min(1, ratio * LayoffScale) - 1e-9);
    }
}
