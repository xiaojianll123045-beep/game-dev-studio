using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal sealed record FixF11Balance(decimal ToolEnhancementCost, int MentorLevel, double ApprenticeWork,
    double LibraryWork, double OptimizerPerformance, double DebuggerRecovery, double LanguageQualityPerformance,
    double TrainingEfficiency, decimal LicensePayrollMonths, decimal LicenseMinimum, int LicenseMonths,
    double ShowcaseHalfLife, double ShowcaseUnits, double ShowcaseMaximum, decimal[] PromotionCosts, int[] PromotionMonths,
    int ServiceMinimumDeployments, decimal ServiceCostPayroll, decimal ServicePricePayroll, int StandardMinimumDeployments,
    decimal StandardCostPayroll, decimal BindingCostPayroll, decimal[] VersionCostPayroll, int VersionSupportMonths,
    decimal MigrationPayroll, double[] SoftwarePerformanceWeight, double UnsupportedWork, int ServiceMonths,
    decimal CertificationCostPayroll, int BindingMonths, decimal SuiteIntegrationPayroll,
    double SuiteComponentPricePremium, double SuiteAdditionalTargetPricePremium)
{
    private static readonly Lazy<FixF11Balance> Rules = new(() => JsonSerializer.Deserialize<FixF11Balance>(
        Godot.FileAccess.GetFileAsString("res://data/fix_f11_balance.json")) ?? throw new JsonException("F11 balance data is missing."));

    public B06LanguageBalance B06Quality { get; init; }

    internal static FixF11Balance Current => Rules.Value;
}

internal readonly record struct FixF11ToolBenefits(double Work, double Performance, double Recovery)
{
    internal static readonly FixF11ToolBenefits Neutral = new(1, 1, 1);

    internal double B06DefectGeneration { get; init; } = 1;
    internal double Defects(double delta) => delta < 0 ? delta * Recovery : delta * B06DefectGeneration;
}

internal static class FixF11Research
{
    internal static double SpecialistWork(int rank, int level, double attendance, bool mentor)
    {
        var rules = FixF11Balance.Current;
        if (level <= 0) return mentor ? attendance * rules.ApprenticeWork : 0;
        int specialtyRank = TalentProgression.Evaluate(level, 0).Rank;
        return TalentProgression.EffectivePersonMonths(Math.Min(rank, specialtyRank), level, attendance, 1);
    }

    internal static decimal SpecialistTeamWork(TalentApplicant[] team, IReadOnlyDictionary<long, double> shares)
    {
        bool mentor = team.Any(person => person.Ability >= FixF11Balance.Current.MentorLevel);
        return team.Sum(person => (decimal)(SpecialistWork(person.Rank, person.Ability, 1, mentor) *
            (shares?.GetValueOrDefault(person.Id, 1) ?? 1)));
    }

    internal static FixF11ToolBenefits Benefits(LanguageResearchSupplement research, string language, string target, int year)
    {
        if (string.IsNullOrEmpty(language) || string.IsNullOrEmpty(target) ||
            research.QueryLanguageSystem(language, target, year) != TechSupportStatus.Supported)
            return FixF11ToolBenefits.Neutral;
        var rules = FixF11Balance.Current;
        double Level(LanguageToolComponent component) => research.ToolLevel(language, component, year) switch
        {
            1 => 1,
            2 => 1.5,
            _ => 0
        };
        var quality = research.FindPublishedLanguage(language)?.Plan?.Quality;
        var tuning = rules.B06Quality;
        double tooling = B06LanguageQuality.B06Axis(quality?.Tooling);
        return new(1 + Level(LanguageToolComponent.StandardLibrary) * rules.LibraryWork +
                B06LanguageQuality.B06Axis(quality?.EaseOfUse) * tuning.EaseWork + tooling * tuning.ToolingWork,
            research.RuntimeMultiplier(language, year),
            1 + Level(LanguageToolComponent.Debugger) * rules.DebuggerRecovery + tooling * tuning.ToolingRecovery)
        {
            B06DefectGeneration = 1 - B06LanguageQuality.B06Axis(quality?.Reliability) * tuning.ReliabilityDefects
        };
    }
}
