using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    internal event Action<string> StudioMoveRequested;
    internal event Action<string> StudioLocateRequested;

    private void OpenStudioDirectory(Team team = null)
    {
        var assigned = StudioClusters.Find(c => c.OrderedTeams.Any(a => a.TeamDesktopId == team?.DesktopId));
        if (assigned != null) { OpenIndoorStudioManagement(assigned.ModuleIds[0]); return; }
        var window = MakeWorkspaceWindow(Loc.Tr("indoor_studio.title"), new(530, 430), new(350, 270));
        var list = WorkspaceUi.Stack();
        AddScroll(window).AddChild(list);
        list.AddChild(WorkspaceUi.Text(Loc.Tr("indoor_studio.rule")));
        if (StudioPlacementRequested != null)
            foreach (var type in BonusRoomData.Data.Keys)
                list.AddChild(WorkspaceUi.ActionButton(Loc.Tr("indoor_studio.build") + " · " + type.Name(), () => {
                    if (BeginIndoorStudioPlacement(type)) CloseManagementPanel(window);
                }));
        foreach (var c in StudioClusters)
        {
            string caption = c.Type.Name() + " · " + Loc.TrF("indoor_studio.modules_fmt", c.ModuleIds.Length, c.Capacity);
            list.AddChild(WorkspaceUi.ActionButton(caption, () => OpenIndoorStudioManagement(c.ModuleIds[0])));
        }
        foreach (var module in StudioModules.Where(m => m.PendingPlacement))
        {
            var move = WorkspaceUi.ActionButton(module.Type.Name() + " · " + Loc.Tr("indoor_studio.pending"), () => {
                CloseManagementPanel(window);
                BeginIndoorStudioPlacement(module.Type, module.ModuleId);
            });
            move.Disabled = StudioMoveRequested == null && StudioPlacementRequested == null;
            list.AddChild(move);
        }
    }

    private void ConfirmStudioAction(string question, Action action)
    {
        var prompt = MakeWorkspaceWindow(Loc.Tr("indoor_studio.manage"), new(480, 240), new(330, 210));
        var body = WorkspaceUi.Body(prompt);
        body.AddChild(WorkspaceUi.Text(question));
        var buttons = WorkspaceUi.Actions();
        body.AddChild(buttons);
        buttons.AddChild(WorkspaceUi.ActionButton(Loc.Tr("ui.confirm"), () => { CloseManagementPanel(prompt); action(); }, true));
        buttons.AddChild(WorkspaceUi.ActionButton(Loc.Tr("ui.cancel"), () => CloseManagementPanel(prompt)));
    }

    internal void OpenIndoorStudioManagement(string moduleId)
    {
        if (StudioModules.FirstOrDefault(m => m.ModuleId == moduleId && !m.PendingPlacement) is not { } initial) return;
        static string T(string key) => Loc.Tr("indoor_studio." + key);
        static string F(string key, params object[] args) => Loc.TrF("indoor_studio." + key, args);
        var panel = MakeWorkspaceWindow($"{T("manage")} · {initial.Type.Name()}", new(940, 670), new(610, 440));
        var body = WorkspaceUi.Body(panel);
        var summary = WorkspaceUi.Text("", color: WorkspaceUi.Accent);
        body.AddChild(summary);
        body.AddChild(WorkspaceUi.Text(T("priority_hint")));
        var columns = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 14);
        body.AddChild(columns);
        ScrollContainer Column(string title)
        {
            var column = WorkspaceUi.Stack(6);
            columns.AddChild(column);
            column.AddChild(WorkspaceUi.Title(title));
            var scroll = new ScrollContainer {
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                SizeFlagsVertical = Control.SizeFlags.ExpandFill, FollowFocus = true
            };
            column.AddChild(scroll);
            return scroll;
        }
        var left = Column(T("available_teams"));
        var right = Column(T("assigned_teams"));
        var actions = WorkspaceUi.Actions();
        body.AddChild(actions);
        var move = WorkspaceUi.ActionButton(T("move"), () => {
            CloseManagementPanel(panel);
            BeginIndoorStudioPlacement(initial.Type, moduleId);
        });
        move.Disabled = StudioMoveRequested == null && StudioPlacementRequested == null;
        var locate = WorkspaceUi.ActionButton(T("locate"), () => {
            CloseManagementPanel(panel);
            StudioLocateRequested?.Invoke(moduleId);
        });
        locate.Disabled = StudioLocateRequested == null;
        actions.AddChild(locate);
        actions.AddChild(move);
        actions.AddChild(WorkspaceUi.ActionButton(T("demolish"), () => {
            var m = StudioModules.Find(x => x.ModuleId == moduleId);
            if (m == null) return;
            long revision = StudioRevision;
            ConfirmStudioAction(T("demolish_confirm_fmt"), () => {
                var result = TryCommitStudioEdit(new(m.Type, m.HostKind, m.FloorId, m.SpaceId, m.GridX,
                    m.GridZ, m.QuarterTurns, m.ModuleId, true), revision);
                if (!result.Success) ShowToast(T("manage"), result.Message, DeskGold);
            });
        }, caution: true));
        var recruit = WorkspaceUi.ActionButton(Loc.Tr("ui.recruit"), () => {
            var current = StudioClusters.Find(c => c.ModuleIds.Contains(moduleId));
            if (current == null) return;
            var window = MakeWorkspaceWindow(Loc.Tr("ui.recruit"), new(520, 390), new(340, 230));
            var list = WorkspaceUi.Stack();
            AddScroll(window).AddChild(list);
            foreach (var assignment in current.OrderedTeams)
            {
                var team = _teamMgr.Teams.Find(t => t.DesktopId == assignment.TeamDesktopId);
                if (TeamStudioVacancies(team) == 0) continue;
                foreach (var candidate in _empMgr.PendingTalent.Where(e => e.SignedForStartMonth < 0))
                    list.AddChild(WorkspaceUi.ActionButton($"{candidate.DisplayName} · ¥{candidate.Salary:N0} → {team.Name}", () => {
                        if (StudioClusters.Contains(current) && _empMgr.SignCandidate(candidate, team) == EmployeeManager.DrawStatus.Ready)
                            RefreshRosterWindows();
                        CloseManagementPanel(window);
                    }));
            }
        });
        actions.AddChild(recruit);
        bool queued = false;
        bool Open() => GodotObject.IsInstanceValid(panel) && panel.IsInsideTree() && !panel.IsQueuedForDeletion();
        void Schedule()
        {
            if (queued || !Open()) return;
            queued = true;
            Callable.From(() => {
                if (!Open()) return;
                if (WorkspaceUi.HasPendingButtonPress(body) || panel.GetViewport().GuiIsDragging())
                {
                    GetTree().ProcessFrame += ScheduleOnce;
                    return;
                }
                queued = false;
                Refresh();
            }).CallDeferred();
        }
        void ScheduleOnce()
        {
            GetTree().ProcessFrame -= ScheduleOnce;
            queued = false;
            Schedule();
        }
        void Refresh()
        {
            // Follow the clicked module even if a join or split changes its cluster ID.
            var cluster = StudioClusters.FirstOrDefault(c => c.ModuleIds.Contains(moduleId));
            if (cluster == null) { CloseManagementPanel(panel); return; }
            var floor = GetStudioFloorSnapshot(cluster.FloorId);
            var ids = cluster.ModuleIds.ToHashSet();
            var seats = floor.Seats.Where(s => ids.Contains(s.ModuleId)).ToArray();
            recruit.Disabled = cluster.OrderedTeams.Length == 0 || seats.All(s => s.EmployeeId.HasValue) ||
                !_empMgr.PendingTalent.Any(e => e.SignedForStartMonth < 0);
            var bonus = ActiveStudioBonus(cluster);
            if (T("bonus_fmt").Contains(":P", StringComparison.OrdinalIgnoreCase)) bonus /= 100f;
            var rent = _roomMgr.RentWithTalent(BonusRoomData.Data[cluster.Type].MonthlyRent * ids.Count);
            summary.Text = string.Join("   ·   ",
                F("modules_fmt", ids.Count, cluster.Capacity),
                F("capacity_fmt", seats.Count(s => s.EmployeeId.HasValue), cluster.Capacity),
                F("equipped_fmt", seats.Count(s => s.Equipped), cluster.Capacity),
                F("present_fmt", seats.Count(s => s.Present)), F("rent_fmt", rent),
                F("bonus_fmt", bonus));
            int previousLeft = left.ScrollVertical, previousRight = right.ScrollVertical;
            WorkspaceUi.Clear(left);
            WorkspaceUi.Clear(right);
            void Edit(string teamId, int finalIndex)
            {
                if (!Open()) return;
                var previous = StudioClusters.Find(c => c != cluster && c.OrderedTeams.Any(a => a.TeamDesktopId == teamId));
                void Commit() { if (Open()) EditStudioTeam(cluster.ClusterId, teamId, finalIndex, floor.Revision); }
                if (previous != null && finalIndex >= 0)
                    ConfirmStudioAction(F("switch_confirm_fmt", _teamMgr.Teams.Find(t => t.DesktopId == teamId)?.Name, previous.Type.Name()), Commit);
                else Commit();
                Schedule();
            }
            var order = cluster.OrderedTeams;
            var view = new IndoorStudioTeamList(left, right, order.Length, Edit);
            var assigned = order.Select(a => a.TeamDesktopId).ToHashSet();
            var available = _teamMgr.Teams.Where(t => !assigned.Contains(t.DesktopId)).ToArray();
            foreach (var team in available)
            {
                var previous = StudioClusters.FirstOrDefault(c => c.OrderedTeams.Any(a => a.TeamDesktopId == team.DesktopId));
                view.Add(team.DesktopId, team.Name + $" · {team.Members.Count}",
                    previous == null ? "" : $"{previous.Type.Name()} → {cluster.Type.Name()}", -1, T("add_team"), null, null);
            }
            for (int i = 0; i < order.Length; i++)
            {
                var team = _teamMgr.Teams.FirstOrDefault(t => t.DesktopId == order[i].TeamDesktopId);
                if (team == null) continue;
                var members = team.Members.Select(m => m.Id).ToHashSet();
                var occupied = seats.Where(s => s.EmployeeId is int employee && members.Contains(employee)).ToArray();
                int overflow = members.Count - occupied.Length;
                view.Add(team.DesktopId, team.Name + " · " + F("capacity_fmt", occupied.Length, members.Count) + " · " + F("equipped_fmt", occupied.Count(s => s.Equipped), occupied.Length),
                    overflow > 0 ? F("overflow_fmt", overflow) : "", i, T("remove_team"), T("move_up"), T("move_down"));
            }
            if (available.Length == 0) view.ShowEmpty(false, T("no_teams"));
            if (order.Length == 0) view.ShowEmpty(true, T("empty"));
            left.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, previousLeft);
            right.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, previousRight);
        }
        StudioChanged += Schedule;
        panel.TreeExiting += () => {
            StudioChanged -= Schedule;
            GetTree().ProcessFrame -= ScheduleOnce;
        };
        Refresh();
    }
}
