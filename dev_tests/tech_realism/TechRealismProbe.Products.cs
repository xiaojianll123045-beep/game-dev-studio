#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class TechRealismProbe
{
    private static void CheckCost(GameManager game, WizardTechnology tech, Routes routes)
    {
        var matrix = tech.SoftwareMatrix(null);
        var size = new AdaptationProjectSize(12, 4);
        var map = routes.Targets.ToDictionary(id => id, id => id == routes.Fallback ? routes.Reserve : routes.Primary);
        var portability = ProjectAdaptationRules.Portability(game);
        AdaptationEstimate Quote(string[] ids, bool parallel = false)
        {
            var selections = ids.Select(id => new AdaptationSelection(id, true, parallel && id == routes.Fallback ? size.TeamSize : 0,
                id == routes.Main)).ToArray();
            Require(ProjectAdaptationRules.TryEvaluateSubmission(matrix, routes.Primary, null, selections, size,
                out var estimate, out var reasons, map, portability), "real matrix quote rejected: " + string.Join(", ", reasons));
            return estimate;
        }
        var single = Quote([routes.Main]);
        var serial = Quote([routes.Main, routes.Fallback]);
        var parallel = Quote([routes.Main, routes.Fallback], true);
        Require(serial.TotalPersonMonths > single.TotalPersonMonths && serial.TotalMonths >= single.TotalMonths,
            "new implementation adds labor and serial schedule");
        var port = serial.Targets.Single(row => row.SystemId == routes.Fallback);
        Require(port.LanguageId == routes.Reserve && port.ModulePersonMonths.Count > 0 &&
            port.ModulePersonMonths.Keys.All(module => module is not (AdaptationWorkModule.Network or AdaptationWorkModule.Payments)),
            "per-language modular quote with unused modules omitted");
        Require(parallel.Targets.Single(row => row.SystemId == routes.Fallback).IndependentMonths > 0 &&
            parallel.TotalMonths <= serial.TotalMonths, "independent crew reduces the critical path");
        foreach (string extra in routes.Targets.Where(id => id != routes.Main && id != routes.Fallback))
        {
            var withExtra = Quote([routes.Main, routes.Fallback, extra]);
            Require(withExtra.TotalPersonMonths >= serial.TotalPersonMonths &&
                withExtra.Targets.Single(row => row.SystemId == extra).ImplementationSystemIds.Contains(routes.Main),
                "same-language platform reuses the main implementation rather than starting another group");
            break;
        }
    }

    private static void CheckOs(GameManager game)
    {
        var targets = game.PlayerOsHardwareTargets().Where(row => game.PlayerOsLanguageSupportsIsa("ASM", row.CpuFamily))
            .OrderBy(row => row.HasMmu).ThenBy(row => row.Id, StringComparer.Ordinal).ToArray();
        Require(targets.Length > 0, "no authenticated OS development hardware with an ASM toolchain");
        var hardware = targets[0];
        var design = new OsSystemDesign(OsKernel.Monitor, OsScheduler.SingleTask, OsUserModel.SingleUser,
            OsMemoryModel.Flat, OsInterface.None, OsSystemApi.Native, OsSecurityModel.None);
        OsProjectProposal Proposal(OsSystemDesign d) => new()
        {
            Id = "qa-monitor", Name = "QA monitor", Design = d, TargetHardware = hardware,
            PrimaryLanguageId = "ASM", Scale = OsProjectScale.Small, CostPerPersonYear = 10000
        };
        var quote = game.PreviewPlayerOsLaunch(Proposal(design), out var project);
        Require(quote.Available && quote.Fee > 0 && quote.PersonYears > 0 &&
            project.IsaLanguages.GetValueOrDefault(hardware.CpuFamily) == "ASM", "OS monitor quote: " + quote.ReasonKey);
        if (!hardware.HasMmu)
            Require(!game.PreviewPlayerOsLaunch(Proposal(design with { Memory = OsMemoryModel.Protected }), out _).Available,
                "protected memory must be blocked on a verified non-MMU machine");
        Require(double.IsFinite(TechMarket.IsaUnits(game, hardware.CpuFamily)), "finite ISA active units");
    }

    private static void CheckSoftware(GameManager game, Routes routes)
    {
        var plan = new SoftwareProject
        {
            Name = "QA Technology Office", Year = game.IndustryYear, Genre = (int)SoftwareCategory.Office,
            ProductLine = new() { LanguageId = routes.Primary, ReserveLanguageIds = [routes.Reserve] }
        };
        var selected = new[] { routes.Main, routes.Fallback }.Select((id, index) => new SoftwareAdaptationTarget(
            new AdaptationTarget(id, false, false, Selected: true, IsMain: index == 0), game.EngineSystemMajor(id), 0)).ToArray();
        foreach (string target in new[] { routes.Main, routes.Fallback })
        {
            var deployment = game.PreviewSoftwareSystemDeployment(target);
            Require(deployment.CanDeploy && game.TryDeploySoftwareSystem(target),
                "software toolchain deployment for " + target + ": " + deployment.DisabledReason);
        }
        var quote = game.PreviewSoftwareLaunchRoutes(plan, selected);
        Require(quote.BlockReason == null && quote.Estimate.TotalPersonMonths > 0 &&
            quote.TargetLanguages.GetValueOrDefault(routes.Main) == routes.Primary &&
            quote.TargetLanguages.GetValueOrDefault(routes.Fallback) == routes.Reserve, "software approval quote: " + quote.BlockReason);
        plan.ProductLine.Targets = quote.Systems.ToList();
        var platformAvailable = typeof(GameManager).GetMethod("SoftwarePlatformAvailable", PrivateInstance)
            .CreateDelegate<Func<SoftwareProject, int, bool>>(game);
        var platforms = Enumerable.Range(0, 5).Where(platform => platformAvailable(plan, platform));
        var chosen = platforms.Cast<int?>().FirstOrDefault(platform => game.SoftwareChannelBlock(plan, platform: platform).Length == 0);
        Require(chosen.HasValue, "opening supports a production sales channel for both software targets");
        plan.Platform = chosen.Value;
        Require(game.TryStartSoftwareLaunchRoutes(plan, selected), "production software approval rejected");
        var invalid = new SoftwareSystemSupport("ANNUAL.999999", 1);
        var wrongMajor = new SoftwareSystemSupport(selected[0].Target.SystemId, selected[0].MajorVersion + 999);
        foreach (var target in new[] { invalid, wrongMajor })
            Require(game.PreviewSoftwareChannels(plan, target, game.HomeRegion, game.IndustryYear, "0", platform: chosen.Value).Count == 0,
                "software channels reject unknown annual OS identity or major: " + target.SystemId + "/" + target.MajorVersion);
        Godot.GD.Print("TECH_REALISM CASE PASS invalid-software-channel-targets");
        var read = SoftwareState.Parse(JsonSerializer.Serialize(new SoftwareState { Current = plan }));
        var signed = read.Current.ProductLine.Targets.Single(row => row.SystemId == routes.Fallback);
        Require(signed.DevelopmentLanguageId == routes.Reserve && signed.DevelopmentLanguageMajor > 0,
            "software state must preserve signed implementation language and major");
    }

    private static void CheckEngine(GameManager game)
    {
        var engines = game.Engines.Where(engine => engine.AvailableForNewProjects).Select(engine => engine.TechnicalRelease)
            .Where(engine => engine?.Exports is { Count: > 0 }).ToArray();
        var reference = engines.FirstOrDefault();
        Require(reference != null, "2010 career has no published version with verified exports");
        var export = reference.Exports[0];
        string language = reference.ImplementationLanguage(export);
        var legacy = JsonSerializer.Deserialize<EngineTechnicalRelease>(JsonSerializer.Serialize(new
        {
            LanguageId = language, Exports = new[] { new { export.SystemId, export.SystemMajor } }
        }));
        Require(legacy.HasExport(export.SystemId, export.SystemMajor) &&
            legacy.UsesImplementation(language, export.SystemId, export.SystemMajor) &&
            !legacy.UsesImplementation(language, export.SystemId, export.SystemMajor + 1),
            "old engine rows fall back to implementation language only at their exact export version");
        var copied = JsonSerializer.Deserialize<EngineTechnicalRelease>(JsonSerializer.Serialize(reference));
        Require(reference.Exports.All(row => copied.UsesImplementation(reference.ImplementationLanguage(row), row.SystemId, row.SystemMajor)),
            "engine export versions and implementation languages survive serialization");
        var team = game.GetNode<TeamManager>("TeamManager").Teams.FirstOrDefault(game.CanAssignEngineTeam);
        var quote = game.PreviewEngineCreation(new EngineCreationPlan(language, [], [export.SystemId]), [], team);
        Require(quote.CanStart && quote.Technical.UsesImplementation(language, export.SystemId, game.EngineSystemMajor(export.SystemId)),
            "engine creation quote: " + quote.BlockKey);
    }

    private static void CheckRival(GameManager game)
    {
        string before = game.IndustryWorldHash();
        var competitors = game.GetNode<CompetitorAI>("CompetitorAI");
        var builds = competitors.OperatingStudios.OrderBy(studio => studio.Name, StringComparer.Ordinal).Take(48)
            .Select(studio => (Studio: studio, Build: game.B02RivalDesktopBuild(studio, -1))).Where(row => row.Build != null).ToArray();
        Require(builds.Length > 0, "no sampled 2010 rival planned a real desktop build");
        foreach (var (studio, build) in builds)
        {
            string language = build.ImplementationLanguageId;
            Require(!string.IsNullOrWhiteSpace(language) && build == game.B02RivalDesktopBuild(studio, -1),
                "rival route must carry a deterministic production language: " + studio.Name);
            var tech = new WizardTechnology(game, GameManager.RivalTechCompany(studio.Name), previewDeployment: false);
            Require(tech.System(language, null, build.SystemId, build.SystemMajor).Enabled,
                "rival route must be available at its own company and system version: " + studio.Name);
        }
        Require(game.IndustryWorldHash() == before, "rival route preview may not mutate stable world state");
    }
}
#endif
