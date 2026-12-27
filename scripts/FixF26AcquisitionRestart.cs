using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private void FoundAcquisitionSuccessor(string name, FixF26RestartPreview quote)
    {
        var settlement = quote.Settlement;
        var subsidiary = Acquisition.Subsidiaries.Single(company => company.Name == settlement.Seller);
        B10ArchiveAcquisitionFinance(subsidiary.CompanyRecords);
        if (Industry.GamePublishingFinance.Count != 0 || Industry.StudioFrameworks.Count != 0)
            B10ClosePlayerPublishingTransfer(RivalStudio(settlement.Seller), subsidiary.B10GameFunding);
        string formerCompany = RivalTechCompany(settlement.Seller);
        ReadSuccessorTechnology(formerCompany);
        if (RivalStudio(settlement.Seller) is { } acquired) TransferAcquiredTechnology(acquired, settlement.Buyer);
        TransferAcquiredHardwareDevelopment(formerCompany);
        Acquisition.History.Add(settlement);
        Acquisition.Pending = null;
        Acquisition.PersonalCash = quote.PersonalCash;
        Acquisition.ShareBasis = quote.Investment;
        Acquisition.Region = quote.Region;
        Acquisition.Business = quote.Business;
        Founder.CompanyName = name;
        Acquisition.NextReview = checked(GameMonth + AcquisitionRules.Value.RetryMonths);
        Paused = true;

        // Retain the founder as a person, including the employee's learned skills and career age.
        var founder = _empMgr.Employees.FirstOrDefault(e => e.IsFounder);
        _empMgr.Employees.Clear();
        if (founder != null) {
            founder.TeamName = null;
            founder.IsCaptain = false;
            _empMgr.Employees.Add(founder);
        }
        _teamMgr.Teams.Clear();
        _devMgr.Projects.Clear();
        _devMgr.CompletedProjects.Clear();
        _devMgr.InvalidateAudienceProfile();
        OutsourceTaskPool.Clear();
        _pendingGamePayouts.Clear();
        _techMgr.ResearchProgress.Clear();
        _techMgr.EngineTechDebt = 0;
        _techMgr.EngineOpenForLicense = false;
        _debtMgr.HasCrashed = _debtMgr.CrunchMode = false;
        _debtMgr.CrashRecoveryMonths = 0;
        _fanMgr.CasualFans = _fanMgr.DiehardFans = 0;
        _fanMgr.FanEventCooldown = 0;
        _competitor.TransferSignedEngineRoyalties(settlement.Seller, Acquisition.EngineRoyaltyOwners ??= new(StringComparer.Ordinal));
        foreach (var port in Population.SignedPorts.Where(port => port.Slot >= 0 && port.Royalty > 0))
            Acquisition.EngineRoyaltyOwners.TryAdd(port.Work, settlement.Seller);
        Industry.RuntimeFee = null;
        Industry.RuntimeEngineSwitches.Clear();
        Industry.OpenSourceEngineThreat = 0;
        Engines.Clear();
        var starter = new GameEngine { Name = Loc.Tr("devmenu.starter_engine"), IsStarterEngine = true, Generation = 1,
            AppliedTechs = new() { "2d_v1" }, BizModel = EngineBizModel.Closed };
        starter.UpdateCapabilities();
        starter.DerivePerks();
        Engines.Add(starter);
        foreach (var studio in _competitor.Studios) {
            if (studio.License is { Model: EngineBizModel.Subscription } subscription)
                Acquisition.EngineSubscriptions.Add(new(settlement.Seller, studio.Name, subscription.Fee, subscription.PaidThrough));
            studio.HasPlayerEngine = false;
            studio.License = null;
        }

        using var empty = JsonDocument.Parse("{}");
        var defaults = empty.RootElement;
        ResetAcquisitionCompanyAccounts();
        RestoreStudioFinance(defaults);
        RestoreSolvency(defaults);
        var softwareMarket = _software.RegionalMarket;
        RestoreBusiness(defaults);
        _software.RegionalMarket = softwareMarket;
        _brandSys.Reset();
        _dnaSys.ResetForNewGame();
        _serverMgr.RestoreState(defaults);
        Loan = new();
        CorpActions = new();
        CorpActions.Init(this, _competitor, restoringSave: true);
        _files = new();
        _res.TechDebt = 0;
        _res.Inspiration = 30;
        if (!OpeningAmount.TryRead(quote.Investment.ToString(CultureInfo.InvariantCulture), out var capital))
            throw new InvalidOperationException("Invalid successor capital");
        _res.RestoreOpeningWallet(capital);

        ResetIndoorStudios();
        BeginNewWorkplace();
        _roomMgr.CurrentTier = HouseTier.Garage;
        _roomMgr.InStarterGarage = true;
        _roomMgr.StudioExpansionPurchased = false;
        _roomMgr.ActiveCampusPreset = null;
        _roomMgr.PurchasedBonusRooms.Clear();
        _roomMgr.RestoreFurniture(default);
        _roomMgr.InitStartingHouse();
        EnsureStarterGarageTitle();
        RestoreComputers(default, opening: true);
        _teamMgr.InitStartingTeam();
        _campusRegion = quote.Region;
        CancelIndustryFastForward();
        _companyListNeedRebuild = _hudNeedsFullRefresh = true;
    }

    private void ResetAcquisitionCompanyAccounts()
    {
        var fresh = new IndustryCampaignData();
        Industry.Empire = new() { LastMonth = GameMonth };
        if (Acquisition.Business != EmpireKind.Games)
            Industry.Empire.Divisions.Add(new() { Id = ++Industry.Empire.DivisionSequence, Kind = Acquisition.Business });
        Industry.Governance = new() { LastClose = GameMonth };
        Industry.Leadership = fresh.Leadership;
        Industry.Hr = fresh.Hr;
        Industry.CompanyFinance.Remove(0);
        Industry.CompanyFinanceTechnology.Remove(0);
        Industry.StudioOfferings.Remove(0);
        Industry.Campus = fresh.Campus;
        Industry.CampusInteriors = fresh.CampusInteriors;
        Industry.CampusLegacyRetrofits = fresh.CampusLegacyRetrofits;
        Industry.CampusManagedCosts = fresh.CampusManagedCosts;
        Industry.CampusManagedConfirmed = fresh.CampusManagedConfirmed;
        Industry.CampusManagedBuildings = fresh.CampusManagedBuildings;
        Industry.CampusLiftPits = null;
        Industry.Campus.GeometryChanged();
        var chipCommitments = Engineering.FoundryCommitments.Where(contract => contract.ChipId != null).ToList();
        Industry.Hardware = new() { Draft = new(), LastMonth = GameMonth, AcquiredProductIdFloor = Hardware.NextProductId - 1,
            Development = HardwareDevelopment, Engineering = new() { FoundryCommitments = chipCommitments } };
        Industry.OperatingSystem = new();
        Industry.ExternalChannels = fresh.ExternalChannels;
        Industry.Commerce = fresh.Commerce;
        Industry.Warehouse = fresh.Warehouse;
        Industry.ServiceLife = fresh.ServiceLife;
        Industry.TechMaintenance = fresh.TechMaintenance;
        Industry.TechnicalAssets = fresh.TechnicalAssets;
        // OS projects and publications belong to the world and were transferred at closing.
        Industry.GarageContracts = fresh.GarageContracts;
        Industry.PhysicsBriefDelivered = false;
        Industry.ProjectSoftwareImplementations.Clear();
        var formerTechnology = IndustryTech;
        Industry.Technology = new() {
            LastSettledMonth = GameMonth, RivalPerformance = formerTechnology.RivalPerformance,
            PendingReverseEngineering = formerTechnology.PendingReverseEngineering
        };
        IndustryTech.InitializeHistoricalStart(_calendar);
        IndustryTech.RivalPerformance = Math.Max(IndustryTech.RivalPerformance, formerTechnology.RivalPerformance);
        Industry.RenewGenerationLicense = true;
        Industry.Portfolio = null;
        Industry.Portfolio = ReadCurrentPortfolio();
        if (Industry.IndependentResearch is { } research) {
            foreach (string id in research.Projects.Where(row => row.Value.LegalCompanyId == 0).Select(row => row.Key).ToArray())
                research.Projects.Remove(id);
            research.PlayerAttempts = 0;
        }
        Kernel.Finance = new() { Statements = Kernel.Finance.Statements, LastLineId = Kernel.Finance.LastLineId,
            LegacyBasisAllocated = true };
        Kernel.Budget = new() { LastMonth = Kernel.Month };
        Frontiers.PledgedReceipts = 0;
        Crisis.Deals.Clear();
        Crisis.UnpaidMediaCost = 0;
    }

    private void CloseAcquiredEngineSubscriptions()
    {
        var subscriptions = Acquisition.EngineSubscriptions;
        for (int i = subscriptions.Count - 1; i >= 0; i--) {
            var contract = subscriptions[i];
            if (contract.PaidThrough >= GameMonth || !ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem)) continue;
            if (RivalStudio(contract.Customer) is not { } customer || RivalStudio(contract.Seller) is not { } seller ||
                customer.Wallet.Available < (decimal)contract.Fee) {
                subscriptions.RemoveAt(i);
                continue;
            }
            if (contract.Fee > 0 && customer != seller) {
                customer.PostCash(-contract.Fee, StudioCashKind.Royalty, "acquired-engine/" + seller.Name);
                customer.QuarterLicenseExpense += contract.Fee;
                ReceiveStudioRevenue(seller, contract.Fee, StudioCashKind.Royalty, "acquired-engine/" + customer.Name);
            }
            subscriptions[i] = contract with { PaidThrough = GameMonth };
        }
    }

    private void AdvanceAcquiredOperatingSystems()
    {
        foreach (var subsidiary in Acquisition.Subsidiaries) {
            if (RivalStudio(subsidiary.Name) is not { } studio || CourtFrozen(studio.Name)) continue;
            string owner = CompetitorAI.IndustryStudioId(studio);
            if (!OsProjects.Projects.Any(p => p.CompanyId == owner) &&
                !OsProjects.Products.Any(p => p.CompanyId == owner) &&
                !OsProjects.FollowUps.Any(p => p.CompanyId == owner)) continue;
            var staff = RivalResearchRoster(studio, TalentMarketDomain.Systems);
            double remaining = staff.Sum(person => TalentProgression.EffectivePersonMonths(person.Rank, person.Ability, 1, 1)) / 12d;
            decimal payroll = staff.Sum(person => (decimal)person.Salary);
            AdvanceOsCompanyMonth(owner, GameMonth, request => Math.Min(remaining, request.RequestedPersonYears),
                (request, years) => {
                    decimal wages = Math.Min(payroll, (decimal)(years * 12) * (staff.Length == 0 ? 0 : staff.Average(p => (decimal)p.Salary)));
                    if (!TryAttributeRivalResearchLabor(studio, (decimal)(request.CostPerPersonYear * years), wages, request.WorkId)) return false;
                    remaining = Math.Max(0, remaining - years);
                    payroll -= wages;
                    return true;
                });
        }
    }

    private void TransferAcquiredResearch(string formerCompany)
    {
        string Rename(string owner) => owner == ProductResearchCompany ? formerCompany : owner;
        foreach (var product in OsProjects.Products) {
            if (product.CompanyId == ProductResearchCompany) product.TransferTo(formerCompany);
            foreach (var version in product.Versions)
                for (int i = 0; i < version.Drivers.Count; i++) {
                    var driver = version.Drivers[i];
                    if (driver.CompanyId == ProductResearchCompany) version.Drivers[i] = driver with { CompanyId = formerCompany };
                }
        }
        foreach (var project in OsProjects.Projects.Where(project => project.CompanyId == ProductResearchCompany))
            project.TransferTo(formerCompany);
        foreach (var work in OsProjects.FollowUps) {
            if (work.CompanyId == ProductResearchCompany) work.TransferTo(formerCompany);
            work.TransferDriver(ProductResearchCompany, formerCompany);
        }
        if (OsProjects.LastCompanyMonth.Remove(ProductResearchCompany, out int closed))
            OsProjects.LastCompanyMonth.Add(formerCompany, closed);
        for (int i = 0; i < OsProjects.Events.Count; i++) {
            var row = OsProjects.Events[i];
            if (row.CompanyId == ProductResearchCompany) OsProjects.Events[i] = row with { CompanyId = formerCompany };
        }

        var old = TechAvailability;
        var availability = old.CaptureSave();
        availability.Languages = availability.Languages.Select(row => row with { CompanyId = Rename(row.CompanyId) }).ToArray();
        availability.Systems = availability.Systems.Select(row => row with { CompanyId = Rename(row.CompanyId) }).ToArray();
        availability.LanguageDeployments = availability.LanguageDeployments.Select(row => row with { CompanyId = Rename(row.CompanyId) }).ToArray();
        availability.SystemDeployments = availability.SystemDeployments.Select(row => row with { CompanyId = Rename(row.CompanyId) }).ToArray();
        TechAvailability = TechAvailabilityState.FromSave(availability, CalendarYearAt(GameMonth), GameMonth);
        TechAvailability.CopyDeploymentBindingsFrom(old);

        var languages = LanguageResearch.Projects.Select(row => row with { CompanyId = Rename(row.CompanyId) }).ToArray();
        LanguageResearch.LoadJson(JsonSerializer.Serialize(languages));
    }

    private void ReadSuccessorTechnology(string formerCompany)
    {
        var old = WorldTechnology.ToSave();
        string Rename(string owner) => owner == PlayerTechCompany ? formerCompany : owner;
        var receiptIds = TransferAcquiredTechnologyContracts(formerCompany);
        var evidence = old.Evidence.Select(row => row with {
            CompanyId = Rename(row.CompanyId), SourceCompanyId = Rename(row.SourceCompanyId),
            EvidenceId = receiptIds.GetValueOrDefault(row.EvidenceId, row.EvidenceId)
        }).Append(new("2d_v1", PlayerTechCompany, WorldTechEvidenceKind.Acquisition, "acquisition_use", GameMonth,
            FormattableString.Invariant($"acquisition-opening/{Acquisition.Sequence}/2d_v1"))).ToArray();
        var migrated = old with { Evidence = evidence, DateStandards = old.DateStandards?.Select(row => row with { CompanyId = Rename(row.CompanyId) }).ToArray() };
        Industry.WorldTechnology = WorldTechState.FromSave(JsonSerializer.SerializeToElement(migrated), WorldTechCatalog.PrerequisitesFor);
        Industry.ResetTechnologyEngineering();
        if (Industry.TechnologyPatents is { } patents) {
            for (int i = 0; i < patents.Count; i++) {
                var patent = patents[i];
                patents[i] = patent with { Owner = Rename(patent.Owner), Inventor = Rename(patent.Inventor) };
            }
        }
        Industry.TechnologyListings = null;
    }

}
