using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// Persist the market alongside the rest of the industry kernel.
public sealed class DmCoreState : IJsonOnDeserializing, IJsonOnDeserialized
{
    public const int LegacyVersion = 1;
    public const int ConsumerVersion = 2;
    public const int CurrentVersion = 3;
    public int Version { get; set; } = ConsumerVersion;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int UnitRulesVersion { get; set; } = DmUnitIntegrationMigration.RuleVersion;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DmUnitMigrationReceipt UnitMigration { get; set; }
    public DmCountryUnitState CountryUnits { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DmEnterpriseState Enterprise { get; set; }
    public int LastClosedMonth { get; set; } = -1;
    public DmCohortState Cohorts { get; set; } = new();
    public DmTrustState Trust { get; set; } = new();
    public DmSurveyState Survey { get; set; } = new();
    public DmHistoryState History { get; set; } = new();
    public DmGenreState Genre { get; set; } = new();
    public DmBusinessState Business { get; set; } = new();
    public DmAdvisorState Advisor { get; set; } = new();
    public DmRetailState Retail { get; set; } = new();

    void IJsonOnDeserializing.OnDeserializing()
    {
        Version = LegacyVersion;
        UnitRulesVersion = 0;
        CountryUnits = null;
    }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Business == null || Survey == null || !Business.IsValid())
            throw new JsonException("Invalid dynamic market interview state");
        DmBusinessInterviewConsent.MigrateLegacy(Business, Survey);
    }

    internal void Validate(int kernelMonth)
    {
        if (Version is not (LegacyVersion or ConsumerVersion or CurrentVersion) || LastClosedMonth < -1 || LastClosedMonth > kernelMonth ||
            Cohorts == null || Trust == null || Survey == null || History == null || Genre == null ||
            Business == null || Advisor == null || Retail == null || !Business.IsValid() ||
            Business.OpenMonth > kernelMonth ||
            Trust.LastFrozenMonth < -1 || Trust.LastFrozenMonth > kernelMonth || Survey.LastClosedMonth > kernelMonth)
            throw new JsonException("Invalid dynamic market state");
        if (Genre.Arrivals == null || Genre.ClosedMonth > kernelMonth ||
            Genre.Arrivals.Months.Any(month => Genre.ClosedMonth is not int closed || month > closed || month > kernelMonth))
            throw new JsonException("Genre arrival archive exceeds the closed month");
        if ((Version == CurrentVersion) != (Enterprise != null))
            throw new JsonException("Dynamic market enterprise block and format disagree");
        DmCohortService.Validate(Cohorts, kernelMonth, Retail);
        if (Version == LegacyVersion)
        {
            if (UnitRulesVersion != 0 || UnitMigration != null || CountryUnits != null ||
                Cohorts.Groups.Exists(group => group.SavingsBuckets != null))
                throw new JsonException("Unit migration metadata requires dynamic market format 2");
            return;
        }
        if (UnitRulesVersion != DmUnitIntegrationMigration.RuleVersion || CountryUnits == null)
            throw new JsonException("Unsupported dynamic market unit rules or missing country units");
        if (CountryUnits.Month != LastClosedMonth &&
            !(CountryUnits.Month == -1 && UnitMigration?.SourceMarketMonth == LastClosedMonth))
            throw new JsonException("Country unit and market watermarks disagree");
        DmCountryUnits.Validate(CountryUnits, kernelMonth);
        DmUnitIntegrationMigration.Validate(UnitMigration, kernelMonth, LastClosedMonth);
        Enterprise?.Validate(kernelMonth);
    }
}

internal sealed class DmCoreMonth(int month, int seed)
{
    internal int Month { get; } = month;
    internal int Seed { get; } = seed;
    internal DmTrustSnapshot Trust { get; set; }
    internal DmRetailMonth Retail { get; set; }
    internal DmUnitMarketEvidence UnitMarketEvidence { get; } = new();
    internal ILookup<string, (DmUnitMarketQuote Quote, DmUnitMarketCount Counts)> DesktopDemandByProduct { get; set; }
    internal List<DmSurveySample> PermittedSurveySamples { get; } = [];
}

public partial class GameManager
{
    internal DmCoreState DynamicMarket => Kernel.DynamicMarket;
    internal DmCoreMonth DynamicMarketMonth { get; private set; }

    private void BeginDmEnterpriseMonth()
    {
        if (!HasIndustryCampaign || Kernel.InFlight != GameMonth) return;
        var market = DynamicMarket;
        if (market.Enterprise == null)
        {
            if (market.Version != DmCoreState.ConsumerVersion || Kernel.Month != 0 || GameMonth != 1)
                throw new InvalidOperationException("Enterprise activation requires a verified opening or a migration checkpoint");
            market.Enterprise = new DmEnterpriseState { EffectiveMonth = 1, LastCommittedMonth = 0 };
            market.Version = DmCoreState.CurrentVersion;
        }
        if (market.Enterprise.Begin(GameMonth, Kernel.Month))
        {
            ImportAnnualFirmCountries(GameMonth);
            FreezeDmFirmUnits(GameMonth);
        }
    }

#if DEBUG
    // Keep the one-shot QA callback outside the model restored by the month journal.
    internal static Action<GameManager> KernelAfterFirmClosedAccountsProbe;
#endif

    private void CommitDmEnterpriseMonth()
    {
        if (!HasIndustryCampaign || Kernel.InFlight != GameMonth || DynamicMarket.Enterprise is not { } enterprise)
            return;
        if (enterprise.OpenMonth == GameMonth)
        {
            RecordDmFirmClosedAccounts(GameMonth);
#if DEBUG
            if (SteamManager.QaIsolationActive && KernelAfterFirmClosedAccountsProbe is { } probe)
            {
                KernelAfterFirmClosedAccountsProbe = null;
                probe(this);
            }
#endif
        }
        enterprise.Commit(GameMonth);
    }

    private void RefreshCommittedDmUnitViews()
    {
        _dmUnitPublishedViews = null;
        if (!HasIndustryCampaign) return;
        try { RefreshDmUnitReadModels(DynamicMarket.CountryUnits, playerRisk: ReadDmFirmPlayerRisk(Kernel.Month)); }
        catch (Exception ex) { Godot.GD.PushWarning($"[DM] Unit snapshot publication failed: {ex.Message}"); }
    }

    private void OpenDmCoreMonth()
    {
        if (!HasIndustryCampaign || DynamicMarketMonth != null || GameMonth <= DynamicMarket.LastClosedMonth) return;
        // The normal OpenLedger phase already opened the enterprise month.
        if (DynamicMarket.Enterprise?.OpenMonth != GameMonth) BeginDmEnterpriseMonth();
        ulong seed = ReplayStreams?.DomainSeed("dynamic-market") ?? (ulong)_calendar.StartYear;
        DynamicMarketMonth = new(GameMonth, unchecked((int)(seed ^ (seed >> 32))));
        OpenEcoConsumerBudget();
        DmCohortBeginMonth();
        if (DynamicMarket.Version >= DmCoreState.ConsumerVersion) OpenDmCountryUnits();
        DmBusinessOpenMonth();
        ProcessDmTrustPublicDemos(DynamicMarketMonth.Month);
#if DEBUG
        RecordDmRetailDiagnostics(DynamicMarketMonth, "open");
#endif
    }

    private void CloseDmCoreSurvey()
    {
        if (DynamicMarketMonth is not { } active) return;
#if DEBUG
        RecordDmRetailDiagnostics(active, "close");
#endif
        CloseDmSurveyMonth(active.Month, active.PermittedSurveySamples);
        CloseDmAdvisorMonth(active.Month);
    }

    private void CompleteDmCoreMonth()
    {
        if (DynamicMarketMonth is not { } active)
        {
            if (DynamicMarket.Enterprise?.OpenMonth == GameMonth) SealDmFirmHardwareStockout(null);
            CommitDmEnterpriseMonth();
            return;
        }
#if DEBUG
        using (new RivalCloseMeasurement("DmClose.Cohort", GameMonth))
#endif
        DmCohortCloseMonth();
#if DEBUG
        using (new RivalCloseMeasurement("DmClose.History", GameMonth))
#endif
        CloseDmHistoryMonth();
        if (DmBoundedRetailEnabled && DynamicMarket.Version >= DmCoreState.ConsumerVersion)
            DmCohortService.CompactRetailScalarLayers(DynamicMarket.Cohorts, DynamicMarket.Retail);
#if DEBUG
        using (new RivalCloseMeasurement("DmClose.Pack", GameMonth))
#endif
        if (DynamicMarket.Version >= DmCoreState.ConsumerVersion) DmCohortService.PackSavings(DynamicMarket.Cohorts);
#if DEBUG
        using (new RivalCloseMeasurement("DmClose.Statistics", GameMonth))
#endif
        _ = BuildDmUnitMarketStatistics(active);
#if DEBUG
        using (new RivalCloseMeasurement("DmClose.Stock", GameMonth))
#endif
        SealDmFirmHardwareStockout(active);
#if DEBUG
        using (new RivalCloseMeasurement("DmClose.Enterprise", GameMonth))
#endif
        CommitDmEnterpriseMonth();
        DynamicMarket.LastClosedMonth = active.Month;
        DynamicMarketMonth = null;
    }
}
