using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

public partial class GameManager
{
    internal IEnumerable<WorldAnnualPlatform> GetAnnualDevelopmentTargets()
    {
        var index = AnnualTechnology;
        if (index == null) return [];
        var systems = WorldAnnualOsQueries.For(AnnualHistory?.Snapshot);
        return systems == null ? index.Platforms.Values :
            index.OrderedPlatforms.Where(platform => systems.HasOpeningInstallations(platform.Id));
    }

    internal IEnumerable<WorldAnnualOsInstallation> GetAnnualInstallations(string systemId, int major, string isaId) =>
        WorldAnnualOsQueries.For(AnnualHistory?.Snapshot)?.ByTarget(systemId, major, isaId) ?? [];

    internal ImmutableArray<WorldAnnualOsPortView> GetOsPorts(string systemId) =>
        WorldAnnualOsQueries.For(AnnualHistory?.Snapshot)?.GetOsPorts(systemId) ?? [];

    internal string ResolveSystemName(string systemId)
    {
        if (string.IsNullOrWhiteSpace(systemId)) return "—";
        return OsProjects.FindProduct(systemId)?.Name ?? FindAnnualPlatform(systemId)?.Name ??
            (TechHistoryCatalog.Current.FindSystem(systemId) is { } history ? Loc.Tr(history.NameKey) : "—");
    }

    internal string ResolveLanguageName(string languageId)
    {
        if (string.IsNullOrWhiteSpace(languageId)) return "—";
        return GetLanguageDesign(languageId)?.Plan?.Name ??
            WorldAnnualOsQueries.For(AnnualHistory?.Snapshot)?.FindLanguageName(languageId) ??
            (TechHistoryCatalog.Current.FindLanguage(languageId) is { } history ? Loc.Tr(history.NameKey) : "—");
    }

    internal string ResolveIsaName(string isaId)
    {
        if (string.IsNullOrWhiteSpace(isaId)) return "—";
        return WorldAnnualOsQueries.For(AnnualHistory?.Snapshot)?.FindIsa(isaId)?.Name ??
            F15ChipRules.PublicIsa(isaId)?.Name ??
            B08IsaTargets().FirstOrDefault(target => string.Equals(target.Id, isaId, StringComparison.Ordinal))?.Name ?? "—";
    }

    internal string ResolvePublisherName(string publisherId)
    {
        if (string.IsNullOrWhiteSpace(publisherId)) return "—";
        return WorldAnnualOsQueries.For(AnnualHistory?.Snapshot)?.FindPublisherName(publisherId) ??
            AnnualTechnology?.PublisherName(publisherId) ??
            (publisherId == ProductResearchCompany ? Founder?.CompanyName : F11Studio(publisherId)?.Name) ?? "—";
    }
}
