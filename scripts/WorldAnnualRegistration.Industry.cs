using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

internal sealed partial class WorldAnnualRegistration
{
    internal sealed record Market(Entry Office, decimal Household, decimal Institutional, decimal Startup, decimal Investment, long Workforce);

    private readonly object industryInputsGate = new();
    private IReadOnlyDictionary<(int Year, string Economy), (decimal Investment, long Workforce)> preparedIndustryInputs;
    internal string IndustryFingerprint { get; private set; }
    internal bool HasEvidence => entries.Count > 0;

    internal static WorldAnnualRegistration RequireLoaded() => Loaded is { HasEvidence: true } registry ? registry :
        throw new InvalidDataException($"{ResourcePath}: missing or empty registration resource");

    internal void PrepareIndustryInputs()
    {
        lock (industryInputsGate)
        {
            if (preparedIndustryInputs != null) return;
            var inputs = weights.Keys.ToDictionary(key => key, key =>
            {
                int knownYear = Math.Max(WorldAnnualEngine.FirstYear, key.Year - 1);
                var census = EconomyData.Get(key.EconomyId, knownYear);
                var policy = EconomyTrade.Policy(key.EconomyId, key.Year);
                return (Math.Clamp((decimal)policy.Investment / 100m, 0m, 1m), census.Population / 2);
            });
            SetIndustryInputs(inputs);
        }
    }

    private void SetIndustryInputs(IReadOnlyDictionary<(int Year, string EconomyId), (decimal Investment, long Workforce)> inputs)
    {
        var ordered = inputs.OrderBy(row => row.Key.Year).ThenBy(row => row.Key.EconomyId, StringComparer.Ordinal)
            .Select(row => new { row.Key.Year, row.Key.EconomyId, row.Value.Investment, row.Value.Workforce });
        IndustryFingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(ordered)));
        preparedIndustryInputs = inputs;
    }

    internal WorldAnnualRegistration WithIndustryInputs(Func<int, string, decimal, long, (decimal Investment, long Workforce)> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        PrepareIndustryInputs();
        var copy = new WorldAnnualRegistration(this);
        copy.SetIndustryInputs(preparedIndustryInputs.ToDictionary(row => row.Key, row =>
        {
            var result = transform(row.Key.Year, row.Key.Economy, row.Value.Investment, row.Value.Workforce);
            if (result.Investment < 0 || result.Investment > 1 || result.Workforce < 0)
                throw new ArgumentOutOfRangeException(nameof(transform));
            return result;
        }));
        return copy;
    }

    private WorldAnnualRegistration(WorldAnnualRegistration source)
    {
        entries = source.entries;
        weights = source.weights;
        Fingerprint = source.Fingerprint;
    }

    internal IReadOnlyList<Market> IndustryMarkets(string region, DateOnly on) => entries[region]
        .Where(row => row.From <= on && (row.Until == null || on < row.Until.Value))
        .Select(row =>
        {
            var market = weights[(on.Year, row.EconomyId)];
            var inputs = preparedIndustryInputs[(on.Year, row.EconomyId)];
            return new Market(row, market.Household, market.Institutional, market.Startup, inputs.Investment, inputs.Workforce);
        }).ToArray();

    internal bool TryGetEvidence(string regionId, string economyId, DateOnly foundedOn, out string sourceId)
    {
        sourceId = entries[regionId].FirstOrDefault(row => row.EconomyId == economyId && row.From <= foundedOn &&
            (row.Until == null || foundedOn < row.Until.Value))?.Source;
        return sourceId != null;
    }

    internal bool Verifies(WorldAnnualFirm firm) =>
        TryGetEvidence(firm.RegionId, firm.RegisteredEconomyId, firm.FoundedOn, out var sourceId) && sourceId == firm.RegistrationSource;
}
