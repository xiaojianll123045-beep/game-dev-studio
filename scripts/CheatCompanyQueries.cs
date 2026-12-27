using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal sealed record CheatCompanyRow(int Id, string Name, string Region, string Status);

public partial class GameManager
{
    private bool CheatOriginalAvailable => Founder is { HasCreated: true } && !_gameOver && !AcquisitionCareerStopped &&
        (!HasIndustryCampaign || (Industry.F22PlayerLiquidation == null && GetCompanyFinance().Phase != CompanyFinancePhase.Liquidation));

    private bool CheatRivalsVisible => !GlobalSettings.MultiplayerCareerSaves && HasIndustryCampaign && _competitor != null;

    private int CheatRegisteredId(AIStudio studio)
    {
        if (string.IsNullOrWhiteSpace(studio?.Name)) return -1;
        // Match the register against this career, independently of the replay thread attachment.
        string key = ReplayStreams?.StudioKeys.GetValueOrDefault(studio.Name) ?? studio.Name;
        return Industry.CompanyRegister.Find(key);
    }

    private bool CheatRivalAvailable(AIStudio studio, int id) =>
        studio is { IsOperating: true } && !CourtFrozen(id) &&
        Court.Companies.GetValueOrDefault(id)?.Stage != CompetitorCourtStage.Archived &&
        GetCompanyFinance(id).Phase != CompanyFinancePhase.Liquidation;

    // Validate the ID against the current career immediately before executing an operation.
    // A successful #0 points to the original player model, represented here by a null AIStudio.
    internal bool TryGetCheatTarget(int id, out AIStudio studio)
    {
        studio = null;
        if (id == 0) return CheatOriginalAvailable;
        if (!CheatRivalsVisible || id < 1 || id > Industry.CompanyRegister.Companies.Count ||
            Population.Archive.Exists(row => row.Id == id) || Population.LegacyHistory.Values.Any(row => row.Id == id) ||
            Population.Dormant.Exists(row => row.Id == id)) return false;

        AIStudio match = null;
        foreach (var candidate in _competitor.Studios)
        {
            if (CheatRegisteredId(candidate) != id) continue;
            if (match != null) return false;
            match = candidate;
        }
        if (!CheatRivalAvailable(match, id)) return false;
        studio = match;
        return true;
    }

    private CheatCompanyRow CheatRow(int id, AIStudio studio)
    {
        string name = id == 0 ? Founder.CompanyName : studio.Name;
        string region = id == 0 ? HomeRegion : StudioOfficeRegion(studio);
        bool restructuring = (id != 0 && PopulationById(id)?.InRestructuring == true) ||
            (HasIndustryCampaign && GetCompanyFinance(id).Phase == CompanyFinancePhase.Restructuring);
        return new(id, name, region, restructuring ? "restructuring" : "active");
    }

    internal CheatCompanyRow ReadCheatCompanyRow(int id) => TryGetCheatTarget(id, out var studio) ? CheatRow(id, studio) : null;

    // Enumerated on a query/completion event only. A fresh snapshot also covers roster changes
    // within one month, including takeovers, renames, and save loads with a same-sized roster.
    internal IReadOnlyList<CheatCompanyRow> CheatCompanyRows()
    {
        var rows = new List<CheatCompanyRow>();
        if (CheatOriginalAvailable) rows.Add(CheatRow(0, null));
        if (!CheatRivalsVisible) return rows;

        var unavailable = new HashSet<int>(Population.Archive.Select(row => row.Id));
        unavailable.UnionWith(Population.LegacyHistory.Values.Select(row => row.Id));
        unavailable.UnionWith(Population.Dormant.Select(row => row.Id));
        var rivals = new Dictionary<int, AIStudio>();
        foreach (var studio in _competitor.Studios)
        {
            int id = CheatRegisteredId(studio);
            if (id > 0 && !unavailable.Contains(id) && !rivals.TryAdd(id, studio)) unavailable.Add(id);
        }
        foreach (var (id, studio) in rivals.OrderBy(pair => pair.Key))
            if (!unavailable.Contains(id) && CheatRivalAvailable(studio, id)) rows.Add(CheatRow(id, studio));
        return rows;
    }
}

internal static partial class StudioCommands
{
    static partial void RegisterTarget(Registry registry)
    {
        registry.Add("company list", "[selector] [page] [page-size]", CompanyList,
            [TargetParameter("selector", allowMany: true).Optional(), Param.Integer("page", 1, int.MaxValue).Optional(),
             Param.Integer("page-size", 1, 50).Optional()]);
        registry.Add("company info", "[target]", CompanyInfo,
            [TargetParameter("target").Optional()], canExecuteAs: true);
    }

    private static CommandResult CompanyList(CommandContext context)
    {
        var snapshot = context.Game?.CheatCompanyRows() ?? Array.Empty<CheatCompanyRow>();
        var result = ResolveTargetRows(context.Game, context.ArgRaw(0) ?? "@a", snapshot,
            out var rows, out _, context.ArgOffset(0), context.TargetId);
        if (!result.Success) return result;

        int page = context.Count > 1 ? (int)context.Value<long>(1) : 1;
        int size = context.Count > 2 ? (int)context.Value<long>(2) : 20;
        int pages = rows.Length == 0 ? 1 : (rows.Length - 1) / size + 1;
        if (page > pages)
            return CommandResult.Fail("company.page_range", Loc.TrF("cheat.company.page_range", pages), context.ArgOffset(1));

        var lines = new List<string>(size + 1) { Loc.TrF("cheat.company.list_header", page, pages, rows.Length) };
        foreach (var row in rows.Skip((page - 1) * size).Take(size)) lines.Add(FormatCheatCompany(row));
        return CommandResult.Ok(lines.ToArray());
    }

    private static CommandResult CompanyInfo(CommandContext context)
    {
        int id = context.TargetId ?? context.Game?.CommandControlledCompanyId ?? 0;
        if (context.ArgRaw(0) != null)
        {
            var result = ResolveSingleTarget(context, 0, out id);
            if (!result.Success) return result;
        }
        var row = context.Game?.ReadCheatCompanyRow(id);
        return row == null ? TargetFailure("unavailable", context.ArgOffset(0)) : CommandResult.Ok(FormatCheatCompany(row));
    }

    private static string FormatCheatCompany(CheatCompanyRow row) => Loc.TrF("cheat.company.row",
        CheatIdText(row.Id), row.Name, row.Region ?? Loc.Tr("cheat.company.unknown_region"),
        Loc.Tr(row.Id == 0 ? "cheat.company.kind.original" : "cheat.company.kind.rival"),
        Loc.Tr("cheat.company.status." + row.Status));

    private static string CheatIdText(int id) => "#" + id.ToString(CultureInfo.InvariantCulture);
    private static string TargetDisplayName(GameManager game, int id) => game?.ReadCheatCompanyRow(id)?.Name;
}
