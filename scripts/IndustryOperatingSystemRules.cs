using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

// One scenario object in the hardware balance file controls the economy and the units
// used by both the studio and empire software adapters. Rows are GOP/s, MB, GB/s,
// GB/s, MB/s and operations per byte in HardwareEngineeringWorkload order.
internal sealed record IndustryOsFeature(int Months, double Cpu, double RamMb);
internal sealed record IndustryOsRules(double CompilerMaturity, double ReleaseCost, double GuiCost, double CertificationCost,
    int SupportMonths, double SupportPerMonth, double OemFee, double ServiceFee, double LicensedAdoption, double OpenAdoption,
    double MonthlyRetention, double SdkAdoption, double RegulatoryRate, double ReviewThreshold, int ReviewMonths,
    double BreakRetention, double BreakBrandLoss, int AbiDepthLimit, double ShimRecovery, int LayersPerDelay,
    double ApiOpenPort, double ApiClosedPort, double DriverBugRate, double ArtCostFactor, double CadDesignFactor,
    double MediaPromotionFactor, double ModelArtFactor, double EnterpriseAdoption, double ProjectAdoption,
    double StudioScopeLoad, double StudioFeatureLoad, double StudioAiLoad, double GameOpsPerByte,
    double GameStreamPerStorage, double GameVideoShare, string[] StudioGenreIds, Dictionary<string,double[]> Workloads,
    double ShimCpu, double ShimRamFraction, int ProjectValidationCredit, Dictionary<string,IndustryOsFeature> Features)
{
    internal static IndustryOsRules Read(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement.GetProperty("operatingSystem").Deserialize<IndustryOsRules>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (r == null || r.Workloads == null || r.Workloads.Count == 0 || r.StudioGenreIds?.Length != 4 ||
            r.Features == null || Enum.GetValues<HardwareEngineeringPlugin>().Where(f => f != HardwareEngineeringPlugin.None).Any(f =>
                !r.Features.TryGetValue(f.ToString(), out var n) || n == null || n.Months <= 0 || !(n.Cpu is >= 0 and < 1) || !double.IsFinite(n.RamMb) || n.RamMb < 0) ||
            !(r.ShimCpu is >= 0 and < 1) || !(r.ShimRamFraction is >= 0 and < 1) || r.ProjectValidationCredit < 0 ||
            !r.StudioGenreIds.All(r.Workloads.ContainsKey) || r.Workloads.Values.Any(a => a?.Length != 6 || a.Any(v => !double.IsFinite(v) || v < 0) || a[5] <= 0) ||
            r.CompilerMaturity is <= 0 or > 100 || r.MonthlyRetention is <= 0 or >= 1 || r.SupportMonths < 1 || r.ReviewMonths < 1 ||
            r.AbiDepthLimit < 1 || r.LayersPerDelay < 1 || r.GameOpsPerByte <= 0 ||
            new[]{r.ReleaseCost,r.GuiCost,r.CertificationCost,r.SupportPerMonth,r.OemFee,r.ServiceFee,r.LicensedAdoption,r.OpenAdoption,
                r.RegulatoryRate,r.ReviewThreshold,r.ApiOpenPort,r.ApiClosedPort,r.DriverBugRate,r.ArtCostFactor,r.CadDesignFactor,
                r.MediaPromotionFactor,r.ModelArtFactor,r.GameStreamPerStorage}.Any(v => !double.IsFinite(v) || v <= 0))
            throw new JsonException("Invalid operatingSystem scenario balance");
        return r;
    }

    internal (double Cpu, double Ram) Overhead(IndustryHardwareBlueprint board, HardwareEngineeringPlugin enabled, double physicalMb)
    {
        double floor = HardwareEngineeringBalance.At("kernelFloor", (int)board.Kernel);
        double cpu = floor + ShimCpu * board.AbiDepth, ram = floor + ShimRamFraction * board.AbiDepth;
        foreach (var node in HardwareEngineeringBalance.Nodes.Value) {
            if (!enabled.HasFlag(node.Flag)) continue;
            var f = Features[node.Id];
            cpu += f.Cpu;
            ram += f.RamMb / physicalMb;
        }
        return (Math.Min(1, cpu), Math.Min(1, ram));
    }

    internal HardwareEngineeringWorkload Software(string archetype, double scale = 1)
    {
        if (!Workloads.TryGetValue(archetype, out var w)) return null;
        return new(w[0] * scale, w[1] * scale, w[2] * scale, w[3] * scale, w[4] * scale, w[5]);
    }

    internal HardwareEngineeringWorkload Studio(int genre, int scope, int features, int ai) => Software(StudioGenreIds[genre],
        1 + scope * StudioScopeLoad + System.Numerics.BitOperations.PopCount((uint)features) * StudioFeatureLoad + ai * StudioAiLoad);

    internal HardwareEngineeringWorkload Game(double compute, double ramMb, double storage, double assembly, double assetShare)
    {
        double bandwidth = compute / GameOpsPerByte;
        double video = bandwidth * GameVideoShare * Math.Clamp(assetShare, 0, 1);
        return new(compute, ramMb, bandwidth - video, video, storage * GameStreamPerStorage, GameOpsPerByte, assembly);
    }
}
