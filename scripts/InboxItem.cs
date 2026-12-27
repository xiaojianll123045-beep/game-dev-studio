using System;

internal enum InboxCategory { Automation, Company, Talent, Market, Difficulty, LanguageOs }
internal enum InboxSeverity { Info, Warning, Critical }
internal enum InboxRoute { Automation, Finance, Campus, Staff, Market, Licensing, Regulation, Language, OperatingSystem }
internal enum InboxEventKind
{
    AutomationWorkstationsBlocked,
    AutomationLandNeeded,
    AutomationBuildRejected,
    AutomationHiringShortage,
    AutomationWageCap,
    AutomationLayoffs,
    AutomationPoachingResponse,
    AutomationActivity,
    CompanyDefault,
    CompanyRestructuring,
    CompanyLiquidation,
    CompanyRelocation,
    CompanySubsidyAssessment,
    CompanyFundAssessment,
    TalentDepartureIntent,
    TalentDeparted,
    TalentPoaching,
    TalentContractExpiring,
    TalentContractExpired,
    MarketShare,
    MarketObsolescence,
    MarketCompetitionExit,
    MarketPressure,
    MarketPressureUpdate,
    AntitrustWarning,
    AntitrustOpened,
    AntitrustClosed,
    AntitrustEnforced,
    LanguageReleased,
    LanguageToolCompleted,
    LanguageResearchStalled,
    OsReleased,
    OsVersionReleased,
    OsCompatibilityThreat,
    OsSupportEnded,
    CompanyMonthResults,
}

internal readonly record struct InboxIdentity(InboxEventKind Kind, string SubjectId, string OccurrenceId);

// SubjectId and OccurrenceId are stable domain IDs. SubjectName is display data only.
// A recurring unresolved decision reuses its ID. Distinct offers, versions, or cases use distinct occurrence IDs.
internal sealed record InboxItem(InboxEventKind Kind, InboxCategory Category, InboxSeverity Severity,
    string SubjectId, string SubjectName, string OccurrenceId, InboxRoute Route, bool RequiresDecision,
    int Month, string SubjectNameKey = null, string Detail = null)
{
    internal InboxIdentity Identity => new(Kind, SubjectId, OccurrenceId);
}

internal static class InboxCatalog
{
    // Producers apply the rules and supply factual outcomes. Thresholds belong to the
    // owning systems (数值稿 §§2.2, 4.5–4.6, 5.9, 6.3/6.7/6.9, 7.2/7.4–7.5).
    internal static (InboxCategory Category, InboxRoute Route, InboxSeverity Severity, bool RequiresDecision)
        For(InboxEventKind kind) => kind switch
    {
        InboxEventKind.AutomationWorkstationsBlocked => (InboxCategory.Automation, InboxRoute.Automation, InboxSeverity.Warning, true),
        InboxEventKind.AutomationLandNeeded => (InboxCategory.Automation, InboxRoute.Automation, InboxSeverity.Warning, true),
        InboxEventKind.AutomationBuildRejected => (InboxCategory.Automation, InboxRoute.Automation, InboxSeverity.Warning, true),
        InboxEventKind.AutomationHiringShortage => (InboxCategory.Automation, InboxRoute.Automation, InboxSeverity.Warning, true),
        InboxEventKind.AutomationWageCap => (InboxCategory.Automation, InboxRoute.Automation, InboxSeverity.Warning, true),
        InboxEventKind.AutomationLayoffs => (InboxCategory.Automation, InboxRoute.Automation, InboxSeverity.Critical, true),
        InboxEventKind.AutomationPoachingResponse => (InboxCategory.Automation, InboxRoute.Automation, InboxSeverity.Warning, true),
        InboxEventKind.AutomationActivity => (InboxCategory.Automation, InboxRoute.Automation, InboxSeverity.Info, false),
        InboxEventKind.CompanyMonthResults => (InboxCategory.Company, InboxRoute.Finance, InboxSeverity.Info, false),
        InboxEventKind.CompanyDefault => (InboxCategory.Company, InboxRoute.Finance, InboxSeverity.Critical, true),
        InboxEventKind.CompanyRestructuring => (InboxCategory.Company, InboxRoute.Finance, InboxSeverity.Critical, true),
        InboxEventKind.CompanyLiquidation => (InboxCategory.Company, InboxRoute.Finance, InboxSeverity.Critical, false),
        InboxEventKind.CompanyRelocation => (InboxCategory.Company, InboxRoute.Campus, InboxSeverity.Info, false),
        InboxEventKind.CompanySubsidyAssessment => (InboxCategory.Company, InboxRoute.Finance, InboxSeverity.Info, false),
        InboxEventKind.CompanyFundAssessment => (InboxCategory.Company, InboxRoute.Finance, InboxSeverity.Info, false),
        InboxEventKind.TalentDepartureIntent => (InboxCategory.Talent, InboxRoute.Staff, InboxSeverity.Warning, true),
        InboxEventKind.TalentDeparted => (InboxCategory.Talent, InboxRoute.Staff, InboxSeverity.Info, false),
        InboxEventKind.TalentPoaching => (InboxCategory.Talent, InboxRoute.Staff, InboxSeverity.Warning, true),
        InboxEventKind.TalentContractExpiring => (InboxCategory.Talent, InboxRoute.Staff, InboxSeverity.Warning, false),
        InboxEventKind.TalentContractExpired => (InboxCategory.Talent, InboxRoute.Staff, InboxSeverity.Info, false),
        InboxEventKind.MarketShare => (InboxCategory.Market, InboxRoute.Market, InboxSeverity.Info, false),
        InboxEventKind.MarketObsolescence => (InboxCategory.Market, InboxRoute.Market, InboxSeverity.Info, false),
        InboxEventKind.MarketCompetitionExit => (InboxCategory.Market, InboxRoute.Market, InboxSeverity.Info, false),
        InboxEventKind.MarketPressure => (InboxCategory.Market, InboxRoute.Licensing, InboxSeverity.Warning, true),
        InboxEventKind.MarketPressureUpdate => (InboxCategory.Market, InboxRoute.Licensing, InboxSeverity.Info, false),
        InboxEventKind.AntitrustWarning => (InboxCategory.Difficulty, InboxRoute.Regulation, InboxSeverity.Warning, false),
        InboxEventKind.AntitrustOpened => (InboxCategory.Difficulty, InboxRoute.Regulation, InboxSeverity.Critical, true),
        InboxEventKind.AntitrustClosed => (InboxCategory.Difficulty, InboxRoute.Regulation, InboxSeverity.Info, false),
        InboxEventKind.AntitrustEnforced => (InboxCategory.Difficulty, InboxRoute.Regulation, InboxSeverity.Warning, false),
        InboxEventKind.LanguageReleased => (InboxCategory.LanguageOs, InboxRoute.Language, InboxSeverity.Info, false),
        InboxEventKind.LanguageToolCompleted => (InboxCategory.LanguageOs, InboxRoute.Language, InboxSeverity.Info, false),
        InboxEventKind.LanguageResearchStalled => (InboxCategory.LanguageOs, InboxRoute.Language, InboxSeverity.Warning, false),
        InboxEventKind.OsReleased => (InboxCategory.LanguageOs, InboxRoute.OperatingSystem, InboxSeverity.Info, false),
        InboxEventKind.OsVersionReleased => (InboxCategory.LanguageOs, InboxRoute.OperatingSystem, InboxSeverity.Info, false),
        InboxEventKind.OsCompatibilityThreat => (InboxCategory.LanguageOs, InboxRoute.OperatingSystem, InboxSeverity.Warning, false),
        InboxEventKind.OsSupportEnded => (InboxCategory.LanguageOs, InboxRoute.OperatingSystem, InboxSeverity.Info, false),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
