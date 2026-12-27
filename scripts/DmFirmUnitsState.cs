using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public enum DmFirmUnitLevel { Player, Focus, Grouped, PendingCountry }

public sealed record DmFirmCountryRegistration(string Economy, string Region, int RegisteredMonth);
public sealed record DmFirmUnitKey(string Economy, EmpireKind Industry, int SizeBand, int TechnologyBand, string Currency);

// Members are permanent company IDs. Units schedule shared inputs only; they own no resources.
public sealed record DmFirmUnit(DmFirmUnitKey Key, long NominalSize, int Ordinal, bool Remainder, int[] Members);
public sealed record DmFirmUnitFocus(int CompanyId, DmFirmUnitLevel Level, DmFirmUnitKey Key, int LastFocusMonth);
public sealed record DmFirmCountryCount(string Economy, long Enterprises, long NominalSize);

public sealed class DmFirmUnitsState
{
    public int Month { get; set; } = -1;
    public Dictionary<int, DmFirmCountryRegistration> RegisteredCountries { get; set; } = new();
    public DmFirmCountryCount[] Countries { get; set; } = [];
    public DmFirmUnit[] Units { get; set; } = [];
    public DmFirmUnitFocus[] Independent { get; set; } = [];
}

public sealed partial class DmEnterpriseState
{
    public DmFirmUnitsState Units { get; set; } = new();

    partial void ValidateUnits(int committedMonth)
    {
        if (Units == null || Units.Month != (committedMonth < EffectiveMonth ? -1 : committedMonth) || Units.RegisteredCountries == null ||
            Units.Countries == null || Units.Units == null || Units.Independent == null ||
            Units.Month == -1 && (Units.Countries.Length != 0 || Units.Units.Length != 0 || Units.Independent.Length != 0))
            throw new JsonException("Invalid enterprise unit watermark");
        foreach (var (id, registration) in Units.RegisteredCountries)
            if (id <= 0 || registration == null || registration.RegisteredMonth < EffectiveMonth || registration.RegisteredMonth > committedMonth ||
                EconomicRegionCatalog.CanonicalEconomy(registration.Economy) != registration.Economy || registration.Economy == null ||
                EconomicRegionCatalog.ForEconomy(registration.Economy) != registration.Region)
                throw new JsonException("Invalid enterprise country evidence");

        var cardinalities = new Dictionary<string, long>(StringComparer.Ordinal);
        var identities = new HashSet<int>();
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var country in Units.Countries)
            if (country == null || country.Economy == null || EconomicRegionCatalog.CanonicalEconomy(country.Economy) != country.Economy ||
                country.Enterprises <= 0 || country.NominalSize != DmCountryUnits.NominalSize(country.Enterprises) ||
                !sizes.TryAdd(country.Economy, country.NominalSize)) throw new JsonException("Invalid enterprise country size");

        foreach (var row in Units.Independent)
        {
            if (row == null || row.CompanyId < 0 || !identities.Add(row.CompanyId) || row.LastFocusMonth < -1 ||
                row.LastFocusMonth > Units.Month || (row.CompanyId == 0) != (row.Level == DmFirmUnitLevel.Player) ||
                row.Level is not (DmFirmUnitLevel.Player or DmFirmUnitLevel.Focus or DmFirmUnitLevel.PendingCountry) ||
                row.Level == DmFirmUnitLevel.Focus && (row.LastFocusMonth < 0 || Units.Month - row.LastFocusMonth >= 3) ||
                row.Level == DmFirmUnitLevel.PendingCountry && (row.Key != null || row.LastFocusMonth != -1) ||
                row.CompanyId > 0 && row.Key != null && !RegisteredAtFreeze(row.CompanyId, row.Key.Economy))
                throw new JsonException("Invalid independent enterprise");
            if (row.Key != null) Count(row.Key, 1);
        }
        foreach (var group in Units.Units.GroupBy(row => row?.Key))
        {
            int ordinal = 0;
            bool remainder = false;
            int previousId = 0;
            foreach (var row in group)
            {
                if (row?.Key == null || row.Members == null || row.Members.Length == 0 || remainder ||
                    row.Ordinal != ordinal++ || !sizes.TryGetValue(row.Key.Economy ?? "", out long size) || row.NominalSize != size ||
                    (row.Remainder ? row.Members.LongLength >= size : row.Members.LongLength != size))
                    throw new JsonException("Invalid enterprise unit partition");
                foreach (int id in row.Members)
                {
                    if (id <= previousId || !identities.Add(id) || !RegisteredAtFreeze(id, row.Key.Economy))
                        throw new JsonException("Invalid enterprise unit member");
                    previousId = id;
                }
                remainder = row.Remainder;
                Count(row.Key, row.Members.Length);
            }
        }
        if (Units.Countries.Any(row => cardinalities.GetValueOrDefault(row.Economy) != row.Enterprises))
            throw new JsonException("Enterprise country count does not reconcile");

        bool RegisteredAtFreeze(int id, string economy) => Units.RegisteredCountries.TryGetValue(id, out var registered) &&
            registered.Economy == economy && registered.RegisteredMonth <= Units.Month;

        void Count(DmFirmUnitKey key, int members)
        {
            if (key.Economy == null || !sizes.ContainsKey(key.Economy) || !Enum.IsDefined(key.Industry) ||
                key.SizeBand is < 0 or > 3 || key.TechnologyBand is < 0 or > 3 || key.Currency != "SIM")
                throw new JsonException("Invalid enterprise grouping key");
            cardinalities[key.Economy] = cardinalities.GetValueOrDefault(key.Economy) + members;
        }
    }
}

internal sealed record DmFirmUnitsView(int Month, IReadOnlyList<DmFirmCountryCount> Countries,
    IReadOnlyList<DmFirmUnitFocus> Independent, IReadOnlyList<DmFirmUnitView> Units);
internal sealed record DmFirmUnitView(DmFirmUnitKey Key, long NominalSize, int Ordinal, bool Remainder, IReadOnlyList<int> Members);
