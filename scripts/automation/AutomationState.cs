using System;
using System.Collections.Generic;
using System.Linq;

internal enum AutomationQuality { Economy, Standard, High }
internal enum AutomationExpansion { Vacancies, Shortage, Never }
internal enum AutomationTemplate { Economy, Standard, Comfort }

/// <summary>工种对应的默认团队配置键，存档与 UI 共用。</summary>
internal static class DefaultTeamWorkKind
{
    public const string NewGame = "new_game";
    public const string Sequel = "sequel";
    public const string DlcAndUpdate = "dlc_update";
    public const string Outsource = "outsource";
    public const string Engine = "engine";
    public const string Port = "port";

    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly(new[] { NewGame, Sequel, DlcAndUpdate, Outsource, Engine, Port });
}

internal sealed record AutomationFacilityRatios
{
    public double Meeting { get; set; }
    public double Break { get; set; }
    public double Server { get; set; }
    public double Lab { get; set; }

    // 数值稿 §7.4, facilities per desk.
    internal static AutomationFacilityRatios For(AutomationTemplate template) => template switch
    {
        AutomationTemplate.Economy => new() { Meeting = .04, Break = .04 },
        AutomationTemplate.Comfort => new() { Meeting = .12, Break = .10, Server = .03, Lab = .04 },
        _ => new() { Meeting = .08, Break = .06, Server = .02, Lab = .02 }
    };
}

internal sealed class AutomationBuildSettings
{
    public bool FollowStaff { get; set; } = true;
    public int TargetDesks { get; set; }
    public double? Budget { get; set; }
    public AutomationQuality Quality { get; set; } = AutomationQuality.Standard;
    public AutomationExpansion Expansion { get; set; }
    public AutomationFacilityRatios Facilities { get; set; } = AutomationFacilityRatios.For(AutomationTemplate.Standard);

    internal AutomationBuildSettings Copy() => new()
    {
        FollowStaff = FollowStaff, TargetDesks = TargetDesks, Budget = Budget,
        Quality = Quality, Expansion = Expansion, Facilities = Facilities with { }
    };
}

internal sealed class AutomationRecruitSettings
{
    public int TargetEmployees { get; set; }
    public int Quality { get; set; }
    public int WageLimitPercent { get; set; } = 120; // 数值稿 §7.2
    public double? Budget { get; set; }
    public bool AllowPoaching { get; set; } = true;
    public bool AllowLayoffs { get; set; }
    public Dictionary<TalentMarketDomain, int> DomainCaps { get; set; } = new();
    internal int CenterRank => (Math.Clamp(Quality, 0, 100) + 2) / 5; // 数值稿 §7.1
    internal int MinRank => Math.Max(0, CenterRank - 2);
    internal int MaxRank => Math.Min(20, CenterRank + 2);
    internal int WageCap => Math.Clamp(WageLimitPercent, 100, 200);
}

internal sealed record AutomationSiteInfo(int Id, string Name, int Desks, int FreeDesks);
internal sealed record AutomationPreview(int Count, double? Cost);
internal sealed record AutomationAction(string Key, string Subject, int Count, double Cost);
internal sealed record AutomationOwnedRoom(int Site, int Room, string Fingerprint, AutomationQuality Quality);
internal sealed record AutomationCrewDemand(Dictionary<SkillType, int> Roles, bool RequiresPlanner, int MaintenanceStaff);

internal sealed class AutomationMonthSummary
{
    public int Month { get; set; } = -1;
    public int Construction { get; set; }
    public int Assignments { get; set; }
    public int Arrivals { get; set; }
    public int Idle { get; set; }
    public bool SuggestAutomation { get; set; }
    public List<AutomationAction> Actions { get; set; } = new();
}

internal sealed class AutomationSiteHistory
{
    public int Vacancies { get; set; }
    public int Rejections { get; set; }
    public int BudgetBlocks { get; set; }
    public double Committed { get; set; }
}

internal sealed partial class AutomationState
{
    public bool BuildEnabled { get; set; }
    public bool AssignEnabled { get; set; }
    public bool RecruitEnabled { get; set; }
    public bool BuildConfirmed { get; set; }
    public bool RecruitConfirmed { get; set; }
    public AutomationBuildSettings DefaultSite { get; set; } = new();
    public Dictionary<int, AutomationBuildSettings> Sites { get; set; } = new();
    public AutomationRecruitSettings Recruitment { get; set; } = new();
    public Dictionary<int, string> Pins { get; set; } = new();
    public Dictionary<int, WorkplaceSeat> FixedSeats { get; set; } = new();
    public Dictionary<int, string> Crew { get; set; } = new();
    public Dictionary<int, string> ProductPins { get; set; } = new();
    public Dictionary<int, string> ProductCrew { get; set; } = new();
    public Dictionary<string, AutomationCrewDemand> Demands { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<int, AutomationSiteHistory> SiteHistory { get; set; } = new();
    public List<AutomationOwnedRoom> Rooms { get; set; } = new();
    public bool OwnsComputerPolicy { get; set; }
    public HashSet<int> GarageDesks { get; set; } = new();
    public List<long> Computers { get; set; } = new();
    public Dictionary<long, string> Poaching { get; set; } = new();
    public List<int> Layoffs { get; set; } = new();
    public AutomationMonthSummary Summary { get; set; } = new();
    public int BuildMonth { get; set; } = -1;
    public int RecruitMonth { get; set; } = -1;
    public int AssignMonth { get; set; } = -1;
    public int ReportMonth { get; set; } = -1;
    public int LastSearchMonth { get; set; } = -1;
    public int HiringShortage { get; set; }
    public int WageShortage { get; set; }
    public double HiringCost { get; set; }
    public bool ScalePrompted { get; set; }

    private readonly Dictionary<string, List<string>> _defaultTeamIds = new(StringComparer.Ordinal);

    [System.Text.Json.Serialization.JsonInclude]
    public Dictionary<string, List<string>> DefaultTeamIds
    {
        get => _defaultTeamIds.ToDictionary(entry => entry.Key, entry => new List<string>(entry.Value), StringComparer.Ordinal);
        private set
        {
            _defaultTeamIds.Clear();
            if (value == null) return;
            foreach (var (workKind, teamIds) in value) SetDefaultTeamIds(workKind, teamIds);
        }
    }

    public IReadOnlyList<string> GetDefaultTeamIds(string workKind) =>
        !string.IsNullOrWhiteSpace(workKind) && _defaultTeamIds.TryGetValue(workKind, out var ids)
            ? ids.AsReadOnly() : Array.Empty<string>();

    public void SetDefaultTeamIds(string workKind, IEnumerable<string> teamIds)
    {
        if (string.IsNullOrWhiteSpace(workKind)) return;
        var ids = teamIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();
        if (ids == null || ids.Count == 0) _defaultTeamIds.Remove(workKind);
        else _defaultTeamIds[workKind] = ids;
    }

    /// <summary>切换团队是否在默认列表中，返回切换后是否已选中。</summary>
    public bool ToggleDefaultTeam(string workKind, string teamId)
    {
        if (string.IsNullOrWhiteSpace(workKind) || string.IsNullOrWhiteSpace(teamId)) return false;
        if (!_defaultTeamIds.TryGetValue(workKind, out var ids)) _defaultTeamIds[workKind] = ids = new();
        if (!ids.Remove(teamId))
        {
            ids.Add(teamId);
            return true;
        }
        if (ids.Count == 0) _defaultTeamIds.Remove(workKind);
        return false;
    }

    /// <summary>按相对位置移动团队，负值提高优先级。返回位置是否已改变。</summary>
    public bool MoveDefaultTeam(string workKind, string teamId, int offset)
    {
        if (string.IsNullOrWhiteSpace(workKind) || !_defaultTeamIds.TryGetValue(workKind, out var ids)) return false;
        int index = ids.IndexOf(teamId);
        long target = (long)index + offset;
        if (index < 0 || offset == 0 || target < 0 || target >= ids.Count) return false;
        ids.RemoveAt(index);
        ids.Insert((int)target, teamId);
        return true;
    }

    public void ClearDefaultTeams(string workKind) => SetDefaultTeamIds(workKind, null);
    public void ClearDefaultTeams() => _defaultTeamIds.Clear();

    internal AutomationMonthSummary BeginMonth(int month)
    {
        if (Summary.Month == month) return Summary;
        HiringCost = 0;
        foreach (var site in SiteHistory.Values) site.Committed = 0;
        return Summary = new() { Month = month };
    }

    internal static double Limit(double? amount) => amount switch
    {
        null => double.PositiveInfinity,
        double value when double.IsFinite(value) && value >= 0 => value,
        _ => 0
    };
}

public partial class IndustryCampaignData
{
    [System.Text.Json.Serialization.JsonInclude]
    internal AutomationState Automation { get; set; } = new();
}

public partial class GameManager
{
    private AutomationState _localAutomation = new();
    internal AutomationState Automation => HasIndustryCampaign ? Industry.Automation ??= new() : _localAutomation;

    private void RegisterAutomationInboxRoute() => RegisterInboxRoute(InboxRoute.Automation, _ => ShowAutomationDesk());

    // Legacy scenario only. Industry careers serialize this state with IndustryCampaignData.
    private void ResetLocalAutomation() => _localAutomation = new();
    private string SaveLocalAutomation() => System.Text.Json.JsonSerializer.Serialize(_localAutomation);
    private static AutomationState ReadLocalAutomation(System.Text.Json.JsonElement root) =>
        root.TryGetProperty("automation", out var value) && value.ValueKind == System.Text.Json.JsonValueKind.Object
            ? System.Text.Json.JsonSerializer.Deserialize<AutomationState>(value) ?? new() : new();

    internal AutomationBuildSettings AutomationSettings(int siteId)
    {
        if (siteId == 0) return Automation.DefaultSite;
        if (!Automation.Sites.TryGetValue(siteId, out var settings))
            Automation.Sites[siteId] = settings = Automation.DefaultSite.Copy();
        return settings;
    }

    internal void AutomationApplyBuildSettingsToAll(int siteId)
    {
        var source = AutomationSettings(siteId).Copy();
        Automation.DefaultSite = source;
        foreach (int id in Automation.Sites.Keys.ToArray()) Automation.Sites[id] = source.Copy();
    }

    internal void SetAutomationEnabled(int index, bool enabled)
    {
        switch (index)
        {
            case 0:
                Automation.BuildEnabled = enabled;
                if (enabled && !Automation.BuildConfirmed)
                {
                    Automation.BuildConfirmed = true;
                    if (!Computers.Policy.Enabled)
                    {
                        Automation.OwnsComputerPolicy = true;
                        Computers.Policy = Computers.Policy with { Enabled = true };
                    }
                }
                if (!enabled)
                {
                    Automation.OwnsComputerPolicy = false;
                    ClearAutomationBuildInbox();
                }
                break;
            case 1: Automation.AssignEnabled = enabled; break;
            case 2:
                Automation.RecruitEnabled = enabled;
                if (enabled) Automation.RecruitConfirmed = true;
                else ClearAutomationRecruitInbox();
                break;
            default: throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    private void AutomationAction(string suffix, string subject = "", int count = 1, double cost = 0) =>
        Automation.BeginMonth(GameMonth).Actions.Add(new("automation.action." + suffix, subject, count, cost));

    private void UpdateAutomationInbox(InboxEventKind kind, bool active, string id, string name)
    {
        if (active) RecordInboxItem(kind, id, name);
        else ResolveInboxItem(kind, id);
    }

    internal void TrackAutomationArrival(int employeeId)
    {
        Automation.BeginMonth(GameMonth).Arrivals++;
        var employee = _empMgr.Employees.Find(e => e.Id == employeeId);
        AutomationAction("arrival", employee?.DisplayName ?? "");
    }

    internal void PublishAutomationMonth()
    {
        if (Automation.ReportMonth >= GameMonth) return;
        Automation.ReportMonth = GameMonth;
        var summary = Automation.BeginMonth(GameMonth);
        // 数值稿 §7.5.
        summary.SuggestAutomation = !Automation.ScalePrompted && _empMgr.Employees.Count > 20;
        Automation.ScalePrompted |= summary.SuggestAutomation;
        if (!summary.SuggestAutomation && !Automation.BuildEnabled && !Automation.AssignEnabled &&
            !Automation.RecruitEnabled && summary.Arrivals == 0) return;
        string text = Loc.TrF("automation.report.month", summary.Construction, summary.Assignments, summary.Arrivals, summary.Idle);
        if (summary.SuggestAutomation) text += "\n" + Loc.Tr("automation.report.suggest");
        QueueStudioReport("automation", "monthly", GameMonth, "operations", Loc.Tr("automation.report.title"), text, DeskTeal);
    }
}
