#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

// Construct one portfolio per career, and use it for both player and AI projects.
public sealed class LanguageResearchPortfolio
{
    private readonly TechHistoryCatalog _history;
    private readonly Func<string, string, bool> _publishLanguage;
    private readonly Func<string, bool> _languageAvailable;
    private readonly Func<string, string?> _languagePublisher;
    private readonly Func<string, bool> _systemAvailable;
    private readonly Func<string, string, bool> _mayBuildTool;
    private readonly Func<string, string?> _systemOwner;
    private readonly Func<string, string, bool> _mayDevelopLanguage;
    private readonly Func<string, Guid> _newProjectGuid;
    private Dictionary<string, LanguageResearchProject> _projects = new(StringComparer.Ordinal);

    public LanguageResearchPortfolio(TechHistoryCatalog history, Func<string, string, bool> publishLanguage,
        Func<string, bool> languageAvailable, Func<string, bool> systemAvailable,
        Func<string, string, bool> mayBuildTool, Func<string, string?> systemOwner,
        Func<string, TechHistorySystem?>? findSystem = null, Func<string, string?>? languagePublisher = null,
        Func<string, string, bool>? mayDevelopLanguage = null, Func<string, string, bool>? hasOpeningCompatibility = null,
        Func<string, Guid>? newProjectGuid = null, Func<string, string, int, string, TechSupportStatus>? openingRoute = null)
    {
        _newProjectGuid = newProjectGuid ?? (static _ => Guid.NewGuid());
        _history = history;
        _publishLanguage = publishLanguage;
        _languageAvailable = languageAvailable;
        _languagePublisher = languagePublisher ?? (_ => null);
        _systemAvailable = systemAvailable;
        _mayBuildTool = mayBuildTool;
        _systemOwner = systemOwner;
        _mayDevelopLanguage = mayDevelopLanguage ?? ((_, _) => false);
        Supplement = new(history, () => _projects.Values, findSystem, hasOpeningCompatibility, openingRoute);
    }

    public LanguageResearchSupplement Supplement { get; }
    public IReadOnlyList<LanguageResearchProject> Projects => _projects.Values.ToArray();

    internal bool ImportCompletedLanguage(LanguageResearchProject project)
    {
        if (_projects.ContainsKey(project.Id)) return false;
        if (project.Plan != null && _projects.Values.Any(existing => existing.Plan != null &&
            existing.State != LanguageResearchState.Aborted && existing.LanguageId == project.LanguageId)) return false;
        return _projects.TryAdd(project.Id, project);
    }

    internal bool TryQuoteLanguage(LanguageResearchPlan plan, string companyId, int year, int month,
        out LanguageResearchQuality? quality, out decimal work)
    {
        quality = null;
        work = 0m;
        if (!B06LanguageQuality.B06ValidPlan(plan) || !ValidStart(companyId, year, month)) return false;
        if (plan.InitialSystemId is { } systemId &&
            (!IsLaunchedSystem(systemId, year) || _systemOwner(systemId) != companyId)) return false;
        var design = B06LanguageQuality.B06Design(plan, year);
        work = design.Work;
        if (plan.HistoricalLanguageId is { } named)
        {
            if (_history.FindLanguage(named) is not { PersonYears: > 0m } entry || entry.Id != named ||
                _languageAvailable(named) || !_mayDevelopLanguage(companyId, named) ||
                _projects.Values.Any(existing => existing.LanguageId == named && existing.IsActive)) return false;
            // Catalogue person-years calibrate the first release's baseline effort, not its date or quality ceiling.
            decimal baseline = LanguageResearchNumbers.PersonYears(LanguageResearchTier.Lightweight, plan.Primary, null, year);
            work *= entry.PersonYears.Value / baseline;
        }
        quality = design.Quality;
        return true;
    }

    public bool TryStartLanguage(LanguageResearchPlan plan, string companyId, int year, int month,
        out LanguageResearchProject? project)
    {
        project = null;
        if (!TryQuoteLanguage(plan, companyId, year, month, out var quality, out decimal work)) return false;
        string id = NewId("CUSTOM_LANG_");
        project = Start(id, plan.HistoricalLanguageId ?? id, companyId, year, month, work) with
        {
            Plan = plan with { Name = plan.Name.Trim(), Quality = quality,
                InitialSystemId = plan.InitialSystemId == null ? null : Supplement.FindSystem(plan.InitialSystemId)!.Id }
        };
        _projects.Add(id, project);
        return true;
    }


    public bool TryStartTool(LanguageToolResearchPlan plan, string companyId, int year, int month,
        out LanguageResearchProject? project)
    {
        project = null;
        if (!TryQuoteTool(plan, companyId, year, month, out var quotedPlan, out var work)) return false;
        string id = NewId("LANG_TOOL_");
        project = Start(id, quotedPlan.LanguageId, companyId, year, month, work) with { ToolPlan = quotedPlan };
        _projects.Add(id, project);
        return true;
    }

    internal bool TryQuoteTool(LanguageToolResearchPlan plan, string companyId, int year, int month,
        out LanguageToolResearchPlan quotedPlan, out decimal work)
    {
        quotedPlan = plan;
        work = 0m;
        if (plan == null || !ValidStart(companyId, year, month) || string.IsNullOrWhiteSpace(plan.LanguageId) ||
            !Enum.IsDefined(plan.Component) || !_languageAvailable(plan.LanguageId) || !_mayBuildTool(companyId, plan.LanguageId))
            return false;

        plan = plan with { LanguageId = _history.FindLanguage(plan.LanguageId)?.Id ?? plan.LanguageId };
        bool firstPartyFirstBackend = false;
        if (plan.Component == LanguageToolComponent.PortBackend)
        {
            if (plan.TargetSystemId is not { } target || !IsLaunchedSystem(target, year) || !Enum.IsDefined(plan.Difference) ||
                Supplement.QueryLanguageSystem(plan.LanguageId, target, year, LanguageResearchSupplement.SystemProfile(plan.LanguageId)) == TechSupportStatus.Supported) return false;

            target = Supplement.FindSystem(target)!.Id;
            plan = plan with { TargetSystemId = target };
            var language = Supplement.FindPublishedLanguage(plan.LanguageId);
            firstPartyFirstBackend = language?.CompanyId == companyId && _systemOwner(target) == companyId &&
                language.Plan!.InitialSystemId == null &&
                !_projects.Values.Any(existing => existing.LanguageId == plan.LanguageId &&
                    existing.Component == LanguageToolComponent.PortBackend && existing.ToolPlan?.TargetInstructionSetId == null &&
                    existing.State != LanguageResearchState.Aborted);
        }
        else if (plan.TargetSystemId != null)
        {
            return false;
        }

        bool enhancement = plan.Component != LanguageToolComponent.PortBackend && Supplement.HasCompletedTool(plan.LanguageId, plan.Component);
        if (enhancement && _languagePublisher(plan.LanguageId) != companyId) return false;
        if (plan.TargetInstructionSetId != null || plan.IsaComponent != null || plan.RequiredExtensions != IsaExtension.None ||
            _projects.Values.Any(existing => !existing.OpeningThirdPartyLibrary && existing.State != LanguageResearchState.Aborted &&
            existing.LanguageId == plan.LanguageId && existing.Component == plan.Component &&
            existing.ToolPlan!.TargetSystemId == plan.TargetSystemId &&
            (!enhancement || existing.IsActive || existing.ToolPlan.Enhancement))) return false;
        plan = plan with { Enhancement = enhancement };

        decimal? firstVersion = Supplement.FindFirstVersionPersonYears(plan.LanguageId);
        if (firstVersion is not > 0m) return false;
        quotedPlan = plan;
        work = LanguageResearchNumbers.ToolPersonYears(firstVersion.Value, plan.Component, plan.Difference, firstPartyFirstBackend);
        if (enhancement) work *= FixF11Balance.Current.ToolEnhancementCost;
        return true;
    }

    internal bool TryStartIsaBackend(string languageId, string instructionSetId, decimal difference, string companyId,
        int year, int month, out LanguageResearchProject? project) => TryStartIsaTool(languageId, instructionSetId,
            null, IsaExtension.None, difference, companyId, year, month, out project);

    internal bool TryQuoteIsaTool(string languageId, string isa, IsaToolComponent? component, IsaExtension extensions,
        decimal difference, string companyId, int year, int month, out decimal years)
    {
        years = 0m;
        if (!ValidStart(companyId, year, month) || string.IsNullOrWhiteSpace(languageId) || string.IsNullOrWhiteSpace(isa) ||
            difference is < 0m or > 1m || !_languageAvailable(languageId) || !_mayBuildTool(companyId, languageId) ||
            !TechIsaRules.ValidExtensions(extensions) || (component == IsaToolComponent.ExtensionBackend) != (extensions != IsaExtension.None) ||
            (component is { } specified && !Enum.IsDefined(specified)) ||
            (component == null && languageId == "ASM") ||
            (component is IsaToolComponent.Documentation or IsaToolComponent.Assembler or IsaToolComponent.Debugger && languageId != "ASM") ||
            _projects.Values.Any(existing => existing.State != LanguageResearchState.Aborted &&
                existing.LanguageId == languageId && existing.ToolPlan?.TargetInstructionSetId == isa &&
                existing.ToolPlan.IsaComponent == component && existing.ToolPlan.RequiredExtensions == extensions)) return false;
        decimal assembler = _history.NewTargetAssembler.MinPersonYears +
            (_history.NewTargetAssembler.MaxPersonYears - _history.NewTargetAssembler.MinPersonYears) * difference;
        decimal basis = languageId == "ASM" ? assembler : Supplement.FindFirstVersionPersonYears(languageId) ?? 0m;
        years = component switch
        {
            IsaToolComponent.Documentation => assembler * .4m,
            IsaToolComponent.Assembler => assembler,
            IsaToolComponent.Debugger => assembler * .75m,
            IsaToolComponent.ExtensionBackend => basis * (.02m + .03m * TechIsaRules.ExtensionCount(extensions)),
            _ => basis * (.05m + .25m * difference)
        };
        return years > 0m;
    }

    internal bool TryStartIsaTool(string languageId, string instructionSetId, IsaToolComponent? component,
        IsaExtension extensions, decimal difference, string companyId, int year, int month, out LanguageResearchProject? project)
    {
        project = null;
        if (!TryQuoteIsaTool(languageId, instructionSetId, component, extensions, difference, companyId, year, month, out decimal work))
            return false;
        string id = NewId("LANG_TOOL_");
        project = Start(id, languageId, companyId, year, month, work) with
        {
            ToolPlan = new() { Component = LanguageToolComponent.PortBackend, LanguageId = languageId,
                TargetInstructionSetId = instructionSetId, IsaComponent = component, RequiredExtensions = extensions }
        };
        _projects.Add(id, project);
        return true;
    }

    public bool TryReduceTier(string projectId, string companyId, LanguageResearchTier tier)
    {
        if (!_projects.TryGetValue(projectId, out var project) || project.CompanyId != companyId || !project.IsActive ||
            project.State == LanguageResearchState.AwaitingPublication || project.Plan is not { HistoricalLanguageId: null } plan ||
            !Enum.IsDefined(tier) || tier >= plan.Tier) return false;

        decimal work = B06LanguageQuality.B06ValidPlan(plan)
            ? B06LanguageQuality.B06Design(plan with { Tier = tier }, project.RaisedYear).Work
            : LanguageResearchNumbers.PersonYears(tier, plan.Primary, plan.Secondary, project.RaisedYear);
        _projects[projectId] = project with { Plan = plan with { Tier = tier }, RequiredPersonMonths = LanguageResearchNumbers.PersonMonths(work) };
        return true;
    }

    public bool TryAbort(string projectId, string companyId)
    {
        if (!_projects.TryGetValue(projectId, out var project) || project.CompanyId != companyId || !project.IsActive) return false;
        _projects[projectId] = project with { State = LanguageResearchState.Aborted };
        return true;
    }

    // Call synchronously on the simulation thread. The spend callback must post the whole amount or post nothing.
    public LanguageResearchResult AdvanceMonth(string projectId, int year, int month, LanguageResearchMonth input,
        Func<string, decimal, bool> trySpend)
    {
        if (!_projects.TryGetValue(projectId, out var project) || !project.IsActive)
            return new(LanguageResearchResultCode.NoChange, project);
        if (year < 1960 || month is < 1 or > 12 || input == null || trySpend == null || input.TeamSize < 0 ||
            input.WeightedMonthlyWage < 0m || input.EffectivePersonMonths < 0m || input.HandoverPersonMonths < 0m)
            return new(LanguageResearchResultCode.InvalidInput, project);

        long settlement = MonthKey(year, month);
        if (settlement < MonthKey(project.RaisedYear, project.RaisedMonth) || settlement <= project.LastSettledMonth)
            return new(LanguageResearchResultCode.NoChange, project);

        project = project with { LastSettledMonth = settlement };
        if (input.CompanyClosed)
            return Store(project with { State = LanguageResearchState.Aborted }, LanguageResearchResultCode.CompanyClosed);

        if (project.Plan?.HistoricalLanguageId is { } named && !_mayDevelopLanguage(project.CompanyId, named))
            return Store(project with { State = LanguageResearchState.Stalled }, LanguageResearchResultCode.ToolAuthorizationRequired);
        if (project.ToolPlan != null && !_mayBuildTool(project.CompanyId, project.LanguageId))
            return Store(project with { State = LanguageResearchState.Stalled }, LanguageResearchResultCode.ToolAuthorizationRequired);
        if (project.CompletedPersonMonths >= project.RequiredPersonMonths)
            return Complete(project, year, month, 0m, 0m);
        if (input.TeamSize == 0)
            return Store(project with { State = LanguageResearchState.Stalled }, LanguageResearchResultCode.NoTeam);

        decimal work = LanguageResearchNumbers.MonthlyWork(input, project.RequiredPersonMonths - project.CompletedPersonMonths);
        if (work <= 0m)
            return Store(project with { State = LanguageResearchState.Stalled }, LanguageResearchResultCode.NoProgress);

        decimal charge = work * LanguageResearchNumbers.PersonMonthCost(input.WeightedMonthlyWage);
        if (charge > 0m && !trySpend(project.CompanyId, charge))
            return Store(project with { State = LanguageResearchState.Stalled }, LanguageResearchResultCode.InsufficientFunds);

        project = project with { CompletedPersonMonths = project.CompletedPersonMonths + work, Spent = project.Spent + charge };
        if (project.CompletedPersonMonths >= project.RequiredPersonMonths)
            return Complete(project, year, month, work, charge);
        return Store(project with { State = LanguageResearchState.Developing }, LanguageResearchResultCode.Progressed, work, charge);
    }

    private LanguageResearchResult Complete(LanguageResearchProject project, int year, int month, decimal work, decimal charge)
    {
        if (project.Plan != null)
        {
            project = project with { State = LanguageResearchState.AwaitingPublication };
            _projects[project.Id] = project;
            if (!_publishLanguage(project.CompanyId, project.LanguageId) && _languagePublisher(project.LanguageId) != project.CompanyId)
                return new(LanguageResearchResultCode.PublicationPending, project, work, charge);
        }
        return Store(project with { State = LanguageResearchState.Completed, CompletedYear = year, CompletedMonth = month },
            LanguageResearchResultCode.Completed, work, charge);
    }

    private LanguageResearchResult Store(LanguageResearchProject project, LanguageResearchResultCode code,
        decimal work = 0m, decimal charge = 0m)
    {
        _projects[project.Id] = project;
        return new(code, project, work, charge);
    }

    private bool IsLaunchedSystem(string id, int year) => !string.IsNullOrWhiteSpace(id) &&
        Supplement.FindSystem(id) is { } && _systemAvailable(id);

    private static bool ValidStart(string companyId, int year, int month) =>
        !string.IsNullOrWhiteSpace(companyId) && companyId.AsSpan().Trim().Length == companyId.Length &&
        year >= 1960 && month is >= 1 and <= 12;

    private string NewId(string prefix)
    {
        string id;
        do { id = prefix + _newProjectGuid(prefix).ToString("N").ToUpperInvariant(); }
        while (_projects.ContainsKey(id) || _history.FindLanguage(id) != null);
        return id;
    }

    private static LanguageResearchProject Start(string id, string languageId, string companyId, int year, int month, decimal work) =>
        new() { Id = id, CompanyId = companyId, LanguageId = languageId, RaisedYear = year, RaisedMonth = month,
            RequiredPersonMonths = LanguageResearchNumbers.PersonMonths(work), State = LanguageResearchState.Developing };

    private static long MonthKey(int year, int month) => year * 12L + month;

    public string SaveJson() => JsonSerializer.Serialize(Projects);

    public void LoadJson(string json) => _projects = ReadProjects(json, _history);

    internal static void ValidateSave(string json) => ReadProjects(json, TechHistoryCatalog.Current);

    private static Dictionary<string, LanguageResearchProject> ReadProjects(string json, TechHistoryCatalog history)
    {
        var rows = JsonSerializer.Deserialize<LanguageResearchProject[]>(json) ?? throw new JsonException("Missing language research data.");
        var loaded = new Dictionary<string, LanguageResearchProject>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row == null || string.IsNullOrWhiteSpace(row.Id) || string.IsNullOrWhiteSpace(row.LanguageId) ||
                !ValidStart(row.CompanyId, row.RaisedYear, row.RaisedMonth) || (row.Plan == null) == (row.ToolPlan == null) ||
                row.RequiredPersonMonths <= 0m || row.CompletedPersonMonths < 0m || row.Spent < 0m || !Enum.IsDefined(row.State) ||
                row.OpeningEcosystem && (row.State != LanguageResearchState.Completed || row.LanguageId == "ASM" ||
                    row.CompletedYear < 1 || row.CompletedMonth is < 1 or > 12 || row.CompletedPersonMonths != row.RequiredPersonMonths) ||
                row.OpeningThirdPartyLibrary && (!row.OpeningEcosystem || row.ToolPlan is not
                    { Component: LanguageToolComponent.StandardLibrary, Enhancement: false, TargetInstructionSetId: null, TargetSystemId: null }) ||
                (row.Plan != null && (row.Plan.HistoricalLanguageId is { } named
                    ? named != row.LanguageId || history.FindLanguage(named)?.PersonYears is not > 0m
                    : row.Id != row.LanguageId || history.FindLanguage(row.LanguageId) != null)) ||
                (row.ToolPlan is { } tool && (row.LanguageId != tool.LanguageId || !Enum.IsDefined(tool.Component) ||
                    !TechIsaRules.ValidExtensions(tool.RequiredExtensions) ||
                    (tool.RequiredExtensions != IsaExtension.None) != (tool.IsaComponent == IsaToolComponent.ExtensionBackend) ||
                    (tool.IsaComponent is { } part && !Enum.IsDefined(part)) ||
                    (tool.TargetInstructionSetId != null || tool.IsaComponent != null) &&
                        (string.IsNullOrWhiteSpace(tool.TargetInstructionSetId) || tool.TargetSystemId != null ||
                            tool.Component != LanguageToolComponent.PortBackend || tool.Enhancement))) || !loaded.TryAdd(row.Id, row))
                throw new JsonException("Invalid language research project.");
        }
        if (loaded.Values.Where(row => row.Plan?.HistoricalLanguageId != null && row.State != LanguageResearchState.Aborted)
            .GroupBy(row => row.LanguageId, StringComparer.Ordinal).Any(group => group.Count() > 1))
            throw new JsonException("Duplicate named language research project.");
        return loaded;
    }
}
