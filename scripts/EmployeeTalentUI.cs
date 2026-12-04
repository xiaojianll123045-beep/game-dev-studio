using System;
using System.Collections.Generic;
using Godot;

public partial class GameManager
{
    private static string TraitKey(EmployeeTrait trait) => trait switch
    {
        EmployeeTrait.Workaholic => "trait.workaholic",
        EmployeeTrait.Social => "trait.social",
        EmployeeTrait.Sensitive => "trait.sensitive",
        EmployeeTrait.Genius => "trait.genius",
        EmployeeTrait.Mentor => "trait.mentor",
        EmployeeTrait.LoneWolf => "trait.lone_wolf",
        EmployeeTrait.Perfectionist => "trait.perfectionist",
        EmployeeTrait.Chill => "trait.chill",
        EmployeeTrait.Ambitious => "trait.ambitious",
        EmployeeTrait.Nostalgic => "trait.nostalgic",
        EmployeeTrait.TechClean => "trait.tech_clean",
        EmployeeTrait.Lucky => "trait.lucky",
        _ => "trait.none"
    };

    internal static string GetTraitName(EmployeeTrait trait) => Loc.Tr(TraitKey(trait));

    internal static string GetEmployeeTraitName(Employee employee) => employee.CustomTrait?.DisplayName ?? GetTraitName(employee.Trait);

    private static IEnumerable<string> EmployeeTalentEffects(Employee employee)
    {
        string trait = TraitKey(employee.Trait);
        var custom = employee.CustomTrait;
        if (custom == null && trait == "trait.none") yield break;

        float efficiency = employee.GetTraitEfficiencyMod();
        float fatigue = employee.GetTraitFatigueMod();
        float satisfaction = employee.GetTraitSatisfactionDecay();
        if (!Mathf.IsEqualApprox(efficiency, 1f)) yield return Loc.TrF("emp.talent_efficiency", efficiency);
        if (!Mathf.IsEqualApprox(fatigue, 1f)) yield return Loc.TrF("emp.talent_fatigue", fatigue);
        if (!Mathf.IsEqualApprox(satisfaction, 1f)) yield return Loc.TrF("emp.talent_satisfaction", satisfaction);
        if (custom == null) yield return Loc.Tr(trait + ".event");
        else if (custom.Description.Length != 0) yield return custom.Description;
    }

    internal static string EmployeeTalentSummary(Employee employee)
    {
        var lines = new List<string> { TalentRosterName(employee, false), Loc.TrF("emp.talent_fmt", GetEmployeeTraitName(employee)) };
        if (employee.PlanningLevel > 0) lines.Add(Loc.TrF("stage_plan.specialist", employee.PlanningLevel));
        if (employee.MatchedPayRank > 0) lines.Add(Employee.MatchedPayLabel(employee.MatchedPayRank));
        lines.AddRange(EmployeeTalentEffects(employee));
        return string.Join("\n", lines);
    }

    private void AddEmployeeIdentity(HBoxContainer row, Employee employee, string role, float width)
    {
        // Keep the talent on its own line so a long name can never push it out of view.
        var identity = new VBoxContainer { CustomMinimumSize = new(width, 32 * UIScale), MouseFilter = Control.MouseFilterEnum.Ignore };
        identity.AddThemeConstantOverride("separation", 1);
        row.GetParent<PanelContainer>().TooltipText = EmployeeTalentSummary(employee) + "\n" + CareerAgeLine(employee, GameMonth);
        row.AddChild(identity);

        string name = TalentRosterName(employee, false);
        if (!string.IsNullOrWhiteSpace(role)) name = $"{role} {name}";
        AddLine("EmployeeName", name, 12, DeskInk);
        AddLine("EmployeeJob", employee.JobTitle, 12, DeskTeal);
        if (employee.MatchedPayRank > 0) AddLine("EmployeePayBand", Employee.MatchedPayLabel(employee.MatchedPayRank), 11, DeskTeal);
        AddLine("EmployeeAge", CareerAgeLine(employee, GameMonth), 11, DeskMuted);
        if (employee.PlanningLevel > 0)
            AddLine("EmployeePlanner", Loc.TrF(_teamMgr.TeamOf(employee)?.Planner == employee ? "stage_plan.lead_level" : "stage_plan.specialist", employee.PlanningLevel), 11, DeskTeal);
        AddLine("EmployeeTalent", GetEmployeeTraitName(employee), 11, employee.CustomTrait == null && employee.Trait == EmployeeTrait.None ? DeskMuted : DeskTeal);

        void AddLine(string nodeName, string text, int fontSize, Color color)
        {
            var label = new Label { Name = nodeName, Text = text, MouseFilter = Control.MouseFilterEnum.Ignore,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
            if (nodeName == "EmployeePayBand") label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            Theme.ApplyLabel(label, fontSize, color);
            identity.AddChild(label);
        }
    }

    private static string CareerAgeLine(Employee employee, int month)
    {
        int age = employee.AgeYears(month);
        int months = employee.MonthsBeforeRetirement(month);
        return months is > 0 and <= 12 ? Loc.TrF("career.age_soon", age, months) : Loc.TrF("career.age", age);
    }

    internal void ShowDepartureHistory()
    {
        var panel = MakeWorkspaceWindow(Loc.Tr("interface.team.departures"), new(660, 430), new(345, 230));
        RegisterLesson(panel, "departures", "manual.retirement");
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var rows = new VBoxContainer { Name = "DepartureRows", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(rows);
        TrackRoster(panel, () => HashCode.Combine(_empMgr.Departures, _empMgr.Departures.Count), () =>
            ReplaceRosterRows(rows, scroll, () => {
                if (_empMgr.Departures.Count == 0) rows.AddChild(WorkspaceUi.Text(Loc.Tr("interface.team.no_departures")));
                for (int i = _empMgr.Departures.Count - 1; i >= 0; i--)
                {
                    var record = _empMgr.Departures[i];
                    string date = Loc.TrF("date.year_month_fmt", record.Month / 12 + 1, record.Month % 12 + 1);
                    var card = WorkspaceUi.Card(rows);
                    card.AddChild(WorkspaceUi.Text(record.DisplayName + " · " + Loc.Tr("interface.team." + record.Reason), 16));
                    card.AddChild(WorkspaceUi.Text(date + " · " + FormerTeamLabel(record), 13, WorkspaceUi.Muted));
                }
            }));
    }

    private static string FormerTeamLabel(EmployeeDeparture record) => Loc.TrF("interface.team.former",
        record.TeamName ?? Loc.Tr("interface.team.unassigned"));

    internal void TrackEmployeeAffiliation(Panel panel, Employee employee, Action<string, bool> show)
    {
        var history = _empMgr.Departures;
        TrackRoster(panel, () => HashCode.Combine(employee.TeamName, employee.IsCaptain, employee.CurrentTalentRank, employee.MatchedPayRank, _empMgr.Departures, history.Count), () => {
            // This window holds an employee instance from the slot in which it was opened.
            if (_empMgr.Departures != history) { panel.QueueFree(); return; }
            if (_empMgr.Employees.Contains(employee)) { show(Loc.TrF("development.employee.team", employee.TeamLabel), true); return; }
            var former = history.FindLast(record => record.Id == employee.Id);
            if (former == null) { panel.QueueFree(); return; }
            show(Loc.Tr("interface.team." + former.Reason) + " · " + FormerTeamLabel(former), false);
        });
    }

    internal void ShowEmployeeTalent(Employee employee)
    {
        var panel = MakeWorkspaceWindow(Loc.Tr("career.detail"), new(580, 590), new(330, 220));
        RegisterLesson(panel, "employee_talent", "career.lesson.staff");
        panel.Name = "EmployeeTalentWindow";
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var content = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(content);

        var nameLabel = AddLine("EmployeeName", TalentRosterName(employee, false), 22, DeskInk);
        AddLine("EmployeeAge", CareerAgeLine(employee, GameMonth), 14, DeskMuted);
        AddLine("EmployeeTalent", Loc.TrF("emp.talent_fmt", GetEmployeeTraitName(employee)), 16, DeskTeal);
        var badge = employee.MatchedPayRank > 0 ? AddPayBadge(content, Employee.MatchedPayLabel(employee.MatchedPayRank), false) : null;
        AddCareerDetails(content, employee);
        var affiliation = WorkspaceUi.Text("", 14, DeskSlate);
        content.AddChild(affiliation);
        TrackEmployeeAffiliation(panel, employee, (text, _) => {
            affiliation.Text = text;
            nameLabel.Text = TalentRosterName(employee, false);
            if (badge != null) badge.Text = Employee.MatchedPayLabel(employee.MatchedPayRank);
        });
        foreach (string effect in EmployeeTalentEffects(employee))
            AddLine("TalentEffect", effect, 14, DeskSlate);

        Label AddLine(string name, string text, int fontSize, Color color)
        {
            var label = new Label { Name = name, Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            Theme.ApplyLabel(label, fontSize, color);
            content.AddChild(label);
            return label;
        }
    }
}
