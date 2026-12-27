using System;
using System.Collections.Generic;
using System.Linq;

// Publication and adoption are acquisitions in the existing world ledger. Neither can
// create an origin. Independent rightsholders can maintain separate public releases.
internal static class WorldTechOpenSource
{
    internal const string Release = "open_source_release";
    internal const string Engine = "open_source_engine";
    internal const string Core = "open_source_core";
    internal const string Adoption = "open_source_adoption";

    internal static bool IsPublication(WorldTechEvidence row) => row.Kind == WorldTechEvidenceKind.Acquisition &&
        row.Source is Release or Engine or Core;

    // A shipped product, paid use license or weaker teardown implementation does not
    // transfer the author's publication rights. Named opening stock is the company's own.
    internal static bool HasTitle(WorldTechEvidence row) => row.Kind switch {
        WorldTechEvidenceKind.Snapshot => row.CompanyId != null,
        WorldTechEvidenceKind.Actual => row.Source is not ("shipped_product" or "shipped_software"),
        WorldTechEvidenceKind.Legacy => row.Source is "legacy_studio_research" or "legacy_research" or
            "legacy_scrolling_contract" or "legacy_physics_brief",
        WorldTechEvidenceKind.Acquisition => row.Source is "acquisition_title" or "joint_development" or "institution_research",
        _ => false
    };

    internal static IEnumerable<string> Publishable(WorldTechState state, string publisher, int month)
    {
        var rows = state.ToSave().Evidence;
        var published = rows.Where(row => IsPublication(row) && row.CompanyId == publisher && !state.IsPublicationWithdrawn(row)).Select(row => row.TechId).ToHashSet(StringComparer.Ordinal);
        return rows.Where(row => row.CompanyId == publisher && HasTitle(row) && !(row.Month > month))
            .Select(row => row.TechId).Distinct(StringComparer.Ordinal)
            .Where(id => !published.Contains(id) && state.IsAvailable(id)).Order(StringComparer.Ordinal);
    }

    internal const int WithdrawalMonths = 6;

    internal static string WithdrawalBlock(WorldTechState state, WorldTechEvidence publication, int month)
    {
        if (state.IsPublicationWithdrawn(publication)) return "withdrawn";
        if (state.ToSave().Evidence.Any(row => AdoptedRelease(row, publication)))
            return "withdraw_adopted";
        return publication.Month is int published && month >= published && month - published <= WithdrawalMonths ? null : "withdraw_expired";
    }

    internal static bool CanAdopt(WorldTechState state, WorldTechEvidence publication, string company, int month) =>
        publication.Month <= month && !state.IsPublicationWithdrawn(publication) && company != publication.CompanyId && state.IsAvailable(publication.TechId) &&
        (!state.CanUseAt(company, publication.TechId, month) || !state.ToSave().Evidence.Any(row =>
            row.TechId == publication.TechId && row.CompanyId == company && (HasTitle(row) || row.Source == Adoption)));

    internal static bool AdoptedRelease(WorldTechEvidence row, WorldTechEvidence release) =>
        row.TechId == release.TechId && row.Source == Adoption && row.SourceCompanyId == release.CompanyId &&
        row.Month >= release.Month && (row.EvidenceId.Split('/').Length == 3 ||
            row.EvidenceId.EndsWith("/" + Uri.EscapeDataString(release.EvidenceId), StringComparison.Ordinal));

    internal static bool Adopt(WorldTechState state, string techId, string recipient, int month, string releaseId = null)
    {
        var publication = state.ToSave().Evidence.FirstOrDefault(row => row.TechId == techId && IsPublication(row) &&
            (releaseId == null || row.EvidenceId == releaseId) && CanAdopt(state, row, recipient, month));
        if (publication == null || !CanAdopt(state, publication, recipient, month)) return false;
        return state.Record(new(techId, recipient, WorldTechEvidenceKind.Acquisition, Adoption, month,
            "open_source/adopt/" + Uri.EscapeDataString(recipient) + "/" + Uri.EscapeDataString(publication.EvidenceId), publication.CompanyId));
    }
}

