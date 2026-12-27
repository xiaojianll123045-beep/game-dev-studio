using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

// Percentages are saved as integers so that a reopened draft and a signed design use the same inputs.
public sealed record EngineeringAxes(int Simulation, int Assets, int Systems, int Difficulty, int Session, int Social, int Narrative)
{
    internal bool Valid => Axis(Simulation) && Axis(Assets) && Axis(Systems) && Axis(Difficulty) && Axis(Session) && Axis(Social) && Axis(Narrative);
    private static bool Axis(int value) => value is >= 0 and <= 100;
    internal double Affinity(EngineeringAxes other) => other == null ? 1 : 1 - (Math.Abs(Difficulty - other.Difficulty) +
        Math.Abs(Session - other.Session) + Math.Abs(Social - other.Social) + Math.Abs(Narrative - other.Narrative)) / 400d;
    internal double Coverage => Math.Pow(Systems / 100d, 2);
}

internal sealed record EngineeringBalance(int DefaultAxis, int FeatureThreshold, int SimulationCompute, int SystemCompute,
    int AssetStorage, int BaseRamKB, int SimulationRamKB, int AssetRamKB, int ComponentRamKB, int BaseRamLimitKB,
    int BaseComplexityLimit, int SystemCoverage, int ArtMonths, int ArtBudget, int PrototypeBaseBudget,
    int ResidualBugs, int ResidualDebt, int QualityGain, double Gate, int LargeTeam, double LargeTeamGate,
    double PrototypeMinShare, double PrototypeMaxShare, int SmallCrew, int LargeCrew, double ConfidenceBase,
    double LoadPenalty, double ConflictPenalty, double ValidationWeight, double LeadBonus, double SampleNoise,
    double IterationBonus, int DelayMin, int DelayMax, double RiskCap, double RebootStart, double RebootEnd,
    double BurnMin, double BurnMax, int FatigueLoss, int LoyaltyLoss, double CutScale, double CutConfidence,
    int MarketWindow, double FatiguePerTitle, int MaxFatigue, int AudienceWeight, double PackedShare, int PackingCpu, int PackingDebt, int DiscoveryBonus, int DateTestKB, double TrimLoad, double ReworkLoad)
{
    internal EngineeringAxes Starter => new(DefaultAxis, DefaultAxis, DefaultAxis, DefaultAxis, DefaultAxis, DefaultAxis, DefaultAxis);
    internal static int Units(double value) => (int)Math.Ceiling(value);
    internal (int Cpu, int Storage, int Ram, int Complexity) Resources(EngineeringAxes a, int components) =>
        (Units((SimulationCompute * a.Simulation + SystemCompute * a.Systems) / 100d), Units(AssetStorage * a.Assets / 100d),
         BaseRamKB + components * ComponentRamKB + Units((SimulationRamKB * a.Simulation + AssetRamKB * a.Assets) / 100d),
         1 + components + Units(SystemCoverage * a.Coverage));
    internal long ArtCost(EngineeringAxes a) => PrototypeBaseBudget + (long)Math.Round(ArtBudget * a.Assets / 100d);
    internal long Prototype(long total, float scale) => (long)Math.Ceiling(total * (PrototypeMinShare + Math.Clamp(scale, 0, 1) * (PrototypeMaxShare - PrototypeMinShare)));
    internal int Crew(float scale, int available) => Math.Min(available, SmallCrew + (int)Math.Round((LargeCrew - SmallCrew) * Math.Clamp(scale, 0, 1)));
    internal double Confidence(EngineeringAxes a, double load, double validation, bool specialist, string id, int iteration) =>
        Math.Clamp(ConfidenceBase - LoadPenalty * load - ConflictPenalty * Math.Abs(a.Systems - a.Simulation) / 100d +
            ValidationWeight * Math.Clamp(validation, 0, 1) + (specialist ? LeadBonus : 0) + IterationBonus * iteration +
            SampleNoise * (Draw(id, iteration, "validation") * 2 - 1), 0, 1);
    internal static double Draw(string id, int iteration, string purpose)
    {
        var bytes = Encoding.UTF8.GetBytes(FormattableString.Invariant($"engineering/v1/{id}/{iteration}/{purpose}"));
        return BinaryPrimitives.ReadUInt32LittleEndian(SHA256.HashData(bytes)) / (1d + uint.MaxValue);
    }
    internal int Delay(string id, int iteration) => DelayMin + (int)(Draw(id, iteration, "delay") * (DelayMax - DelayMin + 1));
    internal double Risk(double confidence, double gate) => Math.Clamp(gate - confidence, 0, RiskCap);
    internal double Burn(string id, int iteration) => BurnMin + (BurnMax - BurnMin) * Draw(id, iteration, "burn");
    internal double RebootAt(string id, int iteration, double confidence, double gate) => Draw(id, iteration, "reboot") < Risk(confidence, gate)
        ? RebootStart + (RebootEnd - RebootStart) * Draw(id, iteration, "progress") : 0;
}

public enum PrototypePhase { Research, Review, Production, Redesign }
public sealed class PrototypeReceipt
{
    public PrototypePhase Phase { get; set; }
    public long TotalBudget { get; set; }
    public long PrototypeFee { get; set; }
    public long ProductionPaid { get; set; }
    public long SunkBudget { get; set; }
    public int Iterations { get; set; }
    public int ResumeMonth { get; set; }
    public int Crew { get; set; }
    public double Confidence { get; set; }
    public double Gate { get; set; }
    public int? ReviewMonth { get; set; }
    public double RebootAt { get; set; }
    public bool Rebooted { get; set; }
    public bool Reduced { get; set; }
    public double RouteDifficulty { get; set; } = 1;
    public bool RouteReviewed { get; set; }
    public int DateProbeKB { get; set; }
    internal long Remainder => Math.Max(0, TotalBudget - PrototypeFee);
}
