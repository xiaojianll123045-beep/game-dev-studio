using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public sealed record IndustryBuildProfile(int AssemblyPercent, double Speed, double PortLabor, double BugRate, int Month, int ComplexityUsed = 0, int ComplexityLimit = 0, bool? OwnToolchain = null);

public sealed partial class IndustryTechnologyState
{
    // Project IDs survive unassignment, save/load and name changes. A signed build keeps its original compiler.
    public Dictionary<string, IndustryBuildProfile> BuildProfiles { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, int> DraftAssemblyMix { get; set; }

    internal IndustryTechnologyState PreviewAssembly(int percent)
    {
        var preview = (IndustryTechnologyState)MemberwiseClone();
        preview.AssemblyPercent = percent;
        return preview;
    }
}

public partial class GameManager
{
    private bool CanSelectIndustryBuild(GameProject project) => project is { IsReleased: false, EstimatedMonths: > 0 } && project.RecoveryWork == null &&
        (GameDevManager.UsesFullProduction(project) || project.PostRelease == PostReleaseType.Port) &&
        !IndustryTech.BuildProfiles.ContainsKey(project.DesktopId);

    private GameEngine FindIndustryProjectEngine(GameProject project)
    {
        if (project.UsedStarterEngine == true || project.ExternalEngine != null || string.IsNullOrEmpty(project.EngineName)) return null;
        var engines = Engines.Where(e => e.Name == project.EngineName).Take(2).ToArray();
        return engines.Length == 1 && engines[0] is { IsStarterEngine: false, HasPublishedVersion: true }
            ? engines[0] : null;
    }

    private bool IsIndustryToolchainFlagship(GameProject project) => project is { IsReleased: true, Scale: >= .7f } &&
        GameDevManager.UsesFullProduction(project) && (IndustryTech.BuildProfiles.GetValueOrDefault(project.DesktopId)?.OwnToolchain ??
            FindIndustryProjectEngine(project) != null);

    internal void RecordIndustryToolchainRelease(GameProject project)
    {
        if (!HasIndustryCampaign || !IsIndustryToolchainFlagship(project)) return;
        var tech = IndustryTech;
        if (tech.ToolchainReleaseIds.Add(project.DesktopId)) tech.ObserveToolchainReleases(tech.ToolchainReleaseIds.Count);
    }

    private IndustryBuildProfile QuoteIndustryBuild(GameProject project, IndustryTechnologyState settings, int month)
    {
        int modules = System.Numerics.BitOperations.PopCount((uint)(project.Blueprint?.ModuleMask ?? 0));
        int used = 2 + 2 * modules + (project.EquippedComponents?.Count ?? 0) + (int)Math.Ceiling(3 * project.Scale);
        int limit = Math.Max(1, (int)Math.Floor(12 * settings.ComplexityBudgetMultiplier));
        if (project.Blueprint?.Engineering != null)
        {
            var design = project.Blueprint.Quote(project.Platform, project.EquippedComponents, settings);
            used = design.Complexity;
            limit = design.ComplexityLimit;
        }
        double speed = settings.DevelopmentSpeedMultiplier * Math.Min(1, limit / (double)Math.Max(1, used));
        var engine = FindIndustryProjectEngine(project);
        if (engine != null) speed *= 1 + Math.Clamp(engine.DevEfficiency, 0, 100) / 100.0;
        var build = new IndustryBuildProfile((int)Math.Round(settings.AssemblyRatio * 100), speed,
            settings.PortingCostFor(project.PlatformTarget?.Sdk ?? settings.SdkEase), settings.BugRateMultiplier, month, used, limit, engine != null);
        return ApplyResearchToBuild(project, IndustryOsBuildProfile(project, settings, build));
    }

    private bool RequiresIsaAssemblyMix(GameProject project)
    {
        var board = project.PlatformTarget?.Specification;
        if (NewIsaForBlueprint(board) == null) return false;
        string language = project.WizardPlan?.LanguageId ?? project.BaseProject?.WizardPlan?.LanguageId;
        if (language == "ASM") return true;
        if (language != null) return !NewIsaAllowsLanguage(board, language);
        return !TechAvailability.AvailableLanguageIds.Any(id => id != "ASM" && NewIsaAllowsLanguage(board, id));
    }

    // Takes a project-specific snapshot at approval or the next settlement. Existing progress remains earned.
    internal bool ApplyIndustryBuildProfile(GameProject project, int assemblyPercent)
    {
        if (!HasIndustryCampaign || !CanSelectIndustryBuild(project) || !ValidAssemblyPercent(assemblyPercent)) return false;
        var tech = IndustryTech;
        if ((!tech.CompilerAvailable || RequiresIsaAssemblyMix(project)) && assemblyPercent != 100) return false;
        var settings = tech.PreviewAssembly(assemblyPercent);
        var quote = project.Blueprint?.Quote(project.Platform, project.EquippedComponents, settings);
        if (quote?.Fits == false) return false;
        if (quote != null && project.PerformanceSpec == null)
        {
            project.Blueprint.AcceptedComputeLimit = quote.ComputeLimit;
            project.Blueprint.AcceptedStorageLimit = quote.StorageLimit;
        }
        if (project.Blueprint?.Engineering != null) project.Blueprint.SignedComplexityCap = quote.ComplexityLimit;
        var profile = QuoteIndustryBuild(project, settings, GameMonth);
        tech.BuildProfiles.Add(project.DesktopId, profile);
        tech.DraftAssemblyMix?.Remove(project.DesktopId);
        double fraction = Math.Clamp(1 - project.DevProgress, 0, 1);
        double duration = (project.PostRelease == PostReleaseType.Port ? profile.PortLabor : 1) / profile.Speed;
        project.EstimatedMonths = (float)Math.Max(.25, project.EstimatedMonths * (1 + fraction * (duration - 1)));
        project.FixBugs((int)Math.Floor(project.BugCount * Math.Max(0, 1 - profile.BugRate)));
        return true;
    }

    // Factor for the host GameDevManager bug-accrual hook, frozen when this project selects its build.
    internal double IndustryProjectBugRate(GameProject project) => HasIndustryCampaign && project != null &&
        IndustryTech.BuildProfiles.TryGetValue(project.DesktopId, out var profile) ? profile.BugRate : 1;

    private void ResolveIndustryBuildProfiles()
    {
        foreach (var project in _devMgr.Projects)
        {
            if (!CanSelectIndustryBuild(project) || IsBuildMixEditable(project)) continue;
            FreezeIndustryBuildProfile(project);
        }
    }

    internal void FreezeIndustryBuildProfile(GameProject project)
    {
        if (!HasIndustryCampaign || !CanSelectIndustryBuild(project)) return;
        var tech = IndustryTech;
        int percent = tech.DraftAssemblyMix?.GetValueOrDefault(project.DesktopId, tech.AssemblyPercent) ?? tech.AssemblyPercent;
        if (!ApplyIndustryBuildProfile(project, SliderAssemblyPercent(percent)))
            ApplyIndustryBuildProfile(project, 100);
    }

    private static int SliderAssemblyPercent(int percent) => Math.Clamp((int)Math.Round(percent / 10d) * 10, 0, 100);
    private static bool ValidAssemblyPercent(int percent) => percent is >= 0 and <= 100 && percent % 10 == 0;
    private static bool IsBuildMixEditable(GameProject project) => project.DevProgress <= 0 &&
        project.Phase is DevPhase.Idle or DevPhase.Planning or DevPhase.ConceptPlanning or DevPhase.Developing;

    private static void AddAssemblySlider(Container parent, int percent, Func<int, string> describe, Action<int> change)
    {
        percent = SliderAssemblyPercent(percent);
        var label = WorkspaceUi.Text(describe(percent));
        parent.AddChild(label);
        var slider = new HSlider { MinValue = 0, MaxValue = 100, Step = 10, TickCount = 11,
            TicksOnBorders = true, Value = percent, AccessibilityName = label.Text };
        parent.AddChild(slider);
        slider.ValueChanged += value =>
        {
            int selected = (int)value;
            label.Text = slider.AccessibilityName = describe(selected);
            change(selected);
        };
    }

    private void BuildIndustryProjectMix(Container tools)
    {
        var tech = IndustryTech;
        foreach (var project in _devMgr.Projects)
        {
            if (project.IsReleased || !(GameDevManager.UsesFullProduction(project) || project.PostRelease == PostReleaseType.Port)) continue;
            if (tech.BuildProfiles.TryGetValue(project.DesktopId, out var profile))
            {
                tools.AddChild(WorkspaceUi.Text(TechFormat("project_applied", project.Name, profile.AssemblyPercent / 100.0, profile.Speed, profile.ComplexityUsed, profile.ComplexityLimit)));
                continue;
            }
            if (RequiresIsaAssemblyMix(project))
            {
                tools.AddChild(WorkspaceUi.Text(IsaDriverText("此项目使用汇编。", "This project uses assembly.", "يستخدم هذا المشروع لغة التجميع.")));
                continue;
            }
            if (!tech.CompilerAvailable || !CanSelectIndustryBuild(project) || !IsBuildMixEditable(project)) continue;
            tools.AddChild(WorkspaceUi.Text(TechFormat("project_mix", project.Name)));
            int month = GameMonth;
            var draft = tech.DraftAssemblyMix?.GetValueOrDefault(project.DesktopId, tech.AssemblyPercent) ?? tech.AssemblyPercent;
            AddAssemblySlider(tools, draft, percent =>
            {
                var quote = QuoteIndustryBuild(project, tech.PreviewAssembly(percent), month);
                return TechFormat("project_option", percent / 100.0, quote.Speed, quote.ComplexityUsed, quote.ComplexityLimit);
            }, percent =>
            {
                if (!ReferenceEquals(IndustryTech, tech) || GameMonth != month || _closingMonth || ModDecisionReadOnly || _gameOver ||
                    !IsBuildMixEditable(project) || !_devMgr.Projects.Contains(project)) return;
                (tech.DraftAssemblyMix ??= new(StringComparer.Ordinal))[project.DesktopId] = percent;
            });
        }
    }
}
