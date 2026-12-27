using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    // Returns current-month game-device audience units for one exact target and major.
    internal IReadOnlyDictionary<string, double> WizardActiveTargetIsaUnits(string systemId, int major)
    {
        var units = new Dictionary<string, double>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(systemId) || major < 0) return units;
        var annual = WorldAnnualOsQueries.For(AnnualHistory?.Snapshot);

        int month = GameMonth;
        foreach (string region in RegionalMarket.Regions)
        foreach (Platform platform in new[] { Platform.PC, Platform.Console, Platform.Mobile })
        foreach (var cohort in WizardGameDeviceCohorts(region, platform, month))
        {
            if (cohort.Units <= 0) continue;
            string isa = null;
            if (systemId.StartsWith("isa-model/", StringComparison.Ordinal) &&
                int.TryParse(systemId["isa-model/".Length..], out int modelId) && ResolveOwnTarget(modelId) is { } model &&
                model.Platform == platform && GameRunsOnModel(model, cohort.Hardware))
                isa = WizardModelInstructionSet(systemId, OsHardwareBlueprint(cohort.Hardware) ?? model.Specification);
            else if (string.Equals(cohort.System, systemId, StringComparison.Ordinal) && cohort.Major == major)
            {
                isa = annual?.FindComputer(FixF10HardwareRoot(cohort.Hardware))?.InstructionSetId ??
                    (OsProjects.FindProduct(systemId) is { } os
                        ? os.FindVersion(major)?.Hardware.FirstOrDefault(item => item.Id == OsHardwareTargetId(os, major, cohort.Hardware))?.CpuFamily
                        : FindAnnualPlatform(systemId, major)?.IsaId ?? IsaForBlueprint(OsHardwareBlueprint(cohort.Hardware)) ?? WizardHistoricalInstructionSet(systemId));
            }
            if (!string.IsNullOrWhiteSpace(isa)) units[isa] = units.GetValueOrDefault(isa) + cohort.Units;
        }
        return units;
    }
}
