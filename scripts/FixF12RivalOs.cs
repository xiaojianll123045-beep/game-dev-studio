using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static double RivalOsCapacity(TalentApplicant[] roster) => (double)(roster.Sum(person =>
        (decimal)TalentProgression.EffectivePersonMonths(person.Rank, person.Ability, 1, 1)) *
        LanguageResearchNumbers.Coordination(roster.Length) / 12m);

    private static OsArchitecture RivalCustomOsArchitecture(OsHardwareTarget target)
    {
        var preferred = target.Kind switch
        {
            OsHardwareKind.ServerWorkstation => OsArchitecture.TimeSharing,
            OsHardwareKind.Embedded => OsArchitecture.Monitor,
            OsHardwareKind.HomeComputer => OsArchitecture.Cooperative,
            _ => OsArchitecture.Preemptive
        };
        return FixF12OsRules.HardwareShortfall(preferred, false, target) == 0 ? preferred : OsArchitecture.Monitor;
    }

    private static OsLicensePolicy RivalHistoricalOsLicensePolicy(TechHistorySystem system) =>
        Enum.TryParse<OsLicensePolicy>(system?.DefaultLicensePolicy, ignoreCase: true, out var policy) && Enum.IsDefined(policy)
            ? policy : OsLicensePolicy.FirstPartyPreinstall;

    private static bool RivalProfessionalOsVendor(CompetitorLegalCompany company, IndustryRivalFirm firm) =>
        (company?.Asset ?? firm?.Asset) is "os" or "software" or "compiler" ||
        company != null &&
        company.Divisions.Any(division => division.Staff > 0 && (division.Kind is EmpireKind.OS or EmpireKind.Software)) &&
        !company.Divisions.Any(division => division.Staff > 0 && division.Kind == EmpireKind.Hardware);

    private OsLicensePolicy RivalCustomOsLicensePolicy(AIStudio studio, IndustryRivalFirm firm, OsHardwareTarget target)
    {
        var company = PopulationCompany(studio.Name);
        bool professional = RivalProfessionalOsVendor(company, firm);
        var mainDevice = firm?.ShippedModels.Where(pair => pair.Value.TotalShipped > 0)
            .Select(pair => (Board: RivalModelBlueprint(firm, pair.Key), Units: pair.Value.TotalShipped, Quarter: pair.Key))
            .GroupBy(model => model.Board.Form == IndustryDevice.Handheld ? IndustryDevice.Home : model.Board.Form)
            .OrderByDescending(group => group.Sum(model => (double)model.Units))
            .ThenByDescending(group => group.Max(model => model.Quarter))
            .FirstOrDefault()?.OrderByDescending(model => model.Quarter).First().Board;
        if (mainDevice == null && firm != null && !professional && PopulationDeviceMaker(firm))
            mainDevice = RivalModelBlueprint(firm, firm.ModelQuarter);

        var species = firm != null ? RivalSpecies(firm) : BoardFor(CompetitorCompanyId(studio.Name))?.Species;
        bool integrated = mainDevice?.FirmwareLock == true || firm?.EntrantKey == 3;
        if ((mainDevice?.Form is IndustryDevice.Home or IndustryDevice.Handheld) ||
            mainDevice == null && (target.Kind is OsHardwareKind.Console or OsHardwareKind.Handheld))
        {
            bool cooperates = !integrated && (professional || species == CompetitorSpecies.IDM_SILICON_TITAN) &&
                RivalDraw(MarketRivals.Seed, 0, studio.Name + "/console-os-oem", 100) < 5 &&
                AcceptsCommercialAlliance(CompetitorCompanyId(studio.Name), GameMonth, "oem");
            return cooperates ? OsLicensePolicy.OemLicense : OsLicensePolicy.FirstPartyPreinstall;
        }
        if (integrated) return OsLicensePolicy.FirstPartyPreinstall;
        if (professional) return OsLicensePolicy.OemLicense;
        if (species == CompetitorSpecies.FAST_FOLLOWER_CLONER) return OsLicensePolicy.OpenSource;
        return OsLicensePolicy.OemLicense;
    }

    private void ApplyRivalOsLaunchOffer(string companyId, AIStudio studio, IndustryRivalFirm firm,
        OsProduct product, OsDevelopmentProject release)
    {
        var target = release.Targets.FirstOrDefault();
        if (product.LatestVersion == null || target == null) return;
        if (release.HistoricalId is { } historicalId)
        {
            var policy = RivalHistoricalOsLicensePolicy(TechHistoryCatalog.Current.FindSystem(historicalId));
            if (product.License.Policy == OsLicensePolicy.FirstPartyPreinstall && policy != product.License.Policy &&
                product.Versions.All(version => version.CommercialOffer == null))
                product.License = FixF12RivalOsPrices.LaunchLicense(policy, target.Kind);
        }
        else if (product.Id.StartsWith("ai-os/", StringComparison.Ordinal) &&
            product.License.Policy == OsLicensePolicy.Retail && release.License.Policy == OsLicensePolicy.Retail)
        {
            // Older AI releases launched with a generic retail policy and added every paid channel.
            var balance = FixF12OsRules.Balance;
            var legacy = new FixF12OsOffer(true, balance.LaunchOemFee, release.License.UnitFee, null, balance.LaunchEnterpriseFee);
            if (product.Versions.All(version => version.CommercialOffer == null || version.CommercialOffer == legacy))
            {
                var policy = RivalCustomOsLicensePolicy(studio, firm, target);
                var license = FixF12RivalOsPrices.LaunchLicense(policy, target.Kind);
                var offer = FixF12RivalOsPrices.LaunchOffer(license, target.Kind);
                product.License = license;
                foreach (var version in product.Versions.Where(version => version.CommercialOffer == legacy))
                    OsProjects.SetCommercialOffer(companyId, product.Id, version.Major, offer, version.AcceptsNewLicenses);
            }
        }
        if (product.LatestVersion is { CommercialOffer: null, SupportEndedMonth: null } latest)
            OsProjects.SetCommercialOffer(companyId, product.Id, latest.Major,
                FixF12RivalOsPrices.LaunchOffer(product.License, target.Kind), latest.AcceptsNewLicenses);
    }

    private readonly record struct RivalNativeOsReturn(decimal Benefit, decimal WorkingCapital);

    private bool RivalOsOemObligationsVerified(AIStudio studio, int throughMonth)
    {
        string owner = RivalTechCompany(studio.Name);
        string recipient = PressureRecipient(owner, PressureProductKind.System);
        string legal = MarketOwner(studio.Name);
        bool Buyer(string id) => id == owner || id == recipient || id == legal || id == studio.Name;
        const PressureLicenseTerms cashTerms = PressureLicenseTerms.Upfront | PressureLicenseTerms.MinimumGuarantee;
        // The ordinary per-unit agreement needs no additional projection. Any possible separate
        // cash obligation needs a two-scenario account reconciliation before it can be valued.
        return !Industry.F24LicenseAccounts.Any(a => a.Product.Kind == PressureProductKind.System && Buyer(a.Buyer) &&
                (a.Arrears > 0 || a.Guarantee > 0 || a.Upfront > 0 && a.InvoiceMonth < 0)) &&
            !Pressure.Restrictions.Any(r => r.Product.Kind == PressureProductKind.System && Buyer(r.TargetId) &&
                (r.Measure.Terms & cashTerms) != 0 && r.EffectiveMonth <= throughMonth &&
                (r.EndMonth == null || r.EndMonth > GameMonth || PressureState.B09TermMonths(r.Measure) > 0));
    }

    private bool RivalOsPlacementHasUnpricedCatalog(IndustryRivalFirm firm, IndustryHardwareProduct model,
        OsProduct product, int major, string hardware, string region)
    {
        var board = model.Blueprint;
        var runtime = new GameDeviceCohort(hardware, product.Id, major, 1, GameMonth);
        var games = HardwareCatalogGames(model, firm, null).ToArray();
        var platform = DevicePlatform(board.Form);
        var native = DistributionLineup(model, firm, platform, region, GameMonth, games).ToArray();
        if (ScoreRegionalCatalog(native.Concat(RegionalOsGames(games, runtime, platform, region, GameMonth))) >
            ScoreRegionalCatalog(native)) return true;
        if (board.Form is not (IndustryDevice.Home or IndustryDevice.Handheld or IndustryDevice.Desktop or IndustryDevice.Touch) && !board.Workstation)
            return false;
        return RegionalOsSoftware(SoftwareMarketCatalog(), runtime, MarketForm(board.Form), region, GameMonth,
            RivalBoardQuote(firm, board, model).Performance, HardwareEngineeringStack.MemoryMb(board)).Any();
    }

    // Use consecutive settled flagship sales and live OEM rights on the same board.
    private RivalNativeOsReturn? QuoteRivalNativeOsReturn(IndustryRivalFirm firm, AIStudio studio, IndustryHardwareProduct model,
        OsHardwareTarget target, OsArchitecture architecture, int firstSavingMonth, OsSystemDesign design = null)
    {
        var book = firm.Manufacturing;
        var vouchers = studio.CashCompany?.CashBook?.Vouchers;
        if (vouchers == null || !RivalOsOemObligationsVerified(studio, firstSavingMonth + FixF12OsRules.Balance.RivalFundingMonths - 1))
            return null;
        if (model is not { Retired: false, Runout: false, RespinDue: <= 0 } || !string.IsNullOrEmpty(model.ClearanceError) ||
            model.F13Service.Incident != null || model.Blueprint.Preload != null || target == null ||
            (design != null ? !design.SupportsHardware(target) :
                FixF12OsRules.HardwareShortfall(architecture, false, target) != 0)) return null;
        int capacity = ReadCompetitorProductionCapacity(firm, studio);
        double unitCost = RivalProductionInvoice(firm, model.Blueprint);
        if (capacity <= 0 || !double.IsFinite(unitCost) || unitCost <= 0 || unitCost >= (double)decimal.MaxValue / int.MaxValue) return null;
        var months = book.RecentRetail.Where(row => row.Month > GameMonth - 3 && row.Month <= GameMonth)
            .OrderByDescending(row => row.Month).ToArray();
        if (months.Length != 3 || months[0].Month != months[2].Month + 2) return null;
        var actual = months.Select(row => row.Products.Find(receipt => receipt.Model == model.Id)).ToArray();
        if (actual.Any(row => row == null || row.Units <= row.CutUnits || row.Gross <= row.Basis)) return null;

        string owner = RivalTechCompany(studio.Name);
        string hardware = target.Id;
        var installments = HardwareDevelopment.HardwareSystemSales.Where(sale => sale.HardwareId == hardware && sale.HardwareOwner == owner &&
            sale.Month >= months[2].Month && sale.Month <= months[0].Month).ToLookup(sale => sale.Region, StringComparer.Ordinal);
        // Evaluate every current placement before cap allocation, including regions with no
        // remaining capacity. A catalog loss in any region can invalidate total savings.
        foreach (string region in RegionalMarket.Regions) {
            var market = new PressureMarketKey(region, MarketForm(model.Blueprint.Form).ToString(), "system");
            if (F24ShipmentPreload(owner, hardware, market, null) is not { } existing) continue;
            if (existing.HardwareTargetId != hardware || OsProjects.FindProduct(existing.SystemId) is not { } incumbent ||
                RivalOsPlacementHasUnpricedCatalog(firm, model, incumbent, existing.MajorVersion, hardware, region)) return null;
        }
        // Positive hardware uplift needs verified item compatibility and SKU-level spare supply
        // and unpaid-order evidence across the comparison window. This ledger quotes OEM only.
        decimal savings = 0;
        int remaining = Math.Min(capacity, actual.Min(row => row.Units - row.CutUnits));
        int volume = 0;
        foreach (var region in installments.OrderBy(group => group.Key, StringComparer.Ordinal)) {
            var market = new PressureMarketKey(region.Key, MarketForm(model.Blueprint.Form).ToString(), "system");
            var preload = F24ShipmentPreload(owner, hardware, market, null);
            if (preload?.Channel != OsDistributionChannel.Oem || preload.HardwareTargetId != hardware ||
                OsProjects.FindProduct(preload.SystemId) is not { } product ||
                QuoteOsChannel(product, preload.MajorVersion, hardware, owner, preload.Channel, market, GameMonth, model.Blueprint) is not { Contract: not null } quote ||
                quote.Supplier == owner || quote.Supplier == CompetitorAI.IndustryStudioId(studio) ||
                RivalShipmentPreloadInvoice(target, product, quote, preload.Channel, market, studio.Wallet.Available,
                    firm.Price * (1 - CompetitorConfig.Value.SafeMargin) - unitCost) is not decimal invoice || invoice <= 0) continue;
            var contract = quote.Contract;
            if (OsProjects.OemAgreements.Any(other => other != contract && other.BuyerId == owner &&
                other.HardwareId == hardware && other.EndMonth > months[2].Month && other.StartMonth <= months[0].Month &&
                (other.MarketKey == null || other.MarketKey == OsOemMarketKey(market)))) continue;
            int finalMonth = Math.Min(contract.EndMonth, VersionEnd(product, preload.MajorVersion));
            int savingMonths = Math.Clamp(finalMonth - firstSavingMonth, 0, FixF12OsRules.Balance.RivalFundingMonths);
            if (savingMonths == 0 || contract.StartMonth > months[2].Month) continue;
            string source = hardware + "/" + region.Key + "/retail";
            int units = remaining;
            foreach (var month in months) {
                long installed = region.Where(sale => sale.Month == month.Month &&
                    sale.InstallAt(sale.Month) is { } install && install.SystemId == preload.SystemId && install.MajorVersion == preload.MajorVersion)
                    .Sum(sale => sale.Units);
                decimal paid = vouchers.Where(v => v.Month == month.Month && v.Kind == StudioCashKind.Royalty &&
                    v.Source == source && v.ExactAmount < 0).Sum(v => -v.ExactAmount.Value);
                units = (int)Math.Min(units, Math.Min(installed, decimal.Floor(paid / invoice)));
            }
            savings += units * invoice * savingMonths;
            volume += units;
            remaining -= units;
            if (remaining == 0) break;
        }
        return savings > 0 ? new(savings, volume * (decimal)unitCost) : null;

        static int VersionEnd(OsProduct product, int major) => product.FindVersion(major) is { } version
            ? Math.Min(version.SupportEndedMonth ?? int.MaxValue, version.ScheduledSupportEndMonth ?? int.MaxValue) : 0;
    }

    private readonly record struct RivalNativeOsInvestment(decimal Work, decimal ReserveBeyondWork, double Opportunity,
        IReadOnlyDictionary<long, FundedSystemsQuote> Hire, decimal NetReturn, decimal Funding);

    private static bool RivalOsInvestmentCoversCost(RivalNativeOsReturn trade, decimal projectCost, decimal cash) =>
        trade.Benefit > projectCost && cash >= projectCost + trade.WorkingCapital;

    private static bool PreferRivalRetailOs(bool preinstallViable, RivalNativeOsInvestment preinstall,
        bool retailViable, RivalNativeOsInvestment retail) => retailViable && (!preinstallViable ||
            retail.NetReturn > preinstall.NetReturn || retail.NetReturn == preinstall.NetReturn && retail.Funding < preinstall.Funding);

    private bool TryQuoteRivalNativeOsInvestment(AIStudio studio, IndustryRivalFirm firm, IndustryHardwareProduct model,
        OsProjectProposal proposal, int year, decimal cash, out RivalNativeOsInvestment investment)
    {
        investment = default;
        if (!WorkforceEmployer(studio) || cash <= 0 ||
            !(proposal.Design == null ? OsProjects.TryQuoteRelease(CompetitorAI.IndustryStudioId(studio), proposal, year, out var project) :
                TryQuoteOsProject(CompetitorAI.IndustryStudioId(studio), proposal, out project))) return false;
        decimal work = (decimal)project.RequiredPersonYears * 12m;
        var roster = RivalResearchRoster(studio, TalentMarketDomain.Systems).Where(person => F19Work(person).Course == null).ToArray();
        decimal capacity = F19RivalTeamWork(RivalProductKind.OperatingSystem, roster, null);
        if (proposal.Design != null && roster.Length > 0)
        {
            double upkeep = RivalOsMaintenanceWork(OsProjects.Products.Where(product => product.CompanyId == project.CompanyId), GameMonth + 1);
            double maintenanceCapacity = RivalOsCapacity(roster);
            double availableShare = upkeep == 0 ? 1 : maintenanceCapacity > 0 ? Math.Max(0, 1 - upkeep / maintenanceCapacity) : 0;
            if (capacity > 0 && availableShare <= 0) return false;
            capacity *= LanguageResearchNumbers.Coordination(roster.Length) * (decimal)availableShare;
        }
        int supportMonths = FixF12OsRules.Balance.RivalFundingMonths;
        decimal supportWork = (decimal)OsProjectState.DefaultPlayerMaintenance(project.RequiredPersonYears,
            proposal.CostPerPersonYear).MonthlyPersonYears * supportMonths * 12m;
        if (capacity > 0 && (work + supportWork) * (decimal)proposal.CostPerPersonYear / 12m > cash) return false;
        bool recruiting = capacity <= 0;
        string region = StudioOfficeRegion(studio) ?? HomeRegion;
        RivalNativeOsReturn? Quote(int buildMonths, bool hiring) {
            int firstSale = GameMonth + buildMonths + (hiring ? 2 : 1);
            return proposal.License.Policy == OsLicensePolicy.Retail
                ? QuoteRivalFirstOsRetail(studio, proposal, firstSale)
                : QuoteRivalNativeOsReturn(firm, studio, model, proposal.TargetHardware, proposal.Architecture, firstSale, proposal.Design);
        }
        if (!recruiting) {
            int buildMonths = (int)Math.Ceiling(work / capacity);
            if (Quote(buildMonths, false) is not { } trade) return false;
            decimal reserveBeyondWork = trade.WorkingCapital + supportWork * (decimal)proposal.CostPerPersonYear / 12m;
            decimal yearCost = (decimal)proposal.CostPerPersonYear;
            decimal total = reserveBeyondWork + Math.Max(work * yearCost / 12m,
                buildMonths * roster.Sum(person => (decimal)person.Salary +
                    (decimal)F19SocialInsurance(person.Salary, StudioOfficeRegion(studio) ?? HomeRegion, GameMonth)));
            reserveBeyondWork = total - work * yearCost / 12m;
            decimal projectCost = total - trade.WorkingCapital;
            if (!RivalOsInvestmentCoversCost(trade, projectCost, cash)) return false;
            investment = new(work, reserveBeyondWork, (double)(trade.Benefit / Math.Max(1m, projectCost)), null,
                trade.Benefit - projectCost, total);
            return true;
        }

        var preview = new TalentVacancy(0, studio.Name, TalentMarketDomain.Systems, 0, TalentProgression.MaximumRank,
            1, int.MaxValue, 100, GameMonth - TalentMarket.OfferMonths, false, true);
        var hires = new Dictionary<long, FundedSystemsQuote>();
        double opportunity = 0;
        decimal bestNet = 0m, bestFunding = 0m;
        var quotes = new Dictionary<int, RivalNativeOsReturn?>();
        foreach (var applicant in Recruitment.Matches(preview, GameMonth)) {
            decimal output = F19RivalTeamWork(RivalProductKind.OperatingSystem, [applicant], null);
            if (output <= 0) continue;
            int buildMonths = (int)Math.Ceiling(work / output);
            if (!quotes.TryGetValue(buildMonths, out var quote)) quotes.Add(buildMonths, quote = Quote(buildMonths, true));
            if (quote is not { } trade) continue;
            const int fees = TalentMarket.PostingFee + TalentMarket.OfferFee;
            int payrollMonths = Math.Max(3, buildMonths + supportMonths);
            var office = QuoteStudioHiringOffices(studio, 1);
            decimal budget = Math.Min(cash - trade.WorkingCapital, trade.Benefit);
            decimal AdditionalCost(int salary) {
                float pay = studio.QuotedSalary(salary, IndustryDepartment.Research);
                decimal baseCost = (work + supportWork) * LanguageResearchNumbers.PersonMonthCost(salary);
                return fees + office.MoveCost + payrollMonths * office.Rent + Math.Max(baseCost,
                    payrollMonths * ((decimal)pay + (decimal)F19SocialInsurance(pay, region, GameMonth)));
            }
            int low = 0, high = (int)Math.Min(int.MaxValue, Math.Max(0m, budget / payrollMonths));
            while (low < high) {
                int middle = low + (int)(((long)high - low + 1) / 2);
                if (RivalOsInvestmentCoversCost(trade, AdditionalCost(middle), cash)) low = middle;
                else high = middle - 1;
            }
            if (low == 0) continue;
            int attraction = Math.Min(100, MarketAttraction(TalentMarketDomain.Systems, low, studio) + 20);
            var vacancy = preview with { WageCap = low, Attraction = attraction };
            int marketWage = MarketWage(applicant, region);
            int expectedWage = Math.Max(marketWage, Recruitment.QuoteOffer(vacancy, applicant, marketWage));
            if (attraction < 30 + 10 * (applicant.Rank / 3) || expectedWage > low) continue;
            // The receiver independently covers the first three months, including the office move and fees.
            // Keep the uncovered remainder in the project reserve at the ceiling offered to the market.
            float quotedPay = studio.QuotedSalary(low, IndustryDepartment.Research);
            decimal firstThree = fees + office.MoveCost + 3 * (office.Rent + (decimal)quotedPay +
                (decimal)F19SocialInsurance(quotedPay, region, GameMonth));
            decimal reserve = trade.WorkingCapital + Math.Max(0m, AdditionalCost(low) - firstThree);
            if (!CanFundSystemsOffer(studio, low, reserve, fees)) continue;
            hires.Add(applicant.Id, new(low, reserve, GameMonth + buildMonths + 2));
            decimal quotedCost = AdditionalCost(expectedWage);
            decimal net = trade.Benefit - quotedCost;
            decimal funding = AdditionalCost(low) + trade.WorkingCapital;
            if (net > bestNet || net == bestNet && funding < bestFunding) {
                bestNet = net;
                bestFunding = funding;
                opportunity = (double)(trade.Benefit / Math.Max(1m, quotedCost));
            }
        }
        if (hires.Count == 0) return false;
        investment = new(work, 0m, opportunity, hires, bestNet, bestFunding);
        return true;
    }

    private void PreferReleasedRivalNativeImage(IndustryRivalFirm firm, AIStudio studio, OsProduct product, OsDevelopmentProject release)
    {
        if (firm?.Manufacturing?.Models.Find(model => model.Id == firm.ModelQuarter + 1 && !model.Retired && !model.Runout) is not { } board ||
            board.Blueprint.Preload != null || release.HistoricalId != null || product.LatestVersion is not { } version) return;
        string hardware = RivalRegionalModel(firm, board), owner = RivalTechCompany(studio.Name);
        var target = OsTargetFromBlueprint(hardware, board.Blueprint);
        if (!product.CanMeetHardwareRequirements(target, version.Major)) return;
        // Refresh will select the native zero-fee quote after the current paid OEM bundle is released.
        Industry.F24RegionalPreloads.RemoveAll(row => row.Owner == owner && row.Hardware == hardware &&
            row.Preload.Channel == OsDistributionChannel.Oem &&
            QuoteOsChannel(product, version.Major, hardware, owner, OsDistributionChannel.FirstPartyPreinstall,
                row.Market, GameMonth, board.Blueprint) is { UnitFee: 0 });
    }

    private void PlanRivalOsLifecycle(string companyId, AIStudio studio, decimal budget, HashSet<TalentMarketDomain> hiring)
    {
        var firm = FindRivalFirm(studio.Name);
        var released = OsProjects.Products.Where(product => product.CompanyId == companyId)
            .Select(product => (Product: product, Release: OsProjects.ReleaseProject(product)))
            .Where(entry => entry.Release != null).ToArray();
        foreach (var (product, release) in released) {
            ApplyRivalOsLaunchOffer(companyId, studio, firm, product, release);
            PreferReleasedRivalNativeImage(firm, studio, product, release);
        }
        if (firm != null) PlanRivalHardwarePreloads(firm, studio);
        if (released.Length == 0) return;

        var balance = FixF12OsRules.Balance;
        foreach (var (product, release) in released)
        {
            if (release.HistoricalId == null) PlanRivalOsStores(product);
            var version = product.LatestVersion;
            if (version == null || version.SupportEndedMonth.HasValue || version.ScheduledSupportEndMonth.HasValue) continue;
            foreach (var older in product.Versions.Where(older => older != version && !older.SupportEndedMonth.HasValue &&
                !older.ScheduledSupportEndMonth.HasValue && GameMonth - version.ReleasedMonth >= balance.RivalFundingMonths &&
                !OsProjects.FollowUps.Any(work => work.ProductId == product.Id && work.BaseMajorVersion == older.Major)))
                OsProjects.ScheduleSupportEnd(companyId, product.Id, older.Major, GameMonth, GameMonth + balance.RivalFundingMonths);
        }

        var portfolio = released.Select(entry => entry.Product);
        var roster = RivalResearchRoster(studio, TalentMarketDomain.Systems).Where(p => p.F19Work?.Course == null).ToArray();
        double ongoing = RivalOsMaintenanceWork(portfolio, GameMonth + 1);
        if (ongoing <= RivalOsCapacity(roster) || hiring.Contains(TalentMarketDomain.Systems)) return;

        decimal reserve = RivalOsSupportReserve(portfolio, GameMonth, balance.RivalFundingMonths);
        const int fees = TalentMarket.PostingFee + TalentMarket.OfferFee;
        var office = QuoteStudioHiringOffices(studio, 1);
        decimal hiringCash = budget - reserve - fees - office.MoveCost - 3m * office.Rent;
        int low = 0, high = (int)Math.Clamp(hiringCash / 3m, 0m, int.MaxValue);
        while (low < high)
        {
            int mid = low + (int)(((long)high - low + 1) / 2);
            if (CanFundSystemsOffer(studio, mid, reserve, fees)) low = mid;
            else high = mid - 1;
        }
        if (low > 0 && hiring.Add(TalentMarketDomain.Systems)) QueueFundedRivalSystemsRecruitment(studio, low, reserve);
    }
}
