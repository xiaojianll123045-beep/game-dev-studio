using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private const string FrontierPrefix = "industry.endgame.";
    private const string FrontierLegendKey = "ach.ach_rewrite_history";
    private IndustryFrontiers Frontiers => Industry.Frontiers ??= new();
    private static FrontierBalance FrontierConfig => FrontierBalance.Config;
    private static string FrontierText(string key, params object[] args) => args.Length == 0
        ? Loc.Tr(FrontierPrefix + key) : Loc.TrF(FrontierPrefix + key, args);
    private IndustryWallProject FrontierProject(string wall) => Frontiers.Projects.GetValueOrDefault(wall);
    internal bool IndustryWallBroken(string wall) => HasIndustryCampaign && FrontierProject(wall)?.Stage == IndustryFrontierStage.Shipped;
    internal bool IndustryEndlessRuleEnabled(string rule) => !HasIndustryCampaign || Frontiers.CeremonyMonth < 0 || !Frontiers.DisabledRules.Contains(rule);
    internal bool IndustryEndgameQuarterly => HasIndustryCampaign && ((Frontiers.RecoveryMonth >= 0 && GameMonth - Frontiers.RecoveryMonth < FrontierConfig.RecoveryMonths) ||
        IndustryEndlessRuleEnabled("rivals") && Frontiers.Races.Any(r => r.StrikeMonth >= 0 && r.Response.Length == 0 && ActiveFrontierRival(r) != null));
    private void ReturnFrontierLine(IndustryWallProject p)
    {
        if (p.ConvertedLine == null) return;
        Industry.Hardware.Lines.Add(p.ConvertedLine);
        p.ConvertedLine = null;
    }
    private bool TakeFrontierLine(IndustryWallProject p)
    {
        if (!FrontierConfig.Routes[p.Route].Hardware) return true;
        var line = Industry.Hardware.Lines.MaxBy(l => l.Capacity);
        if (line == null) return false;
        Industry.Hardware.Lines.Remove(line);
        p.ConvertedLine = line;
        return true;
    }
    internal void SuspendIndustryFrontier()
    {
        if (FrontierProject(Frontiers.Active) is {} p) ReturnFrontierLine(p);
        Frontiers.Active = "";
    }
    private int FrontierCrew => _empMgr.Employees.Count;
    private double FrontierNamedResearchers => _empMgr.Employees.Sum(LeadershipFrontierShare);
    // EmpireFrontierEngineers contains statistical lab staff after software maintenance. Named staff have their own reservations.
    private double FrontierAvailableResearchers => FrontierNamedResearchers + EmpireFrontierEngineers;
    private bool FrontierTeamReady => FrontierAvailableResearchers >= FrontierConfig.MinResearchers && IndustryBreakthroughFactor > 0;
    private bool FrontierCanFund(float price) => float.IsFinite(price) && price >= 0 && _res.Money - StudioDue >= price;
    private bool FrontierPay(float price, string reason) => FrontierCanFund(price) && _res.SpendMoney(price, "research", null, FrontierPrefix + reason);
    private void FrontierRecord(string id, string key, params string[] names) => RecordIndustryMilestone("frontier:" + id, FrontierPrefix + key, names);
    private void FrontierNotice(string key, params object[] args) => ShowToast(Loc.Tr("industry.tab.endgame"), FrontierText(key, args), WorkspaceUi.Accent);

    internal IndustryHardwareLimits ApplyIndustryFrontierHardware(IndustryHardwareLimits limits)
    {
        bool silicon = IndustryWallBroken("silicon"), memory = IndustryWallBroken("memory");
        bool compiler = IndustryWallBroken("compiler"), graphics = IndustryWallBroken("graphics");
        return limits with {
            HeatFactor = limits.HeatFactor * (silicon ? .62 : 1) * (graphics ? .90 : 1),
            YieldFactor = limits.YieldFactor * (FrontierOptical ? .88 + .06 * Math.Cos(2 * Math.PI * (GameMonth % 12) / 12) : 1),
            BomFactor = limits.BomFactor * (silicon ? .82 : 1),
            ComputeFactor = limits.ComputeFactor * (silicon ? 1.6 : 1) * (memory ? 1.45 * .89 : 1) * (compiler ? 1.20 : 1) * (graphics ? (FrontierOptical ? 1.35 * .92 : 1.35 * .78) : 1),
            RetentionFactor = limits.RetentionFactor * (compiler ? 1.20 : 1)
        };
    }

    private static void SyncFrontierCeilings(IndustryCampaignData campaign)
    {
        double factor = 1;
        foreach (var wall in FrontierBalance.Walls)
            if (campaign.Frontiers.Projects.GetValueOrDefault(wall)?.Stage == IndustryFrontierStage.Shipped) factor *= 1.35;
        campaign.Technology.FrontierCeilingFactor = factor;
    }
    private bool FrontierOptical => IndustryWallBroken("silicon") && FrontierProject("silicon").Route == "photonics";
    private const int FrontierMemoryTransitionMonths = 30;
    private bool FrontierMemoryTransition => IndustryWallBroken("memory") && GameMonth - FrontierProject("memory").ShippedMonth < FrontierMemoryTransitionMonths;
    private const int NeuralReviewPending = 8;
    private void ApplyFrontierProductionBenefits()
    {
        int available = (IndustryWallBroken("memory") ? 1 : 0) | (IndustryWallBroken("compiler") ? 2 : 0) | (IndustryWallBroken("graphics") ? 4 : 0);
        if (available == 0) return;
        foreach (var game in _devMgr.Projects.Where(g => !g.IsReleased && GameDevManager.UsesFullProduction(g)))
        {
            int fresh = available & ~Frontiers.Adopted.GetValueOrDefault(game.DesktopId);
            if (fresh == 0) continue;
            if ((fresh & 1) != 0 && game.PerformanceSpec == null) { game.FpsEstimate *= 1.3f; game.PlatformMemoryLimit *= 2; }
            // Signed projects retain earned progress. Specification work and the PIM rewrite apply to the remaining months.
            double work = Math.Clamp(1 - game.DevProgress, 0, 1);
            double effort = 1;
            if ((fresh & 1) != 0 && FrontierMemoryTransition) effort *= (available & 2) != 0 ? 1.18 : 1.50;
            if ((fresh & 2) != 0) {
                effort *= 1.16;
                if ((fresh & 1) == 0 && FrontierMemoryTransition) effort *= 1.18 / 1.50;
                game.CrashRate *= .65f;
            }
            if ((fresh & 4) != 0) {
                effort *= .82;
                game.GraphicsScore = Math.Min(100, game.GraphicsScore + (FrontierOptical ? 12 : 7));
            }
            game.EstimatedMonths = Math.Max(.25f, (float)(game.EstimatedMonths * (1 + work * (effort - 1))));
            int receipts = Frontiers.Adopted.GetValueOrDefault(game.DesktopId) | available;
            if ((fresh & 4) != 0 && !FrontierOptical && game.PerformanceSpec is {} spec && spec.ComputeUsed > .9 * spec.ComputeLimit)
                receipts |= NeuralReviewPending;
            Frontiers.Adopted[game.DesktopId] = receipts;
        }
    }

    // Shared architectural knowledge is necessary, but the last stretch comes from this particular industry.
    internal double IndustryWallReadiness(string wall)
    {
        var tech = IndustryTech;
        var hw = Industry.Hardware;
        int games = _devMgr.ReleasedGameSources().Count(GameDevManager.UsesFullProduction);
        double architecture = 10 * tech.WallsCleared + 10 * tech.WallProgress;
        double tooling = Math.Min(30, tech.CompilerMaturity * .30);
        double process = Math.Min(32, tech.ProcessMaturity * .32);
        double fab = Math.Min(18, 4 * Math.Log10(1.0 + hw.ShippedUnits)) + (hw.Lines.Count > 0 ? 12 : 0);
        double software = Math.Min(22, games * 3) + Math.Min(12, Engines.MaxBy(e => e.Generation)?.Generation * 2 ?? 0);
        double experience = wall switch {
            "silicon" => process + fab + (HasIndustryRivalAsset("foundry") ? 8 : 0),
            "memory" => process * .5 + tooling * .35 + fab + Math.Min(16, hw.Products.Select(p => p.Blueprint.Memory).DefaultIfEmpty().Max() * 2),
            "compiler" => tooling + software * .7 + Math.Min(15, tech.ToolchainFlagships * 4 + _techMgr.EngineLicenseCount),
            "graphics" => software + tooling * .6 + (hw.Products.Any(p => p.ShippedUnits > 0 && p.Blueprint.Accelerator == IndustryAccelerator.Tensor) ? 16 : 0),
            _ => 0 };
        return Math.Clamp(Math.Max(architecture + experience, FrontierSpecialistReadiness(wall)), 0, 150);
    }

    private float FrontierSetup(string route, bool validation)
    {
        var cfg = FrontierConfig;
        var spec = cfg.Routes[route];
        int processSteps = HardwareLimits.Process - 1;
        double escalation = validation && spec.Hardware && IndustryEndlessRuleEnabled("fab_cost") ? Math.Pow(1.1, processSteps) : 1;
        return IndustryPaidResearch.FrontierSetup(cfg, spec, validation, escalation);
    }
    private float FrontierBurn(IndustryWallProject p) => IndustryPaidResearch.FrontierMonth(FrontierConfig,
        FrontierConfig.Routes[p.Route], p.Stage == IndustryFrontierStage.Validation, p.Funding);

    internal bool StartIndustryFrontier(string route)
    {
        if (!HasIndustryCampaign || !FrontierConfig.Routes.TryGetValue(route, out var spec) || Frontiers.Active.Length > 0 ||
            !FrontierTeamReady || IndustryWallReadiness(spec.Wall) < FrontierConfig.FrontierThreshold) return false;
        var p = FrontierProject(spec.Wall);
        if (p != null && (p.Route != route || p.Stage == IndustryFrontierStage.Shipped)) return false;
        if (p == null)
        {
            float setup = FrontierSetup(route, false);
            if (!FrontierPay(setup, "bill.pilot")) return false;
            Frontiers.Projects.Add(spec.Wall, new() { Route = route, Spent = setup, Proof = PlayerFrontierPoachingProof(route),
                RouteDifficulty = SignedPaidFrontierDifficulty(route, 0, GameMonth, validation: false),
                SignedWallIntervalDifficulty = SignedFrontierIntervalDifficulty(spec.Wall) });
            FrontierRecord("pilot:" + spec.Wall, "event.pilot." + route);
        }
        if (p?.Stage == IndustryFrontierStage.Validation && !TakeFrontierLine(p)) return false;
        Frontiers.Active = spec.Wall;
        return true;
    }

    private bool FrontierCandidate(GameProject game) => game is { IsReleased: false, IsCancelledAfterProto: false } && GameDevManager.UsesFullProduction(game) &&
        (game.Scale >= .7f || FrontierCrew <= 10 && _devMgr.ReleasedGameSources().Any(g => g.ReleaseReviewScore >= 75 && g.Revenue > g.DevelopmentCost));

    private bool FrontierDeploymentLive(string id) => id switch {
        "@software" => FrontierSoftwareCustomers > 0,
        "@licensees" => _competitor.OperatingStudios.Any(s => s.HasPlayerEngine),
        "@store" => Distribution.Platform == "open" && CommerceOperating("store") && Distribution.LastFeeIncome > 0,
        _ => false
    };

    internal bool FundIndustryValidation(string wall, int allocation, string flagshipId = "")
    {
        if (Frontiers.Active != wall || allocation is < 1 or > 3 || FrontierProject(wall) is not { Stage: IndustryFrontierStage.Proven } p || !FrontierTeamReady) return false;
        var route = FrontierConfig.Routes[p.Route];
        GameProject game = null;
        if (route.Hardware && Industry.Hardware.Lines.Count == 0) return false;
        if (!route.Hardware)
        {
            game = _devMgr.Projects.Find(g => g.DesktopId == flagshipId && FrontierCandidate(g));
            if (game == null && (wall != "compiler" || !FrontierDeploymentLive(flagshipId))) return false;
        }
        float setup = FrontierSetup(p.Route, true);
        if (!FrontierPay(setup, "bill.conversion")) return false;
        TakeFrontierLine(p);
        p.Flagship = game?.DesktopId ?? (route.Hardware ? "" : flagshipId);
        p.FlagshipTitle = game?.Name ?? (route.Hardware ? "" : (flagshipId == "@store" ? "Store SDK" : flagshipId == "@software" ? "OS SDK" : "Engine SDK"));
        p.Stage = IndustryFrontierStage.Validation;
        p.ValidationMonth = GameMonth;
        p.RouteDifficulty = SignedPaidFrontierDifficulty(p.Route, 0, GameMonth, validation: true);
        p.SignedWallIntervalDifficulty = SignedFrontierIntervalDifficulty(wall);
        p.Validation = route.Hardware ? FrontierConfig.InitialYield : 0;
        p.Funding = allocation;
        p.Spent += setup;
        FrontierRecord("validation:" + wall, "event.validation." + wall, p.FlagshipTitle);
        return true;
    }

    private GameProject FrontierFlagship(IndustryWallProject p) => _devMgr.Projects.Concat(_devMgr.CompletedProjects).FirstOrDefault(g => g.DesktopId == p.Flagship && !g.IsCancelledAfterProto);
    private bool FrontierCommercial(IndustryWallProject p) => FrontierConfig.Routes[p.Route].Hardware
        ? p.Lots > 0 && p.Accepted > 0 && p.Validation >= FrontierConfig.CommercialYield
        : p.Validation >= FrontierConfig.ProofTarget && (FrontierFlagship(p) is { IsReleased: true } || FrontierDeploymentLive(p.Flagship));
    private double FrontierExpertise(string wall) => Math.Clamp(IndustryWallReadiness(wall) / FrontierConfig.FrontierThreshold +
        Math.Min(.4, IndustryRivalChiefs * .12) + Math.Min(.4, (FrontierAvailableResearchers - FrontierConfig.MinResearchers) * .025), .7, 2.1);

    private double? SignedFrontierIntervalDifficulty(string wall)
    {
        double factor = IndustryFrontierResearch.FrontierWallDifficulty(WorldTechnology, wall, GameMonth);
        return factor == 1 ? null : factor;
    }

    private void AdvanceFrontier(string wall, IndustryWallProject p)
    {
        var line = p.ConvertedLine;
        if (line != null)
            IndustryHardwareFactory.PrepareLine(line, GameMonth, IndustryYear, IndustryEngineeringFactor, IndustryFactoryAvailability);
        if (p.Stage is not (IndustryFrontierStage.Pilot or IndustryFrontierStage.Validation) || !FrontierTeamReady) return;
        var cfg = FrontierConfig;
        var spec = cfg.Routes[p.Route];
        double skill = FrontierExpertise(wall) * (.70 + .55 * IndustryBreakthroughFactor) *
            (1 + .35 * FrontierDomainKnowledge(wall)) / (p.RouteDifficulty * (p.SignedWallIntervalDifficulty ?? 1));
        if (p.Stage == IndustryFrontierStage.Validation && FrontierCommercial(p)) return;
        int batch = 0;
        if (p.Stage == IndustryFrontierStage.Validation)
        {
            if (spec.Hardware)
            {
                int available = line == null ? 0 : line.Capacity - line.Reserved;
                batch = Math.Min(IndustryRivalMaterialQuota, available * p.Funding / 4);
                if (batch <= 0) return;
            }
            else if (p.Validation >= cfg.ProofTarget || FrontierFlagship(p) == null && !FrontierDeploymentLive(p.Flagship)) return;
        }
        if (p.LastFundedMonth == GameMonth) return;
        float burn = FrontierBurn(p);
        if (!FrontierPay(burn, p.Stage == IndustryFrontierStage.Pilot ? "bill.pilot" : "bill.trials")) return;
        p.Spent += burn;
        p.LastFundedMonth = GameMonth;
        AttestPlayerResearchers(p.Route, _empMgr.Employees.Where(e => LeadershipFrontierShare(e) > 0));
        if (p.Stage == IndustryFrontierStage.Pilot)
        {
            double nextProof = Math.Min(cfg.ProofTarget, p.Proof + 4 * Math.Pow(p.Funding, TechRoadmap.Balance.BudgetExponent) * skill);
            if (nextProof >= cfg.ProofTarget && !ReviewPaidPlayerFrontier(p, validation: false)) return;
            p.Proof = nextProof;
            if (!p.MidpointReviewed && p.Proof >= cfg.ProofTarget * .5) {
                p.RouteDifficulty = IndustryFrontierResearch.Review(p.RouteDifficulty, FrontierCoreReview);
                p.MidpointReviewed = true;
            }
            if (p.Proof >= cfg.ProofTarget)
            {
                p.Stage = IndustryFrontierStage.Proven;
                RecordCompetitorPatent(RivalPlayer,wall);
                FrontierRecord("proof:" + wall, "event.proven." + wall);
                FrontierNotice("event.proven." + wall);
            }
            return;
        }
        p.Lots++;
        if (spec.Hardware)
        {
            line.LastBuilt = batch;
            double rent = IndustryHardwareFactory.RentIdleCapacity(line);
            if (rent > 0) _res.EarnMoney((float)rent, "industry_frontier", null, FrontierPrefix + "bill.rent");
            p.Accepted += (int)Math.Floor(batch * p.Validation / 100);
            double learning = Math.Sqrt(batch / 45.0) * skill * spec.Learning;
            double nextYield = Math.Min(cfg.CommercialYield, p.Validation + 1.55 * learning);
            if (nextYield >= cfg.CommercialYield && !ReviewPaidPlayerFrontier(p, validation: true)) return;
            p.Validation = nextYield;
        }
        else
        {
            var game = FrontierFlagship(p);
            double quality = wall == "compiler" ? 1 / (1 + (game?.TechDebt ?? 0) / 80.0) : .8 + Math.Min(.6, game.ComponentCount * .10);
            double nextProof = Math.Min(cfg.ProofTarget, p.Validation + 3.6 * Math.Pow(p.Funding, TechRoadmap.Balance.BudgetExponent) * skill * quality);
            if (nextProof >= cfg.ProofTarget && !ReviewPaidPlayerFrontier(p, validation: true)) return;
            p.Validation = nextProof;
        }
        if (FrontierCommercial(p)) FrontierNotice("ready", FrontierText("wall." + wall));
    }

    private bool FrontierShippedAheadOfBenchmark(string wall, IndustryWallProject project)
    {
        if (project.Stage != IndustryFrontierStage.Shipped || project.ShippedMonth < 0 ||
            !FrontierConfig.Routes.TryGetValue(project.Route, out var route) || route.Wall != wall) return false;

        // A wall has competing routes. A player shipment must be first across that wall,
        // with no already-established baseline or same-month competitor counted as a lead.
        string id = "frontier.wall." + wall;
        var expected = IndustryFrontierEvidence(wall, project.Route, project.ShippedMonth)[0];
        if (WorldTechnology.Receipt(id, expected.EvidenceId) != expected ||
            WorldTechnology.FirstEvidence(id) != expected) return false;
        return !Frontiers.Races.Any(race => race.Wall == wall && race.StrikeMonth >= 0 &&
            race.StrikeMonth <= project.ShippedMonth);
    }

    internal bool ShipIndustryFrontier(string wall)
    {
        if (Frontiers.Active != wall || FrontierProject(wall) is not { Stage: IndustryFrontierStage.Validation } p || !FrontierCommercial(p)) return false;
        RecordIndustryEvidence(WorldTechnology, IndustryFrontierEvidence(wall, p.Route, GameMonth));
        ReturnFrontierLine(p);
        p.Stage = IndustryFrontierStage.Shipped;
        p.ShippedMonth = GameMonth;
        SyncFrontierCeilings(Industry);
        Frontiers.Active = "";
        if (Frontiers.FirstWall.Length == 0) Frontiers.FirstWall = wall;
        FrontierRecord("shipped:" + wall, "event.shipped." + p.Route, p.FlagshipTitle);
        if (FrontierShippedAheadOfBenchmark(wall, p)) RecordIndustryMilestone("frontier:legend", FrontierLegendKey);
        if (Frontiers.CeremonyMonth < 0) CompleteIndustryChronicle();
        FrontierNotice("event.shipped." + p.Route, p.FlagshipTitle);
        return true;
    }

    private void TickIndustryEndgame()
    {
        if (!HasIndustryCampaign || GameMonth <= Frontiers.LastMonth) return;
        Frontiers.LastMonth = GameMonth;
        AdvanceRecoveryWork();
        ApplyFrontierProductionBenefits();
        CampusAwardEvidence neuralPenalty = null;
        if (IndustryWallBroken("graphics")) foreach (var game in _devMgr.ReleasedGameSources()) {
            int adoption = Frontiers.Adopted.GetValueOrDefault(game.DesktopId);
            if ((adoption & NeuralReviewPending) == 0) continue;
            _devMgr.PlayerTrust = Math.Max(0, _devMgr.PlayerTrust - 2);
            Frontiers.Adopted[game.DesktopId] = adoption & ~NeuralReviewPending;
            neuralPenalty ??= AwardGame(game, new CampusAwardFact("desk.trust", _devMgr.PlayerTrust));
        }
        if (neuralPenalty != null) RecognizeSettledAward(() => _achMgr?.TryUnlockV231("ach_ai_blurry_mess", neuralPenalty));
        SettleFrontierLicenses();
        TickFrontierRaces();
        if (FrontierProject(Frontiers.Active) is {} p) {
            AdvanceFrontier(Frontiers.Active, p);
            if (p.ConvertedLine is {} line) PostPlayerFabActivity(line);
        }
    }

    private static IndustryMilestone CopyFrontierMilestone(IndustryMilestone entry) => entry with { Names = (string[])entry.Names.Clone() };

    private static List<IndustryMilestone> SnapshotFrontierChronicle(IndustryCampaignData world) => world.Milestones
        .Take(world.Frontiers.ChronicleCount).Where(IsIndustryHighlight).Select(CopyFrontierMilestone).ToList();

    internal IReadOnlyList<IndustryMilestone> GetIndustryCompletionChronicle()
    {
        if (Frontiers.CeremonyMonth < 0) return Array.Empty<IndustryMilestone>();
        Frontiers.SignedHighlights ??= SnapshotFrontierChronicle(Industry);
        return Frontiers.SignedHighlights.Select(CopyFrontierMilestone).ToArray();
    }
    internal string IndustryCompletionTitleKey()
    {
        var f = Frontiers;
        return f.CeremonyMonth < 0 ? "" : FrontierPrefix + "legacy." + f.FirstWall + "." + f.Business + (f.Trusted ? ".trusted" : ".contested");
    }
    private void PublishFrontierSchool()
    {
        if (Frontiers.CeremonyMonth < 0 || string.IsNullOrEmpty(Frontiers.School)) return;
        string school = Frontiers.School;
        RecognizeSettledAward(() => AchievementV231Progress.RecordFrontierSchool(this, _achMgr, school));
    }

    internal bool CompleteIndustryChronicle()
    {
        if (!HasIndustryCampaign || Frontiers.CeremonyMonth >= 0 || !IndustryWallBroken(Frontiers.FirstWall)) return false;
        var f = Frontiers;
        f.CeremonyMonth = GameMonth;
        var totals = f.SectorReceipts;
        double publishing = Math.Max(totals.GetValueOrDefault("publishing"), _devMgr.ReleasedGameSources().Sum(g => (double)g.Revenue));
        double licensing = Math.Max(totals.GetValueOrDefault("licensing"), _res.EngineIncome);
        double hardware = totals.GetValueOrDefault("hardware");
        f.Business = licensing > Math.Max(publishing, hardware) ? "licensing" : hardware > publishing ? "hardware" : "publishing";
        f.Trusted = _devMgr.PlayerTrust >= 65;
        f.School = FrontierCompletionSchool(f.FirstWall);
        if (!string.IsNullOrEmpty(f.School)) f.SchoolsCompleted.Add(f.School);
        RecordIndustryMilestone("frontier:title", IndustryCompletionTitleKey());
        f.ChronicleCount = Industry.Milestones.Count;
        f.SignedHighlights = SnapshotFrontierChronicle(Industry);
        f.Signatory = StudioShares.PlayerLabel(Founder);
        PublishFrontierSchool();
        return true;
    }
}
