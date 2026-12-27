using System;
using System.Collections.Generic;
using System.Linq;

internal static class IndustryFrontierResearch
{
    // Quotes and monthly work only use completed months so company settlement order cannot change the interval.
    private static int? BreakthroughMonth(WorldTechState world, string id, int month) =>
        world?.FirstEvidence(id) is { Kind: WorldTechEvidenceKind.Actual, Month: int completed } row &&
        completed < month && row.Source is not ("shipped_product" or "shipped_software") ? completed : null;

    internal static double ArchitectureWallDifficulty(WorldTechState world, TechProposal wall, int month)
    {
        if (wall == null || wall.Stage <= 0) return 1;
        int? latest = BreakthroughMonth(world, "industry.wall." + TechRoadmap.Walls[wall.Stage - 1].Id, month);
        // For the first wall only, the campaign start is the beginning of the observed interval.
        int? earlier = wall.Stage == 1 ? 0 : BreakthroughMonth(world, "industry.wall." + TechRoadmap.Walls[wall.Stage - 2].Id, month);
        return IntervalDifficulty(earlier, latest);
    }

    internal static double FrontierWallDifficulty(WorldTechState world, string wall, int month)
    {
        // Frontier routes can be attempted in any order. Once the target has a world origin,
        // use only the breakthroughs before that origin for subsequent implementers.
        string target = "frontier.wall." + wall;
        int cutoff = BreakthroughMonth(world, target, month) ?? month;
        var prior = TechRoadmap.Walls.Select(w => "industry.wall." + w.Id)
            .Concat(FrontierBalance.Walls.Where(w => w != wall).Select(w => "frontier.wall." + w))
            .Select(id => BreakthroughMonth(world, id, cutoff))
            .Where(done => done.HasValue).OrderByDescending(done => done).Take(2).ToArray();
        return prior.Length == 2 ? IntervalDifficulty(prior[1], prior[0]) : 1;
    }

    private static double IntervalDifficulty(int? earlier, int? latest)
    {
        if (earlier is not int start || latest is not int end || end < start) return 1;
        var balance = TechRoadmap.Balance;
        double deviation = 1 - (end - start) / (double)balance.WallIntervalReferenceMonths;
        double limit = balance.WallIntervalMaxAdjustment;
        return 1 + Math.Clamp(deviation * balance.WallIntervalDifficultyWeight, -limit, limit);
    }

    internal static double Visibility(int month) => month < 120 ? .80 : month < 480 ? .45 : .15;
    internal static double TeardownTarget(double follower, double leader, double visibility) =>
        follower + Math.Max(0, leader - follower) * Math.Clamp(visibility, 0, 1);
    internal static double DiffuseDefects(double rival, double player, double reference, double floor, double seniorShare, bool sharedFoundry)
    {
        if (rival <= player || reference <= 0) return Math.Max(floor, rival);
        double gap = (rival - player) / reference;
        double rate = (.20 * Math.Clamp(seniorShare, 0, 1) + (sharedFoundry ? .015 : 0)) * gap;
        return Math.Max(Math.Max(floor, player), rival * (1 - Math.Min(.06, rate)));
    }

    internal static double InitialDifficulty(int seed, string route, double sigma)
    {
        uint hash = unchecked((uint)seed ^ 2166136261u);
        foreach (char c in route) hash = unchecked((hash ^ c) * 16777619u);
        // Two independent uniform draws from the project seed for one Box–Muller draw.
        var rng = new Random(unchecked((int)hash));
        double z = Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
        return Math.Clamp(1 + sigma * z, .55, 1.80);
    }
    internal static double Review(double difficulty, double narrowing) => 1 + (difficulty - 1) * (1 - narrowing);
}

public partial class GameManager
{
    // Called on a completed transfer of a senior process engineer to a known rival.
    internal void RecordIndustryProcessDeparture(string buyer, int companyHeadcount)
    {
        if (!HasIndustryCampaign || companyHeadcount <= 0 || !MarketRivals.Firms.Any(f => f.Name == buyer && IndependentRival(f))) return;
        var shares = IndustryTech.DepartedProcessShare;
        shares[buyer] = Math.Min(1, shares.GetValueOrDefault(buyer) + 1d / companyHeadcount);
    }

    private void SettleIndustryProcessTransfer()
    {
        var tech = IndustryTech;
        var e = Engineering;
        // Compare firms on the same process node. Separate node histories survive new generations.
        foreach (var node in e.WaferStarts.Keys.Concat(e.FoundryStarts.Keys).Distinct().Order()) {
            double reference = HardwareEngineeringPhysics.Density(node, 0, false, false, 1);
            double player = HardwareEngineeringPhysics.Density(node, e.WaferStarts.GetValueOrDefault(node), false, false, tech.YieldMultiplier);
            double starts = e.FoundryStarts.GetValueOrDefault(node);
            bool ordered = starts > tech.ObservedFoundryStarts.GetValueOrDefault(node);
            if (ordered) {
                tech.FirstSharedProduction.TryAdd(node, GameMonth);
                tech.ObservedFoundryStarts[node] = starts;
            }
            bool supplier = (ordered || e.ContractActive(GameMonth, node)) && tech.FirstSharedProduction.TryGetValue(node, out int first) && GameMonth - first >= 24;
            foreach (var firm in MarketRivals.Firms.Where(IndependentRival).OrderBy(f => f.Name, StringComparer.Ordinal)) {
                string key = node + "/" + firm.Name;
                double prior = tech.RivalDefects.GetValueOrDefault(key, reference);
                tech.RivalDefects[key] = IndustryFrontierResearch.DiffuseDefects(prior, player, reference,
                    HardwareEngineeringBalance.Get("dMin"), tech.DepartedProcessShare.GetValueOrDefault(firm.Name), supplier && firm.Asset != "foundry");
            }
        }
        tech.DepartedProcessShare.Clear();
    }

    internal double IndustryRivalProcessYieldFactor(string firm, int node)
    {
        if (!HasIndustryCampaign || !IndustryTech.RivalDefects.TryGetValue(node + "/" + firm, out var density)) return 1;
        double reference = HardwareEngineeringPhysics.Density(node, 0, false, false, 1);
        return Math.Clamp(Math.Exp(.12 * (reference - density)), 1, 1.35);
    }

    private double FrontierCoreReview => LeadershipReviewCorrection;

    private double FrontierDomainKnowledge(string wall)
    {
        var tech = IndustryTech;
        var portfolio = Industry.Portfolio?.Closed;
        int firstPortfolioClose = portfolio is { Length: > 0 } history ? history[0].CloseMonth : int.MaxValue;
        double budget = tech.RecentFunding.Where(r=>r.Month<firstPortfolioClose).Sum(r => wall switch {
            "silicon" => r.Process, "memory" => r.Architecture, "compiler" => r.Compiler,
            _ => (r.Architecture + r.Compiler) / 2 });
        string domain = WorldTechCatalog.BuiltIn.Find("frontier.wall." + wall)?.Domain ?? PortfolioArchitecture;
        if (portfolio is {} closes)
            budget += closes.SelectMany(c=>c.Domains).Where(d=>d.DomainId==domain).Sum(d=>ResearchNumber(d.EffectiveInvestment));
        double seniority = _empMgr.Employees.Count(e => e.CanMentor || e.IsChiefArchitect) / (double)Math.Max(1, FrontierCrew);
        double deliveries = wall switch {
            "silicon" or "memory" => tech.ManufacturedUnits / 1_000_000d,
            "compiler" => tech.ToolchainFlagships / 3d,
            _ => _devMgr.ReleasedGameSources().Count(GameDevManager.UsesFullProduction) / 8d };
        double sedimentation = IndustryEndlessRuleEnabled("retirement") ? 1 : 1.25;
        return Math.Min(1, sedimentation * (.55 * Math.Min(1, budget / (36 * 16000)) + .25 * seniority + .20 * Math.Min(1, deliveries)));
    }

    private static string FrontierTradeoff(string wall) => wall switch {
        "silicon" => Loc.UiText("硅光降低功耗并缓解渲染带宽压力。光电封装更贵，良率受温漂影响，最初两年无法用于掌机。碳基保留旧主板，试产报废更多。", "Optical links cut heat and relieve rendering bandwidth pressure. Packaging costs rise, yield varies with temperature, and portable designs need two years to qualify. Carbon keeps the board but scraps more pilot wafers."),
        "memory" => Loc.UiText("存算一体减少数据搬运。精度校验消耗 11% 算力；前 30 个月重写工具链，异构编译可缩短迁移。", "In-memory computing cuts data movement. Precision checks consume 11% of throughput. The first 30 months require toolchain rewrites, shortened by a verified compiler."),
        "compiler" => Loc.UiText("形式化验证提高调度效率，减少内核崩溃。规约使前期工时增加 16%，游戏逻辑仍需测试。", "Verified scheduling improves throughput and kernel stability. Specifications add 16% to remaining work and gameplay logic still needs testing."),
        _ => Loc.UiText("神经渲染缩减美术工时，推理争用显存带宽。硅光缓解争用；无足够带宽的高负载作品会损失画质与口碑。", "Neural rendering cuts art labor but competes for memory bandwidth. Optical links relieve contention. Overloaded releases lose visual quality and player trust.")
    };

    internal static readonly string[] FrontierSchoolIds = ["indie", "foundry", "tools", "value", "store", "integrated"];
    private static string FrontierSchoolName(string id) => id switch {
        "indie" => Loc.UiText("精品独立艺术派", "Independent studio"),
        "foundry" => Loc.UiText("硅谷硬核制造派", "Semiconductor manufacturer"),
        "tools" => Loc.UiText("工具链标准制定派", "Toolchain standard setter"),
        "value" => Loc.UiText("蓝海性价比派", "Value hardware and first-party games"),
        "store" => Loc.UiText("开放数字渠道派", "Open digital distributor"),
        _ => Loc.UiText("垂直整合派", "Vertically integrated studio")
    };

    private static string FrontierSchoolBasis(string id) => id switch {
        "indie" => Loc.UiText("小团队发售评分至少 75 且已回本的作品，积累图形研发经验。", "Small teams build graphics experience by shipping profitable games rated at least 75."),
        "foundry" => Loc.UiText("制程成熟度、设备出货或代工收入推动硅基和内存研究。", "Process maturity, equipment shipments and foundry receipts advance silicon and memory research."),
        "tools" => Loc.UiText("编译器成熟度、引擎客户和技术版税推动异构编译研究。", "Compiler maturity, engine customers and technology royalties advance heterogeneous compilation."),
        "value" => Loc.UiText("平价掌机销量与高分盈利作品推动内存和图形研究。在自家掌机上卖出高分第一方作品，可在首破这两道墙时签署蓝海流派。", "Affordable handheld sales and profitable hits advance memory and graphics research. Selling a well-reviewed first-party title on your handheld qualifies either breakthrough for the value school."),
        "store" => Loc.UiText("经营开放商店，积累用户和游戏库，为编译器提供 SDK 验证渠道。", "An operating open store builds an audience and library for compiler SDK validation."),
        _ => Loc.UiText("自研 ASIC 出货、自有工具链旗舰和盈利作品共同推动四道终局墙。", "Shipping custom ASICs, internal-toolchain flagships and profitable games advances all four frontiers.")
    };

    private double FrontierSoftwareCustomers => OsProduct.Release == null ? 0 : Empire.Products.Where(p => !p.Frozen && p.LastSales > 0).Sum(p => p.Users);

    private static bool FrontierAffordableHandheld(IndustryHardwareProduct device) => device.Blueprint.Form == IndustryDevice.Handheld &&
        device.Blueprint.Price <= IndustryHardwareDesign.Envelope(IndustryDevice.Handheld).Price;

    private bool FrontierValueCatalogue => _devMgr.ReleasedGameSources().Any(game =>
        GameDevManager.UsesFullProduction(game) && game.ReleaseReviewScore >= 75 && game.Sales > 0 &&
        game.PlatformTarget?.Own == true && Hardware.Products.Any(device => FrontierAffordableHandheld(device) &&
            device.PlayerUnits > 0 && RunsOn(game.PlatformTarget, device)));

    private IEnumerable<(string Id, double Score)> FrontierSchools()
    {
        var works = _devMgr.ReleasedGameSources().Where(GameDevManager.UsesFullProduction).ToArray();
        double hits = Math.Min(1, works.Count(g => g.Revenue > g.DevelopmentCost && g.ReleaseReviewScore >= 75) / 4d);
        double fabs = Math.Min(1, IndustryTech.ProcessMaturity / 80) * Math.Min(1, Math.Log10(1 + Hardware.ShippedUnits + Frontiers.FoundryReceipts / 8) / 5);
        double tools = Math.Min(1, IndustryTech.CompilerMaturity / 75) * Math.Min(1,
            (_competitor.OperatingStudios.Count(s => s.HasPlayerEngine) + IndustryTech.TotalRoyalties / 250000d + Math.Log10(1 + FrontierSoftwareCustomers)) / 4);
        double valueUnits = Hardware.Products.Where(FrontierAffordableHandheld).Sum(p => (double)p.PlayerUnits);
        double store = Distribution.Platform == "open" && CommerceOperating("store") ? Math.Min(1, Math.Log10(1 + Distribution.Accounts) / 4) : 0;
        yield return ("indie", hits * Math.Min(1, 10d / Math.Max(1, FrontierCrew)));
        yield return ("foundry", fabs);
        yield return ("tools", tools);
        yield return ("value", Math.Sqrt(hits * Math.Min(1, valueUnits / 20000)));
        yield return ("store", store * (.75 + .25 * IndustryCommerceModel.LockIn(Distribution)));
        double integration = Hardware.Products.Any(p => p.Blueprint.Asic && p.ShippedUnits > 0) && IndustryTech.ToolchainFlagships > 0 ? 1 : 0;
        yield return ("integrated", integration * Math.Pow(fabs * hits * Math.Min(1, IndustryTech.ToolchainFlagships / 3d), 1d / 3));
    }

    private static bool FrontierSchoolSupports(string wall, string school) => school == "integrated" || wall switch {
        "graphics" => school is "indie" or "value", "compiler" => school is "tools" or "store",
        "silicon" => school == "foundry", "memory" => school is "foundry" or "value", _ => false };

    private string FrontierCompletionSchool(string wall)
    {
        var schools = FrontierSchools().Where(s => s.Score > 0).ToArray();
        if (schools.Any(s => s.Id == "integrated")) return "integrated";
        string delivery = FrontierProject(wall)?.Flagship;
        string specialist = wall switch {
            "compiler" when delivery == "@store" => "store",
            "compiler" when delivery is "@software" or "@licensees" => "tools",
            "memory" or "graphics" when FrontierValueCatalogue => "value",
            _ => "" };
        return schools.OrderByDescending(s => s.Id == specialist).ThenByDescending(s => FrontierSchoolSupports(wall, s.Id))
            .ThenByDescending(s => s.Score).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault().Id ?? "";
    }

    private double FrontierSpecialistReadiness(string wall)
    {
        double knowledge = FrontierDomainKnowledge(wall);
        double engineering = Math.Min(1, IndustryTech.WallsCleared / 5d);
        return engineering * FrontierSchools().Where(s => FrontierSchoolSupports(wall, s.Id)).Max(s => s.Score) * 110 + 20 * knowledge;
    }
}
