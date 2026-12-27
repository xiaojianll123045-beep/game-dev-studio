using System;
using System.Collections.Generic;
using System.Linq;
using WorldEconomy;

internal sealed record FoundryLogisticsRules(decimal CrossBorderFreight, decimal LongHaulFreight,
    decimal PriorityFreightMultiplier, decimal SystemFreightMultiplier, double FrontierCapacityShare,
    decimal PortMaskShare, int PortLeadMonths)
{
    internal decimal Freight(string destination, string origin, decimal invoice, IndustryBid bid, bool system)
    {
        if (destination == origin) return 0;
        bool longHaul = origin == "EA" && destination is "NA" or "EU" || destination == "EA" && origin is "NA" or "EU";
        decimal rate = longHaul ? LongHaulFreight : CrossBorderFreight;
        if (bid == IndustryBid.Priority) rate *= PriorityFreightMultiplier;
        if (system) rate *= SystemFreightMultiplier;
        return decimal.Round(invoice * rate, 2, MidpointRounding.AwayFromZero);
    }
}

internal static class FixF14Foundry
{
    internal static int SupportedProcess(RegionalFoundry supplier, int frontier) =>
        Math.Min(supplier.MaxProcess, Math.Max(1, frontier - supplier.FrontierLag));

    internal static int NodeCapacity(RegionalFoundry supplier, int process, int frontier, double frontierShare)
    {
        int supported = SupportedProcess(supplier, frontier);
        if (process <= 0 || process > supported) return 0;
        return process > 1 && process >= supported - 1
            ? Math.Max(1, (int)(supplier.MonthlyUnits * frontierShare)) : supplier.MonthlyUnits;
    }

    internal static int Deliverable(int booked, int totalBooked, int nodeBooked, int capacity, int nodeCapacity, double outage)
    {
        if (booked <= 0 || totalBooked <= 0 || nodeBooked <= 0) return 0;
        double share = Math.Min(1, Math.Min((double)capacity / totalBooked, (double)nodeCapacity / nodeBooked));
        return (int)Math.Floor(booked * share * Math.Clamp(1 - outage, 0, 1));
    }

    internal static int SpotBalance(int capacity, int nodeCapacity, int reserved, int nodeReserved,
        int spot, int nodeSpot, double outage)
    {
        double running = Math.Clamp(1 - outage, 0, 1);
        return Math.Max(0, Math.Min((int)Math.Floor(Math.Max(0, capacity - reserved) * running) - spot,
            (int)Math.Floor(Math.Max(0, nodeCapacity - nodeReserved) * running) - nodeSpot));
    }

    internal static (decimal Minimum, decimal Refund) CloseMonth(int booked, int deliverable, int used,
        decimal unit, decimal depositShare, decimal minimumShare) =>
        (Math.Max(0, deliverable - used) * unit * (minimumShare - depositShare),
            Math.Max(0, booked - Math.Max(used, deliverable)) * unit * depositShare);

    internal static int Affordable(int requested, decimal wallet, Func<int, decimal> due)
    {
        int low = 0, high = requested;
        while (low < high) {
            int count = low + (int)(((long)high - low + 1) / 2);
            if (due(count) <= wallet) low = count;
            else high = count - 1;
        }
        return low;
    }
}

public partial class GameManager
{
    private FoundryLogisticsRules FoundryLogistics => FoundryMarketRules.Config.Value.Logistics;
    private static int FoundryProcess(IndustryHardwareBlueprint board) => board.ChipId != null ? 1 : board.Process;
    private int FoundryNodeCapacity(RegionalFoundry supplier, int process) =>
        FixF14Foundry.NodeCapacity(supplier, process, CurrentFoundryProcess().Tier, FoundryLogistics.FrontierCapacityShare);
    private double FoundryOutage(RegionalFoundry supplier, int month) => SiliconRegionalOutage(supplier.Region, month);

    private int LegacyPlayerBookedUnits => Engineering.LegacyContractUnits > 0
        ? Engineering.LegacyContractUnits : HardwareEngineeringBalance.Int("contractUnits");

    private IndustryHardwareProduct LegacyPlayerContractProduct => Hardware.Products.Find(p => p.Id == Engineering.ContractProduct);

    private RegionalFoundry LegacyPlayerSupplier(IndustryHardwareProduct product)
    {
        if (Engineering.LegacyContractFoundry is { } saved) return RegionalFoundries().FirstOrDefault(f => f.Id == saved);
        var board = product?.Blueprint;
        string region = string.IsNullOrEmpty(Diplomacy.Foundry) ? null : FindRivalFabRegion(Diplomacy.Foundry);
        var supplier = OrderFoundries(RegionalFoundries().Where(f => (region == null || f.Region == region) &&
            FoundryNodeCapacity(f, board == null ? 1 : FoundryProcess(board)) > 0), board?.Bid ?? IndustryBid.Economy).FirstOrDefault();
        return supplier;
    }

    private int LegacyPlayerDeliverable(int month)
    {
        if (LegacyPlayerContractProduct is not { } product || !Engineering.ContractActive(month, product.Blueprint.Process)) return 0;
        string supplier = Diplomacy.Foundry;
        if (!string.IsNullOrEmpty(supplier) && (!AvailableDiplomacyFoundry(PopulationCompany(supplier)) ||
            IndustryRivalFactoryAvailability(FindRivalFirm(supplier)) == 0)) return 0;
        return B08FoundryDeliverable(LegacyPlayerSupplier(product), B08FoundryLane(product, FoundryProcess(product.Blueprint)),
            month, LegacyPlayerBookedUnits);
    }

    private (int Units, double Cost) FillPlayerFoundryReservations(IndustryHardwareProduct product, int month, int demand)
    {
        int used = 0;
        double cash = 0;
        if (product.Id == Engineering.ContractProduct && demand > 0 && LegacyPlayerSupplier(product) is { } vendor) {
            int available = Math.Max(0, LegacyPlayerDeliverable(month) - Engineering.ContractUsed);
            if (available > 0) {
                var wafer = ApplyProductionRamp(HardwareQuote(product.Blueprint, 1, product.CrossArchitecture), product).Foundry;
                var batch = BuyRegionalFoundry(product, month, vendor, Math.Min(demand, available),
                    (decimal)Engineering.ContractUnit, (decimal)HardwareEngineeringBalance.Get("contractDeposit"),
                    vendor.LeadMonths + Engineering.PdkDelay, wafer, null, HomeRegion, $"legacy-contract/{product.Id}", true);
                used = batch.Units;
                cash = batch.Cash;
                Engineering.ContractUsed += used;
                if (used > 0) {
                    DipFoundryReceipt(used * Engineering.ContractUnit * (1 - HardwareEngineeringBalance.Get("contractDeposit")), delivered: true);
                    RecordContractFoundryStarts(product, used, IndustryHardwareFactory.WaferStarts(used, wafer));
                }
            }
        }
        var additional = FillFoundryCommitments(product, month, demand - used);
        return (used + additional.Units, cash + additional.Cost);
    }

    private IEnumerable<(string Supplier, int Process, int Units, (double Wafer, double Packages) Load)> FoundryReservations(int month)
    {
        if (Engineering.ContractActive(month, Engineering.ContractProcess) && LegacyPlayerContractProduct is { } product &&
            LegacyPlayerSupplier(product) is { } legacy)
            yield return (legacy.Id, B08FoundryLane(product, FoundryProcess(product.Blueprint)), LegacyPlayerBookedUnits, B08FoundryLoads(product));
        foreach (var contract in Engineering.FoundryCommitments.Where(c => c.Start <= month && month < c.End))
        {
            var (model, chip) = B08CommitmentProduct(contract);
            yield return (contract.Foundry, B08FoundryLane(model, CommitmentProcess(contract)), contract.Units, B08FoundryLoads(model, chip: chip));
        }
        foreach (var company in Acquisition.Subsidiaries)
            foreach (var contract in (company.FoundryContracts ?? []).Where(c => c.Start <= month && month < c.End)) {
                var firm = FindRivalFirm(company.Name);
                var model = firm?.Manufacturing?.Models.Find(p => p.Id == contract.Product);
                int process = contract.Process > 0 ? contract.Process : model == null ? 1 : FoundryProcess(model.Blueprint);
                yield return (contract.Foundry, B08FoundryLane(model, process), contract.Units, B08FoundryLoads(model, firm));
            }
        foreach (var firm in MarketRivals.Firms) {
            if (firm.Manufacturing?.Contract is not { } contract || month < contract.Start || month >= contract.End) continue;
            var model = firm.Manufacturing.Models.Find(p => p.Id == contract.Model);
            int process = contract.Process > 0 ? contract.Process : model == null ? 1 : FoundryProcess(model.Blueprint);
            string supplier = contract.Foundry ?? LegacyRivalFoundry(contract, model)?.Id;
            if (supplier != null) yield return (supplier, B08FoundryLane(model, process), contract.Monthly, B08FoundryLoads(model, firm));
        }
    }

    private int CommitmentProcess(FoundryCommitment contract) => contract.Process > 0 ? contract.Process :
        Hardware.Products.Find(p => p.Id == contract.Product) is { } model ? FoundryProcess(model.Blueprint) : 1;

    private RegionalFoundry LegacyRivalFoundry(CompetitorFabContract contract, IndustryHardwareProduct model) =>
        OrderFoundries(RegionalFoundries().Where(f => FoundryNodeCapacity(f, contract.Process > 0 ? contract.Process :
            model == null ? 1 : FoundryProcess(model.Blueprint)) > 0), model?.Blueprint.Bid ?? IndustryBid.Economy).FirstOrDefault();

    private readonly Dictionary<(string Supplier, int Process), double> spotFoundryStarts = new();
    private int spotFoundryMonth = -1;

    private int RemainingSpotUnits(RegionalFoundry supplier, int month, int process,
        Dictionary<(string Supplier, int Process), int> preview = null) => B08RemainingSpotUnits(supplier, month, process, 1,
            preview?.ToDictionary(row => row.Key, row => (double)row.Value));

    private void B08RecordSpotFoundryStarts(RegionalFoundry supplier, int month, int process, double usage)
    {
        if (spotFoundryMonth != month) {
            spotFoundryStarts.Clear();
            spotFoundryMonth = month;
        }
        var key = (supplier.Id, process);
        spotFoundryStarts[key] = spotFoundryStarts.GetValueOrDefault(key) + usage;
    }

    private (decimal Duty, decimal Freight) FoundryLanding(string destination, string origin, decimal invoice,
        IndustryHardwareBlueprint board, bool system) => (ImportDuty(destination, origin, invoice),
            FoundryLogistics.Freight(destination, origin, invoice, board.Bid, system));

    private (decimal Fee, int Lead) FoundryPort(IndustryHardwareProduct product, RegionalFoundry supplier, int month)
    {
        var board = product.Blueprint;
        if (!board.Asic || board.ChipId != null || product.QualifiedFoundries is not { Count: > 0 } qualified)
            return default;
        if (qualified.TryGetValue(supplier.Id, out int ready)) return (0, Math.Max(0, ready - month));
        return ((decimal)IndustryHardwareDevelopmentState.MaskCost(board.Process) * FoundryLogistics.PortMaskShare, FoundryLogistics.PortLeadMonths);
    }

    private static void RecordFoundryQualification(IndustryHardwareProduct product, RegionalFoundry foundry, int ready)
    {
        if (!product.Blueprint.Asic || product.Blueprint.ChipId != null) return;
        (product.QualifiedFoundries ??= new()).TryAdd(foundry.Id, ready);
    }

    private int FoundryPdkDelay(AIStudio studio) => FoundryEmbargoDelay + (studio == null
        ? OpeningSnapshot?.Area(EngineeringFabRegion).ExtraChipMonths ?? 0
        : (MarketRivals.Firms.Find(f => f.Name == studio.Name) is { } firm ? RivalOpeningSupply(firm)?.ExtraChipMonths ?? 0 : 0));

    private int LimitRegionalFoundryLot(IndustryHardwareProduct product, RegionalFoundry supplier, int month, int process,
        int requested, HardwareEngineeringWafer wafer)
    {
        if (process == 0 || requested <= 0) return requested;
        var material = SiliconFoundryMonth(supplier, month);
        double running = Math.Clamp(1 - FoundryOutage(supplier, month), 0, 1);
        double totalRoom = supplier.MonthlyUnits * running / SiliconWaferScale - material.StartedWafers;
        double nodeRoom = B08FoundryNodeCapacity(supplier, process) * running / SiliconWaferScale - material.NodeWafers.GetValueOrDefault(process);
        double available = Math.Max(0, Math.Min(material.Wafers, Math.Min(totalRoom, nodeRoom)));
        requested = Math.Min(requested, B08WholeUnits(available, wafer.GoodPerWafer));
        int freePackages = B08FoundryUnits(SiliconPackagingCapacity(supplier, process) * running - material.Packages, 1);
        double cutRatio = SiliconCutRatio(product, wafer);
        return FixF14Foundry.Affordable(requested, freePackages, quantity =>
            SiliconSupplyRules.TestedPackages(quantity, cutRatio, product.BinBook.Fraction));
    }

    private decimal RegionalFoundryPayment(IndustryHardwareBlueprint board, RegionalFoundry supplier, string destination,
        bool system, decimal currentUnit, decimal prepaidShare, decimal portFee, int quantity, decimal royalty)
    {
        decimal invoice = quantity * currentUnit;
        var (duty, freight) = FoundryLanding(destination, supplier.Region, invoice, board, system);
        return invoice * (1 - prepaidShare) + duty + freight + portFee + royalty +
            F21InputVat(destination, supplier.Region, invoice, duty);
    }

    private (int Units, double Cash) BuyRegionalFoundry(IndustryHardwareProduct product, int month, RegionalFoundry supplier,
        int requested, decimal unitPrice, decimal prepaidShare, int lead, HardwareEngineeringWafer wafer, AIStudio studio,
        string destination, string document, bool system, IndustryChipProject chip = null, FixF21ForeignAmount foreign = null,
        bool spot = false)
    {
        if (supplier == null || requested <= 0 || unitPrice <= 0 || wafer is not { GoodPerWafer: > 0 }) return default;
        int process = B08FoundryLane(product, FoundryProcess(product.Blueprint));
        double cutRatio = SiliconCutRatio(product, wafer);
        long Packages(int quantity) => SiliconSupplyRules.TestedPackages(quantity, cutRatio, product.BinBook.Fraction);
        requested = LimitRegionalFoundryLot(product, supplier, month, process, requested, wafer);
        if (requested <= 0) return default;
        var license = chip == null ? null : HardwareDevelopment.DesignLicense(chip.Spec, month);
        if (chip != null && HardwareDevelopment.RemainsSubjectToChipLicense(chip.Spec) && license == null) return default;
        decimal Royalty(int quantity) => chip == null ? 0 : (decimal)ChipBatchRoyalty(chip, license, quantity, wafer);
        var (fee, portLead) = FoundryPort(product, supplier, month);
        decimal current = F21FoundryUnit(supplier.Region, unitPrice, foreign, month);
        decimal Payment(int quantity) => RegionalFoundryPayment(product.Blueprint, supplier, destination, system,
            current, prepaidShare, fee, quantity, Royalty(quantity));
        decimal wallet = studio?.Wallet.Available ?? _res.AvailableForBank(decimal.MaxValue);
        int units = FixF14Foundry.Affordable(requested, wallet, Payment);
        if (units == 0) return default;
        decimal paid = Payment(units);
        decimal invoice = units * current;
        var (duty, freight) = FoundryLanding(destination, supplier.Region, invoice, product.Blueprint, system);
        decimal vat = F21InputVat(destination, supplier.Region, invoice, duty);
        if (studio == null) {
            if (!F21PayPlayerImport(paid - vat, vat)) return default;
        } else {
            studio.PostCash(-(double)(paid - vat), StudioCashKind.Expense, "factory-invoice", exact: vat - paid);
            if (vat > 0) {
                studio.OpenOperatingBooks(StudioPostingMonth);
                studio.PostCash(-(double)vat, StudioCashKind.CorporateTax, "input-vat", exact: -vat);
                studio.FinanceBook.ImportVat.Pay(month, vat);
            }
        }
        long tested = process == 0 ? 0 : Packages(units);
        decimal royalty = Royalty(units);
        if (royalty > 0) CreditChipIp(license, (double)royalty);
        IndustryHardwareFactory.QueuePaidLot(product, month, lead + portLead, units,
            (double)((paid - vat + units * unitPrice * prepaidShare) / units), binWafer: wafer, supplierInvoice: invoice,
            componentBasis: studio == null && system ? TakeAssemblyChips(product, PlayerAssemblyOrder(product), units) : 0,
            origin: supplier.Region, clearedRegion: destination, b08PerDieRoyalty: license?.PerChip ?? 0);
        SiliconRecordFoundry(supplier, month, process, units, tested, wafer, invoice, spot, studio);
        RecordFoundryQualification(product, supplier, month + portLead);
        F21BookImport(studio, destination, supplier.Region, document, system ? WorldEconomy.Product.Devices : WorldEconomy.Product.Chips,
            units, F21ScaleForeign(foreign, units), invoice, duty, invoice + duty + freight, freight);
        if (prepaidShare > 0) F21BookExchange(studio, (unitPrice - current) * units * (1 - prepaidShare));
        return (units, (double)paid);
    }

    private void RefundFoundryDeposit(AIStudio studio, decimal refund, string supplier = null, bool escrow = true)
    {
        if (refund <= 0) return;
        if (!escrow && supplier != null) {
            // Historical named contracts posted the deposit at signing. Recover their available cash first.
            float recoverable = (float)Math.Min(refund, Math.Max(0, (decimal)DipBalance(supplier)));
            if (recoverable > 0) DipExpense(supplier, recoverable, "foundry_refund");
        }
        if (studio == null) HardwareEarn((double)refund, "production");
        else studio.PostCash((double)refund, StudioCashKind.Principal, "foundry-deposit-refund", exact: refund);
    }
}
