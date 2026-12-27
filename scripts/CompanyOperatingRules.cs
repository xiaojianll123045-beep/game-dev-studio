using System;
using System.Collections.Generic;
using System.Linq;

internal enum CompanyScale { Garage, Studio, Company, Group, PlatformGiant }
internal enum CompanyEquipmentKind { TestFleet, CompilerCluster, CompatibilityLab, PrototypeBench }

internal sealed record CompanyEquipmentSpec(int Price, int LifeMonths, int Capacity, decimal MaintenanceStaff)
{
    internal const decimal SalvageRate = 0.05m; // 数值稿 §6.6
    internal decimal BookValue(int ageMonths) => decimal.Round(Price * (1m - (1m - SalvageRate) *
        Math.Clamp(ageMonths, 0, LifeMonths) / LifeMonths), 2);
}

internal static class CompanyOperatingRules
{
    // 数值稿 §6.1，保留 EmpireOrganization 的既有三档供原调用方使用。
    internal static CompanyScale Scale(int rosterCount) => rosterCount switch
    {
        < 10 => CompanyScale.Garage,
        < 40 => CompanyScale.Studio,
        < 200 => CompanyScale.Company,
        < 1000 => CompanyScale.Group,
        _ => CompanyScale.PlatformGiant
    };

    // 数值稿 §6.1、§6.5。主管工资仍由工资阶段登记，避免重复扣款。
    internal static decimal AdministrativeCosts(int rosterCount, double wageIndex, bool listed, int restructuringMonths)
    {
        double admin = rosterCount < 40 ? 0 : rosterCount * 800d * (1 + Math.Log(rosterCount / 40d) / 4) * wageIndex;
        decimal bill = (decimal)admin + (listed ? 50_000m : 0m);
        return decimal.Round(bill * (restructuringMonths is >= 1 and <= 24 ? 0.90m : 1m), 2);
    }

    // 数值稿 §6.6。电脑、洁净室、生产设备和封装继续使用产品已有目录。
    internal static CompanyEquipmentSpec Equipment(CompanyEquipmentKind kind) => kind switch
    {
        CompanyEquipmentKind.TestFleet => new(300_000, 36, 20, 0.5m),
        CompanyEquipmentKind.CompilerCluster => new(800_000, 48, 200, 1m),
        CompanyEquipmentKind.CompatibilityLab => new(1_500_000, 60, 8, 2m),
        CompanyEquipmentKind.PrototypeBench => new(2_000_000, 60, 4, 3m),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal static double TestFleetProgressMultiplier(bool targetCovered) => targetCovered ? 1.20 : 1;
    internal static int CompilerOptimizationTier(int monthlyRounds) => Math.Clamp(monthlyRounds / 50, 0, 4);
    internal static double CompatibilityQuality(double coverage) => 0.60 + 0.40 * Math.Clamp(coverage, 0, 1);
    internal static double TapeoutFailureMultiplier(int monthlyValidationRounds) => 1 - Math.Clamp(monthlyValidationRounds, 0, 5) * 0.08;

    // 数值稿 §6.7。押金与搬迁服务费有不同的会计性质。
    internal static (decimal Fee, decimal Deposit) MovePrice(int count, decimal monthlyRent, bool crossRegion) =>
        (count * 20_000m * (crossRegion ? 3 : 1), monthlyRent * 3);
    internal static double MoveProgressMultiplier(bool crossRegion) => crossRegion ? 0.50 : 0.70;
    internal static double MoveDepartureProbability(bool crossRegion, double sourceWages, double targetWages, int age) =>
        Math.Clamp((crossRegion ? 0.15 : 0.05) - (targetWages / sourceWages - 1) * 0.30 + (age >= 35 ? 0.05 : 0), 0, 1);

    // 数值稿 §6.8。存最近脱离的加费档与月，合同仅在报价和续期时重定价。
    internal static decimal InsuranceLoading(bool defaulted, bool restructuring, int recoveryMonths, bool recoveringFromRestructuring) =>
        restructuring ? 1.40m : defaulted ? 1.25m :
        1m + (recoveringFromRestructuring ? 0.40m : 0.25m) * (24 - Math.Clamp(recoveryMonths, 0, 24)) / 24;
}

public sealed record CompanyEquipmentAsset(int Id, int Campus, int Kind, string Route, int PurchasedMonth, int? ObsoleteMonth)
{
    internal CompanyEquipmentSpec Spec => CompanyOperatingRules.Equipment((CompanyEquipmentKind)Kind);
    internal decimal Book(int month) => Spec.BookValue(month - PurchasedMonth);
}

public sealed record CompanyTestTarget(string Platform, string Hardware);
public sealed record CompanyTestFleet(decimal MaintenanceStaff, CompanyTestTarget[] Targets);

public sealed record CompanyCampusMove(int Origin, int Destination, int DueMonth, bool CrossRegion, decimal Deposit);

public sealed class CompanyOperatingState
{
    public int LastAdministrativeMonth { get; set; } = -1;
    public decimal AdministrativeDue { get; set; }
    public int RestructuringStartedMonth { get; set; } = -1;
    public int InsuranceRiskStage { get; set; }
    public int InsuranceRecoveryMonth { get; set; } = -1;
    public int LastEquipmentId { get; set; }
    public List<CompanyEquipmentAsset> Equipment { get; set; } = new();
    public List<CompanyCampusMove> Moves { get; set; } = new();
    public Dictionary<int, decimal> CampusDeposits { get; set; } = new();
    public CompanyFundingBook Funding { get; set; } = new();
    public Dictionary<int, CompanyTestFleet> TestFleets { get; set; } = new();
}
