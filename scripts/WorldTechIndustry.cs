using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed partial class IndustryTechnologyState
{
    // Engineering metrics and generation licenses describe this company's implementation.
    // The founding stock is an engineering input only after its wall was published in the world.
    [JsonIgnore] internal WorldTechState World { get; set; }
    private bool Available(string id) => World?.IsAvailable(id) == true;
    private bool Holds(string id) => World?.CanUse(GameManager.PlayerTechCompany, id) == true && Available(id);
    private bool CompanyWall(TechProposal wall) => Holds("industry.wall." + wall.Id) ||
        OpeningImplementation(wall.Id);
    [JsonIgnore] public int WallsCleared => TechRoadmap.Walls.Count(CompanyWall);
    private bool OpeningImplementation(string wall) => (InheritedWall(wall) || TechRoadmap.IsOsWall(wall)) && HasClearedWall(wall) &&
        World.FirstEvidence("industry.wall." + wall)?.Kind == WorldTechEvidenceKind.Snapshot;
    private bool HasCompanyWideCore => HasRoute("wide") || OpeningImplementation("address") && Available("wide");

    internal bool RoutePrerequisitesAvailable(TechRoute route) =>
        WorldTechCatalog.PrerequisitesFor("industry.wall." + TechRoadmap.ByRoute[route.Id].Id) is {} wall && wall.All(Available) &&
        WorldTechCatalog.PrerequisitesFor(TechRoadmap.DisplayRoute(route.Id)) is {} recipe && recipe.All(Available);

    internal bool CanLicenseGeneration(bool frontier)
    {
        int offered = Generation - (frontier ? 0 : 1);
        if (WallsCleared < 2 || offered <= LastLicensedGeneration) return false;
        // A generation license sells the company's engineering. Acquiring a use-only recipe
        // does not turn the underlying technology into a right to sublicense.
        bool HasTitle(string id) => Holds(id) && World.ToSave().Evidence.Any(row => row.TechId == id &&
            row.CompanyId == GameManager.PlayerTechCompany && WorldTechOpenSource.HasTitle(row));
        if (offered > 1 && !OpeningImplementation("address") && !HasTitle("wide")) return false;
        if (Generation == 1 && !HasTitle("bank")) return false;
        return TechRoadmap.Walls.Take(Math.Max(1, offered - 1)).All(wall => OpeningImplementation(wall.Id) || HasTitle("industry.wall." + wall.Id));
    }
}

public partial class GameManager
{
    private static WorldTechEvidence IndustryResearchEvidence(string id, int month, string receipt) =>
        new(id, PlayerTechCompany, WorldTechEvidenceKind.Actual, "player_research", month, receipt);

    private static WorldTechEvidence[] IndustryRouteEvidence(IndustryTechDecision decision)
    {
        string receipt = "industry.route:" + decision.RouteId;
        return [
            IndustryResearchEvidence("industry.wall." + decision.ProposalId, decision.CompletedMonth, receipt),
            IndustryResearchEvidence(TechRoadmap.DisplayRoute(decision.RouteId), decision.CompletedMonth, receipt)
        ];
    }

    partial void RecordIndustryKernelCompletion(HardwareEngineeringPlugin plugin, int month)
    {
        var evidence = IndustryResearchEvidence("os." + plugin, month, "industry.kernel:" + plugin);
        WorldTechnology.Record(evidence);
        CompletePortfolioEngineering(evidence);
    }

    private static WorldTechEvidence[] IndustryFrontierEvidence(string wall, string route, int month) =>
        [IndustryResearchEvidence("frontier.wall." + wall, month, "industry.frontier:" + route),
         IndustryResearchEvidence(route, month, "industry.frontier:" + route)];

    // Shipment can run between month transactions. Restore the ledger if either receipt is rejected.
    private static void RecordIndustryEvidence(WorldTechState target, IEnumerable<WorldTechEvidence> evidence)
    {
        var undo = new IndustryKernelMonthUndo();
        undo.Visit(target);
        try
        {
            foreach (var row in evidence) target.Record(row);
        }
        catch
        {
            undo.Restore();
            throw;
        }
        finally { undo.Release(); }
    }

    private static IEnumerable<WorldTechEvidence> IndustryFoundingEvidence(IndustryTechnologyState tech)
    {
        foreach (var wall in TechRoadmap.Walls.Take(tech.FoundingWallCount))
            yield return new("industry.wall." + wall.Id, null, WorldTechEvidenceKind.Snapshot,
                "opening_snapshot", 0, "industry.founding:" + wall.Id);
        if (tech.FoundingWallCount > 0)
            yield return new("wide", null, WorldTechEvidenceKind.Snapshot, "opening_snapshot", 0, "industry.founding:wide");
    }

    // Call once when applying the opening scenario, after its explicit founding stock is populated.
    internal static void ProjectIndustryFoundingWalls(WorldTechState target, IndustryTechnologyState tech) =>
        RecordIndustryEvidence(target, IndustryFoundingEvidence(tech));

    // The save reader supplies a validated campaign while its replacement world is still detached.
    internal static void ProjectLegacyIndustryWorldTech(WorldTechState state, IndustryCampaignData industry, int month,
        HardwareEngineeringPlugin legacyKernel = HardwareEngineeringPlugin.None)
    {
        if (month < 0) throw new JsonException("Invalid industry world technology save month");
        RecordIndustryEvidence(state, LegacyIndustryEvidence(industry, month, legacyKernel));
        foreach (var product in industry.Hardware.Products.OrderBy(p => p.FirstSale?.Month).ThenBy(p => p.Id))
        {
            if (product.FirstSale is not { Units: > 0, Month: >= 0 } sale || product.ShippedUnits <= 0) continue;
            if (sale.Month > month) throw new JsonException("Invalid historical hardware first sale");
            string id = "device." + product.Blueprint.Form;
            bool hasDatedPrerequisites = WorldTechCatalog.PrerequisitesFor(id)?.All(prerequisite =>
                state.FirstEvidence(prerequisite) is { } origin && (origin.Month == null || origin.Month <= sale.Month)) == true;
            state.Record(new(id, PlayerTechCompany,
                hasDatedPrerequisites ? WorldTechEvidenceKind.Actual : WorldTechEvidenceKind.Legacy,
                "shipped_product", hasDatedPrerequisites ? sale.Month : null, FormattableString.Invariant($"hardware.shipment/{product.Id}")));
        }
    }

    private static HardwareEngineeringPlugin? ReadLegacyKernelFlags(JsonElement root)
    {
        if (!root.TryGetProperty("industryCampaign", out var campaign) || !campaign.TryGetProperty("Hardware", out var hardware) ||
            !hardware.TryGetProperty("Engineering", out var engineering)) return HardwareEngineeringPlugin.None;
        if (engineering.TryGetProperty(nameof(HardwareEngineeringState.KernelLedgerVersion), out var version)) {
            if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number != 1)
                throw new JsonException("Invalid kernel research ledger version");
            return null;
        }
        if (!engineering.TryGetProperty("Researched", out var value)) return HardwareEngineeringPlugin.None;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int flags) || (flags & ~1023) != 0) throw new JsonException("Invalid legacy kernel research flags");
        return (HardwareEngineeringPlugin)flags;
    }

    private static IEnumerable<WorldTechEvidence> LegacyKernelEvidence(IndustryCampaignData campaign, int month,
        HardwareEngineeringPlugin researched, bool includeCompiler = false)
    {
        // Old saves know which plugins the company researched, but have no per-plugin completion date.
        foreach (var node in HardwareEngineeringBalance.Nodes.Value)
            if (researched.HasFlag(node.Flag))
                yield return new("os." + node.Id, PlayerTechCompany, WorldTechEvidenceKind.Legacy,
                    "legacy_research", null, "legacy/industry.kernel/" + node.Id);

        // A published image can survive loss of the old lab data or divestiture of the OS business.
        // Import the plugins that revision used and leave their research dates unknown.
        var releases = campaign.Rivals.Firms.SelectMany(firm => firm.EmpireHoldings)
            .Where(holding => holding.Kind == EmpireKind.OS && holding.OperatingSystemRights != null)
            .Select(holding => holding.OperatingSystemRights.Release).Append(campaign.OperatingSystem.Release)
            .Where(release => release != null).OrderBy(release => release.Month).ThenBy(release => release.Revision);
        bool compilerInherited = false;
        var documented = researched;
        foreach (var release in releases)
        {
            if (release.Month < 0 || release.Month > month || release.Revision < 1)
                throw new JsonException("Invalid published operating system revision");
            if (includeCompiler && !compilerInherited && release.Distribution != IndustryOsDistribution.Embedded)
            {
                compilerInherited = true;
                yield return new("compiler", PlayerTechCompany, WorldTechEvidenceKind.Legacy,
                    "legacy_os_release", null, "legacy/industry.os.compiler");
            }
            foreach (var node in HardwareEngineeringBalance.Nodes.Value)
            {
                if (documented.HasFlag(node.Flag) || !release.Plugins.HasFlag(node.Flag)) continue;
                documented |= node.Flag;
                yield return new("os." + node.Id, PlayerTechCompany, WorldTechEvidenceKind.Legacy,
                    "legacy_os_release", null, FormattableString.Invariant($"industry.os.release/{release.Revision}/{node.Id}"));
            }
        }
    }

    private static IEnumerable<WorldTechEvidence> LegacyIndustryEvidence(IndustryCampaignData campaign, int month, HardwareEngineeringPlugin legacyKernel)
    {
        campaign.Technology.ValidateHistoricalStart();
        foreach (var row in IndustryFoundingEvidence(campaign.Technology)) yield return row;
        foreach (var row in LegacyKernelEvidence(campaign, month, legacyKernel, includeCompiler: true)) yield return row;

        foreach (var decision in campaign.Technology.Decisions.OrderBy(d => d.CompletedMonth))
        {
            if (decision.StartedMonth < 0 || decision.CompletedMonth < decision.StartedMonth || decision.CompletedMonth > month ||
                !TechRoadmap.ByRoute.TryGetValue(decision.RouteId, out var proposal) || proposal.Id != decision.ProposalId)
                throw new JsonException("Invalid completed industry research decision");
            foreach (var row in IndustryRouteEvidence(decision)) yield return row;
        }

        foreach (var (wall, project) in campaign.Frontiers.Projects.OrderBy(pair => pair.Value.ShippedMonth)
                     .ThenBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (project.Stage != IndustryFrontierStage.Shipped) continue;
            if (project.ShippedMonth < 0 || project.ShippedMonth > month ||
                !FrontierConfig.Routes.TryGetValue(project.Route, out var route) || route.Wall != wall)
                throw new JsonException("Invalid shipped industry frontier");
            foreach (var row in IndustryFrontierEvidence(wall, project.Route, project.ShippedMonth)) yield return row;
        }
    }
}
