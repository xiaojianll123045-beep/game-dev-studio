using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

internal enum AppliedResearchMetric
{
    BuildSpeed, PortLabor, Defects, FrameSpeed, StreamingBandwidth, RuntimeCompute, PackedStorage,
    ManufacturingYield, BoardBom, NetworkCapability
}

internal enum AppliedResearchContext
{
    NonAssembly, Port, FullProduction, LargeGame, LargeMap, Visual, Audio, Compression, OwnEngine, Hardware, Network
}

internal sealed record AppliedResearchEffect(AppliedResearchMetric Metric, AppliedResearchContext Context, int Percent = 0);
internal sealed record AppliedResearchDefinition(TechInfo Info, string Domain,
    ImmutableArray<string> Prerequisites, AppliedResearchEffect Effect)
{
    internal string Id => Info.Id;
}

// Modeled implementation capabilities, not a timeline of named historical inventions.
// Required effort is reference person-months; both production modes use their existing paid-work ledger.
internal static class AppliedResearchCatalog
{
    private const string Compiler = "compilers_and_development_tools", Systems = "operating_systems",
        Storage = "memory_and_storage", Graphics = "display_and_graphics", Audio = "audio",
        Hardware = "processor_architecture", Board = "packaging_and_integration", Tools = "software_engineering_methods",
        Network = "wired_networking";
    internal const string PacketSwitching = "applied.net.packet", LocalNetworking = "applied.net.lan",
        Internetworking = "applied.net.internetwork", Routing = "applied.net.routing",
        Access = "applied.net.access", Web = "applied.net.web";

    internal static readonly ImmutableArray<AppliedResearchDefinition> Definitions =
    [
        Node("compiler.ir", Compiler, TechBranch.ProgramBase, 1, 12, SkillType.Program, 2, null, 0,
            AppliedResearchMetric.BuildSpeed, AppliedResearchContext.NonAssembly, 5, "memory_v1"),
        Node("compiler.regalloc", Compiler, TechBranch.ProgramBase, 2, 22, SkillType.Program, 3, null, 0,
            AppliedResearchMetric.BuildSpeed, AppliedResearchContext.NonAssembly, 7, "applied.compiler.ir"),
        Node("compiler.profile", Compiler, TechBranch.ProgramBase, 3, 34, SkillType.Program, 4, null, 0,
            AppliedResearchMetric.FrameSpeed, AppliedResearchContext.NonAssembly, 6, "applied.compiler.regalloc", "applied.tools.regression"),

        Node("system.scheduler", Systems, TechBranch.ProgramBase, 1, 14, SkillType.Program, 2, null, 0,
            AppliedResearchMetric.FrameSpeed, AppliedResearchContext.LargeGame, 4, "memory_v1"),
        Node("system.abstraction", Systems, TechBranch.Platform, 2, 23, SkillType.Program, 3, null, 0,
            AppliedResearchMetric.PortLabor, AppliedResearchContext.Port, -8, "applied.system.scheduler", "cross_v1"),
        Node("system.async_io", Systems, TechBranch.ProgramBase, 3, 29, SkillType.Program, 4, null, 0,
            AppliedResearchMetric.StreamingBandwidth, AppliedResearchContext.LargeMap, 12, "applied.system.scheduler", "applied.storage.index"),

        Node("storage.index", Storage, TechBranch.ProgramBase, 1, 10, SkillType.Program, 2, null, 0,
            AppliedResearchMetric.StreamingBandwidth, AppliedResearchContext.LargeMap, 8, "save_system"),
        Node("storage.codec", Storage, TechBranch.ProgramBase, 2, 18, SkillType.Program, 3, null, 0,
            AppliedResearchMetric.PackedStorage, AppliedResearchContext.Compression, -10, "applied.storage.index"),
        Node("storage.streaming", Storage, TechBranch.ProgramBase, 3, 35, SkillType.Program, 4, null, 0,
            AppliedResearchMetric.StreamingBandwidth, AppliedResearchContext.LargeMap, 15, "applied.storage.codec", "applied.system.async_io"),

        Node("media.batch", Graphics, TechBranch.Render2D, 1, 12, SkillType.Program, 2, SkillType.Art, 2,
            AppliedResearchMetric.RuntimeCompute, AppliedResearchContext.Visual, -8, "2d_v2"),
        Node("media.culling", Graphics, TechBranch.Render3D, 2, 24, SkillType.Program, 3, SkillType.Art, 2,
            AppliedResearchMetric.FrameSpeed, AppliedResearchContext.Visual, 7, "applied.media.batch", "3d_v1"),
        Node("media.mix", Audio, TechBranch.Audio, 1, 16, SkillType.Audio, 2, SkillType.Program, 2,
            AppliedResearchMetric.RuntimeCompute, AppliedResearchContext.Audio, -6, "audio_v2"),

        Node("hardware.dft", Hardware, TechBranch.Platform, 1, 18, SkillType.Program, 3, null, 0,
            AppliedResearchMetric.ManufacturingYield, AppliedResearchContext.Hardware, 4, "hardware_design"),
        Node("hardware.binning", Hardware, TechBranch.Platform, 2, 27, SkillType.Program, 4, null, 0,
            AppliedResearchMetric.ManufacturingYield, AppliedResearchContext.Hardware, 6, "applied.hardware.dft"),
        Node("hardware.integration", Board, TechBranch.Platform, 3, 38, SkillType.Program, 4, null, 0,
            AppliedResearchMetric.BoardBom, AppliedResearchContext.Hardware, -5, "applied.hardware.dft", "applied.system.abstraction"),

        Node("tools.import", Tools, TechBranch.ProgramBase, 1, 11, SkillType.Program, 2, SkillType.Art, 1,
            AppliedResearchMetric.BuildSpeed, AppliedResearchContext.OwnEngine, 6, "applied.storage.index"),
        Node("tools.regression", Tools, TechBranch.ProgramBase, 2, 20, SkillType.Program, 3, null, 0,
            AppliedResearchMetric.Defects, AppliedResearchContext.FullProduction, -12, "applied.tools.import"),
        Node("tools.scene", Tools, TechBranch.ProgramBase, 3, 26, SkillType.Program, 3, SkillType.Art, 2,
            AppliedResearchMetric.BuildSpeed, AppliedResearchContext.OwnEngine, 8, "applied.tools.import", "applied.media.batch"),

        Node(PacketSwitching, Network, TechBranch.Network, 1, 12, SkillType.Network, 2, SkillType.Program, 1,
            AppliedResearchMetric.NetworkCapability, AppliedResearchContext.Network, 0),
        Node(LocalNetworking, Network, TechBranch.Network, 1, 14, SkillType.Network, 2, SkillType.Program, 1,
            AppliedResearchMetric.NetworkCapability, AppliedResearchContext.Network, 0, "save_system"),
        Node(Internetworking, Network, TechBranch.Network, 2, 24, SkillType.Network, 3, SkillType.Program, 2,
            AppliedResearchMetric.NetworkCapability, AppliedResearchContext.Network, 0, PacketSwitching, LocalNetworking),
        Node(Routing, Network, TechBranch.Network, 3, 32, SkillType.Network, 4, SkillType.Program, 2,
            AppliedResearchMetric.NetworkCapability, AppliedResearchContext.Network, 0, Internetworking),
        Node(Access, Network, TechBranch.Network, 4, 36, SkillType.Network, 4, SkillType.Program, 3,
            AppliedResearchMetric.NetworkCapability, AppliedResearchContext.Network, 0, Routing),
        Node(Web, Network, TechBranch.Network, 4, 30, SkillType.Network, 3, SkillType.Program, 3,
            AppliedResearchMetric.NetworkCapability, AppliedResearchContext.Network, 0, Internetworking, "applied.storage.index")
    ];

    private static readonly ImmutableDictionary<string, AppliedResearchDefinition> ById =
        Definitions.ToImmutableDictionary(d => d.Id, StringComparer.Ordinal);

    internal static AppliedResearchDefinition Find(string id) => id == null ? null : ById.GetValueOrDefault(id);

    private static AppliedResearchDefinition Node(string code, string domain, TechBranch branch, int level, int work,
        SkillType primary, int primaryLevel, SkillType? secondary, int secondaryLevel,
        AppliedResearchMetric metric, AppliedResearchContext context, int percent, params string[] prerequisites)
    {
        string id = code.StartsWith("applied.", StringComparison.Ordinal) ? code : "applied." + code;
        return new(new TechInfo(id, branch, level, work, primary, primaryLevel, secondary, secondaryLevel,
            string.Join("|", prerequisites)), domain, [.. prerequisites], new(metric, context, percent));
    }
}
