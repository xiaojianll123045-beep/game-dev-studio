using System.Linq;
using Godot;

public partial class GameManager
{
    private bool _staffAutoTeamBuilding;
    internal Team StaffTeamOf(Employee employee) => _teamMgr.TeamOf(employee);

    internal void MarkAllTeamsTeamBuilding(int month)
    {
        foreach (var team in _teamMgr.Teams.Where(team => team.Members.Count > 0)) team.LastTeamBuildingMonth = month;
    }

    private bool CanOfferTeamBuilding() => _teamMgr.Teams.Any(team =>
        _res.EligibleTeamBuildingStaff(team).Count(member => member.MonthsEmployed >= 1) >= 2);

    internal void QueueStoryTeamBuilding(System.Action decline)
    {
        if (!CanOfferTeamBuilding() || _studioEvents.Any(item => item.Key == $"staff-auto-team-building:{GameMonth}")) return;
        int month = GameMonth;
        long quote = _res.QuoteTeamBuilding(null);
        if (quote == 0) { decline(); return; }
        bool settled = false;
        bool Current() => !settled && GameMonth == month;
        bool CanAccept() => Current() && _res.QuoteTeamBuilding(null) == quote && _res.Money >= quote;
        QueueStudioEvent($"story-team-building:{month}", Current, Loc.Tr("evt.teambuild_title"), Loc.Tr("evt.teambuild_desc"), DeskTeal,
            new(Loc.Tr("evt.teambuild_yes"), () =>
            {
                if (!CanAccept() || !_res.TeamBuilding(null)) return false;
                return settled = true;
            }, CanAccept, Loc.TrF("misc.total_cost", quote)),
            new(Loc.Tr("evt.teambuild_no"), () =>
            {
                if (!Current()) return false;
                decline();
                return settled = true;
            }, Current));
    }

    private void ProcessStaffTeamBuilding()
    {
        if (!CanOfferTeamBuilding() || _studioEvents.Any(item => item.Key == $"story-team-building:{GameMonth}")) return;
        long quote = _res.QuoteTeamBuilding(null);
        if (quote <= 0) return;
        if (_staffAutoTeamBuilding)
        {
            if (_res.Money >= quote && _res.TeamBuilding(null))
                ShowToast(Loc.Tr("staff.team_building_all"), Loc.TrF("misc.total_cost", quote), DeskTeal);
            return;
        }
        int month = GameMonth;
        bool CurrentQuote() => GameMonth == month && _res.QuoteTeamBuilding(null) == quote;
        AddStudioEvent("staff-auto-team-building:" + month, CurrentQuote,
            Loc.Tr("evt.teambuild_title"), Loc.Tr("evt.teambuild_desc") + "\n" + Loc.TrF("misc.total_cost", quote), DeskTeal,
            [new(Loc.Tr("staff.team_building_all"), () => CurrentQuote() && _res.TeamBuilding(null),
                () => CurrentQuote() && _res.Money >= quote), new(Loc.Tr("evt.teambuild_no"), () => true)], false);
    }

    private void ShowStaffTeamBuilding(Team team)
    {
        var panel = MakeWorkspaceWindow(Loc.Tr(team == null ? "staff.team_building_all" : "toast.team_building_title"),
            new(460, 300), new(300, 190));
        var content = WorkspaceUi.Stack(8);
        AddScroll(panel).AddChild(content);
        var preview = WorkspaceUi.Text("");
        content.AddChild(preview);
        Button apply = null;
        apply = BusinessButton(content, Loc.Tr("toast.team_building_title"), () =>
        {
            if (team != null && !_teamMgr.Teams.Contains(team)) { panel.QueueFree(); return; }
            if (_res.TeamBuilding(team))
            {
                RefreshRosterWindows();
                panel.QueueFree();
            }
            else Refresh();
        });
        Refresh();
        void Refresh()
        {
            int count = _res.EligibleTeamBuildingStaff(team).Length;
            long cost = _res.QuoteTeamBuilding(team);
            preview.Text = count > 0 ? $"{count} · ¥{cost:N0}" : Loc.Tr("staff.team_building_cooldown");
            apply.Disabled = cost <= 0 || cost > _res.Money;
        }
    }

    private void ShowStaffCompanySettings()
    {
        var panel = MakeWorkspaceWindow(Loc.Tr("staff.company_settings"), new(450, 300), new(300, 190));
        var body = WorkspaceUi.Stack(8);
        AddScroll(panel).AddChild(body);
        body.AddChild(WorkspaceUi.Text(Loc.Tr("interface.team.vacation_auto") + " · " + Loc.Tr("panel.col_fatigue")));
        var fatigue = new SpinBox { MinValue = 1, MaxValue = 100, Value = _autoVacationThreshold, Suffix = "/100" };
        body.AddChild(fatigue);
        fatigue.ValueChanged += value => _autoVacationThreshold = (int)value;
        var auto = new CheckBox { Text = Loc.Tr("staff.auto_team_building"), ButtonPressed = _staffAutoTeamBuilding };
        body.AddChild(auto);
        auto.Toggled += enabled => _staffAutoTeamBuilding = enabled;
        if (HasIndustryCampaign)
        {
            var rooms = ClimateSpaces().Where(s => s.Operating).ToArray();
            var room = rooms.FirstOrDefault();
            AddClimateTargets(body, room, rooms.Where(s => s.Building == room.Building).ToArray(), () => {}, companyOnly: true);
        }
    }
}
