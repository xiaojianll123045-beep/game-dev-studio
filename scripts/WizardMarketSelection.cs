using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class WizardMarketSelection
{
    internal readonly record struct TargetIsa(string SystemId, string IsaId);
    private readonly Dictionary<TargetIsa, double> units = new();
    private readonly (TargetIsa[] Routes, double Units)[] overlaps;
    internal double SelectedUnits { get; }

    internal WizardMarketSelection(IEnumerable<(TargetIsa Route, TechMarketDevice Device)> matches)
    {
        // The market snapshot partitions physical devices by installation. A model and
        // the OS it runs can match the same partition; count that partition only once.
        var multiple = new Dictionary<string, (TargetIsa[] Routes, double Units)>(StringComparer.Ordinal);
        foreach (var group in matches.GroupBy(x => x.Device, ReferenceEqualityComparer.Instance))
        {
            double active = group.First().Device.ActiveUnits;
            if (active <= 0 || !double.IsFinite(active)) continue;
            var routes = group.Select(x => x.Route).Distinct().ToArray();
            foreach (var route in routes) units[route] = units.GetValueOrDefault(route) + active;
            SelectedUnits += active;
            if (routes.Length > 1)
            {
                // Collapse regions and installation cohorts with the same overlap before querying languages.
                var ordered = routes.OrderBy(route => route.SystemId, StringComparer.Ordinal)
                    .ThenBy(route => route.IsaId, StringComparer.Ordinal).ToArray();
                string key = string.Concat(ordered.Select(route => $"{route.SystemId.Length}:{route.SystemId}{route.IsaId.Length}:{route.IsaId}"));
                multiple[key] = (ordered, multiple.GetValueOrDefault(key).Units + active);
            }
        }
        overlaps = multiple.Values.ToArray();
    }

    internal double Units(IEnumerable<TargetIsa> routes)
    {
        var chosen = routes.ToHashSet();
        double total = chosen.Sum(route => units.GetValueOrDefault(route));
        foreach (var (matching, count) in overlaps)
        {
            int covered = matching.Count(chosen.Contains);
            if (covered > 1) total -= (covered - 1) * count;
        }
        return Math.Clamp(total, 0, SelectedUnits);
    }
}

public partial class GameManager
{
    internal IEnumerable<(string Isa, TechMarketDevice Device)> WizardMarketTargetDevices(string system, int major)
    {
        var snapshot = ReadTechMarketAudience();
        const string prefix = "isa-model/";
        if (system.StartsWith(prefix, StringComparison.Ordinal))
        {
            if (!int.TryParse(system.AsSpan(prefix.Length), out int id) || ResolveOwnTarget(id) is not { } model) yield break;
            foreach (var product in SignedTargetModels(model))
            {
                string hardware = RivalHardwareId(product);
                string alias = TechMarketSnapshot.ModelAlias(hardware);
                if (alias == null) continue;
                foreach (var device in snapshot.SystemDevices(alias))
                {
                    if (TechMarketSnapshot.ModelAlias(device.DeviceId) != alias) continue;
                    string isa = WizardModelInstructionSet(system, OsHardwareBlueprint(device.DeviceId) ?? model.Specification);
                    if (isa != null) yield return (isa, device);
                }
            }
            yield break;
        }
        foreach (var device in snapshot.SystemDevices(system))
        {
            if (device.SystemId != system || device.MajorVersion != major) continue;
            string isa = device.IsaId ?? (OsProjects.FindProduct(system) is { } product
                ? product.FindVersion(major)?.Hardware.FirstOrDefault(item => item.Id == OsHardwareTargetId(product, major, device.DeviceId))?.CpuFamily
                : FindAnnualPlatform(system, major)?.IsaId ?? WizardHistoricalInstructionSet(system));
            if (isa != null) yield return (isa, device);
        }
    }
}
