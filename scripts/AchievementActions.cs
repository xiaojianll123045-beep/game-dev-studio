using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class AchievementManager
{
    // Reserved in both historical save formats. Other IDs may belong to temporarily disabled mods.
    private const string RetiredNameClashId = "easter_name_clash";

    private int _rejectedTasks, _attacks, _debtZeroMonths, _idleMonths;
    private int _lastSettledMonth = -1;
    private bool _cashWasLow, _hadDebt, _hadDevelopment;
    // Engine order is preserved by the existing save format. Names are editable/non-unique.
    private readonly Dictionary<int, int> _openLicenses = new();

    private bool TrackingEnabled => ModAPI.IsFeatureEnabled(ModAPI.Features.AchievementSystem);

    private void Award(string id, bool reached)
    {
        if (reached && !Unlocked.Contains(id)) UnlockExternalAchievement(id);
    }

    public void TrackRejectedTask()
    {
        if (!TrackingEnabled) return;
        _rejectedTasks = Math.Min(_rejectedTasks + 1, 10);
        Award("easter_reject_100", _rejectedTasks == 10);
    }

    public void TrackFiredCEO() => Award("easter_fired_ceo", true);

    public void OnMoneyChanged(float currentMoney)
    {
        if (!TrackingEnabled) return;
        if (currentMoney < 1000) _cashWasLow = true;
        Award("easter_bankrupt", _cashWasLow && currentMoney >= 1000);
        Award("money_100m", currentMoney >= 100_000_000);
    }

    public void OnEmployeeChanged(int employeeCount)
    {
        Award("team_50", employeeCount >= 50);
        if (employeeCount > 0 && !Unlocked.Contains("easter_broken"))
        {
            var employees = _gm.GetNodeOrNull<EmployeeManager>("EmployeeManager")?.Employees;
            Award("easter_broken", employees?.Any(e => !e.IsFounder) == true && employees.All(e => e.IsFounder || e.Satisfaction < 20));
        }
    }

    public void OnYearChanged(int year)
    {
        // The displayed year is one-based. January of year 11 completes ten years.
        Award("year_10", year > 10);
        Award("year_30", year > 30);
    }

    internal void TrackCrunch(int months) => Award("easter_996", months >= 6);
    internal void TrackEngine(int generation) => Award("engine_v5", generation >= 5);
    internal void TrackFans(int total) => Award("fan_1m", total >= 1_000_000);
    internal void TrackAttack()
    {
        if (!TrackingEnabled) return;
        _attacks = Math.Min(_attacks + 1, 10);
        Award("easter_rival_hater", _attacks == 10);
    }
    internal void TrackDelay(int delayCount) => Award("easter_next_time", delayCount >= 3);
    internal void TrackResearch(TechManager tech) => Award("all_tech", !Unlocked.Contains("all_tech") &&
        TechTreeData.AllTech.Count > 0 && TechTreeData.AllTech.Keys.All(tech.IsResearched));

    // Opening an engine can recheck its ledger, but only an actual grant advances it.
    internal void TrackLicense(GameEngine engine, int granted = 0)
    {
        if (!TrackingEnabled || engine?.BizModel != EngineBizModel.OpenSource || Unlocked.Contains("challenge_open_source")) return;
        int index = _gm.Engines.IndexOf(engine);
        if (index < 0) return;
        int count = Math.Min(100, _openLicenses.GetValueOrDefault(index) + Math.Clamp(granted, 0, 100));
        _openLicenses[index] = count;
        Award("challenge_open_source", count >= 100);
    }

    internal void TrackDebtIncurred() { _hadDebt = true; _debtZeroMonths = 0; }
    internal void TrackDevelopment() { _hadDevelopment = true; _idleMonths = 0; }

    internal void CheckProjects(GameDevManager dev)
    {
        int active = 0, aaa = 0;
        foreach (var p in dev.Projects)
        {
            if (p.IsReleased || p.Phase is DevPhase.Idle or DevPhase.Released) continue;
            TrackDevelopment();
            TrackDelay(p.DelayCount);
            if (p.Phase is not (DevPhase.ConceptPlanning or DevPhase.Developing or DevPhase.Marketing or DevPhase.Polishing or DevPhase.Testing)) continue;
            active++;
            // The project brief stores its monetary budget in MarketingBudget; module budgets are ratios.
            if (p.MarketingBudget > 500_000 && p.PostRelease is PostReleaseType.None or PostReleaseType.Sequel) aaa++;
        }
        Award("easter_all_in", active >= 3);
        Award("challenge_three_aaa", aaa >= 3);
    }

    private bool FounderNamedKobe => _gm.Founder is { HasCreated: true, Name: { } name } && name.Contains("科比", StringComparison.Ordinal);

    internal void TrackFounderNames()
    {
        var founder = _gm.Founder;
        if (founder?.HasCreated != true) return;
        Award("easter_man", FounderNamedKobe);
        Award("easter_company_name", AchievementNames.IsStudio(founder.CompanyName));
        Award("easter_founder_name", AchievementNames.IsCreator(founder.Name));
    }

    /// <summary>Reconcile observable state, including legacy saves, without advancing the calendar.</summary>
    public void CheckNow()
    {
        if (_gm == null || !TrackingEnabled) return;
        var res = _gm.GetNodeOrNull<ResourceManager>("ResourceManager");
        if (res != null) OnMoneyChanged(res.Money);
        var employees = _gm.GetNodeOrNull<EmployeeManager>("EmployeeManager");
        if (employees != null) OnEmployeeChanged(employees.Employees.Count);
        OnYearChanged(_gm.GameYear);
        Award("engine_v5", _gm.Engines.Any(e => e.Generation >= 5));
        var tech = _gm.GetNodeOrNull<TechManager>("TechManager");
        if (tech != null) TrackResearch(tech);
        var fans = _gm.GetNodeOrNull<FanManager>("FanManager");
        if (fans != null) TrackFans(fans.TotalFans);
        Award("easter_rival_hater", _attacks >= 10);
        TrackFounderNames();
        var dev = _gm.GetNodeOrNull<GameDevManager>("GameDevManager");
        if (dev != null)
        {
            CheckProjects(dev);
            Award("easter_next_time", dev.CompletedProjects.Any(p => p.DelayCount >= 3));
        }
    }

    /// <summary>Only the calendar settlement may advance elapsed-month streaks.</summary>
    public void MonthlyCheck()
    {
        int month = _gm.GameMonth;
        if (!TrackingEnabled || month <= 0 || month == _lastSettledMonth) return;
        if (_lastSettledMonth != month - 1) _debtZeroMonths = _idleMonths = 0;
        _lastSettledMonth = month;
        CheckNow();
        var debt = _gm.GetNodeOrNull<TechDebtManager>("TechDebtManager");
        var dev = _gm.GetNodeOrNull<GameDevManager>("GameDevManager");
        bool zeroDebt = debt?.ComputeTotalDebt() == 0;
        _debtZeroMonths = !_hadDebt && zeroDebt ? Math.Min(36, _debtZeroMonths + 1) : 0;
        _idleMonths = !_hadDevelopment && dev != null ? Math.Min(120, _idleMonths + 1) : 0;
        // An active project/debt at this boundary also occupies the beginning of the next month.
        _hadDebt = !zeroDebt;
        _hadDevelopment = dev?.Projects.Any(p => !p.IsReleased && p.Phase is not (DevPhase.Idle or DevPhase.Released)) == true;
        Award("challenge_debt_zero", _debtZeroMonths >= 36);
        Award("easter_lay_flat", _idleMonths >= 120);
    }

    internal string SerializeProgress()
    {
        var crunch = _gm?.GetNodeOrNull<TechDebtManager>("TechDebtManager");
        var dev = _gm?.GetNodeOrNull<GameDevManager>("GameDevManager");
        var delays = dev?.Projects.Select((p, index) => new { index, name = p.Name, count = p.DelayCount })
            .Where(row => row.count > 0);
        return JsonSerializer.Serialize(new {
            unlocked = Unlocked.OrderBy(id => id, StringComparer.Ordinal),
            milestoneCards = MilestoneCards.OrderBy(id => id, StringComparer.Ordinal),
            rejectedTasks = _rejectedTasks, attacks = _attacks, debtZeroMonths = _debtZeroMonths, idleMonths = _idleMonths,
            lastSettledMonth = _lastSettledMonth, cashWasLow = _cashWasLow, hadDebt = _hadDebt,
            hadDevelopment = _hadDevelopment, openLicenses = _openLicenses, delays,
            crunchMonths = crunch?.ActiveCrunchMonths ?? 0, lastCrunchMonth = crunch?.LastCrunchMonth ?? -1
        });
    }

    internal void RestoreProgress(JsonElement root)
    {
        JsonElement data = default;
        if (root.ValueKind == JsonValueKind.Object) root.TryGetProperty("achievements", out data);
        JsonElement Get(string key) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var v) ? v : default;
        int Number(string key, int max, int fallback = 0)
        {
            var value = Get(key);
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n)
                ? Math.Clamp(n, fallback, max) : fallback;
        }
        static void ReadIds(JsonElement ids, HashSet<string> target)
        {
            target.Clear();
            if (ids.ValueKind != JsonValueKind.Array) return;
            foreach (var item in ids.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) continue;
                string id = item.GetString();
                if (!string.IsNullOrWhiteSpace(id) && id != RetiredNameClashId) target.Add(id);
            }
        }

        NewUnlocks.Clear();
        ReadIds(data.ValueKind == JsonValueKind.Array ? data : Get("unlocked"), Unlocked);
        ReadIds(Get("milestoneCards"), MilestoneCards);
        _rejectedTasks = Number("rejectedTasks", 10);
        _attacks = Number("attacks", 10);
        // Old saves have an append-only log of committed attacks, including failed attempts.
        if (Get("attacks").ValueKind == JsonValueKind.Undefined && root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("corpActions", out var corp) && corp.ValueKind == JsonValueKind.Object &&
            corp.TryGetProperty("logs", out var logs) && logs.ValueKind == JsonValueKind.Array)
            _attacks = Math.Min(10, logs.EnumerateArray().Count(log => log.ValueKind == JsonValueKind.Object));
        _debtZeroMonths = Number("debtZeroMonths", 36);
        _idleMonths = Number("idleMonths", 120);
        _lastSettledMonth = Number("lastSettledMonth", int.MaxValue, -1);
        _cashWasLow = Get("cashWasLow").ValueKind == JsonValueKind.True;
        _hadDebt = Get("hadDebt").ValueKind == JsonValueKind.True;
        _hadDevelopment = Get("hadDevelopment").ValueKind == JsonValueKind.True;
        _openLicenses.Clear();
        var licenses = Get("openLicenses");
        if (licenses.ValueKind == JsonValueKind.Object)
            foreach (var row in licenses.EnumerateObject())
                if (int.TryParse(row.Name, out int index) && index >= 0 && row.Value.ValueKind == JsonValueKind.Number && row.Value.TryGetInt32(out var n))
                    _openLicenses[index] = Math.Clamp(n, 0, 100);
        var projects = _gm?.GetNodeOrNull<GameDevManager>("GameDevManager")?.Projects;
        if (projects != null)
        {
            foreach (var project in projects) project.DelayCount = 0;
            var delays = Get("delays");
            if (delays.ValueKind == JsonValueKind.Array)
                foreach (var row in delays.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("index", out var i) ||
                        i.ValueKind != JsonValueKind.Number || !i.TryGetInt32(out int index) || (uint)index >= (uint)projects.Count ||
                        !row.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String || projects[index].Name != name.GetString() ||
                        !row.TryGetProperty("count", out var c) || c.ValueKind != JsonValueKind.Number || !c.TryGetInt32(out int count)) continue;
                    projects[index].DelayCount = Math.Clamp(count, 0, 3);
                }
        }
        var debt = _gm?.GetNodeOrNull<TechDebtManager>("TechDebtManager");
        if (debt != null)
        {
            debt.ActiveCrunchMonths = Number("crunchMonths", int.MaxValue);
            debt.LastCrunchMonth = Number("lastCrunchMonth", int.MaxValue, -1);
        }

        QueueRestoredSteamAchievements();
    }
}
