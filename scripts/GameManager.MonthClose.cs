using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal void RecordStudioPractice(StudioLegacy.Branch branch, double work, int? workMonth = null)
    {
        if (!HasIndustryCampaign) return;
        int? month = workMonth ?? ClosingPostingMonth;
        if (month is int activeMonth) LegacyTalents.RecordPendingPractice(branch, activeMonth, work);
    }

    private void SettleStudioPractice()
    {
        int closingMonth = GameMonth - 1;
        int year = CalendarYearAt(closingMonth);
        int month = closingMonth % 12 + 1;
        ulong domainSeed = ReplayStreams?.DomainSeed("studio-talent-practice") ?? (ulong)_calendar.StartYear;
        int seed = unchecked((int)(domainSeed ^ (domainSeed >> 32)) + LegacyTalents.Generation);
        var activity = LegacyTalents.TakePendingPractice(closingMonth);
        var upgrade = LegacyTalents.SettlePracticeMonth(seed, year, month, activity);
        _empMgr.SettleFounderPractice(seed, year, closingMonth);
        if (upgrade is not { } result || IndustryHeadless) return;
        PublishAfterMonth(() =>
        {
            string name = Loc.Tr(StudioLegacy.BranchNameKey(result.Branch));
            ShowToast(Loc.Tr("legacy.industry.upgraded_title"), Loc.TrF("legacy.industry.upgraded_body", name, result.NewRank), DeskTeal);
        });
    }

    private LanguageResearchPortfolio _languageResearch;
    internal LanguageResearchPortfolio LanguageResearch => _languageResearch ??= new LanguageResearchPortfolio(
        TechHistoryCatalog.Current,
        B06PublishResearchedLanguage,
        id => TechAvailability.IsLanguageAvailable(id),
        id => TechAvailability.IsSystemAvailable(id),
        F11LanguageAllowed,
        id => TechAvailability.GetSystemPublisher(id),
        findSystem: FindResearchSystem,
        languagePublisher: id => TechAvailability.GetLanguagePublisher(id),
        mayDevelopLanguage: CanDevelopCatalogLanguage,
        hasOpeningCompatibility: (language, system) => TechAvailability.IsOpeningLanguageAvailable(language) &&
            TechAvailability.IsOpeningSystemAvailable(system),
        newProjectGuid: static prefix => IndustryReplay.Id("language-research/" + prefix),
        openingRoute: QueryAnnualResearchLanguageRoute);

    internal event Action<MonthClosePhase> StudioMonthPhaseCompleted;

#if DEBUG
    // The probe buffers numeric samples; no logging or formatting occurs during settlement.
    internal static Action<int, string, double, long> RivalCloseSample;
    internal static Action<int, string, bool> RivalCloseBoundary;

    private readonly struct RivalCloseMeasurement(string name, int month) : IDisposable
    {
        private readonly Action<int, string, double, long> _sample = RivalCloseSample;
        private readonly long _start = RivalCloseSample == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        private readonly long _bytes = RivalCloseSample == null ? 0 : GC.GetAllocatedBytesForCurrentThread();

        public void Dispose()
        {
            if (_sample == null) return;
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
            _sample(month, name, ms, GC.GetAllocatedBytesForCurrentThread() - _bytes);
        }
    }
#endif

#if DEBUG
    internal Action<MonthClosePhase, double> EcoPhaseElapsed { get; set; }
#endif

    private void RunStudioMonthPhases()
    {
        var close = new StudioMonthPhaseHandler(this);
        try
        {
            if (!MonthCloseOrder.Run(ref close)) return;
            SettleStudioPractice();
            DoMonthPhase(ModAPI.MonthlyPhase.AutoSave, MonthEndPhase_AutoSave);
            ModAPI.FireHooks(ModAPI.GameHook.AfterMonthEnd);
            if (MonthPrefetchEnabled) PublishAfterMonth(PrepareNextMonthPrefetch);
        }
        catch
        {
            DiscardDmFoundryPaidRevenue(close.FoundryPaidRevenueMonth ?? Kernel.InFlight ?? GameMonth);
            if (Kernel.InFlight.HasValue)
            {
                Kernel.Interrupted = true;
                Paused = true;
            }
            throw;
        }
        finally
        {
            DynamicMarketMonth = null;
            KernelPhase = null;
            ReleaseMonthPrefetch();
        }
    }

    private sealed class StudioMonthPhaseHandler(GameManager game) : IMonthClosePhaseHandler
    {
        private List<Team> _developingTeams;
        private int? _lastObservedBeforeGap;
        private long _priorRivalShipments;
        private double _priorOwnedWaferStarts;
        private double _internetEngineerMonths;
        private ThermalPeriod _climateService;
        private Dictionary<(string Region, int Form), double> _osBuyerQuotas;
        private bool _openedKernel;
        private bool _terminalDuringPersonnel;
        public int? FoundryPaidRevenueMonth { get; private set; }

        private void Legacy(ModAPI.MonthlyPhase phase, Action action) => game.DoMonthPhase(phase, action);

        public bool RunPhase(MonthClosePhase phase)
        {
            game.SetDmFirmRiskPhase(phase);
#if DEBUG
            if (game.EcoPhaseElapsed is { } observe)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                try { return ExecutePhase(phase); }
                finally { observe(phase, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds); }
            }
#endif
            return ExecutePhase(phase);
        }

        private bool ExecutePhase(MonthClosePhase phase)
        {
            var detail = phase switch
            {
                MonthClosePhase.OpenLedger => "month.progress.opening",
                MonthClosePhase.Payroll or MonthClosePhase.TalentGrowthAndGrades or MonthClosePhase.TalentMarket => "month.progress.staff",
                MonthClosePhase.ResearchProgress => "month.progress.research",
                MonthClosePhase.MarketPoolUpdate or MonthClosePhase.MarketDemand => "month.progress.market",
                MonthClosePhase.MarketOrderFulfillment => "month.progress.delivery",
                MonthClosePhase.MarketRevenue or MonthClosePhase.EquityAndPublicFunding => "month.progress.finance",
                MonthClosePhase.RivalSettlement => "month.progress.companies",
                MonthClosePhase.MonthlyReport => "month.progress.report",
                _ => null
            };
            if (detail != null) game.DrawMonthDetail(detail);
            using var firmTransfers = game.TrackDmFirmTransfers(phase);
            switch (phase)
            {
                case MonthClosePhase.OpenLedger:
                    OpenKernel();
                    if (_openedKernel)
                    {
                        game.BeginDmEnterpriseMonth();
                        game.OpenDmFirmRiskMonth();
                    }
                    game._cardSystem.CloseMonth(game.GameMonth);
                    game._res.OpenMonthlyLedger();
                    game._techMgr.BeginEngineRevenueMonth();
                    _climateService = game.CaptureClimateService();
                    _priorOwnedWaferStarts = game.Engineering.WaferStarts.Values.Sum();
                    break;
                case MonthClosePhase.MonthOpeningEvents:
                    game.ApplyStep6ModCommands();
                    game.RenewSupplyDiscounts();
                    int fragments = game.GetNodeOrNull<StoryEvents>("StoryEvents")?.Fragments.Count ?? 0;
                    Legacy(ModAPI.MonthlyPhase.BlackSwanTick, game.MonthEndPhase_BlackSwanTick);
                    Legacy(ModAPI.MonthlyPhase.AchievementCardCheck, game.MonthEndPhase_AchievementCardCheck);
                    Legacy(ModAPI.MonthlyPhase.DebtCrashRecovery, game.MonthEndPhase_DebtCrashRecovery);
                    Legacy(ModAPI.MonthlyPhase.StoryEventsTick, game.MonthEndPhase_StoryEventsTick);
                    int newFragments = (game.GetNodeOrNull<StoryEvents>("StoryEvents")?.Fragments.Count ?? 0) - fragments;
                    game.RecordStudioPractice(StudioLegacy.Branch.Creativity, newFragments);
                    break;
                case MonthClosePhase.Payroll:
                    Legacy(ModAPI.MonthlyPhase.PaySalaries, game.MonthEndPhase_PaySalaries);
                    break;
                case MonthClosePhase.RentAndLeases:
                    Legacy(ModAPI.MonthlyPhase.PayRent, game.MonthEndPhase_PayRent);
                    game.CloseCampusOfficeRent();
                    if (game.HasIndustryCampaign) game.CloseEcoOfficesMonth();
                    RecordPremisesPractice();
                    break;
                case MonthClosePhase.AdministrativeCosts:
                    game.CloseCompanyAdministrativeCosts();
                    break;
                case MonthClosePhase.TalentAttendance:
                    // TeamDevelopment can release teams before their final month's experience is granted.
                    _developingTeams = game._teamMgr.Teams.Where(t => t.Task == TeamTask.DevelopGame &&
                        t.CurrentProject?.Phase == DevPhase.Developing).ToList();
                    break;
                case MonthClosePhase.ResearchProgress:
                    if (_openedKernel && game.HasIndustryCampaign) game.NormalizeLegacyPressure();
                    InKernel(IndustryKernelPhase.Macro, () => game.SettleKernelMacro(_lastObservedBeforeGap.HasValue, applyRegulation: false));
                    if (_openedKernel) game.RecheckDmFirmMacroShock();
                    if (_openedKernel) _priorRivalShipments = game.KernelRivalShipments();
                    if (_openedKernel && game.HasIndustryCampaign) game.EcoAllocateTranslationHours(game.WorkMonthDays);
                    InKernel(IndustryKernelPhase.Finance, game.PlanF22RivalWorkingCapital);
                    if (game.Automation.AssignEnabled) game.RunProductAssignments();
                    if (_openedKernel && game.HasIndustryCampaign)
                        _internetEngineerMonths = game.InternetAvailableEngineers(settled: true);
                    game.PublishMarketLanguageUsage();
                    game.ProcessProducers();
                    SettleGameDevelopmentPractice();
                    game.ProcessProducers();
                    game._crisisSys.ProcessDueEvents();
                    Legacy(ModAPI.MonthlyPhase.TeamChemistry, game.MonthEndPhase_TeamChemistry);
                    game.CloseCorporateResearchMonth();
                    if (_openedKernel)
                    {
                        game.AdvanceTechnicalAssetResearch();
                        game.SettleLanguageBusinessMonth();
                        InKernel(IndustryKernelPhase.Production, () =>
                        {
                            game.AdvancePlayerHardwareCrew();
#if DEBUG
                            using (new RivalCloseMeasurement("ResearchProgress.SettleKernelProduction", game.GameMonth))
#endif
                            game.SettleKernelProduction();
#if DEBUG
                            using (new RivalCloseMeasurement("ResearchProgress.SettleRivalSoftwareTestEquipment", game.GameMonth))
#endif
                            game.SettleRivalSoftwareTestEquipment();
                        });
                    }
#if DEBUG
                    using (new RivalCloseMeasurement("ResearchProgress.AdvanceRivalProductResearch", game.GameMonth))
#endif
                    game.AdvanceRivalProductResearch();
                    game.AdvanceAcquiredOperatingSystems();
                    game.CloseAcquiredEngineSubscriptions();
#if DEBUG
                    using (new RivalCloseMeasurement("ResearchProgress.CloseAcquiredOperations", game.GameMonth))
#endif
                    game.CloseAcquiredOperations();
                    break;
                case MonthClosePhase.TechnologyLifecycle:
                    Legacy(ModAPI.MonthlyPhase.EngineMonthlyTick, game.MonthEndPhase_EngineMonthlyTick);
                    Legacy(ModAPI.MonthlyPhase.TechDebtTick, game.MonthEndPhase_TechDebtTick);
                    game.AdvanceHardwareTapeouts();
                    game.FlushOsEvents();
                    InKernel(IndustryKernelPhase.Production, () => game.CloseInternetMonth(_internetEngineerMonths));
                    break;
                case MonthClosePhase.TalentGrowthAndGrades:
                    Legacy(ModAPI.MonthlyPhase.EmployeeExpSettle, () => game.MonthEndPhase_EmployeeExpSettle(_developingTeams));
                    break;
                case MonthClosePhase.TalentFatigueAndSatisfaction:
                    Legacy(ModAPI.MonthlyPhase.EmployeeFatigueTick, game.MonthEndPhase_EmployeeFatigueTick);
                    if (!game._gameOver) Legacy(ModAPI.MonthlyPhase.EmployeeSatisfaction, game.MonthEndPhase_EmployeeSatisfaction);
                    _terminalDuringPersonnel = game._gameOver;
                    break;
                case MonthClosePhase.TalentDepartureIntent:
                    // The satisfaction default computes departure intent from the same employee health facts.
                    break;
                case MonthClosePhase.MarketPoolUpdate:
#if DEBUG
                    using (new RivalCloseMeasurement("MarketPool.Trend", game.GameMonth))
#endif
                    Legacy(ModAPI.MonthlyPhase.MarketTrendTick, game.MonthEndPhase_MarketTrendTick);
#if DEBUG
                    using (new RivalCloseMeasurement("MarketPool.CloseChannels", game.GameMonth))
#endif
                    game.CloseMarketChannels();
#if DEBUG
                    using (new RivalCloseMeasurement("MarketPool.ClosePublication", game.GameMonth))
#endif
                    game.FixF02ClosePublication();
#if DEBUG
                    using (new RivalCloseMeasurement("MarketPool.OpenRegionalHardware", game.GameMonth))
#endif
                    game.OpenRegionalHardwareMonth();
#if DEBUG
                    using (new RivalCloseMeasurement("MarketPool.OpenDmCore", game.GameMonth))
#endif
                    InKernel(IndustryKernelPhase.Market, game.OpenDmCoreMonth);
                    if (game.DynamicMarketMonth is { } marketMonth) InKernel(IndustryKernelPhase.Market, () =>
                    {
#if DEBUG
                        using (new RivalCloseMeasurement("MarketPool.FreezeRetail", game.GameMonth))
#endif
                        game.FreezeDmRetail();
                        if (marketMonth.Trust == null || game.DynamicMarket.Trust.LastFrozenMonth != marketMonth.Month)
                            throw new InvalidOperationException("Retail must freeze visible trust before market settlement");
#if DEBUG
                        game.RecordDmRetailDiagnostics(marketMonth, "frozen");
#endif
                    });
                    break;
                case MonthClosePhase.MarketHardwareLifecycle:
                    Legacy(ModAPI.MonthlyPhase.ConsoleLifecycle, game.MonthEndPhase_ConsoleLifecycle);
#if DEBUG
                    using (new RivalCloseMeasurement("Hardware.Tick", game.GameMonth))
#endif
                    InKernel(IndustryKernelPhase.Market, game.TickIndustryHardware);
                    break;
                case MonthClosePhase.MarketPlatformSnapshot:
                    InKernel(IndustryKernelPhase.Market, () => game.SettlePlatformNetwork(game.GameMonth));
                    InKernel(IndustryKernelPhase.Market, () => game.SettleIndustryOperatingSystem(_lastObservedBeforeGap));
                    break;
                case MonthClosePhase.MarketDemand:
                    InKernel(IndustryKernelPhase.Market, () =>
                    {
                        int procurementStart = game.CaptureDmProcurementLedger();
#if DEBUG
                        using (new RivalCloseMeasurement("MarketDemand.Software", game.GameMonth))
#endif
                            game.SettleRegionalSoftwareMarket();
                        game.RecordDmProcurementDue(procurementStart);
                    });
                    if (_openedKernel)
                    {
#if DEBUG
                        using (new RivalCloseMeasurement("MarketDemand.Os", game.GameMonth))
#endif
                            _osBuyerQuotas = game.QuoteRegionalOsDemand();
                    }
                    break;
                case MonthClosePhase.MarketOrderFulfillment:
#if DEBUG
                    using (new RivalCloseMeasurement("Delivery.Foundry", game.GameMonth))
#endif
                    game.SettleFoundryMonth();
                    if (_openedKernel && game.HasIndustryCampaign)
                    {
                        int observedMonth = game.GameMonth;
                        FoundryPaidRevenueMonth = observedMonth;
                        game.SealDmFoundryPaidRevenue(observedMonth);
                    }
#if DEBUG
                    using (new RivalCloseMeasurement("Delivery.Recovery", game.GameMonth))
#endif
                    InKernel(IndustryKernelPhase.Market, game.EcoFoundryRecoveryMonth);
#if DEBUG
                    using (new RivalCloseMeasurement("Delivery.Channels", game.GameMonth))
#endif
                    InKernel(IndustryKernelPhase.Market, game.SettleCompetitorChannels);
#if DEBUG
                    using (new RivalCloseMeasurement("Delivery.Os", game.GameMonth))
#endif
                    InKernel(IndustryKernelPhase.Market, () => game.SettleRegionalOsMarket(_osBuyerQuotas));
#if DEBUG
                    using (new RivalCloseMeasurement("Delivery.Preinstall", game.GameMonth))
#endif
                    InKernel(IndustryKernelPhase.Market, game.FinishSoftwarePreinstallMonth);
                    break;
                case MonthClosePhase.MarketRevenue:
                    game.PayDeferredGameSales();
                    Legacy(ModAPI.MonthlyPhase.IPUniverseTick, game.MonthEndPhase_IPUniverseTick);
                    Legacy(ModAPI.MonthlyPhase.MonthlySales, game.MonthEndPhase_MonthlySales);
                    game._devMgr.SettleTargetMarkets();
                    Legacy(ModAPI.MonthlyPhase.ServerMonthlyTick, game.MonthEndPhase_ServerMonthlyTick);
                    Legacy(ModAPI.MonthlyPhase.LiveOpsTick, game.MonthEndPhase_LiveOpsTick);
                    float inspiration = game._res.Inspiration;
                    Legacy(ModAPI.MonthlyPhase.ResourceMonthEnd, game.MonthEndPhase_ResourceMonthEnd);
                    double earnedInspiration = game._res.Inspiration - inspiration - game.LegacyTalents.MonthlyInspiration;
                    game.RecordStudioPractice(StudioLegacy.Branch.Creativity, earnedInspiration);
                    Legacy(ModAPI.MonthlyPhase.OutsourceTick, game.MonthEndPhase_OutsourceTick);
                    Legacy(ModAPI.MonthlyPhase.PublishingMonthly, game.MonthEndPhase_PublishingMonthly);
                    game.SettleFranchiseMonth();
                    InKernel(IndustryKernelPhase.Market, game.TickIndustryCommerce);
                    break;
                case MonthClosePhase.MarketReputationUpdate:
                    Legacy(ModAPI.MonthlyPhase.FanUpdate, game.MonthEndPhase_FanUpdate);
                    Legacy(ModAPI.MonthlyPhase.PlayerTrustDecay, game.MonthEndPhase_PlayerTrustDecay);
                    Legacy(ModAPI.MonthlyPhase.AudienceTick, game.MonthEndPhase_AudienceTick);
                    Legacy(ModAPI.MonthlyPhase.FanPetition, game.MonthEndPhase_FanPetition);
                    if (game.DynamicMarketMonth != null) InKernel(IndustryKernelPhase.Market, game.CloseDmRetail);
                    InKernel(IndustryKernelPhase.Finance, game.CloseDmCoreSurvey);
                    break;
                case MonthClosePhase.DepreciationAndMaintenance:
                    if (_climateService != null) game.PayClimateService(_climateService);
                    game.SettleCampusLighting();
                    Legacy(ModAPI.MonthlyPhase.WindInsuranceDecay, game.MonthEndPhase_WindInsuranceDecay);
                    Legacy(ModAPI.MonthlyPhase.EngineMaintenance, game.MonthEndPhase_EngineMaintenance);
                    game.CloseOfficeComputers();
                    InKernel(IndustryKernelPhase.Finance, () =>
                    {
                        game.TickIndustryServiceLife();
                        game.TickTechMaintenance();
                        game.TickIndustryCrisis();
                        game.TickIndustryEndgame();
                        game.CloseRivalFactoryInventory();
                        game.CloseRivalWarehouses();
                    });
                    break;
                case MonthClosePhase.CampusConstruction:
                    InKernel(IndustryKernelPhase.Finance, game.AdvanceCampusOfficeMonth);
                    game.CloseCompanyCampusOperations();
                    break;
                case MonthClosePhase.DebtService:
                    Legacy(ModAPI.MonthlyPhase.LoanProcessing, game.MonthEndPhase_LoanProcessing);
                    game.PrepareDmPlayerBankDue();
                    InKernel(IndustryKernelPhase.Finance, game.SettleDue);
                    break;
                case MonthClosePhase.RivalSettlement:
                    if (!game._gameOver)
                    {
                        var payrollOpening = game.CaptureDmRivalPayroll();
#if DEBUG
                        using (new RivalCloseMeasurement("Rival.Legacy", game.GameMonth))
#endif
                            Legacy(ModAPI.MonthlyPhase.CompetitorTick, game.MonthEndPhase_CompetitorTick);
#if DEBUG
                        RivalCloseBoundary?.Invoke(game.GameMonth, "Rival.RecordDmRivalPayroll", true);
#endif
                        game.RecordDmRivalPayroll(payrollOpening);
#if DEBUG
                        RivalCloseBoundary?.Invoke(game.GameMonth, "Rival.RecordDmRivalPayroll", false);
#endif
                    }
                    InKernel(IndustryKernelPhase.Market, () => {
#if DEBUG
                        RivalCloseBoundary?.Invoke(game.GameMonth, "Rival.TickIndustryRivals", true);
                        using (new RivalCloseMeasurement("Rival.TickIndustryRivals", game.GameMonth))
#endif
                            game.TickIndustryRivals();
#if DEBUG
                        RivalCloseBoundary?.Invoke(game.GameMonth, "Rival.TickIndustryRivals", false);
                        using (new RivalCloseMeasurement("Rival.LaunchContracts", game.GameMonth))
#endif
                            game._competitor?.SettleF05LaunchContracts(game.GameMonth);
                    });
                    InKernel(IndustryKernelPhase.Finance, () =>
                    {
#if DEBUG
                        using var measurement = new RivalCloseMeasurement("Rival.Finance", game.GameMonth);
#endif
                        var bankOpening = game.CaptureDmRivalBank();
#if DEBUG
                        using (new RivalCloseMeasurement("Finance.Liquidation", game.GameMonth))
#endif
                        game.TickCompetitorLiquidation();
#if DEBUG
                        using (new RivalCloseMeasurement("Finance.Bank", game.GameMonth))
#endif
                        game.RecordDmRivalBank(bankOpening);
#if DEBUG
                        using (new RivalCloseMeasurement("Finance.Liquidity", game.GameMonth))
#endif
                        game.CheckDmRivalLiquidity();
#if DEBUG
                        using (new RivalCloseMeasurement("Finance.Diplomacy", game.GameMonth))
#endif
                        game.CloseDiplomacyReceipts();
                    });
                    InKernel(IndustryKernelPhase.Organization, () =>
                    {
#if DEBUG
                        using var measurement = new RivalCloseMeasurement("Rival.Organizations", game.GameMonth);
#endif
                        // Governance closes Empire’s raw capex accumulator. Preserve the amount for the tax statement.
                        game.Kernel.Finance.Pending.DivisionCapex ??= game.Empire.PendingCapex;
                        game.CloseIndustryOrganizations();
                    });
                    if (!game._gameOver)
                    {
#if DEBUG
                        using (new RivalCloseMeasurement("Rival.Kernel", game.GameMonth))
#endif
                            InKernel(IndustryKernelPhase.Rivals, () => game.SettleKernelRivals(planRegulation: false));
#if DEBUG
                        using (new RivalCloseMeasurement("Rival.Research", game.GameMonth))
#endif
                            game.PlanRivalProductResearch();
                    }
                    break;
                case MonthClosePhase.AntitrustReview:
                    if (!game._gameOver) InKernel(IndustryKernelPhase.Rivals, game.CloseCareerRegulation);
                    break;
                case MonthClosePhase.TalentMarket:
                    if (!game._gameOver) game.TickTalentMarket();
                    break;
                case MonthClosePhase.PlayerOffersAndPoaching:
                    if (!game._gameOver)
                    {
                        Legacy(ModAPI.MonthlyPhase.EmployeePoaching, game.MonthEndPhase_EmployeePoaching);
                        _terminalDuringPersonnel |= game._gameOver;
                    }
                    break;
                case MonthClosePhase.TalentDeparturesAndVacancyRecovery:
                    if (!game._gameOver)
                    {
                        if (ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem))
                        {
                            game.SettleTalentResignations();
                            game.SettleTalentAiResignations();
                        }
                        game.RetireDueStaff();
                        _terminalDuringPersonnel |= game._gameOver;
                    }
                    if (!game._gameOver)
                    {
                        Legacy(ModAPI.MonthlyPhase.FounderLegacyTick, game.MonthEndPhase_FounderLegacyTick);
                        game.RecoverAutomationMonth();
                        Legacy(ModAPI.MonthlyPhase.ContractRefresh, game.MonthEndPhase_ContractRefresh);
                        if (_openedKernel && game.HasIndustryCampaign) game.ApplyEcoCostPolicy();
                    }
                    break;
                case MonthClosePhase.AutomationConstruction:
                    if (!game._gameOver) game.RunAutomationConstruction();
                    break;
                case MonthClosePhase.AutomationHiring:
                    if (!game._gameOver) game.RunAutomationHiring();
                    break;
                case MonthClosePhase.AutomationAssignment:
                    if (!game._gameOver) game.RunAutomationAssignment();
                    game.ResetStudioMonthAttendance();
                    break;
                case MonthClosePhase.EquityAndPublicFunding:
                    if (!game._gameOver) game.CloseCompanyPublicFunding();
                    break;
                case MonthClosePhase.Taxes:
                    InKernel(IndustryKernelPhase.Finance, () =>
                    {
                        var taxOpening = game.CaptureDmTaxLiquidity();
                        game.CloseStudioCorporateTaxes();
                        game.CloseCapitalBooks();
                        game.RecordDmTaxLiquidity(taxOpening);
                        if (game.HasIndustryCampaign) game.CloseIndustryGroupMonth();
#if DEBUG
                        game.KernelAfterFinanceProbe?.Invoke();
#endif
                    });
                    break;
                case MonthClosePhase.SolvencyReview:
#if DEBUG
                    using (new RivalCloseMeasurement("Solvency.CompleteKernel", game.GameMonth))
#endif
                    CompleteKernel();
                    if (!_terminalDuringPersonnel)
                    {
                        Legacy(ModAPI.MonthlyPhase.GameOverCheck, game.MonthEndPhase_GameOverCheck);
                        game.ObserveCompanyInsuranceRisk();
                        game.ExpireStudioEvents();
                    }
                    if (game._gameOver)
                    {
                        if (!_terminalDuringPersonnel) game.MonthEndPhase_ProfitLogging();
                        game._res.CloseMonthlyLedger();
                        if (!_terminalDuringPersonnel)
                        {
                            game.PostIndustryOfficeReports();
                            game.PublishMonthlyInbox();
                            Legacy(ModAPI.MonthlyPhase.AutoSave, game.MonthEndPhase_AutoSave);
                        }
                        return false;
                    }
                    break;
                case MonthClosePhase.MonthlyReport:
                    game._empMgr.ReturnTrainees(game.BusinessDay);
                    Legacy(ModAPI.MonthlyPhase.AnnualAwards, game.MonthEndPhase_AnnualAwards);
                    Legacy(ModAPI.MonthlyPhase.EraMilestone, game.MonthEndPhase_EraMilestone);
                    Legacy(ModAPI.MonthlyPhase.AchievementCheck, game.MonthEndPhase_AchievementCheck);
                    Legacy(ModAPI.MonthlyPhase.TutorialTick, game.MonthEndPhase_TutorialTick);
                    Legacy(ModAPI.MonthlyPhase.VictoryCheck, game.MonthEndPhase_VictoryCheck);
                    game.PublishAutomationMonth();
                    game.PublishMonthlyInbox();
                    Legacy(ModAPI.MonthlyPhase.QuarterlyReport, game.MonthEndPhase_QuarterlyReport);
                    Legacy(ModAPI.MonthlyPhase.IndustryNews, game.MonthEndPhase_IndustryNews);
                    Legacy(ModAPI.MonthlyPhase.NewSystemsTick, game.MonthEndPhase_NewSystemsTick);
                    Legacy(ModAPI.MonthlyPhase.ProfitLogging, game.MonthEndPhase_ProfitLogging);
                    game._res.CloseMonthlyLedger();
                    // Office reports depend on the completed profit log, not on whichever
                    // presentation renders or which frame follows a checkpoint.
                    game.PostIndustryOfficeReports();
                    RecordFoundryPractice();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(phase), phase, null);
            }
            game.RecheckDmFirmCashAfterPhase();
            firmTransfers?.Dispose();
            game.StudioMonthPhaseCompleted?.Invoke(phase);
            if (phase == MonthClosePhase.MonthlyReport) game.DrawMonthDetail("month.progress.commit");
            return true;
        }

        private void RecordPremisesPractice()
        {
            if (game._workplace == null) return;
            int month = game.GameMonth - 1;
            int sites = game._workplace.People.Values
                .Where(person => !person.Home && person.Occupied.HasValue && person.Service is { Days: > 0 } service &&
                    service.Month == month && service.Totals.Any(total => total > 0))
                .Select(person => person.Campus).Distinct().Count();
            game.RecordStudioPractice(StudioLegacy.Branch.Premises, sites);
        }

        private void RecordFoundryPractice()
        {
            double wafers = game.Engineering.WaferStarts.Values.Sum() - _priorOwnedWaferStarts;
            if (wafers > 0) game.RecordStudioPractice(StudioLegacy.Branch.ProcessYield, 1 + Math.Log10(Math.Max(1, wafers)) / 4);
        }

        private void SettleGameDevelopmentPractice()
        {
            var projects = game._teamMgr.Teams.Where(team => team.Task == TeamTask.DevelopGame &&
                    !game.IndustryTeamOnAuditContract(team) &&
                    team.CurrentProject is { IsReleased: false, Phase: DevPhase.Developing or DevPhase.Polishing })
                .GroupBy(team => team.CurrentProject)
                .Select(group =>
                {
                    var project = group.Key;
                    double attendance = 0, founderAttendance = 0;
                    Employee founder = null;
                    foreach (Team team in group)
                    {
                        double share = team.MonthlyWorkShare(game.WorkMonthDays);
                        if (project.Phase == DevPhase.Developing) share *= game.ConceptProductionShare(project.ConceptApprovedDay);
                        foreach (Employee member in team.Members)
                        {
                            double work = team.ProductionAttendance(member, game.WorkMonthDays) * share * game.IndustryDeliveryShare(member);
                            attendance += work;
                            if (!member.IsFounder || work <= 0) continue;
                            founder = member;
                            founderAttendance += work;
                        }
                    }
                    return (Project: project, project.DevProgress, project.PolishMonths, Attendance: attendance,
                        Founder: founder, FounderAttendance: founderAttendance);
                }).ToArray();
            Legacy(ModAPI.MonthlyPhase.TeamDevelopment, game.MonthEndPhase_TeamDevelopment);
            foreach (var evidence in projects)
            {
                bool produced = evidence.Project.DevProgress > evidence.DevProgress;
                bool polished = evidence.Project.PolishMonths > evidence.PolishMonths;
                if (!produced && !polished) continue;
                game.RecordStudioPractice(StudioLegacy.Branch.Production, evidence.Attendance);
                if (polished) game.RecordStudioPractice(StudioLegacy.Branch.Creativity, evidence.Attendance);
                if (evidence.Founder == null) continue;
                // The team must have delivered work and the founder must have worked on that team.
                evidence.Founder.RecordFounderPractice(TalentAbility.Program, game.GameMonth - 1, evidence.FounderAttendance);
                evidence.Founder.RecordFounderPractice(polished ? TalentAbility.Art : TalentAbility.Planning,
                    game.GameMonth - 1, evidence.FounderAttendance);
            }
        }

        private void OpenKernel()
        {
            if (game.GameMonth <= game.Industry.LastMonth) return;
            if (game.Kernel.InFlight.HasValue) throw new InvalidOperationException("Restore the last complete save after the interrupted industry close");
            _openedKernel = true;
            game.Kernel.InFlight = game.GameMonth;
            if (game.GameMonth > game.Kernel.Month + 1)
            {
                _lastObservedBeforeGap = game.Kernel.Month;
                game.Kernel.SkipUnobserved(game.GameMonth - 1, KernelRules);
            }
        }

        private void InKernel(IndustryKernelPhase phase, Action action)
        {
            if (!_openedKernel) return;
            game.KernelPhase = phase;
            try { action(); }
            finally { game.KernelPhase = null; }
        }

        private void CompleteKernel()
        {
            if (!_openedKernel) return;
#if DEBUG
            using (new RivalCloseMeasurement("Kernel.World", game.GameMonth))
#endif
            InKernel(IndustryKernelPhase.Organization, game.CloseWorldEconomy);
#if DEBUG
            using (new RivalCloseMeasurement("Kernel.Chronicle", game.GameMonth))
#endif
            InKernel(IndustryKernelPhase.Chronicle, () => game.SettleKernelChronicle(_priorRivalShipments));
            if (game.HasIndustryCampaign)
                game.CloseVentureDemand();
#if DEBUG
            using (new RivalCloseMeasurement("Kernel.Cash", game.GameMonth))
#endif
            game.RecheckDmFirmCashAfterPhase(checkPlayerCash: false);
#if DEBUG
            using (new RivalCloseMeasurement("Kernel.Risk", game.GameMonth))
#endif
            game.SealDmFirmRiskMonth();
#if DEBUG
            using (new RivalCloseMeasurement("Kernel.DmClose", game.GameMonth))
#endif
            InKernel(IndustryKernelPhase.Chronicle, game.CompleteDmCoreMonth);
            game.Kernel.Month = game.GameMonth;
            game.Kernel.InFlight = null;
            game.Industry.LastMonth = game.GameMonth;
            if (FoundryPaidRevenueMonth is int observedMonth)
                game.CommitDmFoundryPaidRevenue(observedMonth);
#if DEBUG
            using (new RivalCloseMeasurement("Kernel.Annual", game.GameMonth))
#endif
            game.CaptureAnnualCareerClose();
            // Chronicle collects events while InFlight is set. Inbox facts needing the completed
            // statement are collected by the report phase after both watermarks commit.
        }
    }

    private void ResetStudioMonthAttendance()
    {
        foreach (var employee in _empMgr.Employees)
        {
            employee.CrowdedWorkdaysThisMonth = 0;
            employee.SickWorkdaysThisMonth = 0;
            employee.PersonalLeaveWorkdays = 0;
        }
        foreach (var team in _teamMgr.Teams) team.ResetVacationMonth();
        if (!_gameOver) _teamMgr.ScheduleAutoVacations(_autoVacationThreshold);
    }
}
