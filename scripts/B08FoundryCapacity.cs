using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static int B08FoundryLane(IndustryHardwareProduct product, int node) => product?.Blueprint.ChipId != null ? 0 : node;

    private static double B08FoundryLoad(HardwareEngineeringWafer wafer) => wafer is { GoodPerWafer: > 0 }
        ? HardwareEngineeringBalance.Get("b08FoundryReferenceGoodPerWafer") / wafer.GoodPerWafer : double.PositiveInfinity;

    private (double Wafer, double Packages) B08FoundryLoads(IndustryHardwareProduct model, IndustryRivalFirm firm = null, IndustryChipProject chip = null)
    {
        if (chip != null) {
            var stock = chip.Stock ?? NewChipStock(chip.Spec);
            var wafer = ChipProductionQuote(chip, stock).Foundry;
            return (B08FoundryLoad(wafer), 1 + SiliconCutRatio(stock, wafer));
        }
        if (model == null || model.Blueprint.ChipId != null) return (1, 1);
        var quote = firm == null ? HardwareQuote(model.Blueprint, 1, model.CrossArchitecture) : RivalBoardQuote(firm, model.Blueprint, model);
        var foundry = ApplyProductionRamp(quote, model).Foundry;
        return (B08FoundryLoad(foundry), 1 + SiliconCutRatio(model, foundry));
    }

    private (IndustryHardwareProduct Model, IndustryChipProject Chip) B08CommitmentProduct(FoundryCommitment contract) =>
        contract.ChipId == null ? (Hardware.Products.Find(p => p.Id == contract.Product), null) :
            (null, HardwareDevelopment.Chips.Find(chip => chip.Id == contract.ChipId));

    private (double Total, double Node, double Packages) B08FoundryReserved(RegionalFoundry supplier, int process, int month)
    {
        double total = 0, node = 0, packages = 0;
        foreach (var reservation in FoundryReservations(month)) {
            if (reservation.Supplier != supplier.Id || (reservation.Process == 0) != (process == 0)) continue;
            double load = reservation.Units * reservation.Load.Wafer;
            total += load;
            packages += reservation.Units * reservation.Load.Packages;
            if (reservation.Process == process) node += load;
        }
        return (total, node, packages);
    }

    private int B08FoundryNodeCapacity(RegionalFoundry supplier, int process) => process == 0
        ? supplier.MonthlyUnits : FoundryNodeCapacity(supplier, process);

    private int B08FoundryContractRoom(RegionalFoundry supplier, int process, int start, int end, (double Wafer, double Packages) load)
    {
        if (supplier == null) return 0;
        int nodeCapacity = B08FoundryNodeCapacity(supplier, process);
        int free = B08FoundryUnits(Math.Min(supplier.MonthlyUnits, nodeCapacity), load.Wafer);
        double packaging = SiliconPackagingCapacity(supplier, process);
        for (int month = start; month < end && free > 0; month++) {
            var (total, node, packages) = B08FoundryReserved(supplier, process, month);
            free = Math.Min(free, B08FoundryUnits(Math.Min(supplier.MonthlyUnits - total, nodeCapacity - node), load.Wafer));
            if (process != 0) free = Math.Min(free, B08FoundryUnits(packaging - packages, load.Packages));
        }
        return free;
    }

    private int B08FoundryDeliverable(RegionalFoundry supplier, int process, int month, int booked)
    {
        if (supplier == null || booked <= 0) return 0;
        var (total, node, packages) = B08FoundryReserved(supplier, process, month);
        if (total <= 0 || node <= 0) return 0;
        double running = Math.Clamp(1 - FoundryOutage(supplier, month), 0, 1);
        double share = Math.Min(running, Math.Min(supplier.MonthlyUnits * running / total,
            B08FoundryNodeCapacity(supplier, process) * running / node));
        if (process != 0) {
            var materials = SiliconFoundryMonth(supplier, month);
            share = Math.Min(share, materials.OpeningWafers * SiliconWaferScale / total);
            share = Math.Min(share, SiliconPackagingCapacity(supplier, process) * running / packages);
        }
        return B08FoundryUnits(booked * share, 1);
    }

    private int FoundryDeliverable(FoundryCommitment contract, int month)
    {
        var (model, _) = B08CommitmentProduct(contract);
        return B08FoundryDeliverable(RegionalFoundries().FirstOrDefault(f => f.Id == contract.Foundry),
            B08FoundryLane(model, CommitmentProcess(contract)), month, contract.Units);
    }

    private static int B08FoundryUnits(double capacity, double load) => load > 0 && double.IsFinite(load)
        ? (int)Math.Clamp(Math.Floor(capacity / load + 1e-9), 0, int.MaxValue) : 0;

    private int B08RemainingSpotUnits(RegionalFoundry supplier, int month, int process, double load,
        Dictionary<(string Supplier, int Process), double> preview = null, double packageLoad = 1
#if DEBUG
        , Action<object> observe = null
#endif
        )
    {
        if (supplier == null) return 0;
#if DEBUG
        object inputs = null;
#endif
        var capacity = B08SpotBalance(supplier, month, process, preview
#if DEBUG
            , observe == null ? null : data => inputs = data
#endif
            );
        int waferUnits = B08FoundryUnits(capacity.Load, load);
        int packageUnits = B08FoundryUnits(capacity.Packages, packageLoad);
        int available = Math.Min(waferUnits, packageUnits);
#if DEBUG
        observe?.Invoke(new { available, waferUnits, packageUnits, capacity.Load, capacity.Packages,
            balanceBinding = capacity.Binding.ToString(), inputs });
#endif
        return available;
    }

    private (double Load, int Packages, SiliconSupplyBottleneck Binding) B08SpotBalance(RegionalFoundry supplier,
        int month, int process, Dictionary<(string Supplier, int Process), double> preview = null
#if DEBUG
        , Action<object> observe = null
#endif
        )
    {
        var (reserved, nodeReserved, reservedPackages) = B08FoundryReserved(supplier, process, month);
        double running = Math.Clamp(1 - FoundryOutage(supplier, month), 0, 1);
        double nodeCapacity = B08FoundryNodeCapacity(supplier, process);
        if (nodeCapacity <= 0) {
#if DEBUG
            observe?.Invoke(new { nodeCapacity, running, reserved, nodeReserved, reservedPackages });
#endif
            return (0, 0, SiliconSupplyBottleneck.Node);
        }
        var book = process == 0 ? null : SiliconFoundryMonth(supplier, month);
        var spot = spotFoundryMonth == month ? spotFoundryStarts : null;
        double paidNode = spot?.GetValueOrDefault((supplier.Id, process)) ?? 0;
        double paidTotal = process == 0 ? paidNode : (spot?.Where(r => r.Key.Supplier == supplier.Id && r.Key.Process > 0).Sum(r => r.Value) ?? 0);
        if (book != null) {
            paidTotal += book.SpotWafers * SiliconWaferScale;
            paidNode += book.SpotNodeWafers.GetValueOrDefault(process) * SiliconWaferScale;
        }
        double plannedTotal = preview?.Where(r => r.Key.Supplier == supplier.Id && r.Key.Process >= 0 && (r.Key.Process == 0) == (process == 0)).Sum(r => r.Value) ?? 0;
        double plannedNode = preview?.GetValueOrDefault((supplier.Id, process)) ?? 0;
        double capacity = Math.Min(Math.Max(0, supplier.MonthlyUnits - reserved) * running - paidTotal - plannedTotal,
            Math.Max(0, nodeCapacity - nodeReserved) * running - paidNode - plannedNode);
        var binding = reserved > 0 && capacity < Math.Min(supplier.MonthlyUnits, nodeCapacity) * running - Math.Max(paidTotal, paidNode)
            ? SiliconSupplyBottleneck.Reservations : running < 1 || paidTotal > 0 ? SiliconSupplyBottleneck.Node : SiliconSupplyBottleneck.None;
#if DEBUG
        void ObserveBalance(double? materials, double? packaging, double? packageBalance) => observe?.Invoke(new {
            nodeCapacity, running, supplier.MonthlyUnits, reserved, nodeReserved, reservedPackages,
            paidTotal, paidNode, plannedTotal, plannedNode, capacity, materials, packaging, packageBalance,
            openingWafers = book?.OpeningWafers, availableWafers = book?.Wafers, spotWafers = book?.SpotWafers,
            usedPackages = book?.Packages, spotPackages = book?.SpotPackages });
#endif
        if (process == 0) {
#if DEBUG
            ObserveBalance(null, null, null);
#endif
            return (capacity, int.MaxValue, binding);
        }
        double reservedStarts = Math.Min(reserved * running / SiliconWaferScale, book.OpeningWafers);
        double materials = Math.Min(book.Wafers, Math.Max(0, book.OpeningWafers - reservedStarts - book.SpotWafers)) * SiliconWaferScale - plannedTotal;
        if (materials + 1e-9 < capacity) binding = SiliconSupplyBottleneck.Materials;
        double packaging = SiliconPackagingCapacity(supplier, process) * running;
        double plannedPackages = preview?.GetValueOrDefault((supplier.Id, -1)) ?? 0;
        double packages = Math.Min(packaging - book.Packages, packaging - reservedPackages * running - book.SpotPackages) - plannedPackages;
#if DEBUG
        ObserveBalance(materials, packaging, packages);
#endif
        return (Math.Min(capacity, materials), B08FoundryUnits(packages, 1), binding);
    }
}
