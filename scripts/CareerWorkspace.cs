using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static readonly string[] GameAxisNames = { "core_gameplay", "visual", "audio_design", "story_text", "program_stable", "online_service" };
    internal static string LeadAxis(int axis, bool software) => software ? SoftwareName(SoftwareAxes[axis]) : Loc.Tr("career.axis." + GameAxisNames[axis]);

    // Ability bands are visible at a glance. Exact progress is available on hover.
    private static void SkillTiles(VBoxContainer parent, Employee e, bool dark = false)
    {
        foreach (var (heading, skills) in EmployeeSkillGroups(e))
        {
            parent.AddChild(WorkspaceUi.Text(heading, 14, WorkspaceUi.Accent));
            DomainTiles(parent, e, skills, dark);
        }
    }

    private static void DomainTiles(VBoxContainer parent, Employee e, TalentAbility[] skills, bool dark)
    {
        var grid = new GridContainer { Columns = 1, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 8); grid.AddThemeConstantOverride("v_separation", 6);
        parent.AddChild(grid);
        float tileWidth = 1;
        foreach (var ability in skills)
        {
            int level = e.Talent.Ability(ability).Level;
            int band = TalentProfile.AbilityBand(level);
            bool developed = TalentProgression.IsNonGameAbility(ability) && (level > 0 || e.Talent.Ability(ability).Experience > 0);
            bool main = developed || TalentProgression.Abilities(e.Talent.PrimaryDomain).Contains(ability);
            var tile = WorkspaceUi.Card(grid, main ? new Color("d7eee5") : dark ? new Color("edf0e9") : WorkspaceUi.Paper);
            tile.GetParent<PanelContainer>().TooltipText = e.Talent.AbilityDetails(ability);
            var header = new HBoxContainer(); tile.AddChild(header);
            var label = WorkspaceUi.Text(TalentProfile.AbilityLabel(ability), 13, main ? WorkspaceUi.Accent : WorkspaceUi.Ink);
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            var value = WorkspaceUi.Text(developed ? $"{level} · {TalentProfile.BandLabel(band)}" : TalentProfile.BandLabel(band), 16, main ? WorkspaceUi.Accent : WorkspaceUi.Muted);
            value.AutowrapMode = TextServer.AutowrapMode.Off;
            label.VerticalAlignment = value.VerticalAlignment = VerticalAlignment.Center;
            label.SizeFlagsVertical = value.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            header.AddChild(label); header.AddChild(value);
            float padding = tile.GetParent<PanelContainer>().GetThemeStylebox("panel").GetMinimumSize().X;
            float nameWidth = label.GetThemeFont("font").GetStringSize(label.Text, fontSize: label.GetThemeFontSize("font_size")).X;
            tileWidth = Mathf.Max(tileWidth, padding + Mathf.Ceil(nameWidth) + header.GetThemeConstant("separation") + value.GetMinimumSize().X);
        }
        void FitColumns()
        {
            int gap = grid.GetThemeConstant("h_separation");
            grid.Columns = Mathf.Clamp(Mathf.FloorToInt((grid.Size.X + gap) / (tileWidth + gap)), 1, 3);
        }
        grid.Resized += FitColumns;
        FitColumns();
    }

    private IEnumerable<string> WorkAssignments(Employee employee)
    {
        foreach (var t in _teamMgr.Teams)
            if (t.Members.Contains(employee) && t.CurrentProject is {} p && !p.IsReleased)
                foreach (var line in AssignmentLines(p.Name, employee, p.ModuleLeads, ProjectLeads.GameMask(p), false, !t.OnTeamVacation && ProjectLeads.Present(employee) && p.Phase == DevPhase.Developing && (p.StagePlan == null || p.StagePlan.WorkDone >= GameDevManager.PlanningWork(p)))) yield return line;
        if (_software.Current is {} s)
            foreach (var line in AssignmentLines(s.Name, employee, s.ModuleLeads, SoftwareWorkMask(s), true, SoftwareStaffAvailable(employee) && SoftwareDeliveryShare(employee) > 0)) yield return line;
    }
    private static IEnumerable<string> AssignmentLines(string name, Employee e, ProjectLeads leads, int mask, bool software, bool working)
    {
        for (int i = 0; i < leads.Owners.Length; i++) if ((mask & 1 << i) != 0 && leads.Owners[i] == e.Id)
            yield return Loc.TrF(working ? "career.assignment" : "career.waiting", name, LeadAxis(i, software), ProjectLeads.Effective(leads.Owners, e, i, mask, software));
    }

    private void AddCareerDetails(VBoxContainer parent, Employee e)
    {
        var card = WorkspaceUi.Card(parent, rail: WorkspaceUi.Accent);
        var title = WorkspaceUi.Text("", 18); card.AddChild(title);
        var tiles = WorkspaceUi.Stack(); card.AddChild(tiles);
        var next = WorkspaceUi.Text("", 13, WorkspaceUi.Muted); card.AddChild(next);
        card.AddChild(WorkspaceUi.Text(Loc.Tr("founder.spec.game_role"), 14, WorkspaceUi.Accent));
        var pick = new OptionButton { Name = "CareerDirection", FitToLongestItem = false }; StyleBusinessPicker(pick);
        foreach (var skill in Employee.CareerSkills) pick.AddItem(Loc.Tr("career.job." + skill), (int)skill);
        pick.Select((int)(e.CareerTarget ?? e.Profession)); card.AddChild(pick);
        var apply = new Button { Name = "ApplyCareerDirection" }; WorkspaceUi.ButtonStyle(apply, true);
        card.AddChild(apply);
        var duties = WorkspaceUi.Text("", 13, WorkspaceUi.Accent); card.AddChild(duties);
        var training = new Button { Text = Loc.TrF("career.train", ResourceManager.TrainingFee) }; WorkspaceUi.ButtonStyle(training);
        card.AddChild(training);
        card.AddChild(WorkspaceUi.Text(Loc.Tr("training.details"), 13, WorkspaceUi.Muted));
        var record = WorkspaceUi.Card(parent);
        var employment = WorkspaceUi.Text("", 14); record.AddChild(employment);
        string previous = null;
        void Update()
        {
            title.Text = e.Talent.RankLabel + " · " + e.Talent.PrimaryDomainLabel;
            title.TooltipText = Loc.TrF("talent.levels.promotion", e.Talent.PromotionProgress);
            var talent = e.Talent;
            if (e.IsFounder) title.Text += " · " + Loc.TrF("founder.spec.management_val", Founder.Management);
            string stamp = $"{talent.PrimaryDomain}/{talent.SecondaryDomain1}/{talent.SecondaryDomain2}/{talent.FounderSpecializationsChanged}/"
                + string.Join(',', Enum.GetValues<TalentAbility>().Select(talent.Ability));
            if (stamp != previous)
            {
                previous = stamp;
                WorkspaceUi.Clear(tiles);
                if (e.IsFounder && !talent.FounderSpecializationsChanged)
                {
                    foreach (var domain in new[] { talent.SecondaryDomain1, talent.SecondaryDomain2 })
                    {
                        if (domain == TalentDomain.None) continue;
                        var first = domain == talent.SecondaryDomain1 ? talent.PrimaryDomain : talent.SecondaryDomain1;
                        var second = domain == talent.SecondaryDomain2 ? talent.PrimaryDomain : talent.SecondaryDomain2;
                        bool Eligible() => talent.CanChangeFounderSpecializations(domain, first, second)
                            && TalentProgression.Abilities(domain).Any(a => talent.Ability(a).Level >= 20);
                        if (!Eligible()) continue;
                        var promote = WorkspaceUi.ActionButton(TalentProfile.DomainLabel(domain) + " · " + Loc.Tr("founder.spec.switch_primary"), () =>
                        {
                            if (!Eligible() || !_empMgr.ConfirmFounderSpecializations(domain, first, second)) return;
                            Update();
                            RefreshRosterWindows();
                        });
                        promote.TooltipText = Loc.Tr("founder.spec.switch_hint");
                        tiles.AddChild(promote);
                    }
                }
                SkillTiles(tiles, e);
            }
            var roles = new List<string>();
            if (e.IsChiefArchitect) roles.Add(Loc.Tr("development.employee.chief").Trim());
            if (e.IsCaptain) roles.Add(Loc.Tr("development.employee.captain").Trim());
            if (e.IsHardwareEngineer) roles.Add(Loc.Tr("development.employee.hardware").Trim());
            employment.Text = Loc.TrF("career.employment", e.MonthsEmployed, IndustryPayrollCost(e), e.Fatigue, e.Satisfaction, e.ProjectsCompleted, e.HighScoreProjects);
            if (roles.Count > 0) employment.Text += "\n" + string.Join(" · ", roles);
            bool employed = _empMgr.Employees.Contains(e);
            bool tied = e.GetSkillLevel((SkillType)pick.GetSelectedId()) == e.GetHighestLevel();
            pick.Disabled = !employed; apply.Disabled = !employed || (tied ? (SkillType)pick.GetSelectedId() == e.Profession && !e.CareerTarget.HasValue : (SkillType)pick.GetSelectedId() == e.CareerTarget);
            apply.Text = Loc.Tr(tied ? "career.switch" : "career.focus");
            next.Text = Loc.TrF("talent.levels.promotion", e.Talent.PromotionProgress);
            if (e.LastGrowthSkill is {} grown) next.Text += "\n" + Loc.TrF("career.grew", grown.Name(), e.Talent.Ability((TalentAbility)grown).Level, e.JobTitle);
            var lines = WorkAssignments(e).ToArray(); duties.Visible = lines.Length > 0; duties.Text = string.Join("\n", lines);
            int cooldown = employed && e.TrainingLeaveMonths <= 0 ? e.TrainingCooldown(GameMonth) : 0;
            if (e.TrainingReturnDay > 0)
            {
                int due = _calendar.MonthOf(e.TrainingReturnDay);
                training.Text = Loc.TrF("training.due", FormatStudioDate(due, e.TrainingReturnDay - _calendar.Start(due) - 1));
            }
            else if (e.TrainingLeaveMonths > 0)
                training.Text = Loc.TrF("menu.training_in_progress", e.TrainingLeaveMonths);
            else if (cooldown > 0)
                training.Text = Loc.TrF("menu.train_cooldown", cooldown);
            else
                training.Text = Loc.TrF("career.train", ResourceManager.TrainingFee);
            training.Disabled = !employed || e.TrainingLeaveMonths > 0 || cooldown > 0 || _res.Money < ResourceManager.TrainingFee;
        }
        apply.Pressed += () => { if (_empMgr.Employees.Contains(e)) { e.ChooseCareer((SkillType)pick.GetSelectedId()); Update(); RefreshRosterWindows(); } };
        training.Pressed += () => { _res.TrainEmployee(e); Update(); };
        pick.ItemSelected += _ => Update(); Update();
        var timer = new Timer { WaitTime = .5 }; card.AddChild(timer); timer.Timeout += Update; timer.Start();
    }

    internal void OpenGameLeads(GameProject project)
    {
        Team Current() => _teamMgr.Teams.Find(t => t.CurrentProject == project);
        OpenLeadEditor(project.Name, project.ModuleLeads, ProjectLeads.GameAxes(project), false,
            () => _devMgr.Projects.Contains(project) && !project.IsReleased && Current() != null,
            () => Current() is {} team && !team.OnTeamVacation ? team.Members.Where(ProjectLeads.Present).ToArray() : Array.Empty<Employee>(),
            () => ProjectLeads.GameMask(project), project.Blueprint?.Creative == true);
    }

    private void OpenSoftwareLeads(SoftwareProject project) => OpenLeadEditor(project.Name, project.ModuleLeads, 4, true,
        () => project == _software.Current && project.LaunchDay == 0, () => SoftwareLeadRoster().ToArray(), () => SoftwareWorkMask(project));

    internal void OpenLeadEditor(string name, ProjectLeads leads, int axes, bool software, Func<bool> exists, Func<Employee[]> roster, Func<int> activeMask, bool creative = false, Action saved = null)
    {
        var title = Loc.Tr("career.leads");
        var window = MakeWorkspaceWindow(title, new(620, 600), new(340, 270));
        window.Name = "ProjectLeadWindow"; RegisterLesson(window, "project_leads", "career.lesson.leads");
        var scroll = AddScroll(window); scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var body = WorkspaceUi.Stack(); scroll.AddChild(body);
        var banner = WorkspaceUi.Card(body, WorkspaceUi.Ink);
        banner.AddChild(WorkspaceUi.Text(name, 20, Colors.White)); banner.AddChild(WorkspaceUi.Text(StoreStaffText.Tr("career.preview_hint"), 13, DeskMint));
        var actions = WorkspaceUi.Actions(); banner.AddChild(actions);
        var original = (int[])leads.Owners.Clone(); int originalLocks = leads.Locked;
        var draft = (int[])original.Clone(); int locks = originalLocks;
        var note = WorkspaceUi.Text("", 13, WorkspaceUi.Accent);
        note.Hide();
        void Notify(string key) { note.Text = Loc.Tr(key); note.Show(); }
        var picks = new OptionButton[axes]; var stats = new Label[axes]; var pins = new CheckButton[axes];
        var rosterKeys = new string[axes];
        var recommend = WorkspaceUi.ActionButton(Loc.Tr("career.recommend"), () => {
            if (!exists()) return;
            var trial = new ProjectLeads { Owners = draft, Locked = locks };
            draft = trial.Recommend(roster(), activeMask(), software); Notify("career.preview"); Refresh();
        }, true);
        var apply = WorkspaceUi.ActionButton(Loc.Tr("career.apply"), () => {
            if (!exists()) return;
            if (originalLocks != leads.Locked || !original.SequenceEqual(leads.Owners))
            {
                original = (int[])leads.Owners.Clone(); originalLocks = leads.Locked;
                draft = (int[])original.Clone(); locks = originalLocks;
                for (int i = 0; i < axes; i++) pins[i].SetPressedNoSignal((locks & 1 << i) != 0);
                Notify("career.roster_changed"); Refresh(); return;
            }
            var staff = roster(); int mask = activeMask();
            for (int i = 0; i < axes; i++) if ((mask & 1 << i) != 0 && draft[i] != leads.Owners[i] && draft[i] != 0 && !staff.Any(e => e.Id == draft[i]))
            { Notify("career.roster_changed"); Refresh(); return; }
            leads.Owners = (int[])draft.Clone(); leads.Locked = locks; original = (int[])draft.Clone(); originalLocks = locks; Notify("career.saved"); RefreshRosterWindows();
            saved?.Invoke();
        });
        actions.AddChild(recommend); actions.AddChild(apply); body.AddChild(note);
        for (int i = 0; i < axes; i++)
        {
            int axis = i; var card = WorkspaceUi.Card(body);
            var head = new HBoxContainer(); card.AddChild(head);
            var label = WorkspaceUi.Text(LeadAxis(i, software), 16); label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; head.AddChild(label);
            var pin = new CheckButton { Text = StoreStaffText.Tr("career.lock"), ButtonPressed = (locks & 1 << i) != 0 };
            Theme.StyleToggle(pin, DeskInk); head.AddChild(pin); pins[i] = pin;
            pin.Toggled += on => { locks = on ? locks | 1 << axis : locks & ~(1 << axis); Notify("career.preview"); };
            var pick = new OptionButton { Name = "LeadAxis" + i, FitToLongestItem = false }; StyleBusinessPicker(pick); card.AddChild(pick); picks[i] = pick;
            pick.ItemSelected += index => { draft[axis] = pick.GetItemId((int)index); Notify("career.preview"); Refresh(); };
            stats[i] = WorkspaceUi.Text("", 13, WorkspaceUi.Muted); card.AddChild(stats[i]);
        }
        void Refresh()
        {
            if (!exists()) { window.QueueFree(); return; }
            int mask = activeMask(); var available = roster();
            for (int i = 0; i < axes; i++)
            {
                var pick = picks[i]; bool active = (mask & 1 << i) != 0;
                var sorted = available.OrderByDescending(e => ProjectLeads.Raw(e, i, software)).ThenBy(e => e.Id).ToArray();
                string key = string.Join('|', sorted.Select(e => $"{e.Id}/{e.DisplayName}/{ProjectLeads.Raw(e,i,software):F1}")) + "#" + draft[i];
                if (rosterKeys[i] != key && !pick.GetPopup().Visible)
                {
                    pick.Clear(); pick.AddItem(StoreStaffText.Tr("career.team_work"), 0);
                    foreach (var e in sorted) pick.AddItem($"{e.DisplayName}   ·   {ProjectLeads.Raw(e, i, software):0.#}", e.Id);
                    if (draft[i] != 0 && pick.GetItemIndex(draft[i]) < 0)
                    {
                        var former = _empMgr.Employees.Find(e => e.Id == draft[i]);
                        pick.AddItem(Loc.TrF("career.unavailable", former?.DisplayName ?? _empMgr.Departures.FindLast(e => e.Id == draft[i])?.DisplayName ?? "—"), draft[i]); pick.SetItemDisabled(pick.ItemCount - 1, true);
                    }
                    pick.Select(pick.GetItemIndex(draft[i]));
                    pick.TooltipText = pick.Text;
                    rosterKeys[i] = key;
                }
                pick.Disabled = pins[i].Disabled = !active;
                var person = available.FirstOrDefault(e => e.Id == draft[i]); int count = ProjectLeads.Load(draft, draft[i], mask);
                stats[i].Text = !active ? Loc.Tr("career.inactive") : person == null ? StoreStaffText.Tr("career.base") :
                    Loc.TrF("career.effective", ProjectLeads.Raw(person,i,software), ProjectLeads.Share(count)*100, ProjectLeads.Energy(person)*100,
                        ProjectLeads.Effective(draft, person,i,mask,software), ProjectLeads.ExtraFatigue(count));
                if (creative && active && i == 0 && person?.Trait == EmployeeTrait.Genius) stats[i].Text += "\n" + Loc.Tr("creative.genius");
                if (creative && active && i is 3 or 5 && person?.Trait == EmployeeTrait.Social) stats[i].Text += "\n" + Loc.Tr("creative.social");
            }
        }
        Refresh(); var timer = new Timer { WaitTime = .5 }; window.AddChild(timer); timer.Timeout += Refresh; timer.Start();
    }
}
