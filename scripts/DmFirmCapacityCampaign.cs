using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private DmFirmCapacityState OpenDmFirmCapacity => DynamicMarket?.Enterprise is { } enterprise &&
        enterprise.OpenMonth == GameMonth ? enterprise.Capacity : null;

    // The retail evidence owner supplies deduplicated, unpaid-but-funded shortages by destination.
    // A missing month or scope supplies no expansion evidence.
    partial void ReadDmFirmHardwareStockout(string productId, int month, ref IReadOnlyDictionary<string, long> byRegion);

    private long DmFirmPersistentHardwareGap(IndustryRivalFirm firm, IndustryHardwareProduct model, int window, int endingMonth)
    {
        if (OpenDmFirmCapacity == null || endingMonth < 3 || HardwareSegment(model.Blueprint) != 0 ||
            model.Blueprint.Workstation || model.F13Service.Incident != null) return 0;
        string id = RivalRegionalModel(firm, model);
        var rows = new IReadOnlyDictionary<string, long>[3];
        for (int i = 0; i < rows.Length; i++) {
            IReadOnlyDictionary<string, long> shortage = null;
            ReadDmFirmHardwareStockout(id, endingMonth - i, ref shortage);
            if (shortage == null || shortage.Count == 0) return 0;
            rows[i] = shortage;
        }

        // Each lot has exactly one credit. Unknown destination stock defers investment.
        var stock = new Dictionary<string, long>(StringComparer.Ordinal);
        bool Add(string region, int units)
        {
            if (region == null || !EconomicRegionCatalog.ActiveIds.Contains(region)) return false;
            stock[region] = checked(stock.GetValueOrDefault(region) + units);
            return true;
        }
        if (model.Inventory > 0 && (!FixF21HardwareOrigin.ValidStock(model) || model.StockOrigins == null ||
            model.StockOrigins.Any(lot => !Add(lot.ClearedRegion, lot.Units)))) return 0;
        foreach (var shelf in firm.Manufacturing.Dealers.Shelves.Where(lot => lot.Device == model.Id && lot.Units > 0))
            if (!Add(shelf.Region, shelf.Units)) return 0;
        foreach (var lot in model.InTransit.Where(lot => lot.DueMonth <= (long)GameMonth + window))
            if ((!lot.OwnLine && lot.FoundryPurchase == null) || !lot.ValidFoundryPurchase(GameMonth) ||
                !Add(lot.ClearedRegion, lot.Units)) return 0;
        long gap = 0;
        foreach (var (region, units) in rows[0]) {
            long recurring = Math.Min(units, Math.Min(rows[1].GetValueOrDefault(region), rows[2].GetValueOrDefault(region)));
            if (recurring > 0 && QuoteHardwareSafety(firm.Name, model, region, firm.Manufacturing.Models).Approved &&
                HouseholdConsoleReady(model, firm, region))
                gap = checked(gap + Math.Max(0, recurring - stock.GetValueOrDefault(region)));
        }
        return gap;
    }

    private CompetitorFactoryPlan PlanDmFirmCapacity(IndustryRivalFirm firm, AIStudio studio, IndustryHardwareProduct model,
        in FactoryClose close, CompetitorFactoryPlan plan)
    {
        var state = OpenDmFirmCapacity;
        var book = firm.Manufacturing;
        if (state == null || !close.Observed || close.Model <= 0 || close.CompanyId <= 0 ||
            plan.Order is not { Units: > 0 } order || firm.AcquiredPlayerHardware || model.Retired || model.Runout ||
            model.F13Service.Incident != null || !IndependentRival(firm) || CourtFrozen(firm.Name)) return plan;
        int capacity = ReadCompetitorProductionCapacity(firm, studio);
        long gap = DmFirmPersistentHardwareGap(firm, model, close.Lead, GameMonth);
        if (gap <= 0 || capacity <= 0 || book.Built <= 0) return plan;
        double cost = firm.LastUnitCost;
        double price = CurrentCompetitorShelfPrice(firm);
        int runwayMonths = Math.Max(close.Lead, CompetitorConfig.Value.RecoveryMonths);
        double runway = Math.Min(CompetitorInvestmentCash(studio), CompetitorCashAfterOperations(firm, studio, runwayMonths));
        if (cost <= 0 || price <= cost || runway <= 0 || !double.IsFinite(price + cost + runway)) return plan;

        var board = model.Blueprint;
        int kits = model.F13Components.Available;
        if (board.ChipId != null) return plan; // A growable system-chip supply has to be verified independently.
        bool own = OwnRivalFab(firm);
        if (!own) {
            // Orders remain unchanged. Reserve only a fraction already requested and economically deliverable.
            if (order.Reserve > 0 || book.Contract != null || book.PenaltyDue > 0 || kits <= book.Built ||
                close.CompanyId % 3 != GameMonth % 3) return plan;
            var quote = RivalBoardQuote(firm, board, model);
            if (quote.Foundry is not { GoodPerWafer: > 0 }) return plan;
            int start = GameMonth + 1 + HardwareEngineeringBalance.Int("contractLeadMonths");
            int term = HardwareEngineeringBalance.Int("contractMonths");
            if (term <= 0 || quote.FoundryInvoice <= 0 || quote.FoundryInvoice >= price) return plan;
            int lane = B08FoundryLane(model, FoundryProcess(board));
            var load = B08FoundryLoads(model, firm);
            var (supplier, supplierSlots) = FirstContractSite(board.Bid, lane, start, start + term, load);
            if (supplier == null) return plan;
            var landed = QuoteHardwareEntryBatch(model, supplier, quote, F21RivalFactoryRegion(firm), RivalOpeningSupply(firm), 1);
            double landedCost = (double)(landed.Invoice + landed.Duty + landed.Freight + landed.Vat + landed.PortFee);
            if (landedCost <= 0 || landedCost >= price || !double.IsFinite(landedCost)) return plan;
            int reserve = (int)Math.Min(Math.Min(gap, order.Units), Math.Min(Math.Min(kits, supplierSlots),
                Math.Min(capacity, Math.Floor(runway / (term * landedCost)))));
            return reserve <= 0 ? plan : plan with { Order = order with { Reserve = reserve, ContractUnit = quote.FoundryInvoice } };
        }

        int companyId = close.CompanyId;
        if (book.Built < capacity || gap <= capacity || state.Investments.Any(row =>
            row.CompanyId == companyId && (row.InstalledMonth == 0 || GameMonth - row.InstalledMonth < runwayMonths))) return plan;
        int phase = model.Blueprint.Process;
        int due = checked(GameMonth + Math.Max(1, HardwareEngineeringBalance.Int("f13LineBuildMonths")));
        var line = new IndustryHardwareLine { Process = phase, Tooling = IndustryTooling.Assembly, RetoolUntil = due };
        int extra = (int)Math.Min(gap - capacity, line.Capacity);
        if (extra <= 0 || kits < (long)capacity + extra ||
            ReadCompetitorProductionCapacity(firm, studio, staffedSlots: RivalStaffProductionCapacity(firm, studio) + extra) <= capacity ||
            B08LimitOwnedSilicon(RivalTechCompany(firm.Name), board, (int)Math.Min(int.MaxValue, (long)capacity + extra),
                RivalBoardQuote(firm, board, model).Wafer) <= capacity) return plan;
        if (TryDmFirmLeaseAssembly(firm, studio, extra, runwayMonths, runway - extra * cost, price - cost)) return plan;
        double purchase = IndustryHardwareFactory.LinePrice(firm.DivestedLines.Count, phase);
        if (runway < purchase + extra * cost || extra * (price - cost) * runwayMonths < purchase ||
            !double.IsFinite(purchase) || purchase <= 0 || purchase >= (double)decimal.MaxValue) return plan;
        decimal paid = (decimal)purchase;
        if (studio.Wallet.Available < paid) return plan;
        int lineId = checked(Kernel.Finance.LastLineId + 1);
        studio.PostCash(-(double)paid, StudioCashKind.Investment, FormattableString.Invariant($"firm-assembly/{lineId}"), exact: -paid);
        Kernel.Finance.LastLineId = lineId;
        state.Investments.Add(new(close.CompanyId, model.Id, lineId, phase, GameMonth, due, paid));
        return plan;
    }

    private bool TryDmFirmLeaseAssembly(IndustryRivalFirm firm, AIStudio studio, int wanted, int months, double runway, double margin)
    {
        var terms = CompetitorConfig.Value.Actions.FirstOrDefault(action => action.Move == "lease");
        if (terms == null || !double.IsFinite(terms.Cost) || terms.Cost <= 0 || terms.Cost > float.MaxValue ||
            terms.Cost > runway || margin <= 0 || GameMonth > int.MaxValue - months ||
            Industry.Competitors.Leases.Any(lease => lease.Buyer == firm.Name && lease.Until >= GameMonth)) return false;
        float fee = (float)terms.Cost;
        if (fee <= 0 || (decimal)fee > studio.Wallet.Available) return false;
        foreach (var supplier in MarketRivals.Firms.Where(other => other != firm && IndependentRival(other))
            .OrderBy(other => CompetitorCompanyId(other.Name))) {
            if (!PopulationProjectAllowed(supplier, "lease", "") ||
                Industry.Competitors.Leases.Any(lease => lease.Seller == supplier.Name && lease.Until >= GameMonth) ||
                RivalStudio(supplier.Name) is not { IsOperating: true } seller) continue;
            int units = Math.Min(wanted, AvailableRivalLeaseUnits(supplier));
            if (units <= 0 || units * (double)months * margin < fee) continue;
            studio.PostCash(-fee, StudioCashKind.Contract, supplier.Name);
            ReceiveStudioRevenue(seller, fee, StudioCashKind.Contract, firm.Name);
            Industry.Competitors.Leases.Add(new(supplier.Name, firm.Name, GameMonth + 1, GameMonth + months, units, fee));
            return true;
        }
        return false;
    }

    private void InstallDmFirmAssemblyInvestments()
    {
        if (OpenDmFirmCapacity is not { } state || state.Investments.Count == 0) return;
        for (int i = 0; i < state.Investments.Count; i++) {
            var row = state.Investments[i];
            if (row.InstalledMonth != 0 || row.ReadyMonth > GameMonth) continue;
            var company = PopulationById(row.CompanyId);
            if (company == null || FindRivalFirm(company.Name) is not { } firm || !IndependentRival(firm) ||
                !OwnRivalFab(firm) || IndustryRivalFactoryAvailability(firm) <= 0) continue;
            firm.DivestedLines.Add(new() { CapitalId = row.LineId, Process = row.Process,
                Tooling = IndustryTooling.Assembly, RetoolUntil = row.ReadyMonth, PreAuctionRivalCharge = 0 });
            state.Investments[i] = row with { InstalledMonth = GameMonth };
        }
    }
}
