using System;
using System.Linq;
using System.Text.Json;

internal sealed record F22Policy(double WorkoutReceiptFactor, decimal FundJobsPerLocalJob,
    decimal FundAnnualPayrollYearsPerJob, decimal[] EquityAnnualPoolBase, double VentureResearchRevenueShare,
    int VentureResearchTermMonths, double VentureCreditFactor, int PrivateEquityListingMonths,
    double PrivateEquityDebtToValue, int PrivateEquityReviewDays, double RivalBankReceiptFactor,
    double RivalBankRateStress, int RivalBankForecastMonths)
{
    internal static readonly Lazy<F22Policy> Config = new(() => {
        var value = JsonSerializer.Deserialize<F22Policy>(
            Godot.FileAccess.GetFileAsString("res://scripts/world_economy/fix_f22_finance.json"), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (value == null || value.WorkoutReceiptFactor is <= 0 or > 1 || value.FundJobsPerLocalJob is <= 0 or > 1 ||
            value.FundAnnualPayrollYearsPerJob <= 0 || value.EquityAnnualPoolBase is not { Length: 3 } ||
            value.EquityAnnualPoolBase.Any(n => n <= 0) || value.VentureResearchRevenueShare is <= 0 or > 1 ||
            value.VentureResearchTermMonths <= 0 || value.VentureCreditFactor < 1 || value.PrivateEquityListingMonths <= 0 ||
            value.PrivateEquityDebtToValue is <= 0 or > 1 || value.PrivateEquityReviewDays <= 0 ||
            value.RivalBankReceiptFactor is <= 0 or > 1 || value.RivalBankRateStress < 0 || value.RivalBankForecastMonths <= 0)
            throw new JsonException("Invalid F22 finance configuration");
        return value;
    });

    internal static F22Policy Value => Config.Value;
}
