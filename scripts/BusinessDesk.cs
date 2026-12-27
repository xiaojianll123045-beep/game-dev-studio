using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Linq;
using Godot;

public partial class GameManager
{
    private StudioCalendar _calendar;
    internal int SettledBusinessDays => _settledBusinessDays;
    internal float ConceptProductionShare(int approvedDay) => !_closingMonth || approvedDay <= 0 ? 1f :
        Mathf.Clamp((_settledBusinessDays - approvedDay) / (float)WorkMonthDays, 0f, 1f);
    internal int WorkMonthDays => _calendar.MonthLength(_closingMonth ? Math.Max(0, GameMonth - 1) : GameMonth);
    internal int DayOfMonth => _calendar.DayIndex(GameMonth, MonthProgress) + 1;
    internal string StudioDate => FormatStudioDate(GameMonth, DayOfMonth - 1);
    internal string FormatStudioDate(int month, int dayIndex) => FormatStudioDate(_calendar, month, dayIndex);
    internal static string FormatStudioDate(StudioCalendar calendar, int month, int dayIndex) =>
        StoreClockText.Date(calendar.YearAt(month), month % 12 + 1, dayIndex + 1);
    private int _settledBusinessDays;
    internal int BusinessDay => _settledBusinessDays + 1;
    internal int? ClosingPostingMonth => _closingMonth && GameMonth > 0 && _settledBusinessDays == _calendar.Start(GameMonth)
        ? GameMonth - 1 : null;
    internal int NextTrainingReturnDay()
    {
        int month = _calendar.MonthOf(BusinessDay);
        int date = BusinessDay - _calendar.Start(month);
        return _calendar.Start(month + 1) + Math.Min(date, _calendar.MonthLength(month + 1));
    }
    private Panel _businessPanel;
    private Action _businessDaily;

    private void AdvanceStudioTime(float elapsedMonths)
    {
        float next = MonthProgress + elapsedMonths;
        while (next >= 1f && HasStudioClock && !Paused && !IronmanClockBlocked)
        {
            next -= 1f;
            int previous = GameMonth;
            OnMonthEnd();
            if (GameMonth == previous) return; // A mod vetoed this rollover.
        }
        if (!HasStudioClock || Paused || IronmanClockBlocked) return;
        MonthProgress = next;
        AdvanceBusinessThrough(_calendar.Start(GameMonth) + _calendar.DayIndex(GameMonth, MonthProgress));
    }

    private void AdvanceBusinessThrough(int elapsedDays)
    {
        if (_settledBusinessDays >= elapsedDays) return;
        int firstDay = _calendar.Start(GameMonth) + 1;
        while (_settledBusinessDays < elapsedDays)
        {
            _teamMgr.ScheduleAutoVacations(_autoVacationThreshold);
            StartTalentMarketHires();
            SyncWorkplaceDay();
            AdvanceClimateDay(_settledBusinessDays + 1);
            AdvanceStudioWorkplaceAccident(_settledBusinessDays + 1);
            RecordResearchLaborDay();
            F19RecordCrunchDay(_settledBusinessDays + 1);
            _settledBusinessDays++;
            foreach (var team in _teamMgr.Teams)
                if (team.Task == TeamTask.DevelopGame) team.CurrentProject?.RecordLeadDay(team, GameMonth);
            _devMgr.AdvanceStagePlanningDay();
            if (!_closingMonth || _settledBusinessDays < elapsedDays) AdvanceRecoveryWork();
            SoftwareAdvanceDay();
            VoiceAdvanceDay();
            SideAdvanceDay();
            ExchangeAdvanceDay();
            IssuerAdvanceDay();
            LotteryAdvanceDay();
            AdvanceInsuranceClaims();
            CheckDmFirmBusinessDay(_settledBusinessDays);
            RecordOfficeWorkday();
            _teamMgr.FinishTeamVacationDay();
            if (!_closingMonth || _settledBusinessDays < elapsedDays) _empMgr.ReturnTrainees(BusinessDay);
            // A one-year rehire covers the 71st birthday, using the first day of the saved birth month.
            if (_settledBusinessDays == firstDay && _empMgr.Employees.Any(employee =>
                employee.RetirementArrangement == RetirementPlan.Rehire && employee.PlannedDepartureMonth == GameMonth))
            {
                RetireDueStaff();
                if (_gameOver) break;
            }
        }
        if (GodotObject.IsInstanceValid(_businessPanel) && !_businessPanel.IsQueuedForDeletion() && IsTopManagementPanel(_businessPanel))
            _businessDaily?.Invoke();
        _hudNeedsFullRefresh = true;
    }

    // Temporary work buffers are not part of the month journal and never retain personnel after use.
    private static readonly ConditionalWeakTable<GameManager, WorkdayBuffers> WorkdayScratch = new();
    private sealed class WorkdayBuffers
    {
        internal readonly HashSet<Employee> OnTeamLeave = new();
        internal readonly CrowdingBuffers Crowding = new();
    }

    internal void RecordOfficeWorkday()
    {
        _empMgr.StartWaitingHires();
        RecordWorkplaceServiceDay(_settledBusinessDays);
        var buffers = WorkdayScratch.GetValue(this, static _ => new());
        try
        {
            var crowded = WorkplaceCrowdingToday(buffers.Crowding);
            foreach (var team in _teamMgr.Teams)
                if (team.OnTeamVacation)
                    foreach (var member in team.Members) buffers.OnTeamLeave.Add(member);
            ApplyOfficeWorkday(crowded, buffers.OnTeamLeave);
        }
        finally
        {
            buffers.OnTeamLeave.Clear();
            buffers.Crowding.Clear();
        }
    }

    private void ApplyOfficeWorkday(HashSet<int> crowded, HashSet<Employee> onTeamLeave)
    {
        foreach (var employee in _empMgr.Employees)
        {
            bool scheduled = GameDevManager.WorkingThisMonth(employee) && !onTeamLeave.Contains(employee);
            if (employee.PersonalLeaveDays > 0 && scheduled && employee.SickDays == 0)
            {
                employee.PersonalLeaveDays--;
                employee.PersonalLeaveWorkdays++;
                employee.Fatigue = Math.Max(0, employee.Fatigue - Team.PersonalLeaveRecovery);
                continue;
            }
            if (employee.SickDays > 0)
            {
                employee.SickDays--;
                if (scheduled) employee.SickWorkdaysThisMonth++;
            }
            else if (scheduled && !employee.IsFounder && crowded.Contains(employee.Id))
                employee.CrowdedWorkdaysThisMonth++;
        }
    }

    private static string BusinessText(string zh, string en) => Loc.UiText(zh, en);
    private static Button BusinessButton(VBoxContainer parent, string zh, string en, Action action) =>
        BusinessButton(parent, BusinessText(zh, en), action);

    private static Button BusinessButton(VBoxContainer parent, string text, Action action)
    {
        var button = Theme.CreateButton(text, action);
        BusinessButtonColors(button, new Color("e0ebe4"), DeskInk);
        button.AddThemeStyleboxOverride("disabled", BusinessSurface(new Color("e8e8e1"), 9, 5));
        button.AddThemeColorOverride("font_disabled_color", DeskMuted);
        button.CustomMinimumSize = new Vector2(0, 34);
        parent.AddChild(button);
        return button;
    }

    private static Label BusinessLabel(VBoxContainer parent, string zh, string en) =>
        BusinessLabel(parent, BusinessText(zh, en));

    private static Label BusinessLabel(VBoxContainer parent, string text)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontSizeOverride("font_size", 15);
        label.AddThemeColorOverride("font_color", DeskInk);
        parent.AddChild(label);
        return label;
    }

    private void BusinessDaily(Action update)
    {
        _activeBusiness.Daily += update;
        _businessDaily = _activeBusiness.Daily;
    }

    // Older game saves omit the entire business section.
    private string SaveBusiness() => "{\"version\":1,\"throughDay\":" + _settledBusinessDays +
        ",\"calendarMonth\":" + _calendar.FirstMonth + ",\"calendarStart\":" + _calendar.ElapsedAtStart +
        ",\"packs\":" + SaveStudioPacks() + ",\"issuer\":" + IssuerSave() + ",\"teams\":" + JsonSerializer.Serialize(_side) + ",\"software\":" + SoftwareSave() + ",\"voice\":" + VoiceSave() +
        ",\"exchange\":" + ExchangeSave() + ",\"lottery\":" + LotterySave() +
        ",\"staffAutoVacation\":" + _autoVacationThreshold + ",\"staffTeamBuildingOptIn\":" + JsonBool(_staffAutoTeamBuilding) + "}";

    private static void ValidateBusiness(JsonElement root, SavedStudioClock clock)
    {
        if (!root.TryGetProperty("business", out var business)) return;
        if (business.GetProperty("version").GetInt32() != 1) throw new JsonException("Invalid business version");
        foreach (string key in new[] { "software", "exchange", "lottery", "voice" })
            if (business.GetProperty(key).ValueKind != JsonValueKind.Object) throw new JsonException("Invalid business section: " + key);
        if (business.TryGetProperty("packs", out var packs)) ReadStudioPacks(packs);
        int day = clock.SettledDays + 1;
        if (business.GetProperty("exchange").GetProperty("state").GetProperty("day").GetInt32() != day) throw new JsonException("Exchange date differs from business calendar");
        SoftwareState.Parse(business.GetProperty("software").GetRawText(), day, clock.Calendar);
        var lottery = LotteryStation.ParseJson(business.GetProperty("lottery").GetRawText(), null, clock.Calendar.StartYear, null);
        if (lottery.StartYear != clock.Calendar.StartYear || lottery.Day != day) throw new JsonException("Lottery date differs from business calendar");
        ValidateExchange(business.GetProperty("exchange").GetRawText());
        ReadVoice(business.GetProperty("voice").GetRawText());
        if (business.TryGetProperty("teams", out var teams)) ReadSide(teams.GetRawText());
        if (business.TryGetProperty("issuer", out var issuer))
        {
            ValidateIssuer(issuer.GetRawText());
            if (issuer.GetProperty("Through").GetInt32() > day) throw new JsonException("Issuer date ahead of business calendar");
        }
    }

    private void RestoreBusiness(JsonElement root)
    {
        bool hasSection = root.TryGetProperty("business", out var business);
        _autoVacationThreshold = hasSection ? Math.Clamp(TryGetPropInt(business, "staffAutoVacation", 85), 1, 100) : 85;
        _staffAutoTeamBuilding = hasSection && business.TryGetProperty("staffTeamBuildingOptIn", out var automatic) && automatic.ValueKind == JsonValueKind.True;
        string Section(string key) => hasSection && business.TryGetProperty(key, out var item) ? item.GetRawText() : "";
        _businessWindows.Clear();
        FocusBusinessWindow(null, refresh: false);
        RestoreStudioPacks(root);
        SoftwareLoad(Section("software"));
        VoiceLoad(Section("voice"));
        _side = ReadSide(Section("teams"));
        var sideStaff = _empMgr.Employees.Select(SidePersonId).ToHashSet();
        foreach (var job in _side.Jobs)
            foreach (int id in job.Allocation.Keys.Where(id => !sideStaff.Contains(id)).ToArray())
                job.Allocation.Remove(id);
        ExchangeLoad(Section("exchange"));
        IssuerLoad(Section("issuer"));
        LotteryLoad(Section("lottery"));
    }
}
