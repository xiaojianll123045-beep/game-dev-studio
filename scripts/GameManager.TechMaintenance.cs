using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public enum TechMaintenancePolicy
{
    Full, FixesOnly, Frozen, EndOfService, Outsourced, FinalCompatibility
}

[Flags]
public enum TechMaintenanceIssues
{
    None = 0, SystemUpdate = 1, CompilerUnavailable = 2, LegacyHardware = 4, EngineVersion = 8, Staffing = 16, Unfunded = 32,
}

public enum TechMaintenanceBlock
{ None, ReadOnly, Unchanged, NoFunds, Unbuildable, ServiceContract, WorkInProgress }

public sealed class TechMaintenanceEntry
{
    public TechMaintenancePolicy Policy { get; set; } = TechMaintenancePolicy.Full;
    public int LastMonth { get; set; } = -1;
    public double Backlog { get; set; }
    public int? FinalCompatibilityMonth { get; set; }
    public double LastCost { get; set; }
    public double LastQaCost { get; set; }
    public bool FundingFailed { get; set; }
    public bool ServiceStopped { get; set; }
    public TechMaintenanceBuild[] FinalBuilds { get; set; }
    public string FinalEngineVersion { get; set; }
    public double ReputationImpact { get; set; }
}

public sealed record TechMaintenanceBuild(string System, int SystemMajor, string Language, int LanguageMajor, string[] Isas);

public sealed record TechMaintenanceQuote(string ProductId, string Name, TechMaintenancePolicy Policy,
    double Cost, double QaCost, double Risk, double ReputationImpact, double Backlog, int? FinalCompatibilityMonth, bool CanApply,
    TechMaintenanceIssues Issues = TechMaintenanceIssues.None, TechMaintenanceBlock Block = TechMaintenanceBlock.None,
    int? LastMonth = null, double LastCost = 0, double LastReputationImpact = 0);

public partial class IndustryCampaignData
{
    public SortedDictionary<string, TechMaintenanceEntry> TechMaintenance { get; set; } = new(StringComparer.Ordinal);
}


public partial class GameManager
{
    private sealed record MaintenanceProduct(string Id, string Name, int ReleaseMonth, GameProject Game, SoftwareRelease Software);
    private sealed record MaintenanceTarget(string System, int SystemMajor, string Language, int LanguageMajor, string[] Isas);
    private sealed record MaintenanceFacts(MaintenanceTarget[] Targets, int Bugs, double Debt, double Audience,
        string EngineVersion, TechMaintenanceIssues Issues, bool Buildable, bool HasStaff, double VendorRenewal, double EngineerWage);

    private IEnumerable<MaintenanceProduct> MaintenanceProducts()
    {
        foreach (var game in _devMgr.ReleasedGameSources())
            if (HasFranchiseGameRights(game))
                yield return new("game/" + game.DesktopId, game.Name, game.OriginalReleaseMonth, game, null);
        foreach (var release in _software.Library)
            if (release.Plan != null)
                yield return new("software/" + release.Plan.DesktopId, release.Plan.Name,
                    release.ProductLine?.LaunchMonth ?? Math.Max(0, _calendar.MonthOf(release.Plan.LaunchDay)), null, release);
    }

    internal IReadOnlyList<TechMaintenanceQuote> TechMaintenanceRows() => !HasIndustryCampaign ? Array.Empty<TechMaintenanceQuote>() :
        MaintenanceProducts().DistinctBy(p => p.Id).Select(p =>
        {
            var entry = Industry.TechMaintenance.GetValueOrDefault(p.Id);
            return QuoteMaintenance(p, entry?.Policy ?? TechMaintenancePolicy.Full, entry);
        }).ToArray();

    private MaintenanceProduct FindMaintenanceProduct(string id) => !HasIndustryCampaign || string.IsNullOrWhiteSpace(id) ? null :
        MaintenanceProducts().FirstOrDefault(p => p.Id == id);

    internal TechMaintenanceQuote PreviewTechMaintenance(string productId, TechMaintenancePolicy policy)
    {
        var p = FindMaintenanceProduct(productId);
        return p != null && Enum.IsDefined(policy) ? QuoteMaintenance(p, policy, Industry.TechMaintenance.GetValueOrDefault(p.Id)) :
            new(productId ?? "", "", policy, 0, 0, 1, 0, 0, null, false, Block: TechMaintenanceBlock.Unbuildable);
    }

    private MaintenanceTarget[] MaintenanceTargets(MaintenanceProduct p)
    {
        if (p.Game is { } game)
        {
            if (game.WizardPlan is not { } plan) return [];
            return game.F06MarketSystemIds.Distinct(StringComparer.Ordinal).Select(id => new MaintenanceTarget(id,
                GameSystemMajor(game, id, GameMonth), plan.LanguageForSystem(id), plan.LanguageMajorForSystem(id),
                plan.TargetInstructionSets?.GetValueOrDefault(id) ?? [])).ToArray();
        }
        return p.Software.Plan.ProductLine is { } line ? (p.Software.ProductLine?.SupportedSystems ?? line.Targets)
            .Select(t => new MaintenanceTarget(t.SystemId, t.MajorVersion, SoftwareProductLine.DevelopmentLanguage(line, t),
                SoftwareProductLine.DevelopmentLanguageMajor(line, t), [])).ToArray() : [];
    }

    private MaintenanceFacts ReadMaintenanceFacts(MaintenanceProduct p)
    {
        var targets = MaintenanceTargets(p);
        string projectId = p.Game?.DesktopId ?? p.Software.Plan.DesktopId;
        var issues = TechMaintenanceIssues.None;
        bool buildable = true;
        foreach (var target in targets)
        {
            var os = OsProjects.FindProduct(target.System);
            if (os?.LatestVersion?.Major > target.SystemMajor || os?.FindVersion(target.SystemMajor)?.SupportEndedMonth <= GameMonth)
                issues |= TechMaintenanceIssues.SystemUpdate;
            if (GameRetentionAnnualSupportEnd(target.System) <= GameMonth ||
                HistoricalConsoleSdk(FindResearchSystem(target.System)) && !ConsoleHistoricalOnSale(target.System))
                issues |= TechMaintenanceIssues.LegacyHardware;
            if (string.IsNullOrEmpty(target.Language)) continue;
            bool compiler = TechAvailability.IsLanguageAvailable(target.Language) &&
                F11ExistingProjectEntitled(ProductResearchCompany, target.Language);
            // Public/built-in routes can predate purchasable ISA backends. Check custom ISA hardware at its signed board instead.
            if (p.Game?.PlatformTarget?.Specification is { } board && target.Isas.Length > 0 &&
                p.Game.PlatformTarget.SystemId == target.System && !NewIsaAllowsLanguage(board, target.Language)) compiler = false;
            if (!compiler) buildable = false;
            if (!compiler || F11VersionWork(ProductResearchCompany, target.Language, target.LanguageMajor, projectId) < 1)
                issues |= TechMaintenanceIssues.CompilerUnavailable;
        }
        if (p.Game?.PlatformTarget is { Own: true } model &&
            Hardware.Products.Find(d => d.Id == model.ProductId) is not { Retired: false, Runout: false })
            issues |= TechMaintenanceIssues.LegacyHardware;
        string engineVersion = p.Game != null && p.Game.WizardPlan != null ? B07SignedGameEngineVersion(p.Game) :
            p.Software?.Plan.ProductLine?.EngineVersionId;
        string engineId = p.Game?.WizardPlan?.EngineId ?? p.Software?.Plan.ProductLine?.EngineId;
        var deal = p.Game?.B07RuntimeEngineDeal() ?? p.Software?.Plan.ProductLine?.F07EngineDeal;
        var vendor = p.Game != null ? B07PreviewGameEngineRenewal(p.Game) : B07PreviewSoftwareEngineRenewal(p.Software.Plan);
        if (vendor.BlockKey == "fix.f07.engine_unavailable" || vendor.BlockKey == "fix.f07.license_refused") buildable = false;
        if (engineId?.StartsWith("engine/", StringComparison.Ordinal) == true &&
            int.TryParse(engineId.Split('/', 4)[1], out int slot) && slot >= 0 && Engines.ElementAtOrDefault(slot) is { } engine &&
            (engine.IsDeprecated || p.Game is { EngineGeneration: > 0 } signed && engine.Generation > signed.EngineGeneration ||
             engine.SupportEndsMonth <= GameMonth || engineVersion != null && engine.TechHistoryVersionId != engineVersion))
            issues |= TechMaintenanceIssues.EngineVersion;
        if (!vendor.Allowed || deal != null && ResolveExternalEngine(deal.OfferId)?.SupportEnds <= GameMonth)
            issues |= TechMaintenanceIssues.EngineVersion;
        var engineers = _empMgr.Employees.Where(e => GameDevManager.WorkingToday(e) && e.GetSkillLevel(SkillType.Program) >= 4 &&
            (p.Software == null || SoftwareStaffAvailable(e) && SoftwareDeliveryShare(e) > 0)).ToArray();
        bool hasStaff = engineers.Length > 0;
        if (!hasStaff || targets.Select(t => t.Language).Distinct(StringComparer.Ordinal).Count() > engineers.Length)
            issues |= TechMaintenanceIssues.Staffing;
        double wage = (hasStaff ? engineers : _empMgr.Employees.AsEnumerable()).Select(e => (double)Math.Max(0, e.Salary)).DefaultIfEmpty(8000).Average();
        return new(targets, Math.Max(0, p.Game?.BugCount ?? p.Software.Bugs), Math.Max(0, p.Game?.TechDebt ?? 0),
            Math.Max(0, p.Game != null ? p.Game.Sales : p.Software.Active), engineVersion, issues, buildable, hasStaff, vendor.Due, wage);
    }

    private static bool RequiresBuild(TechMaintenancePolicy p) => p is TechMaintenancePolicy.Full or TechMaintenancePolicy.FixesOnly
        or TechMaintenancePolicy.Outsourced or TechMaintenancePolicy.FinalCompatibility;

    private bool MaintenanceRetired(MaintenanceProduct p) => ServiceContract(p.Game != null ? "game" : "software", p.Id[(p.Game != null ? 5 : 9)..]) is { Ended: >= 0 } ||
        p.Software is { F09ServiceEnded: true } or { ProductLine.Retired: true };

    private static (double Cost, double Qa, double Risk, double Trust) PriceMaintenance(TechMaintenancePolicy policy, MaintenanceFacts f, double backlog, bool finalDelivered)
    {
        int builds = Math.Max(1, f.Targets.Length);
        int languages = Math.Max(1, f.Targets.Select(t => t.Language).Distinct(StringComparer.Ordinal).Count());
        int architectures = f.Targets.SelectMany(t => t.Isas).Distinct(StringComparer.Ordinal).Count();
        double platformWork = .045 * builds + .025 * architectures;
        double codeWork = .10 + .055 * languages + Math.Min(.6, f.Bugs * .007 + f.Debt * .002 + backlog * .004);
        double pressure = .18 * (f.Issues.HasFlag(TechMaintenanceIssues.SystemUpdate) ? 1 : 0) +
            .2 * (f.Issues.HasFlag(TechMaintenanceIssues.CompilerUnavailable) ? 1 : 0) +
            .14 * (f.Issues.HasFlag(TechMaintenanceIssues.EngineVersion) ? 1 : 0) +
            .10 * (f.Issues.HasFlag(TechMaintenanceIssues.LegacyHardware) ? 1 : 0) +
            .16 * (f.Issues.HasFlag(TechMaintenanceIssues.Staffing) && policy != TechMaintenancePolicy.Outsourced ? 1 : 0);
        double regression = platformWork * (1 + pressure) + Math.Min(.22, .02 * Math.Log10(1 + f.Audience));
        double risk = Math.Clamp(.04 + (f.Bugs + backlog) / 220 + pressure + (policy switch
        {
            TechMaintenancePolicy.FixesOnly => .13, TechMaintenancePolicy.Frozen => .3,
            TechMaintenancePolicy.EndOfService => .42, TechMaintenancePolicy.Outsourced => .08, _ => 0
        }), 0, 1);
        double qa = Math.Ceiling(f.EngineerWage * regression * (policy switch
        {
            TechMaintenancePolicy.Full => 1, TechMaintenancePolicy.FixesOnly => .55, TechMaintenancePolicy.Outsourced => 1.2,
            TechMaintenancePolicy.FinalCompatibility when !finalDelivered => 1.75, _ => 0
        }));
        double execution = policy switch
        {
            TechMaintenancePolicy.Full => .35, TechMaintenancePolicy.FixesOnly => .2, TechMaintenancePolicy.Outsourced => 1.65,
            TechMaintenancePolicy.FinalCompatibility when !finalDelivered => .85, _ => 0
        };
        // Internal engineering salaries are already in payroll. Execution covers build infrastructure,
        // old-device test benches and external regression services, or the vendor contract when outsourced.
        double cost = Math.Ceiling(f.EngineerWage * codeWork * execution * (1 + pressure)) + qa +
            (execution > 0 ? f.VendorRenewal : 0);
        double exposure = Math.Clamp(Math.Log10(1 + f.Audience) / 5, 0, 1);
        double trust = exposure * (policy switch
        {
            TechMaintenancePolicy.Full => .20 - .25 * risk, TechMaintenancePolicy.FixesOnly => .08 - .24 * risk,
            TechMaintenancePolicy.Outsourced => .14 - .22 * risk, TechMaintenancePolicy.FinalCompatibility when !finalDelivered => .22 - .2 * risk,
            TechMaintenancePolicy.Frozen or TechMaintenancePolicy.FinalCompatibility => -.22 * risk,
            TechMaintenancePolicy.EndOfService => -.7 * risk, _ => 0
        });
        return (cost, qa, risk, trust);
    }

    private TechMaintenanceQuote QuoteMaintenance(MaintenanceProduct p, TechMaintenancePolicy policy, TechMaintenanceEntry entry)
    {
        var f = ReadMaintenanceFacts(p);
        bool finalDelivered = entry?.FinalCompatibilityMonth.HasValue == true;
        var (cost, qa, risk, trust) = PriceMaintenance(policy, f, entry?.Backlog ?? 0, finalDelivered);
        bool busy = policy is TechMaintenancePolicy.EndOfService or TechMaintenancePolicy.FinalCompatibility &&
            (p.Game != null ? _devMgr.GameUpdateReserved(p.Game) ||
                p.Game.WizardPlan is { StaggeredRelease: true } plan && p.Game.F06MarketSystemIds.Count() < plan.SystemIds.Length :
                SoftwareUpdateReserved(p.Software) || p.Software.Plan.ProductLine?.IndependentPorts.Count > 0);
        var block = ModDecisionReadOnly || _gameOver || _closingMonth ? TechMaintenanceBlock.ReadOnly :
            entry?.Policy == policy ? TechMaintenanceBlock.Unchanged :
            MaintenanceRetired(p) || entry?.Policy == TechMaintenancePolicy.EndOfService ? TechMaintenanceBlock.ServiceContract :
            busy ? TechMaintenanceBlock.WorkInProgress :
            (RequiresBuild(policy) && !f.Buildable || policy == TechMaintenancePolicy.FinalCompatibility && (finalDelivered || !f.HasStaff)) ? TechMaintenanceBlock.Unbuildable :
            cost > 0 && _res.AvailableForBank((decimal)cost) < (decimal)cost ? TechMaintenanceBlock.NoFunds : TechMaintenanceBlock.None;
        return new(p.Id, p.Name, policy, cost, qa, risk, trust, entry?.Backlog ?? 0, entry?.FinalCompatibilityMonth,
            block == TechMaintenanceBlock.None, f.Issues | (entry?.FundingFailed == true ? TechMaintenanceIssues.Unfunded : TechMaintenanceIssues.None),
            block, entry is { LastMonth: >= 0 } ? entry.LastMonth : null, entry?.LastCost ?? 0, entry?.ReputationImpact ?? 0);
    }

    internal bool TrySetTechMaintenance(string productId, TechMaintenancePolicy policy)
    {
        var p = FindMaintenanceProduct(productId);
        if (p == null || !Enum.IsDefined(policy)) return false;
        var entry = Industry.TechMaintenance.GetValueOrDefault(productId);
        if (!QuoteMaintenance(p, policy, entry).CanApply) return false;
        if (policy == TechMaintenancePolicy.EndOfService)
        {
            ObserveServiceLifeReleases();
            if (ServiceBook.Contracts.GetValueOrDefault(p.Id) is { Notice: < 0, Ended: < 0 } contract &&
                !AnnounceServiceLife(p.Id, contract, KernelRules.NoticeMonths)) return false;
        }
        entry ??= new();
        entry.Policy = policy;
        Industry.TechMaintenance[productId] = entry;
        return true;
    }

    internal void TickTechMaintenance()
    {
        if (!HasIndustryCampaign || Industry.TechMaintenance.Count == 0) return;
        // Resolve the catalogue once and visit the signed decisions in stable ID order.
        var products = MaintenanceProducts().Where(p => Industry.TechMaintenance.ContainsKey(p.Id))
            .DistinctBy(p => p.Id).ToDictionary(p => p.Id, StringComparer.Ordinal);
        foreach (var (id, entry) in Industry.TechMaintenance.ToArray())
        {
            if (!products.TryGetValue(id, out var p) || entry.LastMonth >= GameMonth || p.ReleaseMonth >= GameMonth ||
                entry.ServiceStopped) continue;
            entry.LastMonth = GameMonth;
            entry.LastCost = entry.LastQaCost = entry.ReputationImpact = 0;
            entry.FundingFailed = false;
            if (entry.Policy == TechMaintenancePolicy.EndOfService)
            {
                var closureTrust = PriceMaintenance(entry.Policy, ReadMaintenanceFacts(p), entry.Backlog, false).Trust;
                float before = _devMgr.PlayerTrust;
                if (!CloseMaintenanceService(p)) continue;
                entry.ServiceStopped = true;
                // Existing service contracts already post trust loss when closed.
                if (ServiceBook.Contracts.ContainsKey(p.Id)) entry.ReputationImpact = _devMgr.PlayerTrust - before;
                else ApplyMaintenanceTrust(entry, closureTrust);
                continue;
            }
            if (MaintenanceRetired(p)) continue;
            var facts = ReadMaintenanceFacts(p);
            bool finalDelivered = entry.FinalCompatibilityMonth.HasValue;
            var (cost, qa, risk, trust) = PriceMaintenance(entry.Policy, facts, entry.Backlog, finalDelivered);
            bool builds = RequiresBuild(entry.Policy) && (entry.Policy != TechMaintenancePolicy.FinalCompatibility || !finalDelivered);
            bool capable = facts.Buildable && (facts.HasStaff || entry.Policy == TechMaintenancePolicy.Outsourced);
            if (!builds || !capable || !PayMaintenance(p, cost, facts.VendorRenewal))
            {
                entry.FundingFailed = builds && capable;
                entry.Backlog = Math.Min(1000, entry.Backlog + risk * 2);
                ApplyMaintenanceTrust(entry, Math.Min(0, trust) - (entry.FundingFailed ? .15 * risk : 0));
                continue;
            }
            entry.LastCost = cost;
            entry.LastQaCost = qa;
            double repair = entry.Policy switch
            {
                TechMaintenancePolicy.FixesOnly => .12, TechMaintenancePolicy.Outsourced => .18,
                TechMaintenancePolicy.FinalCompatibility => .35, _ => .23
            };
            int fixes = (int)Math.Ceiling(facts.Bugs * repair * (1 - risk * .55));
            if (p.Game is { } game)
            {
                game.FixBugs(fixes);
                if (entry.Policy == TechMaintenancePolicy.Full) game.ApplyCappedDebtChange(-1f);
            }
            else p.Software.Bugs = Math.Max(0, p.Software.Bugs - fixes);
            entry.Backlog = Math.Max(0, entry.Backlog + risk - (entry.Policy == TechMaintenancePolicy.FixesOnly ? .55 : 1.5));
            if (entry.Policy == TechMaintenancePolicy.FinalCompatibility)
            {
                // Publish a final maintenance revision of the signed builds. Keep OS and ISA bindings intact.
                entry.FinalCompatibilityMonth = GameMonth;
                entry.FinalBuilds = facts.Targets.Select(t => new TechMaintenanceBuild(t.System, t.SystemMajor, t.Language, t.LanguageMajor, t.Isas)).ToArray();
                entry.FinalEngineVersion = facts.EngineVersion;
                if (p.Software?.ProductLine is { } line) line.MinorVersion++;
            }
            ApplyMaintenanceTrust(entry, trust);
        }
    }

    private bool PayMaintenance(MaintenanceProduct p, double cost, double vendorRenewal)
    {
        if (_res.AvailableForBank((decimal)cost) < (decimal)cost) return false;
        // Use the engine subscription path to update its paid-through mark and the vendor's books.
        if (p.Game != null)
        {
            if (!B07EnsureGameEngine(p.Game)) return false;
        }
        else
        {
            var plan = p.Software.Plan;
            int seats = plan.ProductLine?.F07EngineDeal?.Terms?.PerSeat == true ? SoftwareDeliveryStaff().Count() : 1;
            if (!B07EnsureSoftwareEngine(plan, GameMonth, seats)) return false;
        }
        return _res.PostExactCorporateCash(-(decimal)(cost - vendorRenewal), "maintenance", detail: p.Name);
    }

    private bool CloseMaintenanceService(MaintenanceProduct p)
    {
        if (ServiceBook.Contracts.TryGetValue(p.Id, out var contract))
            return contract.Ended >= 0 || contract.Deadline >= 0 && GameMonth >= contract.Deadline && EndServiceLife(p.Id);
        if (p.Game is { OnlineServices: true, F18HostingPaused: false } game)
        {
            game.F18HostingPaused = true;
            _liveOpsSys?.EndIndustryServiceLifeHosting(game.DesktopId);
        }
        if (p.Software is { } release)
        {
            if (release.ProductLine is { Retired: false } && !SoftwareProductLine.StopMaintenance(release, BusinessDay)) return false;
            FinishSoftwareService(release);
        }
        return true;
    }

    private void ApplyMaintenanceTrust(TechMaintenanceEntry entry, double delta)
    {
        float previous = _devMgr.PlayerTrust;
        _devMgr.PlayerTrust = Math.Clamp(previous + (float)delta, 0, 100);
        entry.ReputationImpact = _devMgr.PlayerTrust - previous;
    }

    private static bool IsMaintenanceFollowup(PostReleaseType kind) => kind is PostReleaseType.BugFixPatch or PostReleaseType.ContentUpdate
        or PostReleaseType.SkinDLC or PostReleaseType.Expansion or PostReleaseType.ModKit;

    internal bool IsTechHostingStopped(string id) => HasIndustryCampaign && id != null &&
        Industry.TechMaintenance.GetValueOrDefault("game/" + id) is { ServiceStopped: true };

    internal bool CanScheduleTechFollowup(GameProject source, PostReleaseType kind)
    {
        if (!IsMaintenanceFollowup(kind) || !HasIndustryCampaign || source?.ExistingDesktopId is not { } id) return true;
        string key = "game/" + id;
        if (!Industry.TechMaintenance.TryGetValue(key, out var e)) return true;
        return e.Policy switch
        {
            TechMaintenancePolicy.Full or TechMaintenancePolicy.Outsourced => true,
            TechMaintenancePolicy.FixesOnly => kind == PostReleaseType.BugFixPatch,
            TechMaintenancePolicy.EndOfService => !e.ServiceStopped && kind == PostReleaseType.BugFixPatch,
            _ => false
        };
    }

    internal long QuoteTechFollowupQa(GameProject source, PostReleaseType kind, long cost)
    {
        if (!IsMaintenanceFollowup(kind) || cost <= 0 || !HasIndustryCampaign || source?.ExistingDesktopId is not { } id ||
            !Industry.TechMaintenance.TryGetValue("game/" + id, out var entry)) return 0;
        var p = new MaintenanceProduct("game/" + id, source.Name, source.OriginalReleaseMonth, source, null);
        var facts = ReadMaintenanceFacts(p);
        double risk = PriceMaintenance(entry.Policy, facts, entry.Backlog, entry.FinalCompatibilityMonth.HasValue).Risk;
        decimal fraction = (decimal)((kind is PostReleaseType.BugFixPatch or PostReleaseType.SkinDLC ? .035 : .065) +
            Math.Min(.12, .012 * facts.Targets.Length + .06 * risk));
        return (long)decimal.Ceiling(cost * fraction);
    }

    internal bool CanScheduleTechSoftwareUpdate(SoftwareRelease release, SoftwareUpdate kind)
    {
        if (!HasIndustryCampaign || release?.Plan == null) return true;
        string key = "software/" + release.Plan.DesktopId;
        if (!Industry.TechMaintenance.TryGetValue(key, out var e)) return true;
        return e.Policy switch
        {
            TechMaintenancePolicy.Full or TechMaintenancePolicy.Outsourced => true,
            TechMaintenancePolicy.FixesOnly => kind == SoftwareUpdate.Stability,
            TechMaintenancePolicy.EndOfService => !e.ServiceStopped && kind == SoftwareUpdate.Stability,
            _ => false
        };
    }

    internal double TechSoftwareQaMultiplier(SoftwareRelease release, SoftwareUpdate kind)
    {
        if (!HasIndustryCampaign || release?.Plan == null || !Industry.TechMaintenance.TryGetValue("software/" + release.Plan.DesktopId, out var entry)) return 1;
        var facts = ReadMaintenanceFacts(new("software/" + release.Plan.DesktopId, release.Plan.Name, 0, null, release));
        double risk = PriceMaintenance(entry.Policy, facts, entry.Backlog, entry.FinalCompatibilityMonth.HasValue).Risk;
        return 1 + (kind == SoftwareUpdate.Stability ? .04 : .08) + Math.Min(.21, .025 * facts.Targets.Length + .10 * risk);
    }

    internal static void ValidateTechMaintenance(IndustryCampaignData state, int month)
    {
        if (state.TechMaintenance == null) throw new JsonException("Null tech maintenance book");
        foreach (var (id, e) in state.TechMaintenance)
        {
            if (!(id.StartsWith("game/", StringComparison.Ordinal) && id.Length > 5 ||
                  id.StartsWith("software/", StringComparison.Ordinal) && id.Length > 9) || e == null || !Enum.IsDefined(e.Policy) ||
                e.LastMonth < -1 || e.LastMonth > month || e.FinalCompatibilityMonth is int final && (final < 0 || final > e.LastMonth) ||
                !double.IsFinite(e.Backlog) || e.Backlog is < 0 or > 1000 || !double.IsFinite(e.LastCost) || e.LastCost < 0 ||
                !double.IsFinite(e.LastQaCost) || e.LastQaCost < 0 || e.LastQaCost > e.LastCost ||
                !double.IsFinite(e.ReputationImpact) || Math.Abs(e.ReputationImpact) > 100 ||
                e.ServiceStopped && e.Policy != TechMaintenancePolicy.EndOfService ||
                (e.FinalBuilds != null) != e.FinalCompatibilityMonth.HasValue ||
                e.FinalBuilds?.Any(b => b == null || string.IsNullOrWhiteSpace(b.System) || b.SystemMajor < 0 ||
                    b.LanguageMajor < 0 || b.Isas == null || b.Isas.Any(string.IsNullOrWhiteSpace)) == true)
                throw new JsonException("Invalid tech maintenance row");
        }
    }
}
