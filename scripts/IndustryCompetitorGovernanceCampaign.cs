using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record CompetitorBoardReviewOrder(int CompanyId, int SignedMonth, int Succession,
    double MarketCapPeak, int DrawdownQuarters, int LaunchQuarter, string ApprovedPivot, double PivotNpv, CompetitorWallOrder WallOrder)
{
    // Earlier saves already applied channel reach in the signing month.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double[] ChannelReach { get; init; }
}

public sealed record CompetitorChiefOrder(int CompanyId, int SignedMonth, int Succession, string Reason);

public partial class IndustryCampaignData
{
    public List<CompetitorBoardReviewOrder> CompetitorBoardReviews { get; set; } = new();
    public List<CompetitorChiefOrder> CompetitorChiefOrders { get; set; } = new();
}

public partial class GameManager
{
    private static readonly Lazy<GovernanceRules> BoardConfig = new(() => GovernanceRules.Read(IndustryCompetitorSpec.Section("governance")));
    internal static void RegisterCompetitorBoardChronicle()
    {
        Loc.MergeBuiltInDictionary("zh", new() {
            ["industry.competitor.ceo.drawdown"] = "{0} 市值连续六季腰斩。{2} 接替 {1} 出任 CEO。",
            ["industry.competitor.ceo.launch"] = "{0} 旗舰主机销量失利。董事会任命 {2} 接替 {1}。",
            ["industry.competitor.ceo.retirement"] = "{0} 的 {1} 退休，{2} 接任 CEO。",
            ["industry.competitor.ceo.takeover"] = "{0} 在收购重组后更换 CEO，{2} 接替 {1}。"
        });
        Loc.MergeBuiltInDictionary("en", new() {
            ["industry.competitor.ceo.drawdown"] = "After six quarters at half its peak valuation or less, {0} replaced {1} with {2} as CEO.",
            ["industry.competitor.ceo.launch"] = "After its flagship console missed sales expectations, {0} appointed {2} to succeed {1}.",
            ["industry.competitor.ceo.retirement"] = "{1} retired as CEO of {0}. {2} took office.",
            ["industry.competitor.ceo.takeover"] = "Following a hostile takeover, {0} appointed {2} to succeed {1} as CEO."
        });
    }

    private static readonly string[] DigitalMarkets = ["store", "f2p", "subscription"];
    private ulong BoardSeed => Industry.Replay?.Seed ?? unchecked((uint)MarketRivals.Seed);

    private IndustryCompetitorGovernance BoardFor(int id)
    {
        var boards = Industry.CompetitorBoards;
        int slot = CompetitorBoardSlot(boards, id);
        return slot >= 0 ? boards[slot] : null;
    }

    private static int CompetitorBoardSlot(List<IndustryCompetitorGovernance> boards, int id)
    {
        int low = 0, high = boards.Count - 1;
        while (low <= high) {
            int index = low + (high - low) / 2;
            var board = boards[index];
            if (board.CompanyId == id) return index;
            if (board.CompanyId < id) low = index + 1;
            else high = index - 1;
        }
        return ~low;
    }

    private IndustryCompetitorGovernance EnsureCompetitorBoard(AIStudio studio, IndustryRivalFirm firm)
    {
        int id = CompetitorCompanyId(studio.Name);
        if (id <= 0) throw new InvalidOperationException("Missing rival company identity");
        var boards = Industry.CompetitorBoards;
        int slot = CompetitorBoardSlot(boards, id);
        IndustryCompetitorGovernance b;
        if (slot >= 0) b = boards[slot];
        else {
            string asset = firm?.Asset ?? PopulationCompany(studio.Name)?.Asset;
            b = new() { CompanyId = id, Species = CompetitorSpeciesIdentity.FromLegacyProfile(firm?.Type, asset) };
            CompetitorBoardPolicy.Appoint(b, BoardConfig.Value, BoardSeed, Math.Clamp(studio.FoundedMonth, 0, GameMonth));
            boards.Insert(~slot, b);
        }
        b.Mode = studio.IsListed ? CompetitorGovernanceMode.PUBLIC_INSTITUTIONAL : b.Species is CompetitorSpecies.PURE_FOUNDRY_GIANT or CompetitorSpecies.IDM_SILICON_TITAN ?
            CompetitorGovernanceMode.CONGLOMERATE_BACKED : CompetitorGovernanceMode.FOUNDER_PRIVATE;
        return b;
    }

    private void CloseCompetitorBoardOrganization(IReadOnlyDictionary<string, IndustryRivalFirm> firms)
    {
        foreach (var studio in _competitor.OperatingStudios) {
            if (studio.IsAcquired || ControlsCorporateStudio(studio) || PopulationCompany(studio.Name) is not { Id: > 0, OrganizationBound: true } company) continue;
            var firm = SettlementFirm(firms, studio.Name);
            if (firm == null && OpeningPopulationFounder(company.Id) || firm != null && !IndependentRival(firm)) continue;
            EnsureCompetitorBoard(studio, firm);
        }
    }

    private IndustryCompetitorGovernance ReadCompetitorBoard(AIStudio studio, IndustryRivalFirm firm) =>
        KernelPhase == null ? EnsureCompetitorBoard(studio,firm) : BoardFor(CompetitorCompanyId(studio.Name));

    private void ReplaceCompetitorChief(IndustryCompetitorGovernance b, string company, string reason)
    {
        string previous = b.Chief;
        CompetitorBoardPolicy.Appoint(b, BoardConfig.Value, BoardSeed, GameMonth);
        RecordIndustryMilestone($"rival:ceo/{b.CompanyId}/{b.Succession}", "industry.competitor.ceo." + reason, company, previous, b.Chief);
    }

    // Call at the existing successful control transfer so subsidiaries keep a named successor in the archive.
    internal void CompetitorGovernanceControl(IndustryRivalFirm f, AIStudio studio, string buyer, bool hostile)
    {
        if (!hostile) return;
        var b = EnsureCompetitorBoard(studio, f);
        if (b.LastController == buyer) return;
        b.LastController = buyer;
        ReplaceCompetitorChief(b, f.Name, "takeover");
    }

    private void ReviewCompetitorBoard(IndustryCompetitorGovernance b, ChannelOwner owner, bool sellsHardware,
        IndustryCompetitorDesk desk, double playerShare, bool draft = false)
    {
        var r = BoardConfig.Value;
        bool collapse = owner.Listed && CompetitorBoardPolicy.ObserveValuation(b, r, owner.Cap, b.LastReview == GameMonth - 3);
        if (!owner.Listed) { b.MarketCapPeak = 0; b.DrawdownQuarters = 0; }
        bool failed = b.LaunchQuarter >= 0 && RivalQuarter >= b.LaunchQuarter + r.LaunchReviewQuarters;
        if (failed) {
            b.LaunchQuarter = -1;
            failed = sellsHardware && b.PreviousOrders > 0 && owner.Orders <= b.PreviousOrders * r.LaunchFailureShare;
        }
        if (collapse || failed || b.TenureMonths(GameMonth) >= b.CareerMonths) {
            string reason = collapse ? "drawdown" : failed ? "launch" : "retirement";
            if (KernelPhase == null) ReplaceCompetitorChief(b, owner.Name, reason);
            else Industry.CompetitorChiefOrders.Add(new(b.CompanyId, GameMonth, b.Succession, reason));
        }
        b.LastReview = GameMonth;
        b.ApprovedPivot = ""; b.PivotNpv = 0;
        double wallet = owner.Wallet - owner.Pending - Outstanding(desk?.Project);
        for (int offerIndex = 0; offerIndex < owner.Offers.Count; offerIndex++) {
            var offer = owner.Offers[offerIndex];
            int i = Array.IndexOf(DigitalMarkets,offer.Idea);
            if (i < 0) continue;
            if (draft) {
                b.ChannelReach = (double[])b.ChannelReach.Clone();
                draft = false;
            }
            var idea = IndustryCommerceConcept.All[offer.IdeaIndex];
            double npv = CompetitorBoardPolicy.PivotValue(b,r,i,offer.Signal,owner.Retail,owner.Software,owner.Profit,
                offer.SwitchCost,3 * idea.Monthly,playerShare);
            if (npv <= b.PivotNpv || offer.Required > wallet) continue;
            b.PivotNpv = npv; b.ApprovedPivot = idea.Id;
        }
    }

    private IndustryCompetitorGovernance PlanCompetitorBoardReview(AIStudio studio, IndustryRivalFirm firm,
        IndustryCompetitorDesk desk, ChannelClose market, CompetitorProjectClose projectClose = null, string publicLead = null)
    {
        var board = ReadCompetitorBoard(studio, firm);
        if (board == null || !board.Scheduled(GameMonth) || !market.Owners.TryGetValue(studio.Name, out var owner)) return null;
        var draft = KernelPhase == null ? board : board.DraftReview();
        ReviewCompetitorBoard(draft, owner, firm != null, desk, market.PlayerShare, draft != board);
        if (firm != null && draft.PilotWall.Length != 0) {
            if (projectClose == null) publicLead = ObserveCompetitorIntelligence(firm.Name, RivalPlayer)?.SuspectedRoute;
            projectClose ??= new();
            PlanCompetitorWallOrder(draft, firm.Name, projectClose.Frontier ??= ReadCompetitorFrontierClose(), publicLead);
        }
        if (KernelPhase != null)
            Industry.CompetitorBoardReviews.Add(new(draft.CompanyId, GameMonth, board.Succession,
                draft.MarketCapPeak, draft.DrawdownQuarters, draft.LaunchQuarter, draft.ApprovedPivot, draft.PivotNpv, draft.WallOrder) {
                ChannelReach = ReferenceEquals(draft.ChannelReach, board.ChannelReach) ? null : draft.ChannelReach
            });
        return draft;
    }

    private void ApplyCompetitorBoardReviews()
    {
        foreach (var review in Industry.CompetitorBoardReviews) {
            if (review.SignedMonth != GameMonth - 1 || BoardFor(review.CompanyId) is not {} board ||
                board.Succession != review.Succession || board.LastReview >= review.SignedMonth ||
                PopulationById(review.CompanyId) is not { InRestructuring: false } company ||
                RivalStudio(company.Name) is not { IsAcquired: false } studio || ControlsCorporateStudio(studio)) continue;
            board.LastReview = review.SignedMonth;
            board.MarketCapPeak = review.MarketCapPeak;
            board.DrawdownQuarters = review.DrawdownQuarters;
            board.LaunchQuarter = review.LaunchQuarter;
            board.ApprovedPivot = review.ApprovedPivot;
            board.PivotNpv = review.PivotNpv;
            board.WallOrder = review.WallOrder;
            if (review.ChannelReach != null) board.ChannelReach = review.ChannelReach;
        }
        Industry.CompetitorBoardReviews.Clear();
    }

    private void ApplyCompetitorChiefOrders()
    {
        foreach (var order in Industry.CompetitorChiefOrders) {
            if (order.SignedMonth != GameMonth - 1 || PopulationById(order.CompanyId) is not {} company ||
                RivalStudio(company.Name) is not { IsAcquired: false } studio || ControlsCorporateStudio(studio) ||
                CourtFrozen(order.CompanyId) || BoardFor(order.CompanyId) is not {} board || board.Succession != order.Succession) continue;
            ReplaceCompetitorChief(board, company.Name, order.Reason);
        }
        Industry.CompetitorChiefOrders.Clear();
    }

    private static void ValidateCompetitorChiefOrders(IndustryCampaignData state)
    {
        if (state.CompetitorBoards == null || state.CompetitorBoards.Any(b => b == null))
            throw new JsonException("Missing competitor board");
        state.CompetitorBoards.Sort(static (a,b) => a.CompanyId.CompareTo(b.CompanyId));
        for (int i = 1; i < state.CompetitorBoards.Count; i++)
            if (state.CompetitorBoards[i - 1].CompanyId == state.CompetitorBoards[i].CompanyId)
                throw new JsonException("Duplicate competitor board");
        var reviewIds = new HashSet<int>();
        if (state.CompetitorBoardReviews == null || state.CompetitorBoardReviews.Any(r => r == null || r.CompanyId <= 0 ||
            r.SignedMonth != state.LastMonth || r.SignedMonth % 3 != r.CompanyId % 3 || r.Succession < 0 || r.DrawdownQuarters < 0 ||
            r.LaunchQuarter < -1 || r.MarketCapPeak < 0 || !double.IsFinite(r.MarketCapPeak) || !double.IsFinite(r.PivotNpv) ||
            r.ApprovedPivot is not ("" or "store" or "f2p" or "subscription") ||
            r.ChannelReach is {} reach && (reach.Length != DigitalMarkets.Length || reach.Any(x => !double.IsFinite(x) || x < 0 || x > 1)) ||
            !reviewIds.Add(r.CompanyId)))
            throw new JsonException("Invalid queued competitor board review");
        var ids = new HashSet<int>();
        if (state.CompetitorChiefOrders == null || state.CompetitorChiefOrders.Any(o => o == null || o.CompanyId <= 0 ||
            o.SignedMonth != state.LastMonth || o.Succession < 0 || o.Reason is not ("drawdown" or "launch" or "retirement") || !ids.Add(o.CompanyId)))
            throw new JsonException("Invalid queued competitor appointments");
    }

    private int RankBoardProjects(IndustryCompetitorDesk desk, IndustryCompetitorGovernance b,
        IndustryCompetitorChoice[] pool, double[] utility, out CompetitorGenerationQuote? generation, IndustryRivalFirm firm = null)
    {
        generation = null;
        var rules = CompetitorConfig.Value;
        bool strategy = b.LastReview == GameMonth;
        var hardware = firm ?? FindRivalFirm(desk.Name);
        var difficulty = hardware != null && PopulationDeviceMaker(hardware) ? FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty) : null;
        bool declining = GlobalSettings.AiDecisionDifficulty == GlobalSettings.Difficulty.Relaxed
            ? desk.Close.OrderDeclineMonths >= AiDifficultyRules.For(GlobalSettings.Difficulty.Relaxed).ConsecutiveShareDropMonths
            : desk.Close.OrderDeclineMonths > 0;
        int candidates = IndustryCompetitorPolicy.Rank(rules, b.Species, desk, GameMonth, pool, strategy, difficulty, declining);
        int count = 0;
        double reserve = rules.Reserve(desk.Close.Staff);
        double cash = desk.Close.Cash;
        double wallet = desk.Close.OperatingWallet ?? rules.Wallet(cash, desk.Close.Staff);
        double investmentWallet = Math.Max(0, wallet - reserve * ((difficulty?.ReserveRatio ?? 1) - 1));
        var desktop = ReadDmDesktopOpportunity(hardware, investmentWallet);
        int desktopIndex = -1;
        double profit = desk.Close.SoftwareProfit + (desk.Close.RealizedContribution ?? 0);
        for (int i = 0; i < candidates; i++) {
            var c = pool[i];
            if (c.Move == "copy" && Array.IndexOf(DigitalMarkets,c.Target) >= 0 && b.ApprovedPivot != c.Target) continue;
            if (c.Move == "launcher" && b.ApprovedPivot == "store" && desk.Close.StoreSwitchCost is {} switching)
                c = c with { Target = "store", Cost = c.Cost + switching };
            if (c.Cost + c.Bid > investmentWallet) continue;
            if (c.Move == "generation" && hardware is {} maker) {
                var quote = ReadCompetitorGenerationQuote(b, maker, c.Months, investmentWallet);
                if (!quote.FitsWallet(investmentWallet)) continue;
                generation = quote;
                c = c with { Cost = quote.Nre };
            }
            pool[count] = c;
            utility[count++] = CompetitorBoardPolicy.Utility(b,BoardConfig.Value,c,desk.Close,cash,reserve,profit);
        }
        if (desktop != null) {
            if (count == pool.Length) {
                Array.Resize(ref pool, count + 1);
                Array.Resize(ref utility, count + 2);
            }
            desktopIndex = count;
            var choice = new IndustryCompetitorChoice("generation", DmFirmHouseholdDesktopTarget, desktop.Lead, desktop.Upfront, 0, false, 0);
            var policy = BoardConfig.Value;
            // This candidate has its own executable demand forecast, so use that contribution
            // in place of the incumbent model’s generic hardware upside. Retain NRE and cash risk.
            double incumbent = Math.Max(0, desk.Close.Orders * (desk.Close.Price - desk.Close.Cost)) * Math.Clamp(desk.Close.Lead - 1, 0, 1);
            double scale = policy.Annuity(b.Mode) / Math.Pow(1 + policy.QuarterDiscount, desktop.Lead / 3d) /
                Math.Max(1, Math.Max(reserve, Math.Max(Math.Abs(profit), cash)));
            double workingRisk = (desktop.CashNeeded - desktop.Upfront) / Math.Max(1, cash - reserve) * policy.CashRiskWeight * (1 - b.Dna[0]);
            pool[count] = choice;
            utility[count++] = CompetitorBoardPolicy.Utility(b, policy, choice, desk.Close, cash, reserve, profit) +
                (3 * desktop.BatchContribution - incumbent) * scale - workingRisk;
        }
        if (count == 0) return 0;
        // Holding cash competes with discretionary investments. Distressed asset sales can still run monthly.
        bool recovery = pool[0].Move is "sellrights" or "lease";
        utility[count] = difficulty == null ? 0 : (difficulty.ReserveRatio - 1) * reserve / Math.Max(1, wallet);
        int pick = CompetitorBoardPolicy.Softmax(utility.AsSpan(0,count + (recovery ? 0 : 1)),
            CompetitorBoardPolicy.Temperature(b,BoardConfig.Value,GameMonth) * (difficulty?.BoardTemperatureRatio ?? 1),CompetitorBoardPolicy.Draw(BoardSeed,GameMonth,b.CompanyId,2));
        if (desktop != null)
            ObserveDmFirmDesktop(hardware, pick == desktopIndex ? "board-selected" : "board-preferred-alternative",
                new { desktop.Region, desktop.Units, desktop.Upfront, desktop.CashNeeded, desktop.BatchContribution,
                    Utility = utility[desktopIndex], Picked = pick == count ? "cash" : pool[pick].Move });
        if (pick == count) return 0;
        if (pick == desktopIndex) generation = desktop.Generation;
        pool[0] = pool[pick];
        return 1;
    }
}
