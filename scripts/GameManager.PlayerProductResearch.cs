using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ResearchPortfolio;

public partial class GameManager
{
    private const string ProductResearchCompany = TechAvailabilityState.PlayerCompanyId;

    private bool CanStartPlayerProductResearch => HasIndustryCampaign && !_closingMonth && !_gameOver && !ModDecisionReadOnly;

    internal bool TryStartPlayerLanguage(LanguageResearchPlan plan, out LanguageResearchProject project)
    {
        project = null;
        if (!B06PreviewPlayerLanguageResearch(plan).Allowed || !LanguageResearch.TryStartLanguage(plan, ProductResearchCompany,
            CalendarYearAt(GameMonth), GameMonth % 12 + 1, out project)) return false;
        RegisterPlayerFundingProject(project.Id, SubsidizedProjectKind.Language, project.RequiredPersonMonths);
        return true;
    }

    public bool TryStartPlayerSystem(OsProjectProposal proposal, out OsDevelopmentProject project)
    {
        project = null;
        if (!CanStartPlayerProductResearch || !TryStartOsProject(ProductResearchCompany, proposal, out project)) return false;
        RegisterPlayerFundingProject(project.Id, SubsidizedProjectKind.OperatingSystem,
            (decimal)project.RequiredPersonYears * 12m, (decimal)project.EstimatedCost);
        return true;
    }

    private IEnumerable<(string Id, string Name)> PlayerProductResearchTargets(string domain)
    {
        if (domain == PortfolioTools)
            foreach (var project in LanguageResearch.Projects.Where(p => p.CompanyId == ProductResearchCompany && p.IsActive))
                yield return (project.Id, LanguageResearchTitle(project));
        if (domain != PortfolioOs) yield break;
        foreach (var project in OsProjects.Projects.Where(p => p.CompanyId == ProductResearchCompany && p.Status == OsProjectStatus.InDevelopment))
            yield return (project.Id, project.Name);
        foreach (var work in OsProjects.FollowUps.Where(p => p.CompanyId == ProductResearchCompany))
            yield return (work.Id, PlayerOsResearchWorkName(work));
    }

    private decimal PlayerResearchWage() => Math.Max(1m, _empMgr.Employees.Where(e => e.Salary > 0)
        .Select(e => (decimal)e.Salary).DefaultIfEmpty(1m).Average());

    private F19CrewQuote F19PortfolioCrew(PortfolioLabor workforce, ResearchClose close, string domain, string id,
        params TalentAbility[] roles)
    {
        if (workforce?.CloseMonth != close.CloseMonth) return F19QuoteProductCrew(id, [], roles, direct: false);
        var employees = _empMgr.Employees.ToDictionary(PortfolioWorker, e => e, StringComparer.Ordinal);
        var leads = workforce.Leads.ToDictionary(l => l.Lead);
        var hours = workforce.Hours.ToDictionary(w => w.Id, w => ResearchNumber(w.NetHours), StringComparer.Ordinal);
        var workers = workforce.Assignments.Where(a => a.DomainId == domain && a.Lead.Kind == "team" && leads.ContainsKey(a.Lead))
            .SelectMany(a => leads[a.Lead].Workers.Select(worker => (Id: worker, Fraction: ResearchNumber(a.TimeShare))))
            .GroupBy(a => a.Id, StringComparer.Ordinal).Where(worker => employees.ContainsKey(worker.Key))
            .Select(worker => (employees[worker.Key], hours.GetValueOrDefault(worker.Key) * worker.Sum(a => a.Fraction) /
                ResearchNumber(ResearchRules.ReferenceHours)));
        var quote = F19QuoteProductCrew(id, workers, roles, direct: false);
        if (quote.Staff == 0 || workforce.Organization.IsDefault) return quote;
        var history = Industry.Portfolio?.Organization;
        var crewWorkers = quote.Crew.Select(member => PortfolioWorker(member.Employee)).ToHashSet(StringComparer.Ordinal);
        var crewHours = workforce.Hours.Where(worker => crewWorkers.Contains(worker.Id))
            .ToDictionary(worker => worker.Id, worker => worker.NetHours, StringComparer.Ordinal);
        var modules = workforce.Assignments.Where(a => a.DomainId == domain && a.Lead.Kind == "team" && leads.ContainsKey(a.Lead))
            .Select(assignment => new LeadUse(assignment.Lead, domain, leads[assignment.Lead].Workers.Where(crewWorkers.Contains)
                .Aggregate(Ratio.Zero, (sum, worker) => sum + crewHours[worker] * assignment.TimeShare), null, true)).ToArray();
        var booked = modules.Aggregate(Ratio.Zero, (sum, module) => sum + module.Hours);
        var planned = close.Domains.Single(row => row.DomainId == domain) with { ResearchHours = booked };
        var loss = ResearchOrganization.Measure(planned, modules, crewHours,
            workforce.Organization.Where(s => s.DomainId == domain && crewWorkers.Contains(s.WorkerId)),
            (history?.Seats ?? []).Where(s => s.DomainId == domain && s.WorkerId.IndexOf('/') < 0),
            history != null, history?.CloseMonth == close.CloseMonth - 1, history?.Debt.GetValueOrDefault(domain) ?? 0);
        // Retain paid attendance and its payroll credit. F19 already applies job skill and internal crew coordination.
        return quote with { Work = quote.Work * (decimal)ResearchOrganization.Number(loss.ProductFactor) };
    }

    private static long PortfolioWorkPayment(decimal cost) => (long)Math.Ceiling(Math.Max(0, cost - .00000001m));

    private bool F19PayPortfolioWork(decimal cost, long budget, out long paid, string title = null)
    {
        paid = PortfolioWorkPayment(cost);
        if (paid <= budget && (paid == 0 || _res.SpendResearchPortfolio(paid, title))) return true;
        paid = 0;
        return false;
    }

    private long F19AdvanceLanguage(LanguageResearchProject project, F19CrewQuote quote, long? budget) =>
        F19AdvanceLanguage(project, quote, budget, out _);

    private long F19AdvanceLanguage(LanguageResearchProject project, F19CrewQuote quote, long? budget, out bool worked)
    {
        worked = false;
        if (quote.Staff == 0 && project.State != LanguageResearchState.AwaitingPublication) return 0;
        string isa = project.ToolPlan?.TargetInstructionSetId;
        quote = IsaResearchCrew(project, quote);
        long paid = 0;
        decimal rate = LanguageResearchNumbers.PersonMonthCost(quote.Wage);
        decimal work = budget.HasValue ? quote.AffordableWork(budget.Value, rate) : quote.Capacity;
        decimal coordination = LanguageResearchNumbers.Coordination(quote.Staff);
        var result = LanguageResearch.AdvanceMonth(project.Id, CalendarYearAt(GameMonth), GameMonth % 12 + 1,
            new() { EffectivePersonMonths = work / coordination, TeamSize = quote.Staff, WeightedMonthlyWage = quote.Wage },
            (company, cost) =>
            {
                decimal incremental = quote.IncrementalCost(cost, rate > 0 ? cost / rate : 0);
                bool accepted = budget.HasValue ? F19PayPortfolioWork(incremental, budget.Value, out paid) :
                    F19PayPortfolioWork(incremental, long.MaxValue, out _, LanguageResearchTitle(project));
                if (!accepted) return false;
                F21RecordResearch(null, project.Id, cost);
                if (project.Plan != null) F21AttributeDevelopment(null, "language/" + project.Id, KernelNextBookMonth, (double)cost);
                return true;
            });
        worked = result.WorkApplied > 0;
        if (worked && isa != null)
            foreach (var member in quote.Crew)
                member.Employee.PracticeIsa(isa, member.Attendance * (double)quote.UsedFraction(result.WorkApplied));
        F19RecordCrewWork(LanguageCrewId(project.Id), quote, result.WorkApplied);
        if (result.Code == LanguageResearchResultCode.Completed)
            F19CompleteResearch(LanguageCrewId(project.Id), LanguageResearchTitle(project), industryAchievement: project.Plan != null);
        return paid;
    }

    private static TalentAbility[] F19PortfolioLanguageRoles(LanguageResearchProject project) =>
        project.ToolPlan != null ? [TalentAbility.Compiler] : [TalentAbility.LanguageDesign, TalentAbility.Compiler];

    private static TalentAbility[] F19PortfolioSystemRoles(OsWorkKind kind) => kind == OsWorkKind.InitialRelease ?
        [TalentAbility.Kernel, TalentAbility.DriverFirmware] : [OsWorkAbility(kind)];

    private ResearchSpecialistForecast PreviewPortfolioSpecialist(PortfolioLabor labor, ResearchClose close, string domain, long budget)
    {
        if (IndustryTech.RoutePortfolioWork.HasValue && TechRoadmap.Route(IndustryTech.ActiveRouteId) is { } route &&
            PortfolioRouteDomain(route) == domain && !HasCurrentResearchPriority(domain)) return null;
        var target = PlayerProductResearchTargets(domain).FirstOrDefault(p => AllowsResearchTarget(domain, p.Id));
        if (target.Id == null) return null;
        if (domain == PortfolioTools)
        {
            var project = LanguageResearch.Projects.First(p => p.Id == target.Id);
            var crew = F19PortfolioCrew(labor, close, domain, LanguageCrewId(target.Id), F19PortfolioLanguageRoles(project));
            crew = IsaResearchCrew(project, crew);
            return Estimate(crew, LanguageResearchNumbers.PersonMonthCost(crew.Wage),
                project.RequiredPersonMonths - project.CompletedPersonMonths);
        }
        var followUp = OsProjects.FollowUps.FirstOrDefault(p => p.Id == target.Id);
        var system = followUp == null ? OsProjects.Projects.First(p => p.Id == target.Id) : null;
        double yearlyCost = followUp?.CostPerPersonYear ?? system.CostPerPersonYear;
        double remaining = followUp != null ? followUp.RequiredPersonYears - followUp.CompletedPersonYears :
            system.RequiredPersonYears - system.CompletedPersonYears;
        var systemCrew = F19PortfolioCrew(labor, close, domain, SystemCrewId(target.Id),
            F19PortfolioSystemRoles(followUp?.Kind ?? OsWorkKind.InitialRelease));
        return Estimate(systemCrew, (decimal)yearlyCost / 12m, (decimal)remaining * 12m);

        ResearchSpecialistForecast Estimate(F19CrewQuote crew, decimal rate, decimal gap)
        {
            gap = Math.Max(0, gap);
            decimal monthly = crew.AffordableWork(budget, rate);
            decimal work = Math.Min(monthly, gap);
            long payment = PortfolioWorkPayment(crew.IncrementalCost(work * rate, work));
            return new(target.Name, monthly, gap, payment);
        }
    }

    private (long Language, long System, IReadOnlySet<string> WorkedDomains) AdvancePlayerProductResearch(
        ResearchClose close, string languageId, string systemWorkId)
    {
        var worked = new HashSet<string>(StringComparer.Ordinal);
        long languagePaid = 0;
        if (languageId != null && LanguageResearch.Projects.FirstOrDefault(p => p.Id == languageId) is { } language)
        {
            var crew = F19PortfolioCrew(ActivePortfolioLabor, close, PortfolioTools, LanguageCrewId(languageId), F19PortfolioLanguageRoles(language));
            if (crew.Staff > 0)
            {
                languagePaid = F19AdvanceLanguage(language, crew, close.Domains.Single(r => r.DomainId == PortfolioTools).PortfolioPaid, out bool advanced);
                if (advanced) worked.Add(PortfolioTools);
            }
            else languageId = null;
        }
        F19CrewQuote systemCrew = null;
        var followUp = systemWorkId == null ? null : OsProjects.FollowUps.FirstOrDefault(work => work.Id == systemWorkId);
        var system = systemWorkId == null || followUp != null ? null : OsProjects.Projects.FirstOrDefault(p => p.Id == systemWorkId);
        double priorYears = followUp?.CompletedPersonYears ?? system?.CompletedPersonYears ?? 0;
        if (systemWorkId != null)
        {
            var workKind = followUp?.Kind ?? OsWorkKind.InitialRelease;
            systemCrew = F19PortfolioCrew(ActivePortfolioLabor, close, PortfolioOs, SystemCrewId(systemWorkId), F19PortfolioSystemRoles(workKind));
            if (systemCrew.Staff == 0) systemWorkId = null;
        }
        long systemPaid = AdvanceAssignedPlayerResearch(languageId, systemWorkId, systemCrew,
            close.Domains.Single(r => r.DomainId == PortfolioOs).PortfolioPaid);
        if (systemWorkId != null && (followUp?.CompletedPersonYears ?? system?.CompletedPersonYears ?? 0) > priorYears)
            worked.Add(PortfolioOs);
        RecordNewPlayerSystems();
        return (languagePaid, systemPaid, worked);
    }

    private void RecordNewPlayerSystems()
    {
        foreach (var product in OsProjects.Products.Where(p => p.CompanyId == ProductResearchCompany && p.LatestVersion.ReleasedMonth == GameMonth))
            TechAvailability.RecordSystemDeployment(ProductResearchCompany, product.Id);
    }

    private TechHistorySystem FindResearchSystem(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (FindAnnualPlatform(id) is { } annual)
        {
            string kind = annual.BareMetal ? "bare_metal" : "os";
            string architecture = annual.Platform == Platform.Console ? "console_system" : annual.BareMetal ? "bare_metal" : "annual_os";
            return new(annual.Id, annual.Name, annual.ReleasedOn.Year, null, kind, architecture, null, null, null, null);
        }
        if (TechHistoryCatalog.Current.FindSystem(id) is { } historical) return historical;
        var product = OsProjects.FindProduct(id);
        return product?.Versions.FirstOrDefault() is not { } first ? null : new(id, product.Name, CalendarYearAt(first.ReleasedMonth), null,
            "custom", product.Architecture.ToString(), null, null, null, null);
    }

    private void BuildPlayerProductResearchDesk(Container parent, Action<Action> act)
    {
        var card = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(card, Loc.UiText("产品研发", "Product research"),
            Loc.UiText("立项后，在企业研发组合中为对应领域分配团队工时和预算。", "After starting a project, assign team time and a budget to its domain in the research portfolio."));
        U02AddGameChannelEntry(card);
        U02Button(card, U02Text("platform"), () => U02ShowDistribution(4));
        var routes = WorkspaceUi.Actions();
        card.AddChild(WorkspaceUi.Text(Loc.UiText("软件与操作系统区域渠道", "Software and operating system channels")));
        card.AddChild(routes);
        foreach (string region in RegionalMarket.Regions.Where(region => region != HomeRegion))
        {
            bool enabled = MarketLifecycle.Channels.Accounts.Any(a => a.OwnerId == "0" && a.Kind == MarketChannelKind.Software &&
                a.RegionId == region && a.Enabled);
            var toggle = new CheckBox { Text = region, ButtonPressed = enabled };
            routes.AddChild(toggle);
            toggle.Toggled += on => act(() => SetMarketChannelStrategy("0", MarketChannelKind.Software, region, on));
        }
        var charge = MarketChannelState.Quote(MarketChannelKind.Software, 1m);
        card.AddChild(WorkspaceUi.Text(string.Format(Loc.UiText("每区入场费 {0:N0}，每月维护费 {1:N0}",
            "Per region: {0:N0} entry fee and {1:N0} monthly fee"), charge.Entry, charge.Monthly)));
        foreach (var project in LanguageResearch.Projects.Where(p => p.CompanyId == ProductResearchCompany && p.Plan != null))
        {
            card.AddChild(WorkspaceUi.Text($"{project.Plan.Name} · {project.CompletedPersonMonths:0.0} / {project.RequiredPersonMonths:0.0} {Loc.UiText("人月", "person-months")}"));
            U05Reduce(card, act, project);
        }
        foreach (var project in OsProjects.Projects.Where(p => p.CompanyId == ProductResearchCompany))
            card.AddChild(WorkspaceUi.Text($"{project.Name} · {project.CompletedPersonYears:0.00} / {project.RequiredPersonYears:0.00} {Loc.UiText("人年", "person-years")}"));

        var language = WorkspaceUi.Actions();
        card.AddChild(language);
        var languageName = new LineEdit { PlaceholderText = Loc.UiText("语言名称", "Language name"), MaxLength = 60 };
        language.AddChild(languageName);
        var orientation = new OptionButton { AccessibilityName = Loc.UiText("语言主取向", "Primary language orientation") };
        string[] orientations = [Loc.UiText("教学", "Teaching"), Loc.UiText("系统级", "Systems"), Loc.UiText("商用", "Business"),
            Loc.UiText("面向对象", "Object-oriented"), Loc.UiText("脚本", "Scripting"), Loc.UiText("函数式", "Functional"), Loc.UiText("内存安全", "Memory safe")];
        foreach (string title in orientations) orientation.AddItem(title);
        language.AddChild(orientation);
        var tier = new OptionButton { AccessibilityName = Loc.UiText("语言规模", "Language scope") };
        tier.AddItem(Loc.UiText("轻量", "Lightweight"));
        tier.AddItem(Loc.UiText("标准", "Standard"));
        tier.AddItem(Loc.UiText("完整", "Complete"));
        language.AddChild(tier);
        var candidates = TechHistoryCatalog.Current.Languages
            .Where(l => l.PersonYears > 0 && !TechAvailability.IsLanguageAvailable(l.Id) &&
                CanDevelopCatalogLanguage(ProductResearchCompany, l.Id))
            .Select(l => CatalogLanguagePlan(l)).OrderBy(p => p.Name).ToArray();
        var design = new OptionButton { Name = "LanguageDesign", AccessibilityName = languageName.PlaceholderText };
        design.AddItem(languageName.PlaceholderText);
        foreach (var candidate in candidates) design.AddItem(candidate.Name);
        language.AddChild(design);
        language.MoveChild(design, 0);
        var secondary = new OptionButton { Name = "LanguageSecondary" };
        secondary.AddItem(Loc.UiText("无次取向", "No secondary focus"));
        foreach (string title in orientations) secondary.AddItem(title);
        language.AddChild(secondary);
        var initial = new OptionButton { Name = "LanguageFirstSystem" };
        initial.AddItem(Loc.UiText("稍后移植到系统", "Port to a system later"));
        var ownTargets = TechAvailability.AvailableSystemIds.Where(id => TechAvailability.GetSystemPublisher(id) == ProductResearchCompany)
            .OrderBy(LanguageToolSystemName).ToArray();
        foreach (var id in ownTargets) initial.AddItem(LanguageToolSystemName(id));
        language.AddChild(initial);
        card.AddChild(WorkspaceUi.Text(Loc.UiText("设计目标（0–100） · 低于取向基础值时采用基础值，提高目标会增加工期和成本。", "Design targets (0–100). The focus sets a minimum. Higher targets increase time and cost.")));
        var axes = WorkspaceUi.Actions(); card.AddChild(axes);
        SpinBox Axis(string key)
        {
            var group = new HBoxContainer(); axes.AddChild(group);
            group.AddChild(new Label { Text = key, VerticalAlignment = VerticalAlignment.Center });
            var axis = new SpinBox { MaxValue = 100, Step = 1, AccessibilityName = key };
            group.AddChild(axis); return axis;
        }
        var performance = Axis(Loc.Tr("world_dir.fact.performance"));
        var ease = Axis(Loc.Tr("world_dir.fact.ease_of_use"));
        var reliability = Axis(Loc.Tr("server.reliability"));
        var tooling = Axis(Loc.Tr("workui.dev.tools"));
        var preview = WorkspaceUi.Text("");
        card.AddChild(preview);
        LanguageResearchPlan DesignPlan()
        {
            var plan = design.Selected > 0 ? candidates[design.Selected - 1] : new LanguageResearchPlan {
                Name = languageName.Text.Trim(), Primary = (LanguageOrientation)orientation.Selected };
            return plan with { Tier = (LanguageResearchTier)tier.Selected,
                Secondary = secondary.Selected > 0 ? (LanguageOrientation)(secondary.Selected - 1) : null,
                InitialSystemId = initial.Selected > 0 ? ownTargets[initial.Selected - 1] : null,
                Quality = new((decimal)performance.Value, (decimal)ease.Value, (decimal)reliability.Value, (decimal)tooling.Value) };
        }
        var startLanguage = WorkspaceUi.ActionButton(Loc.UiText("立项研发语言", "Start language project"), () => act(() =>
            B06TryStartPlayerLanguageResearch(DesignPlan(), out _)));
        language.AddChild(startLanguage);
        void RefreshLanguage()
        {
            var plan = DesignPlan();
            secondary.SetItemDisabled((int)plan.Primary + 1, true);
            for (int i = 0; i < orientations.Length; i++) secondary.SetItemDisabled(i + 1, i == (int)plan.Primary);
            if (plan.Primary == plan.Secondary) { secondary.Select(0); plan = DesignPlan(); }
            var quote = B06PreviewPlayerLanguageResearch(plan);
            startLanguage.Disabled = !quote.Allowed;
            preview.Text = string.IsNullOrWhiteSpace(plan.Name) ? "" : quote.DisabledReason ??
                $"{Loc.Tr("world_dir.fact.performance")} {quote.Quality.Performance:N1} · {Loc.Tr("world_dir.fact.ease_of_use")} {quote.Quality.EaseOfUse:N1} · " +
                $"{Loc.Tr("server.reliability")} {quote.Quality.Reliability:N1} · {Loc.Tr("workui.dev.tools")} {quote.Quality.Tooling:N1} · ≈ {quote.Estimate.CalendarMonths:N1} {Loc.Tr("ui.month_unit")} · ≈ ¥{quote.Estimate.Cost:N0}";
        }
        design.ItemSelected += index => {
            languageName.Visible = orientation.Visible = index == 0;
            RefreshLanguage();
        };
        languageName.TextChanged += _ => RefreshLanguage();
        orientation.ItemSelected += _ => RefreshLanguage();
        tier.ItemSelected += _ => RefreshLanguage();
        secondary.ItemSelected += _ => RefreshLanguage();
        initial.ItemSelected += _ => RefreshLanguage();
        foreach (var axis in new[] { performance, ease, reliability, tooling }) axis.ValueChanged += _ => RefreshLanguage();
        RefreshLanguage();
        BuildPlayerLanguageToolchain(card, act);

        var devices = Hardware.Products.Where(p => !p.Retired)
            .Select(p => (Target: OsTargetFromBlueprint(RivalHardwareId(p), p.Blueprint), p.Name))
            .Concat(MarketRivals.Firms.Where(IndependentRival).SelectMany(f => f.ShippedModels.Keys.Order()
                .Select(q => (OsTargetFromBlueprint(RivalMarketModelId(f.Name, q), RivalModelBlueprint(f, q)), f.Name))))
            .Where(p => p.Item1 != null).ToArray();
        BuildOsLaunchDesk(card, act, devices);
        BuildPlayerOsLifecycle(card, act, devices.Select(device => (device.Item1, device.Item2)).ToArray());
        BuildIsaAndDriverResearch(card, act);
    }
}
