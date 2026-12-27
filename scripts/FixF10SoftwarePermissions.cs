using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record FixF10PermissionQuote(string BlockReason, int CurrentLevel, int Level);

public partial class GameManager
{
    private string FixF10OsOwner(OsProduct product) => product?.CompanyId == PlayerTechCompany ? PlayerTechCompany :
        product != null && RivalResearchStudios().TryGetValue(product.CompanyId, out var studio) ? RivalTechCompany(studio.Name) : null;

    private int FixF10OsPermission(SoftwareSystemSupport system)
    {
        var balance = FixF10SoftwareBalance.Current;
        var product = OsProjects.FindProduct(system.SystemId);
        if (product?.FindVersion(system.MajorVersion) is { } version)
            return version.SoftwareToolPermission ?? (product.License.Policy == OsLicensePolicy.OpenSource
                ? balance.OpenSourcePermission : balance.DefaultSystemPermission);
        if (product != null || system.MajorVersion != 0) return 0;
        string architecture = TechHistoryCatalog.Current.FindSystem(system.SystemId)?.Architecture;
        return architecture != null ? balance.HistoricalPermissions.GetValueOrDefault(architecture, balance.DefaultSystemPermission) : 0;
    }

    private SoftwareAdaptationTarget FixF10Route(SoftwareSystemSupport system, bool main, int teamSize = 0) =>
        new(new(system.SystemId, true, true, Selected: true, IsMain: main, IndependentTeamSize: teamSize),
            system.MajorVersion, FixF10OsPermission(system));

    internal FixF10PermissionQuote PreviewOsToolPermission(string systemId, int majorVersion, int level) =>
        PreviewOsToolPermissionFor(PlayerTechCompany, systemId, majorVersion, level);

    private FixF10PermissionQuote PreviewOsToolPermissionFor(string owner, string systemId, int majorVersion, int level)
    {
        var product = OsProjects.FindProduct(systemId);
        if (product?.CompanyId != owner || product.FindVersion(majorVersion) is not { SupportEndedMonth: null } ||
            level < 0 || level > FixF10SoftwareBalance.Current.OpenSourcePermission)
            return new(Loc.Tr("software.line.invalid_plan"), 0, level);
        return new(null, FixF10OsPermission(new(systemId, majorVersion)), level);
    }

    internal bool TrySetOsToolPermission(string systemId, int majorVersion, int level) =>
        TrySetOsToolPermissionFor(PlayerTechCompany, systemId, majorVersion, level);

    private bool TrySetOsToolPermissionFor(string owner, string systemId, int majorVersion, int level)
    {
        if (PreviewOsToolPermissionFor(owner, systemId, majorVersion, level).BlockReason != null) return false;
        OsProjects.FindProduct(systemId).FindVersion(majorVersion).SoftwareToolPermission = level;
        return true;
    }

    internal string PreviewSoftwareToolPermission(SoftwareProject plan, int level, IReadOnlyList<SoftwareSystemSupport> systems)
    {
        if (plan?.ProductLine == null || plan.Genre != (int)SoftwareCategory.SystemTools || systems == null ||
            level < 0 || level > FixF10SoftwareBalance.Current.OpenSourcePermission) return Loc.Tr("software.line.invalid_plan");
        foreach (var system in systems)
            if (FixF10OsPermission(system) < level) return U04PermissionReason(system, level);
        return null;
    }

    internal bool TrySetSoftwareToolPermission(SoftwareProject plan, int level, IReadOnlyList<SoftwareSystemSupport> systems)
    {
        if (plan?.LaunchDay != 0 || _software.Current == plan || _side.Shelf.Contains(plan) ||
            _side.Jobs.Any(j => j.ProductPlan == plan) || PreviewSoftwareToolPermission(plan, level, systems) != null) return false;
        plan.ProductLine.RequiredSystemPermission = level;
        return true;
    }
}
