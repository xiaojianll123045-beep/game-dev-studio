using System;
using System.Collections.Generic;
using System.Linq;

internal static class IndustryHardwareFactory
{
    internal static double LinePrice(int count, int process) => Math.Round(44000 * Math.Pow(1.32, count) * Math.Pow(1.55, process - 1));

    internal static int FundBatch(int requested, double unitCost, double balance, Func<double, bool> pay)
    {
        if (requested <= 0 || !(unitCost > 0) || !(balance >= unitCost)) return 0;
        int units = (int)Math.Min(requested, Math.Floor(balance / unitCost));
        return units > 0 && pay(units * unitCost) ? units : 0;
    }

    internal static int OwnLead => IndustryHardwareDesign.LeadMonths(IndustryBid.Economy);
    internal static int FoundryLead(IndustryBid bid, int delay) => IndustryHardwareDesign.LeadMonths(bid) + delay;
    internal static double WaferStarts(int units, HardwareEngineeringWafer wafer) => units / Math.Max(.001, wafer.GoodPerWafer);
    internal static double ContractBalancePerUnit(double unit, double depositRate) => unit * (1 - depositRate);

    internal readonly record struct FoundryIntake(long Units, decimal Invoice, decimal UnitMonths)
    {
        internal FoundryIntake WithArrival(IndustryHardwareLot lot, int month) => lot.FoundryPurchase is {} purchase
            ? new(Units + lot.Units, Invoice + purchase.Invoice, UnitMonths + (decimal)lot.Units * (month - purchase.OrderedMonth))
            : this;
    }

    // The lead starts when the run is funded. A reserved unit carries its full prepaid basis.
    internal static void QueuePaidLot(IndustryHardwareProduct p, int month, int lead, int units, double unitBasis,
        bool ownLine = false, HardwareEngineeringWafer binWafer = null, double componentBasis = 0, decimal? supplierInvoice = null, string origin = null, string clearedRegion = null,
        double b08PerDieRoyalty = 0) =>
        p.InTransit.Add(PaidLot(p, month, lead, units, unitBasis, ownLine, binWafer, componentBasis, supplierInvoice, origin, clearedRegion, b08PerDieRoyalty));

    internal static IndustryHardwareLot PaidLot(IndustryHardwareProduct p, int month, int lead, int units, double unitBasis,
        bool ownLine = false, HardwareEngineeringWafer binWafer = null, double componentBasis = 0, decimal? supplierInvoice = null, string origin = null, string clearedRegion = null,
        double b08PerDieRoyalty = 0)
    {
        int due = month + lead;
        double invoice = units * unitBasis;
        double fullBasis = invoice + componentBasis;
        double basis = binWafer == null || p.Blueprint.ChipId != null ? fullBasis : p.BinBook.Split(month, due, units, fullBasis, p.Blueprint, binWafer, b08PerDieRoyalty);
        return new(due, units, basis) {
            OwnLine = ownLine, Origin = origin, ClearedRegion = clearedRegion,
            LearningWafers = binWafer is { GoodPerWafer: > 0 } && p.Blueprint.Asic && p.Blueprint.ChipId == null
                ? WaferStarts(units, binWafer) : 0,
            FoundryPurchase = ownLine ? null : new(month, supplierInvoice ?? (decimal)invoice)
        };
    }

    internal static FoundryIntake Receive(IndustryHardwareProduct product, int month)
    {
        product.BinBook.Receive(month);
        FoundryIntake intake = default;
        foreach (var lot in product.InTransit.Where(l => l.DueMonth <= month)) {
            product.ReceiveStock(lot.Units, lot.Cost, lot.Origin, lot.ClearedRegion);
            product.VerifiedProductionWafers += lot.LearningWafers;
            intake = intake.WithArrival(lot, month);
        }
        product.InTransit.RemoveAll(l => l.DueMonth <= month);
        return intake;
    }

    internal static void PrepareLine(IndustryHardwareLine line, int month, int year, double staffCapacity, double availability) =>
        PrepareLine(line, month, staffCapacity, availability); // Converted frontier lines have their own pilot demand.

    internal static void PrepareLine(IndustryHardwareLine line, int month, double staffCapacity, double availability)
    {
        line.StaffCapacity = Math.Clamp(staffCapacity, .35, 1.5);
        line.LastBuilt = line.LastRented = 0;
        bool offline = month < line.RetoolUntil;
        line.Reserved = offline ? line.Capacity : Math.Clamp((int)Math.Ceiling(line.Capacity * (1 - availability)), 0, line.Capacity);
    }

    // The learning-only callback is also used by standalone factory callers.
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    internal static void Build(IndustryHardwareState factory, IndustryHardwareProduct p, IndustryHardwareSale sale, int[] vendorCapacity,
        Func<double, IndustryHardwareQuote> quote, Func<double> balance, Func<double, bool> pay, Func<double, bool> payContract = null,
        Func<IndustryHardwareLine, IndustryHardwareQuote> lineQuote = null, Action<int, double> contractStarts = null) =>
        Build(factory, p, sale, vendorCapacity, quote, balance, pay, payContract, lineQuote,
            (model, _, starts) => contractStarts?.Invoke(model.Blueprint.Process, starts));

    internal static void Build(IndustryHardwareState factory, IndustryHardwareProduct p, IndustryHardwareSale sale, int[] vendorCapacity,
        Func<double, IndustryHardwareQuote> quote, Func<double> balance, Func<double, bool> pay, Func<double, bool> payContract,
        Func<IndustryHardwareLine, IndustryHardwareQuote> lineQuote, Action<IndustryHardwareProduct, int, double> recordPaidBatch,
        Func<IndustryHardwareLine,double> productionFactor = null,
        Func<int,(int Units,double Cost)> reserveMore = null,
        Func<int,HardwareEngineeringWafer,(int Units,double Cost)> orderSpot = null, int? leadOverride = null,
        int componentLimit = int.MaxValue, IndustryHardwareCapacityPlan plan = null,
        IndustryChipAllocationPriority? phase = null, long? openingBooked = null, long? openingVendorBooked = null, Func<int, double> consumeChips = null,
        Func<IndustryHardwareLine, string> lineOrigin = null, string vendorOrigin = null) => Build(factory, p, sale, vendorCapacity, quote, balance, pay, payContract, lineQuote,
            recordPaidBatch, productionFactor, reserveMore, orderSpot, leadOverride, componentLimit, plan, phase,
            openingBooked, openingVendorBooked, consumeChips, lineOrigin, vendorOrigin, null, null);

    internal static void Build(IndustryHardwareState factory, IndustryHardwareProduct p, IndustryHardwareSale sale, int[] vendorCapacity,
        Func<double, IndustryHardwareQuote> quote, Func<double> balance, Func<double, bool> pay, Func<double, bool> payContract,
        Func<IndustryHardwareLine, IndustryHardwareQuote> lineQuote, Action<IndustryHardwareProduct, int, double> recordPaidBatch,
        Func<IndustryHardwareLine,double> productionFactor,
        Func<int,(int Units,double Cost)> reserveMore,
        Func<int,HardwareEngineeringWafer,(int Units,double Cost)> orderSpot, int? leadOverride,
        int componentLimit, IndustryHardwareCapacityPlan plan,
        IndustryChipAllocationPriority? phase, long? openingBooked, long? openingVendorBooked, Func<int, double> consumeChips,
        Func<IndustryHardwareLine, string> lineOrigin, string vendorOrigin,
        Func<int, HardwareEngineeringWafer, int> b08LimitSilicon, Action<double> b08DebitWafers)
    {
        int ownLead = OwnLead;
        long booked = openingBooked ?? p.InTransit.Sum(l => (long)l.Units);
        int need = OwnDemand(p, sale.Orders, booked);
        need = Math.Max(0, Math.Min(need, componentLimit) - (phase == null ? 0 : sale.External));
        int Eligible(int index)
        {
            var line = factory.Lines[index];
            return line.Fits(p.Blueprint) ? IndustryHardwareCapacityPlan.LineUnits(line, productionFactor?.Invoke(line) ?? 1) : 0;
        }
        int FundLine(int index, int requested)
        {
            if (requested <= 0) return 0;
            var line = factory.Lines[index];
            var ownQuote = lineQuote?.Invoke(line) ?? quote(1);
            double unit = ownQuote.FabInvoice;
            int possible = b08LimitSilicon?.Invoke(requested, ownQuote.Wafer) ?? requested;
            int built = FundBatch(possible, unit, balance(), pay);
            if (built > 0 && p.Blueprint.ChipId == null) {
                var starts = factory.Engineering.WaferStarts;
                double wafers = WaferStarts(built, ownQuote.Wafer);
                starts[p.Blueprint.Process] = starts.GetValueOrDefault(p.Blueprint.Process) + wafers;
                if (p.Blueprint.Asic) b08DebitWafers?.Invoke(wafers);
            }
            if (built > 0) p.ProductionStartMonth ??= sale.Month;
            line.LastBuilt += built;
            sale.Built += built;
            sale.ProductionCost += built * unit;
            if (built > 0) {
                QueuePaidLot(p, sale.Month, ownLead, built, unit, true, p.Blueprint.ChipId == null ? ownQuote.Wafer : null, consumeChips?.Invoke(built) ?? 0, origin: lineOrigin?.Invoke(line));
            }
            return built;
        }
        if (phase is IndustryChipAllocationPriority.Flagship or IndustryChipAllocationPriority.Slim) {
            plan.Allocate(need, Eligible, FundLine, i => IndustryHardwareCapacityPlan.LineRank(factory.Lines[i]));
            return;
        }
        if (phase == null)
            for (int i = 0; i < factory.Lines.Count && need > 0; i++)
                need -= FundLine(i, Math.Min(need, Eligible(i)));
        if (!p.Overflow || p.Blueprint.ChipId != null) return;
        // Outstanding prepaid shipments cover future demand. Both foundries have a shared monthly order book.
        int lead = leadOverride ?? FoundryLead(p.Blueprint.Bid, factory.Engineering.PdkDelay);
        int vendor = (int)p.Blueprint.Bid;
        // The external allocation covers the remainder after the current internal production rate.
        // Internal starts are already allowed for in that rate, and cannot be subtracted again as vendor orders.
        long vendorBooked = openingVendorBooked ?? p.InTransit.Where(l => !l.OwnLine).Sum(l => (long)l.Units);
        int demand = ExternalDemand(p, sale.Orders, sale.Built, booked, vendorBooked, lead, componentLimit);
        var e = factory.Engineering;
        bool contracted = reserveMore == null && e.ContractProduct == p.Id && e.ContractActive(sale.Month, p.Blueprint.Process);
        var vendorQuote = quote(1);
        int reserved = contracted ? Math.Min(demand, HardwareEngineeringBalance.Int("contractUnits") - e.ContractUsed) : 0;
        int used = phase == IndustryChipAllocationPriority.Spot ? 0 : FundBatch(reserved, ContractBalancePerUnit(e.ContractUnit, HardwareEngineeringBalance.Get("contractDeposit")), balance(), payContract ?? pay);
        if (used > 0) {
            e.ContractUsed += used;
            QueuePaidLot(p, sale.Month, lead, used, e.ContractUnit, binWafer: vendorQuote.Foundry, componentBasis: consumeChips?.Invoke(used) ?? 0, origin: vendorOrigin);
            if (p.Blueprint.ChipId == null) recordPaidBatch?.Invoke(p, used, WaferStarts(used, vendorQuote.Foundry));
            sale.ProductionCost += used * e.ContractUnit * (1 - HardwareEngineeringBalance.Get("contractDeposit"));
        }
        var supplemental = phase == IndustryChipAllocationPriority.Spot ? (Units: 0, Cost: 0d) :
            reserveMore?.Invoke(demand - used) ?? (Units: 0, Cost: 0d);
        used += supplemental.Units;
        sale.ProductionCost += supplemental.Cost;
        double external = vendorQuote.FoundryInvoice;
        int prior = phase == null ? 0 : sale.External;
        int request = phase == IndustryChipAllocationPriority.Contract ? 0 : Math.Min(vendorCapacity[vendor], Math.Max(0, demand - used - prior));
        var spotBatch = request > 0 ? orderSpot?.Invoke(request, vendorQuote.Foundry) : null;
        int spot = spotBatch?.Units ?? FundBatch(request,external,balance(),pay);
        if (spot > 0) {
            double cost = spotBatch?.Cost ?? spot * external;
            vendorCapacity[vendor] -= spot;
            sale.ProductionCost += cost;
            if (spotBatch == null) QueuePaidLot(p, sale.Month, lead, spot, external, binWafer: vendorQuote.Foundry, componentBasis: consumeChips?.Invoke(spot) ?? 0, origin: vendorOrigin);
        }
        int ordered = used + spot;
        sale.External = prior + ordered;
        if (ordered > 0) {
            p.ProductionStartMonth ??= sale.Month;
            if (p.Blueprint.ChipId == null) {
                e.SharedNodes.Add(p.Blueprint.Process);
                e.FoundryStarts[p.Blueprint.Process] = e.FoundryStarts.GetValueOrDefault(p.Blueprint.Process) + WaferStarts(ordered, vendorQuote.Foundry);
            }
            e.OrdersPlaced = (int)Math.Min(int.MaxValue, (long)e.OrdersPlaced + ordered);
        }
    }

    internal static int ExternalDemand(IndustryHardwareProduct product, int orders, int built, long booked,
        long vendorBooked, int lead, int componentLimit)
    {
        long desired = (long)lead * Math.Max(0, orders - built) + product.StockTarget
            - Math.Max(0L, (long)product.Inventory + built - orders) - vendorBooked;
        long uncovered = (long)lead * orders + product.StockTarget - Math.Max(0, product.Inventory - orders) - booked;
        return (int)Math.Clamp(Math.Min(desired, uncovered), 0, Math.Max(0, componentLimit - built));
    }

    internal static int OwnDemand(IndustryHardwareProduct product, int orders, long booked) =>
        (int)Math.Clamp(Math.Min((long)orders + product.StockTarget - product.Inventory,
            (long)OwnLead * orders + product.StockTarget - product.Inventory - booked), 0, int.MaxValue);

    internal static void AgeStock(IndustryHardwareProduct p, IndustryHardwareSale sale)
    {
        if (p.Inventory == 0 || p.InventoryValue == 0) return;
        // The sale already removed shipped units and their basis. The remaining value was paid for at manufacture.
        sale.WriteDown = .12 * p.InventoryValue;
        p.InventoryValue -= sale.WriteDown;
    }

    internal static double RentIdleCapacity(IndustryHardwareLine line, int? remaining = null)
    {
        line.LastRented = line.RentIdle ? remaining ?? Math.Max(0, line.Capacity - line.Reserved - line.LastBuilt) : 0;
        return line.LastRented > 0 ? line.LastRented * line.Depreciation / line.Capacity * 1.22 : 0;
    }

    internal static void CloseLines(IndustryHardwareState state, Func<double> balance, Func<double, bool> pay, Action<double> rent, IReadOnlyList<int> remaining = null)
    {
        state.LastRent = state.Lines.Select((line, i) => RentIdleCapacity(line, remaining?[i])).Sum();
        // Only legacy arrears remain payable. Current depreciation is posted without a cash transfer.
        if (state.LastRent > 0) rent(state.LastRent);
        state.LastLineFees = 0;
        double before = balance();
        float opening = (float)before;
        double limit = Math.Min(before, state.DepreciationDue);
        if (!(limit > 0)) return;

        // Round the post-payment balance up, then check the wallet's float subtraction as in PayMarkdown.
        float target = (float)(opening - limit);
        if ((double)opening - target > limit) target = MathF.BitIncrement(target);
        float tender = (float)((double)opening - target);
        if (tender > limit || (double)opening - (opening - tender) > limit) tender = MathF.BitDecrement(tender);
        if (opening - tender >= opening || !pay(tender)) return;

        state.LastLineFees = before - balance();
        state.DepreciationDue -= state.LastLineFees;
    }
}
