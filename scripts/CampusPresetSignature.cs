using System.Linq;
using System.Text.RegularExpressions;

public partial class GameManager
{
    // Marks levels added by a built-in preset so the 3D view can give each preset its own signature details.
    private static void TagPresetLevels(CampusBuildPlan plan, CampusBuildPlan existing, string packageId)
    {
        if (packageId == null || !Regex.IsMatch(packageId, "^BP[0-9]{2}$")) return;
        var old = existing?.Levels.Select(l => l.Id).ToHashSet() ?? [];
        for (int i = 0; i < plan.Levels.Count; i++)
            if (!old.Contains(plan.Levels[i].Id)) plan.Levels[i] = plan.Levels[i] with { PresetId = packageId };
    }
}
