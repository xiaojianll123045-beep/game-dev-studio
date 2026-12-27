#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class JointCareer
{
    private async Task Probepipelinedeadlock()
    {
        await Open("pipelinedeadlock");
        Log("pipelinedeadlock", game.RunRivalPipelineDeadlockRegression());
        await Open("rival-platform-supply");
        Log("rival-platform-supply", game.RunRivalPlatformSupplyRegression());
        await Open("rival-native-os-investment");
        Log("rival-native-os-investment", game.RunRivalNativeOsInvestmentRegression());
        await Open("rival-oem-cutover-common");
        await Step(1);
        game.StageQaNativeOemCutover();
        string cutoverHash = State();
        string cutoverSlot = Checkpoint("native-oem-cutover-common");
        await Open("rival-oem-cutover-retained", cutoverSlot, 1);
        State(cutoverHash);
        var retained = game.RunQaNativeOemCutover(false);
        await Open("rival-oem-cutover-published", cutoverSlot, 1);
        State(cutoverHash);
        var published = game.RunQaNativeOemCutover(true);
        var differences = retained.Zip(published).Select(pair => new {
            pair.First.Month, comparable = pair.First.Shipped == pair.Second.Shipped,
            avoided = pair.First.OemDebit + pair.First.ResidualPaid - pair.Second.OemDebit - pair.Second.ResidualPaid
        }).ToArray();
        int? releaseMonth = published.FirstOrDefault(row => row.ReleaseMonth.HasValue)?.ReleaseMonth;
        int? firstSavingMonth = differences.FirstOrDefault(row => row.comparable && row.avoided > 0)?.Month;
        Log("native-os-oem-cutover", new { releaseMonth, firstSavingMonth, retained, published, differences,
            controlledSupply = true, controlledResearchAllocation = true, positiveResidualExercised = false });
        Check(releaseMonth.HasValue && firstSavingMonth == releaseMonth + 1 && differences.All(row => row.comparable) &&
            published.All(row => row.Month <= releaseMonth ? row.NativeUnits == 0 : row.NativeUnits == row.Shipped) &&
            retained.All(row => row.ExternalUnits == row.Shipped && row.ProjectSpend == 0) &&
            published.Sum(row => row.ProjectSpend) > 0 && differences.Where(row => row.Month >= firstSavingMonth).All(row => row.avoided > 0),
            "OEM cutover did not produce a first realized saving after formal publication on the same shipment base");
        await Open("rival-first-os-retail");
        Log("rival-first-os-retail", game.RunRivalFirstOsRetailRegression());
        await Open("rival-cut-system-retail");
        Log("rival-cut-system-retail", game.RunRivalCutSystemRetailRegression());
        await Open("os-stock-48");
        var small = game.RunBareOsStockCase(48);
        await Open("os-stock-24-plus-24");
        var smallSplit = game.RunBareOsStockCase(24, 24);
        Check(small == smallSplit && small.Demand == 1 && small.Order is > 0 and < 1 && small.Installed == 0 &&
            small.ForecastDemand == 1 && small.ForecastOrder is > 0 and < 1,
            "48 equivalent bare devices and 24+24 must have equal modeled demand, fractional order and zero installs");
        await Open("os-stock-large");
        var large = game.RunBareOsStockCase(100_000);
        await Open("os-stock-large-split");
        var largeSplit = game.RunBareOsStockCase(1, 99_999);
        Check(large == largeSplit && large.Installed > 1 && large.Vouchers == 1 && large.Royalty > 0 && large.Forecast > 0,
            "large equivalent stock must have equal forecast, demand, order, installed units and original seller voucher");
        Log("os-equivalent-bare-stock", new { small, smallSplit, large, largeSplit });
        await Open("os-stock-enterprise-only");
        var business = game.RunBareOsStockCase(false, true, 10_000, 7_990_000);
        await Open("os-stock-mixed");
        var mixed = game.RunBareOsStockCase(true, true, 10_000, 7_990_000);
        Log("os-bare-stock-enterprise-reserve", new { business, mixed });
        Check(business.Demand == 0 && business.Installed == 0 && mixed.Installed >= 10_000 &&
            business.FirstEnterpriseCapacity >= FixF12OsRules.Balance.EnterpriseMinimumSeats && business.FirstEnterpriseInstalled > 0 &&
            mixed.FirstBareAfterPersonal == business.FirstEnterpriseCapacity &&
            business.BusinessDemand == mixed.BusinessDemand && business.FirstEnterpriseCapacity == mixed.FirstEnterpriseCapacity &&
            business.FirstEnterpriseInstalled == mixed.FirstEnterpriseInstalled && business.BusinessInstalled == mixed.BusinessInstalled &&
            business.BusinessRoyalty == mixed.BusinessRoyalty,
            $"personal backfill consumed or bypassed the nonzero enterprise reservation: control={business}, mixed={mixed}");
        await Open("studio-action-control");
        await Step(1);
        var (companyId, tech) = game.StageStudioActionRegression();
        const int due = 2;
        string before = State();
        string slot = Checkpoint("studio-action-pending");
        game.KernelAfterFinanceProbe = game.SettleQaNativeShipment;
        await Step(due);
        game.KernelAfterFinanceProbe = null;
        Check(game.QaNativeShipmentCount() == 1, "native shipment did not settle");
        var direct = game.ReadStudioActionRegression(companyId, tech, due);
        await Step(due + 1);
        Check(game.ReadStudioActionRegression(companyId, tech, due, allowContinuedResearch: true).Serial == direct.Serial,
            "next close duplicated or replaced the scheduled title");

        await Open("studio-action-reload", slot, due - 1);
        Check(game.HasStudioActionRegression(companyId, due), "load removed a next-close action");
        game.KernelAfterFinanceProbe = game.SettleQaNativeShipment;
        await Step(due);
        game.KernelAfterFinanceProbe = null;
        Check(game.QaNativeShipmentCount() == 1 && game.ReadStudioActionRegression(companyId, tech, due) == direct,
            "reload changed the action or native shipment result");

        await Open("studio-action-rollback", slot, due - 1);
        State(before);
        var injected = new InvalidOperationException("QA fault after studio action execution");
        int hits = 0;
        game.KernelAfterFinanceProbe = () => {
            game.SettleQaNativeShipment();
            Check(game.QaNativeShipmentCount() == 1, "native receipt did not precede the injected fault");
            Check(game.ReadStudioActionRegression(companyId, tech, due) == direct, "action did not execute before the injected fault");
            hits++;
            throw injected;
        };
        try { game.StepIndustryMonth(); throw new InvalidOperationException("studio action fault did not propagate"); }
        catch (Exception e) when (ReferenceEquals(e, injected)) { }
        finally { game.KernelAfterFinanceProbe = null; }
        Clock(due - 1);
        State(before);
        Check(hits == 1 && game.QaNativeShipmentCount() == 0 && game.HasStudioActionRegression(companyId, due),
            "rollback did not restore the pending action and remove the native receipt");
        game.KernelAfterFinanceProbe = game.SettleQaNativeShipment;
        await Step(due);
        game.KernelAfterFinanceProbe = null;
        Check(game.QaNativeShipmentCount() == 1 && game.ReadStudioActionRegression(companyId, tech, due) == direct,
            "retry changed or duplicated the action or native receipt");

        await Open("studio-action-missed", slot, due - 1);
        game.MakeStudioActionRegressionOverdue(companyId, due);
        await Step(due);
        Check(game.StudioActionRegressionWasDiscarded(companyId, due), "overdue opening action was retained or replayed");
        Log("studio-action-lifecycle", new { direct.Serial, direct.ResearchMonth, direct.Attempts, rollbackHits = hits, overdueDiscarded = true });
        await ObserveNativeOsRenewal();
    }

    private async Task ObserveNativeOsRenewal()
    {
        await Open("rival-native-os-renewal");
        const int horizon = 24;
        var starts = new Dictionary<string, (int Start, int? Forecast)>();
        var firstRenewals = new HashSet<string>();
        var fundingForecasts = new Dictionary<string, int>(StringComparer.Ordinal);
        var signedHires = new Dictionary<(string Company, long Applicant), GameManager.NativeOsObservedHire>();
        bool sawNativeHire = false, sawNativeProject = false, sawRetailRelease = false;
        string checkpoint = null, checkpointHash = null;
        for (int month = 1; month <= horizon; month++)
        {
            string direct = await Step(month);
            if (month == 13) {
                await Open("rival-native-os-renewal-reload", checkpoint, month - 1);
                State(checkpointHash);
                await Step(month, direct);
            }
            string beforeObservation = game.IndustryWorldHash();
            var positions = game.ReplayStreams?.Positions.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray();
            var after = game.ReadNativeOsRenewalEvidence();
            Check(beforeObservation == game.IndustryWorldHash() && (positions == null
                ? game.ReplayStreams == null
                : game.ReplayStreams != null && positions.SequenceEqual(game.ReplayStreams.Positions.OrderBy(pair => pair.Key, StringComparer.Ordinal))),
                "native OS observation changed the world or a named random stream");
            foreach (var forecast in after.Forecasts)
                fundingForecasts.TryAdd(forecast.Company, forecast.ExpectedRelease);
            foreach (var hire in after.PendingFundedSystems) signedHires[(hire.Company, hire.Applicant)] = hire;
            foreach (var roster in after.SignedSystems)
                if (signedHires.TryGetValue((roster.Company, roster.Applicant), out var signed) && roster.ArrivedMonth >= signed.SignedMonth)
                    Log("native-os-signed-systems-arrival", new { signed, roster.ArrivedMonth, observedSalary = roster.Salary,
                        activeRetailProjects = after.Projects.Where(p => p.Company == roster.IndustryCompany).Select(p => p.Id).ToArray() });
            foreach (var project in after.Projects)
            {
                if (starts.ContainsKey(project.Id)) continue;
                int? forecast = fundingForecasts.TryGetValue(project.Company, out int expected) ? expected : null;
                starts.Add(project.Id, (project.Start, forecast));
            }
            foreach (var release in after.Releases.Where(row => row.Month == month))
                if (starts.TryGetValue(release.Id, out var timing))
                    Log("native-os-release-timing", new { release.Id, timing.Start, timing.Forecast, actualRelease = month, actualMonths = month - timing.Start });
            foreach (var route in after.Routes.Where(row => row.RenewalPaid && row.HasRetailRelease))
            {
                string key = route.Company + "/" + route.Region;
                if (firstRenewals.Add(key))
                    Log("native-os-first-paid-renewal", new { route, after.Month });
            }
            sawNativeHire |= after.FundedHires > 0;
            sawNativeProject |= after.Projects.Length > 0;
            sawRetailRelease |= after.Releases.Length > 0;
            Log("native-os-renewal-evidence", after);
            if (month == 12) {
                checkpoint = Checkpoint("native-os-renewal-m12");
                checkpointHash = direct;
            }
        }
        string stop = firstRenewals.Count > 0 ? "paid renewal observed; exact competing expense boundary not established"
            : sawRetailRelease ? "released without an observed paid foreign renewal"
            : sawNativeProject ? "native project did not release retail within the observation window"
            : sawNativeHire ? "funded Systems hire did not lead to native retail construction within the observation window"
            : "no funded native Systems hire or native project observed";
        Log("native-os-renewal-result", new { horizon, sawNativeHire, sawNativeProject, sawRetailRelease, paidRenewals = firstRenewals.Count,
            pressureBoundaryExercised = false, stop });
    }
}

public partial class GameManager
{
    internal sealed record NativeOsObservedProject(string Id, string Company, int Start, decimal Done, decimal Work, decimal RemainingBudget);
    internal sealed record NativeOsObservedRelease(string Id, string Company, int Month, int Patch);
    internal sealed record NativeOsObservedForecast(string Company, int ExpectedRelease);
    internal sealed record NativeOsObservedRoute(string Company, string Region, bool Enabled, int? Entered, int? Attempted,
        int? PaidThrough, bool HasRetailRelease, bool RenewalPaid, int RenewalVouchers, int SalaryVouchers, decimal Cash);
    internal sealed record NativeOsObservedStock(string Company, string Board, string Region, bool Local, bool Reachable,
        long Units, long MaxEquivalentBatch, long DemandBeforeCompetition);
    internal sealed record NativeOsObservedHire(string Company, long Applicant, int Salary, int SignedMonth, int? ArrivedMonth);
    internal sealed record NativeOsObservedRoster(string Company, string IndustryCompany, long Applicant, int Salary, int ArrivedMonth);
    internal sealed record NativeOsRenewalEvidence(int Month, int BareBoards, long BareUnits, int FundedHires,
        NativeOsObservedProject[] Projects, NativeOsObservedRelease[] Releases, NativeOsObservedForecast[] Forecasts, NativeOsObservedRoute[] Routes, NativeOsObservedStock[] Stock, NativeOsObservedHire[] PendingFundedSystems,
        NativeOsObservedRoster[] SignedSystems);

    internal NativeOsRenewalEvidence ReadNativeOsRenewalEvidence()
    {
        var studios = RivalResearchStudios();
        var cohort = HardwareDevelopment.HardwareSystemSales.Where(row => row.Units > 0 && row.Month <= GameMonth &&
            row.HardwareId.StartsWith("rival/", StringComparison.Ordinal) && row.EnterpriseAgreementId == null &&
            row.InstallAt(GameMonth).SystemId == null).ToArray();
        bool Native(string id) => id.StartsWith("ai-retail-os/", StringComparison.Ordinal);
        var projects = _rivalProductResearch.Active.Where(row => Native(row.Id) && studios.ContainsKey(row.CompanyId))
            .Select(row => new NativeOsObservedProject(row.Id, row.CompanyId, row.StartedMonth, row.CompletedPersonMonths,
                row.RequiredPersonMonths, RemainingRivalResearchBudget(studios[row.CompanyId], row))).ToArray();
        var released = OsProjects.Products.Where(row => Native(row.Id) && row.License.Policy == OsLicensePolicy.Retail && row.LatestVersion != null)
            .Select(row => new NativeOsObservedRelease(row.Id, row.CompanyId, row.Versions.Min(v => v.ReleasedMonth), row.LatestVersion.Patch)).ToArray();
        var routes = new List<NativeOsObservedRoute>();
        var forecasts = new List<NativeOsObservedForecast>();
        var stock = new List<NativeOsObservedStock>();
        var roster = new List<NativeOsObservedRoster>();
        foreach (var (company, studio) in studios.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            int id = Industry.CompanyRegister.Find(IndustryReplay.StudioKey(studio.Name));
            string owner = id < 0 ? null : id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var contracts = studio.Payroll?.Contracts.Where(row => row.Count > 0).Select(row => row.Source).ToHashSet(StringComparer.Ordinal);
            if (_recruitment != null && contracts?.Count > 0)
                foreach (var person in _recruitment.Roster(studio.Name).Where(p => p.Domain == TalentMarketDomain.Systems &&
                    contracts.Contains(p.Contract ?? MarketContract(p.Id))))
                    if (person.Career?.History.LastOrDefault(job => job.Employer == studio.Name && job.Ended < 0) is { } tenure)
                        roster.Add(new(studio.Name, company, person.Id, person.Salary, tenure.Started));
            var book = studio.CashCompany?.CashBook?.Vouchers;
            var hasRelease = released.Any(row => row.Company == company);
            string home = StudioOfficeRegion(studio) ?? HomeRegion;
            foreach (var account in MarketLifecycle.Channels.Accounts.Where(row => row.OwnerId == owner &&
                row.Kind == MarketChannelKind.Software && row.RegionId != home))
            {
                int? paid = account.PaidThrough;
                bool renewed = paid == GameMonth && account.EnteredMonth < paid &&
                    released.Any(row => row.Company == company && row.Month < GameMonth);
                var rent = MarketChannelState.Quote(MarketChannelKind.Software, 1).Monthly;
                int renewalVouchers = book?.Count(v => v.Month == paid && v.Kind == StudioCashKind.Expense &&
                    v.Source == account.RegionId && v.ExactAmount == -rent) ?? 0;
                int salaryVouchers = book?.Count(v => v.Month == paid && v.Kind == StudioCashKind.Payroll && v.Source == "salary") ?? 0;
                if (renewed && book != null && renewalVouchers != 1)
                    throw new InvalidOperationException("native OS renewal does not match exactly one paid channel debit");
                routes.Add(new(company, account.RegionId, account.Enabled, account.EnteredMonth, account.LastAttemptMonth,
                    paid, hasRelease, renewed && renewalVouchers == 1, renewalVouchers, salaryVouchers, studio.Wallet.Available));
            }
            var ownStock = cohort.Where(row => row.HardwareOwner == RivalTechCompany(studio.Name)).ToArray();
            if (ownStock.Length == 0) continue;
            int earliest = GameMonth + 1;
            foreach (var area in ownStock.GroupBy(row => (row.HardwareId, row.Region)))
            {
                bool local = area.Key.Region == home;
                bool reachable = owner != null && Empire.Markets.ContainsKey(area.Key.Region) &&
                    MarketChannelOpen(owner, MarketChannelKind.Software, area.Key.Region, GameMonth, home);
                var groups = area.Select(row => (Row: row, Key: BareOsStock(row, earliest)))
                    .Where(entry => entry.Key.HasValue).GroupBy(entry => entry.Key.Value)
                    .Select(group => (group.Key, Units: group.Sum(entry => entry.Row.Units))).ToArray();
                long demand = reachable ? groups.Sum(group => OsPersonalStockDemand(group.Units, group.Units,
                    MarketDeviceLife.Retention(MarketForm(group.Key.Form), 0, earliest - group.Key.ShipmentMonth),
                    FixF12OsRules.Balance.PersonalShare)) : 0;
                stock.Add(new(company, area.Key.HardwareId, area.Key.Region, local, reachable, area.Sum(row => row.Units),
                    groups.Select(group => group.Units).DefaultIfEmpty().Max(), demand));
            }
            var active = _rivalProductResearch.Active.Where(row => row.CompanyId == company).ToArray();
            var cash = RivalResearchAvailableCash(studio) - active.Sum(row => RemainingRivalResearchBudget(studio, row));
            if (active.Any(row => row.DirectionId.StartsWith("os/custom/", StringComparison.Ordinal)) ||
                FindRivalFirm(studio.Name) is not { Manufacturing: { } factory } firm ||
                factory.Models.Find(row => row.Id == firm.ModelQuarter + 1) is not { } model) continue;
            var target = OsTargetFromBlueprint(RivalRegionalModel(firm, model), model.Blueprint);
            if (target == null) continue;
            var proposal = RivalOsProposal(studio, FormattableString.Invariant($"ai-retail-os/{company}/{GameMonth}"), null,
                target, RivalCustomOsArchitecture(target), studio.Name, OsLicensePolicy.Retail);
            if (QuoteRivalFirstOsRetail(studio, proposal, GameMonth + 1) == null) continue;
            if (TryQuoteRivalNativeOsInvestment(studio, firm, model, proposal, CalendarYearAt(GameMonth), cash, out var investment) &&
                investment.Hire is { Count: > 0 } quotes)
                forecasts.Add(new(company, quotes.Values.Min(row => row.FirstBenefitMonth) - 1));
        }
        return new(GameMonth, cohort.Select(row => row.HardwareId).Distinct(StringComparer.Ordinal).Count(), cohort.Sum(row => row.Units),
            _recruitment?.Pending.Count(row => row.ProjectReserve.HasValue) ?? 0, projects, released, forecasts.ToArray(), routes.ToArray(), stock.ToArray(),
            _recruitment?.Pending.Where(row => row.ProjectReserve.HasValue && row.Person.Domain == TalentMarketDomain.Systems)
                .Select(row => new NativeOsObservedHire(row.Company, row.Person.Id, row.Person.Salary, row.SignedMonth, null)).ToArray() ?? [], roster.ToArray());
    }

    internal sealed record BareOsStockCase(double Demand, double Order, long Installed, int Vouchers, decimal Royalty, decimal Forecast,
        long ForecastDemand, double ForecastOrder, double BusinessDemand, long FirstEnterpriseCapacity,
        long FirstEnterpriseInstalled, long BusinessInstalled, decimal BusinessRoyalty, long FirstBareAfterPersonal);

    internal BareOsStockCase RunBareOsStockCase(params long[] batches) => RunBareOsStockCase(true, false, batches);

    internal BareOsStockCase RunBareOsStockCase(bool personal, bool enterprise, params long[] batches)
    {
        const int month = 109, modelId = 39;
        const double fee = 20;
        GameMonth = month;
        var studio = FundPopulationStartup(EmpireKind.Hardware, null, "QA Equivalent Stock", 32, null, 12_000_000)
            ?? throw new InvalidOperationException("cannot admit stock fixture");
        AddRival(studio, "silicon", "hardware", modelId - 1, CalendarYearAt(month));
        var firm = FindRivalFirm(studio.Name);
        int stock = checked((int)batches.Sum());
        var model = new IndustryHardwareProduct { Id = modelId, Name = "QA Equivalent Board", ShippedUnits = stock,
            Blueprint = new() { Form = IndustryDevice.Home, Architecture = 1, Memory = 1, Price = 120 } };
        firm.Manufacturing = new();
        firm.Manufacturing.Models.Add(model);
        string boardId = RivalRegionalModel(firm, model), owner = RivalTechCompany(studio.Name);
        string region = StudioOfficeRegion(studio) ?? HomeRegion;
        string company = CompetitorAI.IndustryStudioId(studio);
        var target = OsTargetFromBlueprint(boardId, model.Blueprint);
        OpenRegionalHardwareMonth();
        GameMonth = month - 1;
        RecordRivalShipment(firm, modelId - 1, stock, stock, 0, 1);
        foreach (long units in batches)
            RecordHardwareSystemRetail(model, boardId, owner, region, "retail", checked((int)units), 1, 120);
        GameMonth = month;
        var rows = HardwareDevelopment.HardwareSystemSales;
        var bare = rows.Where(row => row.HardwareId == boardId && row.HardwareOwner == owner).ToArray();
        if (!bare.Select(row => row.Units).SequenceEqual(batches) || bare.Any(row => BareOsStock(row, month) == null))
            throw new InvalidOperationException("wrong bare stock fixture");
        if (GroupBareOsStock(Enumerable.Range(0, 2), new() { bare[0], bare[0] with { Month = month } }, month).Count != 0 ||
            GroupBareOsStock(Enumerable.Range(0, 2), new() { bare[0], bare[0] with { Month = month - 2 } }, month).Count != 0 ||
            GroupBareOsStock(Enumerable.Range(0, 2), new() { bare[0], bare[0] with { EnterpriseAgreementId = "qa-contract" } }, month).Count != 0 ||
            GroupBareOsStock(Enumerable.Range(0, 2), new() { bare[0], bare[0] with { HardwareId = boardId + "/other" } }, month).Count != 0)
            throw new InvalidOperationException("stock cohorts with distinct purchase or license rights merged");
        var proposal = RivalOsProposal(studio, "qa-equivalent-os", null, target, OsArchitecture.Monitor, "QA Equivalent OS", OsLicensePolicy.Retail);
        long forecastDemand = 0;
        double forecastOrder = 0;
        decimal forecast = QuoteRivalFirstOsRetail(studio, proposal, month + 1, (saleMonth, demand, order) => {
            if (saleMonth != month + 1) return;
            forecastDemand += demand;
            forecastOrder += order.Units;
        })?.Benefit ?? 0m;
        double score = enterprise ? 90 : 50;
        var version = new OsVersion { Major = 1, ReleasedMonth = month, Quality = new(score, score, score, score, score),
            CommercialOffer = new(false, null, personal ? fee : null, null, enterprise ? fee : null) };
        version.Hardware.Add(target);
        version.Drivers.Add(new(boardId, company, OsDriverSource.SystemAuthor, 90));
        OsProjects.Products.Add(new() { Id = proposal.Id, CompanyId = company, Name = proposal.Name, License = new(OsLicensePolicy.Retail, fee),
            Architecture = OsArchitecture.Monitor, Versions = [version] });
        if (!TechAvailability.PublishSystem(company, proposal.Id)) throw new InvalidOperationException("stock fixture OS unavailable");
        if (!studio.Audited) throw new InvalidOperationException("stock fixture needs an audited seller");
        var orders = new List<(MarketBuyer Buyer, OsMarketListing Listing, RegionalMarketOrder Order, string Source)>();
        int firstIndex = rows.FindIndex(row => row.HardwareId == boardId && row.HardwareOwner == owner);
        long firstBareAfterPersonal = -1;
        SettleF12OsDemand(new Dictionary<(string Region, int Form), double>(), (buyer, listing, order) => {
            if (listing.SystemId != proposal.Id) return;
            if (buyer == MarketBuyer.LargeBusiness && firstBareAfterPersonal < 0)
                firstBareAfterPersonal = rows[firstIndex].Units;
            orders.Add((buyer, listing, order, FormattableString.Invariant($"regional/{month}/{listing.Id}")));
        });
        var after = rows.Where(row => row.HardwareId == boardId && row.HardwareOwner == owner).ToArray();
        long personalInstalled = after.Where(row => row.SystemId == proposal.Id && row.EnterpriseAgreementId == null).Sum(row => row.Units);
        long enterpriseInstalled = after.Where(row => row.SystemId == proposal.Id && row.EnterpriseAgreementId != null).Sum(row => row.Units);
        long installed = personalInstalled + enterpriseInstalled;
        long remaining = after.Where(row => row.SystemId == null).Sum(row => row.Units);
        var contracts = OsProjects.EnterpriseAgreements.Where(row => row.SystemId == proposal.Id).ToArray();
        var product = OsProjects.FindProduct(proposal.Id);
        var book = studio.CashCompany.CashBook;
        var vouchers = book.Vouchers.Where(row => row.Kind == StudioCashKind.Royalty && row.Month == month &&
            row.Source.StartsWith($"regional/{month}/", StringComparison.Ordinal)).ToArray();
        var personalOrders = orders.Where(row => row.Buyer == MarketBuyer.SoftwarePersonal).ToArray();
        var enterpriseOrders = orders.Where(row => row.Buyer == MarketBuyer.LargeBusiness).ToArray();
        long ExpectedUnits(MarketBuyer buyer, RegionalMarketOrder order) => buyer == MarketBuyer.LargeBusiness &&
            order.Units < FixF12OsRules.Balance.EnterpriseMinimumSeats ? 0 : (long)Math.Floor(order.Units);
        var expected = orders.Select(row => (row.Source, row.Buyer, Units: ExpectedUnits(row.Buyer, row.Order),
            Fee: row.Listing.Price ?? row.Order.Price)).Where(row => row.Units > 0).ToArray();
        var receipts = OsProjects.InstallBatches.GetValueOrDefault(proposal.Id);
        long ledgerUnits = product.InstallsByHardware.GetValueOrDefault(boardId);
        double demand = OsProjects.RegionalMarketMonths.Values.SingleOrDefault(row => row.Region == region &&
            row.Buyer == MarketBuyer.SoftwarePersonal.ToString())?.ReservedDemand ?? 0;
        double businessDemand = OsProjects.RegionalMarketMonths.Values.SingleOrDefault(row => row.Region == region &&
            row.Buyer == MarketBuyer.LargeBusiness.ToString())?.ReservedDemand ?? 0;
        string diagnostic = System.Text.Json.JsonSerializer.Serialize(new { personal, enterprise, batches, demand, businessDemand,
            seller = company, audited = studio.Audited, orders = orders.Select(row => new { buyer = row.Buyer.ToString(), row.Listing.BatchIndex, row.Listing.Capacity, row.Listing.Price,
                row.Order.Units, row.Source }), personalInstalled, enterpriseInstalled, remaining, ledgerUnits, receipts,
            vouchers = vouchers.Select(row => new { row.Month, row.Source, row.Amount, row.ExactAmount }), contracts, firstBareAfterPersonal });
        void Require(bool condition, string reason)
        {
            if (!condition) {
                Godot.GD.Print("QA_OS_STOCK_FAILURE " + diagnostic);
                throw new InvalidOperationException($"stock case {reason}: {diagnostic}");
            }
        }
        Require(personalOrders.Length == (personal ? 1 : 0) && enterpriseOrders.Length == (enterprise ? batches.Length : 0), "channel orders");
        Require(personalInstalled == expected.Where(row => row.Buyer == MarketBuyer.SoftwarePersonal).Sum(row => row.Units) &&
            enterpriseInstalled == expected.Where(row => row.Buyer == MarketBuyer.LargeBusiness).Sum(row => row.Units) &&
            installed + remaining == stock, "installed or remaining units");
        Require(vouchers.Length == expected.Length && expected.All(order => vouchers.Count(row => row.Source == order.Source &&
            row.Amount == (double)(float)(order.Units * order.Fee)) == 1), "original seller vouchers");
        Require(ledgerUnits == installed && (receipts?.Count ?? 0) == expected.Length && expected.All(order =>
            receipts.Any(key => key.EndsWith("/" + order.Source, StringComparison.Ordinal))), "install ledger");
        Require(contracts.Length == expected.Count(row => row.Buyer == MarketBuyer.LargeBusiness) &&
            contracts.Sum(row => row.Seats) == enterpriseInstalled && contracts.All(contract =>
                expected.Any(order => order.Buyer == MarketBuyer.LargeBusiness && order.Source == contract.Id &&
                    order.Units == contract.Seats && order.Fee == contract.AnnualSeatFee) &&
                after.Where(row => row.EnterpriseAgreementId == contract.Id).Sum(row => row.Units) == contract.Seats), "enterprise contracts");
        string settled = IndustryWorldHash();
        SettleF12OsDemand(new Dictionary<(string Region, int Form), double>());
        Require(IndustryWorldHash() == settled, "same-month double settlement");
        Require(batches[0] != 1 || after.Count(row => row.SystemId == proposal.Id) == 2, "personal cross-row installation");
        var firstBusiness = enterpriseOrders.FirstOrDefault(row => row.Listing.BatchIndex == firstIndex);
        decimal ChannelRoyalty(MarketBuyer buyer) => vouchers.Where(v => expected.Any(row => row.Buyer == buyer && row.Source == v.Source))
            .Sum(v => (decimal)v.Amount);
        return new(demand, personalOrders.Sum(row => row.Order.Units), personalInstalled,
            expected.Count(row => row.Buyer == MarketBuyer.SoftwarePersonal), ChannelRoyalty(MarketBuyer.SoftwarePersonal), forecast,
            forecastDemand, forecastOrder, businessDemand, firstBusiness.Listing == null ? 0 : (long)firstBusiness.Listing.Capacity,
            firstBusiness.Order == null ? 0 : ExpectedUnits(MarketBuyer.LargeBusiness, firstBusiness.Order), enterpriseInstalled,
            ChannelRoyalty(MarketBuyer.LargeBusiness), firstBareAfterPersonal);
    }

    private const string QaStudioActionTitle = "QA Scheduled Studio Action";

    internal (int CompanyId, string Tech) StageStudioActionRegression()
    {
        var studio = FundPopulationStartup(EmpireKind.Games, null, "QA Scheduled Studio", 8, null, 4_000_000)
            ?? throw new InvalidOperationException("could not admit scheduled studio fixture");
        SeedQaNativeShipment(studio);
        int id = CompetitorCompanyId(studio.Name);
        string owner = RivalTechCompany(studio.Name);
        int due = GameMonth + 1;
        string tech = TechTreeData.AllTech.Keys.OrderBy(key => key == "2d_v1" ? 0 : 1).ThenBy(key => key, StringComparer.Ordinal)
            .First(key => StudioTechEligible(owner, key));
        string region = F02ChannelHome(GameRegionRivalOwner(studio.Name)) ?? HomeRegion;
        string system = TechAvailability.AvailableSystemIds.Where(key => MarketSystemForm(key, MarketDeviceForm.Computer) == MarketDeviceForm.Computer)
            .First(key => EcosystemEngineBuild("ASM", new SoftwareSystemSupport(key, 0), owner, due));
        HardwareDevelopment.HardwareSystemSales.Add(new(GameMonth, system, 0, "qa-action-workstation", IndustryDevice.Desktop, region, 100_000, 1)
            { B06Workstation = true });
        var desktop = B02RivalDesktopBuild(studio, -1);
        string block = OrdinaryTitleLaunchGate(studio, null, desktop, due, 12, out _);
        if (block != null) throw new InvalidOperationException("scheduled title fixture blocked: " + block);
        // Stage a signed next-month decision; the close, not the fixture, executes it.
        Industry.StudioActions.RemoveAll(action => action.CompanyId == id);
        Industry.StudioActions.Add(new(id, studio.Name, due, AIStrategy.Balanced,
            new(QaStudioActionTitle, 12, GameGenre.ACT, GameTheme.Modern, 0, 0, null, null, 0, null, -1, null, 0, 0))
            { ResearchTechId = tech });
        Industry.StudioActions.Sort((a, b) => a.CompanyId.CompareTo(b.CompanyId));
        return (id, tech);
    }

    internal object RunRivalCutSystemRetailRegression()
    {
        const int month = 109, flagUnits = 7, cutUnits = 3;
        const string system = "qa-binned-native";
        GameMonth = month;
        OpenRegionalHardwareMonth();
        var studio = FundPopulationStartup(EmpireKind.Hardware, null, "QA Binned Manufacturer", 8, null, 4_000_000)
            ?? throw new InvalidOperationException("binned retail fixture manufacturer missing");
        AddRival(studio, "silicon", "hardware", 0, CalendarYearAt(month));
        var firm = FindRivalFirm(studio.Name);
        var owner = RivalTechCompany(studio.Name);
        var author = CompetitorAI.IndustryStudioId(studio);
        string region = StudioOfficeRegion(studio) ?? HomeRegion;
        var product = new IndustryHardwareProduct { Id = 1, Name = "QA Binned Board", Inventory = flagUnits,
            Blueprint = QaNativeBoard() with { Architecture = 1, Memory = 1, Binning = true, CutRetail = 85 } };
        product.BinBook.Stock = cutUnits;
        firm.Manufacturing = new();
        firm.Manufacturing.Models.Add(product);
        string root = RivalRegionalModel(firm, product), cut = EngineeringCutId(root);
        var version = new OsVersion { Major = 1, ReleasedMonth = month, Quality = new(75, 75, 75, 75, 75),
            Maintenance = new(.01, 120_000, .15, 10) };
        version.Hardware.Add(OsTargetFromBlueprint(root, product.Blueprint));
        var os = new OsProduct { Id = system, Name = system, CompanyId = author,
            License = new(OsLicensePolicy.FirstPartyPreinstall, 0), Architecture = OsArchitecture.Monitor, Versions = [version] };
        OsProjects.Products.Add(os);
        if (!TechAvailability.PublishSystem(author, system)) throw new InvalidOperationException("binned OS publication failed");
        // Grant the regional preload on the existing licensed model, not on the printed SKU ID.
        var market = new PressureMarketKey(region, MarketForm(product.Blueprint.Form).ToString(), "system");
        Industry.F24RegionalPreloads.Add(new(owner, root, market, new(system, 1, root, OsDistributionChannel.FirstPartyPreinstall)));
        var quote = QuoteRivalSku(firm, product, studio, 0, 0, flagship: true, cut: true);
        var retail = new RegionalShelf();
        var area = Empire.Markets[region];
        retail.Quotas.Add(quote.Flagship.Id, [new(area, flagUnits, region)]);
        retail.Quotas.Add(quote.Cut.Id, [new(area, cutUnits, region)]);
        var sale = SettleRivalSku(quote, retail, studio, 1, flagUnits);
        var rows = HardwareDevelopment.HardwareSystemSales.Where(row => row.Month == month && row.Region == region &&
            row.HardwareOwner == owner).ToArray();
        if (sale.Units != flagUnits + cutUnits || product.Inventory != 0 || product.BinBook.Stock != 0 ||
            product.BinBook.At(month).Sold != cutUnits || firm.Manufacturing.RegionalSales[region] != flagUnits + cutUnits ||
            rows.Length != 2 || rows.Any(row => row.SystemId != system || row.MajorVersion != 1) ||
            rows.Where(row => row.HardwareId == root).Sum(row => row.Units) != flagUnits ||
            rows.Where(row => row.HardwareId == cut).Sum(row => row.Units) != cutUnits ||
            os.InstallsByHardware.Count != 1 || os.InstallsByHardware.GetValueOrDefault(root) != flagUnits + cutUnits ||
            !OsProjects.InstallBatches.TryGetValue(system, out var batches) || batches.Count != 2)
            throw new InvalidOperationException("flagship/cut retail SKU receipts or shared native license units did not conserve stock");
        product.Inventory = 1;
        product.BinBook.Stock = 1;
        var regionalPreload = Industry.F24RegionalPreloads[^1];
        Industry.F24RegionalPreloads[^1] = regionalPreload with {
            Preload = new(system, 1, cut, OsDistributionChannel.FirstPartyPreinstall)
        };
        var controls = new RegionalShelf();
        controls.Quotas.Add(quote.Flagship.Id, [new(area, 1, region)]);
        controls.Quotas.Add(quote.Cut.Id, [new(area, 1, region)]);
        var blocked = SettleRivalSku(quote, controls, studio, 1, 1);
        if (blocked.Units != 0 || product.Inventory != 1 || product.BinBook.Stock != 1 ||
            HardwareDevelopment.HardwareSystemSales.Count(row => row.HardwareOwner == owner) != 2)
            throw new InvalidOperationException("a mismatched preload target granted a retail entitlement");
        Industry.F24RegionalPreloads.RemoveAt(Industry.F24RegionalPreloads.Count - 1);
        var bare = SettleRivalSku(quote, controls, studio, 1, 1);
        var after = HardwareDevelopment.HardwareSystemSales.Where(row => row.HardwareOwner == owner).ToArray();
        if (bare.Units != 2 || after.Length != 4 || !rows.SequenceEqual(after.Take(2)) ||
            after[2].HardwareId != root || after[3].HardwareId != cut || after.Skip(2).Any(row => row.SystemId != null || row.Units != 1) ||
            os.InstallsByHardware.GetValueOrDefault(root) != flagUnits + cutUnits || batches.Count != 2)
            throw new InvalidOperationException("bare SKU receipts acquired a system or rewrote prior shipments");
        return new { month, region, root, cut, flagUnits, cutUnits, installed = os.InstallsByHardware[root],
            mismatchedSales = blocked.Units, bareSales = bare.Units };
    }

    private const string QaNativeShipmentSystem = "qa-action-native";
    private const string QaNativeShipmentHardware = "qa-action-console";
    private static IndustryHardwareBlueprint QaNativeBoard() => new() { Form = IndustryDevice.Home, Price = 120 };

    private void SeedQaNativeShipment(AIStudio studio)
    {
        string author = CompetitorAI.IndustryStudioId(studio);
        var version = new OsVersion { Major = 1, ReleasedMonth = GameMonth, Quality = new(75, 75, 75, 75, 75),
            Maintenance = new(.01, 120_000, .15, 10) };
        version.Hardware.Add(OsTargetFromBlueprint(QaNativeShipmentHardware, QaNativeBoard()));
        OsProjects.Products.Add(new() { Id = QaNativeShipmentSystem, Name = QaNativeShipmentSystem, CompanyId = author,
            License = new(OsLicensePolicy.FirstPartyPreinstall, 0), Architecture = OsArchitecture.Monitor, Versions = [version] });
        if (!TechAvailability.PublishSystem(author, QaNativeShipmentSystem)) throw new InvalidOperationException("QA native publication failed");
    }

    internal long QaNativeShipmentCount() => OsProjects.FindProduct(QaNativeShipmentSystem)?.InstallsByHardware
        .GetValueOrDefault(QaNativeShipmentHardware) ?? 0;

    internal void SettleQaNativeShipment()
    {
        var studio = _competitor.Studios.Single(row => row.Name == "QA Scheduled Studio");
        string owner = RivalTechCompany(studio.Name);
        var product = new IndustryHardwareProduct { Blueprint = QaNativeBoard() with {
            Preload = new(QaNativeShipmentSystem, 1, QaNativeShipmentHardware, OsDistributionChannel.FirstPartyPreinstall) } };
        if (SettleHardwareShipmentPreload(product, QaNativeShipmentHardware, owner, HomeRegion, "retail", 1) != 1)
            throw new InvalidOperationException("QA native shipment declined");
        RecordHardwareSystemRetail(product, QaNativeShipmentHardware, owner, HomeRegion, "retail", 1, 1, 120);
    }

    internal bool HasStudioActionRegression(int id, int due) => Industry.StudioActions.Count(action =>
        action.CompanyId == id && action.EffectiveMonth == due && action.Title?.Name == QaStudioActionTitle && action.ResearchTechId != null) == 1;

    internal (long Serial, int ResearchMonth, int Attempts) ReadStudioActionRegression(int id, string tech, int due,
        bool allowContinuedResearch = false)
    {
        var title = _competitor.UpcomingReleases.Single(row => row.game.Name == QaStudioActionTitle && CompetitorCompanyId(row.studio.Name) == id);
        var work = ResearchBook.Projects[$"research/{id}/assistant/{due - 1}"];
        if (title.game.WorkSerial <= 0 || work.TechId != tech || work.LastWorkedMonth < due ||
            (!allowContinuedResearch && work.LastWorkedMonth != due) || work.Attempts.Count(attempt => attempt.Month == due) > 1 ||
            Industry.StudioActions.Any(action => action.CompanyId == id && action.EffectiveMonth <= due))
            throw new InvalidOperationException("studio action did not execute exactly once at its due close");
        return (title.game.WorkSerial, work.LastWorkedMonth, work.Attempts.Count);
    }

    // Inject an already missed order after load so the opening cleanup (not load normalization) is under test.
    internal void MakeStudioActionRegressionOverdue(int id, int due)
    {
        var orders = Industry.StudioActions;
        int i = orders.FindIndex(action => action.CompanyId == id && action.EffectiveMonth == due);
        orders[i] = orders[i] with { EffectiveMonth = due - 1 };
    }

    internal bool StudioActionRegressionWasDiscarded(int id, int open) =>
        !Industry.StudioActions.Any(action => action.CompanyId == id && action.EffectiveMonth < open) &&
        !_competitor.UpcomingReleases.Any(row => row.game.Name == QaStudioActionTitle) &&
        !ResearchBook.Projects.ContainsKey($"research/{id}/assistant/{open - 2}");

    private const string QaOemCutoverBuyer = "QA Native Cutover Buyer";
    private const string QaOemCutoverVendor = "QA Native Cutover Vendor";
    private const string QaOemCutoverExternal = "qa-cutover-external";
    private const string QaOemCutoverNative = "qa-cutover-native";
    private const int QaOemCutoverBoard = 47, QaOemCutoverUnits = 24;
    private const int QaOemCutoverFee = 8;

    internal void StageQaNativeOemCutover()
    {
        var buyer = FundPopulationStartup(EmpireKind.Hardware, null, QaOemCutoverBuyer, 32, null, 12_000_000)
            ?? throw new InvalidOperationException("cutover factory admission failed");
        var vendor = FundPopulationStartup(EmpireKind.OS, null, QaOemCutoverVendor, 8, null, 4_000_000)
            ?? throw new InvalidOperationException("cutover supplier admission failed");
        AddRival(buyer, "silicon", "hardware", QaOemCutoverBoard - 1, CalendarYearAt(GameMonth));
        PromotePopulationCompany(PopulationCompany(vendor.Name));
        if (!buyer.Audited || !vendor.Audited) throw new InvalidOperationException("cutover fixture must use audited cash books");
        var firm = FindRivalFirm(buyer.Name);
        // Both arms consume this same controlled opening stock and monthly order quantity.
        var board = new IndustryHardwareBlueprint { Form = IndustryDevice.Home, Architecture = 1, Memory = 1, Price = 300 };
        var model = new IndustryHardwareProduct { Id = QaOemCutoverBoard, Name = "QA Cutover Board", Inventory = 8 * QaOemCutoverUnits, Blueprint = board };
        firm.Manufacturing = new();
        firm.Manufacturing.Models.Add(model);
        firm.Price = board.Price;
        // Complete the ordinary warehouse month before checkpointing. This preserves the
        // persisted LastMonth watermark across a save/load without patching the snapshot.
        CloseRivalWarehouses();
        var target = OsTargetFromBlueprint(RivalRegionalModel(firm, model), board);
        string seller = CompetitorAI.IndustryStudioId(vendor);
        var supplierVersion = new OsVersion { Major = 1, ReleasedMonth = GameMonth, Quality = new(70, 70, 70, 70, 70),
            CommercialOffer = new(false, QaOemCutoverFee, null, null, null) };
        supplierVersion.Hardware.Add(target);
        supplierVersion.Drivers.Add(new(target.Id, seller, OsDriverSource.SystemAuthor, 90));
        OsProjects.Products.Add(new() { Id = QaOemCutoverExternal, Name = "QA External OEM", CompanyId = seller,
            Architecture = OsArchitecture.Monitor, License = new(OsLicensePolicy.OemLicense, QaOemCutoverFee), Versions = [supplierVersion] });
        if (!TechAvailability.PublishSystem(seller, QaOemCutoverExternal)) throw new InvalidOperationException("OEM supplier publication failed");
        string company = CompetitorAI.IndustryStudioId(buyer);
        var project = RivalOsProposal(buyer, QaOemCutoverNative, null, target, OsArchitecture.Monitor, "QA Native Cutover", OsLicensePolicy.FirstPartyPreinstall);
        if (!TryStartOsProject(company, project, out _) || OsProjects.FindProduct(QaOemCutoverNative) != null)
            throw new InvalidOperationException("cutover needs a genuine unreleased development project");
        PlanRivalOsLifecycle(company, buyer, RivalResearchAvailableCash(buyer), new());
        string owner = RivalTechCompany(buyer.Name), region = BankArea(buyer.Name).ToString();
        var market = new PressureMarketKey(region, MarketForm(board.Form).ToString(), "system");
        if (F24ShipmentPreload(owner, target.Id, market, null)?.SystemId != QaOemCutoverExternal ||
            OsProjects.FindOemAgreement(QaOemCutoverExternal, 1, target.Id, owner, GameMonth, OsOemMarketKey(market)) == null)
            throw new InvalidOperationException("ordinary lifecycle did not sign and select the external OEM agreement");
    }

    internal sealed record QaOemCutoverClose(int Month, int? ReleaseMonth, int Shipped, long ExternalUnits, long NativeUnits,
        decimal OemDebit, decimal SellerRoyalty, decimal ResidualPaid, decimal ResidualArrears, decimal ProjectSpend,
        int ContractEnd, string Source, long InstalledLedgerDelta, int HardwareVouchers);

    internal QaOemCutoverClose[] RunQaNativeOemCutover(bool develop)
    {
        var buyer = RivalStudio(QaOemCutoverBuyer);
        var vendor = RivalStudio(QaOemCutoverVendor);
        var firm = FindRivalFirm(buyer.Name);
        var model = firm.Manufacturing.Models.Single(row => row.Id == QaOemCutoverBoard);
        string company = CompetitorAI.IndustryStudioId(buyer), owner = RivalTechCompany(buyer.Name);
        string hardware = RivalRegionalModel(firm, model), region = BankArea(buyer.Name).ToString();
        var market = new PressureMarketKey(region, MarketForm(model.Blueprint.Form).ToString(), "system");
        string source = hardware + "/" + region + "/retail";
        var contract = OsProjects.FindOemAgreement(QaOemCutoverExternal, 1, hardware, owner, GameMonth, OsOemMarketKey(market));
        if (contract == null || !buyer.Audited || !vendor.Audited) throw new InvalidOperationException("cutover checkpoint lost audited parties or contract");
        var evidence = new List<QaOemCutoverClose>();
        var oem = OsProjects.FindProduct(QaOemCutoverExternal);
        var project = OsProjects.Projects.Single(row => row.Id == QaOemCutoverNative);
        for (int i = 0; i < 8; i++)
        {
            GameMonth++;
            int month = GameMonth;
            var book = buyer.CashCompany.CashBook.Vouchers;
            var sellerBook = vendor.CashCompany.CashBook.Vouchers;
            int opening = book.Count, sellerOpening = sellerBook.Count, inventory = model.Inventory;
            long Installed() => oem.InstallsByHardware.GetValueOrDefault(hardware) +
                (OsProjects.FindProduct(QaOemCutoverNative)?.InstallsByHardware.GetValueOrDefault(hardware) ?? 0);
            long installedBefore = Installed();
            // Fixed work input isolates commercial cutover. The real settlement must charge it and publish; no grant or progress edit.
            if (develop && project.Status != OsProjectStatus.Published)
                AdvanceOsCompanyMonth(company, month, request => request.Kind == OsWorkKind.InitialRelease ? .25 : 0,
                    (request, work) => TrySpendRivalResearch(buyer, (decimal)work * (decimal)request.CostPerPersonYear, request.WorkId));
            OpenRegionalHardwareMonth();
            var area = Empire.Markets[region];
            int form = DistributionForm(model.Blueprint.Form);
            area.Orders[form] = Math.Max(area.Orders[form], QaOemCutoverUnits);
            var sku = QuoteRivalSku(firm, model, buyer, buyer.Fans, 0, true, false);
            var shelf = new RegionalShelf();
            shelf.Quotas.Add(sku.Flagship.Id, [new(area, QaOemCutoverUnits, region)]);
            var sale = SettleRivalSku(sku, shelf, buyer, 1, QaOemCutoverUnits);
            foreach (var delivered in shelf.CompetitorSales)
                delivered.Area.Sell(month, delivered.Model, delivered.Form, delivered.Units, delivered.DeviceForm);
            CloseF24LicenseGuarantees();
            PlanRivalOsLifecycle(company, buyer, RivalResearchAvailableCash(buyer), new());
            var deliveredRows = HardwareDevelopment.HardwareSystemSales.Where(row => row.HardwareOwner == owner && row.HardwareId == hardware &&
                row.Region == region && row.Month == month).ToArray();
            long external = deliveredRows.Where(row => row.SystemId == QaOemCutoverExternal && row.MajorVersion == 1).Sum(row => row.Units);
            long native = deliveredRows.Where(row => row.SystemId == QaOemCutoverNative && row.MajorVersion == 1).Sum(row => row.Units);
            var debits = book.Skip(opening).Where(row => row.Kind == StudioCashKind.Royalty && row.Source == source).ToArray();
            var receipts = sellerBook.Skip(sellerOpening).Where(row => row.Kind == StudioCashKind.Royalty && row.Source == source).ToArray();
            var residualReceipts = sellerBook.Skip(sellerOpening).Where(row => row.Kind == StudioCashKind.Royalty && row.Source == "license_terms").ToArray();
            decimal debit = debits.Sum(row => -(row.ExactAmount ?? 0));
            decimal credit = receipts.Sum(row => (decimal)row.Amount);
            var residual = Industry.F24LicenseAccounts.Where(row => row.Product.ProductId == QaOemCutoverExternal && row.Market == market).ToArray();
            decimal residualPaid = residualReceipts.Sum(row => row.ExactAmount ?? (decimal)row.Amount);
            decimal residualDebit = book.Skip(opening).Where(row => row.Month == month && row.Kind == StudioCashKind.Expense &&
                row.Source == "cashbook.tx.engine_license").Sum(row => -(row.ExactAmount ?? 0));
            decimal projectSpend = book.Skip(opening).Where(row => row.Kind == StudioCashKind.Expense && row.Source == "rival-research/" + project.Id)
                .Sum(row => -(row.ExactAmount ?? 0));
            int hardwareVouchers = book.Skip(opening).Count(row => row.Month == month && row.Kind == StudioCashKind.Hardware && row.Amount > 0 &&
                row.Source == "retail/" + model.Id);
            var observed = new QaOemCutoverClose(month, OsProjects.FindProduct(QaOemCutoverNative)?.LatestVersion?.ReleasedMonth,
                sale.Units, external, native, debit, credit, residualPaid, residual.Sum(row => row.Arrears), projectSpend,
                contract.EndMonth, source, Installed() - installedBefore, hardwareVouchers);
            if (sale.Units != QaOemCutoverUnits || inventory - model.Inventory != sale.Units || deliveredRows.Length != 1 ||
                external + native != sale.Units || observed.InstalledLedgerDelta != sale.Units || hardwareVouchers != 1 ||
                debits.Length != (external > 0 ? 1 : 0) || receipts.Length != debits.Length || debit != external * QaOemCutoverFee || credit != debit ||
                debits.Any(row => row.Month != month || row.ExactAmount >= 0) || receipts.Any(row => row.Month != month) ||
                residualPaid != 0 || residualDebit != residualPaid || residual.Length != 0 || month >= contract.EndMonth ||
                OsProjects.FindOemAgreement(QaOemCutoverExternal, 1, hardware, owner, month, OsOemMarketKey(market)) != contract ||
                model.Blueprint.Preload != null)
                throw new InvalidOperationException("cutover actual shipment or residual contract mismatch: " + observed);
            evidence.Add(observed);
        }
        return evidence.ToArray();
    }

    internal object RunRivalNativeOsInvestmentRegression()
    {
        static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException("rival native OS investment: " + reason);
        }

        const int month = 109, id = 47, units = 200;
        const double fee = 7_000;
        GameMonth = month - 2;
        var buyer = FundPopulationStartup(EmpireKind.Hardware, null, "QA Native Investment Buyer", 32, null, 12_000_000);
        var supplier = FundPopulationStartup(EmpireKind.Games, null, "QA Native Investment Supplier", 0, null, 4_000_000);
        Check(buyer != null && supplier != null, "funded enterprises");
        AddRival(buyer, "silicon", "hardware", id - 1, CalendarYearAt(month));
        var firm = FindRivalFirm(buyer.Name);
        var model = new IndustryHardwareProduct { Id = id, Name = "QA Paid Flagship", Inventory = units,
            Blueprint = new() { Form = IndustryDevice.Home } };
        firm.Manufacturing = new();
        firm.Manufacturing.Models.Add(model);
        double unitCost = RivalProductionInvoice(firm, model.Blueprint);
        double price = Math.Ceiling((unitCost + fee * 1.25) / (1 - CompetitorConfig.Value.SafeMargin));
        firm.Price = model.Blueprint.Price = price;
        string hardware = RivalRegionalModel(firm, model), owner = RivalTechCompany(buyer.Name);
        string company = CompetitorAI.IndustryStudioId(buyer), vendor = CompetitorAI.IndustryStudioId(supplier);
        var target = OsTargetFromBlueprint(hardware, model.Blueprint);
        string area = BankArea(buyer.Name).ToString();
        var market = new PressureMarketKey(area, MarketForm(model.Blueprint.Form).ToString(), "system");
        Check(PopulationDeviceMaker(firm) && ReadCompetitorProductionCapacity(firm, buyer) > 0, "operating manufacturing capacity");
        buyer.Reputation = 100;
        _recruitment = new TalentMarket(197UL);
        var qualified = Recruitment.AddReleased(new TalentApplicant(0, "QA Local Systems", TalentMarketDomain.Systems, 14, 100, 0, month,
            month, TalentSource.Released, Specialty: 1) { Region = StudioOfficeRegion(buyer) ?? HomeRegion }, month);
        var occupied = new RivalProductResearchProject { Id = "qa-content-commitment", CompanyId = company,
            Kind = RivalProductKind.Software, DirectionId = "software/qa-content", RequiredPersonMonths = 6m, StartedMonth = month - 1 };
        var active = new[] { occupied };
        var signals = new Dictionary<AiResearchLine, double>();
        IEnumerable<RivalResearchOption> Options(decimal cash) => BuildRivalResearchOptions(buyer, company,
            CalendarYearAt(GameMonth), active, cash, signals);
        bool IsNativeHire(MarketDemand demand) => demand.Company == buyer.Name && demand.Domain == TalentMarketDomain.Systems && demand.ProjectReserve.HasValue;
        void PlanHire(decimal cash) => PrepareRivalNativeOsHire(buyer, Options(cash), cash, new());

        GameMonth = month;
        decimal opening = buyer.Wallet.Available;
        PlanHire(RivalResearchAvailableCash(buyer));
        Check(!_rivalTalentDemand.Any(IsNativeHire) && buyer.Wallet.Available == opening, "bare inventory is not a paid opportunity");
        var version = new OsVersion { Major = 1, ReleasedMonth = month - 2, Quality = new(70, 70, 70, 70, 70),
            CommercialOffer = new(false, fee, null, null, null) };
        version.Hardware.Add(target);
        version.Drivers.Add(new(hardware, vendor, OsDriverSource.SystemAuthor, 90));
        var external = new OsProduct { Id = "qa-paid-os-input", Name = "QA Paid OEM", CompanyId = vendor,
            License = new(OsLicensePolicy.OemLicense, fee), Architecture = OsArchitecture.Monitor, Versions = [version] };
        OsProjects.Products.Add(external);
        Check(TechAvailability.PublishSystem(vendor, external.Id), "published OEM supplier");
        GameMonth = month - 2;
        Check(SignOsOemAgreement(external.Id, 1, hardware, owner, market, model.Blueprint), "real OEM agreement");
        var preload = new IndustryHardwarePreload(external.Id, 1, hardware, OsDistributionChannel.Oem);
        Industry.F24RegionalPreloads.Add(new(owner, hardware, market, preload));
        for (; GameMonth <= month; GameMonth++) {
            Check(SettleHardwareShipmentPreload(model, hardware, owner, area, "retail", units) == units, "paid OEM shipments");
            RecordHardwareSystemRetail(model, hardware, owner, area, "retail", units, 12, price);
            firm.Manufacturing.RecentRetail.Add(new(GameMonth, [new(model.Id, units, units, 0, 0, units * price, units * (unitCost + fee))],
                new() { [area] = units }, new()));
        }
        GameMonth = month;
        Check(buyer.Wallet.Available == opening - (decimal)(3 * units * fee), "paid OEM input, not just orders");
        decimal budget = RivalResearchAvailableCash(buyer) - RemainingRivalResearchBudget(buyer, occupied);
        var contract = OsProjects.OemAgreements.Single(row => row.BuyerId == owner);
        int year = CalendarYearAt(month);
        var nativeArchitecture = RivalCustomOsArchitecture(target);
        var native = RivalOsProposal(buyer, FormattableString.Invariant($"ai-os/{company}/{month}"), null, target,
            nativeArchitecture, "QA Native Baseline", OsLicensePolicy.FirstPartyPreinstall);
        bool validRelease = OsProjects.TryQuoteRelease(company, native, year, out var release);
        decimal output = F19RivalTeamWork(RivalProductKind.OperatingSystem, [qualified], null);
        int firstSaving = validRelease && output > 0 ? month + 2 + (int)Math.Ceiling((decimal)release.RequiredPersonYears * 12m / output) : month;
        var trade = QuoteRivalNativeOsReturn(firm, buyer, model, target, nativeArchitecture, firstSaving);
        string payerRegion = StudioOfficeRegion(buyer) ?? HomeRegion;
        int marketWage = MarketWage(qualified, payerRegion);
        var marketPreview = new TalentVacancy(0, buyer.Name, TalentMarketDomain.Systems, 0, TalentProgression.MaximumRank, 1,
            int.MaxValue, Math.Min(100, MarketAttraction(TalentMarketDomain.Systems, marketWage, buyer) + 20),
            month - TalentMarket.OfferMonths, false, true);
        int expectedWage = Math.Max(marketWage, Recruitment.QuoteOffer(marketPreview, qualified, marketWage));
        bool eligible = Recruitment.Matches(marketPreview, month).Any(person => person.Id == qualified.Id);
        void TraceApplicant(string stage, decimal cash)
        {
            if (!validRelease || trade is not { } saving || output <= 0) return;
            const int fees = TalentMarket.PostingFee + TalentMarket.OfferFee;
            int supportMonths = FixF12OsRules.Balance.RivalFundingMonths;
            int months = Math.Max(3, firstSaving - month - 2 + supportMonths);
            decimal work = (decimal)release.RequiredPersonYears * 12m;
            decimal support = (decimal)OsProjectState.DefaultPlayerMaintenance(release.RequiredPersonYears, native.CostPerPersonYear)
                .MonthlyPersonYears * supportMonths * 12m;
            var office = QuoteStudioHiringOffices(buyer, 1);
            decimal limit = Math.Min(cash - saving.WorkingCapital, saving.Benefit);
            decimal MonthlyPay(int salary) {
                float pay = buyer.QuotedSalary(salary, IndustryDepartment.Research);
                return (decimal)pay + (decimal)F19SocialInsurance(pay, payerRegion, month);
            }
            decimal Cost(int salary) => fees + office.MoveCost + months * office.Rent + Math.Max(
                (work + support) * LanguageResearchNumbers.PersonMonthCost(salary), months * MonthlyPay(salary));
            int low = 0, high = (int)Math.Min(int.MaxValue, Math.Max(0m, limit / months));
            while (low < high) {
                int mid = low + (int)(((long)high - low + 1) / 2);
                if (Cost(mid) < limit) low = mid;
                else high = mid - 1;
            }
            int attraction = Math.Min(100, MarketAttraction(TalentMarketDomain.Systems, low, buyer) + 20);
            int offer = Recruitment.QuoteOffer(marketPreview with { WageCap = low, Attraction = attraction }, qualified, marketWage);
            decimal reserve = saving.WorkingCapital + Math.Max(0m,
                Cost(low) - (fees + office.MoveCost + 3 * (office.Rent + MonthlyPay(low))));
            decimal remaining = buyer.Wallet.Available - reserve;
            var required = WorkforceRequiredCash(buyer, new WorkforceOpportunity(3, remaining, 0m), TalentMarketDomain.Systems, low, fees);
            Godot.GD.Print($"QA_NATIVE_OS_APPLICANT stage={stage} id={qualified.Id} low={low} costZero={Cost(0)} costAtCap={Cost(low)} limit={limit} " +
                $"marketWage={marketWage} offer={offer} attraction={attraction} rent={office.Rent} move={office.MoveCost} reserve={reserve} " +
                $"remaining={remaining} required={required} canFund={CanFundSystemsOffer(buyer, low, reserve, fees)}");
        }
        TraceApplicant("unleased", budget);
        var unleased = QuoteStudioHiringOffices(buyer, 1);
        decimal beforeLease = buyer.Wallet.Available;
        Check(buyer.OfficeSeats.GetValueOrDefault() == 0 && unleased.MoveCost > 0 && unleased.Rent > 0 &&
            !TryQuoteRivalNativeOsInvestment(buyer, firm, model, native, year, budget, out _) && buyer.Wallet.Available == beforeLease,
            "unleased incumbent must not fund a hire that requires opening an office");
        decimal expectedMove = QuoteStudioHiringOffices(buyer, 0).MoveCost;
        HouseStudioRoster(buyer, month);
        var housed = QuoteStudioHiringOffices(buyer, 1);
        Check(expectedMove > 0 && buyer.Wallet.Available == beforeLease - expectedMove && buyer.OfficeRent > 0 &&
            buyer.OfficeSeats.GetValueOrDefault() > buyer.EmployeeCount && housed == default &&
            buyer.CashCompany.CashBook.Vouchers.Any(v => v.Month == month && v.Source == "office_move" && v.ExactAmount == -expectedMove),
            "incumbent pays for actual office space and the new hire fits without an additional lease");
        budget = RivalResearchAvailableCash(buyer) - RemainingRivalResearchBudget(buyer, occupied);
        TraceApplicant("leased", budget);
        bool proposed = TryQuoteRivalNativeOsInvestment(buyer, firm, model, native, year, budget, out var economic);
        var baseline = Options(budget).Where(row => row.NativeHire != null).ToArray();
        Godot.GD.Print($"QA_NATIVE_OS_BASELINE target={hardware}/{nativeArchitecture} flagship={firm.ModelQuarter + 1}/{model.Id} valid={validRelease} " +
            $"workYears={(validRelease ? release.RequiredPersonYears : 0)} output={output} firstSaving={firstSaving} term=[{contract.StartMonth},{contract.EndMonth}) " +
            $"capacity={ReadCompetitorProductionCapacity(firm, buyer)} cost={unitCost} price={price} budget={budget} benefit={trade?.Benefit} " +
            $"working={trade?.WorkingCapital} eligible={eligible} attraction={marketPreview.Attraction} wage={expectedWage} proposed={proposed} " +
            $"candidates={economic.Hire?.Count ?? 0} nativeOptions={baseline.Length}");
        Check(validRelease && output > 0 && firstSaving < contract.EndMonth && trade is { Benefit: > 0 } && eligible,
            "positive OEM baseline must quote collectible post-delivery savings and a productive eligible applicant");
        Check(proposed && economic.Hire?.ContainsKey(qualified.Id) == true && baseline.Length == 1,
            "positive OEM baseline must fund the qualified applicant and create exactly one native option");
        Check(!RivalOsInvestmentCoversCost(new(960m, 0m), 93_600m, 100_000m) &&
            !RivalOsInvestmentCoversCost(new(1_000m, 10m), 1_000m, 1_010m) &&
            !RivalOsInvestmentCoversCost(new(1_100m, 10m), 1_000m, 1_009.99m) &&
            RivalOsInvestmentCoversCost(new(1_100m, 10m), 1_000m, 1_010m), "strict profit and exact cash boundary");
        var near = economic with { NetReturn = 100m, Funding = 1_010m };
        Check(PreferRivalRetailOs(true, near, true, near with { NetReturn = 101m }) &&
            PreferRivalRetailOs(true, near, true, near with { Funding = 1_009m }) &&
            !PreferRivalRetailOs(true, near, true, near) &&
            !PreferRivalRetailOs(true, near, false, near with { NetReturn = 1_000m }),
            "compare two independently viable routes by surplus then funding, keeping one deterministic winner");
        var unresolved = new F24LicenseAccount(1, B06OsPressureProduct(external, version), company, market,
            SignedMonth: month - 2, ReferenceRevenue: 1_000m, Upfront: 0m, Guarantee: 100m,
            MonthRoyalties: 0m, InvoiceMonth: month - 1);
        Industry.F24LicenseAccounts.Add(unresolved);
        try {
            Check(!RivalOsOemObligationsVerified(buyer, firstSaving) &&
                QuoteRivalNativeOsReturn(firm, buyer, model, target, nativeArchitecture, firstSaving) == null &&
                !TryQuoteRivalNativeOsInvestment(buyer, firm, model, native, year, budget, out _),
                "separate unresolved OEM guarantee blocks even a profitable per-unit contract");
            Industry.F24LicenseAccounts[^1] = unresolved with { Guarantee = 0m };
            Check(RivalOsOemObligationsVerified(buyer, firstSaving) &&
                QuoteRivalNativeOsReturn(firm, buyer, model, target, nativeArchitecture, firstSaving) == trade,
                "a verified zero separate obligation preserves ordinary per-unit savings");
        } finally { Industry.F24LicenseAccounts.RemoveAt(Industry.F24LicenseAccounts.Count - 1); }
        int contractIndex = OsProjects.OemAgreements.IndexOf(contract);
        OsProjects.OemAgreements[contractIndex] = contract with { EndMonth = month + 1 };
        PlanHire(budget);
        Check(!_rivalTalentDemand.Any(IsNativeHire), "OEM term expires before delivery");
        OsProjects.OemAgreements[contractIndex] = contract with { StartMonth = month };
        PlanHire(budget);
        Check(!_rivalTalentDemand.Any(IsNativeHire), "a replacement term cannot claim older payments");
        OsProjects.OemAgreements[contractIndex] = contract;
        // Same installed OEM version and identical retail receipts, with the last month's debit classified outside the OEM route.
        var vouchers = buyer.CashCompany.CashBook.Vouchers;
        int voucherIndex = vouchers.FindIndex(v => v.Month == month && v.Kind == StudioCashKind.Royalty && v.Source == hardware + "/" + area + "/retail");
        Check(voucherIndex >= 0, "buyer debit is in the audited journal");
        var voucher = vouchers[voucherIndex];
        vouchers[voucherIndex] = voucher with { Source = "qa-non-oem" };
        PlanHire(budget);
        Check(!_rivalTalentDemand.Any(IsNativeHire), "same-version installation without the OEM debit is not a saving");
        vouchers[voucherIndex] = voucher;
        var option = Options(budget).Single(row => row.NativeHire != null);
        var hire = option.NativeHire(budget)[qualified.Id];
        var goodPool = _recruitment;
        var local = StudioOfficeRegion(buyer) ?? HomeRegion;
        TalentApplicant Slow() => Recruitment.AddReleased(new TalentApplicant(0, "QA Slow Kernel", TalentMarketDomain.Systems,
            0, 1, 0, month, month, TalentSource.Released, Specialty: 1) { Region = local }, month);
        _recruitment = new TalentMarket(197UL);
        var slowOnly = Slow();
        decimal beforeInvalid = buyer.Wallet.Available;
        PlanHire(budget);
        Check(!_rivalTalentDemand.Any(IsNativeHire) && buyer.Wallet.Available == beforeInvalid, "unqualified-only pool does not post or pay");
        _recruitment = goodPool;
        var slow = Slow();
        var mixed = option.NativeHire(budget);
        Check(mixed.Count == 1 && mixed[qualified.Id] == hire && !mixed.ContainsKey(slow.Id),
            "slow applicant does not negate the funded quote or inherit its delivery date");
        var preparation = QuoteRivalNativeOsReturn(firm, buyer, model, target, RivalCustomOsArchitecture(target), month + 1).Value;
        Check(preparation.WorkingCapital > 1m, "the project requires production working capital");
        decimal beforeHiring = buyer.Wallet.Available;
        PrepareRivalNativeOsHire(buyer, [option], preparation.WorkingCapital + 1m, new());
        Check(!_rivalTalentDemand.Any(IsNativeHire) && buyer.Wallet.Available == beforeHiring,
            "a competing commitment leaves insufficient project funds before posting or fees");
        Check(option.Start() == null && OsProjects.Projects.Count == 0, "an unsigned roster cannot start an OS");
        PrepareRivalNativeOsHire(buyer, [option], budget, new());
        Check(_rivalTalentDemand.Count(IsNativeHire) == 1 && OsProjects.Projects.Count == 0, "economic quote reaches the normal recruitment queue");
        TickTalentMarket();
        var signed = Recruitment.Pending.Single(row => row.Company == buyer.Name && row.Person.Domain == TalentMarketDomain.Systems);
        Check(signed.Person.Id == qualified.Id && signed.Person.Salary <= hire.WageCap &&
            buyer.Wallet.Available == beforeHiring - TalentMarket.PostingFee - TalentMarket.OfferFee &&
            OsProjects.Projects.Count == 0, "the market signs only a viable candidate, pays once, and starts no project");
        GameMonth++;
        StartTalentMarketHires();
        Check(RivalResearchRoster(buyer, TalentMarketDomain.Systems).Single().Id == signed.Person.Id, "the signed talent reports to a real Research seat");
        // The next planning close has received its own settled retail month.
        firm.Manufacturing.RecentRetail.RemoveAt(0);
        Check(SettleHardwareShipmentPreload(model, hardware, owner, area, "retail", units) == units, "new OEM close");
        RecordHardwareSystemRetail(model, hardware, owner, area, "retail", units, 12, price);
        firm.Manufacturing.RecentRetail.Add(new(GameMonth, [new(model.Id, units, units, 0, 0, units * price, units * (unitCost + fee))],
            new() { [area] = units }, new()));
        decimal available = RivalResearchAvailableCash(buyer) - RemainingRivalResearchBudget(buyer, occupied);
        var staffed = Options(available).Single(row => row.NativeHire != null);
        var context = new AiResearchDecisionContext(3, GameMonth, 197, company, AiCompanyPersonality.Platform,
            true, true, [occupied.DirectionId]);
        Check(staffed.Candidate.AffordableAndStaffed && staffed.Budget <= available &&
            IndustryAiBrain.ChooseResearch(context, [staffed.Candidate]).Count == 0, "staffed proposal can afford costs while the slot remains occupied");
        Check(IndustryAiBrain.ChooseResearch(context with { HasAnyActiveProject = false, ActiveDirections = [] }, [staffed.Candidate]).Count == 1 &&
            staffed.Start() is { Kind: RivalProductKind.OperatingSystem } && OsProjects.Projects.Count == 1, "released slot admits the funded project");
        return new { month, units, fee, cap = hire.WageCap, signed.Person.Salary, staffed.Budget, hire.FirstBenefitMonth,
            qualified = qualified.Id, slow = slow.Id, rejectedOnly = slowOnly.Id, postingCost = TalentMarket.PostingFee + TalentMarket.OfferFee };
    }

    internal object RunRivalPlatformSupplyRegression()
    {
        static void Require(bool ok, string why)
        {
            if (!ok) throw new InvalidOperationException("rival platform supply: " + why);
        }

        const int month = 109, modelId = 37, units = 48;
        GameMonth = month; // Isolated market fixture; the action lifecycle below uses the actual game clock.
        var factory = FundPopulationStartup(EmpireKind.Games, null, "QA Runtime Factory", 8, null, 4_000_000);
        var vendor = FundPopulationStartup(EmpireKind.Games, null, "QA Runtime Vendor", null, null, 4_000_000);
        Require(factory != null && vendor != null, "missing funded fixture companies");
        string owner = RivalTechCompany(factory.Name);
        string factoryResearch = CompetitorAI.IndustryStudioId(factory);
        string vendorResearch = CompetitorAI.IndustryStudioId(vendor);
        var product = new IndustryHardwareProduct { Id = modelId, Name = "QA Runtime Hardware",
            Blueprint = new() { Form = IndustryDevice.Home, Price = 120 } };
        AddRival(factory, "platform", "hardware", modelId - 1, CalendarYearAt(month));
        var firm = FindRivalFirm(factory.Name);
        firm.Manufacturing = new();
        firm.Manufacturing.Models.Add(product);
        string hardware = RivalRegionalModel(firm, product);
        string region = BankArea(factory.Name).ToString();
        var market = new PressureMarketKey(region, "Console", "system");
        var board = product.Blueprint;
        OpenRegionalHardwareMonth();
        var home = Empire.Markets[region];
        int consoleForm = DistributionForm(board.Form);
        home.Orders[consoleForm] = 4 * units;
        home.Sell(month, hardware, consoleForm, units, MarketDeviceForm.Console);
        RecordHardwareSystemRetail(product, hardware, owner, region, "retail", units, 1, 120);
        Require(GameDeviceCohorts(region, Platform.Console, month).Any(row => row.Hardware == hardware && row.System == null) &&
            !GameDeviceCohorts(region, Platform.Console, month).Any(row => row.Hardware == hardware && row.System != null),
            "bare hardware became compatible after opening PC retirement");

        OsProduct Publish(string id, string author, OsArchitecture architecture, FixF12OsOffer offer)
        {
            var os = new OsProduct { Id = id, Name = id, CompanyId = author, Architecture = architecture,
                License = new(OsLicensePolicy.OemLicense, 8) };
            var version = new OsVersion { Major = 1, ReleasedMonth = month, Quality = new(75, 75, 75, 75, 75),
                Maintenance = new(.01, 120_000, .15, 10), CommercialOffer = offer };
            version.Hardware.Add(OsTargetFromBlueprint(hardware, board));
            version.Drivers.Add(new(hardware, author, OsDriverSource.SystemAuthor, 90));
            os.Versions.Add(version);
            OsProjects.Products.Add(os);
            Require(TechAvailability.PublishSystem(author, id), "could not publish OS fixture");
            return os;
        }
        var oversized = Publish("qa-oversized-os", vendorResearch, OsArchitecture.TimeSharing, new(true, 1, null, null, null));
        Require(ChooseRivalShipmentPreload(product, hardware, owner, market, 1000, 50) == null,
            "unsupported RAM/address profile was selected");
        var oversizedPreload = new IndustryHardwarePreload(oversized.Id, 1, hardware, OsDistributionChannel.Oem);
        var lowRam = OsTargetFromBlueprint(hardware, board);
        var minimumRam = FixF12OsRules.Profile(oversized.Architecture).RamBytes;
        Require(lowRam.RamBytes < minimumRam && SignOsOemAgreement(oversized.Id, 1, hardware, owner, market, board) &&
            CanShipWithOs(oversized.Id, 1, hardware, owner, oversizedPreload.Channel, market, board),
            "low-RAM fixture must isolate the physical gate from the OEM contract gate");
        Industry.F24RegionalPreloads.Add(new(owner, hardware, market, oversizedPreload));
        RefreshRivalHardwarePreload(product, hardware, owner, market, 1000, 50);
        Require(F24ShipmentPreload(owner, hardware, market, null) == null &&
            HardwareFallbackSystem(product, owner) is { System: null, Major: 0 } &&
            SettleHardwareShipmentPreload(product, hardware, owner, region, "low-ram", 1) == 1 &&
            !oversized.InstallsByHardware.ContainsKey(hardware), "low-RAM existing bundle failed to fall back to bare shipment");

        var external = Publish("qa-external-os", vendorResearch, OsArchitecture.Monitor, new(true, 8, null, null, null));
        Require(!CanShipWithOs(external.Id, 1, hardware, owner, OsDistributionChannel.FirstPartyPreinstall, market, board) &&
            ChooseRivalShipmentPreload(product, hardware, owner, market, 7, 50) == null &&
            ChooseRivalShipmentPreload(product, hardware, owner, market, 1000, 7) == null &&
            HardwareFallbackSystem(product, owner) is { System: null, Major: 0 }, "external OS bypassed OEM or bare fallback was lost");

        void Sell(IndustryHardwarePreload preload, string route)
        {
            product.Blueprint = board with { Preload = preload };
            Require(SettleHardwareShipmentPreload(product, hardware, owner, region, route, units) == units, "qualified shipment rejected");
            home.Sell(month, hardware, consoleForm, units, MarketDeviceForm.Console);
            RecordHardwareSystemRetail(product, hardware, owner, region, route, units, 1, 120);
        }
        const double narrowMargin = 9;
        const decimal eligibleCash = 1000;
        var regulatedProduct = B06OsPressureProduct(external, external.FindVersion(1));
        string pressureBuyer = PressureRecipient(owner, PressureProductKind.System);
        var terms = new PressureMeasure(PressureAction.Terms, Terms: PressureLicenseTerms.Upfront, UpfrontRevenuePercent: 20);
        void ApplyOemTerms() => Require(Pressure.Apply(regulatedProduct, new(pressureBuyer, true, false), terms, month,
            CalendarYearAt(month), 5, market) == PressureBlock.None, "could not apply OEM upfront terms");
        ApplyOemTerms();
        var unlocked = QuoteOsChannel(external, 1, hardware, owner, OsDistributionChannel.Oem, market, month, board);
        Require(unlocked is { Contract: null, UsesPressureTerms: true, SpecialAccess: true }, "unlocked quote lacks applicable pressure terms");
        decimal actual = QuoteOsBatch(unlocked, market, month, 1, unlocked.UnitFee, out _, out _);
        Require(unlocked.UnitFee <= narrowMargin && actual > (decimal)narrowMargin && actual <= eligibleCash,
            "pressure fixture does not separate nominal and actual margin");
        var configured = new IndustryHardwarePreload(external.Id, 1, hardware, OsDistributionChannel.Oem);
        Industry.F24RegionalPreloads.Add(new(owner, hardware, market, configured));
        RefreshRivalHardwarePreload(product, hardware, owner, market, eligibleCash, narrowMargin);
        Require(F24ShipmentPreload(owner, hardware, market, null) == null,
            "existing unlocked preload survived an unaffordable contribution margin");

        Require(Pressure.Lift(regulatedProduct, pressureBuyer, terms, month, market), "could not lift OEM terms before locking the price");
        decimal buyerBefore = factory.Wallet.Available, vendorBefore = vendor.Wallet.Available;
        var oem = ChooseRivalShipmentPreload(product, hardware, owner, market, buyerBefore, narrowMargin);
        Require(oem == configured && ReadOsOemAgreement(external.Id, 1, hardware, owner) is { UnitFee: 8 },
            "external deal did not sign an OEM contract at the quoted price");
        ApplyOemTerms();
        var locked = QuoteOsChannel(external, 1, hardware, owner, OsDistributionChannel.Oem, market, month, board);
        Require(locked is { Contract: not null, Rights: { ContractRule: not null } } &&
            QuoteOsBatch(locked, market, month, 1, locked.UnitFee, out var account, out _) == 8m && account == null,
            "locked agreement added a second invoice charge");
        Industry.F24RegionalPreloads.Add(new(owner, hardware, market, oem));
        RefreshRivalHardwarePreload(product, hardware, owner, market, eligibleCash, narrowMargin);
        Require(F24ShipmentPreload(owner, hardware, market, null) == oem, "locked OEM deal failed the same margin test");
        Industry.F24RegionalPreloads.Remove(new(owner, hardware, market, oem));
        Sell(oem, "retail");
        Require(factory.Wallet.Available == buyerBefore - units * 8 && vendor.Wallet.Available > vendorBefore &&
            external.InstallsByHardware[hardware] == units, "OEM shipment lacks paid buyer/vendor/install evidence");

        var native = Publish("qa-native-os", factoryResearch, OsArchitecture.Monitor, new(true, null, null, null, null));
        var own = ChooseRivalShipmentPreload(product, hardware, owner, market, factory.Wallet.Available, 50);
        Require(own?.Channel == OsDistributionChannel.FirstPartyPreinstall && own.SystemId == native.Id &&
            FindSdkListing(SystemSdkTarget(native.Id, 1)) != null, "same-company native system or SDK is unavailable");
        Sell(own, "cut");
        RecordRivalShipment(firm, firm.ModelQuarter, 3 * units, 3 * units, 0, 1);
        var target = BuildRivalTarget(firm, firm.ModelQuarter, month);
        Require(EnsureStudioPlatformSdk(factory, ConsoleModelSdkTarget(target)), "native developer SDK could not be acquired");
        var cohorts = GameDeviceCohorts(region, Platform.Console, month).Where(row => row.Hardware == hardware).ToArray();
        Require(native.InstallsByHardware[hardware] == units && cohorts.Any(row => row.System == null) &&
            cohorts.Any(row => row.System == external.Id && row.Major == 1) &&
            cohorts.Any(row => row.System == native.Id && row.Major == 1 && ConsoleModelRunsOn(target, row)),
            "legitimate native installs did not become a compatible SDK cohort, or bare units were retroactively upgraded");
        var signed = new IndustryStudioPlatform(0, factory.Name, firm.ModelQuarter, product.Name, 1, 0, 1, 0, 0, units);
        Require(OrdinaryTitleLaunchGate(factory, signed, null, month, 5, out _) == null,
            "paid native platform failed the normal title launch gate");
        const string titleName = "QA Native Console Launch";
        int company = CompetitorCompanyId(factory.Name);
        Industry.StudioActions.Add(new(company, factory.Name, month, AIStrategy.Balanced,
            new(titleName, 2, GameGenre.ACT, GameTheme.Modern, 70, 0, null, null, 0, new(signed, false, 0), -1, null, 0, 0)));
        _competitor.MonthlyUpdate(month);
        var queued = _competitor.UpcomingReleases.Single(row => row.studio == factory && row.game.Name == titleName);
        Require(queued.game.WorkSerial > 0 && queued.game.Distribution?.Model?.Maker == firm.Name,
            "normal launch did not sign the native console release");
        for (int elapsed = 1; elapsed <= 25 && !factory.Releases.Any(game => game.Name == titleName); elapsed++) {
            GameMonth = month + elapsed;
            _competitor.MonthlyUpdate(GameMonth);
        }
        var shipped = factory.Releases.Single(game => game.Name == titleName);
        Require(shipped.WorkSerial == queued.game.WorkSerial && shipped.Distribution?.Model?.Maker == firm.Name,
            "the signed console build did not release on its native model");
        return new { month, bare = units, external = external.InstallsByHardware[hardware], native = native.InstallsByHardware[hardware],
            title = shipped.WorkSerial, released = shipped.ReleaseMonth };
    }

    internal object RunRivalPipelineDeadlockRegression()
    {
        static void Check(bool ok, string failure)
        {
            if (!ok) throw new InvalidOperationException("pipelinedeadlock: " + failure);
        }

        GameMonth = 4;
        const int close = 3;
        foreach (var studio in _competitor.OperatingStudios.ToArray()) studio.EmployeeCount = 0;
        var incumbent = FundPopulationStartup(EmpireKind.Games, null, "QA Pipeline Incumbent", null, null, PopRules.SeedCash);
        Check(incumbent != null, "could not admit incumbent fixture");
        Check(PopulationPublishesGames(incumbent.Name), "fixture must be legally entitled to publish games");
        foreach (var region in OpeningRegionalRules.Regions)
            HardwareDevelopment.HardwareSystemSales.Add(new(close, "TRSDOS", 0, "qa-pipeline-workstation",
                IndustryDevice.Desktop, region.Id, 10_000, 1) { B06Workstation = true });
        Industry.F22LastEquityClose = close;
        Industry.F22EquityPoolYear = CalendarYearAt(close - 1);
        int angel = (int)CompanyEquityRound.Angel;
        Industry.F22EquityPoolSpent[angel] = 0;
        Check(F22PoolRemaining(CompanyEquityRound.Angel, close) >= PopRules.SeedCash, "fixture lacks real angel capacity");
        int before = Population.Serial;
        _competitor.UpcomingReleases.Add((incumbent, new AIStudio.AIGameRelease { WorkSerial = 1 }, 6));
        Check(B10HasOperatingGameTeam(incumbent), "staffed signed game did not count as competition");
        B10AdmitIndependentGameStartup();
        Check(Population.Serial == before && Industry.F22EquityPoolSpent[angel] == 0, "productive incumbent did not block fallback entry");

        int id = CompetitorCompanyId(incumbent.Name);
        var finance = CompanyFinanceBook(id);
        Check(finance.StartWorkout(0, 0), "could not start workout fixture");
        finance.Observe(CompanyFinanceRules.RestructuringMonths, true, false, 0, fundedForecast: false);
        Check(incumbent.IsOperating && finance.Phase == CompanyFinancePhase.Liquidation && !B10HasOperatingGameTeam(incumbent),
            "liquidation zombie still counted despite its remaining seats");
        Industry.CompanyFinance.Remove(id);
        _competitor.UpcomingReleases.RemoveAll(row => row.studio == incumbent);
        incumbent.EmployeeCount = 1;
        incumbent.Money = 0;
        Check(incumbent.IsOperating && PopulationPublishesGames(incumbent.Name) && incumbent.ContractWages() > 0 &&
            RivalGameLabor(incumbent, 1).Capacity > 0 && !B10HasOperatingGameTeam(incumbent),
            "unfunded paid single seat still counted as product competition");
        B10AdmitIndependentGameStartup();
        var entrant = _competitor.Studios.Last();
        Check(Population.Serial == before + 1 && entrant.EmployeeCount == PopRules.Founders &&
            entrant.Money == PopRules.SeedCash && Industry.F22EquityPoolSpent[angel] == PopRules.SeedCash,
            "expected exactly one real funded startup and angel debit");
        incumbent.EmployeeCount = 0;
        incumbent.Money = 4_000_000;
        string company = CompetitorAI.IndustryStudioId(incumbent);
        const string contract = "qa/runtime-specialist";
        var runtime = Recruitment.RegisterStaff(incumbent.Name, new TalentApplicant(0, "QA Runtime", TalentMarketDomain.Languages,
            3, 20, 8000, GameMonth, -1, TalentSource.Opening, Specialty: 3, Contract: contract));
        incumbent.SignStaff(contract, runtime.Salary, IndustryDepartment.Research);
        Check(RivalResearchRoster(incumbent, TalentMarketDomain.Languages).Length == 1, "real signed Runtime hire was not in the roster");
        var signals = new Dictionary<AiResearchLine, double> { [AiResearchLine.Language] = 1d };
        var option = BuildRivalResearchOptions(incumbent, company, CalendarYearAt(GameMonth), [], RivalResearchAvailableCash(incumbent), signals)
            .FirstOrDefault(row => row.Candidate.Id.StartsWith("language/custom/", StringComparison.Ordinal));
        Check(option != null && option.Candidate.StaffingShortfall && option.Start() == null, "Runtime-only planner signed a language it cannot make");
        var language = new LanguageResearchPlan { Name = "QA Pipeline Language", Tier = LanguageResearchTier.Lightweight, Primary = LanguageOrientation.Teaching };
        Check(LanguageResearch.TryStartLanguage(language, company, CalendarYearAt(GameMonth), GameMonth % 12 + 1, out var raised),
            "could not restore an already signed language fixture");
        var project = new RivalProductResearchProject { Id = raised.Id, CompanyId = company, Kind = RivalProductKind.Language,
            DirectionId = "language/custom/Teaching", StartedMonth = GameMonth, RequiredPersonMonths = raised.RequiredPersonMonths };
        _rivalProductResearch.Active.Add(project);
        Check(RivalResearchVacancies(incumbent, new[] { project }).Contains(TalentMarketDomain.Languages), "signed but zero-work crew did not count as a vacancy");
        Check(!CourtFrozen(incumbent.Name) && PopulationCompany(incumbent.Name)?.InRestructuring != true, "research fixture is frozen");
        PlanRivalProductResearch();
        int requests = _rivalTalentDemand.Count(d => d.Company == incumbent.Name && d.Domain == TalentMarketDomain.Languages && d.Count == 1);
        Check(requests == 1, "active shortfall did not queue exactly one real recruitment demand");
        // The recruitment request above is real; this profile change is a fixture, not a market hire.
        var designer = runtime with { Specialty = 1 };
        Check(Recruitment.UpdateIncumbent(incumbent.Name, designer), "could not switch fixture to LanguageDesign");
        RivalResearchOption ReadSameOption() => BuildRivalResearchOptions(incumbent, company, CalendarYearAt(GameMonth), [],
            RivalResearchAvailableCash(incumbent), signals).Single(row => row.Candidate.Id == option.Candidate.Id);
        var onDutyOption = ReadSameOption();
        Check(onDutyOption.Candidate.AffordableAndStaffed && !onDutyOption.Candidate.StaffingShortfall,
            "on-duty designer did not satisfy the funded candidate");
        Check(!RivalResearchVacancies(incumbent, new[] { project }).Contains(TalentMarketDomain.Languages), "productive language crew still flagged as vacant");

        // Keep the same employee, contract and specialty; only add a course spanning the next close.
        var inTraining = designer with { F19Work = new F19RivalTalentWork
            { Course = (int)TalentAbility.LanguageDesign, TrainedMonth = GameMonth, ReturnMonth = GameMonth + 2 } };
        Check(Recruitment.UpdateIncumbent(incumbent.Name, inTraining), "could not put the signed designer in training");
        var trainingOption = ReadSameOption();
        Check(trainingOption.Budget > 0 && trainingOption.Candidate.StaffingShortfall && !trainingOption.Candidate.AffordableAndStaffed &&
            trainingOption.Start() == null && onDutyOption.Start() == null,
            "training did not block both fresh planning and a previously quoted start");
        Check(RivalResearchVacancies(incumbent, new[] { project }).Contains(TalentMarketDomain.Languages), "trained-away designer hid the active vacancy");
        decimal beforeTrainingClose = project.CompletedPersonMonths;
        GameMonth++;
        AdvanceRivalProductResearch();
        decimal trainingWork = project.CompletedPersonMonths - beforeTrainingClose;
        Check(_rivalProductResearch.LastProgressMonth == GameMonth && _rivalProductResearch.Active.Contains(project) && trainingWork == 0m,
            "training close did not settle with zero work on the active project");

        Check(Recruitment.UpdateIncumbent(incumbent.Name, designer), "could not return the same designer to duty");
        var returnedOption = ReadSameOption();
        Check(returnedOption.Candidate.AffordableAndStaffed && !returnedOption.Candidate.StaffingShortfall &&
            !RivalResearchVacancies(incumbent, new[] { project }).Contains(TalentMarketDomain.Languages),
            "return to duty did not restore the staffing gate");
        GameMonth++;
        AdvanceRivalProductResearch();
        Check(project.CompletedPersonMonths > beforeTrainingClose, "same designer did not post real language work after returning");
        return new { founders = entrant.EmployeeCount, angelSpent = Industry.F22EquityPoolSpent[angel], requests, trainingWork,
            returnedWork = project.CompletedPersonMonths - beforeTrainingClose };
    }
}
#endif
