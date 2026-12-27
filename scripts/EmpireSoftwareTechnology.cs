using System;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed partial class EmpireSoftware
{
    private double? techRestorationGrade;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TechRestorationGrade
    {
        get => techRestorationGrade;
        set => techRestorationGrade = value == null || value is > 0 and <= 1 ? value :
            throw new JsonException("Invalid software implementation grade");
    }

    internal double ImplementationGrade => TechRestorationGrade ?? 1;

    // A legacy product without a grade retains its original full-spec behavior.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AwaitingTechnologyShipment { get; set; }
}

public sealed partial class EmpireState
{
    internal double SoftwareHookGrade(EmpireScenario rules, string hook)
    {
        double grade = 0;
        foreach (var product in Products)
        {
            if (!product.Frozen && product.Users >= 1 && Array.Exists(rules.Products, p => p.Id == product.Id && p.Hook == hook))
                grade = Math.Max(grade, product.ImplementationGrade);
        }
        return grade;
    }

    internal static double SoftwareEffect(double baseline, double full, double grade) =>
        SoftwareTechnologyEffect.AtGrade(baseline, full, grade);
}

internal static class SoftwareTechnologyEffect
{
    internal static double AtGrade(double baseline, double full, double grade) =>
        grade >= 1 ? full : baseline + (full - baseline) * grade;
}

public partial class GameManager
{
    private double OwnedSoftwareTechnologyGrade(string owner, string technology) => WorldTechnology.IsAvailable(technology)
        ? WorldTechnology.UsableRestorationGrade(owner, technology) : 0;
}
