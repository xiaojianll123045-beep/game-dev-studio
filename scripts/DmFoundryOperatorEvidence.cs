using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal readonly record struct FoundryOperatorMonthEvidence(int OwnEffectiveUnits, int EffectiveSiteUnits,
    decimal ReceivedOperatorShare);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record FoundryOperatorEvidenceRow([property: JsonRequired] int OperatorCompanyId,
    [property: JsonRequired] string Site, [property: JsonRequired] int OwnEffectiveUnits,
    [property: JsonRequired] int EffectiveSiteUnits, [property: JsonRequired] decimal ReceivedOperatorShare);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record FoundryOperatorEvidenceSnapshot([property: JsonRequired] int ObservedMonth,
    [property: JsonRequired] ImmutableArray<FoundryOperatorEvidenceRow> Rows)
{
    internal static void ValidateHistory(ImmutableArray<FoundryOperatorEvidenceSnapshot>? saved,
        ImmutableArray<FoundryPaidRevenueSnapshot>? published, Func<int, bool> isCommittedObservation, int companyCount)
    {
        if (saved is not { } history) return;
        // A pre-R36 public observation can have no private counterpart. Once present, the private
        // observations are the matching suffix of the public window, including empty observations.
        if (history.IsDefault || history.Length is < 1 or > 2 || published is not { } publicHistory ||
            history.Length > publicHistory.Length)
            throw new JsonException("Invalid foundry operator evidence history");

        for (int i = 0; i < history.Length; i++) {
            var snapshot = history[i];
            var publicSnapshot = publicHistory[publicHistory.Length - history.Length + i];
            if (snapshot == null || snapshot.ObservedMonth != publicSnapshot.ObservedMonth ||
                !isCommittedObservation(snapshot.ObservedMonth))
                throw new JsonException("Invalid foundry operator evidence month");
            snapshot.ValidateRows(publicSnapshot, companyCount);
        }
    }

    internal void ValidateRows(FoundryPaidRevenueSnapshot published, int companyCount)
    {
        if (Rows.IsDefault) throw new JsonException("Missing foundry operator evidence rows");
        FoundryOperatorEvidenceRow previous = null;
        long allocatedUnits = 0;
        foreach (var row in Rows) {
            if (row is not { OperatorCompanyId: > 0, OwnEffectiveUnits: >= 0, EffectiveSiteUnits: > 0, ReceivedOperatorShare: >= 0 } ||
                row.OperatorCompanyId > companyCount || row.OwnEffectiveUnits > row.EffectiveSiteUnits ||
                row.OwnEffectiveUnits == 0 && row.ReceivedOperatorShare != 0 || string.IsNullOrWhiteSpace(row.Site))
                throw new JsonException("Invalid foundry operator evidence row");

            int siteOrder = string.CompareOrdinal(previous?.Site, row.Site);
            if (siteOrder > 0 || siteOrder == 0 &&
                (previous.OperatorCompanyId >= row.OperatorCompanyId || previous.EffectiveSiteUnits != row.EffectiveSiteUnits))
                throw new JsonException("Unsorted, duplicate or conflicting foundry operator evidence row");
            if (siteOrder < 0) {
                allocatedUnits = 0;
                if (!FoundryMarketRules.Config.Value.Offers.Any(offer => string.Equals(offer.Id, row.Site, StringComparison.Ordinal)))
                    throw new JsonException("Unknown foundry operator evidence site");
                var publicRow = published.Rows.FirstOrDefault(item => string.Equals(item.Site, row.Site, StringComparison.Ordinal));
                if (publicRow != null && publicRow.EffectiveSiteUnits != row.EffectiveSiteUnits)
                    throw new JsonException("Foundry operator evidence and public site capacity disagree");
            }
            allocatedUnits += row.OwnEffectiveUnits;
            if (allocatedUnits > row.EffectiveSiteUnits)
                throw new JsonException("Foundry operators exceed the settled site capacity");
            previous = row;
        }
    }
}

public partial class GameManager
{
    private FoundryOperatorMonthEvidence? ReadPriorDmFoundryOperatorEvidence(int visibleMonth, string site,
        CompetitorLegalCompany operatorCompany)
    {
        if (!HasIndustryCampaign || visibleMonth != GameMonth || visibleMonth <= 1 ||
            operatorCompany is not { Id: > 0 } || !ReferenceEquals(PopulationById(operatorCompany.Id), operatorCompany) ||
            HardwareDevelopment.FoundryOperatorEvidence is not { } history) return null;

        int observedMonth = visibleMonth - 1;
        if (Kernel.Month < observedMonth || Industry.LastMonth < observedMonth) return null;
        foreach (var snapshot in history) {
            if (snapshot.ObservedMonth != observedMonth) continue;
            foreach (var row in snapshot.Rows)
                if (row.OperatorCompanyId == operatorCompany.Id && string.Equals(row.Site, site, StringComparison.Ordinal))
                    return new FoundryOperatorMonthEvidence(row.OwnEffectiveUnits, row.EffectiveSiteUnits, row.ReceivedOperatorShare);
            break;
        }
        return null;
    }
}
