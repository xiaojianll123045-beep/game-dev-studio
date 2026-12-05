using System;
using System.Text.Json;
using System.Linq;
using Godot;

public partial class GameManager
{
    private StudioCalendar _calendar;
    internal int SettledBusinessDays => _settledBusinessDays;
    internal float ConceptProductionShare(int approvedDay) => !_closingMonth || approvedDay <= 0 ? 1f :
        Mathf.Clamp((_settledBusinessDays - approvedDay) / (float)WorkMonthDays, 0f, 1f);
    internal int WorkMonthDays => StudioCalendar.MonthLength(_closingMonth ? Math.Max(0, GameMonth - 1) : GameMonth);
    internal string StudioDate => FormatStudioDate(GameMonth, StudioCalendar.DayIndex(GameMonth, MonthProgress));
    internal static string FormatStudioDate(int month, int dayIndex) => Loc.TrF("date.studio_ymd", month / 12 + 1, month % 12 + 1, dayIndex + 1);
    private int _settledBusinessDays;
    internal int BusinessDay => _settledBusinessDays + 1;
    internal int NextTrainingReturnDay()
    {
        int month = _calendar.MonthOf(BusinessDay);
        int date = BusinessDay - _calendar.Start(month);
        return _calendar.Start(month + 1) + Math.Min(date, StudioCalendar.MonthLength(month + 1));
    }
    private Panel _businessPanel;
    private string _businessTitle;
    private ScrollContainer _businessScroll;
    private Action _businessDaily;

    private void AdvanceStudioTime(float elapsedMonths)
    {
        float next = MonthProgress + elapsedMonths;
        while (next >= 1f && HasStudioClock && !Paused)
        {
            next -= 1f;
            MonthProgress = 0;
            int previous = GameMonth;
            OnMonthEnd();
            if (GameMonth == previous) return; // A mod vetoed this rollover.
        }
        if (!HasStudioClock || Paused) return;
        MonthProgress = next;
        AdvanceBusinessThrough(_calendar.Start(GameMonth) + StudioCalendar.DayIndex(GameMonth, MonthProgress));
    }

    private void AdvanceBusinessThrough(int elapsedDays)
    {
        if (_settledBusinessDays >= elapsedDays) return;
        while (_settledBusinessDays < elapsedDays)
        {
            _teamMgr.ScheduleAutoVacations();
            _settledBusinessDays++;
            foreach (var team in _teamMgr.Teams)
                if (team.Task == TeamTask.DevelopGame) team.CurrentProject?.RecordLeadDay(team, GameMonth);
            _devMgr.AdvanceStagePlanningDay();
            SoftwareAdvanceDay();
            VoiceAdvanceDay();
            SideAdvanceDay();
            ExchangeAdvanceDay();
            IssuerAdvanceDay();
            LotteryAdvanceDay();
            RecordOfficeWorkday();
            _teamMgr.FinishTeamVacationDay();
            if (!_closingMonth || _settledBusinessDays < elapsedDays) _empMgr.ReturnTrainees(BusinessDay);
        }
        if (GodotObject.IsInstanceValid(_businessPanel) && !_businessPanel.IsQueuedForDeletion() && IsTopManagementPanel(_businessPanel))
            _businessDaily?.Invoke();
        _hudNeedsFullRefresh = true;
    }

    internal void RecordOfficeWorkday()
    {
        var crowded = _roomMgr.CrowdedDesks().Where(desk => desk.Value.EmployeeId.HasValue)
            .Select(desk => desk.Value.EmployeeId.Value).ToHashSet();
        var onTeamLeave = _teamMgr.Teams.Where(team => team.OnTeamVacation)
            .SelectMany(team => team.Members).ToHashSet();
        foreach (var employee in _empMgr.Employees)
        {
            bool scheduled = GameDevManager.WorkingThisMonth(employee) && !onTeamLeave.Contains(employee);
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

    private void BusinessDaily(Action update) => _businessDaily += update;

    // Older game saves omit the entire business section.
    private string SaveBusiness() => "{\"version\":1,\"throughDay\":" + _settledBusinessDays +
        ",\"calendarMonth\":" + _calendar.FirstMonth + ",\"calendarStart\":" + _calendar.ElapsedAtStart +
        ",\"packs\":" + SaveStudioPacks() + ",\"issuer\":" + IssuerSave() + ",\"teams\":" + JsonSerializer.Serialize(_side) + ",\"software\":" + SoftwareSave() + ",\"voice\":" + VoiceSave() +
        ",\"exchange\":" + ExchangeSave() + ",\"lottery\":" + LotterySave() + "}";

    private static StudioCalendar ReadCalendar(JsonElement business) => new(business.GetProperty("calendarMonth").GetInt32(), business.GetProperty("calendarStart").GetInt32());

    private static void ValidateBusiness(JsonElement root)
    {
        if (!root.TryGetProperty("business", out var business)) return;
        if (business.ValueKind != JsonValueKind.Object || business.GetProperty("version").GetInt32() != 1 ||
            business.GetProperty("throughDay").GetInt32() is < 0 or int.MaxValue) throw new JsonException("Invalid business calendar");
        foreach (string key in new[] { "software", "exchange", "lottery", "voice" })
            if (business.GetProperty(key).ValueKind != JsonValueKind.Object) throw new JsonException("Invalid business section: " + key);
        if (business.TryGetProperty("packs", out var packs)) ReadStudioPacks(packs);
        int day = business.GetProperty("throughDay").GetInt32() + 1;
        if (business.GetProperty("exchange").GetProperty("state").GetProperty("day").GetInt32() != day) throw new JsonException("Exchange date differs from business calendar");
        StudioCalendar? calendar = null;
        if (business.TryGetProperty("calendarMonth", out _))
        {
            calendar = ReadCalendar(business);
            if (calendar.Value.FirstMonth < 0 || calendar.Value.ElapsedAtStart > day - 1) throw new JsonException("Invalid calendar anchor");
        }
        SoftwareState.Parse(business.GetProperty("software").GetRawText(), day, calendar);
        if (LotteryStation.ParseJson(business.GetProperty("lottery").GetRawText(), null, LotteryStartYear, null).Day != day) throw new JsonException("Lottery date differs from business calendar");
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
        string Section(string key) => hasSection && business.TryGetProperty(key, out var item) ? item.GetRawText() : "";
        bool legacy = !hasSection || !business.TryGetProperty("calendarMonth", out _);
        _settledBusinessDays = hasSection ? business.GetProperty("throughDay").GetInt32() : checked(GameMonth * 30 + (int)(MonthProgress * 30));
        if (legacy) MonthProgress = StudioCalendar.FromLegacyProgress(GameMonth, MonthProgress);
        int dayIndex = StudioCalendar.DayIndex(GameMonth, MonthProgress);
        _calendar = legacy ? new(GameMonth, _settledBusinessDays - dayIndex) : ReadCalendar(business);
        _businessDaily = null;
        RestoreStudioPacks(root);
        SoftwareLoad(Section("software"));
        VoiceLoad(Section("voice"));
        _side = ReadSide(Section("teams"));
        ExchangeLoad(Section("exchange"));
        IssuerLoad(Section("issuer"));
        LotteryLoad(Section("lottery"));
    }
}
