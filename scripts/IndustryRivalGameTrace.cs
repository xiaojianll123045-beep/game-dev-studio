using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
#if DEBUG
    internal int ReadRivalGameRosterId(string studioName)
    {
        if (studioName == RivalPlayer) return 0;
        if (string.IsNullOrEmpty(studioName) || _competitor == null) return -1;
        if (KernelPhase == IndustryKernelPhase.Rivals && _rivalDecisionStudios.TryGetValue(studioName, out var closed)) return closed.Id;
        return Industry.CompanyRegister.Find(IndustryReplay.StudioKey(studioName));
    }
#endif
}

public partial class CompetitorAI
{
    private static readonly bool TraceRivalGames = System.Environment.GetEnvironmentVariable("GDT_TRACE_RIVAL_GAMES") == "1";
    private Dictionary<string, long> _rivalGameTrace;

#if DEBUG
    internal static void TraceRivalGameRoster(int month, bool queueBusy, IEnumerable<(int CompanyId, string Company)> companies)
    {
        if (!TraceRivalGames) return;
        GD.Print("RIVAL_GAME_ROSTER " + System.Text.Json.JsonSerializer.Serialize(new {
            month, queueBusy,
            companies = companies.Select(c => new { companyId = c.CompanyId, company = c.Company }).ToArray()
        }));
    }
#endif

#if DEBUG
    internal static bool RivalGameDecisionTraceEnabled => TraceRivalGames;

    internal static void TraceRivalGameDecision(int month, int companyId, string company, string stage, object facts = null)
    {
        if (!TraceRivalGames) return;
        GD.Print("RIVAL_GAME_DECISION " + System.Text.Json.JsonSerializer.Serialize(new { month, companyId, company, stage, facts }));
    }
#endif

    private void TraceRivalGame(string stage, long amount = 1)
    {
        if (!TraceRivalGames) return;
        _rivalGameTrace ??= new(StringComparer.Ordinal);
        _rivalGameTrace[stage] = _rivalGameTrace.GetValueOrDefault(stage) + amount;
    }

    private void FlushRivalGameTrace(int month)
    {
        if (!TraceRivalGames) return;
        long titles = 0, units = 0;
        foreach (var studio in Studios)
        foreach (var title in studio.Releases)
        {
            if (title.MarketSales?.Account is not { } book) continue;
            // Receipt streams are append-only per monthly close; do not re-scan older ledgers.
            long booked = (book.Receipts.LastOrDefault() is { } regular && regular.Month == month ? (long)regular.Units : 0) +
                (book.RegionalReceipts.LastOrDefault() is { } regional && regional.Month == month ? regional.Units : 0);
            if (booked <= 0) continue;
            titles++;
            units += booked;
        }
        int operating = Studios.Count(s => s.IsOperating);
        int publishers = Studios.Count(s => s.IsOperating && _gm.PopulationPublishesGames(s.Name));
        var counters = _rivalGameTrace == null ? "" : string.Join(" ", _rivalGameTrace.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={x.Value}"));
        GD.Print($"[RIVAL-GAMES] month={month} operating={operating} publishers={publishers} in_development={UpcomingReleases.Count(x => x.monthsUntil > 0)} awaiting_ship={UpcomingReleases.Count(x => x.monthsUntil == 0)} titles_with_units={titles} booked_units={units} {counters}");
        _rivalGameTrace?.Clear();
    }
}
