using System;
using System.Collections.Generic;

// Wafers are equivalent starts, including fractional starts in small production lots.
public sealed record SiliconMaterialBook
{
    public int Month { get; init; }
    public double OpeningWafers { get; init; }
    public double Wafers { get; init; }
    public double IncomingWafers { get; init; }
    public double StartedWafers { get; init; }
    public long Packages { get; init; }
    public decimal Billed { get; init; }
    public double SpotWafers { get; init; }
    public long SpotPackages { get; init; }
    public Dictionary<int, double> SpotNodeWafers { get; init; } = new();
    public Dictionary<int, double> NodeWafers { get; init; } = new();
}

internal static class SiliconSupplyRules
{
    internal const double PackageSlotsPerReferenceUnit = 1.30;

    internal static long TestedPackages(int flagship, double cutPerFlagship, double carry = 0) =>
        flagship == 0 ? 0 : (long)Math.Min(long.MaxValue / 2d, flagship + Math.Floor(carry + flagship * cutPerFlagship + 1e-10));
    private const double BufferMonths = 1.25;

    // Concentration in the raw-wafer upstream adds receipt loss beyond fab downtime.
    internal static double InputDisruption(double fabOutage) => Math.Clamp(1.7 * fabOutage, 0, 1);

    // The inbound order placed after starts arrives next month. A disruption curtails receipts;
    // lost receipts are reordered as part of the next order-up-to calculation.
    internal static SiliconMaterialBook Project(SiliconMaterialBook saved, int month, double capacity, double disruption)
    {
        double target = capacity * BufferMonths;
        if (saved == null || saved.Month > month) {
            double initial = target * (1 - disruption);
            return new() { Month = month, OpeningWafers = initial, Wafers = initial, IncomingWafers = target - initial };
        }
        if (saved.Month == month) return saved;
        double opening = saved.Wafers + saved.IncomingWafers * (1 - disruption);
        // An idle supplier replenishes at most one month of actual input capacity per missed close.
        // Never discard paid inventory after downsizing or refill through a full outage.
        int idle = month - saved.Month - 1;
        if (idle > 0 && opening < target)
            opening += Math.Min(target - opening, idle * capacity * (1 - disruption));
        return new() { Month = month, OpeningWafers = opening, Wafers = opening, IncomingWafers = Math.Max(0, target - opening) };
    }

    internal static SiliconMaterialBook Consume(SiliconMaterialBook book, double starts, long packages, decimal billed,
        int process = 0, bool spot = false)
    {
        double wafers = Math.Max(0, book.Wafers - starts);
        var nodes = book.NodeWafers;
        var spotNodes = book.SpotNodeWafers;
        if (process > 0) nodes = new(nodes) { [process] = nodes.GetValueOrDefault(process) + starts };
        if (spot && process > 0) spotNodes = new(spotNodes) { [process] = spotNodes.GetValueOrDefault(process) + starts };
        return book with { Wafers = wafers, StartedWafers = book.StartedWafers + starts,
            IncomingWafers = book.IncomingWafers + Math.Min(book.Wafers, starts), Packages = book.Packages + packages,
            Billed = book.Billed + billed, SpotWafers = book.SpotWafers + (spot ? starts : 0),
            SpotPackages = book.SpotPackages + (spot ? packages : 0), SpotNodeWafers = spotNodes, NodeWafers = nodes };
    }

    internal static double SpotMultiplier(double capacity, double materials, double waferDemand, double running,
        double nodeCapacity, double nodeDemand, double packaging, double packageDemand)
    {
        double materialShortage = Math.Clamp(1 - materials / Math.Max(1e-9, capacity), 0, 1);
        double pressure = Math.Max(waferDemand / Math.Max(1e-9, capacity * running),
            Math.Max(nodeDemand / Math.Max(1e-9, nodeCapacity * running), packageDemand / Math.Max(1, packaging * running)));
        return 1 + .22 * materialShortage + .14 * (1 - running) + .35 * Math.Clamp((pressure - .55) / .45, 0, 1);
    }

    internal static double ContractMultiplier(double spotMultiplier) => 1 + .35 * (spotMultiplier - 1);

    internal static void Validate(Dictionary<string, SiliconMaterialBook> inventory, int month)
    {
        if (inventory == null) throw new System.Text.Json.JsonException("Missing silicon stock book");
        foreach (var (key, row) in inventory) {
            if (string.IsNullOrWhiteSpace(key) || row == null || row.Month < 0 || row.Month > month ||
                !NonNegative(row.OpeningWafers) || !NonNegative(row.Wafers) || !NonNegative(row.IncomingWafers) ||
                !NonNegative(row.StartedWafers) || !NonNegative(row.SpotWafers) ||
                Math.Abs(row.OpeningWafers - row.Wafers - row.StartedWafers) > 1e-7 ||
                row.SpotWafers > row.StartedWafers + 1e-7 || row.Packages < 0 || row.Billed < 0 ||
                row.SpotPackages < 0 || row.SpotPackages > row.Packages ||
                !ValidNodes(row.NodeWafers) || !ValidNodes(row.SpotNodeWafers))
                throw new System.Text.Json.JsonException("Invalid silicon stock book");
        }

        static bool NonNegative(double amount) => double.IsFinite(amount) && amount >= 0;
        static bool ValidNodes(Dictionary<int, double> nodes)
        {
            if (nodes == null || nodes.Count > 8) return false;
            foreach (var (node, starts) in nodes)
                if (node is < 1 or > 8 || !NonNegative(starts)) return false;
            return true;
        }
    }
}
