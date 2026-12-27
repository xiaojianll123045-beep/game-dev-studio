#if DEBUG
using System;
using System.Linq;

public partial class GameManager
{
    internal object RunRivalFirstOsRetailRegression()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("first OS retail: " + reason);
        }

        const int month = 109, id = 37, units = 1_000_000;
        GameMonth = month;
        // The fixture is injected mid-career; use the production month-open ledger before quoting.
        OpenRegionalHardwareMonth();
        var studio = FundPopulationStartup(EmpireKind.Hardware, null, "QA Retail Monitor Manufacturer", 32, null, 12_000_000);
        Check(studio != null, "fixture business absent");
        AddRival(studio, "silicon", "hardware", id - 1, CalendarYearAt(month));
        var firm = FindRivalFirm(studio.Name);
        var model = new IndustryHardwareProduct { Id = id, Name = "QA Open Cartridge Board", ShippedUnits = units,
            Blueprint = new() { Form = IndustryDevice.Home, Architecture = 1, Memory = 1, Price = 120 } };
        firm.Manufacturing = new();
        firm.Manufacturing.Models.Add(model);
        var hardware = RivalRegionalModel(firm, model);
        var owner = RivalTechCompany(studio.Name);
        var company = CompetitorAI.IndustryStudioId(studio);
        var region = StudioOfficeRegion(studio) ?? HomeRegion;
        var foreign = RegionalMarket.Regions.First(x => x != region);
        string channelOwner = B04SoftwareChannelOwner(studio);
        bool localBook = Empire.Markets.ContainsKey(region), foreignBook = Empire.Markets.ContainsKey(foreign);
        bool localChannel = MarketChannelOpen(channelOwner, MarketChannelKind.Software, region, month, region);
        bool foreignChannel = MarketChannelOpen(channelOwner, MarketChannelKind.Software, foreign, month, region);
        Check(channelOwner != null && localBook && foreignBook && localChannel && !foreignChannel,
            $"regional fixture invalid: local={region}/{localBook}/{localChannel} foreign={foreign}/{foreignBook}/{foreignChannel} owner={channelOwner}");
        var board = OsTargetFromBlueprint(hardware, model.Blueprint);
        int year = CalendarYearAt(month);
        const int firstSale = month + 12;
        OsProjectProposal Proposal(double yearCost = 80_000, OsHardwareTarget target = null, OsLicensePolicy policy = OsLicensePolicy.Retail) =>
            new() { Id = "qa-retail-monitor", Name = "QA Retail Monitor", TargetHardware = target ?? board,
                Architecture = OsArchitecture.Monitor, Scale = OsProjectScale.Small, Quality = new(50, 50, 50, 50, 50),
                License = FixF12RivalOsPrices.LaunchLicense(policy, board.Kind), CostPerPersonYear = yearCost };
        Check(PopulationDeviceMaker(firm) && FixF12OsRules.HardwareShortfall(OsArchitecture.Monitor, false, board) == 0,
            "fixture must be an operating manufacturer with an actually compatible board");
        RecordRivalShipment(firm, id - 1, units, units, 0, 1);
        RecordHardwareSystemRetail(model, hardware, owner, region, "retail", units, 1, 120);
        var rows = HardwareDevelopment.HardwareSystemSales;
        int index = rows.FindLastIndex(x => x.HardwareId == hardware && x.HardwareOwner == owner);
        Check(index >= 0 && rows[index].SystemId == null && OsProjects.OemAgreements.Count == 0 &&
            OsProjects.Products.All(os => os.CompanyId != company), "fixture must start with actual bare retail and no OEM/own OS");
        var receipt = rows[index];
        decimal beforeLease = studio.Wallet.Available;
        decimal leasePayment = QuoteStudioHiringOffices(studio, 0).MoveCost;
        HouseStudioRoster(studio, month);
        decimal balance = studio.Wallet.Available;
        var extraHireOffice = QuoteStudioHiringOffices(studio, 1);
        Check(leasePayment > 0 && balance == beforeLease - leasePayment && studio.OfficeRent > 0 &&
            studio.OfficeSeats.GetValueOrDefault() > studio.EmployeeCount && extraHireOffice == default &&
            studio.CashCompany.CashBook.Vouchers.Any(v => v.Month == month && v.Source == "office_move" && v.ExactAmount == -leasePayment),
            $"office payment or capacity mismatch: before={beforeLease} payment={leasePayment} remaining={balance} extraHire={extraHireOffice}");
        int projects = OsProjects.Projects.Count;
        int saleRows = rows.Count;
        var proposal = Proposal();
        var positive = QuoteRivalFirstOsRetail(studio, proposal, firstSale);
        decimal revenueUpperBound = receipt.Units * (decimal)proposal.License.UnitFee / 2;
        Godot.GD.Print(FormattableString.Invariant($"QA_FIRST_OS_RETAIL month={month} firstSale={firstSale} region={region} localBook={localBook} localChannel={localChannel} foreign={foreign} foreignBook={foreignBook} foreignChannel={foreignChannel} quoteExists={positive.HasValue} benefit={positive?.Benefit} workingCapital={positive?.WorkingCapital} upperBound={revenueUpperBound} leasePayment={leasePayment} beforeLease={beforeLease} remaining={balance}"));
        Check(positive.HasValue, "same-board bare stock on an open regional channel returned no quote");
        Check(positive.Value.Benefit > 80_000m, $"local retail benefit too low: {positive.Value.Benefit}");
        Check(positive.Value.WorkingCapital == 0m, $"local route added working capital: {positive.Value.WorkingCapital}");
        Check(positive.Value.Benefit <= revenueUpperBound, $"retail benefit exceeded invoice bound: {positive.Value.Benefit} > {revenueUpperBound}");
        Check(QuoteRivalFirstOsRetail(studio, proposal, month + 48) is { } delayed && delayed.Benefit < positive.Value.Benefit &&
            QuoteRivalFirstOsRetail(studio, proposal, month + 300) == null,
            "delivery delay must lower remaining demand and not reuse retired devices");
        Check(QuoteRivalFirstOsRetail(studio, Proposal(target: board with { CpuFamily = "wrong-isa" }), firstSale) == null &&
            QuoteRivalFirstOsRetail(studio, Proposal(policy: OsLicensePolicy.FirstPartyPreinstall), firstSale) == null,
            "wrong ISA or no paid retail offer");
        void Reject(IndustryHardwareSystemSale replacement, string reason)
        {
            rows[index] = replacement;
            try { Check(QuoteRivalFirstOsRetail(studio, proposal, firstSale) == null, reason); }
            finally { rows[index] = receipt; }
        }
        Reject(receipt with { Units = 1 }, "too few units to generate a sale");
        Reject(receipt with { HardwareId = hardware + "/other" }, "wrong model with the same form");
        Reject(receipt with { HardwareOwner = "another-firm" }, "other maker's private shipment");
        Reject(receipt.WithInstall("installed", 1, month, units, null), "already installed devices");
        Reject(receipt with { Month = month + 1 }, "future shipment");
        Reject(receipt with { Region = foreign }, "no currently paid software channel");

        _recruitment = new TalentMarket(198UL);
        var roster = RivalResearchRoster(studio, TalentMarketDomain.Systems).Where(person => F19Work(person).Course == null).ToArray();
        Check(F19RivalTeamWork(RivalProductKind.OperatingSystem, roster, null) <= 0, "fixture must take the hiring path");
        Check(OsProjects.TryQuoteRelease(company, proposal, year, out var release), "retail release work could not be quoted");
        var preview = new TalentVacancy(0, studio.Name, TalentMarketDomain.Systems, 0, TalentProgression.MaximumRank,
            1, int.MaxValue, 100, month - TalentMarket.OfferMonths, false, true);
        const int fixedHireFees = TalentMarket.PostingFee + TalentMarket.OfferFee;
        int supportMonths = FixF12OsRules.Balance.RivalFundingMonths;
        decimal work = (decimal)release.RequiredPersonYears * 12m;
        decimal support = (decimal)OsProjectState.DefaultPlayerMaintenance(release.RequiredPersonYears, proposal.CostPerPersonYear)
            .MonthlyPersonYears * supportMonths * 12m;

        (int SaleMonth, int Cap, bool OtherTermsMet, bool AttractionMet, decimal Reserve) TraceApplicant(TalentApplicant person)
        {
            Check(Recruitment.Matches(preview, month).Single().Id == person.Id, "expected only the specified Systems candidate");
            decimal output = F19RivalTeamWork(RivalProductKind.OperatingSystem, [person], null);
            Check(output > 0, "candidate produces no Systems work");
            int buildMonths = (int)Math.Ceiling(work / output);
            int saleMonth = month + buildMonths + 2;
            var retail = QuoteRivalFirstOsRetail(studio, proposal, saleMonth);
            Check(retail.HasValue, $"missing retail return at candidate rank={person.Rank} saleMonth={saleMonth}");
            var trade = retail.Value;
            int payrollMonths = Math.Max(3, buildMonths + supportMonths);
            decimal limit = Math.Min(balance - trade.WorkingCapital, trade.Benefit);
            decimal PayWithInsurance(int salary)
            {
                float pay = studio.QuotedSalary(salary, IndustryDepartment.Research);
                return (decimal)pay + (decimal)F19SocialInsurance(pay, region, month);
            }
            decimal Cost(int salary) => fixedHireFees + extraHireOffice.MoveCost + payrollMonths * extraHireOffice.Rent +
                Math.Max((work + support) * LanguageResearchNumbers.PersonMonthCost(salary), payrollMonths * PayWithInsurance(salary));
            int cap = 0, upper = (int)Math.Min(int.MaxValue, Math.Max(0m, limit / payrollMonths));
            while (cap < upper)
            {
                int mid = cap + (int)(((long)upper - cap + 1) / 2);
                if (Cost(mid) < limit) cap = mid;
                else upper = mid - 1;
            }
            int attraction = Math.Min(100, MarketAttraction(TalentMarketDomain.Systems, cap, studio) + 20);
            int threshold = 30 + 10 * (person.Rank / 3);
            int marketWage = MarketWage(person, region);
            int offer = Recruitment.QuoteOffer(preview with { WageCap = cap, Attraction = attraction }, person, marketWage);
            decimal firstThree = fixedHireFees + extraHireOffice.MoveCost + 3 * (extraHireOffice.Rent + PayWithInsurance(cap));
            decimal reserve = trade.WorkingCapital + Math.Max(0m, Cost(cap) - firstThree);
            decimal remaining = balance - reserve;
            decimal? required = WorkforceRequiredCash(studio, new WorkforceOpportunity(3, remaining, 0m),
                TalentMarketDomain.Systems, cap, fixedHireFees);
            bool wageMet = cap >= Math.Max(offer, marketWage);
            bool canFund = CanFundSystemsOffer(studio, cap, reserve, fixedHireFees);
            Godot.GD.Print(FormattableString.Invariant($"QA_FIRST_OS_APPLICANT rank={person.Rank} output={output} work={work} support={support} buildMonths={buildMonths} firstBenefit={saleMonth} payrollMonths={payrollMonths} benefit={trade.Benefit} budget={limit} marketWage={marketWage} offer={offer} wageCap={cap} attraction={attraction} threshold={threshold} wageMet={wageMet} projectCost={Cost(cap)} reserve={reserve} remaining={remaining} required={required} canFund={canFund}"));
            return (saleMonth, cap, wageMet && canFund, attraction >= threshold, reserve);
        }

        var senior = Recruitment.AddReleased(new TalentApplicant(0, "QA Retail Senior Systems", TalentMarketDomain.Systems, 14, 100, 0, month,
            month, TalentSource.Released, Specialty: 1) { Region = region }, month);
        var seniorTerms = TraceApplicant(senior);
        Check(seniorTerms.OtherTermsMet && !seniorTerms.AttractionMet &&
            !TryQuoteRivalNativeOsInvestment(studio, firm, model, proposal, year, balance, out _),
            "rank-14 candidate must be rejected on attraction with otherwise fundable terms");
        Recruitment.DropApplicant(senior.Id);

        var applicant = Recruitment.AddReleased(new TalentApplicant(0, "QA Retail Systems", TalentMarketDomain.Systems, 11, 60, 0, month,
            month, TalentSource.Released, Specialty: 1) { Region = region }, month);
        var candidateTerms = TraceApplicant(applicant);
        Check(TryQuoteRivalNativeOsInvestment(studio, firm, model, proposal, year, balance, out var investment) &&
            candidateTerms.OtherTermsMet && candidateTerms.AttractionMet && investment.Work == work &&
            investment.Hire?.Count == 1 && investment.Hire.ContainsKey(applicant.Id),
            "no-OEM opportunity must fund the sole rank-11 candidate through the hiring path");
        var funded = investment.Hire[applicant.Id];
        int candidateSaleMonth = funded.FirstBenefitMonth;
        Check(candidateSaleMonth == candidateTerms.SaleMonth && funded.WageCap == candidateTerms.Cap && funded.Reserve == candidateTerms.Reserve,
            "accepted hiring quote disagrees with candidate delivery, wage cap or reserve");
        Check(!TryQuoteRivalNativeOsInvestment(studio, firm, model, proposal, year, 1m, out _), "insufficient cash admitted");

        long lossUnits = 0;
        decimal lossBenefit = 0;
        try
        {
            // Change only the known bare-device cohort. Find a positive forecast below fixed fees,
            // at the same candidate-specific delivery date used by the production investment gate.
            long low = 1, high = receipt.Units - 1;
            while (low <= high)
            {
                long count = low + (high - low) / 2;
                rows[index] = receipt with { Units = count };
                var quote = QuoteRivalFirstOsRetail(studio, proposal, candidateSaleMonth);
                if (quote is not { Benefit: > 0 } priced) { low = count + 1; continue; }
                if (priced.Benefit >= fixedHireFees) { high = count - 1; continue; }
                Check(balance - priced.WorkingCapital > fixedHireFees, "loss control has insufficient cash even for fixed fees");
                lossUnits = count;
                lossBenefit = priced.Benefit;
                break;
            }
            Check(lossUnits > 0 && lossBenefit > 0 && lossBenefit < fixedHireFees,
                "could not isolate positive retail demand below unavoidable hiring fees");
            Check(!TryQuoteRivalNativeOsInvestment(studio, firm, model, proposal, year, balance, out _),
                "cash-funded retail opportunity was admitted despite benefit below fixed hiring fees");
        }
        finally { rows[index] = receipt; }
        Check(studio.Wallet.Available == balance && OsProjects.Projects.Count == projects && rows.Count == saleRows &&
            rows[index] == receipt && OsProjects.OemAgreements.Count == 0 && !TechAvailability.IsSystemAvailable(proposal.Id),
            "read-only forecast minted cash, a contract, project, shipment or OS");
        return new { month, firstSale, hardware, owner, units, benefit = positive.Value.Benefit, workingCapital = positive.Value.WorkingCapital,
            work = investment.Work, candidateSaleMonth, funded.WageCap, funded.Reserve, lossUnits, lossBenefit, fixedHireFees, noOem = true, noPosting = true, rejected = 12 };
    }
}
#endif
