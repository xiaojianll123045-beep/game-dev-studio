using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

public partial class GameManager
{
    private readonly record struct CompetitorGenerationQuote(IndustryHardwareBlueprint Design, double Nre, int LeadMonths, bool Reused)
    {
        public string ProcessTarget { get; init; }
        public bool FitsWallet(double available) => Design != null && Nre <= available;
    }

    private bool PrepareGovernedProject(IndustryCompetitorGovernance b, IndustryRivalFirm firm, AIStudio studio, ref IndustryCompetitorChoice choice, double wallet = double.MaxValue)
    {
        if (!ReadGovernedProjectPlan(b, firm, studio, ref choice, wallet, out var plan)) return false;
        ApplyGovernedProjectPlan(b, choice.Move, plan);
        return true;
    }

    private bool ReadGovernedProjectPlan(IndustryCompetitorGovernance b, IndustryRivalFirm firm, AIStudio studio,
        ref IndustryCompetitorChoice choice, double wallet, out CompetitorProjectPlan plan,
        CompetitorGenerationQuote? rankedGeneration = null, CompetitorProjectClose close = null, string publicLead = null)
    {
        plan = null;
        if (choice.Move is not ("research" or "generation") && choice.Cost + choice.Bid > wallet) return false;
        switch (choice.Move) {
            case "sdk":
                if (choice.Cost > 0 && ReadCompetitorEdaSavings(firm) >= choice.Cost) choice = choice with { Target = "eda" };
                return true;
            case "flagship":
                if (EraGenres().Length == 0 ||
                    !Enum.GetValues<GameTheme>().Any(theme => GameInitialUnlocks.IsThemeUnlocked(theme, WorldTechnology))) return false;
                return SelectCompetitorFlagship(b, ReadCompetitorFlagshipClose(studio, firm.Sdk, close ?? new()), choice, out plan);
            case "generation":
                var generation = rankedGeneration ?? ReadCompetitorGenerationQuote(b, firm, choice.Months, wallet);
                if (!generation.FitsWallet(wallet)) return false;
                if (generation.ProcessTarget is {} target) choice = choice with { Target = target };
                var terms = new SignedMaskResearch(b.CompanyId, RivalTechCompany(firm.Name), GameMonth,
                    generation.Nre, generation.LeadMonths, generation.Reused);
                plan = new(Mask: generation.Design) { Research = terms };
                choice = choice with { Cost = 0, Months = 1 };
                return true;
            case "research":
                if (b.WallPhase == 2) return false;
                if (b.WallPhase == 0 && b.PilotWall.Length == 0) {
                    if (TryQuoteRivalArchitectureResearch(firm, studio, wallet, ref choice, b.Dna)) return true;
                    if (close == null) publicLead = ObserveCompetitorIntelligence(firm.Name, RivalPlayer)?.SuspectedRoute;
                }
                return SelectCompetitorResearch(b, ReadCompetitorResearchClose(b, studio, firm.Name, close ?? new(), publicLead),
                    ref choice, wallet, out plan);
            default:
                return true;
        }
    }

    private static bool SelectCompetitorFlagship(IndustryCompetitorGovernance b, CompetitorFlagshipClose flagship,
        IndustryCompetitorChoice choice, out CompetitorProjectPlan plan)
    {
        plan = null;
        if (flagship.Designs == null) return false;
        var r = BoardConfig.Value;
        var (genre, module) = flagship.Designs.Pick(flagship.Month, flagship.Seed, b.CompanyId);
        // Each proposal has its own prototype result. An unchanged roster can still deliver its first title.
        double confidence = (flagship.Sdk + flagship.Reputation / 100d + CompetitorBoardPolicy.Draw(flagship.Seed, flagship.Month, b.CompanyId, 12)) / 3;
        int reboot = -1;
        if (confidence < r.PrototypeGate) {
            if (CompetitorBoardPolicy.Draw(flagship.Seed, flagship.Month, b.CompanyId, 3) >= r.OverrideOdds[(int)b.Mode]) return false;
            double progress = r.RebootProgressMin + (r.RebootProgressMax - r.RebootProgressMin) * CompetitorBoardPolicy.Draw(flagship.Seed, flagship.Month, b.CompanyId, 4);
            reboot = flagship.Month + (int)Math.Ceiling(choice.Months * progress);
        }
        plan = new(GenreBucket: genre, ModuleBucket: module, RebootMonth: reboot);
        return true;
    }

    private bool SelectCompetitorResearch(IndustryCompetitorGovernance b, CompetitorResearchClose input,
        ref IndustryCompetitorChoice choice, double wallet, out CompetitorProjectPlan plan)
    {
        plan = null;
        var frontier = input.Frontier;
        if (!frontier.Enabled) return false;
        var r = BoardConfig.Value;
        string wall = b.PilotWall, route = b.PilotRoute, parallel = b.ParallelRoute;
        if (b.WallPhase == 0) {
            if (wall.Length == 0) wall = PickCompetitorWall(b, input.Firm, "", frontier, input.PublicLead, input.Knowledge);
            if (wall.Length == 0 || !CompetitorWallRoutes.Value.TryGetValue(wall, out var routes)) return false;
            Span<double> routesUtility = stackalloc double[routes.Length];
            for (int i = 0; i < routes.Length; i++)
                routesUtility[i] = routes[i].Value.Learning - (1 - b.Dna[0]) * routes[i].Value.BurnFactor;
            int path = CompetitorBoardPolicy.Softmax(routesUtility, CompetitorBoardPolicy.Temperature(b, r, frontier.Month),
                CompetitorBoardPolicy.Draw(frontier.Seed, frontier.Month, b.CompanyId, 10));
            route = routes[path].Key;
            parallel = routes.Length > 1 && input.Staff >= r.DualStaff && input.Cash >= choice.Cost * r.DualCashMultiple
                ? routes[(path + 1) % routes.Length].Key : "";
        }
        bool validation = b.WallPhase == 1;
        double phaseShare = validation ? 1 - r.PilotCostShare : r.PilotCostShare;
        int months = Math.Max(1, (int)Math.Ceiling(choice.Months * phaseShare));
        double budget = QuoteRivalFrontierPhase(route, validation, months);
        if (!validation && parallel.Length > 0)
        {
            double parallelBudget = QuoteRivalFrontierPhase(parallel, false, months);
            if (budget + parallelBudget <= wallet) budget += parallelBudget;
            else parallel = "";
        }
        if (budget > wallet) return false;
        plan = new(Wall: wall, Route: route, ParallelRoute: parallel);
        choice = choice with { Target = wall, Months = months, Cost = budget };
        return true;
    }

    private IndustryHardwareBlueprint CompetitorGenerationDesign(IndustryCompetitorGovernance b, IndustryRivalFirm firm, int duration)
    {
        var r = BoardConfig.Value;
        var board = (StoredRivalBlueprint(firm, (GameMonth + duration) / 3) ?? RivalReferenceBlueprint(firm)) with { Asic = true, ChipId = null };
        bool eco = b.Dna[1] <= r.EcoHardware || b.Species == CompetitorSpecies.BLUE_OCEAN_TOYMASTER;
        if (eco) {
            board.Architecture = Math.Max(1,board.Architecture - 1);
            board.Process = Math.Max(1,board.Process - 1);
            board.IntermediateMaskIndex = null;
            board.Memory = board.Architecture;
            board.Accelerator = IndustryAccelerator.None;
        }
        board.Vf = eco ? 0 : b.Dna[1] >= r.AggressiveHardware ? 2 : 1;
        board.Binning = !eco && b.Dna[1] >= r.AggressiveHardware;
        board.RiskProduction = !eco && b.Dna[0] >= r.RiskTapeout;
        board.Compatibility = b.Dna[4] > r.AggressiveHardware ? IndustryCompatibility.LegacyChip : IndustryCompatibility.CleanBreak;
        board.Price = firm.Price;
        return SelectRivalSystemChip(firm, RivalSoftwareStack(board));
    }

    private CompetitorGenerationQuote ReadCompetitorGenerationQuote(IndustryCompetitorGovernance board,
        IndustryRivalFirm firm, int duration, double wallet)
    {
        var design = CompetitorGenerationDesign(board, firm, duration);
        return QuoteRivalProcessTrial(firm, design, wallet) ?? QuoteCompetitorMask(firm, design);
    }

    private CompetitorGenerationQuote QuoteCompetitorMask(IndustryRivalFirm firm, IndustryHardwareBlueprint design)
    {
        if (!MaskFits(design) || IndustryHardwareDesign.RivalMaskThermalBlocked(design)) return default;
        var previous = firm.Manufacturing?.Models.LastOrDefault(model => model.Blueprint.Form == design.Form)?.Blueprint;
        design = EngineeringDraft(design, previous, design.AbiDepth);
        if (!ValidHardwareBlueprint(design)) return default;
        bool reused = previous is { Asic: true } && design.Asic && previous.MaskRevision == design.MaskRevision;
        // Only individually identified, active commercial tools qualify for the player discounts.
        // The rival holding register currently carries aggregate division proceeds, without a tool installation.
        double price = ResearchMaskPrice(CompetitorMaskQuote(firm, design).Nre, reused, 1);
        int lead = EngineeringLaunchLead(design, IndustryFirmwareExtraMonths, 1, IndustryWallBroken("compiler"));
        return new(design, price, lead, reused);
    }

    private static void ApplyGovernedProjectPlan(IndustryCompetitorGovernance board, string move, CompetitorProjectPlan plan)
    {
        if (plan == null) return;
        switch (move) {
            case "generation":
                board.PendingMask = plan.Mask;
                board.PendingMaskResearch = plan.Research;
                board.Stepping = 0;
                break;
            case "research":
                board.PilotWall = plan.Wall;
                board.PilotRoute = plan.Route;
                board.ParallelRoute = plan.ParallelRoute;
                break;
            case "flagship":
                board.GenreBucket = plan.GenreBucket;
                board.ModuleBucket = plan.ModuleBucket;
                board.RebootMonth = plan.RebootMonth;
                break;
        }
    }

    private bool PassCompetitorProductionGate(IndustryRivalFirm f, IndustryCompetitorDesk d, IndustryCompetitorProject project)
    {
        if (project.Move != "flagship") return true;
        if (CompetitorGameStaff(RivalStudio(f.Name)) == 0) { EndCompetitorProject(f,d,false); return false; }
        var b = BoardFor(CompetitorCompanyId(f.Name));
        if (b.RebootMonth < project.Start || GameMonth < b.RebootMonth) return true;
        // The failed build loses the tranches actually paid. A future production attempt must win a new budget.
        b.RebootMonth = -1;
        EndCompetitorProject(f,d,false);
        return false;
    }

    private void ApplyCompetitorDesignBucket(IndustryRivalFirm f, AIStudio studio)
    {
        var b = BoardFor(CompetitorCompanyId(f.Name));
        if (b.ModuleBucket == 0) return;
        var queue = _competitor.UpcomingReleases;
        var item = queue[^1];
        if (item.studio != studio) throw new InvalidOperationException("Flagship queue identity mismatch");
        item.game.Genre = (GameGenre)b.GenreBucket;
        item.game.ModuleMask = b.ModuleBucket;
        queue[^1] = item;
    }

    private string ReadCompetitorPilotRoute(int companyId, CompetitorProjectPlan plan, int due)
    {
        if (plan?.Wall.Length is not > 0 || plan.ParallelRoute.Length == 0) return null;
        double Evidence(string route, int lane) => FrontierConfig.Routes[route].Learning *
            (1 + FrontierConfig.RouteSigma * (2 * CompetitorBoardPolicy.Draw(BoardSeed, due, companyId, 11, lane) - 1));
        return Evidence(plan.ParallelRoute, 1) > Evidence(plan.Route, 0) ? plan.ParallelRoute : plan.Route;
    }

    private bool CompleteGovernedEngineering(IndustryRivalFirm f, IndustryCompetitorDesk d, AIStudio studio)
    {
        var p = d.Project;
        if (p.Move is not ("generation" or "research")) return false;
        var b = BoardFor(CompetitorCompanyId(f.Name));
        if (p.Move == "research") {
            if (RivalArchitectureRoute(p) is {} route) {
                EndCompetitorProject(f, d, CloseRivalArchitectureResearch(f, p, route));
                return true;
            }
            if (b.PilotWall.Length == 0) return false; // Previously signed save.
            bool succeeded = CloseRivalFrontierResearch(f, b, p);
            EndCompetitorProject(f, d, succeeded);
            if (succeeded) OpenFundedCompetitorRace(b, f);
            return true;
        }
        return b.PendingMask != null && QueueCompetitorMask(f, d, b);
    }

    private static string PickCompetitorWall(IndustryCompetitorGovernance b, string firm, string exclude,
        CompetitorFrontierClose close, string publicLead, CompetitorWallKnowledge knowledge)
    {
        var rules = BoardConfig.Value;
        Span<double> weights = stackalloc double[4];
        Span<int> eligible = stackalloc int[4];
        int count = 0;
        for (int i = 0; i < rules.WallNames.Length; i++) {
            string wall = rules.WallNames[i];
            if (exclude == wall || close.Shipped(wall) || close.RacingAgainst(i, firm)) continue;
            double experience = knowledge.At(i);
            double fit = i switch { 0 => b.Dna[1], 1 => (b.Dna[1] + b.Dna[4]) / 2, 2 => b.Dna[4], _ => 1 - b.Dna[1] };
            double specialism = b.Species switch {
                CompetitorSpecies.IDM_SILICON_TITAN or CompetitorSpecies.PURE_FOUNDRY_GIANT => i == 0 ? 1 : 0,
                CompetitorSpecies.ECOSYSTEM_HEGEMON => i == 2 ? 1 : 0,
                CompetitorSpecies.PERF_HARDWARE_JUNKIE => i == 1 ? 1 : 0, _ => i == 3 ? 1 : 0 };
            eligible[count] = i;
            weights[count++] = experience + fit + specialism - (wall == publicLead ? 1 : 0);
        }
        int pick = CompetitorBoardPolicy.Softmax(weights[..count], CompetitorBoardPolicy.Temperature(b, rules, close.Month),
            CompetitorBoardPolicy.Draw(close.Seed, close.Month, b.CompanyId, 8, exclude.Length));
        return pick < 0 ? "" : rules.WallNames[eligible[pick]];
    }

    private void PlanCompetitorWallOrder(IndustryCompetitorGovernance b, string firm, CompetitorFrontierClose close, string publicLead)
    {
        if (!close.Enabled) return;
        bool reroute = close.Shipped(b.PilotWall) || publicLead == b.PilotWall;
        string backup = reroute ? PickCompetitorWall(b, firm, b.PilotWall, close, publicLead, ReadCompetitorWallKnowledge(firm)) : "";
        if (backup.Length > 0 || b.WallPhase == 2) b.WallOrder = new(close.Month, b.PilotWall, backup);
    }

    private void ApplyCompetitorWallOrder(IndustryRivalFirm f)
    {
        var b = BoardFor(CompetitorCompanyId(f.Name));
        if (b?.WallOrder is not {} o || o.Signed >= GameMonth) return;
        b.WallOrder = null;
        if (o.Signed != GameMonth - 1 || o.Wall != b.PilotWall || !IndustryEndlessRuleEnabled("rivals")) return;
        if (o.Backup.Length == 0) { OpenFundedCompetitorRace(b,f); return; }
        if (IndustryWallBroken(o.Backup) || Frontiers.Races.Any(x => x.Wall == o.Backup && !x.Beaten && x.Studio != f.Name)) return;
        var desk = Industry.Competitors.Firms.Find(d => d.Name == f.Name);
        if (desk?.Project is { Move: "research" }) EndCompetitorProject(f,desk,false);
        // A board reroute only replaces the firm's research plan. The opened race
        // keeps its deadline, defense, and funded evidence for normal frontier settlement.
        if (f.FrontierStudy?.Wall == o.Wall) f.FrontierStudy = null;
        b.WallPhase = 0; b.PilotWall = o.Backup; b.PilotRoute = ""; b.ParallelRoute = ""; f.Stage = 0;
    }

    private void OpenFundedCompetitorRace(IndustryCompetitorGovernance b, IndustryRivalFirm f)
    {
        if (b.WallPhase != 2 || IndustryWallBroken(b.PilotWall)) return;
        var race = Frontiers.Races.FindLast(x => x.Studio == f.Name && x.Wall == b.PilotWall && !x.Beaten);
        if (race != null) { AttachRivalFrontierResearch(f, race); return; }
        if (f.FrontierStudy is not { ValidationClosed: not null } study || study.Wall != b.PilotWall ||
            study.Company != RivalTechCompany(f.Name) || Frontiers.Races.Exists(x => x.StrikeMonth < 0 && !x.Beaten)) return;
        race = new() { Wall = b.PilotWall, Studio = f.Name, Deadline = GameMonth + FrontierConfig.WarningMonths };
        AttachRivalFrontierResearch(f, race);
        Frontiers.Races.Add(race);
        FrontierRecord("warning:" + b.PilotWall + ":" + GameMonth,"event.warning." + b.PilotWall,f.Name);
    }

    // The production owner applies this to otherwise saleable units before the shared shipment settlement.
    internal int CompetitorExperimentalUnits(string company, int available)
    {
        var b = BoardFor(CompetitorCompanyId(company));
        if (b?.Species is CompetitorSpecies.PURE_FOUNDRY_GIANT or CompetitorSpecies.PURE_IP_NPE) return 0;
        if (b?.WallPhase != 1) return available;
        var desk = KernelPhase == IndustryKernelPhase.Rivals ? _rivalDecisionDesks.GetValueOrDefault(company) :
            Industry.Competitors.Firms.Find(s => s.Name == company);
        if (desk?.Project?.Move != "research") return available;
        return (int)Math.Floor(available * (1 - BoardConfig.Value.PilotCostShare * (1 - BoardConfig.Value.ExperimentalYield)));
    }
}

public partial class CompetitorAI
{
    internal sealed class CompetitorDesignClose(GameGenre[] genres, ImmutableArray<int> modules, double[] opportunity)
    {
        internal (int Genre, int Module) Pick(int month, ulong seed, int id)
        {
            int selection = 0;
            double best = double.NegativeInfinity;
            double tie = 0;
            for (int i = 0; i < opportunity.Length; i++) {
                double value = opportunity[i];
                if (value < best) continue;
                double draw = CompetitorBoardPolicy.Draw(seed, month, id, 9, i);
                if (value > best || value == best && draw > tie) {
                    best = value; selection = i; tie = draw;
                }
            }
            return ((int)genres[selection / modules.Length], modules[selection % modules.Length]);
        }
    }

    internal CompetitorDesignClose ReadCompetitorDesignClose(GameGenre[] genres, int month)
    {
        // A single pass over the bounded released catalogue feeds the genre/feature grid. An announced title has no demand evidence.
        var modules = IndustryInfluence.Modules;
        Span<int> density = stackalloc int[genres.Length * modules.Length];
        density.Clear();
        foreach (var entry in _industry.Releases) {
            var w = entry.Work;
            if (w.ReleaseMonth > month || month - w.ReleaseMonth >= DesignBlueprint.Rules.MarketWindow) continue;
            int index = Array.IndexOf(genres,w.Genre);
            if (index >= 0) for (int j = 0; j < modules.Length; j++) if ((w.ModuleMask & modules[j]) != 0) density[index * modules.Length + j]++;
        }
        var opportunity = new double[density.Length];
        for (int i = 0; i < density.Length; i++) {
            double demand = _industry.Quote(genres[i / modules.Length], modules[i % modules.Length], month).Factor;
            opportunity[i] = demand / (1 + density[i]);
        }
        return new(genres, modules, opportunity);
    }
}
