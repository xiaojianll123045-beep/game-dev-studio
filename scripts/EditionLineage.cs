using System.Collections.Generic;
using System.Linq;

// A sequel is a new work. Ports, remasters and annual editions are versions of the work they descend from.
internal sealed class EditionLineage
{
    private readonly Dictionary<GameProject, GameProject> _roots = new();

    internal GameProject Root(GameProject project)
    {
        if (project.PostRelease is not (PostReleaseType.Port or PostReleaseType.Remaster or PostReleaseType.GameOfTheYear)) return project;
        if (_roots.TryGetValue(project, out var known)) return known;
        var current = project;
        var path = new HashSet<GameProject>();
        while (current.PostRelease is PostReleaseType.Remaster or PostReleaseType.Port or PostReleaseType.GameOfTheYear && current.BaseProject != null)
        {
            if (_roots.TryGetValue(current, out known)) { current = known; break; }
            if (!path.Add(current)) break;
            current = current.BaseProject;
        }
        foreach (var edition in path) _roots[edition] = current;
        return current;
    }
}

public partial class GameDevManager
{
    internal IEnumerable<GameProject> RemasteredOriginals(bool releasedOnly)
    {
        var lineage = new EditionLineage();
        return Projects.Concat(CompletedProjects)
            .Where(p => p.PostRelease == PostReleaseType.Remaster && (!releasedOnly || p.IsReleased))
            .Select(lineage.Root).Where(AchievementManager.IsReleasedTitle).Distinct();
    }

    private static string RemasterRestriction(GameProject source, GameDevManager dev)
    {
        if (source.PostRelease is not (PostReleaseType.None or PostReleaseType.Sequel))
            return Loc.Tr("development.post.original_only");
        if (dev != null && dev.RemasteredOriginals(releasedOnly: false).Contains(source))
            return Loc.Tr("development.post.already_remastered");
        return source.ReleaseReviewScore >= 70 ? null : Loc.TrF("development.post.need_70", source.ReleaseReviewScore);
    }
}
