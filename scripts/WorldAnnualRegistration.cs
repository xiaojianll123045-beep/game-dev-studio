using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

internal sealed partial class WorldAnnualRegistration
{
    internal const string Version = "annual-registration/1";
    private static readonly Lazy<WorldAnnualRegistration> Prepared = new(Read);
    internal static WorldAnnualRegistration Loaded => Prepared.Value;

    internal sealed record Entry(string EconomyId, string RegionId, DateOnly From, DateOnly? Until, string Source);
    private sealed record AnnualWeight(int Year, string EconomyId, decimal Institutional, decimal Household, decimal Startup);
    private readonly ILookup<string, Entry> entries;
    private readonly IReadOnlyDictionary<(int Year, string EconomyId), AnnualWeight> weights;
    internal string Fingerprint { get; }

    private WorldAnnualRegistration(ImmutableArray<Entry> roster)
    {
        var market = new List<AnnualWeight>();
        foreach (string id in roster.Select(row => row.EconomyId).Distinct(StringComparer.Ordinal))
        {
            for (int year = WorldAnnualEngine.FirstYear; year < WorldOpening.Years[^1]; year++)
            {
                int evidenceYear = Math.Max(WorldAnnualEngine.FirstYear, year - 1);
                var census = EconomyData.Get(id, evidenceYear);
                var policy = EconomyTrade.Policy(id, year);
                decimal institution = census.Population * (decimal)census.Institutional;
                decimal disposable = (decimal)(census.Low * census.LowShare + census.Middle * census.MiddleShare + census.High * census.HighShare);
                decimal audience = census.Computers + .015m * Math.Max(0, census.Population - census.Computers);
                market.Add(new(year, id, institution, audience * disposable, Math.Clamp((decimal)policy.Startup / 100m, 0m, 1m)));
            }
        }
        entries = roster.ToLookup(row => row.RegionId, StringComparer.Ordinal);
        weights = market.ToDictionary(row => (row.Year, row.EconomyId));
        Fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Version, roster, market })));
    }

    internal Entry Choose(IndustryReplayState random, string companyId, string regionId, DateOnly foundedOn, string industry)
    {
        var candidates = entries[regionId].Where(row => row.From <= foundedOn && (row.Until == null || foundedOn < row.Until.Value))
            .Select(row => (Entry: row, Weight: WeightOf(weights[(foundedOn.Year, row.EconomyId)], industry)))
            .Where(row => row.Weight > 0).ToArray();
        if (candidates.Length == 0) return null;

        decimal total = candidates.Sum(row => row.Weight);
        ulong word = random.DomainSeed($"{Version}/{companyId}");
        decimal remaining = total * ((word >> 11) / 9007199254740992m);
        foreach (var candidate in candidates)
        {
            if (remaining < candidate.Weight) return candidate.Entry;
            remaining -= candidate.Weight;
        }
        return candidates[^1].Entry;
    }

    private static decimal WeightOf(AnnualWeight weight, string industry) =>
        // Hardware uses institutional purchasing demand as a market proxy. It carries no factory capacity.
        weight.Startup * (industry is "games" or "software" ? weight.Household : weight.Institutional);

    internal static bool IsEconomyId(string id) => id is { Length: 3 } && id.All(ch => ch is >= 'A' and <= 'Z');
}

