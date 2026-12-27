using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ResearchPortfolio;

internal sealed record LegacyFunding(int SavedCommitment, bool RecognizedBySlot, int LastSettledMonth, int LastPortfolioCharge,
    string Primary, string Secondary);
internal sealed record PolicyRead(ResearchPolicy Policy, LegacyFunding Legacy);

internal static class LegacyPortfolioReader
{
    // A missing new field is passed as null. A present JSON null or malformed new policy must fail the load.
    // legacyTechnology is industryCampaign.Technology from the same slot. Slot rules have already been resolved.
    internal static PolicyRead Read(JsonElement? savedPolicy, JsonElement legacyTechnology, IReadOnlyCollection<int> slotFundingLevels,
        int companyId, int nextCloseMonth, PortfolioRules rules)
    {
        if (savedPolicy.HasValue)
        {
            var p = savedPolicy.Value.Deserialize<ResearchPolicy>(PortfolioRules.ReadOptions) ?? throw new JsonException("Missing saved research policy.");
            rules.CheckPolicy(p);
            if (p.CompanyId != companyId) throw new InvalidDataException("Policy belongs to a different company.");
            return new(p, null);
        }
        if (legacyTechnology.ValueKind != JsonValueKind.Object || slotFundingLevels == null || slotFundingLevels.Count == 0 || slotFundingLevels.Any(x => x < 0))
            throw new InvalidDataException("Missing legacy technology or active slot funding rules.");
        int amount = IntOrZero(legacyTechnology, "MonthlyFunding"), settled = IntOrZero(legacyTechnology, "LastSettledMonth");
        int lastCharge = IntOrZero(legacyTechnology, "LastPortfolioCharge");
        string primary = legacyTechnology.TryGetProperty("ResearchFocus", out var first) ? first.GetString() : "balanced";
        string secondary = legacyTechnology.TryGetProperty("SecondaryResearchFocus", out var second) ? second.GetString() : null;
        var buckets = rules.LegacyColumns.Select(c => c.Bucket).ToHashSet(StringComparer.Ordinal);
        if (amount < 0 || settled < 0 || nextCloseMonth <= settled || lastCharge < 0 ||
            (primary == "balanced" ? secondary != null : !buckets.Contains(primary)) ||
            (secondary != null && (!buckets.Contains(secondary) || primary == secondary))) throw new InvalidDataException("Invalid legacy research state.");
        int selected = primary == "balanced" ? 0 : secondary == null ? 1 : 2;
        var shares = rules.DomainIds.ToDictionary(id => id, _ => Ratio.Zero, StringComparer.Ordinal);
        foreach (var column in rules.LegacyColumns)
        {
            Ratio weight = selected == 0 ? Ratio.One / buckets.Count : rules.LegacyBaseShare;
            if (column.Bucket == primary || column.Bucket == secondary) weight += (Ratio.One - rules.LegacyBaseShare * buckets.Count) / selected;
            foreach (var d in column.Domains) shares[d.DomainId] += weight * d.Share;
        }
        bool supported = slotFundingLevels.Contains(amount);
        var policy = new ResearchPolicy(companyId, nextCloseMonth, BudgetMode.Fixed, amount, Ratio.Zero,
            [.. shares.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => new DomainShare(d.Key, d.Value))], []);
        rules.CheckPolicy(policy);
        return new(policy, new(amount, supported, settled, lastCharge, primary, secondary));
    }

    private static int IntOrZero(JsonElement obj, string key) => obj.TryGetProperty(key, out var value) ? value.GetInt32() : 0;
}
