using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class StudioCommands
{
    static partial void RegisterProjects(Registry registry)
    {
        registry.Add("projects", "[company]", ListCommandProjects, [TargetParameter("company").Optional()],
            canExecuteAs: true, description: "List unreleased games and their current production status for a company.");
        registry.Add("project delay", "<project-id> <months>", context => DelayCommandProject(context, true),
            [Param.Text("project-id", CompleteCommandProjectIds), Param.Integer("months", 1, 6)],
            canExecuteAs: true, mutates: true, validate: context => DelayCommandProject(context, false),
            description: "Postpone the release of an eligible game by 1 to 6 months.");
    }

    private static IEnumerable<string> CompleteCommandProjectIds(CommandContext context) =>
        context.Game?.ReadCommandGameProjects(context.TargetId ?? 0)?.Select(project => project.Id)
            .Where(id => !string.IsNullOrEmpty(id)) ?? Enumerable.Empty<string>();

    private static CommandResult CommandProjectsFailure(string code, string fallback, int offset) =>
        CommandResult.Fail(code, Text("cheat.projects." + code, fallback), offset);

    private static CommandResult ListCommandProjects(CommandContext context)
    {
        int owner = context.TargetId ?? 0;
        if (context.Count > 0)
        {
            var target = ResolveSingleTarget(context, 0, out owner);
            if (!target.Success) return target;
        }

        var projects = context.Game?.ReadCommandGameProjects(owner);
        if (projects == null)
            return CommandProjectsFailure("project_company_unavailable", "Game projects are unavailable for this company.", context.ArgOffset(0));

        var lines = new List<string> { Format("cheat.projects.header", "Unreleased games: {0} (#{1})",
            TargetDisplayName(context.Game, owner), owner) };
        foreach (var project in projects)
        {
            string status = project.Phase is DevPhase phase ? phase.Name() : project.RemainingMonths == 0
                ? Text("cheat.projects.awaiting_release", "Awaiting release") : Loc.Tr("phase.Developing");
            string id = project.Id ?? Text("cheat.projects.no_id", "ID unavailable");
            string line = Format("cheat.projects.row", "[{0}] {1} — {2}", id, project.Name, status);
            if (project.Progress is double progress)
                line += " · " + Format("cheat.projects.progress", "Progress {0:P0}", progress);
            if (project.RemainingMonths is int remaining && remaining > 0)
                line += " · " + Format("cheat.projects.remaining", "Est. {0} months of work left", remaining);
            if (project.ReleaseNotBefore > context.Game.GameMonth)
                line += " · " + Format("cheat.projects.release_floor", "Earliest release {0}", CommandProjectMonth(context.Game, project.ReleaseNotBefore));
            lines.Add(line);
        }
        if (projects.Length == 0) lines.Add(Text("cheat.projects.empty", "No unreleased games."));
        return CommandResult.Ok(lines.ToArray());
    }

    private static string CommandProjectMonth(GameManager game, int month) =>
        $"{game.CalendarYearAt(month):D4}-{month % 12 + 1:D2}";

    private static CommandResult DelayCommandProject(CommandContext context, bool apply)
    {
        var game = context.Game;
        string block = game.TryDelayCommandGame(context.TargetId ?? 0, context.Arg(0),
            (int)context.Value<long>(1), apply, out string name, out int earliest);
        return block switch
        {
            "project_company_unavailable" => CommandProjectsFailure(block, "Game projects are unavailable for this company.", context.ArgOffset(0)),
            "project_not_found" => CommandProjectsFailure(block, "No unreleased game with that ID belongs to this company.", context.ArgOffset(0)),
            "project_obligation" => CommandProjectsFailure(block, "An existing commitment prevents this release from being postponed.", context.ArgOffset(0)),
            "project_delay_unavailable" => CommandProjectsFailure(block, "This game cannot be postponed at its current stage.", context.ArgOffset(0)),
            _ => apply ? CommandResult.Ok(Format("cheat.projects.delayed", "{0} postponed. Earliest release: {1}.",
                name, CommandProjectMonth(game, earliest))) : CommandResult.Ok()
        };
    }
}

public partial class GameManager
{
    internal sealed record CommandGameProject(string Id, string Name, DevPhase? Phase, double? Progress,
        int? RemainingMonths, int ReleaseNotBefore);

    private static bool CommandPlayerGameInProduction(GameProject project) => !project.IsReleased &&
        project.Phase != DevPhase.Released && project.PostRelease != PostReleaseType.ConsoleHardware;

    internal CommandGameProject[] ReadCommandGameProjects(int owner)
    {
        if (!TryGetCheatTarget(owner, out var studio)) return null;
        if (studio == null)
            return _devMgr.Projects.Where(CommandPlayerGameInProduction).Select(game =>
                new CommandGameProject(game.ExistingDesktopId, game.Name, game.Phase, game.DevProgress,
                    null, game.Playtest?.ReleaseFromMonth ?? 0)).ToArray();

        return _competitor.UpcomingReleases.Where(row => row.studio == studio).Select(row =>
        {
            var production = row.game.Production;
            double? progress = row.monthsUntil <= 0 ? 1d : production is { RequiredWork: > 0 }
                ? Math.Clamp(production.FinishedWork / production.RequiredWork, 0d, 1d) : null;
            return new CommandGameProject(CompetitorAI.GetRivalWorkId(studio, row.game), row.game.Name, null,
                progress, row.monthsUntil, row.game.CommandReleaseNotBefore);
        }).ToArray();
    }

    internal string TryDelayCommandGame(int owner, string id, int months, bool apply, out string name, out int earliest)
    {
        name = null;
        earliest = 0;
        if (!TryGetCheatTarget(owner, out var studio) || (studio != null && !CanCommandControl(owner)))
            return "project_company_unavailable";
        if (string.IsNullOrEmpty(id)) return "project_not_found";
        if (months is < 1 or > 6) return "project_delay_unavailable";

        if (studio == null)
        {
            const int qualityReason = 0; // Same reason as the first option in the native release-delay dialog.
            var project = _devMgr.Projects.FirstOrDefault(game => CommandPlayerGameInProduction(game) &&
                StringComparer.Ordinal.Equals(game.ExistingDesktopId, id));
            if (project == null) return "project_not_found";
            if (project.Preorder is { Outstanding: > 0 } &&
                (GamePreorderDue(project) is not int due || (long)GameMonth + months > due))
                return "project_obligation";
            var preview = _devMgr.PreviewReleaseDelay(project, months, qualityReason);
            if (preview.BlockedReason != null || (apply && !_devMgr.DelayRelease(project, months, qualityReason)))
                return "project_delay_unavailable";
            name = project.Name;
            earliest = preview.ReleaseMonth;
            return null;
        }

        var queue = _competitor.UpcomingReleases;
        int index = queue.FindIndex(row => row.studio == studio && row.game.WorkSerial > 0 &&
            StringComparer.Ordinal.Equals(CompetitorAI.GetRivalWorkId(studio, row.game), id));
        if (index < 0) return "project_not_found";
        var entry = queue[index];
        if (entry.game.Distribution is { F05Launch: not null } or { Exclusive: true } ||
            F05HasPaidSigning(studio, entry.game) || LegacyProductionContracts.Contains(id) ||
            _devMgr.F17PortfolioTitle(studio.Name, entry.game.WorkSerial) != null ||
            F17HoldRightsForFirstLook(studio.Name, entry.game.WorkSerial) ||
            B10HasAcquiredGameFunding(studio, entry.game.WorkSerial)) return "project_obligation";

        long priorSchedule = Math.Max((long)GameMonth + entry.monthsUntil,
            Math.Max(entry.game.ReleaseMonth, entry.game.CommandReleaseNotBefore));
        if (priorSchedule + months > int.MaxValue) return "project_delay_unavailable";
        name = entry.game.Name;
        earliest = (int)priorSchedule + months;
        if (apply)
        {
            entry.game.CommandReleaseNotBefore = earliest;
            entry.game.ReleaseMonth = earliest;
            if (entry.game.F04Launch is { } announcement)
                entry.game.F04Launch = announcement with { ReleaseMonth = earliest };
            queue[index] = entry;
        }
        return null;
    }
}
