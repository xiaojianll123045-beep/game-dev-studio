using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class IndustryHardwareCapacityPlan(IEnumerable<int> capacity)
{
    private readonly int[] remaining = capacity.Select(units => Math.Max(0, units)).ToArray();
    internal IReadOnlyList<int> Remaining => remaining;

    // Charge only units that were actually funded. Lower priorities can use any balance left behind.
    internal int Allocate(int requested, Func<int, int> eligibleCapacity, Func<int, int, int> fulfill, Func<int, int> lineRank = null)
    {
        int allocated = 0;
        foreach (int index in Enumerable.Range(0, remaining.Length).OrderBy(i => lineRank?.Invoke(i) ?? 0)
            .ThenBy(i => eligibleCapacity(i))) {
            if (allocated >= requested) break;
            int offer = Math.Min(requested - allocated, Math.Min(remaining[index], eligibleCapacity(index)));
            if (offer <= 0) continue;
            int used = fulfill(index, offer);
            if (used < 0 || used > offer) throw new InvalidOperationException("Hardware allocation exceeds available capacity");
            remaining[index] -= used;
            allocated += used;
        }
        return allocated;
    }

    internal static int LineUnits(IndustryHardwareLine line, double factor = 1) =>
        Math.Max(0, (int)Math.Floor(line.Capacity * factor) - line.Reserved - line.LastBuilt);

    internal static int LineRank(IndustryHardwareLine line) => (line.Tooling == IndustryTooling.Assembly ? 10 : 0) + line.Process;

    internal static int ComponentLimit(IndustryHardwareProduct model, IndustryHardwareDevelopmentState development, string order) =>
        model.Blueprint.ChipId == null ? int.MaxValue : development.AllocatedChips.GetValueOrDefault(order);

    internal static IndustryChipAllocationPriority ModelPriority(IndustryHardwareProduct model) =>
        model.Blueprint.Slim ? IndustryChipAllocationPriority.Slim : IndustryChipAllocationPriority.Flagship;
}

public partial class GameManager
{
    private static string CapacityKey(IndustryHardwareProduct product) => FormattableString.Invariant($"model/{product.Id}");
    private static string CapacityKey(IndustryChipProject chip) => "chip/" + chip.Id;
    private int CapacityRank(string key) => Hardware.ProductionPriority?.GetValueOrDefault(key) ?? 0;
    private double HardwareProductionAvailability => IndustryFactoryAvailability * (ActiveIncident("fire") ? .65 : 1);
    private int[] HardwareProductionBids(double availability)
    {
        double priority = ActiveIncident("fire") ? Math.Min(1, .25 + Math.Log(1 + Engineering.OrdersPlaced) / 12) : 1;
        return Enum.GetValues<IndustryBid>().Select(bid => (int)(IndustryHardwareDesign.BidCapacity(bid) * availability * priority)).ToArray();
    }

    private static IOrderedEnumerable<T> CapacityOrder<T>(IEnumerable<T> work, Func<T, int> contractUnits,
        Func<T, double> relationship, Func<T, int> rank) =>
        work.OrderByDescending(contractUnits).ThenByDescending(relationship).ThenByDescending(rank);

    private double LineProductionFactor(IndustryHardwareLine line) =>
        1 - (double)ModelIncidentImpact(LatestFactoryReceipt([line])?.Region ?? EngineeringFabRegion,
            WorldEconomy.EconomyIncidentKind.FactoryFire);
}
