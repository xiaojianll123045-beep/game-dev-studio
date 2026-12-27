using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private int _workEmployee,_workSite=1;
    private (int Floor,int Room) _workRoom;
    private string _workDivision;
    private bool _workCarryComputer;

    private CheckButton AddWorkplaceMoveOption(Container parent)
    {
        var option = new CheckButton { Name = "CampusCarryComputer", Text = Loc.Tr("workplace.action.carry_computer"),
            ButtonPressed = _workCarryComputer, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        Theme.StyleToggle(option, WorkspaceUi.Ink);
        parent.AddChild(option);
        option.Toggled += value => _workCarryComputer = value;
        return option;
    }
    internal void AddWorkplacePolicy(Container row)
    {
        if (_workplace != null) AddWorkplacePolicyToggle(row);
    }

    private CheckButton AddWorkplacePolicyToggle(Container row)
    {
        var toggle = new CheckButton { Text = Loc.Tr("workplace.policy.allow_home"), ButtonPressed = WorkplaceAllowsHome };
        row.AddChild(toggle);
        toggle.Toggled += WorkplaceSetHomePolicy;
        return toggle;
    }
    private bool CanAssignFixedWorkplace(WorkplaceAssignment assignment, int employeeId, WorkplaceSeat seat, int campus)
    {
        if (IsStudioSeat(seat) || assignment.Occupied is {} current && IsStudioSeat(current)) return false;
        if (_workOccupants.TryGetValue(seat, out int occupant) && occupant != employeeId) return false;
        return assignment.Home || (assignment.Campus == campus && assignment.Occupied.HasValue) || WorkplaceVacancies(campus) > 0;
    }

    private bool AssignFixedWorkplace(Employee employee, WorkplaceSeat seat, bool carryComputer = false)
    {
        int id = employee.Id;
        if (_workplace == null || !_workplace.People.TryGetValue(id, out var assignment) ||
            !_workSeats.TryGetValue(seat, out var location) || !CanAssignFixedWorkplace(assignment, id, seat, location.Campus)) return false;

        if (carryComputer && HasWorkplaceMovingComputer(assignment) &&
            !WorkplaceMoveComputer(assignment.Occupied.Value, seat, refresh: false)) return false;

        _workplace.PreviousCampuses[id] = assignment.Campus;
        _workplace.PreviousSeats[id] = assignment.Preferred;
        assignment.Campus = location.Campus;
        assignment.Preferred = seat;
        assignment.Occupied = assignment.Home ? null : seat;
        assignment.LegacyUnseated = false;
        assignment.EffectiveMonth = GameMonth;
        PinAutomationWorkplace(employee, seat);
        WorkplaceInventoryChanged();
        return true;
    }

    private void DrawWorkplacePaneSelector(Container body)
    {
        var tabs = new GridContainer { Columns = 2 };
        tabs.AddThemeConstantOverride("h_separation", UiTheme.Metric("gap_tight"));
        tabs.AddThemeConstantOverride("v_separation", UiTheme.Metric("gap_tight"));
        body.AddChild(tabs);
        var group = new ButtonGroup();
        foreach (var (pane, key, team) in new[] { (WorkplacePane.Seats, "campus.Office", false), (WorkplacePane.Seats, "workplace.team.tab", true),
            (WorkplacePane.Home, "workplace.action.work_from_home", false), (WorkplacePane.Computers, "computer.title", false),
            (WorkplacePane.Land, "campus_build.field.lot", false) })
        {
            var tab = new Button { Name = "CampusWorkplace" + (team ? "Team" : pane.ToString()), Text = Loc.Tr(key), ButtonGroup = group,
                ToggleMode = true, ButtonPressed = pane == _workplacePane && (pane != WorkplacePane.Seats || team == _workplaceTeamPane), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                AutowrapMode = TextServer.AutowrapMode.WordSmart };
            tabs.AddChild(tab);
            if (tab.ButtonPressed)
            {
                var selected = UiTheme.Box("pressed", "Button");
                selected.BorderWidthBottom = UiTheme.Metric("focus_width");
                selected.BorderColor = UiTheme.Color("accent");
                tab.AddThemeStyleboxOverride("pressed", selected);
                tab.AddThemeStyleboxOverride("hover_pressed", selected);
            }
            tab.Pressed += () => {
                if (_workplacePane == pane && _workplaceTeamPane == team) return;
                _workplacePane = pane;
                _workplaceTeamPane = team;
                DrawCampusTools();
            };
        }
    }

    private void DrawWorkplaceDesk(Container body)
    {
        void StylePolicy(CheckButton toggle, string name)
        {
            toggle.Name = name;
            toggle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            toggle.AddThemeFontSizeOverride("font_size", UiTheme.Size("body"));
            Theme.StyleToggle(toggle, WorkspaceUi.Ink);
        }
        Button Act(Container row, string key, Func<bool> command, bool enabled = true) =>
            CampusAction(row, Loc.Tr(key), () => { Feedback(command()); DrawCampusTools(); }, enabled);
        OptionButton Choice(Container row, string[] labels, int selected, Action<int> change, string name) =>
            CampusChoice(row, labels, selected, i => { change(i); DrawCampusTools(); }, name);

        if (_workplacePane is WorkplacePane.Seats or WorkplacePane.Home)
        {
            var policies = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
            body.AddChild(policies);
            StylePolicy(AddWorkplacePolicyToggle(policies), "CampusAllowHome");
            if (_workplacePane == WorkplacePane.Seats)
            {
                var auto = new CheckButton { Text = Loc.Tr("workplace.policy.auto_assign"), ButtonPressed = _workplace.AutoAssign };
                policies.AddChild(auto);
                StylePolicy(auto, "CampusAutoAssign");
                auto.Toggled += value => { _workplace.AutoAssign = value; WorkplaceInventoryChanged(); };
            }
        }
        var sites = WorkplaceSiteIds().ToArray();
        if (sites.Length == 0) return;
        if (!sites.Contains(_workSite)) _workSite = sites[0];
        if (_workplacePane == WorkplacePane.Seats && _workplaceTeamPane)
        {
            DrawTeamWorkplaceDesk(body, sites);
            return;
        }
        if (_workplacePane == WorkplacePane.Seats)
        {
            Choice(body, sites.Select(c => Loc.TrF(c < 0 ? "workplace.campus.surveyed" : "workplace.campus.building",
                WorkRegion(c), Math.Abs(c), WorkplaceVacancies(c))).ToArray(), Array.IndexOf(sites, _workSite), i => _workSite = sites[i], "CampusWorkSite");
        }
        var employees = _empMgr.Employees.OrderBy(e => e.Id).ToArray();
        var employee = employees.FirstOrDefault(x => x.Id == _workEmployee) ?? employees.FirstOrDefault();
        if (employee != null && _workplace.People.TryGetValue(employee.Id, out var a))
        {
            var e = employee;
            Choice(body, employees.Select(x => x.DisplayName).ToArray(), Array.IndexOf(employees, e), i => _workEmployee = employees[i].Id, "CampusWorkEmployee");
            var device = ActiveWorkComputer(e.Id, a);
            string reason = HomeBlock(a, device);
            string status = a.Home ? Loc.Tr("workplace.status.home") : a.Occupied is {} s
                ? Loc.TrF("workplace.status.seat", Math.Abs(s.Floor), s.Room, s.Number) : Loc.Tr("workplace.status.unassigned");
            double output = WorkplaceRate(e, SkillType.Program);
            string summary = a.Home || reason == null ? Loc.TrF("workplace.status.summary", e.DisplayName, status, output)
                : Loc.TrF("workplace.status.summary_blocked", e.DisplayName, status, output, reason);
            body.AddChild(WorkspaceUi.Text(summary, UiTheme.Size("body"), WorkspaceUi.Muted));

            if (_workplacePane == WorkplacePane.Seats)
            {
                AddWorkplaceMoveOption(body);
                var row = CampusActions(body);
                Act(row, "workplace.action.assign_seat", () => WorkplaceMove(new[]{e}, _workSite, false, _workCarryComputer));
                if (_workplace.PreviousCampuses.ContainsKey(e.Id)) Act(row, "workplace.action.restore_seat", () => UndoWorkplaceMove(e, _workCarryComputer));
                var rooms = _workSeats.Where(p => !IsStudioSeat(p.Key) && p.Value.Campus == _workSite).GroupBy(p => (p.Key.Floor, p.Key.Room)).ToArray();
                if (rooms.Length > 0)
                {
                    var selected = rooms.FirstOrDefault(g => g.Key == _workRoom) ?? rooms[0];
                    var seats = selected.Select(p => p.Key.Number).Order().ToArray();
                    var fields = CampusFields(body);
                    Choice(fields, rooms.Select(g => Loc.TrF("workplace.room", Math.Abs(g.Key.Floor), g.Key.Room)).ToArray(),
                        Array.IndexOf(rooms, selected), i => _workRoom = rooms[i].Key, "CampusWorkRoom");
                    var index = new SpinBox { MinValue = 1, MaxValue = seats.Length, Step = 1,
                        Value = a.Preferred is {} prior && prior.Floor == selected.Key.Floor && prior.Room == selected.Key.Room
                            ? Math.Max(1, Array.IndexOf(seats, prior.Number) + 1) : 1 };
                    fields.AddChild(index);
                    int campus = _workSite;
                    WorkplaceSeat SelectedSeat() => new(selected.Key.Floor, selected.Key.Room, seats[(int)index.Value - 1]);
                    var fixedSeat = Act(body, "workplace.action.assign_fixed_seat", () => AssignFixedWorkplace(e, SelectedSeat(), _workCarryComputer),
                        CanAssignFixedWorkplace(a, e.Id, SelectedSeat(), campus));
                    index.ValueChanged += _ => fixedSeat.Disabled = !CanAssignFixedWorkplace(a, e.Id, SelectedSeat(), campus);
                }
                if (a.Occupied is {} seat) ShowWorkplaceRoute(body, seat);
                var team = _teamMgr.Teams.Find(t => t.DesktopId == a.Team);
                if (team != null) Act(body, "workplace.action.move_team", () => WorkplaceMoveTeam(team, _workSite, true, _workCarryComputer));
                var others = _teamMgr.Teams.Where(t => t != team).ToArray();
                if (others.Length > 0)
                {
                    var target = new OptionButton { FitToLongestItem = false, AutowrapMode = TextServer.AutowrapMode.WordSmart };
                    Theme.StyleOptionButton(target);
                    foreach (var t in others) target.AddItem(t.Name);
                    body.AddChild(target);
                    var transfer = CampusActions(body);
                    Act(transfer, "workplace.action.transfer_keep_seat", () => _teamMgr.AddToTeam(others[target.Selected], e));
                    Act(transfer, "workplace.action.transfer_reassign_seat", () => {
                        var t = others[target.Selected];
                        int site = _workplace.Teams.GetValueOrDefault(t.DesktopId, _workSite);
                        return WorkplaceMove(new[]{e}, site, false, _workCarryComputer) && _teamMgr.AddToTeam(t, e);
                    });
                }
            }
            else if (_workplacePane == WorkplacePane.Home)
            {
                var networks = new string[]{null}.Concat(AvailableHomeNetworks()).ToArray();
                Choice(body, networks.Select(n => Loc.Tr(n == null ? "workplace.network.none" : n == "basic" ? "workplace.network.basic" : "workplace.network.broadband")).ToArray(),
                    Array.IndexOf(networks, a.Network), i => WorkplaceHomeNetwork(e, networks[i]), "CampusHomeNetwork");
                Act(body, a.Home ? "workplace.action.return_to_campus" : "workplace.action.work_from_home", () => WorkplaceToggleHome(e, !a.Home),
                    a.Home ? WorkplaceVacancies(a.Campus) > 0 : reason == null);
            }
            else if (_workplacePane == WorkplacePane.Computers)
            {
                if (!a.Home && !a.Approved && a.Occupied.HasValue) Act(body, "workplace.action.issue_computer", () => IssueStoredWorkComputer(e.Id));
                if (a.Approved && InstalledComputer(PersonalSocket(e.Id)) is { Broken: true })
                {
                    body.AddChild(WorkspaceUi.Text(Loc.Tr("workplace.personal.in_repair")));
                    if (PersonalRepairSubstitute(PersonalSocket(e.Id)) is { } spare)
                    {
                        string model = PC.Model(spare.Build.Model) is { } item ? ComputerModelLabel(item) : spare.Build.Model;
                        body.AddChild(WorkspaceUi.Text(Loc.TrF("workplace.personal.loan_active", model)));
                    }
                    else
                    {
                        bool available = PersonalRepairSpare(e.Id).Value != null;
                        Act(body, "workplace.action.borrow_spare", () => IssuePersonalRepairSpare(e.Id), available);
                        if (!available) body.AddChild(WorkspaceUi.Text(Loc.Tr("workplace.personal.no_spare")));
                    }
                }
                if (a.Requested)
                {
                    if (PC.Model(a.RequestedModel) is {} requested) body.AddChild(WorkspaceUi.Text(ComputerModelLabel(requested)));
                    Act(body, "workplace.action.approve_personal", () => WorkplaceApprovePersonal(e, true));
                    Act(body, "popup.reject", () => RefusePersonalComputer(e));
                }
                if (a.Approved) Act(body, "workplace.action.cancel_personal", () => RefusePersonalComputer(e));
                var pending = employees.Where(person => _workplace.People.GetValueOrDefault(person.Id)?.Requested == true).ToArray();
                if (pending.Length > 0) Act(body, "workplace.personal.approve_all", () => {
                    bool approved = false;
                    foreach (var person in pending) approved |= WorkplaceApprovePersonal(person, true);
                    return approved;
                });
            }
        }
        if (_workplacePane != WorkplacePane.Seats) return;
        var divisions = Empire.Divisions.OrderBy(d => d.Kind).ToArray();
        if (divisions.Length == 0) return;
        StudioSurfaces.Rule(body, UiTheme.Color("rule"));
        var division = divisions.FirstOrDefault(x => CampusOwner(x) == _workDivision) ?? divisions[0];
        var staffing = CampusFields(body);
        Choice(staffing, divisions.Select(x => CampusOwnerName(CampusOwner(x))).ToArray(), Array.IndexOf(divisions, division),
            i => _workDivision = CampusOwner(divisions[i]), "CampusWorkDivision");
        int local = WorkplaceDivisionSplit(division).Where(p => p.Site == _workSite).Sum(p => p.Count);
        var count = new SpinBox { MinValue = 0, MaxValue = division.Staff, Step = 1, Value = local };
        staffing.AddChild(count);
        Act(body, "workplace.action.allocate_division", () => WorkplaceAssignDivision(division, _workSite, (int)count.Value));
    }
    partial void ShowWorkplaceRoute(Container body,WorkplaceSeat seat);
}
