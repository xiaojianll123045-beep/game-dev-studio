using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record FixF10SoftwareRouteQuote(string BlockReason, AdaptationEstimate Estimate, int Materials,
    SoftwareSystemSupport[] Systems, SoftwareIndependentPort[] Ports)
{
    internal IReadOnlyDictionary<string, string> TargetLanguages { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
    internal decimal TechnologyCost { get; init; }
}

public partial class GameManager
{
    internal Dictionary<string, string> SoftwareDevelopmentCoverage(SoftwareLinePlan line, IEnumerable<SoftwareSystemSupport> targets, string company = null)
    {
        company ??= ProductResearchCompany;
        var versions = targets.Where(target => target != null && !string.IsNullOrWhiteSpace(target.SystemId))
            .DistinctBy(target => target.SystemId).ToDictionary(target => target.SystemId, StringComparer.Ordinal);
        if (line == null || versions.Count == 0) return new(StringComparer.Ordinal);
        var matrix = new WizardTechnology(this, company, previewDeployment: false).VersionedSoftwareMatrix(line.EngineId, versions.Values);
        return AssignSoftwareDevelopment(line, matrix, versions, company);
    }

    private Dictionary<string, string> AssignSoftwareDevelopment(SoftwareLinePlan line, IAdaptationMatrix matrix,
        IReadOnlyDictionary<string, SoftwareSystemSupport> targets, string company, AIStudio vendor = null)
    {
        var eligible = targets.Values.Where(target => SoftwareDevelopmentVersionKnown(target) &&
            FixF10OsPermission(target) >= line.RequiredSystemPermission &&
            (vendor == null ? HasSoftwarePlatformSdk(company, target) && B05SoftwareSystemReady(company, target.SystemId) :
                F05SoftwarePortSdkAvailable(vendor, target))).ToDictionary(target => target.SystemId, StringComparer.Ordinal);
        var market = new Lazy<TechMarketSnapshot>(() => TechMarket.Capture(this));
        return TechCoverage.Assign(line.LanguageId, line.ReserveLanguageIds, eligible.Keys, (language, system) =>
            IsLanguageTargetLicensed(company, language, system) && (vendor != null || F11LanguageEntitled(company, language)) &&
            ProjectAdaptationRules.Classify(matrix, language, line.EngineVersionId ?? line.EngineId, system).CanSelect,
            system => market.Value.SystemUnits(system));
    }

    private bool SoftwareDevelopmentVersionKnown(SoftwareSystemSupport target) => target.MajorVersion >= 0 &&
        (OsProjects.FindProduct(target.SystemId) is { } product ? product.FindVersion(target.MajorVersion) != null :
            target.MajorVersion == (FindAnnualPlatform(target.SystemId)?.Major ?? 1));

    private SoftwareSystemSupport SignSoftwareDevelopment(SoftwareSystemSupport target, string language, string company) =>
        target with
        {
            DevelopmentLanguageId = language, DevelopmentLanguageMajor = F11CompanyMajor(company, language),
            DevelopmentInstructionSets = new WizardTechnology(this, company, previewDeployment: false)
                .InstructionSetsFor(target.SystemId, target.MajorVersion).ToArray()
        };

    private bool SoftwareDevelopmentEntitled(SoftwareLinePlan line, IEnumerable<SoftwareSystemSupport> targets, string company = null) =>
        line == null || targets.Select(target => SoftwareProductLine.DevelopmentLanguage(line, target)).Distinct(StringComparer.Ordinal)
            .All(language => F11ExistingProjectEntitled(company ?? ProductResearchCompany, language));

    private double SoftwareDevelopmentTraining(SoftwareLinePlan line, IEnumerable<SoftwareSystemSupport> targets) =>
        line == null ? 1 : targets.Select(target => SoftwareProductLine.DevelopmentLanguage(line, target)).Distinct(StringComparer.Ordinal)
            .Select(language => B06LanguageTraining(ProductResearchCompany, language, GameMonth)).DefaultIfEmpty(1).Average();

    internal FixF10SoftwareRouteQuote PreviewSoftwareLaunchRoutes(SoftwareProject plan,
        IReadOnlyList<SoftwareAdaptationTarget> routes)
    {
        if (plan?.ProductLine == null || routes == null) return new(Loc.Tr("software.line.route_required"), null, 0, [], []);
        if (!SoftwareCategoryReady((SoftwareCategory)plan.Genre)) return new(Loc.Tr("software.line.category_unavailable"), null, 0, [], []);
        if (SoftwareProductLine.ValidatePlan(plan, SoftwareYear) is { } reason && reason != "software.line.route_required")
            return new(Loc.Tr(reason), null, 0, [], []);
        var quote = QuoteF10SoftwareRoutes(plan, routes, SoftwareAdaptationSize(plan));
        if (quote.BlockReason != null) return quote;
        var purchase = B05QuoteSoftwareTechnology(plan.ProductLine, SoftwareDeliveryStaff().Count(), quote.Systems.Concat(quote.Ports.Select(port => port.System)));
        return quote with { BlockReason = purchase.BlockReason ?? (F11CanPay(ProductResearchCompany, purchase.Cost) ? null : Loc.Tr("fix.f10.funds")),
            TechnologyCost = purchase.Cost };
    }

    internal bool TryStartSoftwareLaunchRoutes(SoftwareProject plan, IReadOnlyList<SoftwareAdaptationTarget> routes) =>
        plan?.ProductLine != null && routes != null && TryStartSoftwareProduct(plan, routes, SoftwareAdaptationSize(plan));

    private FixF10SoftwareRouteQuote QuoteF10SoftwareRoutes(SoftwareProject plan,
        IReadOnlyList<SoftwareAdaptationTarget> routes, AdaptationProjectSize size)
    {
        FixF10SoftwareRouteQuote Block(string key) => new(Loc.Tr(key), null, 0, [], []);
        if (plan?.ProductLine is not { } line || routes == null ||
            string.IsNullOrWhiteSpace(line.LanguageId)) return Block("software.line.route_required");
        var selected = routes.Where(r => r?.Target.Selected == true).ToArray();
        if (!SoftwareProductLine.ValidDevelopmentChoices(line) || selected.Count(r => r.Target.IsMain) != 1 ||
            selected.Any(r => string.IsNullOrWhiteSpace(r.Target.SystemId) || r.Target.IndependentTeamSize < 0 ||
                r.Target.IsMain && r.Target.IndependentTeamSize != 0) ||
            selected.Select(r => r.Target.SystemId).Distinct(StringComparer.Ordinal).Count() != selected.Length)
            return Block("software.line.route_required");
        var versions = selected.ToDictionary(r => r.Target.SystemId, r => new SoftwareSystemSupport(r.Target.SystemId, r.MajorVersion), StringComparer.Ordinal);
        var matrix = new WizardTechnology(this).VersionedSoftwareMatrix(line.EngineId, versions.Values);
        foreach (var row in selected)
        {
            var system = new SoftwareSystemSupport(row.Target.SystemId, row.MajorVersion);
            if (!SoftwareDevelopmentVersionKnown(system))
                return Block("fix.f10.technology");
            if (!HasSoftwarePlatformSdk(PlayerTechCompany, system)) return Block(SdkRequired);
            if (!B05SoftwareSystemReady(ProductResearchCompany, system.SystemId)) return Block("r2.b05.system_deployment");
            if (SoftwareProductLine.PermissionBlockKey(plan, row with { OpenPermission = FixF10OsPermission(system) }) is { } reason)
                return new(U04PermissionReason(system, line.RequiredSystemPermission), null, 0, [], []);
        }
        long requestedStaff = selected.Sum(row => (long)row.Target.IndependentTeamSize);
        if (requestedStaff > 0 && requestedStaff >= SoftwareLeadRoster().Count(e => SideReserved(SidePersonId(e)) == 0))
            return Block("fix.f10.port_staff");
        var choices = selected.Select(row => new AdaptationSelection(row.Target.SystemId, true, row.Target.IndependentTeamSize,
            row.Target.IsMain)).ToArray();
        var languages = AssignSoftwareDevelopment(line, matrix, versions, ProductResearchCompany);
        if (languages.Count != selected.Length) return Block("fix.f10.technology") with { TargetLanguages = languages };
        var portability = ProjectAdaptationRules.Portability(this, ProductResearchCompany,
            versions.ToDictionary(pair => pair.Key, pair => pair.Value.MajorVersion, StringComparer.Ordinal));
        if (!ProjectAdaptationRules.TryEvaluateSubmission(matrix, line.LanguageId, line.EngineVersionId ?? line.EngineId,
            choices, SoftwareAdaptationModules(plan, size), out var estimate, out var reasons, languages, portability))
            return Block(reasons[0]) with { TargetLanguages = languages };
        SoftwareSystemSupport Sign(string system) => SignSoftwareDevelopment(versions[system], languages[system], ProductResearchCompany);
        var serial = estimate.Targets.Where(t => t.Included && t.IndependentMonths == 0).OrderByDescending(t => t.IsMain)
            .Select(t => Sign(t.SystemId)).ToArray();
        var freeStaff = new Queue<Employee>(requestedStaff == 0 ? [] : SoftwareLeadRoster().Where(e => SideReserved(SidePersonId(e)) == 0)
            .OrderBy(e => e.IsFounder).ThenBy(e => e.Id).Take((int)requestedStaff));
        var ports = new List<SoftwareIndependentPort>();
        foreach (var target in estimate.Targets.Where(t => t.Included && t.IndependentMonths > 0))
        {
            var port = new SoftwareIndependentPort(Sign(target.SystemId), target.PersonMonths)
            {
                ImplementationSystemIds = target.ImplementationSystemIds.ToArray(),
                WaitsForMainProject = target.ImplementationSystemIds.Any(id => serial.Any(system => system.SystemId == id))
            };
            int count = selected.First(row => row.Target.SystemId == target.SystemId).Target.IndependentTeamSize;
            for (int i = 0; i < count; i++) port.Workers.Add(SidePersonId(freeStaff.Dequeue()));
            ports.Add(port);
        }
        return new(null, estimate, 0, serial, ports.ToArray()) { TargetLanguages = languages };
    }

    private static AdaptationProjectSize SoftwareAdaptationModules(SoftwareProject plan, AdaptationProjectSize size) => size with
    {
        ProductKind = AdaptationProductKind.Software,
        Modules = (plan.Genre == (int)SoftwareCategory.Communications || plan.Mode == SoftwareMode.Subscription ? AdaptationOptionalModules.Network : 0) |
            (plan.HasPurchases || plan.Mode == SoftwareMode.Subscription ? AdaptationOptionalModules.Payments : 0)
    };

    private IEnumerable<SoftwareProject> FixF10PortProjects(bool includePaused = false) => _side.Shelf.Concat(_side.Jobs
        .Where(j => (includePaused || !j.Paused) && j.ProductPlan != null).Select(j => j.ProductPlan)).Concat(_software.Library.Where(r =>
        r.ProductLine is { Retired: false }).Select(r => r.Plan)).Concat(_software.Current == null ? [] : new[] { _software.Current });

    private int FixF10PortHours(int id, SoftwareIndependentPort except = null) => FixF10PortProjects()
        .Any(p => p.ProductLine?.IndependentPorts.Any(port => port != except && port.Workers.Contains(id)) == true) ? 100 : 0;

    internal string PreviewSoftwarePortStaff(SoftwareProject project, string systemId, IReadOnlySet<int> workers)
    {
        if (project?.ProductLine == null || workers == null || !FixF10PortProjects().Contains(project) ||
            project.ProductLine.IndependentPorts.Find(p => p.System.SystemId == systemId) is not { } port)
            return Loc.Tr("software.line.invalid_plan");
        var selectable = _empMgr.Employees.Where(SoftwareStaffAvailable).Select(SidePersonId).ToHashSet();
        if (workers.Any(id => !selectable.Contains(id) || LeadershipReservedHours(id) +
            _side.Jobs.Where(j => !j.Paused).Sum(j => j.Allocation.GetValueOrDefault(id)) + FixF10PortHours(id, port) > 0))
            return Loc.Tr("fix.f10.port_staff");
        return null;
    }

    internal bool TryAssignSoftwarePortStaff(SoftwareProject project, string systemId, IReadOnlySet<int> workers)
    {
        if (PreviewSoftwarePortStaff(project, systemId, workers) != null) return false;
        project.ProductLine.IndependentPorts.Find(p => p.System.SystemId == systemId).Workers = new(workers);
        return true;
    }

    private void FixF10AdvanceSoftwarePorts(int month)
    {
        var people = _empMgr.Employees.Where(SoftwareStaffAvailable).ToDictionary(SidePersonId);
        foreach (var project in FixF10PortProjects())
        foreach (var port in project.ProductLine?.IndependentPorts.ToArray() ?? [])
        {
            var language = SoftwareProductLine.DevelopmentLanguage(project.ProductLine, port.System);
            if (FixF10OsPermission(port.System) < project.ProductLine.RequiredSystemPermission ||
                !F11ExistingProjectEntitled(ProductResearchCompany, language) ||
                !B06SoftwareCanUse(PlayerTechCompany, port.System.SystemId, language, port.System.MajorVersion) ||
                !HasSoftwarePlatformSdk(PlayerTechCompany, port.System)) continue;
            double work = port.Workers.Where(people.ContainsKey).Sum(id => LeadershipDeliveryShare(people[id]) *
                LeadershipParallelFraction(people[id])) / _calendar.MonthLength(month) * B06LanguageTraining(ProductResearchCompany, language, month);
            if (work > 0) AdvanceSoftwareIndependentPort(project, port.System.SystemId, work);
        }
    }
}
