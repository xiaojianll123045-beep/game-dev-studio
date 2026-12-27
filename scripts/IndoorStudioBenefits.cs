using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal enum StudioPeriod { Today, Settlement, ForecastMonth, Future }

public partial class GameManager
{
    // History belongs to a worker and team, not a cluster that may merge or split.
    private sealed record StudioService(string Team, int Employee, BonusRoom Type, int Days);
    private sealed record IndoorStudioLedger(int Month, int Through, StudioService[] Services);
    private readonly Dictionary<(string Team, int Employee, BonusRoom Type), int> _studioService = new();
    private int _studioServiceMonth = -1, _studioThrough;

    private static float StudioRate(BonusRoom type) => type switch
    {
        BonusRoom.ArtStudio or BonusRoom.AudioLab => .15f,
        BonusRoom.MeetingRoom or BonusRoom.ServerRoom => .10f,
        BonusRoom.Lounge => .20f,
        _ => 0f
    };

    private bool StudioPresent(Team team, Employee employee, BonusRoom type) =>
        !team.OnTeamVacation && GameDevManager.WorkingToday(employee) && employee.SickDays <= 0 &&
        !IsActiveTalentSupervisor(employee) && StudioParticipant(employee, type);

    internal void RecordStudioDay()
    {
        // Both the business clock and climate sync the roster before the clock advances.
        int day = _settledBusinessDays + 1 - _calendar.Start(GameMonth);
        if (day < 1 || day > _calendar.MonthLength(GameMonth)) return;
        if (_studioServiceMonth != GameMonth)
        {
            _studioService.Clear();
            _studioServiceMonth = GameMonth;
            _studioThrough = 0;
        }
        if (day <= _studioThrough) return;
        _studioThrough = day;
        if (StudioClusters.Count == 0) return;
        var credited = new HashSet<int>();
        foreach (var cluster in StudioClusters)
        foreach (var binding in cluster.OrderedTeams)
        {
            var team = _teamMgr.Teams.Find(t => t.DesktopId == binding.TeamDesktopId);
            if (team == null) continue;
            foreach (var employee in team.Members)
            {
                if (!StudioPresent(team, employee, cluster.Type) || !credited.Add(employee.Id)) continue;
                var key = (team.DesktopId, employee.Id, cluster.Type);
                _studioService[key] = _studioService.GetValueOrDefault(key) + 1;
            }
        }
    }

    internal string SerializeStudioBenefits() => JsonSerializer.Serialize(new IndoorStudioLedger(
        _studioServiceMonth, _studioThrough, _studioService.Select(p =>
            new StudioService(p.Key.Team, p.Key.Employee, p.Key.Type, p.Value)).ToArray()));

    internal void LoadStudioBenefits(JsonElement room)
    {
        _studioService.Clear();
        _studioServiceMonth = -1;
        _studioThrough = 0;
        if (room.ValueKind != JsonValueKind.Object || !room.TryGetProperty("StudioBenefits", out var node)) return;
        IndoorStudioLedger data;
        try { data = node.Deserialize<IndoorStudioLedger>(); }
        catch (JsonException) { return; }
        // At a committed month boundary, the first day of the next month has not
        // yet replaced the ledger of the month that just closed.
        if (data?.Services == null || data.Month < 0 || data.Month < GameMonth - 1 ||
            data.Month > GameMonth || data.Through < 0 ||
            data.Through > _calendar.MonthLength(data.Month)) return;
        _studioServiceMonth = data.Month;
        _studioThrough = data.Through;
        var totals = new Dictionary<int, int>();
        foreach (var entry in data.Services)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Team) || StudioRate(entry.Type) == 0 ||
                entry.Days <= 0 || entry.Days > data.Through - totals.GetValueOrDefault(entry.Employee)) continue;
            if (_studioService.TryAdd((entry.Team, entry.Employee, entry.Type), entry.Days))
                totals[entry.Employee] = totals.GetValueOrDefault(entry.Employee) + entry.Days;
        }
    }

    internal float StudioBenefit(Team team, Employee employee, BonusRoom type, StudioPeriod period)
    {
        if (team == null) return 0;
        float rate = StudioRate(type);
        if (period == StudioPeriod.Today) return StudioPresent(team, employee, type) ? rate : 0;
        if (period == StudioPeriod.Future) return StudioParticipant(employee, type) ? rate : 0;
        // The monthly transaction advances GameMonth only after recording the last day.
        int month = period == StudioPeriod.Settlement && _closingMonth ? GameMonth - 1 : GameMonth;
        int length = _calendar.MonthLength(Math.Max(0, month));
        int earned = _studioServiceMonth == month ? _studioService.GetValueOrDefault((team.DesktopId, employee.Id, type)) : 0;
        if (period == StudioPeriod.ForecastMonth && StudioParticipant(employee, type))
            earned += Math.Max(0, length - Math.Max(0, _settledBusinessDays - _calendar.Start(month)) -
                team.VacationDaysRemaining - employee.PersonalLeaveDays - employee.SickDays);
        // Production already scales by scheduled attendance; do not deduct leave twice.
        int eligible = type == BonusRoom.Lounge ? length : length - team.VacationDaysThisMonth - employee.PersonalLeaveWorkdays;
        return eligible <= 0 ? 0 : rate * Math.Clamp(earned / (float)eligible, 0f, 1f);
    }

    internal float ActiveStudioBonus(IndoorStudioCluster cluster)
    {
        if (cluster == null) return 0;
        float total = 0, boosted = 0;
        foreach (var binding in cluster.OrderedTeams)
        {
            var team = _teamMgr.Teams.Find(t => t.DesktopId == binding.TeamDesktopId);
            if (team == null || team.OnTeamVacation) continue;
            foreach (var e in team.Members)
            {
                if (!GameDevManager.WorkingToday(e) || e.SickDays > 0 || IsActiveTalentSupervisor(e)) continue;
                float weight = cluster.Type switch
                {
                    BonusRoom.AudioLab => e.GetEfficiency(SkillType.Audio) * e.GetTraitEfficiencyMod(),
                    BonusRoom.ArtStudio => e.GetEfficiency(SkillType.Art) * e.GetTraitEfficiencyMod(),
                    _ => 1f
                };
                total += weight;
                if (StudioParticipant(e, cluster.Type)) boosted += weight;
            }
        }
        return total > 0 ? 100f * StudioRate(cluster.Type) * Math.Clamp(boosted / total, 0f, 1f) : 0;
    }
}
