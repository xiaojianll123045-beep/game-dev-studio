using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

public partial class IndustryCampaignData
{
    public IndustryCrisisState Crisis { get; set; } = new();
}

// Asset keys identify installations, even when two products share a display name.
public sealed record IndustryDateAsset(string Kind, string Id, string Name, int Installed, int Digits)
{
    public int MaintenanceDebt { get; set; }
    public int Repaired { get; set; } = -1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? CapitalId { get; init; }
    [JsonIgnore] public bool Exposed => ExposedAt(int.MaxValue);
    internal bool ExposedAt(int month) => Installed <= month && UnrepairedAt(month) && Digits == 2;

    // Saves written before recorded encoding was required may already have settled under this rule.
    internal bool PreviouslyExposedAt(int month) => UnrepairedAt(month) && (Digits == 2 ||
        Digits == 0 && (Kind is "bios" or "arcade" or "plc" || MaintenanceDebt >= 6));

    // Older settled receipts and already paid audits used this broader rule.
    internal bool LegacyExposedAt(int month) => UnrepairedAt(month) && (Digits == 2 || MaintenanceDebt > 0 ||
        Digits == 0 && Kind is "bios" or "arcade" or "plc");

    private bool UnrepairedAt(int month) => Repaired < 0 || Repaired > month;
}

public sealed record IndustryDateFailure(string Kind, string Id);

public sealed record IndustryDateAuditOrder(string Team, int Started, IndustryDateFailure[][] Batches)
{
    public int Completed { get; set; }
    public int DelayedMonths { get; set; }
}


public sealed record IndustryDateRollover(int Month, string Result, IndustryDateFailure[] Failed,
    long Claims, int TrustLost, int ProductionResumes)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndustryDateFailure[] Assessed { get; init; }
}

public sealed class IndustryRivalDateState
{
    public List<IndustryDateAsset> Assets { get; set; } = new();
    public int AuditBusyUntil { get; set; } = -1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndustryDateFailure[] PendingAudit { get; set; }
    public decimal AuditPaid { get; set; }
    public IndustryDateRollover Rollover { get; set; }
    public decimal ClaimsPaid { get; set; }
    [JsonIgnore] public decimal ClaimsDue => (Rollover?.Claims ?? 0) - ClaimsPaid;
}

public sealed class IndustryRescueDeal
{
    public string Kind { get; set; }
    public int Month { get; set; }
    public float Advance { get; set; }
    public float Principal { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PublisherTitles { get; set; }
    [JsonIgnore] internal int EffectivePublisherTitles => PublisherTitles ?? 2;
    public List<string> RoyaltyTitles { get; set; } = new();
    public float Repaid { get; set; }
}

public sealed record IndustryIncident(string Kind, int Warning, int Starts, int Ends);
public sealed class IndustryCrisisState
{
    public int LastTick { get; set; } = -1;
    public int DateDigits { get; set; }
    public string DecisionProject { get; set; }
    public string DecisionTitle { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string PendingFirmwareDateLine { get; set; }
    public List<IndustryDateAsset> Assets { get; set; } = new();
    public int AuditBusyUntil { get; set; } = -1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndustryDateAuditOrder AuditOrder { get; set; }
    public bool RolloverRead { get; set; }
    public string Rollover { get; set; }
    public float UnpaidMediaCost { get; set; }
    public float ClaimsDue { get; set; }
    public float ClaimsPaid { get; set; }
    public int ProductionResumes { get; set; } = -1;
    public string DistressedRival { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SortedDictionary<int, IndustryRivalDateState> RivalDate { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RivalDateMonth { get; set; }
    public int TrustLost { get; set; }
    public int PressureQuarter { get; set; } = -1;
    public float MonthlyDepreciation { get; set; }
    public bool FirstCareer { get; set; }
    public bool RescueEnabled { get; set; }
    public int DeferredSolvencyMonth { get; set; } = -1;
    public bool RescuePending { get; set; }
    public bool RescueFromLoss { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RescueDeclinedMonth { get; set; }
    public List<IndustryRescueDeal> Deals { get; set; } = new();
    public int WorkResumes { get; set; } = -1;
    public int ProfitYear { get; set; } = -1;
    public float AnnualProfit { get; set; }
    public float RepaymentDue { get; set; }
    public string GoldenTeam { get; set; }
    public int GoldenDue { get; set; }
    public int GoldenContracts { get; set; }
    // The 1982-only release of this feature saved the project without its season.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? HolidaySeasonYear { get; set; }
    [JsonIgnore] internal int EffectiveHolidaySeasonYear => HolidaySeasonYear ?? 1982;
    public string HolidayProject { get; set; }
    public string HolidayTitle { get; set; }
    public string HolidayDecision { get; set; }
    public float HolidaySpend { get; set; }
    public float HolidayBase { get; set; }
    public float HolidayPublisherShare { get; set; }
    public float HolidayBonus { get; set; }
    public int HolidayReleased { get; set; } = -1;
    public bool HolidayReport { get; set; }
    public bool HolidayReportRead { get; set; }
    public int Seed { get; set; }
    public List<IndustryFrontierStandard> Standards { get; set; } = new();
    public IndustryIncident Incident { get; set; }
    public IndustryIncident ConcurrentIncident { get; set; }
    internal IEnumerable<IndustryIncident> ScheduledIncidents()
    {
        if (Incident != null) yield return Incident;
        if (ConcurrentIncident != null) yield return ConcurrentIncident;
    }
}

internal sealed class IndustryCrisisBalance
{
    [JsonPropertyName("wavering_publisher_catalog")] public double WaveringCatalog { get; set; } = .90;
    [JsonPropertyName("losing_publisher_catalog")] public double LosingCatalog { get; set; } = .65;
    [JsonPropertyName("enable_tutorial_rescue")] public bool EnableRescue { get; set; } = true;
    [JsonPropertyName("rescue_cash_coeff")] public double CashCoefficient { get; set; } = .85;
    [JsonPropertyName("rescue_single_loss_ratio")] public double LossRatio { get; set; } = .60;
    [JsonPropertyName("rescue_max_triggers")] public int MaxDeals { get; set; } = 2;
    [JsonPropertyName("rescue_cooldown_quarters")] public int Cooldown { get; set; } = 2;
    [JsonPropertyName("compact_copy_material_cost")] public float CompactCopyCost { get; set; } = 2;
    [JsonPropertyName("four_digit_bom_factor")] public float FullBom { get; set; } = 1.25f;
    [JsonPropertyName("four_digit_extra_months")] public int FullMonths { get; set; } = 6;
    [JsonPropertyName("y2k")] public IndustryDateRules Date { get; set; }
}

internal sealed record IndustryDateAssetRule(int Audit, int ClaimsMultiplier, int Trust, int StopMonths);

internal sealed record IndustryDateRules(Dictionary<string, IndustryDateAssetRule> Assets, int DebtSurcharge,
    int LateAuditMultiplier, int AuditMonths, int MaxTrustLoss)
{
    internal int AuditQuote(IndustryDateAsset asset, int year) =>
        (Assets[asset.Kind].Audit + DebtSurcharge * asset.MaintenanceDebt) * (year == 1999 ? LateAuditMultiplier : 1);

    internal long Claim(IndustryDateAsset asset) => (long)AuditQuote(asset, 1998) * Assets[asset.Kind].ClaimsMultiplier;

    internal IndustryDateRollover Close(IEnumerable<IndustryDateAsset> assets, int month, Func<int, int> yearAt)
    {
        var failed = assets.Where(a => a.ExposedAt(month)).ToArray();
        bool late = assets.Any(a => a.Repaired >= 0 && a.Repaired <= month && yearAt(a.Repaired) == 1999);
        int stop = failed.Select(a => Assets[a.Kind].StopMonths).DefaultIfEmpty().Max();
        return new(month, failed.Length > 0 ? "recall" : late ? "late" : "clear",
            failed.Select(a => new IndustryDateFailure(a.Kind, a.Id)).ToArray(), failed.Sum(Claim),
            Math.Min(MaxTrustLoss, failed.Sum(a => Assets[a.Kind].Trust)), stop > 0 ? month + stop : -1);
    }

    internal bool TryAudit(List<IndustryDateAsset> assets, IndustryDateAsset[] batch, int month, int year,
        int busyUntil, Func<long, bool> pay)
    {
        if (!AuditWindow(year) || month < busyUntil || batch.Length == 0 ||
            batch.Distinct().Count() != batch.Length || batch.Any(a => !a.Exposed || !assets.Contains(a))) return false;
        return pay(AuditTotal(batch, year));
    }

    internal long AuditTotal(IEnumerable<IndustryDateAsset> assets, int year) => assets.Sum(a => (long)AuditQuote(a, year));

    internal IndustryDateAsset[] AffordableAudit(List<IndustryDateAsset> assets, int year, decimal cash) => assets
        .Where(a => a.Exposed).GroupBy(a => a.Kind)
        .Select(group => AffordableBatch(group, year, cash))
        .OrderByDescending(batch => batch.Sum(Claim))
        .ThenByDescending(batch => batch.Length == 0 ? 0 : Assets[batch[0].Kind].StopMonths)
        .FirstOrDefault() ?? [];

    private IndustryDateAsset[] AffordableBatch(IEnumerable<IndustryDateAsset> assets, int year, decimal cash)
    {
        var batch = new List<IndustryDateAsset>();
        foreach (var asset in assets.OrderBy(a => AuditQuote(a, year)).ThenBy(a => a.Installed).ThenBy(a => a.Id, StringComparer.Ordinal))
        {
            int quote = AuditQuote(asset, year);
            if (quote > cash) break;
            cash -= quote;
            batch.Add(asset);
        }
        return batch.ToArray();
    }

    internal static bool AuditWindow(int year) => year is >= 1997 and <= 1999;
}

public partial class GameManager
{
    private IndustryCrisisState Crisis => Industry.Crisis ??= new();
    private static Lazy<IndustryCrisisBalance> CrisisSettings = new(() =>
        JsonSerializer.Deserialize<IndustryCrisisBalance>(FileAccess.GetFileAsString("res://scripts/industry_crisis/balance_config.json"))
        ?? throw new JsonException("Invalid industry crisis balance"));
    private static IndustryCrisisBalance CrisisRules => CrisisSettings.Value;
    private static readonly string[] DateAssetKinds = ["project", "plc", "arcade", "bios", "billing", "compiler"];
    private static IndustryDateRules DateRules => CrisisRules.Date ?? throw new JsonException("Missing Y2K balance");
    private static readonly string[] MacroKinds = ["fire", "tariff", "slump"];
    internal double CrisisFallbackBudget()
    {
        double previousSpend = _res.Cashbook.Where(entry => entry.Amount < 0 &&
            (entry.AccountingMonth ?? PostingMonth(entry.Day)) == GameMonth - 1)
            .Sum(entry => -(double)entry.Amount);
        if (previousSpend > 0) return 3 * previousSpend;
        return 3 * (_empMgr?.Employees.Sum(IndustryPayrollCost) ?? 0);
    }

    private const float GoldenFee = 90000, HolidayBudget = 10000;
    internal static void ValidateIndustryCrisis(IndustryCrisisState state, int month)
    {
        if (state == null || state.LastTick < -1 || state.LastTick > month || state.DateDigits is not (0 or 2 or 4) ||
            !IndustryFrontierStandard.ValidHistory(state.Standards, month) || state.Assets == null || state.Deals == null || state.Rollover is not (null or "clear" or "recall" or "late") ||
            state.ClaimsPaid < 0 || state.ClaimsDue < 0 || state.UnpaidMediaCost < 0 || state.RepaymentDue < 0 ||
            state.HolidaySeasonYear is < 1 or > 9999 || (state.HolidaySeasonYear.HasValue && string.IsNullOrEmpty(state.HolidayProject)) ||
            !ValidDateAssets(state.Assets, month) || state.RescueDeclinedMonth is < 0 || state.RescueDeclinedMonth > month ||
            !ValidPlayerAudit(state, month) || state.RivalDateMonth is < 0 || state.RivalDateMonth > month ||
            state.RivalDate != null && state.RivalDate.Any(row => row.Key <= 0 || !ValidRivalDate(row.Value, month)) ||
            state.ScheduledIncidents().Any(i => !MacroKinds.Contains(i.Kind) && i.Kind != "format" || i.Warning < 0 || i.Warning >= i.Starts || i.Ends <= i.Starts) ||
            (state.ConcurrentIncident != null && (state.Incident == null || state.Incident.Kind == state.ConcurrentIncident.Kind)) ||
            state.Deals.Any(d => d == null || d.Kind is not ("publisher" or "outsource" or "finance") || d.Month < 0 || d.Month > month ||
                d.Principal < 0 || d.Advance < d.Principal || d.Repaid < 0 || d.RoyaltyTitles == null || d.RoyaltyTitles.Count > d.EffectivePublisherTitles ||
                d.PublisherTitles is not null && (d.Kind != "publisher" || d.PublisherTitles is not (1 or 2)) ||
                d.RoyaltyTitles.Distinct().Count() != d.RoyaltyTitles.Count)) throw new JsonException("Invalid industry crisis state");
    }

    private static bool ValidDateAssets(List<IndustryDateAsset> assets, int month) =>
        assets != null && assets.All(a => a != null && DateAssetKinds.Contains(a.Kind) && !string.IsNullOrWhiteSpace(a.Id) &&
            a.Digits is 0 or 2 or 4 && (a.CapitalId == null || a.Kind == "plc" && a.CapitalId > 0) && a.MaintenanceDebt >= 0 && a.Installed >= 0 && a.Installed <= month &&
            a.Repaired <= month && (a.Repaired == -1 || a.Repaired >= a.Installed)) &&
        assets.Select(a => (a.Kind, a.Id)).Distinct().Count() == assets.Count;

    private static bool ValidRivalDate(IndustryRivalDateState state, int month)
    {
        if (state == null || !ValidDateAssets(state.Assets, month) || state.AuditBusyUntil < -1 ||
            state.AuditPaid < 0 || state.ClaimsPaid < 0 || !ValidAuditAssets(state.PendingAudit, state.Assets)) return false;
        if (state.Rollover is not { } receipt) return state.ClaimsPaid == 0;
        if (receipt.Month < 0 || receipt.Month > month || receipt.Result is not ("clear" or "recall" or "late") ||
            receipt.Failed == null || receipt.Claims < state.ClaimsPaid || receipt.TrustLost < 0 ||
            receipt.ProductionResumes != -1 && receipt.ProductionResumes <= receipt.Month ||
            state.Assets.Any(a => a.Installed > receipt.Month)) return false;
        IEnumerable<IndustryDateFailure> Failed(Func<IndustryDateAsset, bool> exposed) => DateAuditAssets(state.Assets.Where(exposed));
        bool validFailureSet;
        if (receipt.Assessed is { } assessed)
        {
            if (!ValidAuditAssets(assessed, state.Assets)) return false;
            var keys = assessed.ToHashSet();
            validFailureSet = receipt.Failed.SequenceEqual(Failed(a => keys.Contains(new(a.Kind, a.Id)) && a.ExposedAt(receipt.Month)));
        }
        else validFailureSet = receipt.Failed.SequenceEqual(Failed(a => a.PreviouslyExposedAt(receipt.Month))) ||
            receipt.Failed.SequenceEqual(Failed(a => a.LegacyExposedAt(receipt.Month)));
        return validFailureSet &&
            (receipt.Failed.Length > 0) == (receipt.Result == "recall") &&
            (receipt.Result == "recall" || receipt.Claims == 0 && receipt.TrustLost == 0 && receipt.ProductionResumes == -1);
    }

    private static bool OwnTitle(GameProject p) => p != null && p.PostRelease is PostReleaseType.None or PostReleaseType.Sequel;
    private IEnumerable<GameProject> CrisisProjects => _devMgr?.Projects.Where(p => OwnTitle(p) && !p.IsReleased) ?? Enumerable.Empty<GameProject>();
    private bool EarlyDateEngineering => HasIndustryCampaign && IndustryYear is >= 1981 and <= 1989;
    private bool EarlyFirmwareDate => HasIndustryCampaign && IndustryYear is >= 1980 and <= 1989;
    private string FirmwareDateLine => "hardware/" + Hardware.Draft.Form;
    private int HardwareDateDigits => WorldTechnology.DateStandard(PlayerTechCompany, FirmwareDateLine) ?? Crisis.DateDigits;
    private bool HardwareDateChoiceNeeded => NeedsHardwareDateChoice(Hardware.Draft);
    private bool NeedsHardwareDateChoice(IndustryHardwareBlueprint board) => EarlyFirmwareDate && FirmwareUsesDates(board) &&
        (WorldTechnology.DateStandard(PlayerTechCompany, "hardware/" + board.Form) ?? Crisis.DateDigits) == 0;
    private static bool FirmwareUsesDates(IndustryHardwareBlueprint board) =>
        board.Form is IndustryDevice.Home or IndustryDevice.Handheld or IndustryDevice.Desktop or IndustryDevice.Touch or IndustryDevice.Arcade;

    private bool AtCenturyRollover => GameMonth > 0 && IndustryYear == 2000 && GameMonth % 12 == 0;

    private bool InstalledDateAsset(IndustryDateAsset asset)
    {
        if (asset.Installed > GameMonth || AtCenturyRollover && asset.Installed == GameMonth || asset.Digits == 0) return false;
        if (asset.Kind is "bios" or "arcade")
            return Hardware.Products.Any(p => "hw/" + p.Id == asset.Id && !p.Retired && p.ShippedUnits > 0);
        if (asset.Kind == "plc")
            return Hardware.Lines.Select((line, index) => (line, index)).Any(row =>
                (asset.CapitalId is int capital ? row.line.CapitalId == capital : "line/" + (row.index + 1) == asset.Id) &&
                row.line.Capacity > 0 && row.line.RetoolUntil <= GameMonth);
        if (asset.Kind is "project" or "billing")
            return _devMgr?.ReleasedGameSources().Any(p => p.DesktopId == asset.Id && p.OriginalReleaseMonth < GameMonth &&
                (asset.Kind == "project" ? p.Sales > 0 && ServerData.OnSale(p, GameMonth - 1) : p.OnlineServices && !IndustryServiceLifeGameEnded(p.DesktopId) &&
                    _serverMgr?.CanHost(p) == true && _liveOpsSys?.HadDateRiskActivity(p, GameMonth) == true)) == true;
        return asset.Kind == "compiler" && WorldTechnology.CanUse(PlayerTechCompany, "compiler");
    }
    private bool EarlyFirmwareCost => EarlyFirmwareDate && FirmwareUsesDates(Hardware.Draft) && HardwareDateDigits == 4;
    internal bool IndustryAuditWindow => HasIndustryCampaign && IndustryDateRules.AuditWindow(IndustryYear);
    internal float IndustryDateBomFactor => EarlyFirmwareCost ? CrisisRules.FullBom : 1f;
    private int IndustryFirmwareExtraMonths => EarlyFirmwareCost ? CrisisRules.FullMonths : 0;
    private bool IndustryWorkHeldAt(int month) => HasIndustryCampaign && (month < Crisis.WorkResumes);
    internal bool IndustryInhousePlanningHeld => IndustryWorkHeldAt(GameMonth);
    internal bool IndustryProjectWorkBlocked => IndustryWorkHeldAt(GameMonth - (_closingMonth ? 1 : 0));
    internal bool IndustryPayRaiseLocked => HasIndustryCampaign && Crisis.Deals.Any(d => d.Kind == "finance" && GameMonth < d.Month + 12);
    internal float IndustryFactoryAvailability => HasIndustryCampaign && (GameMonth < Crisis.ProductionResumes ||
        (AtCenturyRollover && Crisis.Rollover == null && Crisis.Assets.Any(a => a.Kind == "plc" && a.Exposed && InstalledDateAsset(a)))) ? 0 : 1;
    internal float IndustryCrisisMaterialFactor => (LegacyEconomyIncidentActive("fire") ? 1.35f : 1) * (LegacyEconomyIncidentActive("tariff") ? 1.2f : 1);
    internal float IndustryCrisisDemandFactor
    {
        get
        {
            if (!HasIndustryCampaign) return 1;
            float slump = LegacyEconomyIncidentActive("slump") ? .75f : 1;
            return slump * (ActiveIncident("format") || Crisis.Standards.Any(w => w.Result.Length == 0) ? .9f : 1);
        }
    }
    private bool IsActiveShock(IndustryIncident i) => i != null && GameMonth >= i.Starts && GameMonth < i.Ends;
    private bool ActiveIncident(string kind) => HasIndustryCampaign &&
        ((Crisis.Incident?.Kind == kind && IsActiveShock(Crisis.Incident)) ||
         (Crisis.ConcurrentIncident?.Kind == kind && IsActiveShock(Crisis.ConcurrentIncident)));

    // Bank-switched cartridges can hold more data, but an 8-bit CPU still addresses only 64 KB at once.
    private bool ExceedsEarlyRam(GameProject project, out double usedKB, out double limitKB)
    {
        usedKB = project.MemoryUsage * (1024d * 1024);
        limitKB = 0;
        if (project.PerformanceSpec is not { } spec) return false;
        bool eightBit = project.PlatformTarget switch
        {
            { Specification: { } machine } => machine.Architecture == 1,
            { } rival => IndustryTechnologyState.HistoricalWallCount(_calendar.HistoryMonth(rival.ModelQuarter * 3)) == 0,
            _ => IndustryTech.HardwareGenerationAt(spec.SignedMonth) == 1
        };
        limitKB = Math.Min(IndustryTechnologyState.EightBitWindowKB, spec.UsableMemoryKB);
        return eightBit && usedKB > limitKB && (project.Scale >= .5f || project.PostRelease == PostReleaseType.Sequel ||
            project.OnlineServices || project.Blueprint?.ModuleMask > 0 || project.EquippedComponents.Count > 0);
    }

    internal void RegisterIndustryCrisisProject(GameProject project)
    {
        if (!HasIndustryCampaign || !OwnTitle(project) || project.IsReleased) return;
        if (!EarlyDateEngineering)
        {
            if (IndustryYear is >= 1990 and < 2000 && project.OnlineServices)
                RecordIndustryDateAsset("billing", project.DesktopId, project.Name);
            return;
        }
        if (Crisis.Assets.Any(asset => asset.Kind == "project" && asset.Id == project.DesktopId)) return;
        if (NeedsSoftwareDateReview(project))
        {
            if (PendingSoftwareDate == null)
                (Crisis.DecisionProject, Crisis.DecisionTitle) = (project.DesktopId, project.Name);
            QueueDateChoice();
            return;
        }
        int digits = SoftwareDateDigits(project);
        if (digits != 0) ApplySoftwareDateStandard(project, digits);
    }

    internal bool RecordIndustryDateAsset(string kind, string id, string name)
    {
        if (!HasIndustryCampaign) return false;
        int digits = kind switch
        {
            "billing" => Crisis.Assets.Find(asset => asset.Kind == "project" && asset.Id == id)?.Digits ??
                (CrisisProjects.FirstOrDefault(project => project.DesktopId == id) is { } project ? SoftwareDateDigits(project) : Crisis.DateDigits),
            "compiler" => WorldTechnology.DateStandard(PlayerTechCompany, "compiler") ?? 0,
            "bios" => HardwareDateDigits,
            "arcade" => WorldTechnology.DateStandard(PlayerTechCompany, "hardware/Arcade") ?? Crisis.DateDigits,
            "plc" => WorldTechnology.DateStandard(PlayerTechCompany, "hardware/PLC") ?? Crisis.DateDigits,
            _ => Crisis.DateDigits
        };
        int? capitalId = kind == "plc" && Hardware.Lines.LastOrDefault()?.CapitalId is int capital && capital > 0 ? capital : null;
        if (capitalId is int key) id = FormattableString.Invariant($"capital/{key}");
        return TrackDateAsset(Crisis.Assets, kind, id, name, GameMonth, digits, capitalId);
    }

    private bool TrackDateAsset(List<IndustryDateAsset> assets, string kind, string id, string name, int installed, int digits, int? capitalId = null)
    {
        int year = CalendarYearAt(installed);
        if (installed < 0 || installed > GameMonth || year >= 2000 || digits is not (2 or 4) || string.IsNullOrWhiteSpace(id) ||
            !DateAssetKinds.Contains(kind) || assets.Exists(a => a.Id == id && a.Kind == kind)) return false;
        assets.Add(new(kind, id, name ?? "", installed, digits) { CapitalId = capitalId });
        return true;
    }

    private bool ChooseIndustryDate(int digits)
    {
        if (digits is not (2 or 4) || !DateChoiceOpen) return false;
        if (PendingSoftwareDate is { } project)
        {
            RecordDateStandard(SoftwareDateLine(project), digits, project.Name);
            ApplySoftwareDateStandard(project, digits);
            (Crisis.DecisionProject, Crisis.DecisionTitle) = (null, null);
        }
        else
        {
            RecordDateStandard(Crisis.PendingFirmwareDateLine, digits, Loc.Tr("industry.tab.hardware"));
            Crisis.PendingFirmwareDateLine = null;
        }
        Callable.From(QueueNextDateReview).CallDeferred();
        return true;
    }

    private void RecordDateStandard(string line, int digits, string title)
    {
        if (WorldTechnology.RecordDateStandard(new(PlayerTechCompany, line, digits, GameMonth)))
            RecordIndustryMilestone($"date-standard:{line}:{GameMonth}", $"industry.crisis.chose{digits}", title);
    }

    private void QueueNextDateReview()
    {
        foreach (var project in CrisisProjects) RegisterIndustryCrisisProject(project);
        QueueDateChoice();
    }

    private static string SoftwareDateLine(GameProject project) => "software/" +
        (string.IsNullOrWhiteSpace(project.IPName) ? project.DesktopId : project.IPName.Trim().ToUpperInvariant());

    private int SoftwareDateDigits(GameProject project) => WorldTechnology.DateStandard(PlayerTechCompany, SoftwareDateLine(project)) ?? Crisis.DateDigits;

    private bool NeedsSoftwareDateReview(GameProject project)
    {
        int digits = SoftwareDateDigits(project);
        return digits == 2 || digits == 0 && ExceedsEarlyRam(project, out _, out _);
    }

    private void ApplySoftwareDateStandard(GameProject project, int digits)
    {
        if (!TrackDateAsset(Crisis.Assets, "project", project.DesktopId, project.Name, GameMonth, digits)) return;
        if (project.Blueprint?.Prototype is { } prototype) prototype.DateProbeKB = 0;
        project.EstimatedMonths += digits == 4 ? CrisisRules.FullMonths : 0;
        if (digits == 2)
        {
            project.ApplyCappedDebtChange(2);
            project.ApplyMemoryAdjustment(-5, -.05f);
        }
        if (project.OnlineServices) TrackDateAsset(Crisis.Assets, "billing", project.DesktopId, project.Name, GameMonth, digits);
    }

    // Governance calls once per qualifying quarter of high KPI and low pay, against live legacy assets.
    internal void RecordIndustryMaintenancePressure()
    {
        if (!HasIndustryCampaign || IndustryYear >= 1997 || Crisis.PressureQuarter == GameMonth / 3) return;
        Crisis.PressureQuarter = GameMonth / 3;
        foreach (var asset in Crisis.Assets.Where(a => a.Exposed && InstalledDateAsset(a))) asset.MaintenanceDebt = Math.Min(12, asset.MaintenanceDebt + 1);
    }


    private static string AssetTitle(IndustryDateAsset a) => string.IsNullOrEmpty(a.Name) ? CT("asset." + a.Kind) : a.Name;
    private bool GoldEligible => HasIndustryCampaign && IndustryYear is >= 1998 and <= 2000 && Crisis.Assets.Count > 0 &&
        Crisis.Assets.All(a => !a.Exposed && (a.Digits == 4 || a.Repaired >= 0) && (a.Repaired < 0 || CalendarYearAt(a.Repaired) < 1999));
    private IEnumerable<Team> SpareIndustryTeams => _teamMgr?.Teams.Where(t => t.Task == TeamTask.None && t.CurrentProject == null &&
        !t.OnTeamVacation && t.Members.Any(e => !e.OnVacation && e.TrainingLeaveMonths <= 0)) ?? Enumerable.Empty<Team>();
    internal bool IndustryTeamOnAuditContract(Team team) => HasIndustryCampaign && team != null && (team.DesktopId == Crisis.GoldenTeam || TeamHasDateAudit(team));

    private bool AcceptGoldenContract()
    {
        var team = SpareIndustryTeams.FirstOrDefault();
        if (!GoldEligible || Crisis.GoldenTeam != null || team == null || GameMonth < Crisis.AuditBusyUntil) return false;
        Crisis.GoldenTeam = team.DesktopId;
        Crisis.GoldenDue = GameMonth + 3;
        return true;
    }

    private void SettleGoldenContract()
    {
        if (Crisis.GoldenTeam == null) return;
        if (!SpareIndustryTeams.Any(t => t.DesktopId == Crisis.GoldenTeam)) { Crisis.GoldenTeam = null; return; }
        if (GameMonth < Crisis.GoldenDue) return;
        Crisis.GoldenTeam = null;
        Crisis.GoldenContracts++;
        _res.EarnMoney(GoldenFee, "outsource", null, "industry.crisis.gold");
        RecordIndustryMilestone("y2k-gold", "industry.crisis.gold_done");
    }

    private void SettleRollover()
    {
        if (Crisis.Rollover != null || !AtCenturyRollover) return;
        var installed = Crisis.Assets.Where(InstalledDateAsset).ToArray();
        if (installed.Length == 0) return;
        var receipt = DateRules.Close(installed, GameMonth, CalendarYearAt);
        Crisis.Rollover = receipt.Result;
        Crisis.ClaimsDue = receipt.Claims;
        Crisis.ProductionResumes = receipt.ProductionResumes;
        Crisis.TrustLost = receipt.TrustLost;
        if (_devMgr != null) _devMgr.PlayerTrust = Math.Max(0, _devMgr.PlayerTrust - Crisis.TrustLost);
        RecordIndustryMilestone("y2k-rollover", "industry.crisis.rollover." + Crisis.Rollover);
    }

    private IndustryRivalDateState RivalDateState(int company)
    {
        var companies = Crisis.RivalDate ??= new();
        if (!companies.TryGetValue(company, out var state)) companies.Add(company, state = new());
        return state;
    }

    // Only commissioning or an explicit encoding receipt can register a risk asset.
    internal bool RecordIndustryRivalDateAsset(AIStudio studio, string kind, string id, string name, int digits)
    {
        if (!HasIndustryCampaign || IndustryYear >= 2000 || studio is not { IsOperating: true } || digits is not (2 or 4)) return false;
        int company = CompetitorCompanyId(studio.Name);
        return company > 0 && TrackDateAsset(RivalDateState(company).Assets, kind, id, name, GameMonth, digits);
    }

    internal float IndustryRivalFactoryAvailability(IndustryRivalFirm firm)
    {
        if (!HasIndustryCampaign || firm == null || Crisis.RivalDate == null || IndustryYear < 2000) return 1;
        int company = CompetitorCompanyId(firm.Name);
        return Crisis.RivalDate.GetValueOrDefault(company)?.Rollover is { } receipt && GameMonth < receipt.ProductionResumes ? 0 : 1;
    }

    internal void SettleIndustryDateEngineering()
    {
        if (!HasIndustryCampaign || _res == null) return;
        if (Crisis.RivalDateMonth >= GameMonth) return;
        FinishDateAudit();
        int year = IndustryYear;
        if (year < 1997) return;
        if (year > 2000 || year == 2000 && !AtCenturyRollover)
        {
            if (Crisis.RivalDate != null)
                foreach (var company in Crisis.RivalDate.Values) CompleteRivalDateAudit(company);
            return;
        }
        // Earlier releases may already have settled the rollover using their original rules.
        if (Crisis.RivalDate == null && Crisis.Rollover != null) return;
        if (_competitor != null && Crisis.RivalDate is { Count: > 0 })
        {
            ObserveAndSettleRivalDates(year);
            if (AtCenturyRollover && Crisis.DistressedRival == null) SelectRolloverDistress();
        }
        SettleRollover();
        Crisis.RivalDateMonth = GameMonth;
    }

    private void ObserveAndSettleRivalDates(int year)
    {
        var firms = MarketRivals.Firms.ToDictionary(f => f.Name, StringComparer.Ordinal);
        foreach (var studio in _competitor.OperatingStudios)
        {
            int company = CompetitorCompanyId(studio.Name);
            if (company <= 0 || !Crisis.RivalDate.TryGetValue(company, out var state) || state.Rollover != null) continue;
            var installed = InstalledRivalDateAssets(studio, firms.GetValueOrDefault(studio.Name), state.Assets);
            CompleteRivalDateAudit(state);
            if (year == 2000)
            {
                if (!AtCenturyRollover || installed.Count == 0) continue;
                state.Rollover = DateRules.Close(installed, GameMonth, CalendarYearAt) with { Assessed = DateAuditAssets(installed) };
                studio.Reputation = Math.Max(0, studio.Reputation - state.Rollover.TrustLost);
            }
            else if (GameMonth >= state.AuditBusyUntil) AuditRivalDates(studio, state, year, installed);
        }
    }

    private List<IndustryDateAsset> InstalledRivalDateAssets(AIStudio studio, IndustryRivalFirm firm, List<IndustryDateAsset> assets)
    {
        if (assets.Count == 0) return [];
        var releases = studio.Releases.Where(row => row.ReleaseMonth < GameMonth && row.Sales > 0)
            .ToLookup(row => CompetitorAI.GetRivalWorkId(studio, row), StringComparer.Ordinal);
        return assets.Where(asset => asset.Installed < GameMonth && asset.Digits != 0 && (asset.Kind switch
        {
            "project" => releases[asset.Id].Any(row => row.MarketSales is { Lifetime: > 0 } market &&
                GameMonth - 1 - row.ReleaseMonth < market.Lifetime),
            "billing" when asset.Id.StartsWith("commerce/", StringComparison.Ordinal) =>
                firm?.EntrantCommerce?.Channels.Trials.GetValueOrDefault(asset.Id[9..]) is { Paused: false, Customers: > 0 } trial &&
                trial.LastOperated >= GameMonth - 1,
            "billing" => releases[asset.Id].Any(row => row.MarketSales?.F18Operations is { Active: > 0 } ops &&
                ops.LastMonth >= GameMonth - 1),
            "bios" or "arcade" => firm?.Manufacturing?.Models.Any(p => !p.Retired && p.ShippedUnits > 0 &&
                FormattableString.Invariant($"hw/{p.Id}") == asset.Id) == true,
            "plc" => firm?.DivestedLines.Select((line, index) => (line, index)).Any(row => row.line.Capacity > 0 &&
                row.line.RetoolUntil <= GameMonth && (row.line.CapitalId > 0
                    ? FormattableString.Invariant($"line/{row.line.CapitalId}")
                    : FormattableString.Invariant($"legacy-line/{row.index}")) == asset.Id) == true,
            "compiler" => WorldTechnology.CanUse(RivalTechCompany(studio.Name), "compiler"),
            _ => false
        })).ToList();
    }

    private void CompleteRivalDateAudit(IndustryRivalDateState state)
    {
        if (state.PendingAudit == null || GameMonth < state.AuditBusyUntil) return;
        CompleteDateAssets(state.Assets, state.PendingAudit, state.AuditBusyUntil);
        state.PendingAudit = null;
    }

    private void AuditRivalDates(AIStudio studio, IndustryRivalDateState state, int year, List<IndustryDateAsset> installed)
    {
        decimal cash = Math.Max(0, studio.Wallet.Available - (decimal)studio.SeniorPayrollDue);
        var batch = DateRules.AffordableAudit(installed, year, cash);
        if (!DateRules.TryAudit(state.Assets, batch, GameMonth, year, state.AuditBusyUntil, price =>
        {
            if (price > cash) return false;
            studio.OpenOperatingBooks(StudioPostingMonth);
            studio.PostCash(-(double)price, StudioCashKind.Expense, "y2k-audit", exact: -price);
            state.AuditPaid += price;
            return true;
        })) return;
        state.AuditBusyUntil = GameMonth + DateRules.AuditMonths;
        state.PendingAudit = DateAuditAssets(batch);
    }

    private void SelectRolloverDistress()
    {
        if (Crisis.RivalDate == null) return;
        var rival = MarketRivals.Firms.Where(f => IndependentRival(f) && IndustryRivalFactoryAvailability(f) == 0)
            .OrderBy(f => RivalStudio(f.Name).Money).ThenBy(f => f.Name, StringComparer.Ordinal).FirstOrDefault();
        if (rival == null) return;
        Crisis.DistressedRival = rival.Name;
        RecordIndustryMilestone("y2k-distress", "industry.crisis.distress", rival.Name);
    }

    private void CollectRivalDateClaims()
    {
        if (Crisis.RivalDate == null || _competitor == null || !Crisis.RivalDate.Values.Any(state => state.ClaimsDue > 0)) return;
        foreach (var studio in _competitor.OperatingStudios)
        {
            var state = Crisis.RivalDate.GetValueOrDefault(CompetitorCompanyId(studio.Name));
            if (state == null || state.ClaimsDue <= 0) continue;
            decimal payment = Math.Min(state.ClaimsDue, studio.Wallet.Available);
            if (payment <= 0) continue;
            studio.OpenOperatingBooks(StudioPostingMonth);
            studio.PostCash(-(double)payment, StudioCashKind.Expense, "y2k-claims", exact: -payment);
            state.ClaimsPaid += payment;
        }
    }

    private double IndustryRolloverAcquisitionFactor(string rival, string holder) => HasIndustryCampaign && holder == StudioShares.Player &&
        IndustryYear == 2000 && Crisis.DistressedRival != null && Crisis.DistressedRival == rival ? .75 : 1;

    private void CollectClaims()
    {
        float payment = Math.Min(Crisis.ClaimsDue, Math.Max(0, _res.Money));
        if (payment <= 0 || !_res.SpendMoney(payment, "maintenance", null, "industry.crisis.claims")) return;
        Crisis.ClaimsDue -= payment;
        Crisis.ClaimsPaid += payment;
    }

    private void BeginIndustryCrisisCareer()
    {
        IndustryFrontierCopy.EnsureEngineeringText();
        if (!HasIndustryCampaign || GlobalSettings.LoadGame || GlobalSettings.MultiplayerCareerSaves) return;
        Crisis.Seed = IndustryReplay.For("crisis").Next(1, int.MaxValue);
        Crisis.FirstCareer = !GlobalSettings.IndustryCareerStarted;
        if (!GlobalSettings.IndustryCareerStarted)
        {
            GlobalSettings.IndustryCareerStarted = true;
            GlobalSettings.Save();
        }
    }

    internal void SetIndustryRescueMode(bool firstGuidedRun)
    {
        if (!HasIndustryCampaign) return;
        Crisis.RescueEnabled = firstGuidedRun && Crisis.FirstCareer && CrisisRules.EnableRescue;
        if (!Crisis.RescueEnabled) Crisis.RescuePending = Crisis.RescueFromLoss = false;
    }

    // Updated by the hardware desk when its owned production line depreciates.
    internal float IndustryMonthlyDepreciation { get => Crisis.MonthlyDepreciation; set => Crisis.MonthlyDepreciation = Math.Max(0, value); }
    internal float IndustrySixMonthExpenses()
    {
        float salaries = _empMgr?.Employees.Sum(IndustryPayrollCost) ?? 0;
        float total = 6 * (salaries + (_roomMgr?.TotalMonthlyRent ?? 0) + IndustryMonthlyDepreciation);
        if (Loan?.HasActiveLoan != true) return total;
        float balance = Math.Max(0, (float)(Loan.ExactPrincipal - Loan.BilledPrincipal));
        int months = Loan.RemainingMonths - Loan.Installments.Count;
        if (months <= 0) return total;
        float capital = balance / months;
        for (int i = 0; i < Math.Min(6, months); i++)
            total += Loan.ReducingBalance ? (balance - i * capital) * Loan.InterestRate : Math.Max(0, Loan.MonthlyPayment - capital);
        return total;
    }

    private bool RescueWindow => HasIndustryCampaign && Crisis.RescueEnabled && Crisis.RescueDeclinedMonth != GameMonth &&
        Crisis.Deals.Count < CrisisRules.MaxDeals && (Crisis.Deals.Count == 0 || GameMonth - Crisis.Deals[^1].Month >= 3 * CrisisRules.Cooldown);
    private bool CashAtRescueLine
    {
        get { float rigid = IndustrySixMonthExpenses(); return rigid > 0 && _res.Money <= rigid * CrisisRules.CashCoefficient; }
    }
    internal bool IndustryRescueAwaitingDecision => RescueWindow && Crisis.RescuePending && (Crisis.RescueFromLoss || CashAtRescueLine);

    // Called before the calendar's solvency check and after mid-month cash changes have been booked.
    internal void CheckIndustryRescue()
    {
        if (!RescueWindow || _res == null) return;
        if (!Crisis.RescueFromLoss && !CashAtRescueLine) { Crisis.RescuePending = false; return; }
        Crisis.RescuePending = true;
        QueueRescueChoice();
    }

    internal void ReportIndustryFlagshipLoss(float realizedLoss, float liquidAssetsBeforeLoss)
    {
        if (!RescueWindow || !float.IsFinite(realizedLoss) || !float.IsFinite(liquidAssetsBeforeLoss) || realizedLoss <= 0 ||
            realizedLoss <= Math.Max(0, liquidAssetsBeforeLoss) * CrisisRules.LossRatio) return;
        Crisis.RescueFromLoss = true;
        CheckIndustryRescue();
    }

    private float RescueAdvance(string kind, int publisherTitles = 2)
    {
        float expenses = IndustrySixMonthExpenses();
        return kind == "publisher" ? expenses * publisherTitles / 2 : Math.Max(expenses / 2, (float)Math.Ceiling(expenses * CrisisRules.CashCoefficient + 1 - _res.Money));
    }

    private bool DeclineRescueDeal()
    {
        if (!IndustryRescueAwaitingDecision) return false;
        Crisis.RescueDeclinedMonth = GameMonth;
        Crisis.RescuePending = Crisis.RescueFromLoss = false;
        ResumeDeferredRescueSolvency();
        return true;
    }

    private bool SignRescueDeal(string kind) => SignRescueDealWithTitles(kind, 2);

    private bool SignRescueDealWithTitles(string kind, int publisherTitles)
    {
        if (kind is not ("publisher" or "outsource" or "finance") || publisherTitles is not (1 or 2) ||
            !IndustryRescueAwaitingDecision) return false;
        float cash = RescueAdvance(kind, publisherTitles);
        if (cash <= 0) return false;
        Crisis.RescuePending = Crisis.RescueFromLoss = false;
        Crisis.Deals.Add(new() { Kind = kind, Month = GameMonth, Advance = cash, Principal = kind == "finance" ? cash : 0,
            PublisherTitles = kind == "publisher" ? publisherTitles : null });
        if (kind == "outsource") Crisis.WorkResumes = GameMonth + 3;
        _res.EarnMoney(cash, kind == "finance" ? "loan" : kind == "outsource" ? "outsource" : "publishing_royalty", null, "industry.crisis.deal." + kind);
        if (kind == "finance") PostPlayerPrincipal("rescue-advance", WorldEconomy.Credit.Book(drawn: (decimal)cash));
        ResumeDeferredRescueSolvency();
        RecordIndustryMilestone("rescue:" + Crisis.Deals.Count, "industry.crisis.deal." + kind);
        return true;
    }

    private void ResumeDeferredRescueSolvency()
    {
        if (Crisis.DeferredSolvencyMonth != GameMonth) return;
        Crisis.DeferredSolvencyMonth = -1;
        CloseSolvency();
    }

    internal void RegisterIndustryCrisisRelease(GameProject p)
    {
        if (!HasIndustryCampaign || !OwnTitle(p)) return;
        foreach (var deal in Crisis.Deals.Where(d => d.Kind == "publisher" && d.RoyaltyTitles.Count < d.EffectivePublisherTitles && !d.RoyaltyTitles.Contains(p.DesktopId)))
            deal.RoyaltyTitles.Add(p.DesktopId);
        if (p.DesktopId == Crisis.HolidayProject && Crisis.HolidayReleased < 0)
        {
            Crisis.HolidayReleased = GameMonth;
            Crisis.HolidayDecision ??= "defer";
        }
    }

    // The physical-media release inherits its own design, even if it sells beyond the garage years.
    internal float IndustryPhysicalCopyCost(GameProject project, int copies)
    {
        if (!HasIndustryCampaign || copies <= 0 || project.PriceModel != PriceModel.BuyToPlay) return 0;
        var design = Crisis.Assets.Find(a => a.Kind == "project" && a.Id == project.DesktopId);
        if (design == null || design.Digits == 0) return 0;
        return copies * CrisisRules.CompactCopyCost * (design.Digits == 4 ? CrisisRules.FullBom : 1f);
    }

    internal void BookIndustryMediaShortfall(GameProject project, float amount)
    {
        if (!HasIndustryCampaign || amount <= 0) return;
        Crisis.UnpaidMediaCost += amount;
        PayIndustryMediaBill(project.Name);
    }

    private void PayIndustryMediaBill(string title)
    {
        float paid = Math.Min(Math.Max(0, _res.Money), Crisis.UnpaidMediaCost);
        if (paid > 0 && _res.SpendMoney(paid, "outsource", title, "industry.crisis.media")) Crisis.UnpaidMediaCost -= paid;
    }

    // Once per booked receipt, before the receipt, project history and payout (including deferred payouts) are committed.
    internal float SettleIndustryGameReceipt(GameProject p, float net)
    {
        if (!HasIndustryCampaign || !OwnTitle(p) || net < 0 || !float.IsFinite(net)) return net;
        // The sales ledger books the launch installment before the general release notification.
        if (p.MonthsOnMarket == 0) RegisterIndustryCrisisRelease(p);
        bool holiday = p.DesktopId == Crisis.HolidayProject && !Crisis.HolidayReport && Crisis.HolidayReleased >= 0;
        if (holiday)
        {
            Crisis.HolidayBase = net;
            if (CalendarYearAt(Crisis.HolidayReleased) == Crisis.EffectiveHolidaySeasonYear && Crisis.HolidayReleased % 12 is >= 9 and <= 11)
                Crisis.HolidayBonus = (float)Math.Round(net * .40, MidpointRounding.AwayFromZero);
            net += Crisis.HolidayBonus;
        }
        float cut = (float)Math.Round(net * .12, MidpointRounding.AwayFromZero);
        var advances = Crisis.Deals.Where(d => d.Kind == "publisher" && d.RoyaltyTitles.Contains(p.DesktopId)).ToArray();
        foreach (var deal in advances) deal.Repaid += cut;
        if (holiday)
        {
            Crisis.HolidayPublisherShare = cut * advances.Length;
            Crisis.HolidayReport = true;
            QueueHolidayReport();
        }
        float retained = Math.Max(0, net - cut * advances.Length);
        if (p.MonthsOnMarket == 0 && p.Scale >= .5f && RescueWindow)
        {
            // Only positions the studio can liquidate today count toward the loss cushion.
            double liquid = Math.Max(0, _res.Money);
            if (_exchange != null)
            {
                liquid += _exchange.S.Spot.Keys.Where(_exchange.Tradable).Sum(id => (double)ExchangeModel.Gross(Math.Max(0, _exchange.Sellable(id)), _exchange.Mark(id)));
                if (_exchange.Debt == 0) liquid += _exchange.S.MarginCash;
            }
            ReportIndustryFlagshipLoss(p.DevelopmentCost - retained, (float)liquid);
        }
        return retained;
    }

    private void CloseRescueProfitMonth()
    {
        if (!Crisis.Deals.Any(d => d.Principal > 0)) return;
        if (Crisis.ProfitYear != IndustryYear)
        {
            float eligible = Crisis.Deals.Where(d => CalendarYearAt(d.Month) < Crisis.ProfitYear).Sum(d => d.Principal);
            float charge = (float)Math.Floor(Math.Max(0, Crisis.AnnualProfit) * .20);
            decimal priorDue = (decimal)Crisis.RepaymentDue;
            Crisis.RepaymentDue = Math.Min(eligible, Crisis.RepaymentDue + charge);
            PostPlayerBill((decimal)Crisis.RepaymentDue - priorDue, "rescue-profit-share");
            Crisis.ProfitYear = IndustryYear;
            Crisis.AnnualProfit = 0;
        }
        Crisis.AnnualProfit += _res.OperatingCashFlow;
        foreach (var deal in Crisis.Deals.Where(d => d.Principal > 0 && CalendarYearAt(d.Month) < IndustryYear))
        {
            float payment = Math.Min(Crisis.RepaymentDue, Math.Min(deal.Principal, Math.Max(0, _res.Money)));
            if (payment <= 0 || !_res.SpendMoney(payment, "loan", null, "industry.crisis.repayment")) break;
            _res.MonthlyCapitalOutflow += payment;
            Crisis.RepaymentDue -= payment;
            decimal opening = (decimal)deal.Principal;
            deal.Principal -= payment;
            PostPlayerPrincipal("rescue-repayment", WorldEconomy.Credit.Book(repaid: opening - (decimal)deal.Principal));
            deal.Repaid += payment;
        }
    }

    private void FindHolidayFlagship()
    {
        if (GameMonth % 12 is < 6 or > 8 || Crisis.HolidayProject != null) return;
        var flagship = CrisisProjects.Where(p => p.Phase == DevPhase.Developing && p.Scale >= .5f && p.MonthsSpent >= 1 && p.EstimatedMonths - p.MonthsSpent + 2 > 12 - GameMonth % 12).OrderByDescending(p => p.Scale).FirstOrDefault();
        if (flagship == null) return;
        (Crisis.HolidayProject, Crisis.HolidayTitle, Crisis.HolidaySeasonYear) = (flagship.DesktopId, flagship.Name, IndustryYear);
    }

    private GameProject PendingHolidayFlagship => HasIndustryCampaign && IndustryYear == Crisis.EffectiveHolidaySeasonYear && GameMonth % 12 is >= 6 and <= 8 &&
        Crisis.HolidayProject != null && Crisis.HolidayDecision == null
        ? CrisisProjects.FirstOrDefault(p => p.DesktopId == Crisis.HolidayProject && p.Phase == DevPhase.Developing && p.Scale >= .5f) : null;
    private bool HolidayOpen => PendingHolidayFlagship != null;

    internal float? HolidayFundingCash(GameProject project) => project != null && project == PendingHolidayFlagship ? _res.Money : null;

    internal void AddHolidayProjectFunding(VBoxContainer parent, GameProject project, Action refresh)
    {
        if (!HasIndustryCampaign || Crisis.HolidayProject == null || project.DesktopId != Crisis.HolidayProject || project.IsReleased) return;
        if (HolidayFundingCash(project) is not float cash)
        {
            if (Crisis.HolidayDecision != null) parent.AddChild(WorkspaceUi.Text(CT("holiday.await", project.Name, Crisis.HolidaySpend)));
            return;
        }
        WorkspaceUi.Heading(parent, CT("holiday", Crisis.EffectiveHolidaySeasonYear), CT("holiday.offer", project.Name, HolidayBudget));
        parent.AddChild(WorkspaceUi.Text(Loc.TrF("debt.available", cash)));
        var fund = WorkspaceUi.ActionButton(CT("holiday.fund"), () => {
            if (project == PendingHolidayFlagship && DecideHoliday(true)) refresh();
        });
        fund.Name = "FundHolidayFlagship";
        fund.Disabled = cash < HolidayBudget;
        if (fund.Disabled) parent.AddChild(WorkspaceUi.Text(Loc.Tr("ui.insufficient_funds"), 14, WorkspaceUi.Warn));
        parent.AddChild(fund);
    }

    private bool DecideHoliday(bool fund)
    {
        if (PendingHolidayFlagship is not { } flagship) return false;
        if (fund)
        {
            if (!_res.SpendMoney(HolidayBudget, "stage_planning", flagship.Name, "industry.crisis.holiday.fund")) return false;
            Crisis.HolidaySpend = HolidayBudget;
            flagship.DevelopmentCost += (long)HolidayBudget;
            // A two-month rescue package buys 1.4 effective months of remaining work.
            flagship.EstimatedMonths = Math.Min(flagship.EstimatedMonths, Math.Max(flagship.MonthsSpent + 1, flagship.EstimatedMonths - 2 * .70f));
        }
        Crisis.HolidayDecision = fund ? "fund" : "defer";
        RemoveStudioEvent("industry-holiday");
        return true;
    }

    private IEnumerable<IndustryIncident> AllIndustryIncidents() => Crisis.ScheduledIncidents().Concat(EBook.LegacyIncidents).Distinct();

    // Deliver contractual warnings already announced by a legacy save. New events are published by CloseWorldEconomy.
    private void TickIndustryIncident()
    {
        foreach (var incident in AllIndustryIncidents())
        {
            if (GameMonth != incident.Warning && GameMonth != incident.Starts) continue;
            string stage = GameMonth == incident.Warning ? "warning" : "active";
            QueueIndustryInbox(new("incident", incident.Starts, stage, IncidentKind: incident.Kind));
        }
    }

    private void TickIndustryCrisis()
    {
        if (!HasIndustryCampaign || _res == null) return;
        if (Crisis.LastTick < GameMonth)
        {
            Crisis.LastTick = GameMonth;
            TickIndustryIncident();
            TickIndustryStandards();
            foreach (var project in CrisisProjects) RegisterIndustryCrisisProject(project);
            if (IndustryYear < 2000 && WorldTechnology.CanUse(PlayerTechCompany, "compiler"))
                RecordIndustryDateAsset("compiler", "compiler", "");
            FindHolidayFlagship();
            SettleGoldenContract();
            // In 2000 the production phase has already processed this month's audit work.
            if (IndustryYear != 2000) SettleIndustryDateEngineering();
            CollectClaims();
            CollectRivalDateClaims();
            PayIndustryMediaBill(null);
            CloseRescueProfitMonth();
            QueueIndustryAuditForNewExposure();
        }
        RefreshIndustryCrisisOffers();
    }

    // Also called after loading a save to reconstruct decision callbacks from serialized facts.
    internal void RefreshIndustryCrisisOffers()
    {
        IndustryFrontierCopy.EnsureEngineeringText();
        if (!HasIndustryCampaign || _res == null) return;
        RestoreDateAuditTeam();
        QueueDateChoice();
        if (Crisis.Rollover != null && !Crisis.RolloverRead)
            QueueIndustryInbox(new("rollover"));
        CheckIndustryRescue();
        if (HolidayOpen)
            QueueIndustryInbox(new("holiday"));
        QueueHolidayReport();
    }

    private static string CT(string key, params object[] values) => Loc.TrF("industry.crisis." + key, values);
    private GameProject PendingSoftwareDate => EarlyDateEngineering && Crisis.DecisionProject != null
        ? CrisisProjects.FirstOrDefault(project => project.DesktopId == Crisis.DecisionProject && NeedsSoftwareDateReview(project) &&
            !Crisis.Assets.Any(asset => asset.Kind == "project" && asset.Id == project.DesktopId))
        : null;
    private bool DateChoiceOpen => PendingSoftwareDate != null || EarlyFirmwareDate && Crisis.PendingFirmwareDateLine != null;
    private string DateChoiceDescription()
    {
        if (PendingSoftwareDate is { } project)
            return project.Name + " · " + CT("dates") + "\n" + CT("date.four") + " · +" +
                CrisisRules.FullMonths + " " + Loc.Tr("ui.month_plural") + "\n" + CT("date.two") + " · " + CT("audit.at_risk");
        string line = Crisis.PendingFirmwareDateLine?.Split('/').Last();
        string hardware = line == "PLC" ? Loc.Tr("industry.tab.hardware") : Loc.Tr("industry.hardware.IndustryDevice." + line);
        return hardware +
            " · " + CT("dates") + "\n" + CT("date.four") + " · " + Loc.Tr("industry.tech.metric.bom") +
            " ×" + CrisisRules.FullBom + " · +" + CrisisRules.FullMonths + " " + Loc.Tr("ui.month_plural") +
            "\n" + CT("date.two") + " · " + CT("audit.at_risk");
    }

    internal void AddIndustryDateReview(VBoxContainer parent, GameProject project, Action refresh = null)
    {
        if (project != PendingSoftwareDate) return;
        parent.AddChild(WorkspaceUi.Text(Loc.Tr("inbox.messages") + " · " + DateChoiceDescription(), 15, WorkspaceUi.Warn));
    }

    private void RequestHardwareDateChoice(string line)
    {
        Crisis.PendingFirmwareDateLine ??= line;
        QueueDateChoice();
    }

    private void QueueDateChoice()
    {
        if (!DateChoiceOpen) return;
        QueueIndustryInbox(new("date-choice"));
    }

    private string RescueDescription() => CT("rescue.offer", _res.Money, IndustrySixMonthExpenses() * CrisisRules.CashCoefficient,
        RescueAdvance("publisher"), RescueAdvance("outsource"), RescueAdvance("finance"));
    private StudioEventOption[] RescueOptions() =>
    [
        new(CT("publisher.quote", 1, RescueAdvance("publisher", 1)), () => SignRescueDealWithTitles("publisher", 1)),
        new(CT("publisher.quote", 2, RescueAdvance("publisher", 2)), () => SignRescueDealWithTitles("publisher", 2)),
        new(CT("deal.outsource"), () => SignRescueDeal("outsource")),
        new(CT("deal.finance"), () => SignRescueDeal("finance")),
        new(CT("rescue.decline"), DeclineRescueDeal)
    ];

    private void QueueRescueChoice()
    {
        QueueIndustryInbox(new("rescue"));
    }

    private string RolloverFigures() => CT("rollover.loss", Crisis.ClaimsPaid, Crisis.ClaimsDue, Crisis.TrustLost, Math.Max(0, Crisis.ProductionResumes - GameMonth));
    private void BuildHolidayChart(VBoxContainer parent)
    {
        var rows = new List<IndustryWaterfallRow>();
        double balance = 0;
        void Add(string label, double amount, double basis = 0)
        {
            rows.Add(new(label, balance, balance + amount, basis));
            balance += amount;
        }
        Add(CT("holiday.base"), Crisis.HolidayBase);
        Add(ReportText("holiday_work"), -Crisis.HolidaySpend * .7, Crisis.HolidaySpend);
        Add(ReportText("holiday_loss"), -Crisis.HolidaySpend * .3, Crisis.HolidaySpend);
        Add(ReportText("holiday"), Crisis.HolidayBonus, Crisis.HolidayBase);
        if (Crisis.HolidayPublisherShare > 0) Add(ReportText("publisher"), -Crisis.HolidayPublisherShare);
        rows.Add(new(ReportText("funded_total"), balance, balance, Total: true));
        var chart = WorkspaceUi.Stack();
        parent.AddChild(chart);
        DrawIndustryReport(chart, Crisis.HolidayTitle, CT("holiday.result"), rows);
    }
    private string HolidayWaterfall() => CT("holiday.report", Crisis.HolidayTitle, Crisis.HolidayBase, -Crisis.HolidaySpend * .70f,
        -Crisis.HolidaySpend * .30f, Crisis.HolidayBonus, -Crisis.HolidayPublisherShare, Crisis.HolidayBase + Crisis.HolidayBonus - Crisis.HolidaySpend - Crisis.HolidayPublisherShare);
    private void QueueHolidayReport()
    {
        if (!Crisis.HolidayReport || Crisis.HolidayReportRead) return;
        QueueIndustryInbox(new("holiday-report"));
    }

    private void BuildIndustryCrisis(VBoxContainer body)
    {
        void Action(VBoxContainer parent, string label, Func<bool> apply, bool enabled = true)
        {
            var button = WorkspaceUi.ActionButton(label, () => { apply(); ShowIndustryDesk("crisis"); });
            button.Disabled = !enabled;
            parent.AddChild(button);
        }
        BuildIndustryStandards(body);
        var engineering = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(engineering, CT("dates"));
        engineering.AddChild(WorkspaceUi.Text(Crisis.DateDigits == 0 ? CT("date.wait") : CT("date.standard", Crisis.DateDigits)));
        if (DateChoiceOpen) engineering.AddChild(WorkspaceUi.Text(Loc.Tr("inbox.messages") + " · " + DateChoiceDescription()));
        if (IndustryAuditWindow || Crisis.Rollover != null)
        {
            WorkspaceUi.Heading(engineering, CT("audit"), CT("audit.window"));
            if (GameMonth < Crisis.AuditBusyUntil) engineering.AddChild(WorkspaceUi.Text(CT("audit.busy", Crisis.AuditBusyUntil - GameMonth)));
            var exposed = Crisis.Assets.Where(a => a.Exposed && InstalledDateAsset(a)).ToArray();
            var auditTeam = IndustryAuditWindow && exposed.Length != 0 ? DrawDateAuditTeams(engineering) : null;
            if (auditTeam != null)
            {
                AddDateAuditAction(engineering, CT("audit.all"), exposed, auditTeam, "RepairAllDateAssets");
                foreach (var group in exposed.GroupBy(a => a.Kind).Where(g => g.Count() > 1))
                    AddDateAuditAction(engineering, CT("asset." + group.Key), group.ToArray(), auditTeam);
            }
            foreach (var a in Crisis.Assets.OrderByDescending(item => item.Exposed).ThenBy(item => item.Installed))
            {
                string status = a.Repaired >= 0 ? CT("audit.fixed", CalendarYearAt(a.Repaired), a.Repaired % 12 + 1) : CT(a.Exposed ? "audit.at_risk" : "audit.clear");
                engineering.AddChild(WorkspaceUi.Text(CT("asset.row", CT("asset." + a.Kind), AssetTitle(a), CalendarYearAt(a.Installed), a.Installed % 12 + 1, a.Digits, a.MaintenanceDebt, status)));
                if (auditTeam != null && a.Exposed && InstalledDateAsset(a))
                    AddDateAuditAction(engineering, Loc.Tr("dev.assign_team"), [a], auditTeam);
            }
            if (Crisis.Assets.Count == 0) engineering.AddChild(WorkspaceUi.Text(CT("audit.empty")));
        }
        if (Crisis.Rollover != null)
        {
            WorkspaceUi.Heading(engineering, CT("rollover." + Crisis.Rollover));
            engineering.AddChild(WorkspaceUi.Text(RolloverFigures()));
        }
        if (IndustryYear is >= 1998 and <= 2000 || Crisis.GoldenTeam != null)
        {
            var gold = WorkspaceUi.Card(body);
            WorkspaceUi.Heading(gold, CT("gold"), CT("gold.terms", GoldenFee));
            if (Crisis.GoldenTeam != null) gold.AddChild(WorkspaceUi.Text(CT("gold.busy", Math.Max(0, Crisis.GoldenDue - GameMonth))));
            else Action(gold, CT("gold.accept"), AcceptGoldenContract, GoldEligible && SpareIndustryTeams.Any() && GameMonth >= Crisis.AuditBusyUntil);
        }
        if (IndustryYear == 2000 && Crisis.DistressedRival != null)
        {
            var target = MarketRivals.Firms.FirstOrDefault(f => f.Name == Crisis.DistressedRival);
            if (target != null && IndependentRival(target))
            {
                var acquisition = WorkspaceUi.Card(body);
                WorkspaceUi.Heading(acquisition, CT("distress", target.Name));
                DrawAcquisitionEntry(acquisition, target, distressed: true);
            }
        }
        if (Crisis.RescueEnabled || Crisis.Deals.Count > 0)
        {
            var rescue = WorkspaceUi.Card(body);
            WorkspaceUi.Heading(rescue, CT("rescue"));
            if (Crisis.RescueEnabled)
            {
                rescue.AddChild(WorkspaceUi.Text(CT("rescue.status", _res.Money, IndustrySixMonthExpenses() * CrisisRules.CashCoefficient,
                    Crisis.Deals.Count, CrisisRules.MaxDeals, Crisis.Deals.Count == 0 ? 0 : Math.Max(0, Crisis.Deals[^1].Month + 3 * CrisisRules.Cooldown - GameMonth))));
                if (IndustryRescueAwaitingDecision)
                {
                    rescue.AddChild(WorkspaceUi.Text(RescueDescription()));
                    foreach (var option in RescueOptions())
                        Action(rescue, option.Label, option.Apply);
                }
            }
            foreach (var d in Crisis.Deals)
            {
                rescue.AddChild(WorkspaceUi.Text(CT("rescue.deal", CT("deal." + d.Kind), CalendarYearAt(d.Month), d.Month % 12 + 1, d.Advance)));
                if (d.Kind == "publisher") rescue.AddChild(WorkspaceUi.Text(CT("publisher.status", d.RoyaltyTitles.Count, d.Repaid, d.EffectivePublisherTitles)));
                if (d.Kind == "finance") rescue.AddChild(WorkspaceUi.Text(CT("finance.status", d.Principal, d.Repaid, Math.Max(0, d.Month + 12 - GameMonth))));
                if (d.Kind == "outsource") rescue.AddChild(WorkspaceUi.Text(CT("outsource.status", Math.Max(0, d.Month + 3 - GameMonth))));
            }
        }
        if (Crisis.HolidayProject != null)
        {
            var holiday = WorkspaceUi.Card(body);
            WorkspaceUi.Heading(holiday, CT("holiday", Crisis.EffectiveHolidaySeasonYear));
            if (Crisis.HolidayReport) BuildHolidayChart(holiday);
            else if (HolidayOpen)
            {
                holiday.AddChild(WorkspaceUi.Text(CT("holiday.offer", Crisis.HolidayTitle, HolidayBudget)));
                Action(holiday, CT("holiday.fund"), () => DecideHoliday(true), _res.Money >= HolidayBudget);
                Action(holiday, CT("holiday.defer"), () => DecideHoliday(false));
            }
            else holiday.AddChild(WorkspaceUi.Text(CT("holiday.await", Crisis.HolidayTitle, Crisis.HolidaySpend)));
        }
        foreach (var i in Crisis.ScheduledIncidents().Concat(EBook.LegacyIncidents).Where(i => GameMonth >= i.Warning && GameMonth < i.Ends))
            WorkspaceUi.Heading(WorkspaceUi.Card(body), CT("incident." + i.Kind), CT(GameMonth < i.Starts ? "incident.warning" : "incident.active", CalendarYearAt(i.Starts), i.Starts % 12 + 1));
    }
}
