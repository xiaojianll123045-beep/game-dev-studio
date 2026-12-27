#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    private sealed class FabApprovalAbort : Exception { }
    private sealed class FabApprovalShortfallObserved : Exception { }

    internal string[] ProbeFabEntryApproval()
    {
        var require = FabEntryProbe.Require;
        const int buyerCapital = 8_000_000;
        const decimal shortfallQuote = 500_000m;
        const decimal approvalQuote = 1_500_000m;
        decimal decisionQuote = shortfallQuote;
        const decimal operatingQuote = 110m;
        const int opportunityBand = 4;
        const int ventureRound = (int)CompanyEquityRound.Venture;
        require(GameMonth == 0 && EcoDeviceSettlementProbe == null && KernelAfterFinanceProbe == null, "approval fixture requires an isolated fresh career");
        var site = RegionalFoundries().SingleOrDefault(row => row.Id == "eu" && B08FoundryNodeCapacity(row, 1) > 0);
        if (site == null) return ["approval-site"];
        var names = CreateFabProbeBuyers(site, buyerCapital);
        var initialBuyerWallets = BuyerWallets();
        decimal maxFixtureInvoices = 3m * shortfallQuote + approvalQuote + operatingQuote;
        require(initialBuyerWallets.All(wallet => wallet >= buyerCapital && wallet > maxFixtureInvoices),
            "initial buyer wallets must cover all fixture invoices with headroom for fees and ordinary spending");
        GD.Print($"FAB APPROVAL fixture site={site.Id} pressureBand={opportunityBand} buyerCapital={buyerCapital} initialWallets={string.Join(",", initialBuyerWallets)} shortfallQuote={shortfallQuote} approvalQuote={approvalQuote} operatingQuote={operatingQuote}");

        string missing = null;
        bool hideObserved = false, abort = false, operatingShare = false;
        EcoFoundryProposal approvedProposal = null;
        EcoFoundryLine approvedLine = null;
        EcoCapitalDraw approvedDraw = null;
        (decimal Lower, decimal Upper) expectedBand = default;
        StudioMonthPhaseCompleted += ObservePhase;
        EcoDeviceSettlementProbe = ReviewControlledPressure;
        KernelAfterFinanceProbe = FailAfterFunding;
        try
        {
            for (int month = 1; month <= 3; month++)
                require(StepIndustryMonth() && GameMonth == month, "approval fixture failed to advance to the decision window");
            // Preserve the original M4 receipts and exercise their M5 payback rejection.
            // A production journal lets both cases start from the same M3 settlement.
            string branchHash = IndustryWorldHash();
            var branch = IndustryKernelMonthUndo.Begin(this);
            try
            {
                require(StepIndustryMonth() && GameMonth == 4, "shortfall fixture failed to settle month four");
                if (!hideObserved) return [missing ?? "missing-private-rejection"];
                try
                {
                    require(StepIndustryMonth(), "shortfall close did not advance");
                    return [missing ?? "missing-public-payback-shortfall"];
                }
                catch (FabApprovalShortfallObserved)
                {
                    require(GameMonth == 4 && Kernel.Month == 4 && !Kernel.InFlight.HasValue, "shortfall branch did not roll back its M5 close");
                }
                branch.Restore();
                ((IStudioMonthHost)new StudioMonthHost(this)).RestoreAfterFailure();
                require(GameMonth == 3 && Kernel.Month == 3 && IndustryWorldHash() == branchHash,
                    "shortfall branch changed the opening state of the positive fixture");
            }
            finally { branch.Release(); }

            decisionQuote = approvalQuote;
            hideObserved = false;
            require(StepIndustryMonth() && GameMonth == 4, "positive fixture failed to settle month four");
            if (!hideObserved) return [missing ?? "missing-private-rejection"];
            string openingHash = IndustryWorldHash(), openingState = CaptureResources();
            decimal[] openingWallets = BuyerWallets();
            abort = true;
            try { require(StepIndustryMonth(), "first approval close did not advance"); }
            catch (FabApprovalAbort) {
                require(GameMonth == 4 && Kernel.Month == 4 && !Kernel.InFlight.HasValue &&
                    IndustryWorldHash() == openingHash && CaptureResources() == openingState && BuyerWallets().SequenceEqual(openingWallets) &&
                    _dmPendingFoundryPaidRevenue.Snapshot == null && _dmPendingFoundryPaidRevenue.OperatorSnapshot == null &&
                    _dmFoundryPaidSpot.Count == 0 && _dmFoundryOwnSettlements.Count == 0,
                    "approval rollback did not restore capital, registration, recruitment, lines, buyer balances or revenue");
                GD.Print("FAB APPROVAL finance rollback restored month=4");
            }
            finally { abort = false; }
            if (approvedLine == null) return [missing ?? "missing-positive-approval"];
            require(GameMonth == 4, "successful approval did not reach the Finance fault point");
            var abortedLine = approvedLine;
            var abortedDraw = approvedDraw;
            var abortedProposal = approvedProposal;
            approvedLine = null;
            require(StepIndustryMonth() && GameMonth == 5 && approvedLine == abortedLine && approvedDraw == abortedDraw &&
                approvedProposal != null && approvedProposal.FounderIds.SequenceEqual(abortedProposal.FounderIds),
                "retry did not reproduce the same company, draw, line and local founder IDs");
            for (int month = 6; month <= 9; month++)
                require(StepIndustryMonth() && GameMonth == month, "approval fixture failed to advance through construction");
            require(operatingShare, "commissioning month did not post an actual foundry operating receipt");
            CheckCommittedApproval();
            return [];
        }
        finally
        {
            StudioMonthPhaseCompleted -= ObservePhase;
            EcoDeviceSettlementProbe = null;
            KernelAfterFinanceProbe = null;
        }

        void ObservePhase(MonthClosePhase phase)
        {
            if (phase == MonthClosePhase.MarketPoolUpdate && GameMonth is 3 or 4 or 9)
            {
                var supplier = RegionalFoundries().Single(row => row.Id == site.Id);
                if (GameMonth == 9 && approvedLine != null)
                {
                    var line = HardwareDevelopment.EcoFoundries.Single(row => row == approvedLine);
                    int staffed = EcoFoundryLine.StaffedUnits(line.Units, EcoFabStaff(line.Owner));
                    require(staffed > 0 && EcoLineUnits(line) == staffed && supplier.EcoCapacity.Any(row =>
                        ReferenceEquals(row.Line, line) && row.Units == staffed), "commissioning must add staffed production capacity");
                    var studio = RivalStudio(PopulationById(line.Owner).Name);
                    decimal wallet = studio.Wallet.Available;
                    int voucherStart = studio.CashCompany.CashBook.Vouchers.Count;
                    decimal invoice = BuyFabProbeLot(supplier, names[0], laneZero: false, spot: true, operatingQuote);
                    decimal share = decimal.Floor(invoice * staffed / supplier.MonthlyUnits * .25m * 100m) / 100m;
                    operatingShare = share > 0 && studio.Wallet.Available - wallet == share &&
                        studio.CashCompany.CashBook.Vouchers.Skip(voucherStart).Count(row => row.Month == GameMonth &&
                            row.Kind == StudioCashKind.Contract && row.Source == "eco-foundry/" + line.Site && row.ExactAmount == share) == 1;
                    GD.Print($"FAB APPROVAL commissioned month={GameMonth} units={staffed} share={share}");
                    return;
                }
                if (GameMonth != 9)
                {
                    require(ReadDmFoundryPaidSpot(GameMonth).All(row => row.Site != site.Id), "controlled payments must precede natural site clearance");
                    decimal quote = GameMonth == 3 ? shortfallQuote : decisionQuote;
                    decimal total = 0m;
                    for (int order = 0; order < names.Length; order++)
                        total += BuyFabProbeLot(supplier, GameMonth == 3 ? names[0] : names[order], laneZero: false, spot: true, quote);
                    var fixture = ReadDmFoundryPaidSpot(GameMonth).Single(row => row.Site == site.Id);
                    require(fixture.PaidBatches == 3 && fixture.DistinctBuyers == (GameMonth == 3 ? 1 : 3) &&
                        fixture.SupplierInvoice == total && total == 3m * quote, "fixture did not actually settle the controlled transactions");
                }
            }
            else if (phase == MonthClosePhase.MarketDemand && GameMonth is 3 or 4)
            {
                var total = ReadDmFoundryPaidSpot(GameMonth).Single(row => row.Site == site.Id);
                decimal quote = GameMonth == 3 ? shortfallQuote : decisionQuote;
                require(total.SupplierInvoice >= 3m * quote && total.PaidBatches >= 3, "natural clearance lost fixture receipts");
                if (GameMonth == 3 && total.DistinctBuyers >= 3) missing = "negative-site-has-three-real-buyers";
                if (GameMonth == 4) require(total.DistinctBuyers >= 3, "public band must have at least three distinct paid buyers");
                expectedBand = FoundryPaidRevenueSnapshot.InvoiceBand(total.SupplierInvoice);
                GD.Print($"FAB APPROVAL settled month={GameMonth} paidBatches={total.PaidBatches} distinctBuyers={total.DistinctBuyers} invoice={total.SupplierInvoice}");
            }
            else if (phase == MonthClosePhase.MarketOrderFulfillment)
            {
                if (GameMonth is 3 or 4)
                {
                    var published = _dmPendingFoundryPaidRevenue.Snapshot.Rows.SingleOrDefault(row => row.Site == site.Id);
                    if (GameMonth == 3 && missing == null) require(published == null, "fewer than three distinct paid buyers published a row");
                    if (GameMonth == 4)
                    {
                        require(published != null && (published.SupplierInvoiceLower, published.SupplierInvoiceUpper) == expectedBand,
                            "three real buyers did not publish the expected anonymous band");
                        using var view = JsonDocument.Parse(JsonSerializer.Serialize(published));
                        require(view.RootElement.EnumerateObject().Select(x => x.Name).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(
                            new[] { "EffectiveSiteUnits", "Site", "SupplierInvoiceLower", "SupplierInvoiceUpper" }),
                            "published band exposed buyer or settlement identity");
                    }
                }
                if (approvedLine != null && GameMonth < approvedLine.Ready)
                    require(EcoLineUnits(HardwareDevelopment.EcoFoundries.Single(row => row == approvedLine)) == 0,
                        "construction contributed capacity before the commissioned month");
            }
        }

        void ReviewControlledPressure()
        {
            if (GameMonth is not (4 or 5) || missing != null) return;
            var development = HardwareDevelopment;
            var priorPressure = development.ReadPriorFoundryInquiryPressure(GameMonth);
            // The natural recovery loop will still consume the original stored pressure after this hook.
            if (priorPressure != null && priorPressure.Rows.Any(row => row.Site == site.Id))
            {
                missing = "controlled-site-has-natural-pressure";
                return;
            }
            var sites = FoundryMarketRules.Config.Value.Available(WorldTechnology.IsAvailable).ToDictionary(row => row.Id, StringComparer.Ordinal);
            var controlled = new FoundryInquiryPressureSnapshot(GameMonth - 1, [new(site.Id, 1, opportunityBand, true)]);
            var proposal = FreezeEcoFoundryProposals(controlled, sites).FirstOrDefault(row => row.Owner == 0);
            if (proposal == null)
            {
                missing = "local-founder-team-or-technology";
                return;
            }
            var visible = ReadPriorDmFoundryPaidRevenue(GameMonth, site.Id);
            require((visible == null) == (GameMonth == 4), "decision read the wrong observed month");
            decimal capitalRequired = 0m;
            EcoFoundryInvestmentEstimate estimate = default;
            if (visible != null)
            {
                var founders = VentureApplicants(AssetTalentDomain(EmpireKind.Fab), site.Region, founderIds: proposal.FounderIds.ToArray());
                if (founders.Length != proposal.FounderIds.Length || !CanHireVentureFounders(founders))
                {
                    missing = "approval-founders-unavailable";
                    return;
                }
                int added = EcoFoundryLine.StaffedUnits(proposal.Units, founders.Length);
                require(added > 0 && visible.EffectiveSiteUnits > 0, "public estimate requires positive site and staffed capacity");
                var office = new AIStudio { CashManager = this }.QuoteOffice(site.Region, founders.Length, GameMonth);
                decimal salary = founders.Sum(person => (decimal)person.Salary);
                decimal insurance = founders.Sum(person => (decimal)F19SocialInsurance(person.Salary, site.Region, GameMonth));
                decimal admin = CompanyOperatingRules.AdministrativeCosts(founders.Length, CurrentRegionalWageIndex(site.Region), listed: false, restructuringMonths: 0);
                decimal rent = (office.Full?.ExactRent ?? 0) + (office.Tail?.ExactRent ?? 0);
                decimal monthly = salary + insurance + admin + rent;
                decimal lineCost = (decimal)IndustryHardwareFactory.LinePrice(0, 1);
                decimal moveCost = (decimal)office.MoveCost;
                decimal construction = EcoFoundryBuildMonths * monthly;
                decimal operatingReserve = EcoFoundryOperatingMonths * monthly;
                decimal cashReserve = (decimal)CompetitorConfig.Value.Reserve(founders.Length);
                capitalRequired = decimal.Ceiling(lineCost + moveCost + operatingReserve + cashReserve);
                int sector = Array.IndexOf(IndustryCompetitorPopulation.VentureKinds, EmpireKind.Fab);
                int window = Industry.F22LastEquityClose;
                decimal capitalAvailable = MonthlyVenturePool(sector, GameMonth);
                int horizon = EcoFoundryInvestmentEstimate.MaximumOperatingMonths;
                var scenario = new EcoFoundryInvestmentScenario(visible.EffectiveSiteUnits, 0, added,
                    visible.SupplierInvoiceLower, 0m, lineCost, moveCost, construction, monthly, horizon);
                estimate = EcoFoundryInvestmentEstimate.Calculate(scenario);
                decimal totalCost = lineCost + moveCost + construction + horizon * monthly;
                decimal rawInvoiceThreshold = totalCost * (scenario.SiteCapacity + (decimal)added) / (.25m * added * horizon);
                var (minimumBand, nextBand) = FoundryPaidRevenueSnapshot.InvoiceBand(rawInvoiceThreshold);
                if (!EcoFoundryInvestmentEstimate.Calculate(scenario with { MonthlyBaselineSpotInvoices = minimumBand }).PaysBack)
                    minimumBand = nextBand;
                decimal minimumFixedQuote = decimal.Ceiling(minimumBand * 100m / names.Length) / 100m;
                var fixedQuoteBand = FoundryPaidRevenueSnapshot.InvoiceBand(names.Length * decisionQuote);
                GD.Print($"FAB APPROVAL estimate month={GameMonth} quote={decisionQuote} observed={proposal.ObservedMonth} publicBand=[{visible.SupplierInvoiceLower},{visible.SupplierInvoiceUpper}) siteUnits={scenario.SiteCapacity} proposedUnits={proposal.Units} founders={founders.Length} addedUnits={added} horizon={horizon}");
                GD.Print($"FAB APPROVAL costs line={lineCost} move={moveCost} salary={salary} insurance={insurance} admin={admin} rent={rent} monthly={monthly} construction={construction} horizonOperating={horizon * monthly} operatingReserve={operatingReserve} cashReserve={cashReserve} total={estimate.TotalCost}");
                GD.Print($"FAB APPROVAL returns monthlyShare={estimate.MonthlyIncrementalShare} lifetimeShare={estimate.LifetimeIncrementalShare} net={estimate.NetCashFlow} rawInvoiceThreshold={rawInvoiceThreshold} minimumBand={minimumBand} minimumFixedQuote={minimumFixedQuote} fixtureOnlyBand=[{fixedQuoteBand.Lower},{fixedQuoteBand.Upper}) fundingWindow={window} capitalRequired={capitalRequired} capitalAvailable={capitalAvailable} capitalHeadroom={capitalAvailable - capitalRequired}");
                if (sector < 0 || window <= 0 || Industry.CapitalWindow is not { } book || book.Close != window ||
                    book.Year != Industry.F22EquityPoolYear || capitalRequired > capitalAvailable || capitalRequired > int.MaxValue)
                {
                    missing = "approval-real-funding-window-shortfall";
                    return;
                }
                require(estimate.PaysBack == (visible.SupplierInvoiceLower >= minimumBand), "fixed quote boundary disagrees with production estimate");
                if (decisionQuote == approvalQuote && (decisionQuote < minimumFixedQuote || !estimate.PaysBack))
                {
                    missing = "approval-fixed-quote-below-payback-boundary";
                    return;
                }
                if (decisionQuote == shortfallQuote)
                    require(!estimate.PaysBack, "original quote must retain the observed public payback shortfall");
            }
            string before = CaptureResources();
            int priorDraws = Industry.CapitalWindow?.Draws.Count ?? 0;
            decimal priorSpent = Industry.F22EquityPoolSpent[ventureRound];
            _ecoFoundryFirstRejection = null;
            var line = ReviewEcoFoundryProposal(proposal, sites[site.Id]);
            require(ReferenceEquals(priorPressure, development.ReadPriorFoundryInquiryPressure(GameMonth)),
                "controlled review modified the naturally sealed pressure");
            if (line == null)
            {
                require(before == CaptureResources(), "rejected application changed F22 capital, hires, permanent company numbers or build lines");
                GD.Print($"FAB APPROVAL rejected month={GameMonth} reason={_ecoFoundryFirstRejection}");
                if (GameMonth == 4 && _ecoFoundryFirstRejection == "public_revenue_unavailable") hideObserved = true;
                else if (GameMonth == 5 && decisionQuote == shortfallQuote && _ecoFoundryFirstRejection == "public_payback_shortfall")
                    throw new FabApprovalShortfallObserved();
                else missing = "approval-" + (_ecoFoundryFirstRejection ?? "unclassified");
                return;
            }
            require(GameMonth == 5 && hideObserved && decisionQuote == approvalQuote && estimate.PaysBack,
                "startup was admitted without a public band that covers its costs");
            approvedLine = line;
            approvedProposal = proposal;
            approvedDraw = Industry.CapitalWindow.Draws.Single(row => row.Startup && row.CompanyId == line.Owner && row.Month == GameMonth);
            var company = PopulationById(line.Owner);
            var studio = RivalStudio(company.Name);
            var roster = Recruitment.Roster(company.Name);
            require(Industry.CapitalWindow.Draws.Count == priorDraws + 1 && approvedDraw.Round == CompanyEquityRound.Venture &&
                Industry.F22EquityPoolSpent[ventureRound] - priorSpent == approvedDraw.Amount && approvedDraw.Amount == capitalRequired &&
                company.Founded == GameMonth && company.ParentId == -1 && company.RegisteredOffice?.Region == site.Region &&
                roster.Select(person => person.Id).Order().SequenceEqual(proposal.FounderIds) &&
                roster.All(person => CareerApplicantRegion(person) == site.Region) && EcoFabStaff(line.Owner) == roster.Count &&
                line.Ready == GameMonth + 4 && line.Paid == 44_000m && line.Site == site.Id && line.Coverage == null,
                "approval did not reconcile the single F22 draw, registered company, actual local hires and four-month build");
            CheckCommittedApproval();
            GD.Print($"FAB APPROVAL approved month={GameMonth} company={line.Owner} draw={approvedDraw.Amount} ready={line.Ready}");
        }

        void CheckCommittedApproval()
        {
            var studio = RivalStudio(PopulationById(approvedLine.Owner).Name);
            var vouchers = studio.CashCompany.CashBook.Vouchers;
            require(HardwareDevelopment.EcoFoundries.Count(row => row.Owner == approvedLine.Owner && row == approvedLine) == 1 &&
                Industry.CapitalWindow.Draws.Count(row => row == approvedDraw) == 1 &&
                vouchers.Count(row => row.Month == 5 && row.Kind == StudioCashKind.PaidIn && row.ExactAmount == approvedDraw.Amount) == 1 &&
                vouchers.Count(row => row.Month == 5 && row.Kind == StudioCashKind.Investment &&
                    row.Source == "eco-foundry/" + site.Id && row.ExactAmount == -44_000m) == 1,
                "approval must post exactly one startup draw, paid-in voucher, investment and line");
        }

        string CaptureResources() => JsonSerializer.Serialize(new
        {
            Register = Industry.CompanyRegister.Companies,
            Industry.F22EquityPoolSpent,
            Draws = Industry.CapitalWindow?.Draws,
            Lines = HardwareDevelopment.EcoFoundries,
            Hires = Population.Active.OrderBy(company => company.Id).Select(company => new
            {
                company.Id,
                Roster = Recruitment.Roster(company.Name).Select(person => person.Id).Order()
            }),
            LocalApplicants = VentureApplicants(AssetTalentDomain(EmpireKind.Fab), site.Region).Select(person => person.Id)
        });

        decimal[] BuyerWallets() => names.Select(name => RivalStudio(name).Wallet.Available).ToArray();
        void FailAfterFunding()
        {
            if (abort && approvedLine != null) throw new FabApprovalAbort();
        }
    }
}
#endif
