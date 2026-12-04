using System.Linq;
using Map = Godot.Collections.Dictionary;

public partial class GameManager
{
    internal Map CorporateEmployeeProfile(int id)
    {
        var employee = _empMgr?.Employees.FirstOrDefault(person => person.Id == id);
        if (employee == null) return new();

        var custom = employee.CustomTrait;
        return new()
        {
            ["display_name"] = employee.DisplayName, ["matched_pay_rank"] = employee.MatchedPayRank,
            ["id"] = employee.Id, ["name"] = employee.Name ?? "",
            ["program"] = (employee.GetSkillLevel(SkillType.Program) + 1) / 2, ["art"] = (employee.GetSkillLevel(SkillType.Art) + 1) / 2,
            ["audio"] = (employee.GetSkillLevel(SkillType.Audio) + 1) / 2, ["network"] = (employee.GetSkillLevel(SkillType.Network) + 1) / 2,
            ["ai"] = (employee.GetSkillLevel(SkillType.AI) + 1) / 2, ["projects"] = employee.ProjectsCompleted,
            ["high_scores"] = employee.HighScoreProjects, ["mentorships"] = employee.MentorshipCount,
            ["trait"] = custom == null ? employee.Trait.ToString() : "", ["custom_trait_id"] = custom?.Id ?? "",
            ["trait_name"] = GetEmployeeTraitName(employee), ["trait_efficiency"] = employee.GetTraitEfficiencyMod()
        };
    }
}

public partial class ModBridge
{
    public Map corporate_employee_profile(int id) => _gm?.CorporateEmployeeProfile(id) ?? new();
}
