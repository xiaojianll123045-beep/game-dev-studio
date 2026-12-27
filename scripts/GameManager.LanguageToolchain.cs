using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    internal bool TryStartPlayerLanguageTool(LanguageToolResearchPlan plan, out LanguageResearchProject project)
    {
        project = null;
        return CanStartPlayerProductResearch && LanguageResearch.TryStartTool(plan, ProductResearchCompany,
            CalendarYearAt(GameMonth), GameMonth % 12 + 1, out project);
    }

    private F19CrewQuote IsaResearchCrew(LanguageResearchProject project, F19CrewQuote crew)
    {
        if (project.ToolPlan?.TargetInstructionSetId is not { } isa || crew.Staff == 0) return crew;
        decimal factor = (decimal)IsaTeamWorkMultiplier(crew.Crew.Select(member => member.Employee), project.LanguageId, isa);
        return crew with { Work = crew.Work / factor, Wage = crew.Wage * factor };
    }

    private IEnumerable<(LanguageToolResearchPlan Plan, decimal Work)> LanguageToolOptions(string company, string language, int year)
    {
        int month = GameMonth % 12 + 1;
        foreach (var component in Enum.GetValues<LanguageToolComponent>())
        {
            var plan = new LanguageToolResearchPlan { LanguageId = language, Component = component };
            if (component != LanguageToolComponent.PortBackend)
            {
                if (LanguageResearch.TryQuoteTool(plan, company, year, month, out var quoted, out var work))
                    yield return (quoted, work);
                continue;
            }
            foreach (string system in TechAvailability.AvailableSystemIds.Order(StringComparer.Ordinal))
            {
                if (OsProjects.FindProduct(system)?.LatestVersion?.SupportEndedMonth != null || !RivalSoftwareCanUse(company, system, language)) continue;
                // System catalogue has OS architecture, not CPU ISA. Without a verified reference use the new-architecture quote.
                var port = plan with { TargetSystemId = system, Difference = LanguageBackendDifference.NewArchitecture };
                if (LanguageResearch.TryQuoteTool(port, company, year, month, out var quoted, out var work))
                    yield return (quoted, work);
            }
        }
    }

    private readonly record struct LanguageFit(LanguageOrientation Primary, LanguageOrientation? Secondary, LanguageResearchQuality Panel, int Age)
    {
        internal double Score(SoftwareCategory use)
        {
            bool system = use == SoftwareCategory.SystemTools;
            bool media = use == SoftwareCategory.Media;
            bool tools = use == SoftwareCategory.DeveloperTools;
            bool Fits(LanguageOrientation kind) => use switch
            {
                SoftwareCategory.SystemTools => kind is LanguageOrientation.System or LanguageOrientation.MemorySafe,
                SoftwareCategory.Media => kind is LanguageOrientation.ObjectOriented or LanguageOrientation.Scripting or LanguageOrientation.System,
                SoftwareCategory.DeveloperTools => kind is LanguageOrientation.Functional or LanguageOrientation.Scripting or LanguageOrientation.Teaching,
                SoftwareCategory.Communications => kind is LanguageOrientation.MemorySafe or LanguageOrientation.Functional,
                _ => kind is LanguageOrientation.Business or LanguageOrientation.ObjectOriented
            };
            double match = Fits(Primary) ? 1 : Secondary is { } other && Fits(other) ? .75 : .4;
            double reliability = Math.Clamp((double)Panel.Reliability / 100, 0, 1);
            double quality = ((double)Panel.Performance * (system || media ? 4 : 1) +
                (double)Panel.EaseOfUse * (system || media || tools ? 1 : 3) +
                (double)Panel.Tooling * (tools ? 5 : 2) + reliability * 100 * (system || media || tools ? 3 : 4)) / 1000;
            double stale = Math.Clamp((Age - 12) / 48d, 0, 1);
            return (35 * match + 50 * quality + 15) * (1 - stale * (.35 + .35 * (1 - reliability)));
        }
    }

    private LanguageFit ReadLanguageFit(string id, int year)
    {
        var plan = LanguageResearch.Supplement.FindPublishedLanguage(id)?.Plan;
        if (plan == null && TechHistoryCatalog.Current.FindLanguage(id) is { } historical) plan = CatalogLanguagePlan(historical);
        plan ??= new LanguageResearchPlan { Primary = LanguageOrientation.System };
        int updated = F11Latest(id).UpdatedMonth ?? TechAvailability.GetLanguageReleaseMonth(id) ?? 0;
        return new(plan.Primary, plan.Secondary, plan.Quality ?? B06LanguageQuality.B06Design(plan, year).Quality, Math.Max(0, GameMonth - updated));
    }

    // lang-os §1.3: an ecosystem score, not the regulatory market share (actual project count).
    // No historical popularity bonus. Use observed readiness signals and the same curve for all languages.
    internal decimal LanguageAdoption(string id, int year)
    {
        if (!TechAvailability.IsLanguageAvailable(id)) return 0m;
        if (AnnualHistory?.Snapshot.Languages != null && string.Equals(id, "ASM", StringComparison.OrdinalIgnoreCase))
            return LanguageAdoptionScore(new(OpeningAssemblyArchitectureCount, 0, 0, 0), 0m);
        if (_rivalPlanningLanguageAdoption == null)
            return LanguageAdoptionScore(ReadLanguageAdoptionInputs(id, year), F11EcosystemSignal(id));
        var key = (id, year);
        if (!_rivalPlanningLanguageAdoption.TryGetValue(key, out var evidence))
        {
            evidence = (ReadLanguageAdoptionInputs(id, year), F11ShowcaseSignal(id));
            _rivalPlanningLanguageAdoption.Add(key, evidence);
        }
        return LanguageAdoptionScore(evidence.Inputs, F11EcosystemSignal(id, evidence.Showcase));
    }

    private readonly record struct LanguageAdoptionInputs(int Support, int Deployed, double Toolchain, decimal Quality);

    private LanguageAdoptionInputs ReadLanguageAdoptionInputs(string id, int year)
    {
        var supplement = LanguageResearch.Supplement;
        string profile = LanguageResearchSupplement.SystemProfile(id);
        int support = TechAvailability.AvailableSystemIds.Count(system =>
            OsProjects.FindProduct(system)?.LatestVersion?.SupportEndedMonth == null &&
            supplement.QueryLanguageSystem(id, system, year, profile) == TechSupportStatus.Supported);
        int deployed = TechAvailability.LanguageDeploymentCount(id);
        var quality = supplement.FindPublishedLanguage(id)?.Plan?.Quality;
        decimal designQuality = quality == null ? 0m :
            (Math.Clamp(quality.Performance, 0m, 100m) + Math.Clamp(quality.EaseOfUse, 0m, 100m) +
            Math.Clamp(quality.Reliability, 0m, 100m) + Math.Clamp(quality.Tooling, 0m, 100m)) / 100m;
        double toolchain = B04SoftwareTools.B04Reputation(supplement.ToolchainTier(id, year) * 25, B04CommercialTools(language: id));
        return new(support, deployed, toolchain, designQuality);
    }

    private static decimal LanguageAdoptionScore(LanguageAdoptionInputs inputs, decimal ecosystem)
    {
        decimal signal = inputs.Support + inputs.Deployed + (decimal)inputs.Toolchain / 25m + inputs.Quality + ecosystem;
        return 100m * signal / (1m + signal);
    }

    private static string LanguageToolName(LanguageToolComponent component) => component switch
    {
        LanguageToolComponent.StandardLibrary => IsaDriverText("标准库", "Standard library", "المكتبة القياسية"),
        LanguageToolComponent.Optimizer => IsaDriverText("优化器", "Optimizer", "أداة التحسين"),
        LanguageToolComponent.Debugger => Loc.Tr("fix.f11.debug_runtime"),
        _ => IsaDriverText("移植后端", "Port backend", "الواجهة الخلفية للنقل")
    };

    private string LanguageResearchName(string id) => TechHistoryCatalog.Current.FindLanguage(id) is { } history
        ? Loc.Tr(history.NameKey) : LanguageResearch.Supplement.FindPublishedLanguage(id)?.Plan?.Name ?? id;

    private string LanguageToolSystemName(string id) => TechHistoryCatalog.Current.FindSystem(id) is { } history
        ? Loc.Tr(history.NameKey) : OsProjects.FindProduct(id)?.Name ?? id;

    private string LanguageResearchTitle(LanguageResearchProject project) => project.Plan?.Name ??
        (project.ToolPlan is { } tool ? $"{LanguageResearchName(project.LanguageId)} · {LanguageToolName(tool.Component)}" +
            (tool.TargetSystemId is { } system ? $" · {LanguageToolSystemName(system)}" :
                tool.TargetInstructionSetId is { } isa ? $" · {isa}" : "") : project.LanguageId);

    private void BuildPlayerLanguageToolchain(Container card, Action<Action> act)
    {
        int year = CalendarYearAt(GameMonth);
        var own = LanguageResearch.Supplement.PublishedLanguages.Where(p => p.CompanyId == ProductResearchCompany).ToArray();
        U05LanguageDesk(card, act);
        if (own.Length == 0) return;
        WorkspaceUi.Heading(card, IsaDriverText("语言工具链", "Language toolchain", "سلسلة أدوات اللغة"),
            IsaDriverText("语言发布后可立项；请在企业研发组合或自动分派中安排团队。",
                "Start projects after publishing a language. Assign a team in the research portfolio or through automatic assignment.",
                "ابدأ المشاريع بعد نشر اللغة. عيّن فريقًا في محفظة البحث أو من خلال التعيين التلقائي."));
        foreach (var language in own)
        {
            string format = IsaDriverText("{0} · 工具链档位 {1}/4 · 采用度 {2:0.0}/100",
                "{0} · Toolchain tier {1}/4 · Adoption {2:0.0}/100", "{0} · مستوى سلسلة الأدوات {1}/4 · التبني {2:0.0}/100");
            card.AddChild(WorkspaceUi.Text(string.Format(format, language.Plan.Name,
                LanguageResearch.Supplement.ToolchainTier(language.LanguageId, year), LanguageAdoption(language.LanguageId, year))));
        }
        var choices = own.SelectMany(p => LanguageToolOptions(ProductResearchCompany, p.LanguageId, year)).ToArray();
        if (choices.Length > 0)
        {
            var line = WorkspaceUi.Actions();
            card.AddChild(line);
            string caption = IsaDriverText("立项研发工具链", "Start toolchain project", "بدء مشروع سلسلة الأدوات");
            var picker = new OptionButton { AccessibilityName = caption, FitToLongestItem = false,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            string workLabel = IsaDriverText("{0:0.##} 人月", "{0:0.##} person-months", "{0:0.##} شهر عمل");
            foreach (var (plan, work) in choices)
                picker.AddItem($"{LanguageResearchName(plan.LanguageId)} · " +
                    (plan.Enhancement ? Loc.TrF("fix.f11.enhancement", LanguageToolName(plan.Component)) : LanguageToolName(plan.Component)) +
                    (plan.TargetSystemId is { } system ? $" · {LanguageToolSystemName(system)}" : "") +
                    $" · {string.Format(workLabel, work)}");
            picker.Select(0);
            line.AddChild(picker);
            line.AddChild(WorkspaceUi.ActionButton(caption, () =>
            {
                if (picker.Selected >= 0 && picker.Selected < choices.Length)
                    act(() => TryStartPlayerLanguageTool(choices[picker.Selected].Plan, out _));
            }));
        }
        foreach (var project in LanguageResearch.Projects.Where(p => p.CompanyId == ProductResearchCompany &&
            p.IsActive && p.ToolPlan is { TargetInstructionSetId: null }))
            card.AddChild(WorkspaceUi.Text(string.Format(IsaDriverText("{0} · {1:0.##}/{2:0.##} 人月",
                "{0} · {1:0.##}/{2:0.##} person-months", "{0} · {1:0.##}/{2:0.##} شهر عمل"),
                LanguageResearchTitle(project), project.CompletedPersonMonths, project.RequiredPersonMonths)));
    }
}
