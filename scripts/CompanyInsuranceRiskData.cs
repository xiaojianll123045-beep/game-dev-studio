using System;
using System.Collections.Generic;

internal sealed record InsuranceRegionalRisk(int? AccidentReturnDays, int? FloodReturnMonths, string AccidentSource, string FloodSource);
internal sealed record InsuranceRiskData(int AccidentReturnDays, decimal MedicalCharge, int FloodReturnMonths,
    int MedicalReferenceYear, string MedicalReferenceRegion, int SafeguardGraceMonths, int AutomaticClaimLookbackDays, decimal MinimumLocationExposure, decimal LocationHazardWeight, decimal MaximumPolicyAmount, Dictionary<string, InsuranceRegionalRisk> Regions, int MitigationGraceDays, decimal MitigationDailyRate, int MitigationMaxDays)
{
    internal static readonly InsuranceRiskData Current = ThermalData.Read<InsuranceRiskData>("insured_risks.json");
    internal int AccidentDays(string region) => Regions.GetValueOrDefault(region)?.AccidentReturnDays ?? AccidentReturnDays;
    internal int FloodMonths(string region) => Regions.GetValueOrDefault(region)?.FloodReturnMonths ?? FloodReturnMonths;
}

public partial class GameManager
{
    private decimal WorkplaceMedicalCharge(string region, int month)
    {
        var rules = InsuranceRiskData.Current;
        double wages = CurrentRegionalWageIndex(region);
        var reference = WorldOpening.For(rules.MedicalReferenceYear).Area(rules.MedicalReferenceRegion);
        decimal basket = (HasIndustryCampaign ? EconomicRegion(region)?.Next.Basket : null) ?? 1;
        return Math.Max(0, decimal.Round(rules.MedicalCharge * (decimal)(wages / reference.LaborIndex) * basket, 0));
    }
}
