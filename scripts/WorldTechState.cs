#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public enum WorldTechEvidenceKind { Actual, Legacy, Snapshot, Acquisition, PartialProgress }

/// <summary>CompanyId is the recipient or researcher. SourceCompanyId identifies the counterparty
/// when applicable. Source is a stable method ID. EvidenceId identifies one receipt within TechId.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WorldTechEvidence(
    [property: JsonRequired, JsonPropertyName("techId")] string TechId,
    [property: JsonPropertyName("companyId")] string? CompanyId,
    [property: JsonRequired, JsonPropertyName("kind"), JsonConverter(typeof(WorldTechKindJsonConverter))] WorldTechEvidenceKind Kind,
    [property: JsonRequired, JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("month")] int? Month,
    [property: JsonRequired, JsonPropertyName("evidenceId")] string EvidenceId,
    [property: JsonPropertyName("sourceCompanyId")] string? SourceCompanyId = null,
    [property: JsonPropertyName("restorationGrade"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? RestorationGrade = null,
    [property: JsonPropertyName("licenseEndMonth"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? LicenseEndMonth = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WorldTechSave(
    [property: JsonRequired, JsonPropertyName("version")] int Version,
    [property: JsonRequired, JsonPropertyName("evidence")] IReadOnlyList<WorldTechEvidence> Evidence,
    [property: JsonPropertyName("withdrawnPublications"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, int>? WithdrawnPublications = null,
    [property: JsonPropertyName("dateStandards"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<WorldTechDateStandard>? DateStandards = null,
    [property: JsonPropertyName("withdrawnReleases"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, int>? WithdrawnReleases = null);

public sealed record WorldTechDateStandard(string CompanyId, string ProductLine, int Digits, int Month);

// Keep the save vocabulary exact. An omitted, numeric or compound kind must never become an Actual receipt.
internal sealed class WorldTechKindJsonConverter : JsonConverter<WorldTechEvidenceKind>
{
    public override WorldTechEvidenceKind Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && reader.GetString() is string name &&
            Enum.TryParse<WorldTechEvidenceKind>(name, out var kind) && Enum.GetName(kind) == name) return kind;
        throw new JsonException("Invalid world technology evidence kind.");
    }

    public override void Write(Utf8JsonWriter writer, WorldTechEvidenceKind value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Enum.GetName(value) ?? throw new JsonException("Invalid world technology evidence kind."));
}

/// <summary>One campaign, one simulation writer. All collections are persistent. The month undo
/// journal can restore the field references and any previously published view remains frozen.</summary>
public sealed partial class WorldTechState
{
    private const int SaveVersion = 1;
    private readonly Func<string, IReadOnlyList<string>?> prerequisitesFor;
    private sealed record Technology(WorldTechEvidence? First, ImmutableDictionary<string, WorldTechEvidence> ById,
        ImmutableDictionary<string, ImmutableList<string>> IdsByCompany)
    {
        internal IEnumerable<WorldTechEvidence> CompanyEvidence(string company)
        {
            if (!IdsByCompany.TryGetValue(company, out var ids)) yield break;
            foreach (string id in ids) yield return ById[id];
        }
    }
    private sealed record Holdings(ImmutableHashSet<string> Ids, ImmutableList<string> Ordered);
    private static readonly Technology EmptyTechnology = new(null,
        ImmutableDictionary.Create<string, WorldTechEvidence>(StringComparer.Ordinal),
        ImmutableDictionary.Create<string, ImmutableList<string>>(StringComparer.Ordinal));
    private static readonly Holdings EmptyHoldings = new(ImmutableHashSet.Create<string>(StringComparer.Ordinal), ImmutableList<string>.Empty);
    private ImmutableDictionary<string, Technology> technologies = ImmutableDictionary.Create<string, Technology>(StringComparer.Ordinal);
    private ImmutableDictionary<string, Holdings> holdings = ImmutableDictionary.Create<string, Holdings>(StringComparer.Ordinal);
    private ImmutableList<WorldTechEvidence> receipts = ImmutableList<WorldTechEvidence>.Empty;
    private ImmutableList<WorldTechEvidence>? indexedReceipts;
    private ILookup<string?, WorldTechEvidence>? byRecipient;
    internal IEnumerable<WorldTechEvidence> RecipientEvidence(string company)
    {
        if (!ReferenceEquals(indexedReceipts, receipts) || byRecipient == null)
        {
            byRecipient = receipts.ToLookup(row => row.CompanyId);
            indexedReceipts = receipts;
        }
        return byRecipient[company];
    }

    /// <param name="prerequisitesFor">Look up canonical IDs against the active catalog. Return null for
    /// unknown or inactive IDs, and an empty list for a known technology with no prerequisites.</param>
    public WorldTechState(Func<string, IReadOnlyList<string>?> prerequisitesFor) =>
        this.prerequisitesFor = prerequisitesFor ?? throw new ArgumentNullException(nameof(prerequisitesFor));

    public bool IsAvailable(string techId) => !string.IsNullOrEmpty(techId) &&
        technologies.TryGetValue(techId, out var tech) && tech.First != null && prerequisitesFor(techId) != null;

    /// <summary>Earliest documented world origin, including archived providers. Only Actual names a
    /// researcher. CompanyId on a Snapshot or Legacy receipt identifies a known holder, if any.</summary>
    public WorldTechEvidence? FirstEvidence(string techId) =>
        !string.IsNullOrEmpty(techId) && technologies.TryGetValue(techId, out var tech) ? tech.First : null;

    /// <summary>Whether this company has a documented acquisition, including expired licenses.</summary>
    public bool HasAcquired(string companyId, string techId) => !string.IsNullOrEmpty(companyId) && !string.IsNullOrEmpty(techId) &&
        holdings.TryGetValue(companyId, out var company) && company.Ids.Contains(techId);

    internal int CurrentLicenseMonth { get; set; }
    internal Func<int>? ReadLicenseMonth { get; set; }
    private int LicenseMonth => ReadLicenseMonth?.Invoke() ?? CurrentLicenseMonth;

    public bool CanUse(string companyId, string techId) => CanUseAt(companyId, techId, LicenseMonth);

    internal bool CanUseAt(string companyId, string techId, int month) => HasAcquired(companyId, techId) &&
        HasImplementation(companyId, technologies[techId], row => UsableAt(row, month));

    private static bool HasImplementation(string company, Technology tech, Func<WorldTechEvidence, bool> eligible) =>
        tech.CompanyEvidence(company).Any(row => row.Kind != WorldTechEvidenceKind.PartialProgress &&
            eligible(row) && CanCountShipmentAsImplementation(tech, row));

    private static bool UsableAt(WorldTechEvidence row, int month) => !(row.Month > month) &&
        (row.LicenseEndMonth is not int end || month < end);

    private static bool CanCountShipmentAsImplementation(Technology tech, WorldTechEvidence receipt) =>
        receipt.Source is not ("shipped_product" or "shipped_software") || !tech.CompanyEvidence(receipt.CompanyId!).Any(row =>
            row.LicenseEndMonth.HasValue && row.Month <= receipt.Month);

    internal bool HasExpiredUse(string companyId, string techId) => HasAcquired(companyId, techId) &&
        technologies[techId].CompanyEvidence(companyId).Any(row => row.LicenseEndMonth is int end && end <= LicenseMonth) &&
        !CanUse(companyId, techId);

    public IReadOnlyList<string> UsableTechIds(string companyId) =>
        !string.IsNullOrEmpty(companyId) && holdings.TryGetValue(companyId, out var company)
            ? company.Ordered.Where(id => CanUse(companyId, id)).ToImmutableArray() : ImmutableArray<string>.Empty;

    public double UsableRestorationGrade(string companyId, string techId) =>
        BestRestorationGrade(companyId, techId, row => UsableAt(row, LicenseMonth));

    /// <summary>Best documented grade by the requested date, including expired licenses.</summary>
    internal double RestorationGradeAt(string companyId, string techId, int month) =>
        BestRestorationGrade(companyId, techId, row => !(row.Month > month));

    private double BestRestorationGrade(string companyId, string techId, Func<WorldTechEvidence, bool> eligible)
    {
        if (!HasAcquired(companyId, techId)) return 0;
        var tech = technologies[techId];
        double acquired = 0, shipped = 0;
        foreach (var row in tech.CompanyEvidence(companyId)) {
            if (row.Kind == WorldTechEvidenceKind.PartialProgress || !eligible(row)) continue;
            double grade = row.RestorationGrade ?? 1;
            if (row.Source is "shipped_product" or "shipped_software")
            {
                if (CanCountShipmentAsImplementation(tech, row)) shipped = Math.Max(shipped, grade);
            }
            else acquired = Math.Max(acquired, grade);
        }
        return acquired > 0 ? acquired : shipped;
    }

    internal WorldTechEvidence? Receipt(string techId, string evidenceId) =>
        technologies.TryGetValue(techId, out var tech) ? tech.ById.GetValueOrDefault(evidenceId) : null;

    // Only called by the detached save loader after matching the old receipt to its settled paid order.
    internal void RestoreTeardownGrade(WorldTechEvidence prior, double grade)
    {
        var tech = technologies[prior.TechId];
        var upgraded = prior with { RestorationGrade = grade };
        ValidateFields(upgraded);
        technologies = technologies.SetItem(prior.TechId, tech with { ById = tech.ById.SetItem(prior.EvidenceId, upgraded) });
        receipts = receipts.SetItem(receipts.IndexOf(prior), upgraded);
    }

    /// <summary>Canonical replay/UI evidence independent of submission order and current culture.</summary>
    public IReadOnlyList<WorldTechEvidence> Snapshot() => receipts.OrderBy(row => row.TechId, StringComparer.Ordinal)
        .ThenBy(row => row.EvidenceId, StringComparer.Ordinal).ToImmutableArray();

    /// <summary>Record a settled receipt. An exact replay is idempotent. Invalid data or an unmet
    /// prerequisite throws before mutation, so the caller can roll back the originating command.</summary>
    /// <summary>Record software shipment evidence together with the prerequisite chain it proves.</summary>
    internal bool RecordSoftwareShipment(WorldTechEvidence evidence)
    {
        if (evidence.Source != "shipped_software" || evidence.Kind != WorldTechEvidenceKind.Actual)
            throw new ArgumentException("Software shipment evidence must be an Actual shipped_software receipt.", nameof(evidence));
        var prerequisites = prerequisitesFor(evidence.TechId);
        if (prerequisites == null) throw new InvalidOperationException($"Unknown world technology '{evidence.TechId}'.");
        foreach (string prerequisite in prerequisites)
            RecordSoftwarePrerequisite(prerequisite, evidence.CompanyId!, evidence.EvidenceId, new HashSet<string>(StringComparer.Ordinal));
        return Record(evidence);
    }

    private void RecordSoftwarePrerequisite(string techId, string company, string shipmentId, HashSet<string> visiting)
    {
        if (!visiting.Add(techId)) throw new InvalidOperationException($"Circular world technology prerequisite '{techId}'.");
        var prerequisites = prerequisitesFor(techId);
        if (prerequisites == null) throw new InvalidOperationException($"Unknown world technology '{techId}'.");
        foreach (string prerequisite in prerequisites)
            RecordSoftwarePrerequisite(prerequisite, company, shipmentId, visiting);
        Record(new WorldTechEvidence(techId, company, WorldTechEvidenceKind.Legacy,
            "software_shipment_prerequisite", null, shipmentId + "/prerequisite/" + techId));
        visiting.Remove(techId);
    }

    public bool Record(WorldTechEvidence evidence)
    {
        ValidateFields(evidence);
        if (technologies.TryGetValue(evidence.TechId, out var tech) && tech.ById.TryGetValue(evidence.EvidenceId, out var prior)) {
            if (prior == evidence) return false;
            throw new InvalidOperationException($"Conflicting world technology receipt '{evidence.TechId}/{evidence.EvidenceId}'.");
        }
        var prerequisites = prerequisitesFor(evidence.TechId) ?? throw new InvalidOperationException($"Unknown world technology '{evidence.TechId}'.");
        ValidateOrigin(evidence, prerequisites, restoring: false);
        Append(evidence);
        return true;
    }

    // Preserve acquisition order for existing research callers. Snapshot() supplies the canonical projection.
    private ImmutableSortedDictionary<string, int> withdrawnPublications = ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal);

    private static string PublicationKey(WorldTechEvidence release) => Uri.EscapeDataString(release.TechId) + "/" + release.EvidenceId;

    internal bool IsPublicationWithdrawn(WorldTechEvidence release) => withdrawnPublications.ContainsKey(PublicationKey(release));

    internal bool WithdrawPublication(string techId, string publisher, int month, string? releaseId = null)
    {
        var publication = receipts.LastOrDefault(row => row.TechId == techId && row.CompanyId == publisher &&
            WorldTechOpenSource.IsPublication(row) && !IsPublicationWithdrawn(row) && (releaseId == null || row.EvidenceId == releaseId));
        if (publication == null || WorldTechOpenSource.WithdrawalBlock(this, publication, month) != null) return false;
        withdrawnPublications = withdrawnPublications.Add(PublicationKey(publication), month);
        return true;
    }

    private ImmutableList<WorldTechDateStandard> dateStandards = ImmutableList<WorldTechDateStandard>.Empty;

    internal int? DateStandard(string company, string line) => dateStandards
        .LastOrDefault(entry => entry.CompanyId == company && entry.ProductLine == line)?.Digits;

    internal bool RecordDateStandard(WorldTechDateStandard entry)
    {
        if (entry == null || string.IsNullOrWhiteSpace(entry.CompanyId) || string.IsNullOrWhiteSpace(entry.ProductLine) ||
            entry.Month < 0 || entry.Digits is not (2 or 4) ||
            dateStandards.LastOrDefault() is { } last && last.Month > entry.Month)
            throw new JsonException("Invalid date standard receipt.");
        if (DateStandard(entry.CompanyId, entry.ProductLine) == entry.Digits) return false;
        dateStandards = dateStandards.Add(entry);
        return true;
    }

    public WorldTechSave ToSave() => new(SaveVersion, receipts, null, dateStandards.Count == 0 ? null : dateStandards,
        withdrawnPublications.Count == 0 ? null : withdrawnPublications);

    public static WorldTechState FromSave(JsonElement payload, Func<string, IReadOnlyList<string>?> prerequisitesFor)
        => FromSave(payload, prerequisitesFor, null);

    internal static WorldTechState FromSave(JsonElement payload, Func<string, IReadOnlyList<string>?> prerequisitesFor,
        IEnumerable<WorldTechEvidence>? inherited)
        => FromParsedSave(payload, payload.Deserialize<WorldTechSave>(), prerequisitesFor, inherited);

    internal static WorldTechState FromParsedSave(JsonElement payload, WorldTechSave? save,
        Func<string, IReadOnlyList<string>?> prerequisitesFor, IEnumerable<WorldTechEvidence>? inherited)
    {
        var state = new WorldTechState(prerequisitesFor);
        if (save?.Version != SaveVersion || save.Evidence == null) throw new JsonException("Invalid world technology save version or evidence list.");
        RejectDuplicateProperties(payload);
        // A save can be sorted differently from project completion order. Index every row first,
        // then validate references against the complete detached ledger before publishing it.
        var techs = new Dictionary<string, ReceiptIndex>(StringComparer.Ordinal);
        var owners = new Dictionary<string, (ImmutableHashSet<string>.Builder Ids, ImmutableList<string>.Builder Ordered)>(StringComparer.Ordinal);
        foreach (var row in save.Evidence) {
            ValidateFields(row);
            if (!techs.TryGetValue(row.TechId, out var t)) techs.Add(row.TechId, t = new());
            if (t.Rows.ContainsKey(row.EvidenceId))
                throw new JsonException($"Duplicate world technology receipt '{row.TechId}/{row.EvidenceId}'.");
            t.Rows.Add(row.EvidenceId, row);
            if (row.Kind is WorldTechEvidenceKind.Actual or WorldTechEvidenceKind.Legacy or WorldTechEvidenceKind.Snapshot)
                if (t.First == null || CompareOrigins(row, t.First) < 0) t.First = row;
            if (row.CompanyId is not string owner) continue;
            t.Companies[owner] = t.Companies.TryGetValue(owner, out var ids) ? ids.Add(row.EvidenceId) : ImmutableList.Create(row.EvidenceId);
            if (row.Kind == WorldTechEvidenceKind.PartialProgress) continue;
            if (!owners.TryGetValue(owner, out var h)) owners.Add(owner, h = (EmptyHoldings.Ids.ToBuilder(), EmptyHoldings.Ordered.ToBuilder()));
            if (h.Ids.Add(row.TechId)) h.Ordered.Add(row.TechId);
        }
        state.receipts = save.Evidence.ToImmutableList();
        state.technologies = techs.ToImmutableDictionary(p => p.Key, p => new Technology(p.Value.First,
            p.Value.Rows.ToImmutable(), p.Value.Companies.ToImmutable()), StringComparer.Ordinal);
        state.holdings = owners.ToImmutableDictionary(p => p.Key, p => new Holdings(p.Value.Ids.ToImmutable(),
            p.Value.Ordered.ToImmutable()), StringComparer.Ordinal);
#if DEBUG
        if (Environment.GetEnvironmentVariable("GDT_VERIFY_TECH_INDEX") == "1") {
            var prior = new WorldTechState(prerequisitesFor);
            foreach (var row in save.Evidence) prior.Append(row);
            if (!prior.receipts.SequenceEqual(state.receipts) || prior.technologies.Count != state.technologies.Count ||
                prior.holdings.Count != state.holdings.Count) throw new JsonException("Technology index size mismatch");
            foreach (var (id, original) in prior.technologies) {
                var actual = state.technologies[id];
                if (original.First != actual.First || original.ById.Count != actual.ById.Count ||
                    original.ById.Any(p => p.Value != actual.ById[p.Key]) || original.IdsByCompany.Count != actual.IdsByCompany.Count ||
                    original.IdsByCompany.Any(p => !p.Value.SequenceEqual(actual.IdsByCompany[p.Key]))) throw new JsonException("Technology index mismatch");
            }
            foreach (var (owner, original) in prior.holdings)
                if (!original.Ids.SetEquals(state.holdings[owner].Ids) || !original.Ordered.SequenceEqual(state.holdings[owner].Ordered))
                    throw new JsonException("Technology holdings mismatch");
        }
#endif
        // Transitional saves may contain dated discoveries whose earlier kernel facts exist only in the old lab.
        if (inherited != null) foreach (var row in inherited) {
            if (row.Kind != WorldTechEvidenceKind.Legacy || row.CompanyId == null) throw new JsonException("Invalid inherited technology");
            if (!state.HasAcquired(row.CompanyId, row.TechId) || !state.IsAvailable(row.TechId) ||
                !HasImplementation(row.CompanyId, state.technologies[row.TechId], evidence => !evidence.LicenseEndMonth.HasValue)) state.Record(row);
        }
        foreach (var row in save.Evidence) {
            if (row.Kind is WorldTechEvidenceKind.Actual or WorldTechEvidenceKind.Acquisition)
                state.ValidateOrigin(row, prerequisitesFor(row.TechId), restoring: true);
        }
        if (save.WithdrawnPublications != null)
            foreach (var entry in save.WithdrawnPublications)
            {
                var publication = state.receipts.FirstOrDefault(row => row.TechId == entry.Key && WorldTechOpenSource.IsPublication(row));
                if (publication?.CompanyId is not string publisher || !state.WithdrawPublication(entry.Key, publisher, entry.Value, publication.EvidenceId))
                    throw new JsonException("Invalid withdrawn open-source publication.");
            }
        if (save.WithdrawnReleases != null)
            foreach (var entry in save.WithdrawnReleases) {
                var publication = state.receipts.FirstOrDefault(row => WorldTechOpenSource.IsPublication(row) && PublicationKey(row) == entry.Key);
                if (publication?.CompanyId is not string publisher || !state.WithdrawPublication(publication.TechId, publisher, entry.Value, publication.EvidenceId))
                    throw new JsonException("Invalid withdrawn open-source release.");
            }
        if (save.DateStandards != null)
            foreach (var entry in save.DateStandards)
                if (!state.RecordDateStandard(entry)) throw new JsonException("Duplicate date standard receipt.");
        return state;
    }

    private sealed class ReceiptIndex
    {
        internal WorldTechEvidence? First;
        internal readonly ImmutableDictionary<string, WorldTechEvidence>.Builder Rows = EmptyTechnology.ById.ToBuilder();
        internal readonly ImmutableDictionary<string, ImmutableList<string>>.Builder Companies = EmptyTechnology.IdsByCompany.ToBuilder();
    }

    private static void RejectDuplicateProperties(JsonElement obj)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in obj.EnumerateObject())
            if (!names.Add(property.Name)) throw new JsonException($"Duplicate world technology field '{property.Name}'.");
        if (obj.TryGetProperty("evidence", out var rows))
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object) continue;
                int seen = 0;
                foreach (var field in row.EnumerateObject())
                {
                    int bit =
                        field.NameEquals("techId"u8) ? 1 :
                        field.NameEquals("companyId"u8) ? 2 :
                        field.NameEquals("kind"u8) ? 4 :
                        field.NameEquals("source"u8) ? 8 :
                        field.NameEquals("month"u8) ? 16 :
                        field.NameEquals("evidenceId"u8) ? 32 :
                        field.NameEquals("sourceCompanyId"u8) ? 64 :
                        field.NameEquals("restorationGrade"u8) ? 128 :
                        field.NameEquals("licenseEndMonth"u8) ? 256 :
                        0;
                    if (bit == 0) { RejectDuplicateProperties(row); break; }
                    if ((seen & bit) != 0) throw new JsonException($"Duplicate world technology field '{field.Name}'.");
                    seen |= bit;
                }
            }
    }

    private static bool ValidId(string? id) => !string.IsNullOrWhiteSpace(id) && id == id.Trim() && !id.Any(char.IsControl);

    private static void ValidateFields(WorldTechEvidence row)
    {
        if (row == null || !ValidId(row.TechId) || !ValidId(row.Source) || !ValidId(row.EvidenceId) ||
            (row.CompanyId != null && !ValidId(row.CompanyId)) || (row.SourceCompanyId != null && !ValidId(row.SourceCompanyId)))
            throw new JsonException("Invalid world technology receipt identity.");
        bool valid = row.Kind switch {
            WorldTechEvidenceKind.Legacy => row.Month == null,
            WorldTechEvidenceKind.Snapshot => row.Month is null or 0,
            WorldTechEvidenceKind.Actual or WorldTechEvidenceKind.Acquisition or WorldTechEvidenceKind.PartialProgress =>
                row.CompanyId != null && row.Month is >= 0,
            _ => false
        };
        if (row.RestorationGrade is double grade && (!double.IsFinite(grade) || grade is <= 0 or > 1 ||
            !(row.Kind == WorldTechEvidenceKind.Acquisition && row.Source is ("reverse_engineering" or "reverse_engineering_restoration" or "acquisition_use") ||
              row.Kind == WorldTechEvidenceKind.Actual && row.Source is ("shipped_product" or "shipped_software")))) valid = false;
        if (row.LicenseEndMonth is int end && (row.Kind != WorldTechEvidenceKind.Acquisition || row.Source is not ("technology_license" or "cross_license") ||
            row.Month is not int start || end <= start)) valid = false;
        if (!valid) throw new JsonException($"Invalid owner, month or kind for world technology receipt '{row.TechId}/{row.EvidenceId}'.");
    }

    private void ValidateOrigin(WorldTechEvidence row, IReadOnlyList<string>? prerequisites, bool restoring)
    {
        // Explicit opening stock and undated inherited facts attest only to the item supplied.
        // Missing providers retain their receipts and have no live catalog constraints to assert.
        if (row.Kind == WorldTechEvidenceKind.Actual && prerequisites != null) {
            foreach (string id in prerequisites)
                if (!EstablishedBy(id, row.Month!.Value) || (!restoring && !IsAvailable(id)))
                    Reject($"Missing prerequisite '{id}' for world technology receipt '{row.TechId}/{row.EvidenceId}'.");
        }
        if (row.Kind == WorldTechEvidenceKind.Acquisition && !EstablishedBy(row.TechId, row.Month!.Value))
            Reject($"Acquisition '{row.TechId}/{row.EvidenceId}' has no prior world origin.");

        void Reject(string reason) { if (restoring) throw new JsonException(reason); throw new InvalidOperationException(reason); }
    }

    private bool EstablishedBy(string techId, int month)
    {
        if (string.IsNullOrEmpty(techId) || !technologies.TryGetValue(techId, out var tech) || tech.First == null) return false;
        // A legacy receipt establishes availability without supplying a fabricated research month.
        return tech.First.Kind != WorldTechEvidenceKind.Actual || tech.First.Month <= month ||
            tech.ById.Values.Any(row => row.Kind == WorldTechEvidenceKind.Legacy);
    }

    private void Append(WorldTechEvidence row)
    {
        var tech = technologies.GetValueOrDefault(row.TechId, EmptyTechnology);
        var first = tech.First;
        if (row.Kind is WorldTechEvidenceKind.Actual or WorldTechEvidenceKind.Legacy or WorldTechEvidenceKind.Snapshot)
            if (first == null || CompareOrigins(row, first) < 0) first = row;
        // Keep the derived index in the same immutable technology snapshot as ById, so
        // rollback and save migration both use the same company evidence as the ledger.
        var byCompany = tech.IdsByCompany;
        if (row.CompanyId is string companyId)
            byCompany = byCompany.SetItem(companyId, byCompany.GetValueOrDefault(companyId, ImmutableList<string>.Empty).Add(row.EvidenceId));
        technologies = technologies.SetItem(row.TechId, new(first, tech.ById.Add(row.EvidenceId, row), byCompany));
        if (row.CompanyId is string owner && row.Kind != WorldTechEvidenceKind.PartialProgress) {
            var company = holdings.GetValueOrDefault(owner, EmptyHoldings);
            if (!company.Ids.Contains(row.TechId))
                holdings = holdings.SetItem(owner, new(company.Ids.Add(row.TechId), company.Ordered.Add(row.TechId)));
        }
        receipts = receipts.Add(row);
    }

    private static int CompareOrigins(WorldTechEvidence a, WorldTechEvidence b)
    {
        // Opening stock predates the first simulation action. Prefer dated completions to undated
        // inheritance. Within a tied month use stable keys, independent of migration/enumeration order.
        static long Order(WorldTechEvidence row) => row.Kind switch {
            WorldTechEvidenceKind.Snapshot => -1L,
            WorldTechEvidenceKind.Actual => row.Month!.Value,
            _ => long.MaxValue
        };
        int time = Order(a).CompareTo(Order(b));
        if (time != 0) return time;
        int owner = string.CompareOrdinal(a.CompanyId, b.CompanyId);
        return owner != 0 ? owner : string.CompareOrdinal(a.EvidenceId, b.EvidenceId);
    }
}
