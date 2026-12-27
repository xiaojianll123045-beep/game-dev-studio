using System;

public partial class GameManager
{
    private TechSupportStatus QueryAnnualResearchLanguageRoute(string languageId, string systemId, int year, string profile)
    {
        if (AnnualHistory is not { } annual || year < annual.StartYear ||
            !TechAvailability.IsLanguageAvailable(languageId) || !TechAvailability.IsSystemAvailable(systemId) ||
            profile != LanguageResearchSupplement.SystemProfile(languageId)) return TechSupportStatus.Unsupported;

        var route = AnnualLanguageRoute(languageId, systemId);
        if (route == null || string.IsNullOrWhiteSpace(route.CompilerEvidenceId)) return TechSupportStatus.Unsupported;
        if (route.Verified) return TechSupportStatus.Supported;
        if (profile != TechHistoryCatalog.NativeProfile || languageId is "PYTHON" or "JAVA" or "CS" or "KOTLIN" or "BASIC")
            if (string.IsNullOrWhiteSpace(route.RuntimeEvidenceId)) return TechSupportStatus.Unverified;
        if (languageId != "ASM" && string.IsNullOrWhiteSpace(route.LibraryEvidenceId)) return TechSupportStatus.Unverified;
        return TechSupportStatus.Supported;
    }

    internal bool WizardReadyHardware(OsProduct product, OsVersion version, OsHardwareTarget target)
    {
        if (target?.Valid != true) return false;
        var board = OsHardwareBlueprint(target.Id);
        var actual = board == null ? target : OsTargetFromBlueprint(target.Id, board);
        return actual?.Valid == true && (board?.ChipId == null || !string.IsNullOrWhiteSpace(actual.CpuFamily)) &&
            product.SupportsHardwareTarget(actual, version.Major);
    }
}
