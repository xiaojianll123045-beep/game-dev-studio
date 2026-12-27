using System.Collections.Generic;
using System.Linq;

public partial class StoryEvents
{
    private static string PaidStoryChoice(string label, params string[] effects) =>
        label + " · " + string.Join(" · ", effects);

    private static string ReleaseDeclineLabel(string label) =>
        Loc.TrF("story.choice.decline_release", label, StoryEventBalance.Config.ReleaseResponse.DeclinedCasualFans);

    private void DeclineReleaseOpportunity(GameProject project)
    {
        DeclineStoryOpportunity(_empMgr.Employees.Where(person => person.IsFounder));
        project.DevLog.Add(ReleaseDeclineLabel(Loc.Tr("popup.fan_ignore")));
    }

    private static void DeclineStoryOpportunity(IEnumerable<Employee> staff)
    {
        ApplyStoryWorkload(staff, false);
        Services.FanManager?.ChangeFans(casual: -StoryEventBalance.Config.ReleaseResponse.DeclinedCasualFans);
    }
}
