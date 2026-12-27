using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public enum IndustryChronicleKind { CompanyFounded, CompanyExited, Leadership, First, Product, MarketShare, Acquisition, PlayerImpact }
public enum IndustryChronicleSource { Opening, CompanyRegister, PublicRelease, Shipment, TechnologyRecord, MarketReport, CompletedDeal, PlayerRecord }
public enum IndustryChronicleQuality { Confirmed, Estimated, Unknown }

// Month dates the evidence and AvailableMonth dates its disclosure to the player.
// Only MarketShare carries a quantity. Value, Low and High are fractions of the same market.
public sealed record IndustryChronicleEntry(int Month, int AvailableMonth, IndustryChronicleKind Kind,
    IndustryChronicleSource Source, IndustryChronicleQuality Quality, string Subject, string Evidence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string Company = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string CompanyName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string Related = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string RelatedName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string TextKey = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool PlayerInvolved = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Value = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Low = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? High = null);

public partial class IndustryCampaignData
{
    public IndustryChronicleData Chronicle { get; set; } = new();
}

public sealed class IndustryChronicleData
{
    private const int RecentShareMonths = 24;
    private const int ShareHistoryYears = 30;
    internal const int MaxQueryRows = 500;
    public int ObservedMonth { get; set; } = -1;
    public long AcquisitionSequence { get; set; }
    private ImmutableSortedDictionary<string, IndustryChronicleEntry> entries =
        ImmutableSortedDictionary.Create<string, IndustryChronicleEntry>(StringComparer.Ordinal);
    public ImmutableSortedDictionary<string, IndustryChronicleEntry> Entries {
        get => entries;
        set => entries = value?.WithComparers(StringComparer.Ordinal);
    }

    internal static int Limit(IndustryChronicleKind kind) => kind switch {
        IndustryChronicleKind.First => 512,
        IndustryChronicleKind.Product => 720,
        IndustryChronicleKind.MarketShare => 900,
        IndustryChronicleKind.CompanyFounded or IndustryChronicleKind.CompanyExited => 420,
        _ => 240
    };

    internal void Merge(IEnumerable<KeyValuePair<string, IndustryChronicleEntry>> incoming, int through)
    {
        var next = Entries.ToBuilder();
        var touched = new HashSet<IndustryChronicleKind> { IndustryChronicleKind.MarketShare };
        foreach (var (id, row) in incoming) {
            if (next.ContainsKey(id)) continue;
            next.Add(id, row);
            touched.Add(row.Kind);
        }
        foreach (var group in next.Where(pair => touched.Contains(pair.Value.Kind)).GroupBy(pair => pair.Value.Kind).ToArray()) {
            var rows = group.OrderByDescending(pair => pair.Value.Month)
                .ThenByDescending(pair => pair.Value.AvailableMonth).ThenByDescending(pair => pair.Key, StringComparer.Ordinal).ToArray();
            if (group.Key == IndustryChronicleKind.MarketShare) {
                // Keep recent monthly reports, then one retained observation per company and game year.
                // Missing months stay missing. No averaging or interpolation of estimates.
                var oldYears = new HashSet<(string, string, int)>();
                foreach (var (id, row) in rows) {
                    if ((long)row.Month <= through - (long)ShareHistoryYears * 12 ||
                        row.Month <= through - RecentShareMonths && !oldYears.Add((row.Company, row.Subject, row.Month / 12)))
                        next.Remove(id);
                }
            }
            int kept = 0;
            foreach (var (id, _) in rows)
                if (next.ContainsKey(id) && ++kept > Limit(group.Key)) next.Remove(id);
        }
        Entries = next.ToImmutable();
    }

    internal IndustryChronicleEntry[] Query(int asOf, IndustryChronicleKind? kind, string company, string subject, int limit)
    {
        if (limit <= 0) return [];
        return Entries.Where(pair => {
            var row = pair.Value;
            return row.AvailableMonth <= asOf && (!kind.HasValue || row.Kind == kind.Value) &&
                (company == null || row.Company == company || row.Kind == IndustryChronicleKind.Acquisition && row.Related == company) &&
                (subject == null || row.Subject == subject || row.Kind == IndustryChronicleKind.Product && row.Related == subject);
        }).OrderByDescending(pair => pair.Value.Month).ThenByDescending(pair => pair.Value.AvailableMonth)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal).Take(Math.Min(MaxQueryRows, limit)).Select(pair => pair.Value).ToArray();
    }

    internal void Validate(int month, int lastClose)
    {
        if (ObservedMonth < -1 || ObservedMonth > lastClose || AcquisitionSequence < 0 || Entries == null ||
            Entries.Count > Enum.GetValues<IndustryChronicleKind>().Sum(Limit)) throw new JsonException("Invalid industry chronicle");
        var counts = new int[Enum.GetValues<IndustryChronicleKind>().Length];
        foreach (var (key, row) in Entries) {
            if (string.IsNullOrWhiteSpace(key) || row == null || string.IsNullOrWhiteSpace(row.Subject) || string.IsNullOrWhiteSpace(row.Evidence) ||
                !Enum.IsDefined(row.Kind) || !Enum.IsDefined(row.Source) || !Enum.IsDefined(row.Quality) || ++counts[(int)row.Kind] > Limit(row.Kind) ||
                row.Month < 0 || row.AvailableMonth < row.Month || row.AvailableMonth > month || !ValidReading(row) ||
                row.Company == null && row.Kind != IndustryChronicleKind.First ||
                row.Kind == IndustryChronicleKind.Acquisition && (string.IsNullOrWhiteSpace(row.Related) || row.Company == row.Related ||
                    row.Source != IndustryChronicleSource.CompletedDeal) ||
                row.Kind == IndustryChronicleKind.MarketShare && row.Source != IndustryChronicleSource.MarketReport)
                throw new JsonException("Invalid industry chronicle entry");
        }
    }

    private static bool ValidReading(IndustryChronicleEntry row)
    {
        if (row.Kind != IndustryChronicleKind.MarketShare || row.Quality == IndustryChronicleQuality.Unknown)
            return row.Value == null && row.Low == null && row.High == null;
        if (row.Value is not (>= 0 and <= 1)) return false;
        if (row.Quality == IndustryChronicleQuality.Confirmed) return row.Low == null && row.High == null;
        return row.Low is >= 0 and <= 1 && row.High is >= 0 and <= 1 && row.Low <= row.Value && row.Value <= row.High;
    }
}

public partial class GameManager
{
    internal IReadOnlyList<IndustryChronicleEntry> IndustryChronicleEntries(IndustryChronicleKind? kind = null,
        string company = null, string subject = null, int? asOfMonth = null, int limit = 200) =>
        HasIndustryCampaign ? Industry.Chronicle.Query(Math.Min(GameMonth, asOfMonth ?? GameMonth), kind, company, subject, limit) : [];

    internal string IndustryChronicleCompanyName(string company)
    {
        if (company == PlayerTechCompany) return Founder?.CompanyName ?? "";
        return HasIndustryCampaign ? Industry.Chronicle.Entries.Values.FirstOrDefault(row => row.AvailableMonth <= GameMonth && row.Company == company && row.CompanyName != null)?.CompanyName
            ?? Industry.Chronicle.Entries.Values.FirstOrDefault(row => row.AvailableMonth <= GameMonth &&
                row.Kind == IndustryChronicleKind.Acquisition && row.Related == company)?.RelatedName ?? "" : "";
    }

    internal static void ValidateIndustryChronicle(IndustryCampaignData state, int month) =>
        (state.Chronicle ?? throw new JsonException("Missing industry chronicle")).Validate(month, state.LastMonth);
}
