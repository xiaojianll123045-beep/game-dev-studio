using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameDevManager
{
    // The base save writes Projects, CompletedProjects and Teams in list order, then calls
    // RegisterSaveHandler extensions. These indices belong only to that same save snapshot.
    private sealed record ReviewRow(int Index, string Name, PlaytestDecision Decision, long DevelopmentCost, PlaytestQA QA);
    private sealed record ReviewSave(ReviewRow[] Projects, ReviewRow[] Completed, int[] TeamProjects);

    private void RegisterPlaytestSave()
    {
        // Static callbacks follow the current scene and do not retain a disposed manager.
        ModAPI.RegisterSaveHandler("core.playtest.v1", () => Services.GameDevManager.SavePlaytests(),
            json => Services.GameDevManager.LoadPlaytests(json));
    }

    private string SavePlaytests()
    {
        static ReviewRow[] Rows(List<GameProject> projects) => projects
            .Select((p, i) => new ReviewRow(i, p.Name, p.Playtest, p.DevelopmentCost, p.QAWorksheet))
            .Where(row => row.Decision != null || row.QA != null).ToArray();
        var teamProjects = Services.TeamManager.Teams.Select(t => Projects.IndexOf(t.CurrentProject)).ToArray();
        return JsonSerializer.Serialize(new ReviewSave(Rows(Projects), Rows(CompletedProjects), teamProjects));
    }

    private void LoadPlaytests(string json)
    {
        var save = JsonSerializer.Deserialize<ReviewSave>(json);
        if (save == null) return;
        static void Restore(List<GameProject> projects, ReviewRow[] rows)
        {
            foreach (var row in rows ?? Array.Empty<ReviewRow>())
            {
                if (row == null || row.Index < 0 || row.Index >= projects.Count) continue;
                var p = projects[row.Index];
                if (row.Name != p.Name) continue;
                if (row.Decision is { } d && Enum.IsDefined(d.Choice) && Enum.IsDefined(d.Focus))
                    p.Playtest = d;
                p.DevelopmentCost = row.DevelopmentCost;
                p.QAWorksheet = row.QA;
                if (row.QA?.Scores?.Count > 0) p.QATestReport = FormatQAReport(p);
            }
        }
        Restore(Projects, save.Projects);
        Restore(CompletedProjects, save.Completed);
        var teams = Services.TeamManager.Teams;
        for (int i = 0; i < Math.Min(teams.Count, save.TeamProjects?.Length ?? 0); i++)
        {
            int index = save.TeamProjects[i];
            if (index >= 0 && index < Projects.Count && teams[i].CurrentProject?.Name == Projects[index].Name)
                teams[i].CurrentProject = Projects[index];
        }
    }

    private void RebindLegacyProjectTeams()
    {
        var teams = Services.TeamManager.Teams;
        foreach (var team in teams)
        {
            var copy = team.CurrentProject;
            if (copy == null || Projects.Contains(copy)) continue;
            bool AdvancedFrom(GameProject p) => CanChangeCrew(copy) && CanChangeCrew(p) && copy.MonthsSpent >= p.MonthsSpent &&
                p.DevLog.Count > 0 && copy.DevLog.Count > p.DevLog.Count && copy.DevLog.Take(p.DevLog.Count).SequenceEqual(p.DevLog);
            var candidates = Projects.Where(p => !p.IsReleased && (p.Phase == copy.Phase || AdvancedFrom(p)) && p.Name == copy.Name &&
                p.Genre == copy.Genre && p.Theme == copy.Theme && p.Platform == copy.Platform && p.Scale == copy.Scale &&
                p.PostRelease == copy.PostRelease && !teams.Any(t => t.CurrentProject == p)).ToList();
            // Differentiate same-name productions by their saved project history. Never guess on a tie.
            if (candidates.Count > 1) candidates.RemoveAll(p => !p.DevLog.SequenceEqual(copy.DevLog) && !AdvancedFrom(p));
            if (candidates.Count != 1) continue;
            var project = candidates[0];
            // Saves made again by older builds can contain a stale list entry and a more advanced team copy.
            if ((copy.MonthsSpent > project.MonthsSpent || AdvancedFrom(project)) && project.Playtest == null)
            {
                copy.BaseProject = project.BaseProject;
                Projects[Projects.IndexOf(project)] = copy;
            }
            else team.CurrentProject = project;
        }
    }
}
