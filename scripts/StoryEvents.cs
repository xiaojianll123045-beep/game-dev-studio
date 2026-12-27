using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

/// <summary>
/// 发售日事件 + 内部冲突 + 灵感碎片 + 竞争对手交互 — 统一的"故事发生器"
/// </summary>
public partial class StoryEvents : Node
{
    private GameManager _gm;
    private ResourceManager _res;
    private EmployeeManager _empMgr;
    private TeamManager _teamMgr;
    private CompetitorAI _compAI;

    // 已触发的事件ID（避免重复）
    private HashSet<string> _triggeredEvents = new();
    /// <summary>存档用：获取已触发事件列表</summary>
    public List<string> GetTriggeredEvents() => _triggeredEvents.ToList();
    internal bool TryMarkCampaignEvent(string id) => _triggeredEvents.Add(id);
    internal bool HasCampaignEvent(string id) => _triggeredEvents.Contains(id);
    /// <summary>存档用：恢复已触发事件列表</summary>
    public void SetTriggeredEvents(List<string> events) { _triggeredEvents = new HashSet<string>(events); }
    // 灵感碎片库存
    public List<InspirationFragment> Fragments { get; private set; } = new();
    // 行业动态记录
    public List<string> IndustryFeed { get; private set; } = new();

    public override void _Ready()
    {
        // This child is ready before the current scene registers its global services.
        _gm = GetParent<GameManager>();
        _res = _gm.GetNode<ResourceManager>("ResourceManager");
        _empMgr = _gm.GetNode<EmployeeManager>("EmployeeManager");
        _teamMgr = _gm.GetNode<TeamManager>("TeamManager");
        _compAI = _gm.GetNode<CompetitorAI>("CompetitorAI");
    }

    // ══════════════════ P0: 发售日事件池 ══════════════════

    internal sealed record ReleaseOffer(string Id, string Title, string Description, Action OnA, Action OnB, Action OnC,
        string OptionA, string OptionB, string OptionC, (int Amount, string Category) CostA = default,
        (int Amount, string Category) CostB = default, (int Amount, string Category) CostC = default,
        string ModTriggerKey = null, string[] ModRequiredTech = null, string OptionD = null, Func<bool> OnD = null,
        string PreviewA = null, string PreviewB = null, string PreviewC = null, string PreviewD = null);

    internal static string PaidStoryPreview(long cost, string effect) =>
        cost > 0 ? Loc.TrF("story.paid.preview", cost, effect ?? Loc.Tr("story.paid.no_numeric_effect")) : effect;

    // All groups must be satisfied. Within each group any one technology is enough (e.g. expansion media).
    private sealed record ReleaseEventRules(Dictionary<string, string[][]> Dependencies,
        Dictionary<string, string> RequiredProvenChannels, EarlyReleaseBalance Early, double? MediaExposureProbability, float? MediaExposureTrustLoss,
        Dictionary<string, ReleaseDefinition> Offers);
    private sealed record EarlyReleaseBalance(double NewspaperDemandMultiplier, int LettersBugFixes, int LettersDiehardFans,
        int RetailOrderCopies, double RetailWholesaleShare, float BulletinPublisherReputation);

    private static readonly Lazy<ReleaseEventRules> ReleaseRules = new(() =>
        JsonSerializer.Deserialize<ReleaseEventRules>(FileAccess.GetFileAsString("res://scripts/story_events/release_events.json")));

    internal static bool MediaOfferExposed(double draw, double probability) => draw < probability;

    private const int MediaCoverageFans = 40;
    private const int MediaCoverageScoreBoost = 3;
    private const int MediaRebuttalScoreBoost = 1;

    private static void ApplyMediaScoreBoost(GameProject project, int boost)
    {
        project.FinalScore += Mathf.Max(0, Mathf.Min(boost, 100 - project.FinalScore));
        if (project.PublishedReviewScore is int score)
            project.PublishedReviewScore = Math.Min(100, score + boost);
    }

    private void ResolveMediaOffer(GameProject project, GameDevManager dev, double probability, float trustLoss)
    {
        _gm.GetNode<FanManager>("FanManager").ChangeFans(casual: MediaCoverageFans);
        if (MediaOfferExposed(IndustryReplay.For("story").NextDouble(), probability))
        {
            float previousTrust = dev.PlayerTrust;
            dev.PlayerTrust = Mathf.Max(0, previousTrust + _gm.AdjustStudioTrustDelta(dev, -trustLoss, attributableLoss: true));
            dev.TrustHistory.Add(dev.PlayerTrust);
            string title = Loc.Tr("sim.release.review_war.title");
            string message = Loc.TrF("sim.release.review_war.exposed", project.Name, previousTrust - dev.PlayerTrust);
            project.DevLog.Add(message);
            _gm.QueueStudioReport("release", "media-exposure", _gm.GameMonth, project.DesktopId,
                title, message, Colors.Orange);
            return;
        }
        ApplyMediaScoreBoost(project, MediaCoverageScoreBoost);
        project.DevLog.Add(Loc.Tr("sim.release.review_war.logA"));
    }

    internal static bool ReleaseDependenciesAllow(GameManager game, string id)
    {
        var rules = ReleaseRules.Value;
        return !rules.Dependencies.TryGetValue(id, out var groups) ||
            groups.All(group => group.Any(game.WorldTechnology.IsAvailable));
    }

    private bool ReleaseTechnologyAllows(ReleaseOffer offer, WorldTechState world)
    {
        var rules = ReleaseRules.Value;
        if (rules.Dependencies.ContainsKey(offer.Id))
        {
            if (!ReleaseDependenciesAllow(_gm, offer.Id)) return false;
            if (rules.RequiredProvenChannels.TryGetValue(offer.Id, out var channel) &&
                !(offer.Id == "subscription" ? _gm.HasProvenWorldReleaseChannel(channel) : _gm.HasProvenReleaseChannel(channel))) return false;
        }
        else if (offer.ModTriggerKey == null) return false; // New built-in events must declare dependencies, even when empty.

        return offer.ModRequiredTech == null || offer.ModRequiredTech.All(world.IsAvailable);
    }

    internal List<ReleaseOffer> BuildReleasePool(GameProject proj, GameDevManager devMgr) =>
        BuildReleasePool(proj, devMgr, ReleaseEventPhase.Launch);

    private List<ReleaseOffer> BuildReleasePool(GameProject proj, GameDevManager devMgr, ReleaseEventPhase phase)
    {
        var pool = new List<ReleaseOffer>();

        var mediaExposure = ReleaseRules.Value.MediaExposureProbability;
        var mediaTrustLoss = ReleaseRules.Value.MediaExposureTrustLoss;
        bool mediaOfferConfigured = mediaExposure is > 0 and <= 1 && mediaTrustLoss is > 0 and <= 100;

        // 2. 媒体评分争议
        if (mediaOfferConfigured && proj.FinalScore >= 70 && proj.FinalScore <= 85 && !ReleaseSeen(proj, "review_war"))
            pool.Add(new("review_war", Loc.Tr("sim.release.review_war.title"), Loc.TrF("sim.release.review_war.desc", proj.Name),
                () => ResolveMediaOffer(proj, devMgr, mediaExposure.Value, mediaTrustLoss.Value),
                () => {
                    ApplyMediaScoreBoost(proj, MediaRebuttalScoreBoost);
                    proj.DevLog.Add(Loc.Tr("sim.release.review_war.logB"));
                },
                null, Loc.Tr("story.paid.review_war"), Loc.Tr("sim.release.review_war.logB"), null,
                CostA: (30_000, "pr"), CostB: (3_000, "pr"),
                PreviewA: $"{Loc.TrF("story.effect.casual", MediaCoverageFans)} · {Loc.TrF("story.paid.media_effect", mediaExposure.Value, mediaTrustLoss.Value)}",
                PreviewB: Loc.TrF("msg.score", $"+{MediaRebuttalScoreBoost}")));

        // 5. 年度游戏提名
        if (proj.FinalScore >= 85 && !ReleaseSeen(proj, "goty_nom"))
            pool.Add(new("goty_nom", Loc.Tr("sim.release.goty_nom.title"), Loc.TrF("sim.release.goty_nom.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.goty_nom.logA")); proj.Sales = (int)(proj.Sales * 1.1f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.goty_nom.logB")); proj.Sales = (int)(proj.Sales * 1.04f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.goty_nom.logC")); },
                Loc.Tr("sim.release.goty_nom.optA"), Loc.Tr("sim.release.goty_nom.optB"), Loc.Tr("sim.release.goty_nom.optC")));

        // 7. 主播合作
        if (proj.FinalScore >= 75 && !ReleaseSeen(proj, "streamer"))
            pool.Add(new("streamer", Loc.Tr("sim.release.streamer.title"), Loc.TrF("sim.release.streamer.desc", proj.Name),
                () => { proj.Sales = (int)(proj.Sales * 1.1f); proj.DevLog.Add(Loc.Tr("sim.release.streamer.logA")); },
                () => { proj.RecordMarketingSpend(20000); proj.Sales = (int)(proj.Sales * 1.15f); proj.DevLog.Add(Loc.Tr("sim.release.streamer.logB")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.streamer.logC")); },
                Loc.Tr("sim.release.streamer.optA"), Loc.Tr("story.paid.streamer"), Loc.Tr("popup.fan_ignore"),
                CostB: (20_000, "marketing"), PreviewB: Loc.TrF("story.paid.marketing_sales", .15f)));

        // 8. 跨平台移植需求
        if (proj.Sales > 20000 && !ReleaseSeen(proj, "port_req") && devMgr.NextPortPlatform(proj) is { } portTarget)
            pool.Add(new("port_req", Loc.Tr("dev.port_event"), Loc.TrF("dev.port_request", proj.Name, portTarget.Name()),
                () => {
                    if (devMgr.NextPortPlatform(proj) != portTarget || devMgr.CreatePostReleaseContent(proj, PostReleaseType.Port) == null)
                        _gm.ShowToast(Loc.Tr("dev.port_event"), Loc.Tr("dev.port_failed"), Theme.Danger);
                }, () => DeclineReleaseOpportunity(proj), null, Loc.Tr("story.paid.port"), ReleaseDeclineLabel(Loc.Tr("dev.port_decline")), null,
                PreviewA: PaidStoryPreview(GameDevManager.GetPostReleaseCost(PostReleaseType.Port, proj),
                    Loc.TrF("story.paid.port_effect", portTarget.Name(),
                        GameDevManager.QuotePostReleaseMonths(PostReleaseType.Port, proj, GameDevManager.PostReleaseStrategy.Balanced)))));

        // 9. 社区模组
        if (!ReleaseSeen(proj, "modding"))
            pool.Add(new("modding", Loc.Tr("sim.release.modding.title"), Loc.TrF("sim.release.modding.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.modding.logA")); proj.Sales = (int)(proj.Sales * 1.08f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.modding.logB")); proj.Sales = (int)(proj.Sales * 0.95f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.modding.logC")); if (_res != null) _res.EarnMoney(30000, "mod_workshop"); },
                Loc.Tr("sim.release.modding.optA"), Loc.Tr("sim.release.modding.optB"), Loc.Tr("sim.release.modding.optC")));

        // 10. DLC路线图
        if (proj.FinalScore >= 80 && !ReleaseSeen(proj, "dlc_plan"))
            pool.Add(new("dlc_plan", Loc.Tr("sim.release.dlc_plan.title"), Loc.TrF("sim.release.dlc_plan.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.dlc_plan.logA")); proj.Sales = (int)(proj.Sales * 1.05f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.dlc_plan.logB")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.dlc_plan.logC")); },
                Loc.Tr("sim.release.dlc_plan.optA"), Loc.Tr("sim.release.dlc_plan.logB"), Loc.Tr("sim.release.dlc_plan.logC")));

        // 12. 加班抗议
        if (!ReleaseSeen(proj, "crunch_protest"))
            pool.Add(new("crunch_protest", Loc.Tr("sim.release.crunch_protest.title"), Loc.Tr("sim.release.crunch_protest.desc"),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crunch_protest.logA")); proj.MarketingHype = Mathf.Max(0, proj.MarketingHype - 5); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crunch_protest.logB")); proj.BugCount = Math.Max(0, proj.BugCount + 5); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crunch_protest.logC")); proj.Sales = (int)(proj.Sales * 1.03f); },
                Loc.Tr("sim.release.crunch_protest.optA"), Loc.Tr("sim.release.crunch_protest.optB"), Loc.Tr("story.paid.crunch_protest"),
                CostC: (20_000, "salary"), PreviewC: Loc.TrF("story.paid.sales", .03f)));

        // 13–50+ 高批量新事件
        ReleaseEvents_GeneratePool(pool, proj, devMgr);

        AddEarlyReleaseOffers(pool, proj, devMgr);
        AddDataReleaseOffers(pool, proj, devMgr);
        AddModReleaseOffers(pool, proj);

        var world = _gm.WorldTechnology;
        pool.RemoveAll(offer => !ReleaseTechnologyAllows(offer, world) || !HostingAllows(offer.Id, proj) ||
            (offer.ModTriggerKey != null ? phase != ReleaseEventPhase.Launch :
                ReleasePhase(offer.Id) != phase || !ReleaseFactsAllow(offer.Id, proj)));
        return pool;
    }

    private bool ModTechnologiesAllow(JsonElement requirements) => requirements.ValueKind == JsonValueKind.Undefined ||
        requirements.ValueKind == JsonValueKind.Array && requirements.EnumerateArray().All(value =>
            value.ValueKind == JsonValueKind.String && _gm.WorldTechnology.IsAvailable(value.GetString()));

    private void AddModReleaseOffers(List<ReleaseOffer> pool, GameProject project)
    {
        foreach (var data in EventModDB.CustomEvents)
        {
            if (data.ContainsKey("releaseDefinition")) continue;
            if (!data.TryGetValue("id", out var id) || id.ValueKind != JsonValueKind.String ||
                !data.TryGetValue("title", out var title) || title.ValueKind != JsonValueKind.String ||
                !data.TryGetValue("description", out var description) || description.ValueKind != JsonValueKind.String)
                continue;

            string eventId = id.GetString();
            string triggerKey = "mod_release_" + eventId;
            if (string.IsNullOrWhiteSpace(eventId) || ReleaseSeen(project, triggerKey) || ReleaseSeen(project, eventId) || pool.Any(e => e.Id == eventId))
                continue;

            string[] required = null;
            if (data.TryGetValue("requiredTech", out var requirements))
            {
                if (requirements.ValueKind != JsonValueKind.Array || requirements.EnumerateArray().Any(
                    value => value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))) continue;
                required = requirements.EnumerateArray().Select(value => value.GetString()).ToArray();
            }

            void Callback() => ModAPI.ProcessEventCallbacks(eventId);
            pool.Add(new(eventId, title.GetString(), description.GetString(), Callback, Callback, null,
                Loc.Tr("dlg.confirm"), Loc.Tr("popup.fan_ignore"), null, ModTriggerKey: triggerKey, ModRequiredTech: required));
        }
    }

    public string PickReleaseEvent(GameProject proj, GameDevManager devMgr)
    {
        var title = PickReleaseEvent(proj, devMgr, ReleaseEventPhase.Launch);
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.StoryEventSystem) || proj.Sales < 1_000_000) return title;
        var milestone = BuildReleasePool(proj, devMgr, ReleaseEventPhase.AfterLaunch).Find(offer => offer.Id == "milestone_1m");
        if (milestone != null) QueueReleaseOffer(proj, milestone);
        return title;
    }

    internal void ProcessReleaseFollowup(GameProject project, GameDevManager dev)
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.StoryEventSystem)) return;
        ProcessReviewBomb(project);
        const string milestone = "milestone_1m";
        var pool = BuildReleasePool(project, dev, ReleaseEventPhase.AfterLaunch);
        var salesMilestone = pool.Find(offer => offer.Id == milestone);
        if (salesMilestone != null) { QueueReleaseOffer(project, salesMilestone); pool.Remove(salesMilestone); }
        if (pool.Count > 0 && IndustryReplay.For("story").Next(100) < 16)
            QueueReleaseOffer(project, pool[IndustryReplay.For("story").Next(pool.Count)]);
    }

    internal void ProcessPreLaunchStory(GameProject project, GameDevManager dev) =>
        PickReleaseEvent(project, dev, ReleaseEventPhase.PreLaunch);

    internal void ProcessAnnualReleaseStory(GameProject project, GameDevManager dev)
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.StoryEventSystem) || _gm.BusinessDay - project.DesktopLaunchDay < 30) return;
        var pool = BuildReleasePool(project, dev, ReleaseEventPhase.Awards);
        if (pool.Count > 0) QueueReleaseOffer(project, pool[IndustryReplay.For("story").Next(pool.Count)]);
        if (project.FinalScore >= 80 && TryMarkCampaignEvent($"game_award_nom/{project.DesktopId}"))
            _gm.QueueStudioReport("release", "annual-nomination", _gm.GameMonth, project.DesktopId,
                Loc.Tr("evt.award_nom.title"), Loc.TrF("evt.award_nom.desc", project.Name), Colors.Gold);
    }

    private string PickReleaseEvent(GameProject proj, GameDevManager devMgr, ReleaseEventPhase phase)
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.StoryEventSystem)) return null;
        var pool = BuildReleasePool(proj, devMgr, phase);
        return pool.Count == 0 ? null : QueueReleaseOffer(proj, pool[IndustryReplay.For("story").Next(pool.Count)]);
    }

    private string QueueReleaseOffer(GameProject proj, ReleaseOffer evt)
    {
        bool Available() => (Services.GameDevManager.Projects.Contains(proj) || Services.GameDevManager.CompletedProjects.Contains(proj)) &&
            HostingAllows(evt.Id, proj) && ReleaseTechnologyAllows(evt, _gm.WorldTechnology) &&
            (evt.Id != "license_issue" || _gm.FixF02DomesticEvent(proj));

        if (evt.ModTriggerKey == null && evt.Id == "streamer_meme")
        {
            _triggeredEvents.Add(ReleaseEventKey(proj, evt.Id));
            proj.StreamerMemeDecisionPending = true;
            QueueStreamerMemeDecision(proj);
            return Loc.Tr("evt.streamer_meme.title");
        }
        _triggeredEvents.Add(ReleaseEventKey(proj, evt.ModTriggerKey ?? evt.Id));

        if (_gm != null && GodotObject.IsInstanceValid(_gm))
        {
            bool settled = false;
            GameManager.StudioEventOption Option(string label, Action reward, (int Amount, string Category) price, string preview)
            {
                if (label == null) return new(null, null);
                return new(label, () => {
                    if (settled) return false;
                    if (Available())
                    {
                        if (price.Amount > 0 && !_res.SpendMoney(price.Amount, price.Category, proj.Name)) return false;
                        settled = true;
                        reward?.Invoke();
                        Services.AchievementManager?.OnReleaseSalesChanged(proj);
                    }
                    else settled = true; // Hosting changed while the offer was in the inbox. Dismiss it without charging.
                    return true;
                }, price.Amount > 0 ? () => _res.Money >= price.Amount || !Available() : null, PaidStoryPreview(price.Amount, preview));
            }
            var extra = new GameManager.StudioEventOption(evt.OptionD, () =>
            {
                if (settled) return false;
                if (Available() && evt.OnD?.Invoke() != true) return false;
                settled = true;
                return true;
            }, Preview: evt.PreviewD);
            _gm.QueueStudioEvent(evt.Title, evt.Description, new Color(0.9f, 0.5f, 0.2f),
                Option(evt.OptionA, evt.OnA, evt.CostA, evt.PreviewA),
                Option(evt.OptionB, evt.OnB, evt.CostB, evt.PreviewB),
                Option(evt.OptionC, evt.OnC, evt.CostC, evt.PreviewC), extra);
        }

        return evt.Title;
    }

    private void AddEarlyReleaseOffers(List<ReleaseOffer> pool, GameProject project, GameDevManager devMgr)
    {
        var balance = ReleaseRules.Value.Early;
        var fans = _gm.GetNodeOrNull<FanManager>("FanManager");
        void Add(string id, Action accept, Action decline, (int, string) cost, params object[] details)
        {
            if (ReleaseSeen(project, id)) return;
            string key = "story.release." + id;
            pool.Add(new(id, Loc.Tr(key + ".title"), Loc.TrF(key + ".desc", project.Name),
                () => { accept(); ApplyStoryWorkload(_empMgr.Employees.Where(person => person.IsFounder), true); project.DevLog.Add(Loc.TrF(key + ".logA", details)); },
                () => { decline(); ApplyStoryWorkload(_empMgr.Employees.Where(person => person.IsFounder), false); project.DevLog.Add(Loc.Tr(key + ".logB")); }, null,
                StoryWorkload(Loc.TrF(key + ".choiceA", details), true), StoryWorkload(Loc.Tr(key + ".choiceB"), false), null, CostA: cost));
        }

        if (GameDevManager.IsMarketEdition(project))
        {
            Add("local_newspaper", () => project.MonthlySalesBonus *= (float)balance.NewspaperDemandMultiplier,
                () => { project.MonthlySalesBonus *= 1.01f; fans?.ChangeFans(casual: -5); },
                (300, "pr"), balance.NewspaperDemandMultiplier - 1);
            var terms = GameReleasePricing.At(project, project.Market, _gm.GameMonth);
            if (terms.Model == PriceModel.BuyToPlay && terms.ListPrice > 0 && project.Market != null &&
                _gm.CanPlacePhysicalRetailOrder(project) && project.Sales <= int.MaxValue - balance.RetailOrderCopies)
                Add("retail_reorder", () => BookRetailReorder(project, devMgr, balance), () => {
                    project.MonthlySalesBonus *= 1.02f;
                    devMgr.PublisherReputation = Math.Max(0f, devMgr.PublisherReputation - 0.01f);
                }, default, balance.RetailOrderCopies);
        }
        Add("player_letters", () => {
            project.FixBugs(balance.LettersBugFixes);
            fans?.ChangeFans(diehard: balance.LettersDiehardFans);
        }, () => { project.MonthlySalesBonus *= 1.01f; fans?.ChangeFans(casual: -10); },
            (500, "community"), balance.LettersBugFixes, balance.LettersDiehardFans);
        Add("industry_bulletin", () => devMgr.PublisherReputation = Math.Min(1f,
            devMgr.PublisherReputation + balance.BulletinPublisherReputation), () => {
                fans?.ChangeFans(casual: 8);
                devMgr.PublisherReputation = Math.Max(0f, devMgr.PublisherReputation - 0.01f);
            }, (250, "pr"), balance.BulletinPublisherReputation * 100);
    }

    private void BookRetailReorder(GameProject project, GameDevManager devMgr, EarlyReleaseBalance balance)
    {
        // Regional and direct orders share the supplemental sales ledger.
        int copies = Math.Min(int.MaxValue - project.Sales, balance.RetailOrderCopies);
        var terms = GameReleasePricing.At(project, project.Market, _gm.GameMonth);
        if (copies <= 0 || terms.Model != PriceModel.BuyToPlay || terms.ListPrice <= 0) return;
        double gross = Math.Round(copies * terms.ListPrice * balance.RetailWholesaleShare,
            MidpointRounding.AwayFromZero);
        float wholesaleRevenue = (float)(gross * project.GarageStudioRevenueShare);
        // Packing and shipping are charged against wholesale proceeds along with manufacturing.
        float mediaCost = _gm.IndustryPhysicalCopyCost(project, copies) + copies;
        if (mediaCost > wholesaleRevenue) _gm.BookIndustryMediaShortfall(project, mediaCost - wholesaleRevenue);
        float net = _gm.SettleIndustryGameReceipt(project, Math.Max(0, wholesaleRevenue - mediaCost));
        _gm.PostIndustryGameCash(project, project.Name, net, "story.release.retail_reorder.title");
        devMgr.RecordRegionalGameSales(project, _gm.GameMonth, copies, gross, net);
    }

    private static bool HostingAllows(string eventId, GameProject project) => eventId switch
    {
        "server_crash" => Services.ServerManager?.WouldOverload(project) == true,
        "ddos" or "crossplay" or "green_game" => Services.ServerManager?.CanHost(project) == true,
        _ => true,
    };

    // ══════════════════ P0 扩展：大批量发售日事件生成器 ══════════════════

    internal void RestoreReleaseDecisions(GameDevManager devMgr)
    {
        foreach (var project in devMgr.CompletedProjects.Where(project => project.StreamerMemeDecisionPending))
        {
            if (ReleaseDependenciesAllow(_gm, "streamer_meme") && _gm.StoryEventVideoReady && _gm.StoryEventSocialReady)
            {
                TryMarkCampaignEvent(ReleaseEventKey(project, "streamer_meme"));
                QueueStreamerMemeDecision(project);
            }
            else project.StreamerMemeDecisionPending = false;
        }
        ClearUnavailableTrustCollapse();
    }

    private void QueueStreamerMemeDecision(GameProject project)
    {
        if (!GodotObject.IsInstanceValid(_gm)) return;
        var dev = _gm.GetNode<GameDevManager>("GameDevManager");
        bool IsPending() => project.StreamerMemeDecisionPending && project.IsReleased &&
            dev.CompletedProjects.Contains(project) && _gm.StoryEventVideoReady && _gm.StoryEventSocialReady;

        GameManager.StudioEventOption Choice(string suffix, string log, float salesMultiplier, Action extra = null) =>
            new(Loc.Tr("evt.streamer_meme.opt" + suffix), () =>
            {
                if (!IsPending()) return false;
                project.StreamerMemeDecisionPending = false;
                project.Sales = (int)(project.Sales * salesMultiplier);
                project.DevLog.Add(log);
                extra?.Invoke();
                Services.AchievementManager?.OnReleaseSalesChanged(project);
                return true;
            });

        _gm.QueueStudioEvent($"story:streamer_meme:{dev.CompletedProjects.IndexOf(project)}", IsPending,
            Loc.Tr("evt.streamer_meme.title"), Loc.TrF("evt.streamer_meme.desc", project.Name), Theme.Warning,
            Choice("A", Loc.Tr("sim.release.streamer_meme.logA"), 1.08f,
                () => _gm.GetNodeOrNull<FanManager>("FanManager")?.ChangeFans(casual: 500)),
            Choice("B", Loc.Tr("sim.release.streamer_meme.logB"), 1.02f,
                () => project.FixBugs(3)),
            Choice("C", Loc.Tr("sim.release.streamer_meme.logC"), 0.85f));
    }

    private void ReleaseEvents_GeneratePool(List<ReleaseOffer> pool, GameProject proj, GameDevManager devMgr)
    {
        var fanMgr = _gm?.GetNodeOrNull<FanManager>("FanManager");

        // 13–25 国际化发售事件
        if (!ReleaseSeen(proj, "colorblind"))
            pool.Add(new("colorblind", Loc.Tr("evt.colorblind.title"), Loc.TrF("evt.colorblind.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("evt.colorblind.logA")); proj.Sales = (int)(proj.Sales * 1.04f); if (fanMgr != null) fanMgr.ChangeFans(casual: 200); },
                () => { proj.DevLog.Add(Loc.Tr("evt.colorblind.logB")); proj.Sales = (int)(proj.Sales * 1.01f); },
                () => { proj.DevLog.Add(Loc.Tr("evt.colorblind.logC")); proj.Sales = (int)(proj.Sales * 0.96f); },
                Loc.Tr("evt.colorblind.optA"), Loc.Tr("evt.colorblind.optB"), Loc.Tr("evt.colorblind.optC")));
        if (proj.FinalScore >= 75 && !ReleaseSeen(proj, "speedrun"))
            pool.Add(new("speedrun", Loc.Tr("evt.speedrun.title"), Loc.TrF("evt.speedrun.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.speedrun.logA")); proj.FixBugs(5); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.speedrun.logB")); proj.Sales = (int)(proj.Sales * 1.02f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.speedrun.logC")); proj.Sales = (int)(proj.Sales * 0.93f); },
                Loc.Tr("evt.speedrun.optA"), Loc.Tr("evt.speedrun.optB"), Loc.Tr("evt.speedrun.optC")));
        if (proj.FinalScore >= 60 && !ReleaseSeen(proj, "cultural"))
            pool.Add(new("cultural", Loc.Tr("evt.cultural.title"), Loc.TrF("evt.cultural.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.cultural.logA")); proj.Sales = (int)(proj.Sales * 1.06f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.cultural.logB")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.cultural.logC")); proj.Sales = (int)(proj.Sales * 0.88f); },
                Loc.Tr("story.paid.cultural"), Loc.Tr("evt.cultural.optB"), Loc.Tr("evt.cultural.optC"),
                CostA: (40_000, "pr"), PreviewA: Loc.TrF("story.paid.sales", .06f)));
        if (proj.FinalScore >= 70 && !ReleaseSeen(proj, "level_editor"))
            pool.Add(new("level_editor", Loc.Tr("evt.level_editor.title"), Loc.TrF("evt.level_editor.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.level_editor.logA")); proj.Sales = (int)(proj.Sales * 1.05f); if (fanMgr != null) fanMgr.ChangeFans(diehard: 100); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.level_editor.logB")); proj.Sales = (int)(proj.Sales * 1.02f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.level_editor.logC")); proj.Sales = (int)(proj.Sales * 0.90f); },
                Loc.Tr("evt.level_editor.optA"), Loc.Tr("evt.level_editor.optB"), Loc.Tr("evt.level_editor.optC")));
        if (proj.FinalScore >= 65 && !ReleaseSeen(proj, "ost_req"))
            pool.Add(new("ost_req", Loc.Tr("evt.ost_req.title"), Loc.TrF("evt.ost_req.desc", proj.Name),
                () => { _res.EarnMoney(50_000, "ost", proj.Name); proj.DevLog.Add(Loc.Tr("sim.release.ost_req.logA")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.ost_req.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 150); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.ost_req.logC")); proj.Sales = (int)(proj.Sales * 0.97f); },
                Loc.Tr("story.paid.ost_req"), Loc.Tr("evt.ost_req.optB"), Loc.Tr("evt.ost_req.optC"),
                CostA: (15_000, "event_production"), PreviewA: Loc.TrF("story.paid.income", 50_000)));
        if (proj.FinalScore >= 80 && !ReleaseSeen(proj, "review_bomb"))
            pool.Add(new("review_bomb", Loc.Tr("evt.review_bomb.title"), Loc.TrF("evt.review_bomb.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.review_bomb.logA")); proj.Sales = (int)(proj.Sales * 1.03f); if (fanMgr != null) fanMgr.ChangeFans(casual: 300); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.review_bomb.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 50); proj.Sales = (int)(proj.Sales * 0.95f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.review_bomb.logC")); proj.Sales = (int)(proj.Sales * 0.90f); },
                Loc.Tr("story.paid.review_bomb"), Loc.Tr("evt.review_bomb.optB"), Loc.Tr("evt.review_bomb.optC"),
                CostA: (80_000, "pr"), PreviewA: Loc.TrF("story.paid.sales_casual", .03f, 300)));
        if (proj.Sales > 30000 && !ReleaseSeen(proj, "humble_bundle"))
            pool.Add(new("humble_bundle", Loc.Tr("evt.humble_bundle.title"), Loc.TrF("evt.humble_bundle.desc", proj.Name),
                () => { if (_res != null) _res.EarnMoney(30000, "bundle"); proj.DevLog.Add(Loc.Tr("sim.release.humble_bundle.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.humble_bundle.logB")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.humble_bundle.logC")); if (_res != null) _res.EarnMoney(50000, "bundle"); if (fanMgr != null) fanMgr.ChangeFans(casual: 800); },
                Loc.Tr("evt.humble_bundle.optA"), Loc.Tr("evt.humble_bundle.optB"), Loc.Tr("evt.humble_bundle.optC")));
        if (proj.FinalScore >= 80 && !ReleaseSeen(proj, "year_end_list"))
            pool.Add(new("year_end_list", Loc.Tr("evt.year_end_list.title"), Loc.TrF("evt.year_end_list.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.year_end_list.logA")); proj.RecordMarketingSpend(30000); proj.Sales = (int)(proj.Sales * 1.12f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.year_end_list.logB")); proj.Sales = (int)(proj.Sales * 1.05f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.year_end_list.logC")); },
                Loc.Tr("story.paid.year_end_list"), Loc.Tr("evt.year_end_list.optB"), Loc.Tr("evt.year_end_list.optC"),
                CostA: (30_000, "marketing"), PreviewA: Loc.TrF("story.paid.marketing_sales", .12f)));
        if (!ReleaseSeen(proj, "engine_license"))
            pool.Add(new("engine_license", Loc.Tr("evt.engine_license.title"), Loc.Tr("evt.engine_license.desc"),
                () => { if (_res != null) _res.EarnMoney(200000, "engine_license"); proj.DevLog.Add(Loc.Tr("sim.release.engine_license.logA")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.engine_license.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 200); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.engine_license.logC")); },
                Loc.Tr("evt.engine_license.optA"), Loc.Tr("evt.engine_license.optB"), Loc.Tr("evt.engine_license.optC")));
        if (proj.FinalScore >= 70 && !ReleaseSeen(proj, "education_use"))
            pool.Add(new("education_use", Loc.Tr("evt.education_use.title"), Loc.TrF("evt.education_use.desc", proj.Name),
                () => { if (_res != null) _res.EarnMoney(20000, "education"); proj.DevLog.Add(Loc.Tr("sim.release.education_use.logA")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.education_use.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: 300); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.education_use.logC")); },
                Loc.Tr("evt.education_use.optA"), Loc.Tr("evt.education_use.optB"), Loc.Tr("evt.education_use.optC")));
        if (proj.FinalScore >= 70 && !ReleaseSeen(proj, "streamer_meme") && !proj.StreamerMemeDecisionPending)
            pool.Add(new("streamer_meme", null, null, null, null, null, null, null, null));
        if (proj.Sales > 50000 && !ReleaseSeen(proj, "collector_edition"))
            pool.Add(new("collector_edition", Loc.Tr("evt.collector_edition.title"), Loc.TrF("evt.collector_edition.desc", proj.Name),
                () => { _res.EarnMoney(300_000, "collector", proj.Name); proj.DevLog.Add(Loc.Tr("sim.release.collector_edition.logA")); fanMgr?.ChangeFans(diehard: 200); },
                () => { _res.EarnMoney(80_000, "deluxe", proj.Name); proj.DevLog.Add(Loc.Tr("sim.release.collector_edition.logB")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.collector_edition.logC")); },
                Loc.Tr("story.paid.collector_edition"), Loc.Tr("evt.collector_edition.optB"), Loc.Tr("evt.collector_edition.optC"),
                CostA: (100_000, "event_production"), PreviewA: Loc.TrF("story.paid.income_diehard", 300_000, 200)));

        // 26. 跨平台联机请求
        if (proj.Platform != Platform.All && !ReleaseSeen(proj, "crossplay"))
            pool.Add(new("crossplay", Loc.Tr("evt.crossplay.title"), Loc.TrF("evt.crossplay.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crossplay.logA")); proj.Sales = (int)(proj.Sales * 1.15f); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crossplay.logB")); proj.Sales = (int)(proj.Sales * 1.03f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crossplay.logC")); },
                Loc.Tr("story.paid.crossplay"), Loc.Tr("evt.crossplay.optB"), Loc.Tr("evt.crossplay.optC"),
                CostA: (120_000, "dev"), PreviewA: Loc.TrF("story.paid.sales_casual", .15f, 500)));

        // 27. 美术外包挖角
        if (!ReleaseSeen(proj, "art_poach"))
            pool.Add(new("art_poach", Loc.Tr("evt.art_poach.title"), Loc.Tr("evt.art_poach.desc"),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.art_poach.logA")); proj.GraphicsScore += 3; },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.art_poach.logB")); proj.GraphicsScore -= 5; proj.FixBugs(2); },
                null, Loc.Tr("story.paid.art_poach"), Loc.Tr("evt.art_poach.optB"), null,
                CostA: (30_000, "retain"), PreviewA: Loc.TrF("story.paid.visuals", 3)));

        // 29. 游戏被知名网站评测
        if (proj.FinalScore >= 75 && !ReleaseSeen(proj, "major_review"))
            pool.Add(new("major_review", Loc.Tr("evt.major_review.title"), Loc.TrF("evt.major_review.desc", proj.Name, proj.FinalScore.ToString("F0")),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.major_review.logA")); proj.Sales = (int)(proj.Sales * 1.10f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.major_review.logB")); proj.Sales = (int)(proj.Sales * 1.04f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.major_review.logC")); proj.Sales = (int)(proj.Sales * 0.92f); if (fanMgr != null) fanMgr.ChangeFans(casual: 200); },
                Loc.Tr("story.paid.major_review"), Loc.Tr("evt.major_review.optB"), Loc.Tr("evt.major_review.optC"),
                CostA: (20_000, "pr"), PreviewA: Loc.TrF("story.paid.sales", .10f)));

        // 30. 游戏电影改编权
        if (proj.FinalScore >= 85 && proj.Sales > 200000 && !ReleaseSeen(proj, "movie_deal"))
            pool.Add(new("movie_deal", Loc.Tr("evt.movie_deal.title"), Loc.TrF("evt.movie_deal.desc", proj.Name),
                () => { if (_res != null) _res.EarnMoney(500000, "movie_rights"); proj.DevLog.Add(Loc.Tr("sim.release.movie_deal.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 1000); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.movie_deal.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 200); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.movie_deal.logC")); if (_res != null) _res.EarnMoney(300000, "movie_rights"); proj.DevLog.Add(Loc.Tr("sim.release.movie_deal.logD")); },
                Loc.Tr("evt.movie_deal.optA"), Loc.Tr("evt.movie_deal.optB"), Loc.Tr("evt.movie_deal.optC")));

        // 31. 绿色游戏奖项
        if (!ReleaseSeen(proj, "green_game"))
            pool.Add(new("green_game", Loc.Tr("evt.green_game.title"), Loc.TrF("evt.green_game.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.green_game.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 400); proj.Sales = (int)(proj.Sales * 1.03f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.green_game.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: -25, diehard: 50); },
                null, Loc.Tr("evt.green_game.optA"), Loc.Tr("evt.green_game.optB"), null, CostA: (8_000, "pr"), PreviewA: Loc.TrF("story.paid.sales", .03f)));

        // 32. 游戏被博物馆收藏
        if (proj.FinalScore >= 85 && !ReleaseSeen(proj, "museum"))
            pool.Add(new("museum", Loc.Tr("evt.museum.title"), Loc.TrF("evt.museum.desc", proj.Name),
                () => { ApplyStoryWorkload(_empMgr.Employees.Where(person => person.IsFounder), true); proj.DevLog.Add(Loc.Tr("sim.release.museum.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 1000); proj.Sales = (int)(proj.Sales * 1.05f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.museum.logB")); proj.MonthlySalesBonus *= 1.02f; fanMgr?.ChangeFans(casual: -30); },
                null, StoryWorkload(Loc.Tr("evt.museum.optA"), true), Loc.Tr("evt.museum.optB"), null, CostA: (5_000, "event_production"), PreviewA: Loc.TrF("story.paid.sales", .05f)));

        // 33. 开发者日志爆火
        if (!ReleaseSeen(proj, "devlog_viral"))
            pool.Add(new("devlog_viral", Loc.Tr("evt.devlog_viral.title"), Loc.Tr("evt.devlog_viral.desc"),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.devlog_viral.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); proj.MarketingHype = Mathf.Min(100, proj.MarketingHype + 10); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.devlog_viral.logB")); proj.Sales = (int)(proj.Sales * 1.02f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.devlog_viral.logC")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 100); },
                Loc.Tr("evt.devlog_viral.optA"), Loc.Tr("evt.devlog_viral.optB"), Loc.Tr("evt.devlog_viral.optC")));

        // 34. 本地化需求爆发
        if (proj.Sales > 50000 && !ReleaseSeen(proj, "localization"))
            pool.Add(new("localization", Loc.Tr("evt.localization.title"), Loc.Tr("evt.localization.desc"),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.localization.logA")); proj.Sales = (int)(proj.Sales * 1.20f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.localization.logB")); proj.Sales = (int)(proj.Sales * 1.08f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.localization.logC")); },
                Loc.Tr("story.paid.localization_a"), Loc.Tr("story.paid.localization_b"), Loc.Tr("evt.localization.optC"),
                CostA: (60_000, "localization"), CostB: (25_000, "localization"),
                PreviewA: Loc.TrF("story.paid.sales", .20f), PreviewB: Loc.TrF("story.paid.sales", .08f)));

        // 35. 游戏攻略书出版
        if (proj.FinalScore >= 70 && proj.Sales > 30000 && !ReleaseSeen(proj, "strategy_guide"))
            pool.Add(new("strategy_guide", Loc.Tr("evt.strategy_guide.title"), Loc.TrF("evt.strategy_guide.desc", proj.Name),
                () => { if (_res != null) _res.EarnMoney(40000, "strategy_guide"); proj.DevLog.Add(Loc.Tr("sim.release.strategy_guide.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: -60, diehard: 100); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.strategy_guide.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: 100, diehard: 50); },
                null, Loc.Tr("evt.strategy_guide.optA"), Loc.Tr("evt.strategy_guide.optB"), null, CostB: (2_000, "community"), PreviewB: Loc.TrF("story.paid.diehard", 50)));

        // 36. 竞争对手抄袭
        if (proj.Sales > 80000 && !ReleaseSeen(proj, "clone_game"))
            pool.Add(new("clone_game", Loc.Tr("evt.clone_game.title"), Loc.TrF("evt.clone_game.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.clone_game.logA")); proj.MonthlySalesBonus *= StoryEventBalance.Config.ReleaseResponse.CloneLetterSales; },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.clone_game.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: 400); proj.Sales = (int)(proj.Sales * 1.03f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.clone_game.logC")); },
                Loc.Tr("evt.clone_game.optA"), Loc.Tr("evt.clone_game.optB"), Loc.Tr("evt.clone_game.optC"),
                CostA: (StoryEventBalance.Config.ReleaseResponse.CloneLetterCost, "legal"),
                PreviewA: Loc.TrF("story.paid.monthly_sales", StoryEventBalance.Config.ReleaseResponse.CloneLetterSales - 1)));

        // 37. 游戏更新被Steam推荐
        if (proj.FinalScore >= 70 && !ReleaseSeen(proj, "steam_feature"))
            pool.Add(new("steam_feature", Loc.Tr("evt.steam_feature.title"), Loc.TrF("evt.steam_feature.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.steam_feature.logA")); proj.Sales = (int)(proj.Sales * 1.18f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.steam_feature.logB")); proj.Sales = (int)(proj.Sales * 1.08f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.steam_feature.logC")); proj.Sales = (int)(proj.Sales * 1.03f); },
                Loc.Tr("evt.steam_feature.optA"), Loc.Tr("evt.steam_feature.optB"), Loc.Tr("evt.steam_feature.optC")));

        // 38. 游戏联动提议
        if (proj.FinalScore >= 75 && !ReleaseSeen(proj, "crossover"))
            pool.Add(new("crossover", Loc.Tr("evt.crossover.title"), Loc.TrF("evt.crossover.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crossover.logA")); proj.Sales = (int)(proj.Sales * 1.10f); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crossover.logB")); fanMgr?.ChangeFans(casual: -50, diehard: 50); },
                null, Loc.Tr("story.paid.crossover"), Loc.Tr("evt.crossover.optB"), null,
                CostA: (30_000, "dev"), PreviewA: Loc.TrF("story.paid.sales_casual", .10f, 500)));

        // 39. 游戏遭遇破解组嘲讽
        if (proj.Sales > 20000 && !ReleaseSeen(proj, "crack_mock"))
            pool.Add(new("crack_mock", Loc.Tr("evt.crack_mock.title"), Loc.TrF("evt.crack_mock.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crack_mock.logA")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 100); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crack_mock.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); proj.Sales = (int)(proj.Sales * 1.05f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crack_mock.logC")); },
                Loc.Tr("evt.crack_mock.optA"), Loc.Tr("evt.crack_mock.optB"), Loc.Tr("evt.crack_mock.optC")));

        // 40. 玩家二创大赛
        if (proj.FinalScore >= 70 && !ReleaseSeen(proj, "fan_contest"))
            pool.Add(new("fan_contest", Loc.Tr("evt.fan_contest.title"), Loc.TrF("evt.fan_contest.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.fan_contest.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 600); fanMgr.ChangeFans(diehard: 100); proj.Sales = (int)(proj.Sales * 1.04f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.fan_contest.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: 200); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.fan_contest.logC")); if (fanMgr != null) fanMgr.CasualFans -= 200; },
                Loc.Tr("story.paid.fan_contest"), Loc.Tr("evt.fan_contest.optB"), Loc.Tr("evt.fan_contest.optC"),
                CostA: (10_000, "community"), PreviewA: Loc.TrF("story.paid.sales_both_fans", .04f, 600, 100)));

        // 41. 游戏被政客点名
        if (proj.FinalScore >= 70 && !ReleaseSeen(proj, "politician"))
            pool.Add(new("politician", Loc.Tr("evt.politician.title"), Loc.TrF("evt.politician.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.politician.logA")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 500); proj.Sales = (int)(proj.Sales * 1.15f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.politician.logB")); proj.Sales = (int)(proj.Sales * 0.95f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.politician.logC")); proj.Sales = (int)(proj.Sales * 0.70f); },
                Loc.Tr("story.paid.politician"), Loc.Tr("evt.politician.optB"), Loc.Tr("evt.politician.optC"),
                CostA: (100_000, "legal"), PreviewA: Loc.TrF("story.paid.sales_diehard", .15f, 500),
                OptionD: Loc.Tr("sim.release.public_response"), OnD: () => PublicReleaseResponse(proj,
                    StoryEventBalance.Config.ReleaseResponse.PoliticianPublicFans, diehard: true)));

        // 42. 游戏加入XGP/PS Plus
        if (proj.Sales > 50000 && !ReleaseSeen(proj, "subscription"))
            pool.Add(new("subscription", Loc.Tr("evt.subscription.title"), Loc.TrF("evt.subscription.desc", proj.Name),
                () => { if (_res != null) _res.EarnMoney(200000, "subscription"); proj.DevLog.Add(Loc.Tr("sim.release.subscription.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 2000); proj.Sales = (int)(proj.Sales * 0.6f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.subscription.logB")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.subscription.logC")); if (_res != null) _res.EarnMoney(100000, "subscription"); },
                Loc.Tr("evt.subscription.optA"), Loc.Tr("evt.subscription.optB"), Loc.Tr("evt.subscription.optC")));

        // 43. 入选Steam大奖
        if (proj.FinalScore >= 80 && !ReleaseSeen(proj, "steam_award"))
            pool.Add(new("steam_award", Loc.Tr("evt.steam_award.title"), Loc.TrF("evt.steam_award.desc", proj.Name),
                () => { proj.RecordMarketingSpend(20000); proj.DevLog.Add(Loc.Tr("sim.release.steam_award.logA")); proj.Sales = (int)(proj.Sales * 1.08f); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.steam_award.logB")); proj.Sales = (int)(proj.Sales * 1.03f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.steam_award.logC")); },
                Loc.Tr("story.paid.steam_award"), Loc.Tr("evt.steam_award.optB"), Loc.Tr("evt.steam_award.optC"),
                CostA: (20_000, "marketing"), PreviewA: Loc.TrF("story.paid.marketing_sales_casual", .08f, 500)));

        // 44. 游戏销量突破里程碑
        if (proj.Sales >= 1000000 && !ReleaseSeen(proj, "milestone_1m"))
            pool.Add(new("milestone_1m", Loc.Tr("evt.milestone_1m.title"), Loc.TrF("evt.milestone_1m.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.milestone_1m.logA")); foreach (var e in _empMgr.Employees) e.Satisfaction = Mathf.Min(100, e.Satisfaction + 10); if (fanMgr != null) fanMgr.ChangeFans(casual: 1000); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.milestone_1m.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 150); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.milestone_1m.logC")); },
                Loc.Tr("story.paid.milestone_1m"), Loc.Tr("evt.milestone_1m.optB"), Loc.Tr("evt.milestone_1m.optC"),
                CostA: (50_000, "community"), PreviewA: Loc.TrF("story.paid.team_bonus", 10, 1000)));

        // 45. 前员工指责游戏
        if (!ReleaseSeen(proj, "ex_employee"))
            pool.Add(new("ex_employee", Loc.Tr("evt.ex_employee.title"), Loc.TrF("evt.ex_employee.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.ex_employee.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 200); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.ex_employee.logB")); proj.Sales = (int)(proj.Sales * 0.95f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.ex_employee.logC")); proj.Sales = (int)(proj.Sales * 0.92f); },
                Loc.Tr("story.paid.ex_employee"), Loc.Tr("evt.ex_employee.optB"), Loc.Tr("evt.ex_employee.optC"),
                CostA: (30_000, "pr"), PreviewA: Loc.TrF("story.paid.casual", 200),
                OptionD: Loc.Tr("sim.release.public_response"), OnD: () => PublicReleaseResponse(proj,
                    StoryEventBalance.Config.ReleaseResponse.FormerEmployeePublicFans, diehard: false)));

        // 46. 游戏试玩版反馈爆炸
        if (!ReleaseSeen(proj, "demo_feedback"))
            pool.Add(new("demo_feedback", Loc.Tr("evt.demo_feedback.title"), Loc.TrF("evt.demo_feedback.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.demo_feedback.logA")); proj.AdjustGameplay(2); proj.GraphicsScore += 1; proj.EstimatedMonths += 1; },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.demo_feedback.logB")); proj.AdjustGameplay(1); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.demo_feedback.logC")); proj.Sales = (int)(proj.Sales * 0.90f); },
                Loc.Tr("evt.demo_feedback.optA"), Loc.Tr("evt.demo_feedback.optB"), Loc.Tr("evt.demo_feedback.optC")));

        // 47. 玩家约战开发组
        if (!ReleaseSeen(proj, "dev_challenge"))
            pool.Add(new("dev_challenge", Loc.Tr("evt.dev_challenge.title"), Loc.Tr("evt.dev_challenge.desc"),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.dev_challenge.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 400); proj.Sales = (int)(proj.Sales * 1.03f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.dev_challenge.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 80); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.dev_challenge.logC")); },
                Loc.Tr("evt.dev_challenge.optA"), Loc.Tr("evt.dev_challenge.optB"), Loc.Tr("evt.dev_challenge.optC")));

        // 48. 游戏BUG反被利用为速通
        if (proj.BugCount > 20 && !ReleaseSeen(proj, "bug_speedrun"))
            pool.Add(new("bug_speedrun", Loc.Tr("evt.bug_speedrun.title"), Loc.Tr("evt.bug_speedrun.desc"),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.bug_speedrun.logA")); proj.FixBugs(10); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.bug_speedrun.logB")); proj.Sales = (int)(proj.Sales * 1.04f); if (fanMgr != null) fanMgr.ChangeFans(diehard: 80); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.bug_speedrun.logC")); proj.Sales = (int)(proj.Sales * 0.90f); },
                Loc.Tr("evt.bug_speedrun.optA"), Loc.Tr("evt.bug_speedrun.optB"), Loc.Tr("evt.bug_speedrun.optC")));

        // 49. 游戏被用于公益活动
        if (!ReleaseSeen(proj, "charity_stream"))
            pool.Add(new("charity_stream", Loc.Tr("evt.charity_stream.title"), Loc.TrF("evt.charity_stream.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.charity_stream.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 800); proj.Sales = (int)(proj.Sales * 1.03f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.charity_stream.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: 300); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.charity_stream.logC")); },
                Loc.Tr("story.paid.charity_stream"), Loc.Tr("evt.charity_stream.optB"), Loc.Tr("evt.charity_stream.optC"),
                CostA: (10_000, "charity"), PreviewA: Loc.TrF("story.paid.sales_casual", .03f, 800)));

        // 50. 国内游戏版号问题
        if (_gm.FixF02DomesticEvent(proj) && !ReleaseSeen(proj, "license_issue"))
            pool.Add(new("license_issue", Loc.Tr("evt.license_issue.title"), Loc.Tr("evt.license_issue.desc"),
                null,
                () => { _gm.FixF02DomesticChoice(proj, true); ApplyStoryWorkload(_empMgr.Employees.Where(e => e.IsFounder), true);
                    proj.DevLog.Add(Loc.Tr("sim.release.license_issue.logB")); },
                () => { _gm.FixF02DomesticChoice(proj, false); proj.DevLog.Add(Loc.Tr("sim.release.license_issue.logC")); },
                null, StoryWorkload(Loc.Tr("evt.license_issue.optB"), true), Loc.Tr(FixF02Text.Key("permit_submit"))));
    }

    // ══════════════════ P1: 内部冲突事件 ══════════════════

    private static bool PublicReleaseResponse(GameProject project, int fans, bool diehard)
    {
        Services.FanManager?.ChangeFans(casual: diehard ? 0 : fans, diehard: diehard ? fans : 0);
        project.DevLog.Add(Loc.Tr("sim.release.public_response"));
        return true;
    }

    private void ChangeStoryWorkday(Team team, bool advance)
    {
        var project = team.CurrentProject;
        if (team.Task != TeamTask.DevelopGame || project == null || project.IsReleased || project.ProductionWorkMonths <= 0) return;
        var dev = Services.GameDevManager;
        float work = dev.CalculateDevSpeed(team, project) * StoryEventBalance.Config.ReleaseResponse.StoryWorkdays /
            (_gm.WorkMonthDays * project.ProductionWorkMonths);
        if (advance) dev.CreditProductionProgress(project, work);
        else project.DevProgress = Mathf.Max(0, project.DevProgress - work);
    }

    private static string StoryWorkload(string label, bool increased) =>
        $"{label} · {Loc.Tr("panel.col_fatigue")} {(increased ? "+" : "−")}{StoryEventBalance.Config.ReleaseResponse.StoryEventFatigue:G}";

    private static void ApplyStoryWorkload(IEnumerable<Employee> staff, bool increased)
    {
        float change = StoryEventBalance.Config.ReleaseResponse.StoryEventFatigue * (increased ? 1 : -1);
        foreach (var employee in staff) employee.Fatigue = Mathf.Clamp(employee.Fatigue + change, 0, 100);
    }

    private void ReserveMediationTime(IEnumerable<Team> teams)
    {
        var participants = teams.ToArray();
        ApplyStoryWorkload(participants.SelectMany(team => team.Members).Distinct(), true);
        foreach (var project in participants.Where(t => t.Task == TeamTask.DevelopGame)
            .Select(t => t.CurrentProject).Where(p => p != null && !p.IsReleased).Distinct())
            project.EstimatedMonths += StoryEventBalance.Config.ReleaseResponse.StoryWorkdays / (float)_gm.WorkMonthDays;
    }

    private void QueueStoryDecision(string title, string message, Color color,
        (string Label, Action Effect, int Cost, string Category) first,
        (string Label, Action Effect, int Cost, string Category) second, string key = null, Func<bool> valid = null,
        string firstPreview = null, string secondPreview = null)
    {
        bool settled = false;
        GameManager.StudioEventOption Option((string Label, Action Effect, int Cost, string Category) choice, string preview) =>
            new(Loc.Tr(choice.Label), () =>
            {
                if (settled || valid?.Invoke() == false || (choice.Cost > 0 && !_res.SpendMoney(choice.Cost, choice.Category))) return false;
                settled = true;
                choice.Effect?.Invoke();
                return true;
            }, () => !settled && valid?.Invoke() != false && (choice.Cost == 0 || _res.Money >= choice.Cost),
                choice.Label == "staff.bonus" ? $"{preview} · {Loc.Tr("story.paid.burnout_satisfaction")}" :
                PaidStoryPreview(choice.Cost, preview));
        _gm.QueueStudioEvent(key, valid, title, message, color, Option(first, firstPreview), Option(second, secondPreview));
    }

    private const string GroupRaisePrefix = "group-raise:";

    internal string TryQueueGroupRaise()
    {
        int month = _gm.GameMonth;
        var signers = _empMgr.Employees.Where(e => e.Satisfaction < 30 && !e.ConsideringOffer && e.CanProposeRaise(month)).ToList();
        if (signers.Count < 2) return null;

        var requests = signers.Where(employee => _gm.OfferStaffRetention(employee, PayReason.Morale)).ToArray();
        return requests.Length == 0 ? null : Loc.TrF("sim.internal.petition", requests[0].DisplayName, requests.Length);
    }

    internal void RestoreGroupRaises(Dictionary<string, int> eventMonths)
    {
        var staff = _empMgr.Employees.ToDictionary(employee => employee.Id);
        foreach (var (key, month) in eventMonths.Where(entry => entry.Key.StartsWith(GroupRaisePrefix, StringComparison.Ordinal)).ToArray())
        {
            if (month < 0 || month > _gm.GameMonth || _gm.GameMonth - month >= GameManager.ReportLifetimeMonths) continue;
            var signers = key[GroupRaisePrefix.Length..].Split(',')
                .Select(token => int.TryParse(token, out int id) ? staff.GetValueOrDefault(id) : null)
                .Where(employee => employee is { IsFounder: false } && employee.LastPayProposalMonth == month).Distinct().ToList();
            foreach (var employee in signers) _gm.RestorePetitionSalaryQuote(employee, month);
        }
    }

    public string PickInternalEvent()
    {
        if (_empMgr == null || !GodotObject.IsInstanceValid(_gm)) return null;
        var emps = _empMgr.Employees;
        if (emps.Count < 2) return null;
        var rng = IndustryReplay.For("story");

        // 办公室恋情
        var socialTeam = _teamMgr.Teams.FirstOrDefault(team => team.Task != TeamTask.None &&
            team.Members.Count(member => member.MonthsEmployed >= 3) >= 2);
        if (socialTeam != null && !_triggeredEvents.Contains($"romance_{_gm.GameMonth}"))
        {
            var coworkers = socialTeam.Members.Where(member => member.MonthsEmployed >= 3).ToArray();
            var a = coworkers[rng.Next(coworkers.Length)];
            var b = coworkers[rng.Next(coworkers.Length)];
            if (a.Id != b.Id)
            {
                _triggeredEvents.Add($"romance_{_gm.GameMonth}");
                var couple = new[] { a, b };
                bool AtStudio() => couple.All(emps.Contains);
                QueueStoryDecision(Loc.Tr("sim.internal.romance_title"),
                    Loc.TrF("sim.internal.romance_desc", a.DisplayName, b.DisplayName), new Color(0.9f, 0.5f, 0.7f),
                    ("sim.internal.romance_choiceA", () => {
                        var teams = _teamMgr.Teams.Where(team => team.Members.Any(couple.Contains)).ToArray();
                        foreach (var team in teams) ChangeStoryWorkday(team, false);
                        foreach (var person in couple) person.Satisfaction = Math.Min(100, person.Satisfaction + 10);
                        ApplyStoryWorkload(couple, true);
                    }, 0, null),
                    ("sim.internal.romance_choiceB", () => {
                        foreach (var person in couple) person.Satisfaction = Math.Max(0, person.Satisfaction - 15);
                        ApplyStoryWorkload(couple, false);
                    }, 0, null), valid: AtStudio,
                    firstPreview: StoryWorkload(Loc.Tr("sim.internal.romance_choiceA"), true),
                    secondPreview: StoryWorkload(Loc.Tr("sim.internal.romance_choiceB"), false));
                return Loc.TrF("sim.internal.romance_record", a.DisplayName, b.DisplayName);
            }
        }

        // 代码风格之争（恩怨系统）
        var techClean = emps.FirstOrDefault(e => e.Trait == EmployeeTrait.TechClean);
        var chill = emps.FirstOrDefault(e => e.Trait == EmployeeTrait.Chill);
        if (techClean != null && chill != null && _teamMgr.Teams.Any(team => team.Members.Contains(techClean) && team.Members.Contains(chill) && team.Task != TeamTask.None) && !_triggeredEvents.Contains($"code_war_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"code_war_{_gm.GameMonth}");
            _gm.ShowTriChoicePopup(Loc.Tr("story.code_war_title"), Loc.TrF("story.code_war_desc", techClean.DisplayName, chill.DisplayName),
                Loc.TrF("story.side_back", techClean.DisplayName), Loc.TrF("story.side_back", chill.DisplayName), Loc.Tr("story.side_neutral"),
                () => {
                    techClean.Satisfaction += 10; chill.Satisfaction -= 15;
                    chill.HoldingGrudge = true; chill.GrudgeTargetId = techClean.Id;
                    techClean.IsGrudgeTarget = true;
                    chill.RecordMemory(Loc.TrF("story.mem_grudge", techClean.DisplayName));
                },
                () => {
                    chill.Satisfaction += 10; techClean.Satisfaction -= 15;
                    techClean.HoldingGrudge = true; techClean.GrudgeTargetId = chill.Id;
                    chill.IsGrudgeTarget = true;
                    techClean.RecordMemory(Loc.TrF("story.mem_grudge", chill.DisplayName));
                },
                () => {
                    ReserveMediationTime(_teamMgr.Teams.Where(t => t.Members.Contains(techClean) || t.Members.Contains(chill)));
                    techClean.Satisfaction += 3; chill.Satisfaction += 3;
                    _gm.ShowPopup(Loc.Tr("story.mediate_ok"), Loc.Tr("story.mediate_ok_msg"), new Color(0.5f, 0.5f, 0.9f));
                },
                new Color(0.7f, 0.5f, 0.3f));
            return Loc.Tr("story.code_war_title");
        }

        // ── 事件链 B：怀恨员工消极怠工 ──
        foreach (var e in emps)
        {
            if (!e.HoldingGrudge || e.Satisfaction > 25) continue;
            var target = emps.FirstOrDefault(x => x.Id == e.GrudgeTargetId);
            if (target == null || !target.CanLeaveVoluntarily) continue;
            if (_triggeredEvents.Contains($"grudge_slack_{e.Id}")) continue;
            _triggeredEvents.Add($"grudge_slack_{e.Id}");
            e.HoldingGrudge = false; // 怨恨已释放
            target.IsGrudgeTarget = false;
            string title = Loc.Tr("story.grudge_slack_title");
            string desc = Loc.TrF("story.grudge_slack_desc", e.DisplayName, target.DisplayName);
            bool settled = false;
            bool Pending() => !settled && emps.Contains(e) && emps.Contains(target);
            bool CanDismiss() => Pending() && _res.Money >= _gm.StaffDismissalCost(target, EmployeeStaffingCosts.OrdinarySeveranceTerms);
            _gm.QueueStudioEvent(null, Pending, title, desc, new Color(0.85f, 0.2f, 0.2f),
                new GameManager.StudioEventOption(Loc.Tr("story.grudge_keep"), () => {
                    if (!Pending()) return false;
                    settled = true;
                    target.Satisfaction = Math.Max(0, target.Satisfaction - 10);
                    e.Satisfaction = Math.Min(100, e.Satisfaction + 5);
                    e.RecordMemory(Loc.Tr("story.mem_slack"));
                    return true;
                }),
                new GameManager.StudioEventOption(Loc.TrF("story.grudge_fire",
                    _gm.StaffDismissalCost(target, EmployeeStaffingCosts.OrdinarySeveranceTerms)), () => {
                    if (!CanDismiss() || !_empMgr.DismissEmployee(target, EmployeeStaffingCosts.OrdinarySeveranceTerms)) return false;
                    settled = true;
                    e.Satisfaction = Math.Min(100, e.Satisfaction + 15);
                    e.RecordMemory(Loc.Tr("story.mem_fire_grudge"));
                    _gm.ShowImportantEvent(Loc.Tr("story.fire_done"), Loc.TrF("story.fire_done_msg", target.DisplayName), new Color(0.9f, 0.3f, 0.3f));
                    return true;
                }, CanDismiss));
            return Loc.TrF("sim.internal.grudge", e.DisplayName, target.DisplayName);
        }

        // ── 事件链 C：竞品公司挖角 ──
        for (int i = emps.Count - 1; i >= 0; i--)
        {
            var e = emps[i];
            if (_gm.IndustrySchedulesPoaching || !e.CanLeaveVoluntarily || !e.HoldingGrudge || e.ConsideringOffer || e.PendingRaise != null) continue;
            string eventId = $"grudge_poach_{e.Id}";
            if (_triggeredEvents.Contains(eventId)) continue;
            // 50% 概率触发（怨恨积累后）
            if (rng.Next(100) < 50) continue;
            if (!_gm.TryMarketPoachingOffer(e, out float offer))
            {
                // 每次主动加薪最多提示一次，不占用实际挖角的事件标记。
                if (e.RaiseProtectionActive(_gm.GameMonth) &&
                    _triggeredEvents.Add($"grudge_poach_protected_{e.Id}_{e.LastVoluntaryRaiseMonth}"))
                    _gm.ShowToast(Loc.Tr("story.grudge_poach_title"), Loc.TrF("story.grudge_poach_protected", e.DisplayName), Colors.SteelBlue);
                continue;
            }
            string poacher = _compAI.Studios.Where(s => s.IsOperating).OrderBy(_ => rng.Next()).FirstOrDefault()?.Name ?? Loc.Tr("sim.internal.rival");
            if (_gm.OfferStaffRetention(e, PayReason.Rival, poacher, offer))
            {
                _triggeredEvents.Add(eventId);
                return Loc.TrF("sim.internal.pay_request", e.DisplayName);
            }
        }

        // ── 事件链 D：战场兄弟 — 恩怨者共同完成高分项目 → 和解 ──
        var devMgr = _gm.GetNodeOrNull<GameDevManager>("GameDevManager");
        foreach (var e in emps)
        {
            if (!e.HoldingGrudge) continue;
            var target = emps.FirstOrDefault(x => x.Id == e.GrudgeTargetId);
            if (target == null || _triggeredEvents.Contains($"reconcile_{e.Id}_{target.Id}")) continue;
            // 两人必须在同一团队，且该团队当前无项目(说明刚完成一个)
            var team = _teamMgr.Teams.FirstOrDefault(t =>
                t.Members.Contains(e) && t.Members.Contains(target));
            if (team == null || team.CurrentProject != null) continue;
            // 最近完成的高分项目
            var highProj = devMgr?.CompletedProjects?.LastOrDefault(p => p.FinalScore >= 85);
            if (highProj == null) continue;
            _triggeredEvents.Add($"reconcile_{e.Id}_{target.Id}");
            e.HoldingGrudge = false; target.IsGrudgeTarget = false;
            _gm.ShowPopup(
                Loc.Tr("story.reconcile_title"),
                Loc.TrF("story.reconcile_desc", e.DisplayName, target.DisplayName, highProj.Name),
                new Color(0.9f, 0.7f, 0.2f));
            e.Satisfaction += 15; target.Satisfaction += 15;
            e.RecordMemory(Loc.TrF("story.mem_reconcile", target.DisplayName));
            target.RecordMemory(Loc.TrF("story.mem_reconcile", e.DisplayName));
            e.Friends.Add(target.Id);
            return Loc.TrF("sim.internal.reconciliation", e.DisplayName, target.DisplayName);
        }

        // ── Mod 自定义事件 ──
        if (EventModDB.CustomEvents.Count > 0 && rng.Next(100) < 30)
        {
            var eligibleMods = EventModDB.CustomEvents.Where(entry => !entry.ContainsKey("releaseDefinition") &&
                entry.TryGetValue("id", out var key) && key.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(key.GetString()) && !_triggeredEvents.Contains($"mod_evt_{key.GetString()}_{_gm.GameMonth}") &&
                ModTechnologiesAllow(entry.TryGetValue("requiredTech", out var tech) ? tech : default)).ToArray();
            var customEvt = eligibleMods.Length > 0 ? eligibleMods[rng.Next(eligibleMods.Length)] : null;
            if (customEvt != null && customEvt.TryGetValue("id", out var evtId))
            {
                string title = (customEvt.TryGetValue("title", out var t) ? t.GetString() : null) ?? Loc.Tr("sim.story.mod_event");
                string desc = customEvt.TryGetValue("description", out var d) ? d.GetString() ?? "" : "";
                if (!string.IsNullOrEmpty(desc))
                {
                    _gm.ShowPopup(title, desc, new Color(0.5f, 0.3f, 0.8f));
                    _triggeredEvents.Add($"mod_evt_{evtId.GetString()}_{_gm.GameMonth}");
                    ModAPI.ProcessEventCallbacks(evtId.GetString());
                    return $"[Mod] {title}";
                }
            }
        }

        // ── 更多内部事件（国际化） ──
        if (emps.Count >= 3 && !_triggeredEvents.Contains($"promotion_{_gm.GameMonth}"))
        {
            var candidate = emps.Where(e => e.CanMentor && !e.IsCaptain && _teamMgr.TeamOf(e) != null)
                .OrderByDescending(e => e.Satisfaction).FirstOrDefault();
            if (candidate != null)
            {
                var team = _teamMgr.TeamOf(candidate);
                _triggeredEvents.Add($"promotion_{_gm.GameMonth}");
                bool settled = false;
                bool IsPending() => !settled && _empMgr.Employees.Contains(candidate) &&
                    _teamMgr.TeamOf(candidate) == team && team.Captain != candidate && candidate.CanMentor;
                bool Settle(bool promote)
                {
                    if (!IsPending()) return false;
                    if (promote && !_teamMgr.SetCaptain(team, candidate)) return false;
                    settled = true;
                    candidate.Satisfaction = Mathf.Clamp(candidate.Satisfaction + (promote ? 20 : -10), 0, 100);
                    ApplyStoryWorkload(new[] { candidate }, promote);
                    return true;
                }
                _gm.QueueStudioEvent(null, IsPending, Loc.Tr("evt.promotion_title"), Loc.TrF("evt.promotion_desc", candidate.DisplayName),
                    new Color(0.3f, 0.7f, 0.5f),
                    new GameManager.StudioEventOption(StoryWorkload(Loc.Tr("evt.promotion_yes"), true), () => Settle(true)),
                    new GameManager.StudioEventOption(StoryWorkload(Loc.Tr("evt.promotion_no"), false), () => Settle(false)));
                return Loc.TrF("sim.internal.promotion", candidate.DisplayName);
            }
        }
        if (!_triggeredEvents.Contains($"whistleblower_{_gm.GameMonth}"))
        {
            var lowSat = emps.Where(e => e.Satisfaction < 25).ToList();
            if (lowSat.Count >= 2)
            {
                _triggeredEvents.Add($"whistleblower_{_gm.GameMonth}");
                QueueStoryDecision(Loc.Tr("evt.whistleblower_title"), Loc.TrF("evt.whistleblower_desc", lowSat[0].DisplayName, lowSat[1].DisplayName),
                    new Color(0.9f, 0.3f, 0.2f),
                    ("story.paid.whistleblower", () => { foreach (var e in lowSat) e.Satisfaction += 20; }, 20_000, "welfare"),
                    ("evt.whistleblower_ignore", () => { foreach (var e in lowSat) e.Satisfaction -= 10; }, 0, null),
                    firstPreview: Loc.TrF("story.paid.affected_satisfaction", 20));
                return Loc.Tr("evt.whistleblower_title");
            }
        }
        if (!_triggeredEvents.Contains($"team_building_{_gm.GameMonth}") && _res != null && _res.Money > 100000)
        {
            _triggeredEvents.Add($"team_building_{_gm.GameMonth}");
            _gm.QueueStoryTeamBuilding(() =>
            {
                foreach (var e in emps.Where(e => e.Trait == EmployeeTrait.Ambitious)) e.Satisfaction -= 5;
            });
            return Loc.Tr("evt.teambuild_title");
        }
        if (!_triggeredEvents.Contains($"training_opp_{_gm.GameMonth}") && _res != null && _res.Money > 50000)
        {
            var junior = emps.FirstOrDefault(e => e.GetHighestLevel() <= 4);
            if (junior != null)
            {
                _triggeredEvents.Add($"training_opp_{_gm.GameMonth}");
                QueueStoryDecision(Loc.Tr("evt.training_title"), Loc.TrF("evt.training_desc", junior.DisplayName), new Color(0.3f, 0.5f, 0.9f),
                    ("story.paid.training", () => {
                        foreach (var skill in junior.Skills.Keys.ToArray()) junior.AddExp(skill, 20, true);
                        junior.Satisfaction += 10;
                    }, 20_000, "training"), ("evt.training_no", () => junior.Satisfaction -= 5, 0, null),
                    firstPreview: Loc.TrF("story.paid.training_effect", 20, 10));
                return Loc.TrF("sim.internal.training", junior.DisplayName);
            }
        }
        if (!_triggeredEvents.Contains($"hackathon_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"hackathon_{_gm.GameMonth}");
            var participant = emps.FirstOrDefault(e => !e.IsFounder) ?? emps[0];
            QueueStoryDecision(Loc.Tr("evt.hackathon_title"), Loc.Tr("evt.hackathon_desc"), new Color(0.6f, 0.3f, 0.9f),
                ("story.paid.hackathon", () => {
                    bool won = rng.Next(100) < 40;
                    _res.GainInspiration(won ? 20 : 4);
                    _gm.ShowPopup(Loc.Tr("evt.hackathon_result"), Loc.Tr(won ? "evt.hackathon_result_ok" : "story.choice.hackathon_result"),
                        won ? new Color(0.3f, 0.8f, 0.5f) : new Color(0.7f, 0.3f, 0.3f));
                }, 8_000, "hackathon"), ("evt.hackathon_no", () =>
                {
                    ApplyStoryWorkload([participant], false);
                    participant.Satisfaction -= 5;
                }, 0, null), firstPreview: Loc.Tr("story.choice.hackathon_paid"),
                secondPreview: Loc.TrF("story.choice.hackathon_skip", -StoryEventBalance.Config.ReleaseResponse.StoryEventFatigue));
            return Loc.Tr("evt.hackathon_title");
        }
        if (TryQueueGroupRaise() is { } petition) return petition;
        if (emps.Count >= 3 && !_triggeredEvents.Contains($"resign_scare_{_gm.GameMonth}"))
        {
            var unhappy = emps.Where(e => e.Satisfaction < 30 && !e.ConsideringOffer && e.CanProposeRaise(_gm.GameMonth))
                .OrderBy(e => e.Satisfaction).FirstOrDefault();
            if (unhappy != null && _gm.OfferStaffRetention(unhappy))
            {
                _triggeredEvents.Add($"resign_scare_{_gm.GameMonth}");
                return Loc.TrF("sim.internal.pay_request", unhappy.DisplayName);
            }
        }
        if (!_triggeredEvents.Contains($"new_recruit_{_gm.GameMonth}") && _res != null && _res.Money > 30000)
        {
            _triggeredEvents.Add($"new_recruit_{_gm.GameMonth}");
            var recruit = _empMgr.GenerateRecruit();
            int fee = recruit.GetHighestLevel() * 2500;
            var referrer = emps.First(e => !e.IsFounder);
            var rooms = _gm.GetNode<RoomManager>("RoomManager");
            _gm.QueueStudioEvent(Loc.Tr("evt.recruit_title"), Loc.TrF("evt.recruit_desc", recruit.DisplayName, recruit.GetHighestLevel(), fee),
                new Color(0.4f, 0.7f, 0.4f),
                new GameManager.StudioEventOption(Loc.Tr("evt.recruit_hire"), () =>
                {
                    var result = _empMgr.HireAtPrice(recruit, fee);
                    if (result != EmployeeManager.DrawStatus.Ready)
                    {
                        _gm.ShowPopup(Loc.Tr("evt.recruit_title"), result == EmployeeManager.DrawStatus.Full ? _gm.OfficeCapacityNotice :
                            Loc.Tr("evt.recruit_unavailable"), new Color(0.8f, 0.65f, 0.3f));
                        return false;
                    }
                    _gm.ShowPopup(Loc.Tr("evt.recruit_hired"), Loc.TrF("evt.recruit_hired_msg", recruit.DisplayName), new Color(0.3f, 0.7f, 0.4f));
                    return true;
                }, () => rooms.FreeWorkstations > 0 && _res.Money >= fee,
                    PaidStoryPreview(fee, Loc.TrF("story.choice.recruit_paid", recruit.Salary))),
                new GameManager.StudioEventOption(Loc.Tr("evt.recruit_pass"), () =>
                {
                    if (emps.Contains(referrer)) referrer.Satisfaction -= 5;
                    var trainer = emps.FirstOrDefault(e => e.IsFounder);
                    if (trainer != null) ApplyStoryWorkload([trainer], false);
                    return true;
                }, Preview: Loc.TrF("story.choice.recruit_skip", referrer.DisplayName, -StoryEventBalance.Config.ReleaseResponse.StoryEventFatigue)));
            return Loc.TrF("sim.internal.referral", recruit.DisplayName);
        }

        // ── 新内部事件 ──
        if (!_triggeredEvents.Contains($"burnout_{_gm.GameMonth}"))
        {
            var burnoutEmp = emps.Where(e => !e.IsFounder && e.PersonalLeaveDays == 0 && e.TrainingLeaveMonths == 0)
                .OrderByDescending(e => e.Fatigue).FirstOrDefault();
            if (burnoutEmp is { Fatigue: > 70 })
            {
                _triggeredEvents.Add($"burnout_{_gm.GameMonth}");
                var rules = StoryEventBalance.Config.ReleaseResponse;
                QueueStoryDecision(Loc.Tr("evt.burnout.title"), Loc.TrF("evt.burnout.desc", burnoutEmp.DisplayName), new Color(0.9f, 0.5f, 0.2f),
                    ("evt.burnout.optA", () => {
                        if (!_gm.SchedulePersonalLeave(burnoutEmp, rules.BurnoutLeaveDays)) return;
                        burnoutEmp.Satisfaction += 15;
                    }, 0, null),
                    ("staff.bonus", () => burnoutEmp.Satisfaction += 10, rules.BurnoutBonus, "salary"),
                    valid: () => emps.Contains(burnoutEmp) && burnoutEmp.PersonalLeaveDays == 0 && burnoutEmp.TrainingLeaveMonths == 0,
                    firstPreview: $"{Loc.Tr("ui.progress")} − · {Loc.TrF("interface.team.vacation_days", rules.BurnoutLeaveDays)}",
                    secondPreview: Loc.TrF("story.paid.one_satisfaction", 10));
                _gm.RecordStoryBurnout(burnoutEmp);
                return null;
            }
        }
        if (!_triggeredEvents.Contains($"team_conflict_{_gm.GameMonth}") && _teamMgr.Teams.Count > 0)
        {
            var conflictTeam = _teamMgr.Teams[rng.Next(_teamMgr.Teams.Count)];
            if (conflictTeam.Members.Count >= 2)
            {
                var m1 = conflictTeam.Members[rng.Next(conflictTeam.Members.Count)];
                var m2 = conflictTeam.Members[rng.Next(conflictTeam.Members.Count)];
                if (m1.Id != m2.Id)
                {
                    _triggeredEvents.Add($"team_conflict_{_gm.GameMonth}");
                    _gm.ShowChoicePopup(Loc.Tr("evt.team_conflict.title"), Loc.TrF("evt.team_conflict.desc", m1.DisplayName, m2.DisplayName),
                        Loc.Tr("evt.team_conflict.optA") + $" · {Loc.Tr("ui.progress")} −", Loc.Tr("evt.team_conflict.optB"),
                        () => { ReserveMediationTime([conflictTeam]); m1.Satisfaction += 10; m2.Satisfaction += 10; var p = conflictTeam.CurrentProject; if (p != null) p.TechDebt = Mathf.Max(0, p.TechDebt - 3); },
                        () => { ChangeStoryWorkday(conflictTeam, true); m1.Satisfaction -= 10; m2.Satisfaction -= 10; if (conflictTeam.CurrentProject != null) conflictTeam.CurrentProject.TechDebt += 5; },
                        new Color(0.8f, 0.3f, 0.3f));
                    return Loc.TrF("sim.internal.conflict", m1.DisplayName, m2.DisplayName);
                }
            }
        }

        // ── 更多内部事件 ──
        if (!_triggeredEvents.Contains($"founder_speech_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"founder_speech_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("evt.founder_speech.title"), Loc.Tr("evt.founder_speech.desc"),
                StoryWorkload(Loc.Tr("evt.founder_speech.optA"), true), StoryWorkload(Loc.Tr("evt.founder_speech.optB"), false),
                () => { ApplyStoryWorkload(emps.Where(e => e.IsFounder), true); _res.GainInspiration(10); Services.FanManager?.ChangeFans(casual: 300); },
                () => DeclineStoryOpportunity(emps.Where(e => e.IsFounder)),
                new Color(0.4f, 0.3f, 0.8f));
            return Loc.Tr("evt.founder_speech.title");
        }

        return null;
    }

    // ══════════════════ P3: 灵感碎片 ══════════════════

    public struct InspirationFragment
    {
        public string Name;
        public string Source;
        public string EffectDesc;
        public float Bonus;
    }

    public void GainInspirationFragment(int amount)
    {
        var r = IndustryReplay.For("story");
        string[] sources = {
            "sim.inspiration.dream_story", "sim.inspiration.shower_story", "sim.inspiration.player_story", "sim.inspiration.expo_story",
            "sim.inspiration.contractor_story", "sim.inspiration.coffee_story", "sim.inspiration.book_story", "sim.inspiration.indie_story"
        };
        string[] features = {
            "sim.inspiration.bullet_time", "sim.inspiration.weather", "sim.inspiration.nonlinear", "sim.inspiration.watercolor",
            "sim.inspiration.destruction", "sim.inspiration.stealth", "sim.inspiration.skill_tree", "sim.inspiration.environment",
            "sim.inspiration.dialogue", "sim.inspiration.random_maps"
        };
        int bonus = 3 + r.Next(3);
        var frag = new InspirationFragment
        {
            Name = Loc.Tr(features[r.Next(features.Length)]),
            Source = Loc.Tr(sources[r.Next(sources.Length)]),
            EffectDesc = Loc.TrF("sim.inspiration.effect", bonus),
            Bonus = bonus
        };
        Fragments.Add(frag);
        _res?.GainInspiration((int)frag.Bonus);
        // 不弹窗，静默增加 — 避免与灵感赌局重复
    }

    /// <summary>
    /// 消耗一个灵感碎片并应用到项目
    /// </summary>
    public string ConsumeFragment(GameProject proj, int index)
    {
        if (index < 0 || index >= Fragments.Count) return null;
        var frag = Fragments[index];
        float gained = proj.AdjustGameplay(frag.Bonus);
        proj.DevLog.Add(Loc.TrF("sim.inspiration.applied", frag.Name, frag.Source, gained));
        Fragments.RemoveAt(index);
        return frag.Name;
    }

    // ══════════════════ 意见①: 灵感赌局 ══════════════════

    /// <summary>开发中随机触发高风险创意提案</summary>
    public void PickInspirationGamble(GameProject proj, Team team)
    {
        if (_gm == null || proj == null || proj.Phase != DevPhase.Developing || proj.MonthsSpent < 1) return;
        if (_triggeredEvents.Contains($"gamble_{_gm.GameMonth}")) return;
        if (IndustryReplay.For("story").Next(100) > 20) return;

        bool CanGainProgress() => proj.DevProgress < GameDevManager.ProductionProgressLimit(proj, proj.MonthsSpent);
        var proposals = new (string name, string desc, string okB, Action onB, Color color, Func<bool> available)[]
        {
            (Loc.Tr("sim.gamble.rewrite_title"), Loc.Tr("sim.gamble.rewrite_desc"), Loc.Tr("sim.gamble.rewrite_yes"),
                () => { proj.EstimatedMonths += 2; proj.AdjustGameplay(15); _res.GainInspiration(30); proj.DevLog.Add(Loc.Tr("sim.gamble.rewrite_log")); },
                new Color(0.9f, 0.4f, 0.3f), null),
            (Loc.Tr("sim.gamble.art_title"), Loc.Tr("sim.gamble.art_desc"), Loc.Tr("sim.gamble.art_yes"),
                () => { proj.EstimatedMonths += 2; proj.GraphicsScore += 12; _res.GainInspiration(25); proj.DevLog.Add(Loc.Tr("sim.gamble.art_log")); },
                new Color(0.3f, 0.5f, 0.9f), null),
            (Loc.Tr("sim.gamble.ai_title"), Loc.Tr("sim.gamble.ai_desc"), Loc.Tr("sim.gamble.ai_yes"),
                () =>
                {
                    float before = proj.DevProgress;
                    proj.BugCount += 20;
                    Services.GameDevManager.CreditProductionProgress(proj, .15f);
                    proj.DevLog.Add(Loc.TrF("sim.gamble.ai_log", (proj.DevProgress - before) * 100));
                },
                new Color(0.2f, 0.7f, 0.7f), () => CanGainProgress() && proj.MonthsSpent >= 2 &&
                    _gm.StoryEventTechnologyMature("model") && _gm.WorldTechnology.CanUse(GameManager.PlayerTechCompany, "model")),
            (Loc.Tr("sim.gamble.mechanic_title"), Loc.Tr("sim.gamble.mechanic_desc"), Loc.Tr("sim.gamble.mechanic_yes"),
                () => { proj.EstimatedMonths += 3; proj.AdjustGameplay(20); _res.GainInspiration(35); proj.DevLog.Add(Loc.Tr("sim.gamble.mechanic_log")); },
                new Color(0.8f, 0.3f, 0.8f), null),
        };

        var eligible = proposals.Where(offer => offer.available?.Invoke() != false).ToArray();
        var p = eligible[IndustryReplay.For("story").Next(eligible.Length)];
        _triggeredEvents.Add($"gamble_{_gm.GameMonth}");
        bool afterMarketing = proj.MarketingSprintStarted;
        bool StillDeveloping() => !proj.IsReleased && proj.Phase == DevPhase.Developing &&
            proj.MarketingSprintStarted == afterMarketing && Services.GameDevManager.Projects.Contains(proj) &&
            _teamMgr.Teams.Any(t => t.Task == TeamTask.DevelopGame && t.CurrentProject == proj);
        _gm.QueueStudioEvent(null, StillDeveloping, p.name, p.desc, p.color,
            GameManager.StudioOption(Loc.Tr("sim.gamble.decline"), null),
            GameManager.StudioOption(p.okB, p.onB) with { Available = p.available });
    }

    // ══════════════════ 意见②: 行业动态墙 ══════════════════

    /// <summary>每月可能产生行业动态</summary>
    public void GenerateIndustryNews()
    {
        if (!GodotObject.IsInstanceValid(_gm) || _compAI == null || _compAI.Studios.Count == 0) return;

        var r = IndustryReplay.For("story");
        if (r.Next(100) > 22) return;

        if (_gm.GameMonth < 3 || !_gm.StoryEventSocialReady) return;
        var rivals = _compAI.Studios.Where(studio => studio.IsOperating).ToArray();
        if (rivals.Length == 0) return;
        var rival = rivals[r.Next(rivals.Length)];
        var recent = rival.Releases.Where(release => release.ReleaseMonth >= _gm.GameMonth - 1 &&
            release.ReleaseMonth <= _gm.GameMonth && release.Sales > 0).ToArray();
        var player = Services.GameDevManager.CompletedProjects.LastOrDefault(GameManager.StoryEventPaidAudience);
        var newsPool = new List<IndustryReplayNotice>();
        void Add(string key, string subject = null) => newsPool.Add(new("story.industry_news", "sim.news." + key, rival.Name, subject));
        if (rival.HasPlayerEngine && _compAI.UpcomingReleases.Any(entry => entry.studio == rival)) Add("engine_thanks");
        if (rival.HasPlayerEngine && recent.Any(release => release.Score >= 85 && release.RoyaltyRate > 0)) Add("engine_score");
        if (player != null && recent.Any(release => release.Genre == player.Genre)) Add("genre_jab", "genre." + player.Genre);
        if (player != null && recent.Any(release => release.Theme == player.Theme)) Add("theme_jab", "theme." + player.Theme);
        if (rival.Releases.Any(release => release.ReleaseMonth == _gm.GameMonth && release.MarketSales?.Account?.Receipts.Any(receipt =>
            receipt.Month == release.ReleaseMonth && receipt.Units >= 500_000) == true)) Add("sales");
        if (_gm.StoryRivalWonAward(rival.Name)) Add("awards");
        if (_gm.StoryRivalHiring(rival.Name)) Add("hiring");
        if (newsPool.Count == 0) return;
        var notice = newsPool[r.Next(newsPool.Count)];
        string news = notice.Message();
        IndustryFeed.Add(Loc.TrF("trend.history_fmt", _gm.CalendarYearAt(_gm.GameMonth), _gm.GameMonth % 12 + 1, news));
        if (IndustryFeed.Count > 20) IndustryFeed.RemoveAt(0);

        if (r.Next(100) < 30) // 30%概率弹窗提醒
            _gm.ShowReplayNotice(notice, new Color(0.3f, 0.5f, 0.8f));
    }

    // ══════════════════ 意见④: 粉丝社区互动 ══════════════════

    /// <summary>粉丝社区定期事件</summary>
    public void PickFanCommunityEvent()
    {
        if (!GodotObject.IsInstanceValid(_gm)) return;
        var rng = IndustryReplay.For("story");
        if (rng.Next(100) > 40) return;
        var fanMgr = Services.FanManager;
        var staff = _empMgr.Employees.Take(1);

        GameManager.StudioEventOption Fans(string key, int percent, int minimum, bool diehard = false,
            int cost = 0, string category = null, int loyaltyLoss = 0, bool? workload = null)
        {
            var effects = new List<string>();
            if (percent > 0) effects.Add(Loc.TrF(diehard ? "story.choice.diehard_pct" : "story.choice.casual_pct", percent, minimum));
            if (loyaltyLoss > 0) effects.Add(Loc.TrF("story.choice.diehard_loss", loyaltyLoss));
            if (workload.HasValue) effects.Add(Loc.TrF("story.choice.one_fatigue", (workload.Value ? 1 : -1) *
                StoryEventBalance.Config.ReleaseResponse.StoryEventFatigue));
            string preview = string.Join(" · ", effects);
            return new(Loc.Tr(key), () =>
            {
                if (cost > 0 && !_res.SpendMoney(cost, category)) return false;
                int count = diehard ? fanMgr.DiehardFans : fanMgr.CasualFans;
                int gain = Math.Max(minimum, (int)((long)count * percent / 100));
                fanMgr.ChangeFans(diehard: (diehard ? gain : 0) - loyaltyLoss, casual: diehard ? 0 : gain);
                if (workload.HasValue) ApplyStoryWorkload(staff, workload.Value);
                return true;
            }, () => cost == 0 || _res.Money >= cost, PaidStoryPreview(cost, preview));
        }

        GameManager.StudioEventOption EngineRep(string key, int change, int fanChange, bool workload) => new(Loc.Tr(key), () =>
        {
            _gm.Engines.ForEach(engine => engine.Reputation = Math.Max(0, engine.Reputation + change));
            if (fanChange != 0) fanMgr.ChangeFans(diehard: fanChange);
            ApplyStoryWorkload(staff, workload);
            return true;
        }, Preview: Loc.TrF("story.choice.engine_response", change, fanChange,
            (workload ? 1 : -1) * StoryEventBalance.Config.ReleaseResponse.StoryEventFatigue));

        var posts = new (string id, GameManager.StudioEventOption a, GameManager.StudioEventOption b, Color color)[]
        {
            ("voice", Fans("story.choice.voice", 10, 5, true, 30_000, "voice"),
                Fans("popup.fan_ignore", 0, 0, loyaltyLoss: 10, workload: false), new(.3f,.5f,.9f)),
            ("ama", Fans("story.choice.ama", 5, 3, true, 10_000, "ama"),
                Fans("sim.fan.busy", 0, 0, loyaltyLoss: 8, workload: false), new(.4f,.6f,.8f)),
            ("backlash", EngineRep("story.choice.reply", 3, 8, true),
                EngineRep("story.choice.delete", -5, -12, false), new(.9f,.3f,.2f)),
            ("art", Fans("story.choice.share_art", 5, 3, workload: true),
                Fans("story.choice.private_art", 2, 2, true, workload: true), new(.9f,.6f,.2f)),
            ("petition", Fans("story.choice.consider", 8, 5, true, workload: true),
                Fans("sim.fan.petition_refuse", 0, 0, loyaltyLoss: 12, workload: false), new(.5f,.5f,.9f)),
            ("speedrun", Fans("story.choice.speedrun", 10, 5, cost: 20_000, category: "community"),
                Fans("sim.fan.cheer", 2, 2, workload: true), new(.9f,.5f,.2f)),
            ("language", Fans("story.choice.language", 8, 5, cost: 50_000, category: "l10n"),
                Fans("story.choice.delay_language", 0, 0, loyaltyLoss: 50, workload: false), new(.2f,.7f,.3f)),
            ("bug", EngineRep("story.choice.hotfix", 5, 15, true),
                EngineRep("sim.fan.bug_later", -8, -15, false), new(.9f,.2f,.2f))
        };
        var game = Services.GameDevManager.CompletedProjects.LastOrDefault(project => GameManager.StoryEventPaidAudience(project) &&
            project.OriginalReleaseMonth < _gm.GameMonth);
        if (game == null || fanMgr.TotalFans < 30) return;
        var eligible = posts.Where(post => post.id switch
        {
            "voice" => game.StoryScore > 0 && game.AudioScore > 0 && _gm.StoryEventSocialReady && _gm.F18GameRegions(game).Contains("EA"),
            "ama" or "art" => _gm.StoryEventSocialReady,
            "backlash" => _gm.StoryEventSocialReady && game.FinalScore < 65 && _gm.Engines.Count > 0,
            "petition" => fanMgr.TotalFans >= 2000 && game.Platform != Platform.Mobile && _gm.StoryEventMobileReady &&
                Services.GameDevManager.NextPortPlatform(game) == Platform.Mobile,
            "speedrun" => (game.Genre is GameGenre.ACT or GameGenre.FPS or GameGenre.RAC) && game.FinalScore >= 75,
            "language" => game.StoryScore > 0 && _gm.F18GameRegions(game).Any(EconomicRegionCatalog.IsEmerging) && _gm.StoryEventSocialReady,
            "bug" => game.BugCount > 0 && _gm.StoryEventSocialReady && _gm.Engines.Count > 0,
            _ => false
        }).ToArray();
        if (eligible.Length == 0) return;
        var post = eligible[rng.Next(eligible.Length)];
        _gm.QueueStudioEvent(Loc.Tr($"sim.fan.{post.id}_title"), Loc.Tr($"sim.fan.{post.id}_desc"), post.color, post.a, post.b);
    }

    // ══════════════════ 人格驱动事件 ══════════════════

    /// <summary>根据员工性格触发随机个人事件</summary>
    public void PickPersonalityEvent(Employee emp)
    {
        if (emp == null || emp.MonthsEmployed < 1) return;
        var rng = IndustryReplay.For("story");

        switch (emp.Trait)
        {
            case EmployeeTrait.Workaholic:
                if (rng.Next(100) < 40)
                {
                    emp.Fatigue = Mathf.Max(0, emp.Fatigue - 8);
                    emp.Satisfaction += 5;
                    _gm.ShowPopup(Loc.Tr("story.workaholic"), Loc.TrF("story.workaholic_msg", emp.DisplayName), new Color(1f, 0.6f, 0.2f));
                }
                break;

            case EmployeeTrait.Genius:
                if (rng.Next(100) < 25)
                {
                    _res.GainInspiration(5);
                    emp.Satisfaction += 3;
                    _gm.ShowPopup(Loc.Tr("story.genius_idea"), Loc.TrF("story.genius_idea_msg", emp.DisplayName), new Color(0.2f, 0.7f, 0.9f));
                }
                if (emp.CanLeaveVoluntarily && rng.Next(100) < 8 && emp.MonthsEmployed > 12)
                {
                    _gm.OfferStaffRetention(emp, PayReason.Skill);
                }
                break;

            case EmployeeTrait.Mentor:
                if (rng.Next(100) < 30 && _empMgr.Employees.Any(e => e.GetHighestLevel() < emp.GetHighestLevel()))
                {
                    var mentee = _empMgr.Employees.Where(e => e.GetHighestLevel() < emp.GetHighestLevel()).OrderBy(_ => rng.Next()).First();
                    // 给被指导者加经验
                    var topSkill = emp.Skills.OrderByDescending(kv => kv.Value.Level).First();
                    mentee.AddExp(topSkill.Key, 30, true);
                    emp.Satisfaction += 2;
                    _gm.ShowPopup(Loc.Tr("story.mentor"), Loc.TrF("story.mentor_msg", emp.DisplayName, mentee.DisplayName, SkillName(topSkill.Key)), new Color(0.3f, 0.7f, 0.4f));
                }
                break;

            case EmployeeTrait.Sensitive:
                if (emp.Satisfaction < 50 && rng.Next(100) < 35)
                {
                    emp.Satisfaction -= 15;
                    _gm.ShowPopup(Loc.Tr("story.crash"), Loc.TrF("story.crash_msg", emp.DisplayName), new Color(0.8f, 0.3f, 0.5f));
                }
                break;

            case EmployeeTrait.Social:
                if (rng.Next(100) < 35 && _empMgr.Employees.Count >= 2)
                {
                    emp.Satisfaction += 8;
                    _gm.ShowPopup(Loc.Tr("story.social"), Loc.TrF("story.social_msg", emp.DisplayName), new Color(0.5f, 0.5f, 0.9f));
                    foreach (var e in _empMgr.Employees)
                        e.Satisfaction = Mathf.Min(100, e.Satisfaction + 3);
                }
                break;

            case EmployeeTrait.Perfectionist:
                if (rng.Next(100) < 30)
                {
                    emp.Fatigue += 10;
                    emp.Satisfaction -= 3;
                    _gm.ShowPopup(Loc.Tr("story.perfectionist"), Loc.TrF("story.perfectionist_msg", emp.DisplayName), new Color(0.7f, 0.4f, 0.7f));
                }
                break;

            case EmployeeTrait.Lucky:
                if (rng.Next(100) < 20)
                {
                    _res.GainInspiration(8);
                    _res.EarnMoney(20000, "story");
                    // 附加：增加随机小钱/灵感
                    _gm.ShowPopup(Loc.Tr("story.lucky"), Loc.TrF("story.lucky_msg", emp.DisplayName), new Color(0.2f, 0.9f, 0.2f));
                }
                break;

            case EmployeeTrait.Ambitious:
                if (emp.Satisfaction > 60 && emp.CompanyYears >= 2 && rng.Next(100) < 12)
                {
                    _gm.OfferStaffRetention(emp, PayReason.Skill);
                }
                break;

            case EmployeeTrait.LoneWolf:
                if (rng.Next(100) < 25)
                {
                    emp.Fatigue -= 5;
                    emp.Satisfaction += 5;
                    _gm.ShowPopup(Loc.Tr("story.lonewolf"), Loc.TrF("story.lonewolf_msg", emp.DisplayName), new Color(0.4f, 0.5f, 0.6f));
                }
                break;

            case EmployeeTrait.TechClean:
                var debtMgr = Services.TechDebtManager;
                if (debtMgr != null && debtMgr.ComputeTotalDebt() > 40 && rng.Next(100) < 30)
                {
                    _gm.ShowPopup(Loc.Tr("story.techclean"), Loc.TrF("story.techclean_msg", emp.DisplayName), new Color(0.3f, 0.8f, 0.3f));
                    foreach (var eng in _gm.Engines)
                        eng.TechDebt = Mathf.Max(0, eng.TechDebt - 3);
                }
                break;

            case EmployeeTrait.Nostalgic:
                if (emp.CompanyYears >= 3 && rng.Next(100) < 20)
                {
                    emp.Satisfaction += 10;
                    _gm.ShowReplayNotice(new("story.nostalgic", "story.nostalgic_msg", People: [IndustryReplayPerson.Of(emp)]), new Color(0.7f, 0.6f, 0.4f));
                }
                break;

            case EmployeeTrait.Chill:
                if (rng.Next(100) < 25)
                {
                    emp.Fatigue = Mathf.Max(0, emp.Fatigue - 10);
                    _gm.ShowPopup(Loc.Tr("story.zen"), Loc.TrF("story.zen_msg", emp.DisplayName), new Color(0.5f, 0.7f, 0.5f));
                }
                break;
        }
    }

    private static string SkillName(SkillType s) => s.Name();

    // ══════════════════ 趣味事件池 ══════════════════
    // 每月5%概率触发，提供"哇塞/我靠/哈哈哈"时刻

    internal void QueuePrankDecision(Employee employee, FanManager fans)
    {
        _gm.ShowChoicePopup(Loc.Tr("sim.story.prank_title"), Loc.TrF("sim.story.prank_desc", employee.DisplayName),
            StoryWorkload(Loc.Tr("sim.story.prank_yes"), true), StoryWorkload(Loc.Tr("story.choice.prank_safe"), false),
            () => {
                fans?.ChangeFans(casual: StoryEventBalance.Config.ReleaseResponse.PrankFans);
                ApplyStoryWorkload([employee], true);
                _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject != null)?.CurrentProject?.DevLog.Add(Loc.Tr("sim.story.prank_log"));
            },
            () => { ApplyStoryWorkload([employee], false); fans?.ChangeFans(casual: -50, diehard: 5); }, new Color(0.5f, 0.8f, 0.3f));
    }

    public void PickJuicyEvent()
    {
        if (_teamMgr == null || !GodotObject.IsInstanceValid(_gm)) return;
        var rng = IndustryReplay.For("story");
        var candidates = new List<Action>();

        var staff = _empMgr.Employees.Take(1);

        var devTeams = _teamMgr.Teams.Where(t => t.Task == TeamTask.DevelopGame &&
            t.CurrentProject is { Phase: DevPhase.Developing, MonthsSpent: >= 1 }).ToList();
        var hasDev = devTeams.Count > 0;

        var games = Services.GameDevManager.CompletedProjects.Where(GameManager.StoryEventPaidAudience).ToArray();
        var audienceGame = games.LastOrDefault(game => game.OriginalReleaseMonth < _gm.GameMonth);
        var memorial = games.LastOrDefault(game => game.OnlineServices &&
            _gm.IndustryServiceLifeMonthsSinceEnd(game.DesktopId) == 12);

        // ── 开发期间事件 ──
        if (hasDev)
        {
            var proj = devTeams[0].CurrentProject;

            // 1. 员工疯狂创意
            var creativeEmp = devTeams[0].Members.FirstOrDefault(e =>
                e.Trait == EmployeeTrait.Genius && !_triggeredEvents.Contains($"crazy_{_gm.GameMonth}"));
            if (creativeEmp != null && proj.Phase == DevPhase.Developing)
                candidates.Add(() =>
                {
                    var proposals = new (string title, string desc, string optA, string optB, Action onA, Action onB)[]
                    {
                        (Loc.Tr("sim.personal.rhythm_title"), Loc.TrF("sim.personal.rhythm_desc", creativeEmp.DisplayName),
                            Loc.Tr("sim.personal.rhythm_yes"), Loc.Tr("sim.personal.rhythm_no"),
                            () => { proj.EstimatedMonths += 2; proj.AdjustGameplay(15); },
                            () => { ApplyStoryWorkload([creativeEmp], false); creativeEmp.Satisfaction -= 20; proj.StabilityScore += 3; }),
                        (Loc.Tr("sim.personal.cats_title"), Loc.TrF("sim.personal.cats_desc", creativeEmp.DisplayName),
                            Loc.Tr("sim.personal.cats_yes"), Loc.Tr("sim.personal.cats_no"),
                            () => { proj.EstimatedMonths += 1; proj.AdjustGameplay(3); creativeEmp.Satisfaction += 10; },
                            () => { ApplyStoryWorkload([creativeEmp], false); creativeEmp.Satisfaction -= 5; proj.StabilityScore += 2; }),
                        (Loc.Tr("sim.personal.cheese_title"), Loc.TrF("sim.personal.cheese_desc", creativeEmp.DisplayName),
                            Loc.Tr("sim.personal.cheese_yes"), Loc.Tr("sim.personal.cheese_no"),
                            () => { proj.EstimatedMonths += 1; proj.AdjustGameplay(IndustryReplay.For("story").Next(1, 13)); },
                            () => { ApplyStoryWorkload([creativeEmp], false); creativeEmp.Satisfaction -= 10; proj.StabilityScore += 2; }),
                    };
                    var p = proposals[rng.Next(proposals.Length)];
                    _triggeredEvents.Add($"crazy_{_gm.GameMonth}");
                    _gm.ShowChoicePopup(p.title, p.desc, p.optA, p.optB, p.onA, p.onB, new Color(0.8f, 0.4f, 0.9f));
                });

            // 2. 彩蛋事件
            var nostalgicEmp = devTeams[0].Members.FirstOrDefault(e =>
                e.Trait == EmployeeTrait.Nostalgic && !_triggeredEvents.Contains($"easter_{_gm.GameMonth}"));
            if (nostalgicEmp != null && games.Length > 0)
                candidates.Add(() =>
                {
                    _triggeredEvents.Add($"easter_{_gm.GameMonth}");
                    _gm.ShowChoicePopup(Loc.Tr("sim.personal.egg_title"),
                        Loc.TrF("sim.personal.egg_desc", nostalgicEmp.DisplayName),
                        Loc.Tr("sim.personal.egg_keep"), Loc.Tr("sim.personal.egg_remove"),
                        () => { proj.DevLog.Add(Loc.Tr("sim.personal.egg_log")); nostalgicEmp.Satisfaction += 5; ApplyStoryWorkload([nostalgicEmp], true); },
                        () => { ApplyStoryWorkload([nostalgicEmp], false); nostalgicEmp.Satisfaction -= 10; proj.StabilityScore += 2; },
                        new Color(0.9f, 0.7f, 0.2f));
                });
        }

        // ── 行业/对手事件 ──
        var publicRivals = _compAI.Studios.Where(studio => _gm.CanPublishRivalTaunt(studio.Name)).ToArray();
        if (publicRivals.Length > 0)
            candidates.Add(() => _gm.PublishRivalTaunt(publicRivals[rng.Next(publicRivals.Length)].Name));

        // ── 玩家/社区事件 ──
        var fanMgr = Services.FanManager;

        if (audienceGame != null && fanMgr.DiehardFans > 10 && !_triggeredEvents.Contains($"fanletter_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"fanletter_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("sim.story.letter_title"),
                    Loc.Tr("sim.story.letter_desc"),
                    Loc.Tr("sim.story.letter_public"), Loc.Tr("sim.story.letter_private"),
                    () => { fanMgr.ChangeFans(casual: Mathf.Max(10, (int)(fanMgr.CasualFans * 0.2f)), diehard: -1); ApplyStoryWorkload(staff, true); },
                    () => { fanMgr.ChangeFans(diehard: Mathf.Max(5, (int)(fanMgr.DiehardFans * 0.1f)), casual: -10); },
                    new Color(0.9f, 0.6f, 0.7f));
            });

        if (_gm.GameMonth > 6 && Services.ServerManager?.FundedCapacity > 0 && !_triggeredEvents.Contains($"catkey_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"catkey_{_gm.GameMonth}");
                var catFanMgr = _gm.GetNodeOrNull<FanManager>("FanManager");
                var catEmpMgr = _gm.GetNodeOrNull<EmployeeManager>("EmployeeManager");
                _gm.ShowChoicePopup(Loc.Tr("sim.story.cat_title"),
                    Loc.Tr("sim.story.cat_desc"),
                    StoryWorkload(Loc.Tr("sim.story.cat_adopt"), true), StoryWorkload(Loc.Tr("story.choice.cat_rehome"), false),
                    () => {
                        catFanMgr?.ChangeFans(casual: 500, diehard: 50);
                        if (catEmpMgr != null) foreach (var e in catEmpMgr.Employees) e.Satisfaction += 5;
                        ApplyStoryWorkload(_empMgr.Employees.Take(1), true);
                    },
                    () => { ApplyStoryWorkload(staff, false); fanMgr.ChangeFans(diehard: 5); foreach (var e in staff) e.Satisfaction -= 5; },
                    new Color(1f, 0.6f, 0.2f));
            });

        var highScoreProj = games
            .FirstOrDefault(p => p.FinalScore >= 85 && _gm.GameMonth - p.OriginalReleaseMonth >= 6);
        if (highScoreProj != null && !HasCampaignEvent($"textbook_{highScoreProj.DesktopId}") && !ReleaseSeen(highScoreProj, "education_use"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"textbook_{highScoreProj.DesktopId}");
                var res = Services.ResourceManager;
                _gm.ShowChoicePopup(Loc.Tr("sim.story.textbook_title"),
                    Loc.TrF("sim.story.textbook_desc", highScoreProj.Name),
                    Loc.Tr("sim.story.free_license"), Loc.Tr("sim.story.paid_license"),
                    () => { _gm.Engines.ForEach(e => e.Reputation += 30); fanMgr.ChangeFans(casual: 100); ApplyStoryWorkload(staff, true); },
                    () => { res.EarnMoney(100000, "textbook"); fanMgr.ChangeFans(casual: -50); },
                    new Color(0.3f, 0.7f, 0.9f));
            });

        if (!_triggeredEvents.Contains($"holiday_{_gm.GameMonth}") && _gm.GameMonth % 12 == 11 &&
            _teamMgr.Teams.Any(t => t.Task == TeamTask.DevelopGame && t.CurrentProject != null))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"holiday_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("sim.story.holiday_title"),
                    Loc.Tr("sim.story.holiday_desc"),
                    Loc.Tr("sim.story.holiday_break") + $" · {Loc.Tr("ui.progress")} −",
                    Loc.Tr("sim.story.holiday_work") + $" · {Loc.Tr("ui.progress")} +",
                    () => {
                        foreach (var team in _teamMgr.Teams) ChangeStoryWorkday(team, false);
                        _empMgr.Employees.ForEach(e => e.Satisfaction = Mathf.Min(100, e.Satisfaction + 20));
                    },
                    () => {
                        foreach (var team in _teamMgr.Teams) ChangeStoryWorkday(team, true);
                        _empMgr.Employees.ForEach(e => e.Fatigue = Mathf.Min(100, e.Fatigue + 20));
                    },
                    new Color(0.2f, 0.8f, 0.2f));
            });

        // ── 更多趣味事件 ──
        if (hasDev && _gm.MonthInYear == 4 && _empMgr.Employees.Count > 0 && !_triggeredEvents.Contains($"prank_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"prank_{_gm.GameMonth}");
                var emp = _empMgr.Employees[_rng.Next(_empMgr.Employees.Count)];
                QueuePrankDecision(emp, fanMgr);
            });
        if (games.Any(game => game.OnlineServices && _gm.GameMonth - game.OriginalReleaseMonth >= 2) &&
            _gm.StoryEventTechnologyMature("net_v2") && !_triggeredEvents.Contains($"esports_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"esports_{_gm.GameMonth}");
                var projName = games.Last(game => game.OnlineServices && _gm.GameMonth - game.OriginalReleaseMonth >= 2).Name;
                QueueStoryDecision(Loc.Tr("sim.story.esports_title"), Loc.TrF("sim.story.esports_desc", projName), new Color(0.3f, 0.6f, 0.9f),
                    ("sim.story.esports_sponsor", () => fanMgr?.ChangeFans(casual: 600), 20_000, "esports"),
                    ("story.choice.esports_skip_label", () => fanMgr.ChangeFans(casual: -100, diehard: 15), 0, null),
                    firstPreview: Loc.Tr("story.choice.esports_paid"), secondPreview: Loc.Tr("story.choice.esports_skip"));
            });
        if (audienceGame != null && _gm.GameMonth - audienceGame.OriginalReleaseMonth >= 2 && !_triggeredEvents.Contains($"cafe_collab_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"cafe_collab_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("sim.story.cafe_title"), Loc.Tr("sim.story.cafe_desc"),
                    Loc.Tr("sim.story.cafe_license"), Loc.Tr("sim.story.free_license"),
                    () => { _res.EarnMoney(20000, "collab"); fanMgr.ChangeFans(casual: 400); ApplyStoryWorkload(staff, true); },
                    () => fanMgr.ChangeFans(casual: 800, diehard: -25),
                    new Color(0.6f, 0.4f, 0.2f));
            });
        if (hasDev && _gm.GameMonth >= 6 && _empMgr.Employees.Count >= 2 && !_triggeredEvents.Contains($"game_jam_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"game_jam_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("sim.story.jam_title"), Loc.Tr("sim.story.jam_desc"),
                    StoryWorkload(Loc.Tr("sim.story.jam_yes"), true), StoryWorkload(Loc.Tr("sim.story.jam_busy"), false),
                    () => { ApplyStoryWorkload(_empMgr.Employees.Take(1), true); if (fanMgr != null) fanMgr.ChangeFans(casual: 200); if (_res != null) _res.GainInspiration(15); _gm.ShowPopup(Loc.Tr("sim.story.jam_result"), Loc.Tr("sim.story.jam_result_desc"), new Color(0.3f, 0.8f, 0.5f)); },
                    () => { ApplyStoryWorkload(staff, false); fanMgr.ChangeFans(casual: -40, diehard: 5); },
                    new Color(0.7f, 0.3f, 0.8f));
            });
        if (audienceGame != null && _gm.StoryEventVideoReady && !_triggeredEvents.Contains($"podcast_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"podcast_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("sim.story.podcast_title"), Loc.Tr("sim.story.podcast_desc"),
                    StoryWorkload(Loc.Tr("sim.story.podcast_yes"), true), StoryWorkload(Loc.Tr("evt.press_interview.optB"), false),
                    () => { ApplyStoryWorkload(_empMgr.Employees.Take(1), true); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); var p = _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject != null)?.CurrentProject; if (p != null) p.MarketingHype = Mathf.Min(100, p.MarketingHype + 10); },
                    () => { ApplyStoryWorkload(staff, false); fanMgr.ChangeFans(casual: -60, diehard: 5); },
                    new Color(0.4f, 0.5f, 0.8f));
            });
        if (hasDev && devTeams[0].CurrentProject.BugCount > 0 && _gm.StoryEventSocialReady && !_triggeredEvents.Contains($"bug_bounty_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"bug_bounty_{_gm.GameMonth}");
                void FixBountyBugs(int count) => _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject != null)?.CurrentProject?.FixBugs(count);
                QueueStoryDecision(Loc.Tr("sim.story.bounty_title"), Loc.Tr("sim.story.bounty_desc"), new Color(0.9f, 0.6f, 0.1f),
                    ("story.choice.bounty_fund", () => { FixBountyBugs(15); fanMgr?.ChangeFans(diehard: 80); }, 5_000, "qa"),
                    ("sim.story.bounty_community", () => { FixBountyBugs(5); ApplyStoryWorkload(staff, true); fanMgr.ChangeFans(casual: 20, diehard: -20); }, 0, null),
                    firstPreview: Loc.Tr("story.choice.bounty_paid"), secondPreview: StoryWorkload(Loc.Tr("story.choice.bounty_free"), true));
            });
        if (memorial != null && !_triggeredEvents.Contains($"memorial_{memorial.DesktopId}"))
        {
            _triggeredEvents.Add($"memorial_{memorial.DesktopId}");
            var lastGameName = memorial.Name;
            QueueStoryDecision(Loc.Tr("sim.story.memorial_title"), Loc.TrF("sim.story.memorial_desc", lastGameName), new Color(0.5f, 0.5f, 0.6f),
                ("sim.story.memorial_host", () => fanMgr?.ChangeFans(diehard: 200), 10_000, "community"),
                ("sim.story.memorial_silent", () => fanMgr.ChangeFans(casual: 20, diehard: -40), 0, null),
                firstPreview: Loc.Tr("story.choice.memorial_paid"), secondPreview: Loc.Tr("story.choice.memorial_free"));
            return;
        }
        if (_gm.StoryEventSocialReady && games.Any(game => _gm.GameMonth - game.OriginalReleaseMonth >= 2 &&
            Services.GameDevManager.CompletedProjects.Any(addon => addon.BaseProject == game && addon.PostRelease == PostReleaseType.ModKit)) &&
            !_triggeredEvents.Contains($"mod_contest_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"mod_contest_{_gm.GameMonth}");
                QueueStoryDecision(Loc.Tr("sim.story.mod_contest_title"), Loc.Tr("sim.story.mod_contest_desc"), new Color(0.6f, 0.5f, 0.3f),
                    ("story.choice.mod_fund", () => fanMgr?.ChangeFans(casual: 600, diehard: 200), 20_000, "community"),
                    ("sim.story.mod_contest_help", () => { fanMgr.ChangeFans(diehard: 100); ApplyStoryWorkload(staff, true); }, 0, null),
                    firstPreview: Loc.Tr("story.choice.mod_paid"),
                    secondPreview: $"{Loc.Tr("story.choice.mod_free")} · {Loc.TrF("story.choice.one_fatigue", StoryEventBalance.Config.ReleaseResponse.StoryEventFatigue)}");
            });
        if (_empMgr.Employees.Count >= 2 && games.Any(game => game.OriginalReleaseMonth >= _gm.GameMonth - 2) &&
            !_triggeredEvents.Contains($"retro_retrospective_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"retro_retrospective_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("sim.story.retro_title"), Loc.Tr("sim.story.retro_desc"),
                    StoryWorkload(Loc.Tr("sim.story.retro_yes"), true), StoryWorkload(Loc.Tr("sim.story.retro_skip"), false),
                    () => { ApplyStoryWorkload(_empMgr.Employees.Take(1), true); foreach (var e in _empMgr.Employees) e.Satisfaction += 5; var p = _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject != null)?.CurrentProject; if (p != null) p.TechDebt = Mathf.Max(0, p.TechDebt - 5); },
                    () => { ApplyStoryWorkload(staff, false); fanMgr.ChangeFans(casual: -20, diehard: 5); },
                    new Color(0.4f, 0.6f, 0.8f));
            });
        if (audienceGame is { AudioScore: > 0 } && !_triggeredEvents.Contains($"game_music_remix_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"game_music_remix_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("sim.story.remix_title"), Loc.Tr("sim.story.remix_desc"),
                    StoryWorkload(Loc.Tr("sim.story.remix_promote"), true), Loc.Tr("sim.story.remix_license"),
                    () => {
                        ApplyStoryWorkload(_empMgr.Employees.Take(1), true);
                        fanMgr?.ChangeFans(casual: 400);
                        var p = _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject != null)?.CurrentProject;
                        if (p != null) p.AudioScore += 1;
                    },
                    () => {
                        _res.EarnMoney(StoryEventBalance.Config.ReleaseResponse.RemixLicenseFee, "collab");
                        fanMgr?.ChangeFans(casual: 100, diehard: -25);
                    },
                    new Color(0.5f, 0.3f, 0.9f));
            });
        // ── 新事件 ──
        if (hasDev && _gm.StoryEventHandheldReady && _gm.StoryEventChannelMature("store") &&
            devTeams[0].CurrentProject.MarketingSprintStarted &&
            !_triggeredEvents.Contains($"steam_deck_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"steam_deck_{_gm.GameMonth}");
                var pName = devTeams[0].CurrentProject?.Name ?? "";
                QueueStoryDecision(Loc.Tr("evt.steam_deck.title"), Loc.TrF("evt.steam_deck.desc", pName), new Color(0.3f, 0.6f, 0.9f),
                    ("story.paid.steam_deck", () => {
                        var project = devTeams[0].CurrentProject;
                        if (project != null) project.MarketingHype = Mathf.Min(100, project.MarketingHype + 15);
                        fanMgr?.ChangeFans(casual: 400);
                    }, 30_000, "platform"), ("evt.steam_deck.optB", () => fanMgr?.ChangeFans(casual: -100, diehard: 15), 0, null),
                    firstPreview: Loc.Tr("story.choice.deck_paid"), secondPreview: Loc.Tr("story.choice.deck_skip"));
            });
        if (audienceGame != null && _gm.StoryEventSocialReady && !_triggeredEvents.Contains($"player_art_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"player_art_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("evt.fan_art.title"), Loc.Tr("evt.fan_art.desc"),
                    StoryWorkload(Loc.Tr("evt.fan_art.optA"), true), StoryWorkload(Loc.Tr("evt.fan_art.optB"), false),
                    () => {
                        var rules = StoryEventBalance.Config.ReleaseResponse;
                        fanMgr?.ChangeFans(casual: rules.FanArtCasual, diehard: rules.FanArtDiehard);
                        ApplyStoryWorkload(_empMgr.Employees.Take(1), true);
                    },
                    () => { fanMgr?.ChangeFans(diehard: 50, casual: -50); ApplyStoryWorkload(_empMgr.Employees.Take(1), false); },
                    new Color(0.9f, 0.4f, 0.6f));
            });
        // ── 新趣味事件 ──
        if (hasDev && _gm.StoryEventVideoReady && devTeams[0].CurrentProject.MarketingSprintStarted &&
            !_triggeredEvents.Contains($"dev_vlog_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"dev_vlog_{_gm.GameMonth}");
                var projN = devTeams[0].CurrentProject?.Name ?? "";
                _gm.ShowChoicePopup(Loc.Tr("evt.dev_vlog.title"), Loc.TrF("evt.dev_vlog.desc", projN),
                    StoryWorkload(Loc.Tr("evt.dev_vlog.optA"), true), StoryWorkload(Loc.Tr("evt.dev_vlog.optB"), false),
                    () => { ApplyStoryWorkload(_empMgr.Employees.Take(1), true); if (fanMgr != null) fanMgr.ChangeFans(casual: 600); var p = devTeams[0].CurrentProject; if (p != null) p.MarketingHype = Mathf.Min(100, p.MarketingHype + 10); },
                    () => { ApplyStoryWorkload(staff, false); fanMgr.ChangeFans(casual: -60, diehard: 5); },
                    new Color(0.8f, 0.3f, 0.5f));
            });
        if (audienceGame != null && _gm.GameMonth >= 6 && !_triggeredEvents.Contains($"press_interview_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"press_interview_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("evt.press_interview.title"), Loc.Tr("evt.press_interview.desc"),
                    StoryWorkload(Loc.Tr("evt.press_interview.optA"), true), StoryWorkload(Loc.Tr("evt.press_interview.optB"), false),
                    () => { ApplyStoryWorkload(_empMgr.Employees.Take(1), true); _gm.Engines.ForEach(e => e.Reputation += 10); if (fanMgr != null) fanMgr.ChangeFans(casual: 300); },
                    () => { ApplyStoryWorkload(staff, false); fanMgr.ChangeFans(casual: -50, diehard: 5); },
                    new Color(0.3f, 0.4f, 0.8f));
            });
        if (hasDev && devTeams[0].CurrentProject.MonthsSpent >= 2 && _compAI.Studios.Any(studio => studio.IsOperating &&
            studio.Releases.Any(release => release.Sales > 0 && release.Genre == devTeams[0].CurrentProject.Genre)) &&
            !_triggeredEvents.Contains($"collab_project_{_gm.GameMonth}"))
            candidates.Add(() =>
            {
                _triggeredEvents.Add($"collab_project_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("evt.collab_project.title"), Loc.Tr("evt.collab_project.desc"),
                    Loc.Tr("evt.collab_project.optA"), Loc.Tr("evt.collab_project.optB"),
                    () => { var p = devTeams[0].CurrentProject; if (p != null) p.EstimatedMonths += 3; if (fanMgr != null) { fanMgr.ChangeFans(casual: 800); fanMgr.ChangeFans(diehard: 150); } },
                    () => { devTeams[0].CurrentProject?.AdjustGameplay(3); fanMgr.ChangeFans(casual: -150); },
                    new Color(0.6f, 0.3f, 0.9f));
            });
        if (candidates.Count > 0 && rng.Next(100) <= 8) candidates[rng.Next(candidates.Count)]();
    }

    // ══════════════════ 季度审查 ══════════════════
    // 每3个月弹出趋势报告

    public void ShowQuarterlyReview()
    {
        if (_teamMgr == null || !GodotObject.IsInstanceValid(_gm)) return;
        var teams = _teamMgr.Teams.Where(t => t.CurrentProject != null).ToList();
        if (teams.Count == 0) return;

        var debtMgr = _gm.GetNodeOrNull<TechDebtManager>("TechDebtManager");
        float debt = debtMgr?.ComputeTotalDebt() ?? 0;
        var debtTrend = debt > 50 ? "🔴" : debt > 25 ? "🟡" : "🟢";

        var empMgr = Services.EmployeeManager;
        float avgSat = empMgr.Employees.Where(e => e.Id != 1).Select(e => e.Satisfaction).DefaultIfEmpty(70).Average();
        var satTrend = avgSat < 40 ? "🔴" : avgSat < 60 ? "🟡" : "🟢";

        var projLines = new System.Text.StringBuilder();
        foreach (var team in teams.Take(2))
        {
            var proj = team.CurrentProject;
            string phase = proj.Phase switch
            {
                DevPhase.Developing => $"{proj.DevProgress*100:F0}%",
                DevPhase.Polishing => Loc.TrF("sim.quarter.polish", proj.BugCount),
                _ => proj.Phase.Name()
            };
            projLines.AppendLine(Loc.TrF("development.post.project_name", proj.Name, phase));
        }

        string report = Loc.TrF("sim.quarter.debt", debtTrend, debt) +
                        Loc.TrF("sim.quarter.satisfaction", satTrend, avgSat) +
                        Loc.TrF("sim.quarter.cash", Services.ResourceManager.Money) +
                        $"{projLines}";

        // 竞争对手发行
        var compAI = Services.CompetitorAI;
        var recent = compAI.UpcomingReleases.Where(r => r.monthsUntil <= 1).Take(2).ToList();
        if (recent.Count > 0)
        {
            report += "\n";
            foreach (var r in recent)
                report += Loc.TrF("sim.quarter.rival", r.studio.Name, r.game.Name, r.game.Score);
        }

        int closedMonth = Math.Max(0, _gm.GameMonth - 1);
        _gm.QueueStudioReport("finance", "quarterly", closedMonth, FormattableString.Invariant($"{closedMonth}"),
            Loc.TrF("inbox.quarter", closedMonth % 12 / 3 + 1, _gm.CalendarYearAt(closedMonth)), report, Theme.Accent);
    }

    // ══════════════════ 叙事增强：开发里程碑事件 ══════════════════

    /// <summary>项目开发达到里程碑时触发叙事</summary>
    internal void ObserveProjectCrunch(GameProject project)
    {
        if (_gm.F19ProjectCrunchShare(project) <= 0) return;
        int month = _gm.GameMonth;
        if (!TryMarkCampaignEvent($"crunch-month/{project.DesktopId}/{month}")) return;
        if (_triggeredEvents.Remove($"crunch-month/{project.DesktopId}/{month - 1}"))
            TryMarkCampaignEvent($"crunch-two-months/{project.DesktopId}");
    }

    public void CheckDevMilestones(GameProject proj, Team team)
    {
        if (proj == null || proj.IsReleased || !GodotObject.IsInstanceValid(_gm)) return;
        var rng = IndustryReplay.For("story");

        // 首次达到50%进度
        if (proj.MonthsSpent >= 1 && proj.DevProgress >= 0.5f && TryMarkCampaignEvent($"milestone_half/{proj.DesktopId}"))
        {
            var messages = new[]
            {
                Loc.TrF("sim.milestone.half_frame", proj.Name),
                Loc.TrF("sim.milestone.half_hall", team?.Members.FirstOrDefault()?.DisplayName ?? Loc.Tr("panel.col_team")),
                Loc.Tr("sim.milestone.half_build"),
            };
            _gm.ShowToast(Loc.Tr("sim.milestone.half_title"), messages[rng.Next(messages.Length)], new Color(0.3f, 0.7f, 0.5f), 5f);
        }

        // 发售前最后一个月（打磨阶段第2月起）
        if (proj.Phase == DevPhase.Polishing && proj.PolishMonths >= 1 && TryMarkCampaignEvent($"final_stretch/{proj.DesktopId}"))
        {
            var messages = new[]
            {
                Loc.TrF("sim.milestone.sprint_polish", proj.Name),
                Loc.Tr("sim.milestone.sprint_coffee"),
            };
            _gm.ShowToast(Loc.Tr("sim.milestone.sprint_title"), messages[rng.Next(messages.Length)], new Color(0.9f, 0.6f, 0.2f), 5f);
        }
    }

    /// <summary>生成氛围开发日志条目</summary>
    public string GenerateFlavorLog(GameProject proj)
    {
        var rng = IndustryReplay.For("story");
        var logs = new List<string> { Loc.TrF("sim.devlog.idea", proj.Genre.Name()), Loc.Tr("sim.devlog.coffee") };
        if (proj.GraphicsScore > 0) logs.Add(Loc.TrF("sim.devlog.sketches", 3 + rng.Next(8)));
        if (proj.AudioScore > 0) logs.Add(Loc.Tr("sim.devlog.soundtrack"));
        if (proj.Blueprint != null) logs.Add(Loc.TrF("sim.devlog.design_doc", 10 + rng.Next(30)));
        if (proj.Playtest != null) logs.Add(Loc.Tr("sim.devlog.playtest"));
        if (proj.MarketingSprintStarted && proj.MarketingSprintSpent > 0)
        {
            logs.Add(Loc.TrF("sim.devlog.trailer", proj.Name));
            if (_gm.StoryEventSocialReady) logs.Add(Loc.TrF("sim.devlog.forums", proj.Name));
        }
        return logs[rng.Next(logs.Count)];
    }

    // ══════════════════ 跳票事件 ══════════════════
    public void TriggerDelayEvent(GameProject proj, int months, int reasonIndex)
    {
        string[] reasons = { Loc.Tr("delay.quality"), Loc.Tr("delay.tech"), Loc.Tr("delay.content"), Loc.Tr("delay.staff") };
        string reason = reasonIndex >= 0 && reasonIndex < reasons.Length ? reasons[reasonIndex] : reasons[0];

        var pool = new List<(string title, string desc)>
        {
            (Loc.TrF("sim.delay.announce_title", proj.Name), Loc.TrF("sim.delay.announce_body", reason, months)),
            (Loc.TrF("sim.delay.slip_title", proj.Name), Loc.TrF("sim.delay.slip_body", reason, proj.Name, months)),
            (Loc.TrF("sim.delay.update_title", proj.Name), Loc.TrF("sim.delay.update_body", months, reason)),
        };
        var pick = pool[_rng.Next(pool.Count)];
        _gm.ShowToast("📅", $"{pick.title}\n{pick.desc}", new Color(0.9f, 0.6f, 0.1f));
        IndustryFeed.Add(Loc.TrF("sim.delay.feed", _gm.GameMonth, pick.title));
    }

    // ══════════════════ 差评轰炸事件 ══════════════════
    public void TriggerReviewBomb() => TriggerReviewBomb(_gm.GetNodeOrNull<GameDevManager>("GameDevManager")?.CompletedProjects.LastOrDefault());

    internal void TriggerReviewBomb(GameProject project)
    {
        if (project == null || project.ExpectedScore <= 0) return;
        TryMarkCampaignEvent($"trust-promise/{_gm.GameMonth}/{project.DesktopId}");
    }

    private void ProcessReviewBomb(GameProject project)
    {
        const string prefix = "trust-promise/";
        if (!ReviewBombAvailable || !GameManager.StoryEventPaidAudience(project) || !_gm.StoryEventStoreTrade(project) ||
            _gm.BusinessDay - project.DesktopLaunchDay < 7 ||
            !_triggeredEvents.Any(key => key.StartsWith(prefix, StringComparison.Ordinal) && key.EndsWith("/" + project.DesktopId, StringComparison.Ordinal)) ||
            _triggeredEvents.Count(key => key.StartsWith(prefix, StringComparison.Ordinal) &&
                int.TryParse(key.Split('/')[1], out int month) && _gm.GameMonth - month <= 12) < 2 ||
            !TryMarkCampaignEvent($"trust-bomb/{project.DesktopId}")) return;
        var devMgr = Services.GameDevManager;
        string title = Loc.Tr("evt.review_bomb_title");
        string desc = Loc.TrF("evt.review_bomb_desc", project.Name);
        TryMarkCampaignEvent($"{TrustCollapsePending}/{project.DesktopId}");
        var fans = Services.FanManager;
        _gm.ShowChoicePopup($"🔥 {title}", desc + "\n" + Loc.TrF("story.trust.paid_launch", 1 - StoryEventBalance.Config.Trust.PresaleMultiplier),
            Loc.Tr("story.choice.bomb_public"), Loc.Tr("story.choice.bomb_quiet"),
            () =>
            {
                devMgr.PlayerTrust = Mathf.Min(100, devMgr.PlayerTrust + 5);
                devMgr.TrustHistory.Add(devMgr.PlayerTrust);
                fans.ChangeFans(casual: -100, diehard: 10);
            },
            () => fans.ChangeFans(casual: 50, diehard: -25), new Color(0.9f, 0.2f, 0.2f));
        IndustryFeed.Add($"[{_gm.GameMonth}] {title}");
    }

    private Random _rng => IndustryReplay.For("story");
}

public partial class GameManager
{
    internal bool ClosedNetworkAvailable => StoryEventTechnologyMature("network.fixed_broadband");
    internal bool StoryEventDrmActive => IndustryCommerceDrmActive;
    internal bool StoryEventStoreTrade(GameProject game) => game.Market?.Receipts.Any(receipt =>
        receipt.RegionalTrades?.Any(trade => trade.Units > 0 && trade.StoreNet > 0) == true) == true;

    internal bool StoryEventTechnologyMature(string id, int months = 3) => WorldTechnology.IsAvailable(id) &&
        WorldTechnology.FirstEvidence(id) is { } evidence &&
        (evidence.Month is int origin ? origin <= GameMonth - months : GameMonth >= months);

    internal bool StoryEventSocialReady => StoryEventTechnologyMature("network.fixed_broadband") &&
        StoryEventTechnologyMature("social");

    private AIStudio StoryPublisher(GameProject game) => HasIndustryCampaign && DigitalStoreAvailable &&
        StoryEventChannelMature("f2p") && game.OnlineServices && game.PriceModel == PriceModel.Free
        ? _competitor.Studios.FirstOrDefault(studio => studio.IsOperating && studio.Wallet.Available >= 100_000 &&
            Channels.RegionalPublishers.Values.Any(deal => deal.EndsBefore > GameMonth && deal.Name == studio.Name)) : null;

    internal bool StoryPublisherTermsAvailable(GameProject game) => StoryPublisher(game) != null;

    internal bool SettleStoryPublisherAdvance(GameProject game)
    {
        if (StoryPublisher(game) is not { } publisher) return false;
        publisher.PostCash(-100_000, StudioCashKind.Contract, game.Name, exact: -100_000m);
        game.AdIntensity = Math.Max(game.AdIntensity, .5f);
        return true;
    }

    internal bool HasRecentStoryCompetitor(GameProject game) => _competitor.Studios.Any(studio => studio.IsOperating &&
        studio.Releases.Any(release => release.ReleaseMonth >= GameMonth - 1 && release.ReleaseMonth <= GameMonth &&
            release.Genre == game.Genre && release.MarketSales?.Account?.Receipts.Any(receipt =>
                receipt.Month >= GameMonth - 1 && receipt.Units > 0 && receipt.RegionalTrades?.Any(trade => trade.Units > 0 &&
                    (trade.Platform == game.Platform || game.Platform == Platform.All) && F18GameRegions(game).Contains(trade.Region)) == true) == true));

    internal bool StoryRivalHiring(string rival) => MarketRivals.Firms.Any(firm => firm.Name == rival &&
        firm.EntrantRecruitment is { } plan && plan.EntryMonth < GameMonth && plan.ProcessedMonths < plan.Months && plan.Hired < plan.Target);

    internal bool StoryRivalWonAward(string rival) => MonthInYear == 1 && GameMonth > 0 &&
        _marketSys.AwardHistory.TryGetValue($"{CalendarYearAt(GameMonth - 1)}_studio_of_year", out var winner) && winner == rival;

    internal bool StoryEventHandheldReady => ShippedConsumerModels().Any(model => model.Board.Form == IndustryDevice.Handheld &&
        model.Players > 0 && model.FirstMonth <= GameMonth - 3);

    internal bool StoryEventMobileReady => EraPlatform(Platform.Mobile) && StoryEventChannelMature("store") &&
        ShippedConsumerModels().Any(model => model.Board.Form == IndustryDevice.Touch && model.FirstMonth <= GameMonth - 3 && model.Players > 0);

    internal bool StoryEventVideoReady => StoryEventTechnologyMature("network.fixed_broadband") &&
        StoryEventTechnologyMature("video");

    internal bool StoryEventChannelMature(string id, int months = 3)
    {
        bool Mature(IndustryCommerceTrial trial) => trial is { Proven: >= 0, Failed: < 0, Paused: false } &&
            trial.Proven <= GameMonth - months && trial.LastOperated >= GameMonth - 1;
        return Mature(Industry.Commerce?.Trials.GetValueOrDefault(id)) || MarketRivals.Firms.Any(firm =>
            IndependentRival(firm) && Mature(firm.EntrantCommerce?.Channels.Trials.GetValueOrDefault(id)));
    }

    internal static bool StoryEventPaidAudience(GameProject game) => game is { IsReleased: true, Sales: > 0 } &&
        GameDevManager.IsMarketEdition(game) && (game.Market == null || game.Market.Receipts.Any(receipt => receipt.Units > 0));

    // A store is a prerequisite for a subscription service. The subscription trial proves the channel itself.
    internal bool HasProvenReleaseChannel(string channel) =>
        Industry.Commerce?.Trials.GetValueOrDefault(channel) is { Proven: >= 0 } trial && trial.Proven <= GameMonth;

    internal bool CanPlacePhysicalRetailOrder(GameProject project)
    {
        if (project.Platform == Platform.Mobile) return false;
        var target = project.PlatformTarget;
        var medium = target?.Specification?.Medium;
        if (medium == null && target is { Own: false }) medium = RivalModel(target)?.Medium;
        if (medium.HasValue) return medium.Value != IndustryMedium.Digital;
        return project.Platform is not (Platform.Console or Platform.All) || CommerceMedium(project) != "download";
    }
}
