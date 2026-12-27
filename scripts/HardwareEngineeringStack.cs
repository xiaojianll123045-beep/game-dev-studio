using System;
using System.Linq;

// Compute in GOP/s, DRAM and VRAM in GB/s, storage in MB/s. Workload is owned by the caller.
public sealed record HardwareEngineeringWorkload(double Compute, double RamMb, double DramGb, double VramGb, double StreamMb, double OpsPerByte, double AssemblyRatio = 0);
public readonly record struct HardwareEngineeringBar(double Os, double App)
{
    public double Margin => 1 - Os - App;
}
public sealed record HardwareEngineeringProfile(HardwareEngineeringBar Cpu, HardwareEngineeringBar Ram, HardwareEngineeringBar Dram,
    HardwareEngineeringBar Vram, HardwareEngineeringBar Storage, double Pressure, double Effective, int Fps, string Verdict, string Crash,
    double PortMonths, double[] Cores, double AddressableMb)
{
    public HardwareEngineeringPlugin MissingPlugins { get; init; }
    public bool KernelBlocked { get; init; }
}

internal static class HardwareEngineeringStack
{
    internal static bool HasCap(IndustryHardwareBlueprint b, string cap) => cap switch {
        "Timer" => true, "Dma" or "Bus" => b.Architecture >= 2,
        "Mmu" => b.Architecture >= 2, "Wide" => b.Architecture >= 5 && b.Memory >= 3,
        "Shader" => b.Accelerator != IndustryAccelerator.None && b.Architecture >= 3,
        "Coherent" => b.Architecture >= 3, "Translation" => b.Architecture >= 2,
        "Ring" => b.SecurityChip || b.Architecture >= 4, "Virtual" => b.Architecture >= 5, _ => false };

    internal static HardwareEngineeringPlugin Supported(IndustryHardwareBlueprint b, HardwareEngineeringPlugin requested)
    {
        var supported = HardwareEngineeringPlugin.None;
        foreach (var node in HardwareEngineeringBalance.Nodes.Value)
            if (requested.HasFlag(node.Flag) && supported.HasFlag(node.Requires) && HasCap(b, node.Cap)) supported |= node.Flag;
        return supported;
    }

    internal static double MemoryKb(IndustryHardwareBlueprint b) => IndustryTechnologyState.GenerationMemoryKB(b.Architecture) * b.Memory;
    internal static double MemoryMb(IndustryHardwareBlueprint b) => MemoryKb(b) / 1024;
    internal static double AddressableKb(IndustryHardwareBlueprint b, bool wideKernel) =>
        Math.Min(MemoryKb(b), IndustryTechnologyState.AddressLimitKB(b.Architecture, wideKernel));
    internal static int MemoryTiers(int architecture) => architecture == 1 ? 1 : Math.Min(8, architecture + 1);
    internal static double DramGb(IndustryHardwareBlueprint b) => HardwareEngineeringBalance.Get("dramBaseGb") * Math.Pow(HardwareEngineeringBalance.Get("bandwidthGrowth"), b.Architecture + b.BusTier - 2);
    internal static HardwareEngineeringWorkload Typical(IndustryHardwareBlueprint b) => new(8 * Math.Pow(1.72, b.Architecture - 1),
        IndustryTechnologyState.GenerationMemoryKB(b.Architecture) / 1024 * .75, DramGb(b) * .62, b.Accelerator == IndustryAccelerator.None ? 0 : DramGb(b) * .4,
        HardwareEngineeringBalance.At("storageMb", (int)b.Medium) * .55, HardwareEngineeringBalance.Get("opsPerByte"));

    internal static HardwareEngineeringProfile Profile(IndustryHardwareBlueprint b, HardwareEngineeringWorkload w, double raw, double compiler,
        double compat = 0, bool port = false, bool otherIsa = false, double memoryLoad = 1,
        (double Cpu, double Ram)? preloadOverhead = null)
    {
        var plugins = Supported(b, b.Plugins);
        var overhead = preloadOverhead ?? GameManager.IndustryOsKernelOverhead(b, plugins, MemoryMb(b));
        double os = overhead.Cpu;
        int cores = Math.Clamp(1 + (b.Architecture - 1) / 2, 1, 8);
        double parallel = plugins.HasFlag(HardwareEngineeringPlugin.Smp) ? 1 : 1d / cores;
        double platform = raw * Math.Max(.05, compiler) * (1 - os) * (1 - Math.Clamp(compat, 0, .75)) * parallel;
        bool wide = plugins.HasFlag(HardwareEngineeringPlugin.Wide), paging = plugins.HasFlag(HardwareEngineeringPlugin.Paging);
        double addressable = AddressableKb(b, wide) / 1024;
        double dram = DramGb(b), vram = b.Accelerator == IndustryAccelerator.None ? 0 : dram * (b.Accelerator == IndustryAccelerator.Graphics ? 1.8 : 2.5);
        double osBus = os * .45, memEff = dram * (1 - osBus) * (plugins.HasFlag(HardwareEngineeringPlugin.Smp) ? 1.1 : 1);
        double pressure = platform / Math.Max(.001, memEff * Math.Max(.01, w.OpsPerByte) / Math.Max(1, memoryLoad));
        double effective = platform / Math.Max(1, pressure);
        double ramUse = Math.Max(0, w.RamMb) / addressable;
        double sharedGraphics = vram == 0 ? w.VramGb : 0;
        var cpu = new HardwareEngineeringBar(os, (1 - os) * w.Compute / Math.Max(.001, effective));
        var memory = new HardwareEngineeringBar(overhead.Ram, ramUse);
        var bus = new HardwareEngineeringBar(osBus, (w.DramGb + sharedGraphics) * memoryLoad / dram);
        var video = new HardwareEngineeringBar(vram > 0 ? osBus : 0, vram > 0 ? w.VramGb * memoryLoad / vram : 0);
        double pageIo = paging ? Math.Max(0, -memory.Margin) * w.RamMb : 0;
        var storage = new HardwareEngineeringBar(os * .2, (w.StreamMb + pageIo) / HardwareEngineeringBalance.At("storageMb", (int)b.Medium));
        bool addressWall = w.RamMb * 1024 > IndustryTechnologyState.AddressLimitKB(b.Architecture, wide);
        string verdict = addressWall ? "address" : memory.Margin < 0 && !paging ? "ram" : storage.Margin < 0 ? "storage" :
            video.Margin < 0 ? "vram" : pressure > 1 || bus.Margin < 0 ? "dram" : cores > 1 && parallel < 1 ? "smp" : cpu.Margin < 0 ? "cpu" : "ok";
        double load = Math.Max(1, new[] { cpu, bus, video, storage }.Max(x => x.App / Math.Max(.01, 1 - x.Os)));
        var missing = b.Plugins & ~plugins;
        bool kernelBlocked = b.Kernel != HardwareEngineeringKernel.Monitor && !plugins.HasFlag(HardwareEngineeringPlugin.Preempt) ||
            b.Kernel == HardwareEngineeringKernel.Full && !plugins.HasFlag(HardwareEngineeringPlugin.Hal);
        int fps = missing != 0 || kernelBlocked || addressWall || memory.Margin < 0 && !paging ? 0 : (int)Math.Clamp(60 / load, 1, 240);
        string crash = fps == 0 ? "high" : !plugins.HasFlag(HardwareEngineeringPlugin.Preempt) && cpu.App > .7 || b.AbiDepth >= 8 ? "medium" : "low";
        double portMonths = port ? (1 + 3 * (1 - Math.Clamp(compiler, 0, 1)) + (otherIsa ? 4 * Math.Clamp(w.AssemblyRatio, 0, 1) : 0)) *
            (plugins.HasFlag(HardwareEngineeringPlugin.Hal) ? .5 : 1) * (plugins.HasFlag(HardwareEngineeringPlugin.Graphics) ? .7 : 1) : 0;
        double busy = Math.Clamp(cpu.App + os, 0, 1);
        return new(cpu, memory, bus, video, storage, pressure, effective, fps, verdict, crash, portMonths,
            Enumerable.Range(0, cores).Select(i => i == 0 || parallel == 1 ? busy : 0).ToArray(), addressable) { MissingPlugins = missing, KernelBlocked = kernelBlocked };
    }
}
