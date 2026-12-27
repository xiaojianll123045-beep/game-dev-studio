// Company design §6.2 supplies the numbered steps. Market §9, talent §10,
// lang-os §1.4/§2.2 and automation §7.1 supply the intervening stages.
internal enum MonthClosePhase
{
    OpenLedger,
    MonthOpeningEvents,
    Payroll,
    RentAndLeases,
    AdministrativeCosts,
    TalentAttendance,
    ResearchProgress,
    TechnologyLifecycle,
    TalentGrowthAndGrades,
    TalentFatigueAndSatisfaction,
    TalentDepartureIntent,
    MarketPoolUpdate,
    MarketHardwareLifecycle,
    MarketPlatformSnapshot,
    MarketDemand,
    MarketOrderFulfillment,
    MarketRevenue,
    MarketReputationUpdate,
    DepreciationAndMaintenance,
    CampusConstruction,
    DebtService,
    RivalSettlement,
    AntitrustReview,
    TalentMarket,
    PlayerOffersAndPoaching,
    TalentDeparturesAndVacancyRecovery,
    AutomationConstruction,
    AutomationHiring,
    AutomationAssignment,
    EquityAndPublicFunding,
    Taxes,
    SolvencyReview,
    MonthlyReport,
}

internal interface IMonthClosePhaseHandler
{
    // Return false for an intentional early end. The handler owns the relevant
    // ledger and autosave branch. Exceptions propagate to StudioMonthTransaction.
    bool RunPhase(MonthClosePhase phase);
}

internal static class MonthCloseOrder
{
    private static readonly MonthClosePhase[] Phases =
    {
        MonthClosePhase.OpenLedger,                           // Company 1
        MonthClosePhase.MonthOpeningEvents,                   // Company 2
        MonthClosePhase.Payroll,                              // Company 3 / Talent 1
        MonthClosePhase.RentAndLeases,                        // Company 4
        MonthClosePhase.AdministrativeCosts,                  // Company 5
        MonthClosePhase.TalentAttendance,                     // Talent 2
        MonthClosePhase.ResearchProgress,                     // Company 6 / Talent 3
        MonthClosePhase.TechnologyLifecycle,                  // Language and OS
        MonthClosePhase.TalentGrowthAndGrades,                // Talent 4
        MonthClosePhase.TalentFatigueAndSatisfaction,         // Talent 5
        MonthClosePhase.TalentDepartureIntent,                // Talent 6
        MonthClosePhase.MarketPoolUpdate,                     // Company 7 / Market 1
        MonthClosePhase.MarketHardwareLifecycle,              // Market 2
        MonthClosePhase.MarketPlatformSnapshot,               // Market 3
        MonthClosePhase.MarketDemand,                         // Market 4
        MonthClosePhase.MarketOrderFulfillment,               // Market 5
        MonthClosePhase.MarketRevenue,                        // Market 6
        MonthClosePhase.MarketReputationUpdate,               // Market 7
        MonthClosePhase.DepreciationAndMaintenance,           // Company 8
        MonthClosePhase.CampusConstruction,                   // Company 9
        MonthClosePhase.DebtService,                          // Company 10
        MonthClosePhase.RivalSettlement,                      // Company 11 / Market 8
        MonthClosePhase.AntitrustReview,                      // Market 9
        MonthClosePhase.TalentMarket,                         // Talent 7
        MonthClosePhase.PlayerOffersAndPoaching,              // Talent 8 (pending offers and poaching)
        MonthClosePhase.TalentDeparturesAndVacancyRecovery,   // Talent 9 / Automation vacancy recovery
        MonthClosePhase.AutomationConstruction,              // Automation construction orders
        MonthClosePhase.AutomationHiring,                     // Talent 8 (new automatic offers) / Automation hiring
        MonthClosePhase.AutomationAssignment,                 // Automation assignment
        MonthClosePhase.EquityAndPublicFunding,               // Company 12
        MonthClosePhase.Taxes,                                // Company 13
        MonthClosePhase.SolvencyReview,                       // Company 14
        MonthClosePhase.MonthlyReport,                        // Company 15 / Market 10 / Talent 10
    };

    // The caller advances the clock first and retains the surrounding transaction.
    // Returning false also lets the caller skip the normal post-close path.
    internal static bool Run<THandler>(ref THandler handler) where THandler : IMonthClosePhaseHandler
    {
        foreach (var phase in Phases)
        {
            if (!handler.RunPhase(phase)) return false;
        }

        return true;
    }
}
