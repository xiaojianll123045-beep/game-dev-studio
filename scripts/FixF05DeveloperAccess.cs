using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record F05DeveloperDecision(int ProductId, string Developer, bool Approved);

public partial class IndustryCampaignData
{
    public HashSet<int> F05ReviewedPlatforms { get; set; } = new();
    public List<F05DeveloperDecision> F05DeveloperDecisions { get; set; } = new();

    internal static void ValidateF05DeveloperAccess(IndustryCampaignData state)
    {
        if (state.F05ReviewedPlatforms == null || state.F05ReviewedPlatforms.Any(id => id <= 0) ||
            state.F05DeveloperDecisions == null || state.F05DeveloperDecisions.Any(decision => decision == null ||
                decision.ProductId <= 0 || string.IsNullOrWhiteSpace(decision.Developer)) ||
            state.F05DeveloperDecisions.Select(decision => (decision.ProductId, decision.Developer)).Distinct().Count() !=
                state.F05DeveloperDecisions.Count) throw new JsonException("Invalid platform developer approvals");
    }
}

public partial class GameManager
{
    internal sealed record F05DeveloperAccessPreview(int ProductId, string Developer, bool ReviewRequired, bool? Decision, string ReasonKey)
    {
        internal string DisabledReason => ReasonKey == null ? null : Loc.Tr(ReasonKey);
    }

    internal F05DeveloperAccessPreview PreviewF05DeveloperAccess(int device, string developer)
    {
        if (ResolveOwnTarget(device) is not { Specification.FirmwareLock: true } || string.IsNullOrWhiteSpace(developer) ||
            HardwareCompanyStudio(developer) == null) return new(device, developer, false, null, "fix.f05.target");
        bool review = Industry.F05ReviewedPlatforms.Contains(device);
        bool? decision = Industry.F05DeveloperDecisions.Find(row => row.ProductId == device && row.Developer == developer)?.Approved;
        return new(device, developer, review, decision, null);
    }

    internal bool SetF05DeveloperReview(int device, bool enabled)
    {
        if (ResolveOwnTarget(device) is not { Specification.FirmwareLock: true } || IndustryRivalAccessOrder && enabled) return false;
        if (enabled) return Industry.F05ReviewedPlatforms.Add(device);
        return Industry.F05ReviewedPlatforms.Remove(device);
    }

    internal bool SetF05DeveloperAccess(F05DeveloperAccessPreview quoted, bool? approved)
    {
        if (quoted?.ReasonKey != null || quoted == null || IndustryRivalAccessOrder && approved == false ||
            PreviewF05DeveloperAccess(quoted.ProductId, quoted.Developer) != quoted || quoted.Decision == approved) return false;
        Industry.F05DeveloperDecisions.RemoveAll(row => row.ProductId == quoted.ProductId && row.Developer == quoted.Developer);
        if (approved.HasValue) Industry.F05DeveloperDecisions.Add(new(quoted.ProductId, quoted.Developer, approved.Value));
        return true;
    }

    private bool F05DeveloperApproved(IndustryPlatformTarget target, string developer)
    {
        if (!target.Own || target.Specification?.FirmwareLock != true || IndustryRivalAccessOrder) return true;
        var decision = Industry.F05DeveloperDecisions.Find(row => row.ProductId == target.ProductId && row.Developer == developer);
        return decision?.Approved ?? !Industry.F05ReviewedPlatforms.Contains(target.ProductId);
    }
}
