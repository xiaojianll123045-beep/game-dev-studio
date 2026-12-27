using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
#if DEBUG
    // Test-owned, one-shot registration. The callback is consumed before invocation.
    internal (string Firm, Func<int, string, int, double, bool> BeforeDebit)? F13SecondKitDebitQa { get; set; }
#endif

    private void TransferRivalKitStock(IndustryHardwareProduct model, IndustryRivalFirm firm, int capacity)
    {
        var book = model.F13Components;
        int maximum = Math.Min(book.Desired, capacity);
        if (maximum <= 0 || model.Retired || model.Runout) return;
        var sources = firm.Manufacturing.Models.OrderBy(source => source.Id).ToArray();
        foreach (bool memory in new[] { true, false }) {
            if (!memory && model.Blueprint.Medium == IndustryMedium.Digital) continue;
            int missing = Math.Max(0, maximum - book.Stock(memory));
            foreach (var source in sources) {
                if (missing == 0) break;
                int units = Math.Min(missing, TransferableAssemblyStock(source, model, memory, source.Id != firm.ModelQuarter + 1));
                if (units == 0) continue;
                var donor = source.F13Components;
                MoveAssemblyStock(source, model, memory, units,
                    preserveSourceOrder: donor.LastMonth < GameMonth || donor.Due > GameMonth);
                missing -= units;
            }
        }
    }

    private void BalanceRivalComponentKit(IndustryHardwareProduct model, string region, IndustryRivalFirm firm,
        AIStudio studio, int effectiveCapacity, IndustryHardwareQuote quote)
    {
        var book = model.F13Components;
        int maximum = Math.Min(book.Desired, effectiveCapacity);
#if DEBUG
        string annualId = TracedAnnualFactory(firm);
#endif
        if (maximum <= 0 || model.Retired || model.Runout) {
            book.CloseRivalConsignment(GameMonth, effectiveCapacity, model.StockTarget);
#if DEBUG
            if (annualId != null) TraceAnnualFactory(annualId, model.Id, "component-kit", new {
                demand = book.Desired, effectiveCapacity, maximum, target = 0,
                firstReject = book.Desired <= 0 ? "no_demand" : effectiveCapacity <= 0 ? "no_capacity" : model.Retired ? "retired" : "runout",
                firstPeriodFoundryEstimate = (decimal?)null, memoryPurchase = (object)null, mediaPurchase = (object)null });
#endif
            return;
        }
        bool digital = model.Blueprint.Medium == IndustryMedium.Digital;

        int months = HardwareEngineeringBalance.Int("f13ComponentContractMonths");
        bool hasMemory = book.Contracts.Any(contract => contract.Memory);
        bool hasMedia = book.Contracts.Any(contract => !contract.Memory);
        double rigidReserve = RivalComponentCashReserve(studio, firm);
        var (covered, coveredCost, offers, referenceOffers) = RivalComponentFoundryOffers(firm, model, region, maximum, quote);
        var opening = studio.Wallet;
        int[] Schedule(int units) => FixF13ComponentKitPlan.BuildSchedule(units, GameMonth, months, book.Memory, book.Media, digital, book.Contracts);
        int MemoryGap(int[] schedule) => hasMemory ? 0 : FixF13ComponentKitPlan.MonthlyGap(schedule, book.Memory, true, GameMonth, book.Contracts);
        int MediaGap(int[] schedule) => digital || hasMedia ? 0 : FixF13ComponentKitPlan.MonthlyGap(schedule, book.Media, false, GameMonth, book.Contracts);
        decimal? Estimate(int units) {
            int first = Schedule(units)[0];
            decimal? spot = FixF13ComponentKitPlan.FirstPeriodScenarioCost(first, covered, offers, referenceOffers);
            return spot + coveredCost(Math.Min(first, covered));
        }
        double Fee(bool memory, int monthly) => monthly == 0 ? 0 :
            QuoteComponentContract(model, memory, monthly, region, opening.Balance).Cost;
        bool Fits(int units, decimal foundry, bool exact) {
            var schedule = Schedule(units);
            int memoryGap = MemoryGap(schedule), mediaGap = MediaGap(schedule);
            double reserve = rigidReserve + (double)foundry;
            double memoryFee = Fee(true, memoryGap), mediaFee = Fee(false, mediaGap);
            return exact
                ? FixF13ComponentKitPlan.Preflight(opening, reserve, memoryFee, mediaFee, out bool blocked) && !blocked
                : FixF13ComponentKitPlan.WithinBudget(opening, reserve, memoryFee, mediaFee);
        }

        int target = FixF13ComponentKitPlan.LargestBudgetedTarget(maximum, Estimate,
            (units, cost) => Fits(units, cost, false), (units, cost) => Fits(units, cost, true));
        var targetSchedule = Schedule(target);
        int memoryUnits = MemoryGap(targetSchedule), mediaUnits = MediaGap(targetSchedule);
#if DEBUG
        object memoryPurchase = null, mediaPurchase = null;
        bool memorySigned = false, secondDebitQaTriggered = false;
        bool Pay(bool memory, double fee) {
            if (!memory && memorySigned && SteamManager.QaIsolationActive &&
                F13SecondKitDebitQa is { } injection && injection.Firm == IndustryReplay.StudioKey(firm.Name)) {
                F13SecondKitDebitQa = null;
                secondDebitQaTriggered = true;
                if (!injection.BeforeDebit(GameMonth, injection.Firm, model.Id, fee)) return false;
            }
            return PayFactory(studio, fee);
        }
#endif
        bool Sign(bool memory, int quantity) {
#if DEBUG
            object purchase = null;
            int? voucherStart = annualId == null ? null : studio.CashCompany?.CashBook?.Vouchers.Count;
#endif
            bool signed = SignComponentContract(model, memory, quantity, region, studio.Money,
#if DEBUG
                fee => Pay(memory, fee), annualId == null ? null : data => purchase = data
#else
                fee => PayFactory(studio, fee)
#endif
                );
#if DEBUG
            if (memory) memorySigned = signed;
            if (annualId != null) {
                var result = new { quantity, purchase, signed,
                    vouchers = AnnualComponentVouchers(studio, voucherStart), contract = signed ? book.Contracts[^1] : null };
                if (memory) memoryPurchase = result;
                else mediaPurchase = result;
            }
#endif
            return signed;
        }
        // Any failure after joint preflight aborts the enclosing industry month transaction.
#if DEBUG
        void TraceKit(string reject) {
            if (annualId == null) return;
            TraceAnnualFactory(annualId, model.Id, "component-kit", new { demand = book.Desired, effectiveCapacity, maximum, target, covered,
                targetSchedule, visibleOffers = offers.Count, referenceOffers = referenceOffers.Count, memoryUnits, mediaUnits,
                rigidReserve, openingCash = opening.Available, openingMoney = opening.Balance,
                firstPeriodFoundryEstimate = target > 0 ? Estimate(target) : null,
                usesReferenceOffer = target > 0 && FixF13ComponentKitPlan.FirstPeriodCost(targetSchedule[0], covered, offers) == null,
                firstReject = reject, secondDebitQaTriggered, memoryPurchase, mediaPurchase,
                after = AnnualComponentStock(book), walletAfter = studio.Wallet.Available });
        }
        try { FixF13ComponentKitPlan.Commit(memoryUnits, mediaUnits, Sign); }
        catch { TraceKit("commit_failed_month_rollback"); throw; }
        book.CloseRivalConsignment(GameMonth, effectiveCapacity, model.StockTarget);
        TraceKit(target != 0 ? null : Estimate(1) == null ? "no_foundry_estimate" : "no_affordable_kit");
#else
        FixF13ComponentKitPlan.Commit(memoryUnits, mediaUnits, Sign);
        book.CloseRivalConsignment(GameMonth, effectiveCapacity, model.StockTarget);
#endif
    }

    private double RivalComponentCashReserve(AIStudio studio, IndustryRivalFirm firm)
    {
        var payroll = studio.Payroll;
        decimal due = (payroll?.WageBalance ?? 0) + (payroll?.RentBalance ?? 0) +
            (payroll?.F19SocialInsuranceDue ?? 0) + (payroll?.AdministrationDue ?? 0);
        if ((payroll?.BilledMonth ?? -1) < GameMonth) {
            var (wages, insurance) = QuoteUnbilledRivalPayroll(studio, GameMonth);
            due += wages + insurance + (decimal)studio.OfficeRent + RivalCompanyAdministration(studio);
        }
        due += (decimal)Math.Max(0, CourtTradeDue(firm.Manufacturing));
        // CloseFactoryMinimum already moved unpaid minimums into PenaltyDue.
        return (double)due;
    }

    private (int Covered, Func<int, decimal> CoveredCost, List<FixF13ComponentKitPlan.SpotOffer> Offers,
        List<FixF13ComponentKitPlan.SpotOffer> ReferenceOffers) RivalComponentFoundryOffers(
        IndustryRivalFirm firm, IndustryHardwareProduct model, string destination, int maximum, IndustryHardwareQuote quote)
    {
        var offers = new List<FixF13ComponentKitPlan.SpotOffer>();
        var referenceOffers = new List<FixF13ComponentKitPlan.SpotOffer>();
        Func<int, decimal> coveredCost = _ => 0;
        bool assembly = model.Blueprint.ChipId != null;
        if (!assembly && !MaskFits(model.Blueprint)) return (0, coveredCost, offers, referenceOffers);

        var foundries = RegionalFoundries();
        int lane = B08FoundryLane(model, FoundryProcess(model.Blueprint));
        int covered = 0;
        int firstMonth = GameMonth + 1;
        if (!assembly && quote.Foundry.GoodPerWafer > 0 && firm.Manufacturing.Contract is { } contract &&
            contract.Model == model.Id && contract.Start <= firstMonth && firstMonth < contract.End) {
            var supplier = foundries.FirstOrDefault(site => site.Id == contract.Foundry);
            if (supplier != null && contract.Unit > 0) {
                covered = Math.Min(maximum, B08FoundryDeliverable(supplier, B08FoundryLane(model, contract.Process),
                    firstMonth, contract.Monthly));
                decimal unit = F21FoundryUnit(supplier.Region, (decimal)contract.Unit, contract.ForeignUnit, GameMonth);
                coveredCost = LandedCost(supplier, unit, (decimal)contract.DepositRate);
            }
        }
        if (assembly || OwnRivalFab(firm)) {
            int contracted = covered;
            var contractedCost = coveredCost;
            int own = assembly ? maximum : quote.Wafer.GoodPerWafer <= 0 ? 0 : maximum;
            if (!assembly && model.Blueprint.Asic && own > 0) {
                string owner = RivalTechCompany(firm.Name);
                double waferCapacity = F15ChipRules.WaferCapacity(ChipFabTier(owner), model.Blueprint.Process);
                own = B08WholeUnits(Math.Min(waferCapacity, SiliconOwnedAvailable(owner, waferCapacity, firstMonth)),
                    quote.Wafer.GoodPerWafer);
            }
            decimal ownUnit = (decimal)quote.FabInvoice;
            covered = (int)Math.Min(maximum, (long)covered + (ownUnit > 0 ? own : 0));
            coveredCost = units => contractedCost(Math.Min(units, contracted)) + Math.Max(0, units - contracted) * ownUnit;
            return (covered, coveredCost, offers, referenceOffers);
        }
        if (covered >= maximum || quote.Foundry.GoodPerWafer <= 0) return (covered, coveredCost, offers, referenceOffers);

        double load = B08FoundryLoad(quote.Foundry);
        double packages = 1 + SiliconCutRatio(model, quote.Foundry);
        var priced = new List<(string Id, int Visible, int Reference, Func<int, decimal> Payment)>();
        foreach (var supplier in foundries) {
            double operating = Math.Clamp(1 - FoundryOutage(supplier, GameMonth), 0, 1);
            int reference = Math.Min(maximum - covered, B08FoundryUnits(
                Math.Min(supplier.MonthlyUnits, B08FoundryNodeCapacity(supplier, lane)) * operating, load));
            reference = Math.Min(reference, B08FoundryUnits(SiliconPackagingCapacity(supplier, lane), packages));
            if (reference <= 0) continue;
            int available = B08RemainingSpotUnits(supplier, GameMonth, lane, load, packageLoad: packages);
            decimal spot = SiliconSpotPrice(model, supplier, (decimal)(quote.FoundryInvoice * supplier.PriceFactor));
            if (spot <= 0) continue;
            decimal unit = F21FoundryUnit(supplier.Region, spot,
                F21SpotForeignUnit(supplier.Region, destination, spot, GameMonth), GameMonth);
            priced.Add((supplier.Id, available, reference, LandedCost(supplier, unit, 0)));
        }
        foreach (var supplier in priced.Where(row => row.Visible > 0)
            .OrderBy(row => row.Payment(Math.Min(row.Visible, maximum - covered)) / Math.Min(row.Visible, maximum - covered))
            .ThenBy(row => row.Id, StringComparer.Ordinal))
            offers.Add(new(supplier.Visible, supplier.Payment));
        foreach (var supplier in priced.OrderBy(row => row.Payment(row.Reference) / row.Reference)
            .ThenBy(row => row.Id, StringComparer.Ordinal))
            referenceOffers.Add(new(supplier.Reference, supplier.Payment));
        return (covered, coveredCost, offers, referenceOffers);

        Func<int, decimal> LandedCost(RegionalFoundry supplier, decimal unit, decimal prepaidShare) {
            var (portFee, _) = FoundryPort(model, supplier, GameMonth);
            return units => {
                if (units <= 0) return 0;
                decimal invoice = units * unit;
                var (duty, freight) = FoundryLanding(destination, supplier.Region, invoice, model.Blueprint, true);
                return invoice * (1 - prepaidShare) + duty + freight + portFee + F21InputVat(destination, supplier.Region, invoice, duty);
            };
        }
    }
}
