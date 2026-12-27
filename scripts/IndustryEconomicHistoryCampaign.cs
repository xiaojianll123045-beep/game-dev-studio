using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal IndustryEconomicHistory EconomicHistory => Industry.EconomicHistory;
    // Both manual postings between ticks and postings during the tick belong to the next unclosed business period.
    private EconomicMonth EconomicPosting => EconomicHistory.Open(Math.Max(GameMonth, Kernel.Month + 1));

    private void ObservePlayerRevenue(ResourceManager.CashEntry entry, double delta)
    {
        if (delta > 0 && entry.Category is ("game_sales" or "outsource" or "engine" or "engine_license" or "software" or "voice_license" or
            "server_hosting" or "liveops" or "skin_dlc" or "publishing_royalty" or "bundle" or "collab" or "collector" or "deluxe" or "education" or
            "mod_workshop" or "movie_rights" or "ost" or "strategy_guide" or "subscription" or "textbook" or "emergency_contract" or "industry_hardware" or
            "platform_receipts" or "franchise_receipts" or "industry_frontier" or "venue" or "merch_sales" or "adaptation"))
            EconomicPosting.Credit(IndustryEconomicHistory.Player, Founder.CompanyName ?? "", delta, entry.EnjoinableShare, entry.OperatingShare);
    }

    private void ObservePlayerRelease(GameProject p)
    {
        if (p.IsReleased && !Industry.Milestones.Any(m => m.Id == "release:" + p.DesktopId))
            EconomicPosting.Titles.TryAdd(p.DesktopId, new(p.DesktopId, p.Name, IndustryEconomicHistory.Player, p.DevelopmentCost));
    }

    // A partner contract discloses promotion and royalties, but no supplier development cost.
    internal void ObservePublishingLaunch(GameDevManager.PublishedProject project, int index, string publisher = null)
    {
        if (!HasIndustryCampaign) return;
        string key = publisher == null ? $"publishing/{GameMonth}/{index}" : $"publishing/{publisher}/{GameMonth}/{index}";
        var studio = RivalStudio(project.StudioName);
        EconomicPosting.Titles.TryAdd(key, new(key, project.GameName,
            studio == null ? "partner:" + project.StudioName : CompetitorAI.IndustryStudioId(studio), null));
    }

    internal void ReceiveStudioRevenue(AIStudio studio, float cash, StudioCashKind kind, string source, double? gross = null,
        bool enjoinable = false, bool operating = true, decimal? exact = null)
    {
        studio.PostCash(exact is decimal amount ? (double)amount : cash,kind,source, exact: exact);
        RecordStudioGross(studio, gross ?? cash, enjoinable || kind == StudioCashKind.Hardware, operating);
    }

    internal void RecordStudioGross(AIStudio studio, double revenue, bool enjoinable = false, bool operating = true)
    {
        if (HasIndustryCampaign && revenue > 0)
            EconomicPosting.Credit(CompetitorAI.IndustryStudioId(studio), studio.Name, revenue, enjoinable ? 1 : 0, operating ? 1 : 0);
    }

    internal void ObserveStudioRelease(AIStudio studio, AIStudio.AIGameRelease game)
    {
        if (!HasIndustryCampaign) return;
        string id = CompetitorAI.GetRivalWorkId(studio, game);
        EconomicPosting.Titles.TryAdd(id, new(id, game.Name, CompetitorAI.IndustryStudioId(studio), game.ProductionCost));
    }

    private void CloseEconomicHistory(int month)
    {
        var posting = EconomicPosting;
        posting.Credit(IndustryEconomicHistory.Player, Founder.CompanyName ?? "", 0);
        foreach (var studio in _competitor.OperatingStudios) posting.Credit(CompetitorAI.IndustryStudioId(studio), studio.Name, 0);
        EconomicHistory.Close(month);
    }

#if DEBUG
    // QA-only callback for exact payroll attribution; production behavior is unchanged.
    internal Action<string, long, int, float, int, int, int, double> DebugProductionPayrollObserved;
#endif
}

public partial class CompetitorAI
{
    private readonly record struct PayrollTitles(int First, int Count);

    private Dictionary<AIStudio, PayrollTitles> IndexProductionPayroll(Span<int> nextTitle)
    {
        var result = new Dictionary<AIStudio, PayrollTitles>();
        // Traverse backward so each studio's indices remain in the original queue order.
        for (int i = nextTitle.Length - 1; i >= 0; --i) {
            var studio = UpcomingReleases[i].studio;
            bool found = result.TryGetValue(studio, out var previous);
            nextTitle[i] = found ? previous.First : -1;
            result[studio] = new(i, previous.Count + 1);
        }
        return result;
    }

    // Allocate only the salary actually debited this month. Concurrent titles share the same payroll.
    // An old pending title without a complete cost basis keeps its null value through release.
    private void AttributeProductionPayroll(AIStudio studio, float salary, PayrollTitles titles, ReadOnlySpan<int> nextTitle)
    {
        double gamePayroll = studio.EmployeeCount > 0 ? salary * ((double)_gm.CompetitorGameStaff(studio) / studio.EmployeeCount) : 0;
        double share = gamePayroll / titles.Count;
        for (int i = titles.First; i >= 0; i = nextTitle[i]) {
            var row = UpcomingReleases[i];
#if DEBUG
            _gm.DebugProductionPayrollObserved?.Invoke(studio.Name, row.game.WorkSerial, _gm.StudioPostingMonth, salary,
                _gm.CompetitorGameStaff(studio), studio.EmployeeCount, titles.Count, share);
#endif
            row.game.ProductionCost += share;
            _gm.F21AttributeRivalGame(studio, row.game, share);
            UpcomingReleases[i] = row;
        }
    }
}
