using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    // Pair-aware reach preview. Native reach is the selected target's exact system/major cohort,
    // while compatibility reach is other cohorts that still run the signed project.
    internal IReadOnlyList<WizardTargetReachDelta> PreviewWizardReachDelta(WizardProjectPlan plan, string systemId,
        string isaId, Platform platform, int month)
    {
        if (plan == null || string.IsNullOrWhiteSpace(systemId)) return Array.Empty<WizardTargetReachDelta>();
        using var scope = BeginGameWizardPreview();
        var selected = plan.TargetIsasBySystem ?? new Dictionary<string, string[]>(StringComparer.Ordinal);
        var beforeIsas = selected.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        string normalizedIsa = string.IsNullOrWhiteSpace(isaId) ? null : WizardTechnology.NormalizeInstructionSet(isaId) ?? isaId;
        string[] others;
        if (normalizedIsa == null)
        {
            others = (plan.SystemIds ?? Array.Empty<string>()).Where(id => !string.Equals(id, systemId, StringComparison.Ordinal)).ToArray();
            beforeIsas.Remove(systemId);
        }
        else
        {
            others = (plan.SystemIds ?? Array.Empty<string>()).ToArray();
            if (beforeIsas.TryGetValue(systemId, out var current))
                beforeIsas[systemId] = current.Where(id => !string.Equals(id, normalizedIsa, StringComparison.Ordinal)).ToArray();
        }
        var before = others.Length == 0 ? null : WizardReachProject(plan with { SystemIds = others, TargetIsasBySystem = beforeIsas });
        var after = WizardReachProject(plan with { SystemIds = others.Append(systemId).Distinct(StringComparer.Ordinal).ToArray() });
        int major = plan.SystemMajors != null && plan.SystemMajors.TryGetValue(systemId, out var value) ? value : 0;
        var rows = new List<WizardTargetReachDelta>();
        foreach (string region in RegionalMarket.Regions)
        {
            var cohorts = GameDeviceCohorts(region, platform, month).Where(c => c.Units > 0).ToArray();
            WizardTargetReach Read(GameProject project)
            {
                if (!GameRegionAccess("0", region, month)) return new WizardTargetReach(0, 0);
                double native = 0, compatibility = 0;
                foreach (var cohort in cohorts)
                {
                    var runtime = SignedGameRuntime(project, project.PlatformTarget, platform, cohort, month);
                    if (!runtime.CanRun) continue;
                    if (runtime.Mode is OsRuntimeMode.Native or OsRuntimeMode.NativeUnoptimized) native += cohort.Units;
                    else compatibility += cohort.Units;
                }
                return new WizardTargetReach(native, compatibility);
            }
            rows.Add(new WizardTargetReachDelta(region, before == null ? new WizardTargetReach(0, 0) : Read(before), Read(after)));
        }
        return rows.ToArray();
    }
}
