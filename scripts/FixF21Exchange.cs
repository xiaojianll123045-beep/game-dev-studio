using System;
using System.Collections.Generic;
using System.Text.Json;

internal sealed record FixF21Currency(string Code, decimal ReferenceRate, double MonthlyCycle, double Phase);

internal static class FixF21Exchange
{
    private static readonly Lazy<Dictionary<string, FixF21Currency>> Currencies = new(() =>
        JsonSerializer.Deserialize<Dictionary<string, FixF21Currency>>(
            Godot.FileAccess.GetFileAsString("res://scripts/world_economy/fix_f21_fx.json")));

    internal static FixF21Currency Market(string region) => Currencies.Value.TryGetValue(region, out var currency)
        ? currency : Currencies.Value[EconomicRegionCatalog.LegacyId(region) ?? region];

    internal static decimal Rate(FixF21Currency currency, int year, int month) => currency.ReferenceRate *
        (1 + (decimal)(currency.MonthlyCycle * Math.Sin(((year - 1980) * 12 + month - 1) * Math.PI / 18 + currency.Phase)));
}

public sealed record FixF21ForeignAmount(string Currency, decimal Units, decimal BookingRate)
{
    internal decimal Convert(decimal rate) => Math.Round(Units * rate, 2);
}

internal sealed record FixF21FoundryQuote(int Capacity, decimal Deposit, FixF21ForeignAmount ForeignUnit,
    decimal UnitPrice, decimal MonthlyDueAtQuote, decimal Duty, decimal UnusedMinimum, string UnavailableReason)
{
    internal decimal InputVat { get; init; }
}
