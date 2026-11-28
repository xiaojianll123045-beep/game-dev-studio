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
        var lines = new List<string> { TalentRosterName(employee), Loc.TrF("emp.talent_fmt", GetEmployeeTraitName(employee)) };
        lines.AddRange(EmployeeTalentEffects(employee));
        return string.Join("\n", lines);
    }

    private void AddEmployeeIdentity(HBoxContainer row, Employee employee, string role, float width)
    {
        // Keep the talent on its own line so a long name can never push it out of view.
        var identity = new VBoxContainer { CustomMinimumSize = new(width, 32 * UIScale), MouseFilter = Control.MouseFilterEnum.Ignore };
        identity.AddThemeConstantOverride("separation", 1);
        row.GetParent<PanelContainer>().TooltipText = EmployeeTalentSummary(employee);
        row.AddChild(identity);

        string name = TalentRosterName(employee);
        if (!string.IsNullOrWhiteSpace(role)) name = $"{role} {name}";
        AddLine("EmployeeName", name, 12, DeskInk);
        AddLine("EmployeeTalent", GetEmployeeTraitName(employee), 11, employee.CustomTrait == null && employee.Trait == EmployeeTrait.None ? DeskMuted : DeskTeal);

        void AddLine(string nodeName, string text, int fontSize, Color color)
        {
            var label = new Label { Name = nodeName, Text = text, MouseFilter = Control.MouseFilterEnum.Ignore,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
            Theme.ApplyLabel(label, fontSize, color);
            identity.AddChild(label);
        }
    }

    private void ShowEmployeeTalent(Employee employee)
    {
        var panel = MakeWorkspaceWindow(Loc.Tr("emp.talent_title"), new(460, 295), new(300, 190));
        panel.Name = "EmployeeTalentWindow";
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var content = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(content);

        AddLine("EmployeeName", TalentRosterName(employee), 22, DeskInk);
        AddLine("EmployeeTalent", Loc.TrF("emp.talent_fmt", GetEmployeeTraitName(employee)), 16, DeskTeal);
        foreach (string effect in EmployeeTalentEffects(employee))
            AddLine("TalentEffect", effect, 14, DeskSlate);

        void AddLine(string name, string text, int fontSize, Color color)
        {
            var label = new Label { Name = name, Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            Theme.ApplyLabel(label, fontSize, color);
            content.AddChild(label);
        }
    }
}
