using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    internal HardwareEngineeringWorkload IndustryOsWorkload(GameProject project, double? assembly = null)
    {
        if (!HasIndustryCampaign || project == null) return null;
        var signed = project.PerformanceSpec;
        var design = project.Blueprint;
        var quote = signed == null ? (design ?? new DesignBlueprint()).Quote(project.Platform, project.EquippedComponents, IndustryTech) : null;
        double compute = signed?.ComputeUsed ?? quote.ComputeUsed;
        double storage = signed?.StorageUsed ?? quote.StorageUsed;
        double ram = project.MemoryUsage * 1024d;
        if (ram <= 0 && design?.SignedRamKB > 0) ram = design.SignedRamKB / 1024d;
        if (ram <= 0 && quote != null) ram = quote.RamKB / 1024d;
        double ratio = assembly ?? (IndustryTech.BuildProfiles.TryGetValue(project.DesktopId, out var build) ? build.AssemblyPercent / 100d : IndustryTech.AssemblyRatio);
        return OsBalance.Value.Game(compute, ram, storage, ratio, (design?.Engineering?.Assets ?? 50) / 100d);
    }

    internal HardwareEngineeringWorkload IndustryOsStudioWorkload(SoftwareProject p) => !HasIndustryCampaign || p == null ? null :
        p.ProductLine == null ? OsBalance.Value.Studio(p.Genre, p.Scope, p.Features, p.Ai) : U04ProductWorkload(p);

    internal void DrawIndustryOsProjectProfiler(VBoxContainer parent, GameProject project)
    {
        if (IndustryOsWorkload(project) is {} w) DrawHardwareEngineeringProfiler(parent, w, project);
    }
    internal void DrawIndustryOsSoftwareProfiler(VBoxContainer parent, SoftwareProject project)
    {
        if (IndustryOsStudioWorkload(project) is {} w) DrawHardwareEngineeringProfiler(parent, w);
    }

    private static string IndustryOsTargetId(IndustryPlatformTarget target) => target == null ? null :
        target.Own ? "own/" + target.ProductId : OsRivalId(target.Maker, target.ModelQuarter);

    private HardwareEngineeringProfile IndustryOsProjectProfile(GameProject project, IndustryHardwareBlueprint board,
        HardwareEngineeringWorkload work, IndustryTechnologyState settings, double raw, bool cross)
    {
        bool port = project.PostRelease == PostReleaseType.Port;
        var source = project.BaseProject?.PlatformTarget;
        var sourceBoard = source?.Specification;
        if (port && source is { Own: false } && sourceBoard == null)
            sourceBoard = EngineeringDevices().FirstOrDefault(t => t.Id == IndustryOsTargetId(source))?.Board;
        return HardwareEngineeringStack.Profile(board, work, raw, settings.ComputeFactor(work.AssemblyRatio),
            cross && board.Compatibility == IndustryCompatibility.Translation ? .25 - .10 * HardwareLimits.Maturity : 0,
            port, sourceBoard != null && sourceBoard.Risc != board.Risc, preloadOverhead: HardwarePreloadOverhead(board));
    }

    // Called once by the existing project build contract at signature. The saved
    // IndustryBuildProfile owns the result for the lifetime of that production run.
    internal IndustryBuildProfile IndustryOsBuildProfile(GameProject p, IndustryTechnologyState settings, IndustryBuildProfile quote)
    {
        if (!HasIndustryCampaign || p?.PlatformTarget is not {} target) return quote;
        string id = IndustryOsTargetId(target);
        var device = EngineeringDevices().FirstOrDefault(t => t.Id == id);
        if (device == null) return quote;
        var board = IndustryOsDeviceProfile(id, device.Board);
        bool licensed = !target.Own && OsSignedTarget(target);
        bool port = p.PostRelease == PostReleaseType.Port;
        var work = IndustryOsWorkload(p, settings.AssemblyRatio);
        var profile = IndustryOsProjectProfile(p, board, work, settings, device.Raw, device.Cross);
        var rules = OsBalance.Value;
        double bugs = profile.Crash == "low" ? 1 : rules.DriverBugRate;
        double portLabor = quote.PortLabor;
        if (port) {
            // Convert the Profiler's extra months into the existing duration multiplier.
            portLabor += profile.PortMonths * HardwareEngineeringPortLabor / Math.Max(1, p.EstimatedMonths);
            if (board.Plugins.HasFlag(HardwareEngineeringPlugin.Graphics) && !target.Own && !licensed &&
                MarketRivals.Firms.Find(f => f.Name == target.Maker) is {} maker &&
                StoredRivalBlueprint(maker, target.ModelQuarter)?.Plugins.HasFlag(HardwareEngineeringPlugin.Graphics) == true) {
                if (WorldTechnology.IsAvailable("open_api")) portLabor *= rules.ApiOpenPort;
                else if (WorldTechnology.IsAvailable("platform_api")) portLabor *= rules.ApiClosedPort;
            }
        }
        return quote with { BugRate = quote.BugRate * bugs, PortLabor = portLabor };
    }

    // Apply the DCC/model benefit to the asset-production portion of the approved
    // quote only. The prototype minimum, staff, debt and coordination retain their rates.
    internal long IndustryOsArtBudget(EngineeringAxes axes)
    {
        var design = DesignBlueprint.Rules;
        return design.PrototypeBaseBudget + (long)Math.Round((design.ArtCost(axes) - design.PrototypeBaseBudget) * IndustryOsArtCostFactor);
    }
}
