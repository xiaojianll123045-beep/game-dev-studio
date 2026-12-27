using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record ManualTopic(string Id, string Title, string Purpose, string[] Steps, string Note, string ActionLabel, Action Open)
{
    internal bool Matches(string query) => Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Purpose.Contains(query, StringComparison.OrdinalIgnoreCase) || Note.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Steps.Any(step => step.Contains(query, StringComparison.OrdinalIgnoreCase));
}

public partial class GameManager
{
    private Button ManualLink(string topic) => WorkspaceUi.ActionButton(Loc.Tr("manual.link"), () => _uiSysEx.ShowPlayerManual(topic));

    internal IEnumerable<ManualTopic> PlayerManualTopics()
    {
        ManualTopic Topic(string id, string destination, Action open)
        {
            string key = "manual." + id + ".";
            string[] steps = id == "first_game" ? TutorialProjectSteps : Loc.Tr(key + "steps").Split('\n');
            return new(id, Loc.Tr(key + "title"), Loc.Tr(key + "purpose"), steps,
                Loc.Tr(key + "note"), Loc.TrF("manual.open", Loc.Tr(destination)), open);
        }
        yield return Topic("staff", "desk.nav_employees", ShowAllEmployeesPanel);
        yield return Topic("recruit", "desk.nav_employees", ShowAllEmployeesPanel);
        yield return Topic("training", "desk.nav_employees", ShowAllEmployeesPanel);
        yield return Topic("teams", "panel.team_manage", ShowTeamPanel);
        yield return Topic("fatigue", "panel.team_manage", ShowTeamPanel);
        yield return Topic("retirement", "desk.nav_employees", ShowAllEmployeesPanel);
        yield return Topic("talents", "legacy.title", ShowTalentTree);
        yield return Topic("rebirth", "legacy.title", ShowTalentTree);
        yield return Topic("first_game", "workui.dev.title", ShowDevCenterPanel);
        yield return Topic("production", "ui.project", ShowProjectPanel);
        yield return Topic("release", "ui.project", ShowProjectPanel);
        yield return Topic("promotion", "ui.project", ShowProjectPanel);
        yield return Topic("research", "workui.dev.title", ShowDevCenterPanel);
        yield return Topic("debt", "debt.desk_title", ShowDebtDesk);
        yield return Topic("office", "desk.nav_room", ShowRoomPanel);
        yield return Topic("rivals", "desk.nav_attack", () => ShowAttackPanel());
        yield return Topic("earnings", "tut.money_map.title", OpenTutorialEarningsMap);

        // Use the same routes, unlock checks and wording as the in-game earnings guide.
        foreach (var route in TutorialMoneyRoutes())
        {
            string key = MoneyGuide + route.Id + ".";
            yield return new("money_" + route.Id, Loc.Tr(key + "title"), Loc.Tr(key + "cash"),
                Loc.Tr(key + "flow").Split(" → "), Loc.Tr(key + "risk"),
                Loc.Tr(route.Open == null ? MoneyGuide + "inactive" : key + "open"), route.Open);
        }
    }
}
