using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public sealed partial record FixF26Subsidiary(string Name, string Region, int RetainedStaff,
    Dictionary<string, JsonElement> CompanyRecords);

internal sealed record FixF26RestartPreview(FixF26Settlement Settlement, decimal Available,
    decimal Investment, decimal PersonalCash, string Region, EmpireKind Business, string Unavailable);

public partial class FixF26AcquisitionState
{
    public List<FixF26Subsidiary> Subsidiaries { get; set; } = new();
}

public partial class GameManager
{
    private bool DuePlayerAcquisition => HasIndustryCampaign && Acquisition.Due;

    private void ObservePlayerAcquisitionDeadline(EmpireValuation valuation)
    {
        if (GlobalSettings.MultiplayerCareerSaves || AcquisitionCareerStopped) return;
        if (Empire.BidUntil >= GameMonth && !string.IsNullOrEmpty(Empire.Bidder)) {
            if (Acquisition.Offer is not { Hostile: true } signed || signed.Buyer != Empire.Bidder) {
                var candidate = ReadHostilePlayerAcquisition(Empire.Bidder, valuation);
                if (candidate != null) PublishPlayerAcquisition(candidate with { Deadline = Empire.BidUntil });
            }
            return;
        }
        if (Acquisition.Offer is { Hostile: true } && !Acquisition.Due) Acquisition.Offer = null;
        if (!_devMgr.IsListed && Acquisition.Offer is { Hostile: false } offer && GameMonth > offer.Deadline && CanAutoTenderPlayerShares) {
            Acquisition.Due = true;
            return;
        }
        ReviewPlayerAcquisitions(valuation);
    }

    private void CompleteDuePlayerAcquisition()
    {
        if (!DuePlayerAcquisition || Acquisition.Offer is not { } offer) return;
        var quote = PreviewPlayerAcquisition(offer, true);
        if (quote.Unavailable != null) { Acquisition.Offer = null; Acquisition.Due = false; return; }
        string unavailable = SettlePlayerAcquisition(quote);
        if (unavailable == null) return;
        Paused = true;
        ShowToast(AcquisitionText("acquired"), unavailable, DeskGold);
    }

    internal bool RetryDuePlayerAcquisition()
    {
        CompleteDuePlayerAcquisition();
        return !DuePlayerAcquisition;
    }

    private string SettlePlayerAcquisition(FixF26OfferPreview quote)
    {
        var offer = quote.Offer;
        string seller = Founder.CompanyName;
        if (!AcquisitionCompanyNameAvailable(seller))
            return AcquisitionText("unavailable");
        return CommitPlayerAcquisitionChange(() => {
            var buyer = RivalStudio(offer.Buyer);
            string region = HomeRegion;
            var retained = _empMgr.Employees.Where(e => !e.IsFounder).OrderByDescending(e => e.Talent.Rank).ThenBy(e => e.Id).ToArray();
            int count = AcquisitionRules.Value.Retained(retained.Length, offer.Hostile);
            var subsidiary = CreateAcquiredStudio(buyer, seller, region, retained, count, offer.Hostile);
            buyer.PostCash(-(double)quote.Debt, StudioCashKind.Acquisition, "acquisition-debt/" + seller, exact: -quote.Debt);
            buyer.PostCash(-(double)quote.EquityPrice, StudioCashKind.Acquisition, "acquisition-equity/" + seller, exact: -quote.EquityPrice);
            if (quote.Integration is { } integration) {
                if (integration.Cost > 0) buyer.PostCash(-integration.Cost, StudioCashKind.Expense,
                    "acquisition-integration/" + seller, exact: -(decimal)integration.Cost);
                Industry.CorporateIntegrations["rival/" + buyer.Name] = integration;
            }
            if (Diplomacy.RescueLender.Length > 0 && Empire.RescueDebt > 0)
                DipIncome(Diplomacy.RescueLender, (float)Empire.RescueDebt, "corporate_recovery", buyer.Name, operating: false);
            Diplomacy.RescueLender = "";
            if (Loan.ExactPrincipal > 0)
                PostPlayerPrincipal("acquisition-loan-payoff", WorldEconomy.Credit.Book(repaid: Loan.ExactPrincipal,
                    prepaid: Loan.ExactPrincipal - Loan.BilledPrincipal));
            Loan.PayOff();
            Empire.RescueDebt = 0;
            Empire.CorporateTaxPayable = 0;
            if (Empire.IncomeTaxAccount is { Balance: > 0 } tax) tax.Balance = 0;
            if (Engineering.ContractArrears > 0) DipFoundryReceipt(Engineering.ContractArrears);
            Engineering.ContractArrears = 0;
            foreach (var contract in Engineering.FoundryCommitments.Where(contract => (contract.OwnerId ?? PlayerTechCompany) == PlayerTechCompany)) {
                if (contract.UnpaidMinimum > 0 && contract.Supplier != null)
                    DipIncome(contract.Supplier, (float)contract.UnpaidMinimum, "foundry_minimum", buyer.Name);
                contract.UnpaidMinimum = 0;
                if (contract.LastClose == GameMonth) contract.Used = 0;
            }
            Industry.Warehouse.SettleAcquisitionDue(GameMonth);
            FindRivalFirm(seller)?.Manufacturing?.Warehouse.SettleAcquisitionDue(GameMonth);
            foreach (var site in Estate.Sites()) site.Lien = 0;
            foreach (var contract in ServiceBook.Contracts.Values) contract.Arrears = 0;
            var acquiredStudio = RivalStudio(seller);
            IntegrateAcquiredResearchStaff(acquiredStudio, buyer);
            string companyId = CompetitorAI.IndustryStudioId(acquiredStudio);
            TransferAcquiredResearch(companyId);
            TransferInternetAtAcquisition(RivalTechCompany(acquiredStudio.Name));
            foreach (var channel in MarketLifecycle.Channels.Accounts.Where(row => row.OwnerId == "0"))
                channel.OwnerId = channel.Kind == MarketChannelKind.Game ? GameRegionRivalOwner(seller) : MarketOwner(seller);
            foreach (var release in _software.Library.Where(release => release.ProductLine != null))
                _rivalProductResearch.SoftwareLibrary.Add(new(companyId, release));
            Acquisition.Sequence = offer.Id;
            Acquisition.Pending = new(offer.Id, GameMonth, buyer.Name, seller, offer.Hostile, quote.EquityPrice,
                quote.Debt, quote.FounderGross, quote.FounderTax, quote.FounderNet, checked(GameMonth + quote.NonCompeteMonths), offer.RestrictedBusiness);
            Acquisition.Subsidiaries.Add(subsidiary);
            Acquisition.Due = false;
            Acquisition.Offer = null;
            Empire.BidUntil = -1;
            Empire.Bidder = "";
            Empire.BidPrice = 0;
            Paused = true;
            _companyListNeedRebuild = true;
            RecordIndustryChronicleAcquisition(buyer.Name, RivalPlayer, Acquisition.Pending);
        });
    }

    private FixF26Subsidiary CreateAcquiredStudio(AIStudio buyer, string name, string region,
        Employee[] employees, int count, bool hostile)
    {
        using var old = JsonDocument.Parse(BuildSaveJson());
        var root = old.RootElement;
        string[] books = ["workplace", "room", "officeComputers", "server", "projects", "completed", "projectLinks", "engines", "loan", "studioSolvency", "studioFinance", "business"];
        var records = books.Where(key => root.TryGetProperty(key, out _)).ToDictionary(key => key, key => root.GetProperty(key).Clone());
        records["employees"] = JsonSerializer.Deserialize<JsonElement>("[" + string.Join(",", employees.Take(count).Select(SerializeEmp)) + "]");
        var company = root.GetProperty("industryCampaign");
        foreach (string key in new[] { "Empire", "Hardware", "OperatingSystem", "ExternalChannels", "ServiceLife", "Warehouse", "Technology", "IndependentResearch", "campus_spatial_summary_sim", "campus_3d_scene_layout_cosmetic" })
            if (company.TryGetProperty(key, out var book)) records[key] = book.Clone();

        var studio = new AIStudio {
            Name = name, FoundedMonth = Acquisition.History.LastOrDefault()?.Month ?? _calendar.FirstMonth,
            Money = Math.Max(0, _res.Money), EmployeeCount = count, Reputation = (int)Math.Clamp(Gov.EmployerStanding, 0, 100),
            Fans = _fanMgr.TotalFans, SharesOutstanding = AcquisitionShares, Payroll = new(),
            LastQuarterProfit = _devMgr.MonthlyProfitLog.TakeLast(3).Sum(item => item.revenue - item.expense),
            LastQuarterRevenue = _devMgr.MonthlyProfitLog.TakeLast(3).Sum(item => item.revenue),
            LastQuarterExpense = _devMgr.MonthlyProfitLog.TakeLast(3).Sum(item => item.expense)
        };
        studio.Shareholders[buyer.Name] = studio.SharesOutstanding;
        buyer.Portfolio[name] = studio.SharesOutstanding;
        long serial = 0;
        var funding = new Dictionary<long, FixF17PublishingAccount>();
        var deferredFundingTitles = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var game in _devMgr.ReleasedGameSources().Where(game => game.IsReleased).DistinctBy(game => game.DesktopId)) {
            ++serial;
            if (F17PlayerPublishing(game) is { } account) {
                funding.Add(serial, account);
                deferredFundingTitles.TryAdd(game.PlatformCatalogId, serial);
            }
            studio.Releases.Add(new AIStudio.AIGameRelease {
                Name = game.Name, Franchise = game.IPName, Genre = game.Genre, Theme = game.Theme, Score = game.ReleaseReviewScore,
                Sales = Math.Max(0, (int)Math.Min(game.Sales, int.MaxValue)), ReleaseMonth = game.OriginalReleaseMonth,
                WorkSerial = serial, EngineSlot = -1, ProductionCost = game.DevelopmentCost,
                MarketSales = game.Market == null ? null : new StudioTitleSales {
                    Account = game.Market, DevelopmentCost = game.DevelopmentCost, Target = game.PlatformTarget,
                    EngineSlot = -1, Quality = game.ReleaseReviewScore, Review = game.ReleaseReviewScore,
                    Lifetime = game.SalesLifetimeMonths, Paid = Math.Max(0, game.Revenue)
                }
            });
        }
        studio.LastWorkSerial = serial;
        _competitor.Studios.Add(studio);
        AddRival(studio, "platform", "studio", RivalQuarter, IndustryYear);
        var firm = MarketRivals.Firms[^1];
        firm.Parent = buyer.Name;
        var population = PopulationCompany(name);
        if (population != null) {
            population.ParentId = CompetitorCompanyId(buyer.Name);
            population.ParentHostility = hostile ? 1 : 0;
            population.RegisteredOffice = new(region, "division/Games");
        }
        foreach (var game in studio.Releases) SaveRegionalStudioSale(studio, game);
        for (int i = 0; i < employees.Length; i++) {
            var employee = employees[i];
            if (i < count) {
                var staff = Recruitment.RegisterStaff(name, Recruitment.BeginCareerJob(name, MarketEmployeeSnapshot(employee, name), GameMonth));
                string contract = MarketContract(staff.Id);
                Recruitment.UpdateIncumbent(name, staff with { Contract = contract });
                studio.RegisterStaffContract(contract, employee.Salary, ContractDepartment(staff.Domain), 1);
            } else if (!employee.IsRetirementDue(GameMonth)) {
                Recruitment.AddReleased(MarketEmployeeSnapshot(employee, name), TalentReleaseMonth);
            }
        }
        foreach (var division in Empire.Divisions) {
            int keep = AcquisitionRules.Value.Retained(division.Staff, hostile);
            firm.EmpireHoldings.Add(new(division.Kind, GameMonth, keep, division.Knowledge, 0,
                division.Kind == EmpireKind.Software ? Empire.Products.Sum(p => p.LastSales) : division.Kind == EmpireKind.Cloud ? Empire.LastCloudSales : 0) {
                FabRegion = division.Kind == EmpireKind.Fab ? division.Hub : null,
                PackageStudy = division.PackageStudy,
                OperatingSystemRights = division.Kind == EmpireKind.OS && OsProduct.Release != null ? new(OsProduct.Release, OsProduct.Drivers) : null
            });
            if (keep > 0) {
                float wage = (float)(EmpireState.RegionalPayroll(keep, WorkplaceWageIndex(division), division.Principal, 0, Empire.Scar) / keep);
                studio.SignStaff("regional/acquired-division/" + division.Id, wage, ContractDepartment(AssetTalentDomain(division.Kind)), keep);
            }
            if (division.Staff > keep) QueuePopulationWave(CompetitorCompanyId(name), division.Kind,
                division.Staff - keep, EmpireTerms.Standard, GameMonth, division.Knowledge, IndustryTech.ArchitecturePerformance);
        }
        firm.DivestedLines.AddRange(Hardware.Lines);
        if (Hardware.Products.Count > 0 || Industry.Warehouse.Accounts.Count > 0) {
            firm.AcquiredPlayerHardware = true;
            if (Hardware.Products.Count > 0) firm.Price = Hardware.Products[^1].Blueprint.Price;
            firm.Manufacturing = new() {
                Models = Hardware.Products.ToList(), Warehouse = Industry.Warehouse.TransferTo(CompetitorCompanyId(name)),
                Dealers = Channels, WaferStarts = Engineering.WaferStarts,
                ProductionMonth = GameMonth
            };
        }
        TransferAcquiredGameProduction(studio, funding);
        B10ClosePlayerPublishingTransfer(studio, funding);
        B10ArchiveAcquisitionFinance(records);
        firm.DistributionAccounts = Distribution.Accounts;
        firm.DistributionEntitlements = Distribution.Entitlements;
        return new(name, region, count + firm.EmpireHoldings.Sum(holding => holding.RetainedStaff), records) {
            Estate = Estate, FacilitiesClosed = GameMonth, ServiceContracts = ServiceBook,
            FoundryContracts = ReadAcquisitionFoundryContracts(),
            Enterprise = CaptureAcquiredEnterprise(hostile), IdleServers = CommerceCapacity,
            LegacySoftware = _software.Library.Where(release => release.ProductLine == null).ToList(),
            SoftwareProduction = _side.Shelf.Prepend(_software.Current).Where(plan => plan != null).ToList(),
            DeferredGameReceipts = _pendingGamePayouts.Count == 0 ? null : _pendingGamePayouts.ToList(),
            B10GameFunding = funding.Count == 0 ? null : funding,
            B10DeferredFundingTitles = deferredFundingTitles.Count == 0 ? null : deferredFundingTitles,
            PublishingProjects = _devMgr.PublishedProjects.Count == 0 ? null : _devMgr.PublishedProjects.ToList(),
            PublisherReputation = _devMgr.PublisherReputation,
            GenerationLicenses = IndustryTech.GenerationLicenses?.ToList(), LegacyGenerationLicense = IndustryTech.License,
            RenewGenerationLicenses = Industry.RenewGenerationLicense
        };
    }

    private string CommitPlayerAcquisitionChange(Action apply)
    {
        if (_closingMonth || _savingGame || _careerDeleteInProgress) return AcquisitionText("unavailable");
        var undo = IndustryKernelMonthUndo.Begin(this);
        try {
            apply();
            string json = BuildSaveJson();
            using var root = JsonDocument.Parse(json);
            SaveFileIO.LoadRoot(root.RootElement, out _, out _);
            if (IsIronmanCareer) {
                if (!FlushIronman(force: true)) throw new System.IO.IOException("Acquisition ironman checkpoint");
            } else {
                System.IO.Directory.CreateDirectory(ProjectSettings.GlobalizePath(StudioSaveLibrary.Folder));
                SaveFileIO.WriteAtomic(AcquisitionCheckpointPath(Industry, Founder.Name), json);
            }
            return null;
        } catch (Exception error) {
            undo.Restore();
            Estate.GeometryChanged();
            GD.PushWarning($"[F26] {error}");
            return AcquisitionText("save");
        } finally { undo.Release(); }
    }

    private static string AcquisitionCheckpointPath(IndustryCampaignData industry, string founder) =>
        B10AcquisitionCheckpointPath(industry.Replay?.Seed, founder);

    internal static string B10AcquisitionCheckpointPath(ulong? seed, string founder)
    {
        string key = FormattableString.Invariant($"{seed:X16}/{founder}");
        string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)));
        return "user://studios/acquisition-" + digest + ".checkpoint";
    }

    private static int AcquisitionCheckpointRank(FixF26AcquisitionState state) =>
        checked(state.History.Count * 2 + (state.Pending == null ? 0 : 1));

    private static JsonDocument ReadNewerPlayerAcquisitionCheckpoint(JsonElement root, IndustryCampaignData industry)
    {
        string path = B10AcquisitionCheckpointFor(root);
        if (path == null || !Godot.FileAccess.FileExists(path)) return null;
        JsonDocument doc = null;
        try {
            doc = SaveFileIO.Read(path);
            _ = SaveFileIO.LoadRoot(doc.RootElement, out _, out var latest);
            if (AcquisitionCheckpointRank(latest.Acquisition) > AcquisitionCheckpointRank(industry.Acquisition)) {
                var result = doc;
                doc = null;
                return result;
            }
        } catch (Exception error) {
            GD.PushWarning($"[F26] Ignoring acquisition checkpoint {path}: {error.Message}");
        } finally { doc?.Dispose(); }
        return null;
    }

    private bool AcquisitionCompanyNameAvailable(string name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 60 &&
        !name.Any(char.IsControl) && Industry.CompanyRegister.Find(IndustryReplay.StudioKey(name)) < 0 &&
        !_competitor.Studios.Any(studio => IndustryReplay.StudioKey(studio.Name) == IndustryReplay.StudioKey(name));

    internal FixF26RestartPreview PreviewAcquisitionRestart(string name, string region, EmpireKind business, decimal? investment = null)
    {
        var settlement = Acquisition.Pending;
        if (settlement == null) return null;
        decimal amount = investment ?? settlement.FounderNet;
        string blocked = null;
        if (!AcquisitionCompanyNameAvailable(name?.Trim()) ||
            !EconomicRegionCatalog.IsActive(region) || !Enum.IsDefined(business) || amount < 0 || amount > settlement.FounderNet || decimal.Round(amount, 2) != amount)
            blocked = AcquisitionText("founding");
        else if (GameMonth < settlement.RestrictedUntil && settlement.RestrictedBusiness.Contains(business) || AcquisitionNonCompete(business)) blocked = AcquisitionText("noncompete");
        return new(settlement, settlement.FounderNet, amount, Acquisition.PersonalCash + settlement.FounderNet - amount, region, business, blocked);
    }

    internal string RestartAfterPlayerAcquisition(int offerId, string name, string region, EmpireKind business, decimal? investment = null)
    {
        var quote = PreviewAcquisitionRestart(name, region, business, investment);
        if (quote?.Settlement.OfferId != offerId) return AcquisitionText("unavailable");
        if (quote.Unavailable != null) return quote.Unavailable;
        string error = CommitPlayerAcquisitionChange(() => FoundAcquisitionSuccessor(name.Trim(), quote));
        if (error == null && IsInsideTree() && !IndustryHeadless) {
            ClearHUD();
            Callable.From(BuildHUD).CallDeferred();
        }
        return error;
    }

    internal FixF26Settlement PendingPlayerAcquisition => Acquisition.Pending;

    private void ShowClosedAcquisitionNotice()
    {
        if (!HasIndustryCampaign || !Acquisition.Ended || Acquisition.History.LastOrDefault() is not { } sale) return;
        ShowCareerStopNotice(Loc.Tr("fix.f26.acquired"), $"{sale.Seller} → {sale.Buyer}", "AcquisitionReceipt");
    }
    private bool AcquisitionNonCompete(EmpireKind business) => Acquisition.History.Any(sale =>
        sale.RestrictedUntil > GameMonth && sale.RestrictedBusiness.Contains(business));

    internal string AcquisitionBusinessBlockReason(EmpireKind business) =>
        AcquisitionCareerStopped ? AcquisitionText("unavailable") : AcquisitionNonCompete(business) ? AcquisitionText("noncompete") : null;
}
