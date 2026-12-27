using System.Text.Json;
using System.Text.Json.Serialization;

public partial class GameProject
{
    private IsaBuildProfile? _instructionBuild;

    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IsaBuildProfile? InstructionBuild
    {
        get => _instructionBuild;
        internal set
        {
            if (value is { } build && (string.IsNullOrWhiteSpace(build.IsaId) ||
                !TechIsaRules.ValidExtensions(build.RequiredExtensions | build.AcceleratedExtensions) ||
                (build.RequiredExtensions & ~build.AcceleratedExtensions) != 0 ||
                build.PerformanceMultiplier != TechIsaRules.Speedup(build.AcceleratedExtensions)))
                throw new JsonException("Invalid signed instruction build");
            _instructionBuild = value;
        }
    }

    private void ApplySignedInstructionBuild()
    {
        if (InstructionBuild == null && WizardPlan?.SignedInstructionBuild is { } selected && PlatformTarget?.Specification is { })
            InstructionBuild = selected;
    }
}
