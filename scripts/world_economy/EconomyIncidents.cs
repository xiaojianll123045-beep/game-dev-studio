using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace WorldEconomy;

internal enum EconomyIncidentKind { FactoryFire, Tariff }
internal sealed record EconomyIncident(Area Area, EconomyIncidentKind Kind, int Start, int Until, decimal Impact);
internal sealed record EconomyIncidentRules(decimal MonthlyFireProbability, decimal FireCapacityLoss, int FireMonths,
    decimal ImportPressureThreshold, decimal TariffSurcharge, int TariffMonths, int TariffCooldown, decimal RecessionDemandLoss)
{
    internal bool Valid => MonthlyFireProbability is >= 0 and <= 1 && FireCapacityLoss is >= 0 and <= 1 && FireMonths > 0 &&
        ImportPressureThreshold is >= 0 and <= 1 && TariffSurcharge is >= 0 and <= 1 && TariffMonths > 0 && TariffCooldown >= TariffMonths &&
        RecessionDemandLoss is >= 0 and <= 1;
}

internal static class EconomyIncidents
{
    internal static decimal ImportPressure(Rules rules, decimal previous, IEnumerable<Entry> entries, RegionalClose close)
    {
        long imports = entries.OfType<ImportClearance>().Sum(i => i.Requested);
        long demand = close.Markets.Where(m => m.Next.Product is Product.Chips or Product.Devices).Sum(m => m.Orders);
        decimal observed = Math.Clamp(imports / (decimal)Math.Max(1, demand), 0, 1);
        return Math.Clamp(previous + rules.MemoryWeight * (observed - previous), 0, 1);
    }

    internal static ImmutableArray<EconomyIncident> Advance(Rules rules, World prior, int month, Area area, RegionalClose report)
        => Advance(rules, prior, month, area, report, prior.Regions.Any(r => r.Area == area && r.ImportPressure > 0) &&
            report.Trade.Any(t =>
            t.Cleared > 0 && t.Product is Product.Chips or Product.Devices));

    internal static ImmutableArray<EconomyIncident> Advance(Rules rules, World prior, int month, Area area, RegionalClose report, bool recurringImports)
    {
        if (rules.Incidents is not {} policy) return [];
        var priorIncidents = prior.Incidents.Where(i => i.Area == area).ToArray();
        var next = priorIncidents.Where(i => i.Kind == EconomyIncidentKind.Tariff ? i.Start + policy.TariffCooldown > month : i.Until > month).ToList();
        var lane = new IndustryReplayState { Seed = prior.Seed }.Get(FormattableString.Invariant($"economy/incident/{area}/{month}"));
        if (report.Fab is { Capacity: > 0 } fab && !next.Any(i => i.Kind == EconomyIncidentKind.FactoryFire) &&
            (decimal)lane.NextDouble() < policy.MonthlyFireProbability * ((decimal)fab.Made / fab.Capacity))
            next.Add(new(area,EconomyIncidentKind.FactoryFire,month,month+policy.FireMonths,policy.FireCapacityLoss));
        if (recurringImports && report.Next.ImportPressure >= policy.ImportPressureThreshold &&
            !next.Any(i => i.Kind == EconomyIncidentKind.Tariff))
            next.Add(new(area,EconomyIncidentKind.Tariff,month,month+policy.TariffMonths,policy.TariffSurcharge));
        return next.ToImmutableArray();
    }
}
