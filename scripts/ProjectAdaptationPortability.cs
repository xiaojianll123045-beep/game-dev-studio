#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

public static partial class ProjectAdaptationRules
{
    public static AdaptationPortability Portability(GameManager game, string? companyId = null,
        IReadOnlyDictionary<string, int>? systemMajors = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        var technology = new WizardTechnology(game, companyId ?? TechAvailabilityState.PlayerCompanyId, false);
        var profiles = new Dictionary<string, AdaptationPlatformProfile?>(StringComparer.Ordinal);
        return new(Profile, (capability, language, system) => game.TechnicalAssets.Reuse(capability, language, system, companyId));

        AdaptationPlatformProfile? Profile(string systemId)
        {
            if (string.IsNullOrWhiteSpace(systemId)) return null;
            if (profiles.TryGetValue(systemId, out var cached)) return cached;
            int? major = systemMajors is not null && systemMajors.TryGetValue(systemId, out int version) ? version : null;
            var isas = technology.InstructionSetsFor(systemId, major);
            string? family = null;
            if (game.OsProjects.FindProduct(systemId) is { } product && product.FindVersion(major) is { } release)
            {
                var kinds = release.Hardware.Select(target => target.Kind).Distinct().ToArray();
                if (kinds.Length == 1)
                    family = (kinds[0] switch
                    {
                        OsHardwareKind.Phone => Platform.Mobile,
                        OsHardwareKind.Console or OsHardwareKind.Handheld => Platform.Console,
                        _ => Platform.PC
                    }).ToString();
            }
            else
            {
                try { family = technology.PlatformFor(systemId).ToString(); }
                catch (ArgumentOutOfRangeException) { } // An archived product may no longer have a platform record.
            }
            var profile = family is not null || isas.Count > 0 ? new AdaptationPlatformProfile(family, isas) : null;
            profiles.Add(systemId, profile);
            return profile;
        }
    }
}
