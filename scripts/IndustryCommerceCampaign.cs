using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private IndustryCommerceState Distribution => Industry.Commerce ??= new();
    private IndustryCommerceTrial CommerceTrial(string id) => Distribution.Trials.GetValueOrDefault(id);
    private bool CommerceOperating(string id) => CommerceTrial(id) is { Joined: >= 0, Paused: false, Failed: < 0 } t &&
        t.LastOperated >= Math.Max(GameMonth - 1, Distribution.LastMonth) && t.LastOperated >= t.Joined &&
        CommerceTrialTechnologyAllows(id);

    private bool CommerceTrialTechnologyAllows(string id) => id is not ("f2p" or "subscription" or "cloud") ||
        CommerceWindow(IndustryCommerceConcept.All.First(idea => idea.Id == id));

    private bool CommerceWindow(IndustryCommerceConcept idea) => idea.Id switch
    {
        "royalty" => WorldTechnology.IsAvailable("media.Cartridge"),
        "expansion" => EraFollowup(PostReleaseType.Expansion),
        "store" => DigitalStoreAvailable,
        "f2p" => EraFreeToPlay && DigitalPaymentsAvailable,
        "subscription" => SubscriptionAvailable,
        "cloud" => EraOnline && WorldTechnology.IsAvailable("virt"),
        _ => false
    };
    private bool CommerceFormatAvailable(string id) => id switch
    {
        "cartridge" => WorldTechnology.IsAvailable("media.Cartridge"),
        "disc" => WorldTechnology.IsAvailable("media.Disc"),
        "download" => DigitalStoreAvailable,
        _ => false
    };
    private bool CommerceHasGpuCluster => _serverMgr?.CurrentTier == ServerTier.Cloud ||
        _serverMgr?.CurrentTier == ServerTier.Enterprise && Industry.Hardware.Products.Any(p => p.ShippedUnits > 0 &&
            (p.Blueprint.Form == IndustryDevice.GraphicsCard || p.Blueprint.Accelerator is IndustryAccelerator.Graphics or IndustryAccelerator.Tensor));
    private IEnumerable<IndustryHardwareProduct> CommerceConsoles => Industry.Hardware.Products.Where(p =>
        p.Blueprint.Form is IndustryDevice.Home or IndustryDevice.Handheld);
    private double CommerceInstalls => CommerceConsoles.Sum(p => (double)p.PlayerUnits);
    private double CommerceCapacity => Math.Max(0, (_serverMgr?.ForecastCommerceCapacity ?? 0) -
        SoftwareHostedUnits(SoftwarePlayerOwner, GameMonth));

    // Consumed by hardware quote/settlement. The hardware blueprint owns chip BOM, B2B, firmware and bundle controls.
    internal double IndustryCommerceServiceStrength => CommerceServiceStrength(HasIndustryCampaign ? Distribution.Protection : "none");
    private double CommerceServiceStrength(string protection) => HasIndustryCampaign && protection == "service" && CommerceCapacity > 0 &&
        (CommerceOperating("store") || CommerceOperating("f2p")) ? Math.Clamp(.25 + IndustryCommerceModel.LockIn(Distribution) * .75, 0, 1) : 0;
    internal bool IndustryCommerceDrmActive => HasIndustryCampaign && Distribution.Protection == "drm";
    internal double IndustryCommerceHardwareDemand {
        get {
            if (!HasIndustryCampaign) return 1;
            var s = Distribution;
            double shelves = 1 - .60 * s.RetailPressure;
            return s.RetailPressure >= .65 && s.Fee > 30 ? shelves * .45 : shelves;
        }
    }
    internal double IndustryCommerceSubsidy => HasIndustryCampaign && CommerceOperating("royalty") ? .10 : 0;

    // An active rival compute breakthrough can bypass an open storefront. Licensed access,
    // a protected response, or a proven streaming operation keeps that distribution route open.
    private bool CommerceComputeBypass => Distribution.Platform == "open" && IndustryEndlessRuleEnabled("rivals") &&
        !IndustryWallBroken("silicon") && !IndustryWallBroken("memory") &&
        !(CommerceTrial("cloud") is { Proven: >= 0, Paused: false, Failed: < 0 } cloud && cloud.LastOperated >= GameMonth - 1 &&
          CommerceHasGpuCluster && CommerceCapacity >= 20) &&
        Frontiers.Races.Any(r => r.StrikeMonth >= 0 && r.Wall is "silicon" or "memory" or "graphics" &&
            GameMonth > r.ProtectionUntil && r.Response != "license" && (r.Pivot.Length == 0 || !IndustryWallBroken(r.Pivot)) &&
            ActiveFrontierRival(r) != null);

    private bool CommerceListed(GameProject p) => CommerceListed(Distribution, p);

    private static bool CommerceListed(IndustryCommerceState state, GameProject p) =>
        IndustryCommerceModel.Compatible(state.Platform, p.Platform) && (state.Platform != "closed" || p.PlatformTarget?.Own != false);

    private string CommerceMedium(GameProject p) => p.Platform switch {
        Platform.PC => "pc", Platform.Mobile => "mobile", _ => Distribution.Media.GetValueOrDefault(p.DesktopId, Distribution.Format)
    };
    private static string CommerceMedium(IndustryHardwareBlueprint device) => device.Medium switch {
        IndustryMedium.Cartridge => "cartridge", IndustryMedium.Disc => "disc", _ => "download"
    };
    private double CommerceFormatReach(string medium)
    {
        double installs = CommerceInstalls;
        if (installs == 0) return 1;
        double matched = CommerceConsoles.Where(p => CommerceMedium(p.Blueprint) == medium).Sum(p => (double)p.PlayerUnits);
        return matched / installs;
    }

    // Pure multiplier for the parent's QuoteSalesMonth call, including launch and the long tail.
    internal double IndustryCommerceSalesFactor(GameProject project, List<GameSalesFactor> adjustments = null, StudioGameSeller seller = null, PriceModel? saleModel = null, double? salePrice = null, int? settlementMonth = null)
    {
        if (!HasIndustryCampaign || project == null || !GameDevManager.IsMarketEdition(project) ||
            !CommerceFormatAvailable(Distribution.Format) && Distribution.Trials.Count == 0) return 1;
        var s = Distribution;
        bool console = project.Platform is Platform.Console or Platform.All;
        string medium = CommerceMedium(project);
        bool own = seller == null;
        bool free = (saleModel ?? project.PriceModel) == PriceModel.Free;
        bool store = seller?.Game.Distribution?.Model?.SystemId == null && CommerceOperating("store") && CommerceListed(project) && F02StoreListed(project, seller?.Owner, F02Player) &&
            (own || Distribution.Platform == "open" || seller.Game.Distribution?.Model?.ProductId > 0);
        double protectedShare = console ? CommerceConsoles.Where(p => p.Blueprint.SecurityChip && CommerceMedium(p.Blueprint) == medium)
            .Sum(p => (double)p.PlayerUnits) / Math.Max(1, CommerceInstalls) : 0;
        double digital = store ? Math.Clamp(s.LastShare, 0, 1) * (project.Platform == Platform.All ? .5 : 1) : 0;
        if (store && s.Platform == "closed") {
            // Exclusivity covers the firm's installed consoles, a subset of an edition's whole console market.
            double editionMarket = Math.Max(5000, project.Market?.Demand ?? project.Sales);
            digital *= Math.Min(1, CommerceInstalls / editionMarket);
        }
        double physical = console && project.PlatformTarget == null ? .65 + .35 * CommerceFormatReach(medium) : 1;
        double retail = digital + (1 - digital) * physical * (1 - s.RetailPressure * .32);
        // TargetReach already applies medium, title protection and regional price to the installed-player ceiling.
        string protection = GameTradeProtection(project, seller);
        double piracy = project.PlatformTarget != null || free ? 0 : IndustryCommerceModel.Piracy(medium, protection, CommerceServiceStrength(protection)) * (1 - .72 * protectedShare);
        if (piracy > 0) piracy = WeightedPricePiracy(project, piracy, salePrice ?? project.OriginalListPrice, settlementMonth ?? GameMonth);
        if (own && Empire.Has(EmpireKind.Legal) && Empire.LegalTutor) piracy *= Empire.Community switch { 1=>.86,2=>.75,3=>.50,_=>1 };
        double response = !free && protection == "drm" ? .85 : 1;
        if (CommerceOperating("subscription") && store && !free) response *= 1 - .26 * digital;
        if (free && project.OnlineServices && CommerceOperating("f2p") && project.Platform == Platform.Mobile) response *= 1.22;
        if (own && CommerceOperating("expansion") && CommerceExpansionMedium(project)) {
            var additions = CommerceAddons(project);
            int packs = additions.Count(p => p.PostRelease == PostReleaseType.Expansion);
            int skins = additions.Count(p => p.PostRelease == PostReleaseType.SkinDLC && p.SuggestedPrice > 0);
            if (packs > 0 && project.MonthsOnMarket > 6) response *= 1.15;
            response *= 1 - .06 * Math.Clamp(skins - packs - 1, 0, 4);
        }
        double channel = (retail + digital * (1 + .18 * IndustryCommerceModel.LockIn(s))) * (own ? 1 + .08 * Empire.LockIn + .04 * (Empire.Find(EmpireKind.Store)?.Knowledge ?? 0) : 1);
        double raw = channel * (1 - piracy) * response;
        double capped = Math.Clamp(raw, .32, 1.45);
        void Audit(string key, double factor) { if (factor != 1) adjustments?.Add(new(key, factor)); }
        Audit("retail", channel);
        Audit("piracy", 1 - piracy);
        Audit("response", response);
        Audit("commerce_cap", capped / raw);
        return capped;
    }

    private bool CommerceExpansionMedium(GameProject p)
    {
        var target = p.PlatformTarget;
        var medium = target?.Specification?.Medium;
        if (medium == null && target is { Own: false }) medium = RivalModel(target)?.Medium;
        return medium is { } known ? known != IndustryMedium.Cartridge :
            p.Platform != Platform.Console || CommerceMedium(p) != "cartridge";
    }

    private static bool CommerceMicrotransactions(GameProject p) => GameReleasePricing.PlanAt(p, p.Market, int.MaxValue) is
        { Model: PriceModel.Free, MonetizationIntensity: > 0 } && ServerData.HostingRequested(p);
    private static bool CommerceMicrotransactions(CommerceGame sale) => sale.Model == PriceModel.Free && ServerData.HostingRequested(sale.Product);
    private GameProject[] CommerceAddons(GameProject game) => _devMgr.Projects.Concat(_devMgr.CompletedProjects)
        .Where(p => p.IsReleased && p.BaseProject == game).DistinctBy(p => p.DesktopId).ToArray();

    internal float CommerceReleasePress(GameProject game)
    {
        if (!HasIndustryCampaign || game == null || !GameDevManager.IsMarketEdition(game)) return 0;
        int points = game.PriceModel == PriceModel.BuyToPlay && (game.CopyProtection ?? Distribution.Protection) == "drm" ? 5 : 0;
        if (CommerceOperating("f2p") && CommerceMicrotransactions(game)) points += 6;
        return -points;
    }

    private void ReportCommerceBacklash(string reason, GameProject game, int points)
    {
        string id = $"commerce.press.{reason}/{game.DesktopId}";
        if (Industry.Milestones.Any(m => m.Id == id)) return;
        string key = "press." + reason;
        RecordIndustryMilestone(id, CommercePrefix + key, game.Name);
        game.FanSatisfaction = Math.Max(.2f, game.FanSatisfaction - points / 100f);
        if (reason == "drm") _devMgr.PlayerTrust = Math.Max(0, _devMgr.PlayerTrust - points / 2f);
        _competitor.PushNews("", CommerceText(key, game.Name), CommerceText("headline"), WorkspaceUi.Warn);
    }

    private sealed record CommerceGame(GameProject Product, int Buyers, GameSalesReceipt Receipt, bool Expansion, double? ServicedSessions = null)
    {
        internal PriceModel Model => Receipt?.Pricing?.Model ?? Product.PriceModel;
    }
    private sealed record CommerceRivalGame(AIStudio Owner, AIStudio.AIGameRelease Release, double Buyers);
    private sealed record CommerceMarket(CommerceGame[] Games, CommerceRivalGame[] Rivals, double Capacity, double Installs,
        double ConsoleBuyers, double MarketSize, bool Closing = false);

    private CommerceMarket ReadCommerceMarket()
    {
        // The previous month's receipts are closed regardless of whether this tick runs before or after sales.
        int closed = GameMonth - 1;
        var expanded = _devMgr.Projects.Concat(_devMgr.CompletedProjects).Where(x => x.IsReleased && x.PostRelease == PostReleaseType.Expansion && x.BaseProject != null)
            .Select(x => x.BaseProject).ToHashSet();
        var games = _devMgr.ReleasedGameSources().Select(p => {
            var sale = p.Market?.Receipts.LastOrDefault(r => r.Month == closed);
            return new CommerceGame(p, sale?.Units ?? 0, sale, expanded.Contains(p) && CommerceExpansionMedium(p));
        }).ToArray();
        var rivals = new List<CommerceRivalGame>();
        foreach (var studio in _competitor.Studios)
        {
            if (!studio.IsOperating || studio.IsAcquired || _victoryMgr != null && ControlsCorporateStudio(studio)) continue;
            foreach (var release in studio.Releases)
            {
                var receipt = release.MarketSales?.Account.Receipts.LastOrDefault(r => r.Month == closed);
                int buyers = receipt?.StudioChannel?.Generic ?? receipt?.Units ?? 0;
                if (buyers > 0) rivals.Add(new(studio, release, buyers));
            }
        }
        double consoles = games.Where(g => g.Product.Platform is Platform.Console or Platform.All).Sum(g => (double)g.Buyers);
        double marketSize = Math.Max(5000, games.Sum(g => (double)g.Buyers) + rivals.Sum(r => r.Buyers));
        return new(games, rivals.ToArray(), CommerceCapacity, CommerceInstalls, consoles, marketSize);
    }

    private bool CommerceReady(string id, CommerceMarket m) =>
        CommerceReady(id, m, Distribution, CommerceOperating("store"));

    private bool CommerceReady(string id, CommerceMarket m, IndustryCommerceState state, bool storeOperating) => id switch {
        "royalty" => m.Installs > 0 || m.Games.Any(g => g.Product.Platform is Platform.Console or Platform.All),
        "expansion" => m.Games.Any(g => g.Expansion),
        "store" => m.Capacity > 0 && (state.Platform == "open" || m.Installs > 0) &&
            m.Games.Any(g => CommerceListed(state, g.Product)),
        "f2p" => m.Capacity > 0 && m.Games.Any(CommerceMicrotransactions),
        "subscription" => m.Capacity > 0 && storeOperating && state.Accounts >= 100 &&
            m.Games.Count(g => CommerceListed(state, g.Product)) >= 3,
        "cloud" => CommerceHasGpuCluster && m.Capacity >= 20 && m.Games.Length > 0,
        _ => false
    };

    private double CommerceSwitchCost(IndustryCommerceConcept idea)
    {
        if (!EntrantDigitalChannel(idea.Id)) return idea.Setup;
        var f = EmpireContext();
        return CommerceSwitchQuote(idea, f.PhysicalRevenue, f.TotalRevenue);
    }

    private void BeginRivalTransition(string id,AIStudio studio){
        if (id is not ("store" or "subscription")) return;
        if (MarketRivals.Firms.Find(r=>r.Name==studio.Name) is {} firm){firm.EmpireCliffUntil=GameMonth+15;firm.EmpireCliffCut=studio.IsListed?.41:.205;}
    }
    private static double CommerceRivalSwitchCost(IndustryCommerceConcept idea, AIStudio studio, IndustryRivalFirm firm)
    {
        double retail = firm?.EntrantRetailGross ?? 0;
        return CommerceSwitchQuote(idea, Math.Max(0, retail / 3),
            Math.Max(1, retail + Math.Max(0, studio.LastQuarterRevenue)) / 3, minimumRevenue: 1d / 3);
    }

    private bool JoinIndustryCommerce(IndustryCommerceConcept idea)
    {
        var t = CommerceTrial(idea.Id);
        if (t?.Failed >= 0) t = null;
        if (!HasIndustryCampaign || t?.Joined >= 0 || !CommerceWindow(idea) || !CommerceReady(idea.Id, ReadCommerceMarket())) return false;
        double investment = CommerceSwitchCost(idea);
        if (GovernanceCash < investment || !_res.SpendMoney((float)investment, "publishing", null, "industry.commerce.cash.setup")) return false;
        if (t == null) Distribution.Trials[idea.Id] = t = new() { Started = GameMonth, Pioneer = IndustryCommerceModel.Player, QuarterNet = -investment, Quarter = GameMonth / 3 };
        t.Joined = GameMonth;
        if (idea.Id is "subscription" or "store") {
            ApplyCommerceTransitionTerms(t, _devMgr.IsListed);
            Distribution.RetailPressure = CommerceTransitionPressure(Distribution.RetailPressure, investment, idea.Setup);
        }
        RecordIndustryMilestone("commerce.join." + idea.Id, "industry.commerce.join." + idea.Id);
        return true;
    }

    private void TickIndustryCommerce()
    {
        var s = Distribution;
        if (!HasIndustryCampaign || GameMonth <= s.LastMonth) return;
        s.LastMonth = GameMonth;
        if (s.Trials.Count == 0 && !MarketRivals.Firms.Any(f => f.CounterProduct != null) &&
            !IndustryCommerceConcept.All.Any(CommerceWindow)) return;
        // New trials start this month. Only existing trials can operate or gather evidence from closed receipts.
        var eligible = IndustryCommerceConcept.All.Where(idea => CommerceTrialTechnologyAllows(idea.Id)).ToArray();
        bool operate = false, assess = false;
        foreach (var idea in eligible) {
            if (CommerceTrial(idea.Id) is not { Failed: < 0 } trial) continue;
            operate |= trial.Joined >= 0 && trial.Joined < GameMonth;
            assess |= trial.Proven < 0 && CommerceRivalEvidenceDue(trial);
        }
        bool closeCounter = MarketRivals.Firms.Any(f => f.CounterProduct is { } p && p.Launched < GameMonth);
        // Take the receipt snapshot before counter-product fees, and expand it for rivals after they clear.
        var market = operate || assess || closeCounter ? ReadCommerceMarket() : null;
        var counterMarket = closeCounter ? CloseCounterProductMarket(market) : null;
        var capacity = new FixF18CapacityBudget(_serverMgr?.ClosedCommerceCapacity ?? 0);
        double streamReserve = eligible.Any(idea => idea.Id == "cloud") &&
            CommerceTrial("cloud") is { Paused: false, Failed: < 0, Joined: >= 0 } stream &&
            stream.Joined < GameMonth && CommerceHasGpuCluster
            ? Math.Floor(capacity.Remaining * Math.Clamp(s.F18StreamReservePercent, 0, 100) / 100) : 0;
        s.F18CapacityUsed.Clear();
        int deliveryReserve = s.B01ReserveStoreDelivery(capacity, streamReserve, GameMonth);
        var rivalMarket = assess ? CompetitorCommerceMarket(market) : null;
        var releases = market == null ? _devMgr.ReleasedGameSources() : market.Games.Select(g => g.Product);
        foreach (var product in releases)
            if (product.Platform is Platform.Console or Platform.All) s.Media.TryAdd(product.DesktopId, s.Format);
        s.LastFeeIncome = s.LastTrafficCost = 0;
        foreach (var idea in eligible) {
            var t = CommerceTrial(idea.Id) ?? StartCommerceRival(idea);
            if (t == null || t.Failed >= 0) continue;
            bool proven = t.Proven >= 0;
            if (t.Joined >= 0 && t.Joined < GameMonth) OperateIndustryCommerce(idea, t, market with { Capacity = capacity.Available(idea.Id, streamReserve), Closing = true }, counterMarket, capacity);
            if (!proven && CommerceRivalEvidenceDue(t)) AssessCommerceRival(idea, t, rivalMarket);
            if (!proven && t.Proven >= 0) {
                RecordIndustryRivalInnovation(idea.Id);
                RecordIndustryMilestone("commerce.proof." + idea.Id, "industry.commerce.proof." + idea.Id);
                _competitor.PushNews("", CommerceText("proof." + idea.Id), CommerceText("headline"), WorkspaceUi.Accent);
                ShowToast(CommerceText("headline"), CommerceText("proof." + idea.Id), WorkspaceUi.Accent);
            }
            ApplyQuarterlyCommerceFollower(idea,t);
        }
        bool live = CommerceOperating("store") && CommerceTrial("store").LastOperated == GameMonth;
        s.B01OpenStoreDelivery(GameMonth, live ? deliveryReserve + capacity.Remaining : 0);
        CloseCommerceStoreState(s, live, IndustryCommerceDrmActive);
        RecordIndustryStoreCommission(live ? s.Fee / 100.0 : 0);
    }

    private void ApplyCommerceTransitionTerms(IndustryCommerceTrial trial, bool listed)
    {
        trial.CliffUntil = GameMonth + 15;
        trial.CliffCut = .41 * (listed ? 1 : .5);
    }

    private static double CommerceTransitionPressure(double current, double investment, double setup) =>
        Math.Clamp(current + Math.Min(.5, (investment - setup) / 3600000), 0, .95);

    private static void CloseCommerceStoreState(IndustryCommerceState s, bool live, bool drm)
    {
        if (!live) { s.LastShare = 0; s.Accounts *= .975; s.Entitlements *= .975; }
        double retailTarget = live ? Math.Min(.95, .20 + s.LastShare * .55 + (drm ? .12 : 0)) : 0;
        s.RetailPressure += Math.Clamp(retailTarget - s.RetailPressure, -.05, .07);
    }

    private IndustryCommerceTrial StartCommerceRival(IndustryCommerceConcept idea)
    {
        if (!CommerceWindow(idea) || FindCompetitorChannelOrder(idea.Id,-1) is not {} order ||
            !ExecutableChannelOrder(order,out var studio,out _,out double cost) || studio.Money < 3 * cost) return null;
        BeginRivalTransition(idea.Id,studio);
        studio.PostCash(-(float)cost, StudioCashKind.Expense, idea.Id);
        return Distribution.Trials[idea.Id] = new() { Pioneer = order.Company, Started = GameMonth, QuarterNet = -idea.Setup, Quarter = GameMonth / 3 };
    }

    private bool CommerceRivalEvidenceDue(IndustryCommerceTrial trial) =>
        trial.Pioneer != IndustryCommerceModel.Player && trial.Started < GameMonth;

    private void AssessCommerceRival(IndustryCommerceConcept idea, IndustryCommerceTrial t, CommerceMarket m)
    {
        var studio = _competitor.Studios.FirstOrDefault(s => s.Name == t.Pioneer && s.IsOperating);
        bool funded = studio != null && studio.Money >= idea.Monthly;
        double customers = funded ? m.Rivals.Where(r => r.Owner == studio).Sum(r => r.Buyers) * Math.Min(.50, (GameMonth - t.Started) / 48.0) : 0;
        // Existing AI release turnover supplies the evidence. Only the incremental operating costs are booked here.
        if (funded) studio.PostCash(-(idea.Monthly), StudioCashKind.Expense, idea.Id);
        double income = customers * 2;
        if (idea.Id == "royalty")
        {
            var ledger = FindRivalFirm(t.Pioneer)?.GameMediaIncome?.Read(GameMonth - 1);
            income = ledger?.MediaFees ?? 0;
            customers = ledger?.LicensedCopies ?? 0;
        }
        IndustryCommerceModel.RecordEvidence(t, GameMonth, income, idea.Monthly, customers / m.MarketSize, funded);
    }

    private void ApplyQuarterlyCommerceFollower(IndustryCommerceConcept idea, IndustryCommerceTrial trial)
    {
        if (!CommerceWindow(idea) || GameMonth % 3 != 0 || FindCompetitorChannelOrder(idea.Id,trial.Started) is not {} order ||
            !ExecutableChannelOrder(order,out var studio,out var firm,out double cost) ||
            studio.Money < cost + idea.Monthly * (4 - FollowerMonths(order.Tactic))) return;
        ExecuteCommerceFollower(order,trial,studio,firm,cost);
    }
}

public partial class GameDevManager
{
    // SettleRelease applies registered score modifiers before freezing the press and fan review.
    public override void _EnterTree()
    {
        base._EnterTree();
        ModAPI.RegisterScoreModifier(CommercePressModifier);
    }

    private static float CommercePressModifier(GameProject game) => ModAPI.GameManager?.CommerceReleasePress(game) ?? 0;
}
