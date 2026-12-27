using System;
using System.Collections.Generic;

internal sealed record CampusZone(string Location, CampusPoint[] Boundary);
internal sealed record CampusZoneLimits(double? MaxHeight,double? FloorAreaRatio,double? MortgageLimit);
internal sealed record CampusIncidentSite(double Factor,string Source);
internal sealed class CampusConstructionPolicy
{
    public double? MinimumLandArea { get; init; }
    public double ManagedComputerMonthlyBudget { get; init; }
    public double? AnnualLandTaxRate { get; init; }
    public double? SalvageRate { get; init; }
    public double? DemolitionFeeRate { get; init; }
    public double? BasementMonthsPerLevel { get; init; }
    public double? StructureAreaPerMonth { get; init; }
    public double? StructureFactorPerExtraFloor { get; init; }
    public double? FitoutAreaPerMonth { get; init; }
    public Dictionary<string,CampusZone[]> Zones {get;init;} = new(StringComparer.Ordinal);
    public Dictionary<string,CampusZoneLimits> ZoneLimits {get;init;} = new(StringComparer.Ordinal);
    public Dictionary<string,double> ClearHeight {get;init;} = new(StringComparer.Ordinal);
    public double? AnnualVacantLandRentRate {get;init;}
    public double? HighVacancyThreshold {get;init;}
    public int HighVacancyMeanMonths {get;init;}
    public Dictionary<string,CampusIncidentSite> IncidentSites {get;init;}=new(StringComparer.Ordinal);
    public double SecurityRetentionPerUnit {get;init;}=1;
    public double GuardRetention {get;init;}=1;
    public double FireProtectionRetentionPerUnit {get;init;}=1;
    public double FireDensityReference {get;init;}=1;
    public double TheftValueReference {get;init;}=1;
    public double AccelerationPremiumRate {get;init;}=0.1;
    public double FireAgeWeight {get;init;}
    internal double FireProbability(double baseline, double density, double age, int protection, bool guard) =>
        Math.Clamp(baseline * (1 + density / FireDensityReference) * (1 + age * FireAgeWeight) *
            Math.Pow(FireProtectionRetentionPerUnit, protection) * (guard ? GuardRetention : 1), 0, 1);

    internal double TheftProbability(double baseline,string location,double itemValue,double expectedFitout,int security,bool guard)
    {
        double valueExposure=itemValue/Math.Max(1,expectedFitout);
        double exposure=1+valueExposure/(1+valueExposure);
        double district=IncidentSites.GetValueOrDefault(location)?.Factor??1;
        return Math.Clamp(baseline*district*exposure*Math.Pow(SecurityRetentionPerUnit,security)*(guard?GuardRetention:1),0,1);
    }
}

