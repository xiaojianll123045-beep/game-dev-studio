using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed partial class FixF26AcquisitionState
{
    // Work IDs include the licensee and immutable title serial, so a later engine slot can be reused safely.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string> EngineRoyaltyOwners { get; set; }
}

public sealed partial record FixF26Subsidiary
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CampusEstate Estate { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int FacilitiesClosed { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndustryServiceLifeBook ServiceContracts { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<FoundryCommitment> FoundryContracts { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<EmpireHostingOrder> HostingContracts { get; init; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal List<SoftwareRelease> LegacySoftware { get; init; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal List<SoftwareProject> SoftwareProduction { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EmpireState Enterprise { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double IdleServers { get; init; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal List<GameManager.PendingGamePayout> DeferredGameReceipts { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<GameDevManager.PublishedProject> PublishingProjects { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float PublisherReputation { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IndustryTechContract> GenerationLicenses { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndustryTechContract LegacyGenerationLicense { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RenewGenerationLicenses { get; init; }
}

public partial class CompetitorAI
{
    internal void TransferSignedEngineRoyalties(string acquiredOwner, Dictionary<string, string> owners)
    {
        EnsureScheduledWorkIds();
        foreach (var studio in Studios) {
            foreach (var title in studio.Releases.Where(title => title.EngineSlot >= 0 && title.RoyaltyRate > 0)) {
                if (GetRivalWorkId(studio, title) is { } work) owners.TryAdd(work, acquiredOwner);
            }
            foreach (var (serial, title) in studio.DelistedSales.Where(row => row.Value.Sales.EngineSlot >= 0 && row.Value.Sales.RoyaltyRate > 0))
                owners.TryAdd(FormattableString.Invariant($"{IndustryStudioId(studio)}/{serial}"), acquiredOwner);
        }
        foreach (var (studio, title, _) in UpcomingReleases)
            if (title.EngineSlot >= 0 && title.RoyaltyRate > 0 && GetRivalWorkId(studio, title) is { } work)
                owners.TryAdd(work, acquiredOwner);
    }
}

public partial class GameManager
{
    internal bool PayAcquiredEngineRoyalty(string work, float proceeds, float rate, string customer, AIStudio payingStudio = null)
    {
        if (work == null || Acquisition.EngineRoyaltyOwners?.TryGetValue(work, out string name) != true) return false;
        float fee = payingStudio == null ? (float)(proceeds * rate * DipRate(customer)) : DiplomacyEnginePrice(payingStudio, proceeds * rate);
        if (fee > 0 && name != customer && RivalStudio(name) is { } seller) {
            if (payingStudio != null) {
                payingStudio.PostCash(-fee, StudioCashKind.Royalty, "acquired-engine/" + name);
                payingStudio.QuarterLicenseExpense += fee;
            }
            ReceiveStudioRevenue(seller, fee, StudioCashKind.Royalty, "acquired-engine/" + customer);
        }
        return true;
    }

    private Dictionary<string, string> TransferAcquiredTechnologyContracts(string owner)
    {
        string Rename(string value) => value == PlayerTechCompany ? owner : value;
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < Industry.TechnologyLicenses.Count; i++) {
            var old = Industry.TechnologyLicenses[i];
            var moved = old with { Buyer = Rename(old.Buyer), Seller = Rename(old.Seller) };
            ids[LicenseReceiptId(old)] = LicenseReceiptId(moved);
            Industry.TechnologyLicenses[i] = moved;
        }
        Industry.TechnologyOrders = Industry.TechnologyOrders?.Select(row => row with {
            Quote = row.Quote with { Buyer = Rename(row.Quote.Buyer), Seller = Rename(row.Quote.Seller) }
        }).ToList();
        Industry.DirectedResearch = Industry.DirectedResearch?.Select(row => row.Lead == PlayerTechCompany ? row with { Owner = owner } : row).ToList();
        Industry.SoftwareSamples = Industry.SoftwareSamples.Select(row => row with { CompanyId = Rename(row.CompanyId) }).ToList();
        if (Industry.PoachingResearchCredits is { } credits)
            for (int i = 0; i < credits.Count; i++) {
                var old = credits[i];
                var moved = old with { Buyer = Rename(old.Buyer), Seller = Rename(old.Seller) };
                ids[PoachingEvidence(old).EvidenceId] = PoachingEvidence(moved).EvidenceId;
                credits[i] = moved;
            }
        var payments = new Dictionary<string, WorldTechReverseEngineeringPayment>(StringComparer.Ordinal);
        for (int i = 0; i < Industry.TeardownOrders.Count; i++) {
            var old = Industry.TeardownOrders[i];
            var moved = old with {
                Buyer = Rename(old.CompanyId), SourceCompanyId = Rename(old.SourceCompanyId),
                AcquiredHardwareSample = old.AcquiredHardwareSample || old.SourceCompanyId == PlayerTechCompany && old.SourceKind == "hardware"
            };
            ids[TeardownReceiptId(old)] = TeardownReceiptId(moved);
            payments.Add(PaymentId(moved), new(moved.CompanyId, moved.OrderedMonth, moved.Fee));
            Industry.TeardownOrders[i] = moved;
        }
        for (int i = 0; i < Industry.RestorationOrders.Count; i++) {
            var old = Industry.RestorationOrders[i];
            var moved = old with { CompanyId = Rename(old.CompanyId) };
            ids[RestorationReceiptId(old)] = RestorationReceiptId(moved);
            payments.Add(PaymentId(moved), new(moved.CompanyId, moved.OrderedMonth, moved.Fee));
            Industry.RestorationOrders[i] = moved;
        }
        Industry.ReverseEngineeringPayments = payments.Count == 0 ? null : payments;
        return ids;
    }

    private IndustryHardwareProduct AcquiredFactoryModel(IndustryRivalFirm firm) => firm.Manufacturing?.Models
        .Where(model => !model.Retired && model.LaunchMonth <= GameMonth && model.RespinDue <= 0)
        .MaxBy(model => model.Id);

    private void TransferAcquiredHardwareDevelopment(string owner)
    {
        string Rename(string value) => value == PlayerTechCompany ? owner : value;
        foreach (var chip in HardwareDevelopment.Chips.Where(chip => chip.Spec.OwnerId == PlayerTechCompany))
            chip.TransferTo(owner);
        foreach (var system in HardwareDevelopment.Systems.Where(system => system.OwnerId == PlayerTechCompany))
            system.TransferTo(owner);
        HardwareDevelopment.Orders = HardwareDevelopment.Orders.Select(row => row with { BuyerId = Rename(row.BuyerId) }).ToList();
        HardwareDevelopment.LastSupply = HardwareDevelopment.LastSupply.Select(row => row with { SupplierId = Rename(row.SupplierId) }).ToList();
        HardwareDevelopment.PreloadRoyaltiesDue = HardwareDevelopment.PreloadRoyaltiesDue.Select(row => row with {
            BuyerId = Rename(row.BuyerId), SupplierId = Rename(row.SupplierId)
        }).ToList();
        B10TransferChipContracts(FindRivalFirm(Acquisition.Pending.Seller), owner);
    }

    private void TransferAcquiredGameProduction(AIStudio issuer, Dictionary<long, FixF17PublishingAccount> funding)
    {
        foreach (var game in _devMgr.Projects.Where(game => !game.IsReleased && !game.IsCancelledAfterProto && game.Phase != DevPhase.Idle)
            .DistinctBy(game => game.DesktopId)) {
            int remaining = (int)Math.Clamp(Math.Ceiling(game.ProductionWorkMonths * (1 - game.DevProgress) +
                Math.Max(0, game.MarketingSprintMonths - game.MarketingSprintSpent)), 1, 24);
            var title = new AIStudio.AIGameRelease {
                Name = game.Name, Franchise = game.IPName, Genre = game.Genre, Theme = game.Theme,
                WorkSerial = ++issuer.LastWorkSerial, ProductionCost = game.DevelopmentCost,
                Score = Math.Clamp(Math.Max(game.BaseQualityScore, game.FinalScore), 0, 100), EngineSlot = -1,
                ModuleMask = (int)(game.Blueprint?.ModuleMask ?? 0)
            };
            _competitor.UpcomingReleases.Add((issuer, title, remaining));
            if (F17PlayerPublishing(game) is { } account) funding.Add(title.WorkSerial, account);
            Population.SignedLegacyWorkIds.Add(CompetitorAI.GetRivalWorkId(issuer, title));
        }
    }

    private void CloseAcquiredOperations()
    {
        var subsidiaries = Acquisition.Subsidiaries.Where(row => RivalStudio(row.Name) != null).ToArray();
        CloseAcquiredLegacySoftware(subsidiaries);
        foreach (var company in subsidiaries) {
            var issuer = RivalStudio(company.Name);
            CloseAcquiredFacilities(company, issuer);
            CloseAcquiredGameReceipts(company, issuer);
            B10CloseAcquiredGameFunding(company, issuer);
            CloseAcquiredGenerationLicenses(company, issuer);
            CloseAcquiredServices(company, issuer);
            CloseAcquiredFoundry(company, issuer);
            CloseAcquiredEnterprise(company, issuer);
            AdvanceAcquiredResearch(company, issuer);
        }
    }

    internal GameDevManager.PublishedProject AcquiredPublishingTitle(string studio, long serial, out FixF26Subsidiary publisher)
    {
        publisher = null;
        if (!HasIndustryCampaign) return null;
        foreach (var company in Acquisition.Subsidiaries) {
            var title = company.PublishingProjects?.Find(project => project.StudioName == studio && project.WorkSerial == serial && project.IsPublished);
            if (title == null) continue;
            publisher = company;
            return title;
        }
        return null;
    }

    private void CloseAcquiredPublishing()
    {
        foreach (var company in Acquisition.Subsidiaries) {
            if (company.PublishingProjects == null || RivalStudio(company.Name) is not { IsOperating: true } publisher) continue;
            string owner = CompetitorAI.IndustryStudioId(publisher);
            for (int index = company.PublishingProjects.Count - 1; index >= 0; index--) {
                var title = company.PublishingProjects[index];
                if (title.WorkSerial > 0) {
                    var developer = RivalStudio(title.StudioName);
                    if (title.IsReleased) {
                        title.MonthsOnMarket = Math.Max(title.MonthsOnMarket, GameMonth - title.ReleaseMonth);
                        var game = developer?.Releases.Find(game => game.WorkSerial == title.WorkSerial);
                        if (game is { WorkSerial: > 0 } release) title.Sales = release.Sales;
                    } else if (title.IsPublished &&
                        !_competitor.UpcomingReleases.Any(row => row.studio == developer && row.game.WorkSerial == title.WorkSerial && row.studio.IsOperating) &&
                        !F17ArchivedTitlePending(title.StudioName, title.WorkSerial)) {
                        var refund = title.Funding?.Cancel() ?? 0;
                        F17CreditStudioParty(company.Name, refund, StudioCashKind.Contract, "publishing-refund/" + title.ContractSerial);
                        title.IsPublished = false;
                    }
                    continue;
                }
                bool launch = !title.IsReleased;
                if (launch && title.ReleaseMonth > GameMonth) continue;
                if (launch) {
                    GameDevManager.ReleasePublishedProject(title, GameMonth, company.PublisherReputation);
                    company.PublisherReputation = GameDevManager.PublishingReputationAfterRelease(company.PublisherReputation, title.ActualScore);
                    ObservePublishingLaunch(title, index, owner);
                }
                int units = launch ? title.Sales : GameDevManager.AdvancePublishedSales(title);
                float amount = units * 50f * title.RoyaltyRate;
                if (!launch) amount = Math.Max(500f, amount);
                SettleTierOnePublishedCopies(title, index, units, ref amount, owner);
                title.TotalRoyaltyEarned += amount;
                title.MonthlyRoyaltyHistory.Add(amount);
                if (amount > 0) ReceiveStudioRevenue(publisher, amount, StudioCashKind.Contract, "publishing/" + title.ContractSerial);
                if (title.MonthsOnMarket > 24) company.PublishingProjects.RemoveAt(index);
            }
        }
    }

    private void CloseAcquiredGenerationLicenses(FixF26Subsidiary company, AIStudio seller)
    {
        var contracts = company.GenerationLicenses;
        for (int i = (contracts?.Count ?? 0) - 1; i >= 0; i--) {
            var contract = contracts[i];
            int age = GameMonth - contract.StartedMonth;
            bool paid = age > 0 && age <= contract.TermMonths && SettleGenerationLicense(contract, contract.MonthlyFee, seller) != null;
            if (age < contract.TermMonths) continue;
            if (paid && company.RenewGenerationLicenses) contracts[i] = contract with { StartedMonth = GameMonth };
            else contracts.RemoveAt(i);
        }
        if (company.LegacyGenerationLicense is not { } legacy) return;
        int term = IndustryTechnologyState.ContractMonths(legacy.Frontier);
        int elapsed = GameMonth - legacy.StartedMonth;
        int fee = IndustryTechnologyState.Royalty(legacy.Generation, legacy.Frontier);
        if (elapsed >= term) {
            company.LegacyGenerationLicense = null;
            if (!company.RenewGenerationLicenses || elapsed != term) return;
            var renewal = legacy with { StartedMonth = GameMonth - 1 };
            if (SettleGenerationLicense(renewal, fee, seller) != null) company.LegacyGenerationLicense = renewal;
            return;
        }
        if (elapsed > term - 24) fee = fee * (term - elapsed) / 24;
        if (elapsed > 0 && fee > 0) SettleGenerationLicense(legacy, fee, seller);
    }

    private void CloseAcquiredGameReceipts(FixF26Subsidiary company, AIStudio issuer)
    {
        if (company.DeferredGameReceipts == null) return;
        foreach (var receipt in company.DeferredGameReceipts.Where(receipt => receipt.Due <= GameMonth).ToArray()) {
            long serial = company.B10DeferredFundingTitles?.GetValueOrDefault(receipt.Project) ?? 0;
            float net = B10SplitAcquiredGamePayout(issuer, serial, receipt.Amount);
            ReceiveStudioRevenue(issuer, net, StudioCashKind.Contract, "game-receivable/" + receipt.Project,
                exact: serial > 0 ? B10AcquiredPayoutExact(net) : null);
            company.DeferredGameReceipts.Remove(receipt);
        }
    }

    private void AdvanceAcquiredResearch(FixF26Subsidiary company, AIStudio issuer)
    {
        if (!issuer.IsOperating || CourtFrozen(issuer.Name)) return;
        string owner = CompetitorAI.IndustryStudioId(issuer);
        string technologyOwner = RivalTechCompany(issuer.Name);
        var hardware = RivalResearchRoster(issuer, TalentMarketDomain.Hardware);
        var chips = HardwareDevelopment.Chips.Where(chip => chip.Spec.OwnerId == technologyOwner && !chip.PublishedMonth.HasValue).ToArray();
        for (int i = 0; i < chips.Length; i++) {
            var chip = chips[i];
            var roster = hardware.Where((_, seat) => seat % chips.Length == i).ToArray();
            if (roster.Length == 0 && !chip.TapeoutDueMonth.HasValue) continue;
            var progress = new RivalProductResearchProject {
                Id = chip.Id, CompanyId = owner, Kind = RivalProductKind.Chip,
                RequiredPersonMonths = (decimal)chip.DesignPersonYears * 12m
            };
            bool finished = B11AdvanceRivalChip(issuer, progress, roster, 1, chip.TapeoutDueMonth.HasValue ? null : RivalProductWorkShares(progress, roster));
            if (finished) F19CompleteRivalResearch(issuer, progress);
        }
        foreach (var project in LanguageResearch.Projects.Where(project => project.CompanyId == owner && project.IsActive).ToArray()) {
            var roster = RivalResearchRoster(issuer, TalentMarketDomain.Languages);
            if (roster.Length == 0) break;
            var work = new RivalProductResearchProject {
                Id = project.Id, CompanyId = owner, Kind = RivalProductKind.Language,
                RequiredPersonMonths = project.RequiredPersonMonths, CompletedPersonMonths = project.CompletedPersonMonths
            };
            var crew = F19RivalResearchManagement(issuer, work, roster);
            AdvanceRivalProject(issuer, work, crew.Reports, crew.Factor, out _, out var shares);
            F19RecordRivalWork(issuer, work, crew, project.CompletedPersonMonths,
                F19RivalResearchAttendance(work, crew.Reports, crew.Factor, project.CompletedPersonMonths, shares));
            break;
        }
        if (company.SoftwareProduction is not { Count: > 0 } software) return;
        var plan = software[0];
        var developers = RivalResearchRoster(issuer, TalentMarketDomain.Software);
        decimal wage = developers.Length == 0 ? 0 : developers.Average(person => (decimal)person.Salary);
        if (plan.Progress < 100 && developers.Length == 0 || plan.LaunchDay > BusinessDay) return;
        if (plan.ProductLine != null) {
            var project = new RivalProductResearchProject { Id = plan.DesktopId, CompanyId = owner, Kind = RivalProductKind.Software, Software = plan };
            var crew = F19RivalResearchManagement(issuer, project, developers);
            if (!AdvanceRivalProject(issuer, project, crew.Reports, crew.Factor, out _, out _)) return;
        } else {
            AdvanceRivalSoftwarePlan(issuer, plan.DesktopId, plan, developers, wage);
            if (plan.Progress < 100) return;
            plan.LaunchDay = BusinessDay;
            var release = SoftwareMarket.Forecast(plan, CalendarYearAt(GameMonth), issuer.Fans, MarketPeriodAt(GameMonth), issuer.MonthlyStaffCost);
            release.LastTradeDay = BusinessDay;
            release.LastCloseMonth = GameMonth;
            company.LegacySoftware.Add(release);
        }
        software.RemoveAt(0);
    }

    private void CloseAcquiredLegacySoftware(FixF26Subsidiary[] subsidiaries)
    {
        var lines = subsidiaries.SelectMany(company => (company.LegacySoftware ?? []).Select(release => (company.Name, Release: release))).ToArray();
        if (lines.Length == 0) return;
        int through = _calendar.Start(GameMonth);
        int first = Math.Max(_calendar.Start(GameMonth - 1) + 1, lines.Min(line => line.Release.LastTradeDay) + 1);
        var catalog = _software.Library.Concat(lines.Select(line => line.Release)).ToArray();
        for (int day = first; day <= through; day++) {
            var market = new SoftwareMarket.MarketDay(day, catalog, _calendar, MarketPeriodAt(_calendar.MonthOf(day)));
            foreach (var (owner, release) in lines) {
                var releaseContract = Acquisition.Subsidiaries.Find(company => company.Name == owner)?.ServiceContracts?.Contracts
                    .GetValueOrDefault("software/" + release.Plan.DesktopId);
                if (release.LastTradeDay >= day || release.Plan.LaunchDay > day) continue;
                if (release.MaintenanceDue > 0 && release.MaintenanceDue <= day)
                    SoftwareProductLine.CompleteUpdate(release, day, false);
                SoftwareMarket.Trade(release, day, market, listed: releaseContract?.Ended is null or < 0,
                    acceptOrders: releaseContract?.Notice is null or < 0);
            }
        }
        foreach (var (owner, release) in lines) {
            if (release.LastCloseMonth >= GameMonth || release.Plan.LaunchDay > through) continue;
            var issuer = RivalStudio(owner);
            long income = release.Pending;
            if (income > 0) {
                issuer.PostCash((double)(decimal)income, StudioCashKind.Contract, "software/" + release.Plan.DesktopId, exact: income);
                RecordStudioGross(issuer, income, enjoinable: true);
                release.Paid += income;
            }
            release.LastCloseMonth = GameMonth;
            release.LastClose = release.Period;
            release.Period = new();
        }
        foreach (var (owner, release) in lines) {
            var issuer = RivalStudio(owner);
            long due = (long)Math.Min(release.Overdue, Math.Max(0m, issuer.Wallet.Available));
            if (due <= 0) continue;
            issuer.PostCash(-due, StudioCashKind.Expense, "software-service/" + release.Plan.DesktopId, exact: -due);
            release.ServicePaid += due;
        }
    }

    private List<FoundryCommitment> ReadAcquisitionFoundryContracts()
    {
        var contracts = Engineering.FoundryCommitments.Where(contract => contract.ChipId == null).ToList();
        if (Engineering.ContractEnd > GameMonth && Engineering.ContractUnit > 0 && Engineering.ContractProduct > 0) {
            contracts.Add(new() {
                Foundry = string.IsNullOrEmpty(Diplomacy.Foundry) ? "legacy" : Diplomacy.Foundry,
                Supplier = string.IsNullOrEmpty(Diplomacy.Foundry) ? null : Diplomacy.Foundry,
                Product = Engineering.ContractProduct, Start = Engineering.ContractStart,
                End = Engineering.ContractEnd, LastClose = GameMonth, Lead = HardwareEngineeringBalance.Int("normalLeadMonths"),
                Units = HardwareEngineeringBalance.Int("contractUnits"), LockedUnitPrice = (decimal)Engineering.ContractUnit,
                PrepaidShare = (decimal)HardwareEngineeringBalance.Get("contractDeposit"),
                MinimumShare = (decimal)HardwareEngineeringBalance.Get("unusedCharge")
            });
        }
        return contracts;
    }

    private EmpireState CaptureAcquiredEnterprise(bool hostile)
    {
        if (Empire.CloudStage == 0 && Empire.Products.Count == 0 && Empire.HostingOrders.Count == 0) return null;
        return new() {
            Divisions = Empire.Divisions.Where(division => division.Kind is EmpireKind.Software or EmpireKind.Cloud or EmpireKind.OS)
                .Select(division => new EmpireDivision {
                    Id = division.Id, Kind = division.Kind, Knowledge = division.Knowledge, Hub = division.Hub, Hubs = [division.Hub],
                    Staff = AcquisitionRules.Value.Retained(division.Staff, hostile)
                }).ToList(),
            DivisionSequence = Empire.DivisionSequence,
            Products = Empire.Products.ToList(), HostingOrders = Empire.HostingOrders.ToList(),
            Assets = Empire.Assets.Where(asset => asset.Kind == EmpireKind.Cloud && asset.Class == EmpireAssetClass.Datacenter).ToList(),
            CloudStage = Empire.CloudStage, CloudRegion = Empire.CloudRegion, Oversell = Empire.Oversell,
            CloudClients = Empire.CloudClients, CloudDiscount = Empire.CloudDiscount, DisruptionUntil = Empire.DisruptionUntil,
            RegionalPrice = Empire.RegionalPrice, RegionPrices = new(Empire.RegionPrices), RegionLock = Empire.RegionLock,
            EmbargoStart = Empire.EmbargoStart, LockIn = Empire.LockIn
        };
    }

    private void CloseAcquiredEnterprise(FixF26Subsidiary company, AIStudio issuer)
    {
        if (!issuer.IsOperating || CourtFrozen(issuer.Name)) return;
        var enterprise = company.Enterprise;
        if (enterprise == null) {
            // An earlier acquisition save may contain only the outstanding hosting terms.
            if (company.HostingContracts is { } legacy) {
                double revenue = SettleAcquiredHosting(issuer, legacy, double.MaxValue);
                if (revenue > 0) ReceiveStudioRevenue(issuer, (float)revenue, StudioCashKind.Contract, "cloud-contracts");
            }
            return;
        }
        var firm = FindRivalFirm(issuer.Name);
        foreach (var divisions in enterprise.Divisions.GroupBy(division => division.Kind)) {
            int remaining = firm == null ? 0 : CompetitorDepartmentStaff(firm, divisions.Key);
            foreach (var division in divisions) {
                division.Staff = Math.Min(division.Staff, remaining);
                remaining -= division.Staff;
            }
        }
        string techOwner = RivalTechCompany(issuer.Name);
        var frame = new EmpireFrame {
            Month = GameMonth, Year = IndustryYear, Seed = Crisis.Seed != 0 ? Crisis.Seed : MarketRivals.Seed,
            Rules = OpeningRegionalRules, RegionalDemand = EconomyDemand, IdleServers = company.IdleServers,
            EfficientServer = firm?.Manufacturing?.Models.Any(model => model.ShippedUnits > 0 &&
                model.Blueprint.Form == IndustryDevice.BaseStation && model.Blueprint.Risc) == true,
            EnterpriseBidCompetition = EnterpriseEntrantCompetition(),
            ShipSoftwareTechnology = (product, tech) => RecordEnterpriseSoftwareShipment(techOwner, product, tech),
            Pay = (cost, source) => {
                if (cost == 0) return true;
                decimal exact = (decimal)cost;
                if (exact > issuer.Wallet.Available) return false;
                issuer.PostCash(-cost, StudioCashKind.Expense, "enterprise/" + source, exact: -exact);
                return true;
            },
            RentToRivals = capacity => SettleAcquiredHosting(issuer, enterprise.HostingOrders, capacity)
        };
        double sales = 0, costs = 0;
        enterprise.SoftwareMonth(frame, ref sales, ref costs);
        if (sales > 0) ReceiveStudioRevenue(issuer, (float)sales, StudioCashKind.Contract, "enterprise-sales");
        double arrears = Math.Min(enterprise.Arrears, (double)issuer.Wallet.Available);
        if (arrears > 0 && frame.Pay(arrears, "arrears")) enterprise.Arrears -= arrears;
    }

    private double SettleAcquiredHosting(AIStudio issuer, List<EmpireHostingOrder> orders, double capacity)
    {
        double receipts = 0;
        orders.RemoveAll(order => order.Until <= GameMonth);
        foreach (var order in orders.OrderBy(order => order.Route)) {
            order.LastPaid = 0;
            if (order.Start > GameMonth || RivalStudio(order.Tenant) is not { IsOperating: true } tenant || tenant == issuer) continue;
            double billed = order.Seats * order.Rate;
            double delivered = Math.Min(billed, capacity);
            capacity -= delivered;
            decimal paid = Math.Min((decimal)delivered, tenant.Wallet.Available * .005m);
            if (paid <= 0) continue;
            tenant.PostCash(-(double)paid, StudioCashKind.Contract, "cloud/" + issuer.Name, exact: -paid);
            order.LastPaid = (double)paid;
            order.Received += order.LastPaid;
            receipts += order.LastPaid;
        }
        return receipts;
    }

    private int FillAcquiredFoundry(IndustryRivalFirm firm, AIStudio issuer, IndustryHardwareProduct model, int units, HardwareEngineeringWafer wafer)
    {
        var contracts = Acquisition.Subsidiaries.Find(company => company.Name == firm.Name)?.FoundryContracts;
        if (units <= 0 || wafer.GoodPerWafer <= 0 || contracts == null) return 0;
        int filled = 0;
        foreach (var contract in contracts.Where(row => row.Product == model.Id && row.Start <= GameMonth && row.End > GameMonth)) {
            var vendor = RegionalFoundries().FirstOrDefault(foundry => foundry.Id == contract.Foundry);
            int capacity = AcquiredFoundryCapacity(contract, vendor, model);
            int requested = Math.Min(units - filled, capacity - contract.Used);
            decimal price = contract.LockedUnitPrice * (1 - contract.PrepaidShare);
            if (requested <= 0 || price <= 0) continue;
            string destination = BankArea(issuer.Name).ToString();
            string document = $"acquired-contract/{model.Id}/{contract.Foundry}/{contract.Start}/{contract.Used}";
            if (vendor != null) {
                int delivered = BuyRegionalFoundry(model, GameMonth, vendor, requested, contract.LockedUnitPrice,
                    contract.PrepaidShare, Math.Max(1, contract.Lead) + FoundryPdkDelay(issuer), wafer, issuer,
                    destination, document, true, foreign: contract.ForeignUnit).Units;
                if (delivered > 0 && contract.Supplier != null && contract.Supplier != issuer.Name) {
                    decimal current = F21FoundryUnit(vendor.Region, contract.LockedUnitPrice, contract.ForeignUnit, GameMonth);
                    decimal deposit = contract.DepositInEscrow ? contract.LockedUnitPrice * contract.PrepaidShare : 0;
                    DipIncome(contract.Supplier, (float)((current * (1 - contract.PrepaidShare) + deposit) * delivered), "foundry_order", issuer.Name);
                }
                contract.Used += delivered;
                filled += delivered;
                continue;
            }
            decimal cash = issuer.Wallet.Available;
            int count = (int)Math.Min(requested, cash / price);
            decimal invoice = count * contract.LockedUnitPrice;
            decimal duty = contract.Region == null ? 0 : ImportDuty(destination, contract.Region, invoice);
            while (count > 0 && price * count + duty > cash) {
                count = (int)Math.Min(count - 1, cash / (price + duty / count));
                invoice = count * contract.LockedUnitPrice;
                duty = ImportDuty(destination, contract.Region, invoice);
            }
            if (count <= 0) continue;
            decimal payment = price * count;
            issuer.PostCash(-(double)(payment + duty), StudioCashKind.Contract, "foundry-order/" + contract.Foundry, exact: -(payment + duty));
            if (contract.Supplier != null && contract.Supplier != issuer.Name)
                DipIncome(contract.Supplier, (float)payment, "foundry_order", issuer.Name);
            if (contract.Region != null)
                F21BookImport(issuer, destination, contract.Region, document, WorldEconomy.Product.Devices,
                    count, null, invoice, duty, invoice + duty, 0);
            IndustryHardwareFactory.QueuePaidLot(model, GameMonth, Math.Max(1, contract.Lead), count,
                (double)((invoice + duty) / count), binWafer: wafer);
            contract.Used += count;
            filled += count;
        }
        return filled;
    }

    private int AcquiredFoundryCapacity(FoundryCommitment contract, RegionalFoundry vendor, IndustryHardwareProduct model)
    {
        if (contract.Supplier != null && CourtFrozen(contract.Supplier)) return 0;
        if (vendor == null)
            return contract.Region == null ? contract.Units : (int)Math.Floor(contract.Units *
                (1 - ModelIncidentImpact(contract.Region, WorldEconomy.EconomyIncidentKind.FactoryFire)));
        int process = contract.Process > 0 ? contract.Process : model == null ? 1 : FoundryProcess(model.Blueprint);
        return B08FoundryDeliverable(vendor, B08FoundryLane(model, process), GameMonth, contract.Units);
    }

    private void CloseAcquiredFoundry(FixF26Subsidiary company, AIStudio issuer)
    {
        if (company.FoundryContracts == null) return;
        foreach (var contract in company.FoundryContracts) {
            if (contract.LastClose < GameMonth && GameMonth >= contract.Start && GameMonth < contract.End) {
                var vendor = RegionalFoundries().FirstOrDefault(foundry => foundry.Id == contract.Foundry);
                var model = FindRivalFirm(company.Name)?.Manufacturing?.Models.Find(product => product.Id == contract.Product);
                int deliverable = AcquiredFoundryCapacity(contract, vendor, model);
                var (minimum, refund) = FixF14Foundry.CloseMonth(contract.Units, deliverable, contract.Used,
                    contract.LockedUnitPrice, contract.PrepaidShare, contract.MinimumShare);
                decimal current = F21FoundryUnit(contract.Region, contract.LockedUnitPrice, contract.ForeignUnit, GameMonth);
                contract.UnpaidMinimum += minimum * current / contract.LockedUnitPrice;
                RefundFoundryDeposit(issuer, refund, contract.Supplier, contract.DepositInEscrow);
                decimal unusedDeposit = Math.Max(0, deliverable - contract.Used) * contract.LockedUnitPrice * contract.PrepaidShare;
                if (contract.DepositInEscrow && contract.Supplier != null && unusedDeposit > 0)
                    DipIncome(contract.Supplier, (float)unusedDeposit, "foundry_minimum", issuer.Name);
                contract.LastClose = GameMonth;
                contract.Used = 0;
            }
            decimal payment = Math.Min(contract.UnpaidMinimum, issuer.Wallet.Available);
            if (payment <= 0) continue;
            issuer.PostCash(-(double)payment, StudioCashKind.Contract, "foundry-minimum/" + contract.Foundry, exact: -payment);
            contract.UnpaidMinimum -= payment;
            if (contract.Supplier != null && contract.Supplier != issuer.Name)
                DipIncome(contract.Supplier, (float)payment, "foundry_minimum", issuer.Name);
        }
        company.FoundryContracts.RemoveAll(contract => contract.End <= GameMonth && contract.UnpaidMinimum == 0);
    }

    private void CloseAcquiredServices(FixF26Subsidiary company, AIStudio issuer)
    {
        if (company.ServiceContracts == null) return;
        string owner = CompetitorAI.IndustryStudioId(issuer);
        var software = _rivalProductResearch.SoftwareLibrary.Where(row => row.CompanyId == owner).Select(row => row.Release)
            .Concat(company.LegacySoftware ?? []).ToDictionary(release => "software/" + release.Plan.DesktopId, StringComparer.Ordinal);
        foreach (var (key, contract) in company.ServiceContracts.Contracts) {
            var release = software.GetValueOrDefault(key);
            long customers = release == null ? contract.Remaining : (long)Math.Floor(release.Active);
            long included = release == null ? 0 : Math.Max(0, release.ServiceCosts - contract.ObservedServiceCosts);
            if (release != null) contract.ObservedServiceCosts = release.ServiceCosts;
            long migrated = contract.Migrated;
            contract.Close(GameMonth, customers, included, KernelRules,
                amount => ReceiveStudioRevenue(issuer, amount, StudioCashKind.Contract, "support/" + key), due => {
                    long paid = (long)Math.Min(due, issuer.Wallet.Available);
                    if (paid > 0) issuer.PostCash(-paid, StudioCashKind.Expense, "support/" + key, exact: -paid);
                    return paid;
                });
            if (release != null && contract.Migrated > migrated)
                ExportServiceLifeAccounts(release, contract.Migrated - migrated, BusinessDay);
        }
    }

    private void CloseAcquiredFacilities(FixF26Subsidiary company, AIStudio issuer)
    {
        if (company.Estate == null || company.FacilitiesClosed >= GameMonth) return;
        company.FacilitiesClosed = GameMonth;
        string actor = IndustryReplay.StudioKey(issuer.Name);
        foreach (var floor in company.Estate.Floors.Where(floor => !floor.Transferred && floor.TitleId == 0)) {
            double rent = floor.MonthlyRent(CR, GameMonth);
            if (rent <= 0) continue;
            issuer.PostCash(-rent, StudioCashKind.Expense, "campus-lease/" + floor.Id);
            PostEconomy(GameMonth, actor, "lease", FormattableString.Invariant($"floor/{floor.Id}"), EconomyArea(floor.Region),
                new WorldEconomy.FactorBill(WorldEconomy.Factor.LeaseM2Month, (decimal)CR.FloorWidth * CR.FloorDepth, (decimal)rent));
        }
        foreach (var site in company.Estate.Sites().Where(site => !site.StarterGarage && !site.Sold)) {
            site.LastClose = GameMonth;
            if (site.Facts.HostLease is { } lease) {
                if (site.HostLeaseEnds > 0 && GameMonth >= site.HostLeaseEnds && site.Work == 0) {
                    site.Rentals.Clear();
                    site.Sold = true;
                    continue;
                }
                var floor = site.Facts.Floors.Single(floor => floor.Id == lease.Level);
                double rent = site.HostLeaseRent > 0 ? site.HostLeaseRent : ConstructionFloorRent(site, floor);
                if (rent > 0) {
                    issuer.PostCash(-rent, StudioCashKind.Expense, "campus-host-lease/" + site.Id);
                    PostEconomy(GameMonth, actor, "lease", FormattableString.Invariant($"site/{site.Id}"), EconomyArea(site.Region),
                        new WorldEconomy.FactorBill(WorldEconomy.Factor.LeaseM2Month, (decimal)floor.Area, (decimal)rent));
                }
            }
            SettleConstructionRentals(site, rental => {
                ReceiveStudioRevenue(issuer, (float)rental.Rent, StudioCashKind.Contract, "campus-tenant/" + site.Id);
                PostEconomy(GameMonth, actor, "lease", FormattableString.Invariant($"site/{site.Id}/{rental.Level}/{rental.Room}"), EconomyArea(site.Region),
                    new WorldEconomy.FactorBill(WorldEconomy.Factor.LeaseM2Month, (decimal)rental.Area, (decimal)rental.Rent));
            });
            if (site.Work <= 0 || site.Start >= GameMonth || site.Job?.Paused == true) continue;
            if (site.Job is { RemainingCost: > 0 } job) {
                double installment = job.RemainingCost / site.Work;
                if (!PayFactory(issuer, installment)) continue;
                job.RemainingCost = site.Work == 1 ? 0 : job.RemainingCost - installment;
            }
            if (--site.Work != 0) continue;
            if (site.Job?.Salvage is > 0 and var salvage)
                ReceiveStudioRevenue(issuer, (float)salvage, StudioCashKind.Disposal, "campus-salvage/" + site.Id);
            site.Job = null;
            site.FloodClosure = null;
        }
    }
}
