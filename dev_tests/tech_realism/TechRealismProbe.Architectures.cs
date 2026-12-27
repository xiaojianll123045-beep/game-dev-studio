#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;

public partial class TechRealismProbe
{
    private sealed class ArchitecturePriceMatrix : IAdaptationMatrix
    {
        public bool KnowsLanguage(string languageId) => languageId is "ASM" or "C";
        public bool KnowsEngineVersion(string engineVersionId) => false;
        public string CanonicalSystemId(string systemId) => systemId;
        public AdaptationMatrixEdges Query(string languageId, string engineVersionId, string canonicalSystemId) =>
            new(AdaptationSupport.Supported);
    }

    private static void CheckArchitecturePricing()
    {
        const string a = "qa-isa-a", b = "qa-isa-b";
        static bool Near(double x, double y) => Math.Abs(x - y) < 1e-8;
        AdaptationEstimate Price(string language, string[] main, string[] secondary = null)
        {
            var routes = new Dictionary<string, string>(StringComparer.Ordinal) { ["main"] = language };
            var isas = new Dictionary<string, string[]>(StringComparer.Ordinal) { ["main"] = main };
            var selection = new List<AdaptationSelection> { new("main", true, IsMain: true) };
            if (secondary != null)
            {
                routes["side"] = language;
                isas["side"] = secondary;
                selection.Add(new("side", true));
            }
            return ProjectAdaptationRules.Evaluate(new ArchitecturePriceMatrix(), language, null, selection,
                new AdaptationProjectSize(10, 10), routes, targetIsasBySystem: isas);
        }
        var one = Price("ASM", [a]);
        var dual = Price("ASM", [a, b]);
        var same = Price("ASM", [a], [a]);
        var separate = Price("ASM", [a], [b]);
        var core = one.Targets[0].ModulePersonMonths.Where(x => x.Key is not (AdaptationWorkModule.Assets or AdaptationWorkModule.Levels));
        foreach (var (module, work) in one.Targets[0].ModulePersonMonths)
            Require(Near(dual.Targets[0].ModulePersonMonths[module], work *
                (module is AdaptationWorkModule.Assets or AdaptationWorkModule.Levels ? 1 : 2)), $"ASM exact module scaling: {module}");
        Require(Near(separate.TotalPersonMonths - same.TotalPersonMonths, core.Sum(x => x.Value)) &&
            same.Targets[1].ImplementationSystemIds.SequenceEqual(["main"]) &&
            separate.TotalMonths > same.TotalMonths && dual.TotalMonths > one.TotalMonths,
            "same ISA OS shares the core; one additional distinct ISA adds a full ASM core and schedule work");
        Godot.GD.Print($"TECH_REALISM ASM EFFORT one={one.TotalPersonMonths:F2} same={same.TotalPersonMonths:F2} separate={separate.TotalPersonMonths:F2} dual={dual.TotalPersonMonths:F2}");
        var cOne = Price("C", [a]);
        var cDual = Price("C", [a, b]);
        Require(cDual.TotalPersonMonths > cOne.TotalPersonMonths &&
            cDual.TotalPersonMonths - cOne.TotalPersonMonths < dual.TotalPersonMonths - one.TotalPersonMonths,
            "HLL architecture growth is verification, not a second ASM core");
    }

    private static void CheckArchitectureWorkflow(GameManager game, WizardTechnology technology, bool requireMultiIsa)
    {
        var workflow = new NewGameWorkflow(game, () => [], () => []);
        var draft = new NewGameDraft { LanguageId = "ASM" };
        using var preview = workflow.BeginPreview();
        var target = game.GetAnnualDevelopmentTargets()
            .Where(row => technology.EligibleInstructionSetsFor("ASM", null, row.Id, row.Major).Count > 0)
            .OrderByDescending(row => technology.EligibleInstructionSetsFor("ASM", null, row.Id, row.Major).Count)
            .First();
        draft.SystemIds.Add(target.Id);
        var view = workflow.ReadTargetArchitectures(draft, target.Id);
        Require(view.Major == target.Major && view.Architectures.Any(row => row.CanSelect) &&
            view.Architectures.All(row => row.Selected == row.CanSelect) && view.RouteId == "asm_direct",
            "default selects every eligible architecture on the direct route");
        var eligible = view.Architectures.Where(row => row.CanSelect).ToArray();
        if (requireMultiIsa) Require(eligible.Count(row => row.ActiveUnits > 0) > 1, "2010 V5 has an active multi-ISA target");
        var observed = eligible.Where(row => row.ActiveUnits > 0).Take(2).ToArray();
        if (observed.Length > 1)
        {
            var aReach = workflow.ReadTargetReach(draft, target.Id, observed[0].IsaId);
            var bReach = workflow.ReadTargetReach(draft, target.Id, observed[1].IsaId);
            Require(aReach.Count > 0 && bReach.Count == aReach.Count &&
                aReach.Concat(bReach).All(x => x.After.Total + 1e-8 >= x.Before.Total),
                "marginal reach forms a monotonic union across each selected ISA");
            Require(aReach.Sum(x => x.After.Native - x.Before.Native) > 0 &&
                bReach.Sum(x => x.After.Native - x.Before.Native) > 0,
                "both installed and signed architectures contribute independent native reach");
            Godot.GD.Print($"TECH_REALISM ISA COVERAGE {target.Id}/{target.Major} {observed[0].IsaId}={aReach.Sum(x => x.After.Native - x.Before.Native):F0} {observed[1].IsaId}={bReach.Sum(x => x.After.Native - x.Before.Native):F0}");
            if (requireMultiIsa) CheckArchitecturePort(game, target, observed[0].IsaId, observed[1].IsaId);
        }
        foreach (var row in eligible.Skip(1))
            Require(workflow.SetTargetIsaSelected(draft, target.Id, row.IsaId, false) == null, "deselect an extra architecture");
        Require(workflow.SetTargetIsaSelected(draft, target.Id, eligible[0].IsaId, false) != null &&
            workflow.GetTargetIsas(draft)[target.Id].SequenceEqual([eligible[0].IsaId]), "last ISA is protected");
        draft.TargetIsasBySystem[target.Id] = new(StringComparer.Ordinal) { eligible[0].IsaId, "qa-invalid-isa" };
        Require(workflow.Validate(draft, 2) == null, "market allows a draft containing an incompatible architecture");
        var invalid = workflow.Validate(draft, 3);
        Require(invalid?.Field == "systems" && invalid.Message.Contains(view.SystemName, StringComparison.Ordinal),
            "invalid previously chosen ISA is reported with its system");
        var plan = new WizardProjectPlan { SystemIds = [target.Id], TargetIsasBySystem = new(StringComparer.Ordinal)
            { [target.Id] = [eligible[0].IsaId, eligible[0].IsaId], ["undelivered"] = ["qa-invalid-isa"] } };
        var delivered = plan.CopyTargetIsas([target.Id]);
        Require(delivered.Count == 1 && delivered[target.Id].SequenceEqual([eligible[0].IsaId]) &&
            (plan with { TargetIsasBySystem = null }).CopyTargetIsas([target.Id]) == null,
            "signed copy filters incomplete systems and preserves the legacy null sentinel");
    }

    private static void CheckArchitecturePort(GameManager game, WorldAnnualPlatform target, string originalIsa, string missingIsa)
    {
        var manager = game.GetNode<GameDevManager>("GameDevManager");
        var source = new GameProject
        {
            Name = "QA released ISA title", Platform = target.Platform, Scale = .5f,
            WizardPlan = new WizardProjectPlan
            {
                LanguageId = "ASM", SystemIds = [target.Id], SystemMajors = new() { [target.Id] = target.Major },
                TargetLanguages = new() { [target.Id] = "ASM" }, TargetIsasBySystem = new() { [target.Id] = [originalIsa] },
                BaseMonths = 12
            }
        };
        source.MarkReleased();
        var signed = source.WizardPlan;
        manager.CompletedProjects.Add(source);
        try
        {
            var rows = manager.PreviewGameSystemPorts(source, null).Where(row => row.SystemId == target.Id).ToArray();
            Require(rows.All(row => row.IsaId != originalIsa) && rows.Any(row => row.IsaId == missingIsa &&
                row.Major == target.Major && row.Engineering is { CanStart: true, PersonMonths: > 0 }),
                "already released system offers a port only for a missing signed architecture");
            source.WizardPlan = signed with { TargetIsasBySystem = null };
            Require(manager.PreviewGameSystemPorts(source, null).All(row => row.SystemId != target.Id),
                "legacy unrestricted release cannot sell an already supported architecture again");
        }
        finally { manager.CompletedProjects.Remove(source); }
    }

    private static void CheckArchitectureSave(GameManager game, WizardTechnology technology)
    {
        var target = game.GetAnnualDevelopmentTargets().First(row =>
            technology.EligibleInstructionSetsFor("ASM", null, row.Id, row.Major).Count > 0);
        string isa = technology.EligibleInstructionSetsFor("ASM", null, target.Id, target.Major)[0];
        var manager = game.GetNode<GameDevManager>("GameDevManager");
        var signed = new WizardProjectPlan
        {
            LanguageId = "ASM", SystemIds = [target.Id], SystemMajors = new() { [target.Id] = target.Major },
            TargetLanguages = new() { [target.Id] = "ASM" }, TargetIsasBySystem = new() { [target.Id] = [isa] }
        };
        string[] names = ["QA signed ISA archive", "QA legacy ISA archive", "QA legacy ISA work"];
        for (int i = 0; i < names.Length; i++)
        {
            var project = new GameProject { Name = names[i], Platform = target.Platform, WizardPlan = i == 0 ? signed :
                signed with { TargetIsasBySystem = null } };
            if (i < 2) { project.MarkReleased(); manager.CompletedProjects.Add(project); }
            else manager.Projects.Add(project);
        }
        string path = StudioSaveLibrary.Folder + "stage2-isa-roundtrip.json";
        System.IO.Directory.CreateDirectory(StudioSaveLibrary.FullPath(StudioSaveLibrary.Folder));
        Require(game.SaveRoundtripManual(path) && game.SaveRoundtripLoad(path), "production save and reload succeeds");
        var restored = manager.CompletedProjects.Single(p => p.Name == names[0]).WizardPlan;
        Require(restored.TargetIsasBySystem[target.Id].SequenceEqual([isa]), "modern released build retains signed ISA");
        Require(manager.CompletedProjects.Single(p => p.Name == names[1]).WizardPlan.TargetIsasBySystem == null &&
            manager.Projects.Single(p => p.Name == names[2]).WizardPlan.TargetIsasBySystem == null,
            "released and in-flight legacy builds retain null ISA contract");
    }
}
#endif
