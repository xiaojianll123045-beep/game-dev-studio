using System;
using System.Collections.Generic;
using System.Linq;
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

    private static IEnumerable<(string Heading, TalentAbility[] Skills)> EmployeeSkillGroups(Employee employee)
    {
        var talent = employee.Talent;
        var ordered = new[] { talent.PrimaryDomain, talent.SecondaryDomain1, talent.SecondaryDomain2 }
            .Concat(Enum.GetValues<TalentDomain>()).Where(d => d != TalentDomain.None).Distinct();
        var seen = new HashSet<TalentAbility>();
        foreach (var domain in ordered)
        {
            string key = domain == talent.PrimaryDomain ? (employee.IsFounder ? "founder.spec.primary" : "encyclopedia.primary_skill")
                : talent.HasDomain(domain) ? "encyclopedia.secondary_skill" : "panel.col_skills";
            var skills = TalentProgression.Abilities(domain).Where(seen.Add).ToArray();
            yield return (Loc.Tr(key) + " · " + TalentProfile.DomainLabel(domain), skills);
        }
    }

    internal static string EmployeeTalentSummary(Employee employee)
    {
        var lines = new List<string> { $"[{employee.Talent.RankLabel}] {employee.DisplayName}", Loc.TrF("emp.talent_fmt", GetEmployeeTraitName(employee)) };
        if (employee.PlanningLevel > 0) lines.Add(Loc.TrF("stage_plan.specialist", employee.PlanningLevel));
        lines.Add(Loc.TrF("talent.levels.specialties", employee.Talent.SpecialtiesLabel));
        lines.Add(Loc.TrF("talent.levels.promotion", employee.Talent.PromotionProgress));
        foreach (var (heading, skills) in EmployeeSkillGroups(employee))
        {
            var details = skills.Where(a => employee.Talent.Ability(a) is { Level: > 0 } or { Experience: > 0 })
                .Select(employee.Talent.AbilityDetails);
            lines.Add(heading + " · " + string.Join(" · ", details.DefaultIfEmpty(Loc.Tr("founder.spec.none"))));
        }
        lines.AddRange(EmployeeTalentEffects(employee));
        return string.Join("\n", lines);
    }

    private bool AddEmployeePortrait(Control parent, Employee employee, float size)
    {
        int index = _empMgr.Employees.IndexOf(employee);
        if (EmployeePortraitMods.Texture(employee, index) is not { } texture) return false;
        parent.AddChild(new TextureRect { Name = "EmployeePortrait", Texture = texture,
            CustomMinimumSize = new(size, size), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            TooltipText = EmployeePortraitMods.Caption(employee, index), MouseFilter = Control.MouseFilterEnum.Pass });
        return true;
    }

    private void AddEmployeeIdentity(HBoxContainer row, Employee employee, string role, float width)
    {
        // Keep the talent on its own line so a long name can never push it out of view.
        if (AddEmployeePortrait(row, employee, 42 * UIScale))
            width -= 42 * UIScale + row.GetThemeConstant("separation");
        var identity = new VBoxContainer { CustomMinimumSize = new(width, 32 * UIScale), MouseFilter = Control.MouseFilterEnum.Ignore };
        identity.AddThemeConstantOverride("separation", 1);
        row.GetParent<PanelContainer>().TooltipText = EmployeeTalentSummary(employee) + "\n" + CareerAgeLine(employee, GameMonth);
        row.AddChild(identity);

        string name = $"[{employee.Talent.RankLabel}] {employee.DisplayName}";
        if (!string.IsNullOrWhiteSpace(role)) name = $"{role} {name}";
        AddLine("EmployeeName", name, 12, DeskInk);
        AddLine("EmployeeJob", employee.JobTitle, 12, DeskTeal);
        AddLine("EmployeeSpecialty", employee.Talent.PrimaryDomainLabel, 11, DeskTeal);
        if (employee.IsFounder)
            AddLine("FounderManagement", Loc.TrF("founder.spec.management_val", Founder.Management), 11, DeskTeal);
        AddLine("EmployeeAge", CareerAgeLine(employee, GameMonth), 11, DeskMuted);
        if (employee.PlanningLevel > 0)
            AddLine("EmployeePlanner", Loc.TrF(_teamMgr.TeamOf(employee)?.Planner == employee ? "stage_plan.lead_level" : "stage_plan.specialist", employee.PlanningLevel), 11, DeskTeal);
        AddLine("EmployeeTalent", GetEmployeeTraitName(employee), 11, employee.CustomTrait == null && employee.Trait == EmployeeTrait.None ? DeskMuted : DeskTeal);

        void AddLine(string nodeName, string text, int fontSize, Color color)
        {
            var label = new Label { Name = nodeName, Text = text, MouseFilter = Control.MouseFilterEnum.Ignore,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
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
                    string date = Loc.TrF("date.year_month_fmt", CalendarYearAt(record.Month), record.Month % 12 + 1);
                    var card = WorkspaceUi.Card(rows);
                    card.AddChild(WorkspaceUi.Text(record.DisplayName + " · " + Loc.Tr("interface.team." + record.Reason), 16));
                    card.AddChild(WorkspaceUi.Text(date + " · " + FormerTeamLabel(record), 13, WorkspaceUi.Muted));
                }
            }));
    }

    private static string FormerTeamLabel(EmployeeDeparture record) => Loc.TrF("interface.team.former",
        record.TeamName ?? Loc.Tr("interface.team.unassigned"));

    private void TrackEmployeeAffiliation(Panel panel, Employee employee, Action<string, int> show)
    {
        var history = _empMgr.Departures;
        TrackRoster(panel, () => HashCode.Combine(employee.TeamName, employee.IsCaptain, employee.Talent.Rank, employee.Talent.PrimaryDomain, _empMgr.Departures, history.Count, employee.BirthMonth, GameMonth), () => {
            // This window holds an employee instance from the slot in which it was opened.
            if (_empMgr.Departures != history) { panel.QueueFree(); return; }
            if (_empMgr.Employees.Contains(employee)) { show(Loc.TrF("development.employee.team", employee.TeamLabel), GameMonth); return; }
            var former = history.FindLast(record => record.Id == employee.Id);
            if (former == null) { panel.QueueFree(); return; }
            show(Loc.Tr("interface.team." + former.Reason) + " · " + FormerTeamLabel(former), former.Month);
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

        AddEmployeePortrait(content, employee, 96 * UIScale);
        var nameLabel = AddLine("EmployeeName", $"[{employee.Talent.RankLabel}] {employee.DisplayName}", 22, DeskInk);
        var ageLabel = AddLine("EmployeeAge", CareerAgeLine(employee, GameMonth), 14, DeskMuted);
        AddLine("EmployeeTalent", Loc.TrF("emp.talent_fmt", employee.CustomTrait == null && employee.Trait == EmployeeTrait.None
            ? StoreStaffText.Tr("trait.none") : GetEmployeeTraitName(employee)), 16, DeskTeal);
        var specialty = AddLine("EmployeeSpecialty", employee.Talent.SpecialtiesLabel, 14, DeskTeal);
        AddCareerDetails(content, employee);
        var loyalty = AddLine("EmployeeLoyalty", "", 14, DeskSlate);
        var ambition = AddLine("EmployeeAmbition", "", 14, DeskSlate);
        void RefreshDisposition()
        {
            loyalty.Text = employee.DispositionText(true);
            ambition.Text = employee.DispositionText(false);
        }
        RefreshDisposition();
        var affiliation = WorkspaceUi.Text("", 14, DeskSlate);
        content.AddChild(affiliation);
        TrackEmployeeAffiliation(panel, employee, (text, ageMonth) => {
            affiliation.Text = text;
            ageLabel.Text = CareerAgeLine(employee, ageMonth);
            RefreshDisposition();
            nameLabel.Text = $"[{employee.Talent.RankLabel}] {employee.DisplayName}";
            specialty.Text = employee.Talent.SpecialtiesLabel;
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
