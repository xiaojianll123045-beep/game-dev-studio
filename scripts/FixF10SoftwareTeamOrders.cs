using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record FixF10TeamOrderQuote(string BlockReason, long Materials, double PersonDays, AdaptationEstimate Route)
{
    internal decimal B05TechnologyCost { get; init; }
    internal IReadOnlyDictionary<string, string> TargetLanguages { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

public partial class GameManager
{
    internal SoftwareProject DraftSoftwareTeamOrder(string name, int genre, int scope, SoftwareMode mode, SoftwareRelease predecessor)
    {
        var inherited = predecessor?.Plan.ProductLine;
        var plan = new SoftwareProject { Name = name, Genre = predecessor?.Plan.Genre ?? genre, Scope = scope,
            Year = SoftwareYear, Mode = mode, Overseas = mode == SoftwareMode.Buyout, Platform = predecessor?.Plan.Platform ?? 0 };
        if (!HasIndustryCampaign) return plan;
        if (inherited != null)
        {
            plan.ProductLine = new()
            {
                LanguageId = inherited.LanguageId, EngineId = inherited.EngineId, EngineVersionId = inherited.EngineVersionId,
                ReserveLanguageIds = new(inherited.ReserveLanguageIds), F11LanguageMajor = inherited.F11LanguageMajor,
                B04ClientLanguages = inherited.B04ClientLanguages?.ToList(),
                Tool = inherited.Tool, RequiredSystemPermission = inherited.RequiredSystemPermission,
                F11Debugger = inherited.F11Debugger, F11BuildTool = inherited.F11BuildTool, F11VersionControl = inherited.F11VersionControl,
                PriceBand = inherited.PriceBand, RegionalPrice = inherited.RegionalPrice, FormatId = inherited.FormatId,
                MinimumPerformance = inherited.MinimumPerformance, MinimumMemoryMb = inherited.MinimumMemoryMb,
                Targets = new(predecessor.ProductLine.SupportedSystems), ExtensionLanguages = new(inherited.ExtensionLanguages, StringComparer.Ordinal),
                ComplianceRegions = new(inherited.ComplianceRegions, StringComparer.Ordinal)
            };
            plan.Features = predecessor.Plan.Features;
        }
        else
        {
            plan.ProductLine = new() { Tool = plan.Genre == (int)SoftwareCategory.DeveloperTools ? SoftwareTool.Debugger : SoftwareTool.None };
            if (plan.Genre == (int)SoftwareCategory.BusinessManagement) plan.ProductLine.ComplianceRegions.Add(HomeRegion);
        }
        return plan;
    }

    private SoftwareAdaptationTarget[] FixF10DefaultTeamRoutes(SoftwareProject plan)
    {
        if (plan.ProductLine is not { } line) return [];
        if (line.Targets.Count > 0) return line.Targets.Select((s, i) => FixF10Route(s, i == 0)).ToArray();
        var wizard = new WizardTechnology(this);
        foreach (var language in wizard.Languages().Where(l => l.Enabled))
        {
            line.LanguageId = language.Id;
            foreach (var system in SoftwareSystems(wizard, line).Where(row => row.Enabled))
                return [FixF10Route(SoftwareCurrentSystem(system.Id), true)];
        }
        return [];
    }

    internal FixF10TeamOrderQuote PreviewSoftwareTeamOrder(SoftwareProject plan, SoftwareRelease predecessor,
        IReadOnlyList<SoftwareAdaptationTarget> routes) => QuoteF10TeamOrder(plan, predecessor, routes, out _, out _);

    private FixF10TeamOrderQuote QuoteF10TeamOrder(SoftwareProject plan, SoftwareRelease predecessor,
        IReadOnlyList<SoftwareAdaptationTarget> routes, out FixF10SoftwareRouteQuote technology, out B05SoftwareTechnologyQuote purchase)
    {
        technology = null;
        purchase = null;
        FixF10TeamOrderQuote Block(string key) => new(Loc.Tr(key), 0, 0, null);
        if (plan == null || !SoftwareProject.ValidTitle(plan.Name) || plan.Scope is < 0 or > 2 ||
            plan.Genre is < 0 or >= SoftwareProductLine.CategoryCount || !EraSoftwareMode(plan.Mode) ||
            !EraSoftwarePlatform(plan.Platform) || !plan.HasValidPrices || plan.LaunchDay != 0 || plan.Progress != 0 ||
            predecessor != null && (!_software.Library.Contains(predecessor) || predecessor.Plan.Genre != plan.Genre) ||
            _side.Jobs.Count >= 6 || SideSoftwareNameReserved(plan.Name) || SameTitle(_software.Current?.Name, plan.Name) ||
            _software.Library.Any(r => SameTitle(r.Plan.Name, plan.Name))) return Block("software.line.invalid_plan");
        long materials = SideMaterials(predecessor == null ? SideKind.Original : SideKind.Sequel, plan.Scope);
        if (HasIndustryCampaign)
        {
            if (!SoftwareCategoryReady((SoftwareCategory)plan.Genre)) return Block("software.line.category_unavailable");
            string reason = SoftwareProductLine.ValidatePlan(plan, SoftwareYear);
            if (reason != null && reason != "software.line.route_required") return Block(reason);
            technology = QuoteF10SoftwareRoutes(plan, routes, new(SoftwareAdaptationSize(plan).BaseMonths, 1, AdaptationProductKind.Software));
            if (technology.BlockReason != null) return new(technology.BlockReason, materials, 0, null) { TargetLanguages = technology.TargetLanguages };
            purchase = B05QuoteSoftwareTechnology(plan.ProductLine, SoftwareDeliveryStaff().Count(),
                technology.Systems.Concat(technology.Ports.Select(port => port.System)));
        }
        double days = technology == null ? Targets[(int)(predecessor == null ? SideKind.Original : SideKind.Sequel), plan.Scope]
            : technology.Estimate.MainProjectMonths * 30;
        decimal fee = purchase?.Cost ?? 0;
        string reasonKey = F11CanPay(ProductResearchCompany, materials + fee) ? null : Loc.Tr("fix.f10.funds");
        return new(purchase?.BlockReason ?? reasonKey, materials, days, technology?.Estimate)
        { B05TechnologyCost = fee, TargetLanguages = technology?.TargetLanguages ?? new Dictionary<string, string>(StringComparer.Ordinal) };
    }

    internal bool TryScheduleSoftwareTeamOrder(SoftwareProject plan, SoftwareRelease predecessor,
        IReadOnlyList<SoftwareAdaptationTarget> routes) => StartF10SoftwareTeamOrder(plan, predecessor, routes) != null;

    private SideJob StartF10SoftwareTeamOrder(SoftwareProject plan, SoftwareRelease predecessor,
        IReadOnlyList<SoftwareAdaptationTarget> routes)
    {
        var quote = QuoteF10TeamOrder(plan, predecessor, routes, out var technology, out var purchase);
        if (quote.BlockReason != null || (purchase != null ? !B05BuySoftwareTechnology(plan, purchase, quote.Materials) :
            !_res.SpendMoney(quote.Materials, "software_production", plan.Name.Trim()))) return null;
        plan.Name = plan.Name.Trim();
        plan.MaterialsPaid = (int)quote.Materials;
        if (technology != null) ApplyF10Route(plan, technology, SoftwareAdaptationSize(plan).BaseMonths);
        var job = new SideJob { Kind = predecessor == null ? SideKind.Original : SideKind.Sequel, Size = plan.Scope,
            Name = plan.Name, Genre = plan.Genre, Origin = predecessor?.Plan.Name, MaterialsPaid = plan.MaterialsPaid,
            Mode = plan.Mode, Paid = plan.Mode == SoftwareMode.Buyout, ProductPlan = technology == null ? null : plan,
            PersonDays = technology == null ? null : quote.PersonDays };
        int free = 100 - SideReserved(0);
        if (free > 0 && _empMgr.Employees.Any(e => e.IsFounder) &&
            job.ProductPlan?.ProductLine.IndependentPorts.Any(p => p.Workers.Contains(0)) != true) job.Allocation[0] = free;
        _side.Jobs.Add(job);
        return job;
    }

    private void ApplyF10Route(SoftwareProject plan, FixF10SoftwareRouteQuote quote, double baseMonths)
    {
        var line = plan.ProductLine;
        line.Targets = new(quote.Systems);
        line.IndependentPorts = new(quote.Ports);
        line.MainProjectWorkMultiplier = quote.Estimate.MainProjectMonths / baseMonths;
        if (string.IsNullOrWhiteSpace(line.FormatId)) line.FormatId = "software/" + plan.DesktopId;
        // Extension targets describe the customer API, not the language used to implement each build.
        if (plan.Genre == (int)SoftwareCategory.BusinessManagement && line.ComplianceRegions.Count == 0) line.ComplianceRegions.Add(HomeRegion);
    }

    private bool FixF10RestoreTeamRoute(SideJob job)
    {
        var predecessor = _software.Library.Find(r => SameTitle(r.Plan.Name, job.Origin));
        var plan = DraftSoftwareTeamOrder(job.Name, job.Genre, job.Size, job.Mode ?? (job.Paid ? SoftwareMode.Buyout : SoftwareMode.Free), predecessor);
        var routes = FixF10DefaultTeamRoutes(plan);
        var quote = QuoteF10SoftwareRoutes(plan, routes, new(SoftwareAdaptationSize(plan).BaseMonths, 1, AdaptationProductKind.Software));
        if (quote.BlockReason != null || !SoftwareCategoryReady((SoftwareCategory)plan.Genre)) return false;
        ApplyF10Route(plan, quote, SoftwareAdaptationSize(plan).BaseMonths);
        plan.MaterialsPaid = job.MaterialsPaid ?? SideMaterials(job.Kind, job.Size);
        double previousWork = job.Target;
        job.ProductPlan = plan;
        job.PersonDays = quote.Estimate.MainProjectMonths * 30;
        // Carry actual historical person-days over to the corrected work requirement.
        job.Done = Math.Min(job.Done, Math.Min(job.Target, previousWork));
        return true;
    }

    internal FixF10SoftwareRouteQuote PreviewLegacySoftwareShelf(SoftwareProject project, SoftwareLinePlan technology,
        IReadOnlyList<SoftwareAdaptationTarget> routes)
    {
        if (project == null || !_side.Shelf.Contains(project) || project.ProductLine != null || technology == null)
            return new(Loc.Tr("software.line.invalid_plan"), null, 0, [], []);
        var draft = project.LaunchPreview(0);
        draft.ProductLine = technology;
        var quote = PreviewSoftwareLaunchRoutes(draft, routes);
        if (quote.BlockReason != null) return quote;
        var purchase = B05QuoteSoftwareTechnology(technology, SoftwareDeliveryStaff().Count(),
            quote.Systems.Concat(quote.Ports.Select(port => port.System)));
        string reason = purchase.BlockReason ?? (F11CanPay(ProductResearchCompany, purchase.Cost) ? null : Loc.Tr("fix.f10.funds"));
        return quote with { BlockReason = reason };
    }

    internal bool TryReworkLegacySoftwareShelf(SoftwareProject project, SoftwareLinePlan technology,
        IReadOnlyList<SoftwareAdaptationTarget> routes)
    {
        var quote = PreviewLegacySoftwareShelf(project, technology, routes);
        if (quote.BlockReason != null || _side.Jobs.Count >= 6 || !SoftwareCategoryReady((SoftwareCategory)project.Genre)) return false;
        var purchase = B05QuoteSoftwareTechnology(technology, SoftwareDeliveryStaff().Count(),
            quote.Systems.Concat(quote.Ports.Select(port => port.System)));
        project.ProductLine = technology;
        if (!B05BuySoftwareTechnology(project, purchase, 0))
        {
            project.ProductLine = null;
            return false;
        }
        ApplyF10Route(project, quote, SoftwareAdaptationSize(project).BaseMonths);
        project.Progress = 0;
        _side.Shelf.Remove(project);
        _side.Jobs.Add(new() { Kind = SideKind.Original, Name = project.Name, Size = project.Scope, Genre = project.Genre,
            Mode = project.Mode, MaterialsPaid = project.MaterialsPaid, ProductPlan = project, PersonDays = quote.Estimate.MainProjectMonths * 30 });
        return true;
    }
}
