using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record IndustryMilestone(int Month, string Id, string Key, string[] Names);

public partial class IndustryCampaignData
{
    public int LastMonth { get; set; }
    public List<IndustryMilestone> Milestones { get; set; } = new();
}

public partial class GameManager
{
    private IReadOnlyDictionary<string, IndustryRivalFirm> BuildSettlementFirmIndex()
    {
        var index = new Dictionary<string, IndustryRivalFirm>(StringComparer.Ordinal);
        foreach (var firm in MarketRivals.Firms)
            if (firm?.Name is string name) {
                if (index.ContainsKey(name)) index[name] = null;
                else index.Add(name, firm);
            }
        return index;
    }

    private IndustryRivalFirm SettlementFirm(IReadOnlyDictionary<string, IndustryRivalFirm> index, string name) =>
        index.TryGetValue(name, out var firm) && firm != null ? firm :
        MarketRivals.Firms.Find(row => row?.Name == name);

    private IndustryCampaignData Industry { get; set; } = new();
    internal bool HasIndustryCampaign => _calendar.IsIndustry;
    internal int IndustryYear => CalendarYearAt(GameMonth);

    private static IndustryCampaignData ReadIndustryCampaign(JsonElement root, int month, bool industryCalendar, int openingYear = 1960, IndustryCampaignData decoded = null)
    {
        if (!root.TryGetProperty("industryCampaign", out var node)) {
            var legacy = new IndustryCampaignData { LastMonth = month, Kernel = IndustryKernelState.FromMonth(month), Technology = new() { LastSettledMonth = month }, Background = new L3World { Month = month } };
            if (industryCalendar) legacy.Portfolio = ConvertResearchPortfolio(JsonSerializer.SerializeToElement(legacy.Technology), month + 1);
            return legacy;
        }
        var state = decoded ?? CampusPersistence.ReadCampaign(node);
#if DEBUG
        long mark = System.Diagnostics.Stopwatch.GetTimestamp(), allocation = GC.GetAllocatedBytesForCurrentThread();
        void SaveStep(string label)
        {
            if (!StudioSaveLibrary.MeasuringRecoveryValidation) return;
            Godot.GD.Print($"SAVE PART {label} ms={System.Diagnostics.Stopwatch.GetElapsedTime(mark).TotalMilliseconds:F1} MiB={(GC.GetAllocatedBytesForCurrentThread()-allocation)/1048576d:F1}");
            mark = System.Diagnostics.Stopwatch.GetTimestamp();
            allocation = GC.GetAllocatedBytesForCurrentThread();
        }
#endif
        if (state.CompanyRegister == null) throw new JsonException("Null industry company register");
        // Missing watermarks belong to the saved month. Replaying the portfolio from month zero charges old fees again.
        if (!node.TryGetProperty(nameof(state.LastMonth), out _)) state.LastMonth = month;
        if (state.Technology != null && (!node.TryGetProperty(nameof(state.Technology), out var tech) ||
            !tech.TryGetProperty(nameof(state.Technology.LastSettledMonth), out _)))
            state.Technology.LastSettledMonth = month;
        if (state.LastMonth < 0 || state.LastMonth > month || state.Milestones == null ||
            state.Milestones.Any(entry => entry == null || entry.Month < 0 || entry.Month > month ||
                string.IsNullOrEmpty(entry.Id) || string.IsNullOrEmpty(entry.Key) || entry.Names == null || entry.Names.Any(name => name == null)) ||
            state.Milestones.Select(entry => entry.Id).Distinct(StringComparer.Ordinal).Count() != state.Milestones.Count)
            throw new JsonException("Invalid industry campaign history");
        if (state.AnnualHistory is { } annualHistory)
        {
            if (!industryCalendar) throw new JsonException("Annual world history requires an industry career");
            annualHistory.Validate(openingYear, state.LastMonth);
        }
        ValidateAnnualIndustryProgress(state, month);
        L3Migration.Restore(state, node, month);
        if (!node.TryGetProperty(nameof(state.Kernel), out _)) {
            if (HasUnobservedLegacyShipments(node, state.LastMonth, month)) state.LastMonth = month;
            state.Kernel = IndustryKernelState.FromMonth(state.LastMonth);
        }
        IndustryReplayLocalization.UpgradeRivalWarnings(state.Milestones);
        ValidateCampus(state, month);
        ValidateRivalClimateResearch(state, month);
        // Saves without an explicit version retain the legacy anonymous opening path.
        if (state.Kernel?.DynamicMarket?.Cohorts is { } cohorts &&
            (!node.TryGetProperty(nameof(state.Kernel), out var kernel) ||
             !kernel.TryGetProperty(nameof(state.Kernel.DynamicMarket), out var dynamicMarket) ||
             !dynamicMarket.TryGetProperty(nameof(state.Kernel.DynamicMarket.Cohorts), out var savedCohorts) ||
             !savedCohorts.TryGetProperty(nameof(cohorts.OpeningHouseholdsVersion), out _)))
            cohorts.OpeningHouseholdsVersion = 0;
#if DEBUG
        SaveStep("industry.history");
#endif
        ValidateKernel(state.Kernel, state.LastMonth);
#if DEBUG
        SaveStep("industry.kernel");
#endif
        (state.EconomicHistory ?? throw new JsonException("Null EconomicHistory")).Validate(state.LastMonth);
        ValidateIndustryArchive(state, month);
        ValidateIndustryServiceLife(state, month);
        ValidateTechMaintenance(state, month);
        ValidateIndustryOperatingSystem(state, month);
        if (state.OperatingSystem.LastMonth >= 0 && state.OperatingSystem.LastMonth != state.LastMonth)
            throw new JsonException("OS statement disagrees with last observed industry month");
        ValidateWorldEconomySave(state, month);
        if (state.Empire is { } empire)
            empire.MigrateLegacyRegionalMarkets(openingYear + Math.Max(0, empire.LastMonth) / 12);
        ValidateIndustryCrisis(state.Crisis, month);
        B10ReadLegacyAcquisitionFinance(state);
#if DEBUG
        SaveStep("industry.world");
#endif
        ValidateIndustryModules(state, month);
#if DEBUG
        SaveStep("industry.modules");
#endif
        MigrateLegacyHardwareDefect(state.Hardware.Products, state.Empire);
        ValidatePlayerAcquisition(state, month);
        if (industryCalendar) ReadResearchPortfolio(state, node, month);
        ValidateMarketDeviceSales(state, node);
        ValidateWarehouses(state);
        ValidateIndustryCompetitors(state, month);
        ValidateCompetitorProjectPlans(state);
        ValidateIndustryStudioActions(state);
        IndustryCampaignData.ValidateF05SoftwarePorts(state);
        IndustryCampaignData.ValidateF05DeveloperAccess(state);
        IndustryCampaignData.ValidateF05RegionalAccess(state);
        ValidateLegacyRivalDiplomacyOrders(state);
        ValidateIndustryStudioSecurities(state);
        // Older saves can contain expired orders if a Mod skipped CompetitorTick.
        ExpireStudioDecisions(state, state.LastMonth);
        ValidateCompetitorScientistOrder(state);
        ValidateIndustryPoachingOrder(state);
        ValidateCompetitorChiefOrders(state);
        ValidateIndustryDiplomacyOrders(state);
        ValidateIndustryRivalResourceOrders(state);
        ValidateCompetitorFactoryPlans(state);
        ValidateCompetitorPopulation(state, month, openingYear);
        ValidateIndustrySpinout(state);
        ValidateTierOneCash(root,state,month);
        state.IndependentResearch?.Validate(state.CompanyRegister, state.Population, month);
        ValidateCompetitorLiquidation(state, month);
        ValidateGarageContracts(state.GarageContracts, month);
        ValidateIndustryFrontiers(state, month);
        ValidateRuntimeFee(state, root, month);
        (state.Leadership ?? throw new JsonException("Null industry leadership state")).ValidateMonth(month);
        MigrateKernelAssetOwners(root, state);
        if (industryCalendar)
        {
            ValidateEcoOffices(state, month);
            ValidateIndustryGroups(state, month);
            ValidateEcoSave(state, month);
        }
        return state;
    }

    internal void RecordIndustryMilestone(string id, string key, params string[] names)
    {
        if (!HasIndustryCampaign || Industry.Milestones.Any(entry => entry.Id == id)) return;
        var entry = new IndustryMilestone(GameMonth, id, key, names ?? Array.Empty<string>());
        Industry.Milestones.Add(entry);
        RecordIndustryArchiveMilestone(entry);
        if (IsArchiveMilestone(id)) RecordKernelMilestone(entry);
    }

    private void TickIndustryCampaign() => IndustryMonthSettlement.Run(new IndustryMonthHost(this));

    private readonly struct IndustryMonthHost(GameManager game) : IIndustryMonthHost
    {
        bool IIndustryMonthHost.HasIndustryCampaign => game.HasIndustryCampaign;
        bool IIndustryMonthHost.IndustryKernelHalted => game.IndustryKernelHalted;
        int IIndustryMonthHost.GameMonth => game.GameMonth;
        int IIndustryMonthHost.LastSettledMonth { get => game.Industry.LastMonth; set => game.Industry.LastMonth = value; }
        IndustryKernelState IIndustryMonthHost.Kernel => game.Kernel;
        IndustryKernelRules IIndustryMonthHost.KernelRules => GameManager.KernelRules;
        IndustryKernelPhase? IIndustryMonthHost.KernelPhase { set => game.KernelPhase = value; }
        void IIndustryMonthHost.CloseStudioMonthTransaction() => game.OnMonthEnd();
        void IIndustryMonthHost.PauseAfterInterruption() => game.Paused = true;
        void IIndustryMonthHost.SettleMacro(bool skippedMonths) => game.SettleKernelMacro(skippedMonths);
        void IIndustryMonthHost.SettleProduction() => game.SettleKernelProduction();
        long IIndustryMonthHost.SettleMarket(int? lastObservedBeforeGap) => game.SettleKernelMarket(lastObservedBeforeGap);
        void IIndustryMonthHost.SettleFinance() => game.SettleKernelFinance();
        void IIndustryMonthHost.SettleOrganization() => game.SettleKernelOrganization();
        void IIndustryMonthHost.SettleRivals() => game.SettleKernelRivals();
        void IIndustryMonthHost.SettleChronicle(long priorRivalShipments) => game.SettleKernelChronicle(priorRivalShipments);
        void IIndustryMonthHost.CloseVentureDemand() => game.CloseVentureDemand();
    }

    private void SettleKernelMacro(bool skippedMonths, bool applyRegulation = true)
    {
        // CompetitorTick still has to execute this month’s studio actions. Discard only missed closes.
        ExpireStudioDecisions(Industry, GameMonth, beforeStudioExecution: true);
        if (HasIndustryCampaign) OpenEcoConsumerBudget();
        ApplyCompetitorDeskDecisions();
        ObserveMarketEntrants(Kernel.Month, skippedMonths);
        // The previous incident already carries its warning, start and end months. Its closer emits notices once.
        Kernel.Finance.PriorInventory ??= KernelInventory();
        if (applyRegulation) ApplyRivalReview();
        ApplyIndustryStandardCounteroffers();
        ApplyIndustryDiplomacyOrders();
        ApplyCourtBidOrders();
        ApplyIndustryRivalResourceOrders();
        ApplyCompetitorBoardReviews();
        ApplyCompetitorChiefOrders();
        ApplyCompetitorScientistOrder();
        ApplyPopulationVentures();
        AdvanceHardwareVenturePreparations();
        ApplyIndustrySpinout();
        ReleaseKernelBudget();
    }

    private void SettleKernelProduction()
    {
        if (AnnualHistory != null) SettleAnnualIndustryHandoff(GameMonth);
#if DEBUG
        using (new RivalCloseMeasurement("Production.ApplyCompetitorFactoryPlans", GameMonth))
#endif
        ApplyCompetitorFactoryPlans();
#if DEBUG
        using (new RivalCloseMeasurement("Production.ApplyCompetitorPopulationInvestments", GameMonth))
#endif
        ApplyCompetitorPopulationInvestments();
#if DEBUG
        using (new RivalCloseMeasurement("Production.SettleTechnologyCatchUpOrders", GameMonth))
#endif
        SettleTechnologyCatchUpOrders();
        var expiringGenerationLicense = GenerationLicenseDueForRenewal();
#if DEBUG
        using (new RivalCloseMeasurement("Production.TickIndustryTechnology", GameMonth))
#endif
        TickIndustryTechnology();
#if DEBUG
        using (new RivalCloseMeasurement("Production.CloseTechnologyEngineering", GameMonth))
#endif
        CloseTechnologyEngineering();
#if DEBUG
        using (new RivalCloseMeasurement("Production.SettleDirectedJointResearch", GameMonth))
#endif
        SettleDirectedJointResearch();
#if DEBUG
        using (new RivalCloseMeasurement("Production.PlanAiJointResearch", GameMonth))
#endif
        PlanAiJointResearch();
#if DEBUG
        using (new RivalCloseMeasurement("Production.SettleOriginalProducts", GameMonth))
#endif
        SettleOriginalProducts();
#if DEBUG
        using (new RivalCloseMeasurement("Production.PlanAiOriginalProducts", GameMonth))
#endif
        PlanAiOriginalProducts();
#if DEBUG
        using (new RivalCloseMeasurement("Production.RenewGenerationLicense", GameMonth))
#endif
        RenewGenerationLicense(expiringGenerationLicense);
#if DEBUG
        using (new RivalCloseMeasurement("Production.AwardOfficeTenders", GameMonth))
#endif
        AwardOfficeTenders();
#if DEBUG
        using (new RivalCloseMeasurement("Production.SettleCommissionOrders", GameMonth))
#endif
        SettleCommissionOrders();
#if DEBUG
        using (new RivalCloseMeasurement("Production.TickIndustryCompetitorMonth", GameMonth))
#endif
        TickIndustryCompetitorMonth();
#if DEBUG
        using (new RivalCloseMeasurement("Production.RegisterOpeningMarketRivals", GameMonth))
#endif
        RegisterOpeningMarketRivals();
        // The rollover must close before this month can schedule any factory output.
        if (IndustryYear == 2000)
        {
#if DEBUG
            using var measurement = new RivalCloseMeasurement("Production.SettleIndustryDateEngineering", GameMonth);
#endif
            SettleIndustryDateEngineering();
        }
#if DEBUG
        using (new RivalCloseMeasurement("Production.ProduceCompetitorManufacturing", GameMonth))
#endif
        ProduceCompetitorManufacturing();
    }

    private long SettleKernelMarket(int? lastObservedBeforeGap)
    {
        long priorRivalShipments = KernelRivalShipments();
        CloseMarketChannels();
        FixF02ClosePublication();
        TickIndustryHardware();
        PublishMarketLanguageUsage();
        TickIndustryCommerce();
        SettleCompetitorChannels();
        _devMgr.SettleTargetMarkets();
        SettleIndustryOperatingSystem(lastObservedBeforeGap);
        TickIndustryRivals();
        _competitor?.SettleF05LaunchContracts(GameMonth);
        return priorRivalShipments;
    }

    private void SettleKernelFinance()
    {
        TickIndustryServiceLife();
        TickTechMaintenance();
        TickIndustryCrisis();
        TickIndustryEndgame();
        SettleDue();
        TickCompetitorLiquidation();
        CloseDiplomacyReceipts();
        CloseRivalFactoryInventory();
        CloseRivalWarehouses();
        CloseStudioCorporateTaxes();
        CampusOfficeMonth();
        CloseCapitalBooks();
#if DEBUG
        KernelAfterFinanceProbe?.Invoke();
#endif
    }

    private void SettleKernelOrganization()
    {
        if (HasIndustryCampaign) NormalizeLegacyPressure();
        CloseIndustryOrganizations();
        CloseWorldEconomy();
    }

    private void CloseIndustryOrganizations()
    {
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.TickIndustryGovernance", GameMonth))
#endif
        TickIndustryGovernance();
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.TickIndustryPlaytestLegacy", GameMonth))
#endif
        TickIndustryPlaytestLegacy();
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.TickCompetitorPopulation", GameMonth))
#endif
        TickCompetitorPopulation();
        IReadOnlyDictionary<string, IndustryRivalFirm> settlementFirms;
        if (_competitor != null) {
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.RegisterIndustryCompanies", GameMonth))
#endif
            RegisterIndustryCompanies();
            // Population promotions can add firms before this point.
            // The index is scoped to this close only and stores live Firm instances;
            // no mutable financial or installed totals are cached.
            settlementFirms = BuildSettlementFirmIndex();
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.CloseCompetitorBoardOrganization", GameMonth))
#endif
            CloseCompetitorBoardOrganization(settlementFirms);
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.TickCompetitorIntelligence", GameMonth))
#endif
            TickCompetitorIntelligence(settlementFirms);
        }
    }

    private void SettleKernelRivals(bool planRegulation = true)
    {
#if DEBUG
        using (new RivalCloseMeasurement("Rival.DecideIndustryCompetitorActions", GameMonth))
#endif
            DecideIndustryCompetitorActions(planRegulation: false);
        PlanF05SoftwarePorts();
        SettleMarketCompetitionExits();
        if (planRegulation) CloseCareerRegulation();
    }

    private void SettleKernelChronicle(long priorRivalShipments)
    {
        // Sales and adoption have closed. Diffusion schedules future work, not
        // new production for the month that provided the evidence.
        CloseTechnologyDiffusion();
        PublishKernelWorld(GameMonth, KernelRivalShipments() - priorRivalShipments);
        TickIndustryPacing();
        CloseEconomicHistory(GameMonth);
        CollectIndustryMonthEvents();
        CloseIndustryLifecycleChronicle();
    }

    private void SettleLegacyAntitrustReview()
    {
        ApplyRivalReview();
        if (GameMonth % 3 == 0) PlanRivalReview();
    }

    private void DecideIndustryCompetitorActions(bool planRegulation)
    {
        if (_competitor == null) return;
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.IndexRivalDecisionRoster", GameMonth))
#endif
            IndexRivalDecisionRoster();
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.PlanCompetitorGovernanceAtClose", GameMonth))
#endif
            PlanCompetitorGovernanceAtClose();
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.TickCompetitorManufacturing", GameMonth))
#endif
            TickCompetitorManufacturing();
        bool studioDecisions = ModAPI.IsFeatureEnabled(ModAPI.Features.CompetitorSystem);
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.PlanIndustryStudioSecurities", GameMonth))
#endif
            if (studioDecisions) _competitor.PlanIndustryStudioSecurities(GameMonth);
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.PlanCompetitorScientistOrder", GameMonth))
#endif
            PlanCompetitorScientistOrder();
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.PlanIndustryDiplomacyOrders", GameMonth))
#endif
            PlanIndustryDiplomacyOrders();
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.PlanRivalReview", GameMonth))
#endif
            if (planRegulation && GameMonth % 3 == 0) PlanRivalReview();
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.PlanIndustryStandardCounteroffers", GameMonth))
#endif
            PlanIndustryStandardCounteroffers();
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.PlanCourtBidOrders", GameMonth))
#endif
            PlanCourtBidOrders();
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.PlanRuntimeEngineSwitches", GameMonth))
#endif
            PlanRuntimeEngineSwitches();
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.PlanIndustryRivalResourceOrders", GameMonth))
#endif
            PlanIndustryRivalResourceOrders();
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.PlanPopulationEntrepreneurship", GameMonth))
#endif
            PlanPopulationEntrepreneurship();
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.PopulationInvestments", GameMonth))
#endif
            PlanCompetitorPopulationInvestments();
        if (studioDecisions)
        {
#if DEBUG
            using (new RivalCloseMeasurement("Rival.Decide.TechnologyCatchUp", GameMonth))
#endif
                PlanTechnologyCatchUpOrders();
        }
        // Studio title selection calls the mod duration hook after freezing its inputs.
        // All other planners have finished reading the month's settlement by then.
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Decide.PlanIndustryStudioActions", GameMonth))
#endif
            if (studioDecisions) _competitor.PlanIndustryStudioActions(GameMonth);
    }

    internal void RecordIndustryRelease(GameProject project)
    {
        if (!HasIndustryCampaign || !GameDevManager.IsMarketEdition(project)) return;
        RecordPlayerSoftwareShipment(project);
        ObservePlayerRelease(project);
        RecordIndustryArchiveRelease(project);
        RecordIndustryToolchainRelease(project);
        RecordIndustryMilestone("release:" + project.DesktopId, "industry.release", project.Name);
        foreach (var name in (IEnumerable<string>)project.ReleaseEvidence?.TechnicalLeads?.Values ?? Enumerable.Empty<string>())
            RecordIndustryMilestone("talent-release:" + project.DesktopId + ":" + name, "talent_hr.release_credit", project.Name, name);
        if (AchievementManager.IsBreakoutHit(project))
        {
            if (!Industry.Milestones.Any(m => m.Id == "first-hit")) LinkIndustryArchiveFirstHit(project);
            RecordIndustryMilestone("first-hit", "industry.history.first_hit", project.Name);
        }
    }

    // The full desktop log also contains ordinary releases and operating decisions. The signed
    // chronicle keeps achievements and turning points, using the same saved event identities.
    internal static bool IsIndustryHighlight(IndustryMilestone entry)
    {
        string id = entry.Id;
        if (id is "campus.garage" or "founded" or "first-hit" or "y2k-rollover" or "y2k-gold" or "frontier:legend" or "frontier:title") return true;
        return id.StartsWith("rival:ceo/", StringComparison.Ordinal) || id.StartsWith("industry.playtest_legacy.news.", StringComparison.Ordinal) ||
            id.StartsWith("genre:", StringComparison.Ordinal) || id.StartsWith("hw.first.", StringComparison.Ordinal) ||
            id.StartsWith("technology:", StringComparison.Ordinal) || id.StartsWith("technology-order:", StringComparison.Ordinal) ||
            id.StartsWith("commerce.proof.", StringComparison.Ordinal) || id.StartsWith("rival:lead/", StringComparison.Ordinal) ||
            id.StartsWith("rival:remedy/", StringComparison.Ordinal) || id.StartsWith("frontier:recovery:", StringComparison.Ordinal) ||
            id.StartsWith("frontier:shipped:", StringComparison.Ordinal);
    }

    private void ShowIndustryDesk(string tab = "history")
    {
        if (!HasIndustryCampaign) return;
        var window = MakeWorkspaceWindow(Loc.Tr("industry.title"), new(870, 610), new(380, 300));
        IndustryWorkspaceTheme.Apply(window);
        window.Name = "IndustryChronicle";
        var navigation = WorkspaceUi.Actions();
        navigation.Name = "IndustrySections";
        window.AddChild(navigation);
        navigation.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        navigation.OffsetTop = UIScale * (ManagementHeaderHeight + 8);
        navigation.OffsetLeft = 15;
        navigation.OffsetRight = -15;
        var picker = new OptionButton { Name = "IndustrySectionPicker", FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        StyleBusinessPicker(picker);
        window.AddChild(picker);
        picker.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        picker.OffsetLeft = 15;
        picker.OffsetRight = -15;
        picker.OffsetTop = navigation.OffsetTop;
        picker.OffsetBottom = picker.OffsetTop + 34;
        var scroll = AddScroll(window);
        scroll.Name = "IndustryPageScroll";
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var content = WorkspaceUi.Stack(10);
        scroll.AddChild(content);
        void FitNavigation()
        {
            bool compact = window.Size.X < 620 || navigation.GetCombinedMinimumSize().Y > window.Size.Y * .26f;
            navigation.Visible = !compact;
            picker.Visible = compact;
            scroll.OffsetTop = navigation.OffsetTop + (compact ? 34 : navigation.GetCombinedMinimumSize().Y) + 8;
        }
        navigation.MinimumSizeChanged += FitNavigation;
        window.Resized += FitNavigation;
        int renderedMonth = -1, renderedLanguage = -1, renderedEvents = -1;
        var chronicle = new ChronicleView();
        void Render(string selected, bool keepPosition)
        {
            int previousScroll = keepPosition ? scroll.ScrollVertical : 0;
            foreach (var child in content.GetChildren())
            {
                content.RemoveChild(child);
                child.QueueFree();
            }
            var pages = new List<(string Id, Action<VBoxContainer> Draw)> { ("history", body => BuildChronicleDesk(body, chronicle)), ("market", BuildMarketAnalysisDesk), ("crisis", BuildIndustryCrisisReceipts), ("archive", BuildIndustryArchive), ("os", BuildIndustryOperatingSystem) };
            pages.Add(("service_life", BuildIndustryServiceLife));
            pages.Add(("technology", BuildIndustryTechnology));
            if (IndustryHardwareOpen) pages.Add(("hardware", BuildIndustryHardware));
            if (IndustryGovernanceOpen) pages.Add(("governance", BuildIndustryGovernance));
            pages.Add(("commerce", BuildIndustryCommerce));
            if (MarketRivals.Firms.Count > 0 || _competitor.Studios.Count > 0) pages.Add(("rivals", BuildIndustryRivals));
            if (WorldTechnology.IsAvailable("industry.wall.frequency") || Frontiers.Projects.Count > 0) pages.Add(("endgame", BuildIndustryEndgame));
            string nextTab = pages.Exists(page => page.Id == selected) ? selected : "history";
            if (tab != nextTab) ClearIndustryPageGuide(window);
            if (renderedLanguage >= 0 && renderedLanguage != Loc.CurrentLang)
                RefreshIndustryGuideLanguage(window);
            tab = nextTab;
            WorkspaceUi.Clear(navigation);
            picker.Clear();
            string TabTitle(string id) => id switch {
                "history" => Loc.Tr("industry_model.history.title"),
                "market" => Loc.Tr("industry_model.market.title"),
                "service_life" => IndustryServiceLifeTitle,
                "archive" => IndustryArchiveTitle,
                _ => Loc.Tr("industry.tab." + id)
            };
            foreach (var page in pages)
            {
                string title = TabTitle(page.Id);
                var button = WorkspaceUi.ActionButton(title, () => Render(page.Id, false), page.Id == tab);
                button.Name = "IndustrySection_" + page.Id;
                navigation.AddChild(button);
                picker.AddItem(title);
                picker.SetItemMetadata(picker.ItemCount - 1, page.Id);
                if (page.Id == tab) picker.Select(picker.ItemCount - 1);
            }
            FitNavigation();
            string sectionTitle = TabTitle(tab);
            WorkspaceUi.Heading(content, sectionTitle, Loc.TrF("industry.date", IndustryYear, GameMonth % 12 + 1));
            pages.First(page => page.Id == tab).Draw(content);
            if (tab is not ("technology" or "rivals")) RegisterIndustryGuide(window, tab, sectionTitle);
            scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, previousScroll);
            renderedMonth = GameMonth;
            if (renderedLanguage != Loc.CurrentLang) window.SetWorkspaceTitle(Loc.Tr("industry.title"));
            renderedLanguage = Loc.CurrentLang;
            renderedEvents = Industry.Milestones.Count;
        }
        picker.ItemSelected += index => Render(picker.GetItemMetadata((int)index).AsString(), false);
        Render(tab, false);
        // Repaint this window in place. A background report must never raise itself above the player's current task.
        var update = new Timer { WaitTime = .35, Autostart = true };
        update.Timeout += () =>
        {
            if (!window.IsVisibleInTree() || window.IsQueuedForDeletion() || renderedMonth == GameMonth && renderedLanguage == Loc.CurrentLang && renderedEvents == Industry.Milestones.Count) return;
            var focused = GetViewport().GuiGetFocusOwner();
            if (picker.GetPopup().Visible || WorkspaceUi.HasPendingButtonPress(content) ||
                tab is "history" or "market" && content.FindChildren("*", "OptionButton", true, false)
                    .OfType<OptionButton>().Any(p => p.GetPopup().Visible) ||
                focused is LineEdit or TextEdit && content.IsAncestorOf(focused)) return;
            Render(tab, true);
        };
        window.AddChild(update);
    }

    internal static string IndustryMilestoneText(IndustryMilestone entry)
    {
        if (entry.Key == IndustryReplayLocalization.RivalWarning && entry.Names.Length == 3)
            return Loc.TrF(entry.Key, entry.Names[0], Loc.TrF(IndustryReplayLocalization.Quarter, entry.Names[1], entry.Names[2]));
        // Older saves carry the reference year in Names[1]. The archive already dates the actual event.
        const string record = "industry.tech.record.";
        if (entry.Key.StartsWith(record, StringComparison.Ordinal))
            return TechText("route." + entry.Key[record.Length..]) + " · " + Loc.Tr("devmenu.status_ready");
        var text = Loc.TrF(entry.Key, entry.Names);
        if (entry.Key == "industry.history.genre" && entry.Names.Length != 0 &&
            int.TryParse(entry.Id.AsSpan(entry.Id.LastIndexOf(':') + 1), out var module))
            return InfluenceGenreName(entry.Names[0], module) + "\n" + text;

        return text;
    }

    private void BuildIndustryHistory(VBoxContainer body, int offset, Action<int> setOffset)
    {
        BuildIndustryPacing(body);
        const int pageSize = 12;
        var lead = WorkspaceUi.Card(body, WorkspaceUi.Soft, DeskTeal);
        lead.AddChild(WorkspaceUi.Text(Loc.TrF("industry.record_count", Industry.Milestones.Count), 17));
        if (Industry.Milestones.Count <= 1) lead.AddChild(WorkspaceUi.Text(Loc.Tr("industry.early"), 13));
        var stack = WorkspaceUi.Stack(6);
        body.AddChild(stack);
        void DrawPage()
        {
            setOffset(offset);
            foreach (var child in stack.GetChildren()) { stack.RemoveChild(child); child.QueueFree(); }
            foreach (var entry in Industry.Milestones.AsEnumerable().Reverse().Skip(offset).Take(pageSize))
            {
                var card = WorkspaceUi.Card(stack);
                card.AddChild(WorkspaceUi.Text(Loc.TrF("industry.date", CalendarYearAt(entry.Month), entry.Month % 12 + 1), 12, WorkspaceUi.Muted));
                card.AddChild(WorkspaceUi.Text(IndustryMilestoneText(entry), 15));
            }
            var nav = WorkspaceUi.Actions();
            stack.AddChild(nav);
            if (offset > 0) nav.AddChild(WorkspaceUi.ActionButton(Loc.Tr("industry.history.next"), () => { offset -= pageSize; DrawPage(); }));
            if (offset + pageSize < Industry.Milestones.Count) nav.AddChild(WorkspaceUi.ActionButton(Loc.Tr("industry.history.previous"), () => { offset += pageSize; DrawPage(); }));
        }
        DrawPage();
    }
}
