using System;
using System.Text.Json;

internal sealed record FixF23Difficulty(int TitleRollMonths, int TitleChance, int MinProductionMonths, int MaxProductionMonths,
    int PromotionAge, double Discount, int PriceReviewAge, double SalesLossRatio, int FreeAge,
    double GenerationAgeRatio, double GenerationLeadRatio, double ReserveRatio, double BoardTemperatureRatio);

internal sealed partial record FixF23DecisionRules(FixF23Difficulty[] Difficulty, int GameTeamSize, double QualityWorkShare,
    double QualityBugFixesPerPersonMonth, int SoftwareUpgradeInterval, int SoftwareSubscriptionMonths,
    double SoftwareScopeReach, double SoftwareTrustReach, double SoftwareCaptureShare, double SoftwareUpgradePriceRatio,
    OsHardwareTarget HistoricalTimeSharingTarget)
{
    private static readonly Lazy<FixF23DecisionRules> Config = new(() =>
    {
        var settings = JsonSerializer.Deserialize<FixF23DecisionRules>(Godot.FileAccess.GetFileAsString(
            "res://scripts/industry_competitor/fix_f23_decisions.json"));
        if (settings?.Difficulty is not { Length: 5 } || settings.GameTeamSize <= 0 ||
            settings.QualityWorkShare is <= 0 or >= 1 || !(settings.QualityBugFixesPerPersonMonth > 0) ||
            settings.SoftwareUpgradeInterval <= 0 || settings.SoftwareSubscriptionMonths <= 0 || settings.SoftwareScopeReach is < 0 or > 1 ||
            settings.HistoricalTimeSharingTarget?.Valid != true || settings.SoftwareUpgradePriceRatio is <= 0 or > 1 || settings.SoftwareTrustReach is < 0 or > 1 || settings.SoftwareCaptureShare is <= 0 or > 1 || Array.Exists(settings.Difficulty, rule => rule == null ||
                rule.TitleRollMonths <= 0 || rule.TitleChance is < 0 or > 100 || rule.MinProductionMonths < 3 ||
                rule.MaxProductionMonths < rule.MinProductionMonths || rule.MaxProductionMonths > 23 ||
                rule.PromotionAge < 0 || rule.Discount is < 0 or > 1 || rule.PriceReviewAge < 0 ||
                rule.SalesLossRatio is < 0 or > 1 || rule.FreeAge < 0 || !(rule.GenerationAgeRatio > 0) ||
                rule.GenerationLeadRatio < 0 || rule.ReserveRatio < 1 || !(rule.BoardTemperatureRatio > 0)))
            throw new JsonException("Invalid F23 competitor decision rules");
        return settings;
    });

    internal static FixF23DecisionRules Current => Config.Value;
    internal static FixF23Difficulty For(GlobalSettings.Difficulty level) => Current.Difficulty[(int)AiDifficultyRules.Normalize(level) - 1];
}
