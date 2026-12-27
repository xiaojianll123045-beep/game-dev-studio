using System;
using System.Text.Json;

public partial class GameManager
{
    private static readonly Lazy<CampusConstructionPolicy> ConstructionPolicyFile = new(() => {
        const string path="res://assets/campus_construction_rules.json";
        return FileAccess.FileExists(path)?JsonSerializer.Deserialize<CampusConstructionPolicy>(FileAccess.GetFileAsString(path),CampusBuildRules.Json):new();
    });
    private static CampusConstructionPolicy ConstructionPolicy => ConstructionPolicyFile.Value;

    private static bool SameDraft(CampusBuildPlan a, CampusBuildPlan b) =>
        JsonSerializer.Serialize(a, CampusBuildRules.Json) == JsonSerializer.Serialize(b, CampusBuildRules.Json);

    private static void CheckConstructionLandArea(CampusPoint[] ring)
    {
        if (ConstructionPolicy.MinimumLandArea is double minimum && CampusBoundary.Area(ring) < minimum)
            throw new CampusPlanError("land_area", $"{minimum:N2} m²");
    }
}
