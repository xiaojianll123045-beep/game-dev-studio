#if DM_OPENING_PROBE || DM_SAVINGS_PROBE
using System;
using System.Collections.Generic;
using System.IO;

// Host adapters for the standalone processes. Funding, market calendar entry, wallet and refunds use production code.
namespace Godot
{
    internal static class OS
    {
        internal static string GetExecutablePath() => Environment.ProcessPath;
        internal static bool HasFeature(string feature) => feature == "editor";
    }
    internal static class ProjectSettings
    {
        internal static string GlobalizePath(string path) => Directory.GetCurrentDirectory();
    }
}

internal static class Loc
{
    internal static string UiText(string zh, string en) => en;
    internal static string Tr(string key) => key;
}
internal enum Platform { PC, Console, Mobile }
internal static class RegionalMarket { internal static readonly string[] Regions = ["AU"]; }
internal static class EmpireRegionalEconomyData
{
    internal static (double LowIncome, double MiddleIncome, double HighIncome, double Potential) Annual(string region, int year) => default;
    internal static long[] SplitMarketUnits(long amount, int year) => [amount];
    internal static double MarketShare(string region, int year) => 1;
}

public partial class GameManager
{
    private static readonly StringComparer DmRetailOrdinal = StringComparer.Ordinal;
    private readonly GameDevManager _devMgr;
    internal GameManager() => _devMgr = new(this);
    internal bool HasIndustryCampaign => true;
    internal int GameMonth => DynamicMarketMonth.Month;
    internal DmProbeMonth DynamicMarketMonth { get; private set; } = new(1);
    internal DmProbeState DynamicMarket { get; } = new();
    internal IndustryCampaignData Industry { get; } = new();
    internal DmProbeMonth Kernel { get; } = new(0);
    internal IndustryReplayState ReplayStreams => null;
    internal ProbeConsumers GameConsumers { get; } = new();
    internal int CalendarYearAt(int month) => 1960;
    internal double RegionalHouseholdBudgetPower(string region) => 1;
    internal double RegionalNominalPurchasingPower(string region) => 1;
    internal void ApplyConsumerDemand(string region, int month, ProbeDemand demand) { }
    private IEnumerable<DmCohortOpeningSource> DmCohortOpeningSources(int month) => [];
    private IEnumerable<DmCohortOpeningSource> DmCohortOpeningSources(string region, int month) => [];
    private sealed record GameDeviceCohort(string System, string Hardware, int Major, bool BallyBasicReady, double Units);
    private IEnumerable<GameDeviceCohort> B04OpeningGameDevices(string region, Platform form, int month) => [];
    private IEnumerable<GameDeviceCohort> GameDeviceCohorts(string region, Platform form, int month) => [];
    internal void OpenCountryProbe(int month, HouseholdWallet wallet)
    {
        DynamicMarketMonth = new(month);
        Industry.HouseholdBook = new(month, new() { ["AU"] = wallet });
        DmCohortBeginMonth();
    }
    internal void SetCountryProbePeriod(int month, HouseholdWallet wallet)
    {
        DynamicMarketMonth = new(month);
        Industry.HouseholdBook = new(month, new() { ["AU"] = wallet });
    }
#if DM_SAVINGS_PROBE
    internal void RefundCountryProbe(DmRetailReceipt receipt, string key, int month) =>
        ApplyDmExactRefund(receipt, key, receipt.Units * receipt.UnitMinor, receipt.Units, month);
#endif
#if DEBUG
    internal Action<ConsumerPoolKey, object> ConsumerOpeningObserved => null;
#endif
}

internal sealed record DmProbeMonth(int Month) { internal int Seed => 147; internal DmRetailMonth Retail => null; }
internal sealed class DmProbeState { internal DmCohortState Cohorts { get; } = new(); }
public partial class GameDevManager
{
    private readonly GameManager _gm;
    internal GameDevManager(GameManager manager) => _gm = manager;
    private (long, long, long, long) ConsumerGameCensus(string region, int month) => default;
}
internal sealed record ConsumerPoolKey(int Month, string Region, int Band);
internal sealed record ProbeHoldings(int Month, double[] Units);
internal sealed class ProbeDemand { internal double[] Waiting { get; init; } = []; internal double[] CheckoutWaiting { get; init; } = []; }
internal sealed class ProbeConsumers
{
    internal int LastMonth { get; set; } = -1;
    internal Dictionary<string, ProbeDemand> Regions { get; set; } = new();
    internal Dictionary<string, ProbeHoldings> Holdings { get; } = new();
    internal List<string> CheckedOut { get; } = new();
    internal List<string> Catalog { get; } = new();
    internal List<string> MonthlyModifiers { get; } = new();
    internal ConsumerSettlementLedger OpenSettlementMonth(int month) => new();
}
internal static class ConsumerChoice
{
    internal const int IncomeBands = 3;
    internal static double[] RecoverHoldings(ProbeHoldings held, int month) => held?.Units ?? [];
    internal static ProbeDemand OpenRegion(string region, int year, long households, long opportunities, double power, long mobile, ProbeDemand previous) => new();
}
internal sealed class ConsumerSettlementLedger
{
    internal static object OpeningFunding(ProbeDemand demand, int band) => null;
    internal void OpenPool(ConsumerPoolKey key, object funding) { }
}
#endif
