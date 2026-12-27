using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class IndustryCampaignData
{
    public bool NegativeCashAlertActive { get; set; }
}

public partial class GameManager
{
    private readonly IndustryMonthEvents _monthEvents = new();
    private readonly HashSet<string> _seenTeamResearchBreakthroughs = new(StringComparer.Ordinal);
    private bool _monthEventBaselinesReady;

    private static string MonthEventText(string zh, string en) => Loc.UiText(zh, en);

    private static IndustryMonthEventCategory MonthEventCategory(IndustryInboxSource source)
    {
        if (source.Kind == "governance" && source.Detail == "review.annual") return IndustryMonthEventCategory.AnnualBudget;
        if (source.Kind == "technology" || source.Kind == "board") return IndustryMonthEventCategory.Cto;
        if (source.Kind == "division") return IndustryMonthEventCategory.EngineeringApproval;
        if (source.Kind == "holiday-report") return IndustryMonthEventCategory.Release;
        if (source.Kind == "design-win") return IndustryMonthEventCategory.DesignWin;
        if (source.Kind == "equipment") return IndustryMonthEventCategory.EquipmentBid;
        if (source.Kind is "antitrust") return IndustryMonthEventCategory.TakeoverAntitrust;
        if (source.Kind is "rescue" or "insolvency") return IndustryMonthEventCategory.Cash;
        if (source.Kind is "audit" or "date-choice" or "rollover") return IndustryMonthEventCategory.Y2K;
        if (source.Kind == "strike") return IndustryMonthEventCategory.FrontierWall;
        if (source.Kind == "empire") return source.Detail == "takeover" ? IndustryMonthEventCategory.TakeoverAntitrust : IndustryMonthEventCategory.GiantWarning;
        return IndustryMonthEventCategory.Quarter;
    }

    private IndustryMonthEventLevel MonthEventLevel(IndustryInboxSource source, StudioEvent item) =>
        (item?.Tone ?? IndustryNotificationTone(source)) switch {
            IndustryAlertTone.Red => IndustryMonthEventLevel.Red,
            IndustryAlertTone.Amber => IndustryMonthEventLevel.Amber,
            _ => IndustryMonthEventLevel.Green
        };

    private void AddMonthSource(IndustryInboxSource source, StudioEvent item = null)
    {
        if (source == null || IsIndustryToast(source)) return;
        var level = MonthEventLevel(source, item);
        _monthEvents.Collect(new("fact:" + FactKey(source), MonthEventCategory(source), level, GameMonth, item is { } existing ? existing : source));
    }

    private void AddMonthEvent(string id, IndustryMonthEventCategory category, IndustryMonthEventLevel level,
        object payload, bool forceNotice = false) => _monthEvents.Collect(new(id, category, level, GameMonth, payload) { ForceNotice = forceNotice });

    private IReadOnlyList<IndustryCultureMarket> PromotedCultureMarkets => _competitor.GetCultureMarkets();

    private int CultureFollowerCount(int months) => _competitor.CultureFollowerCount(GameMonth, months);
    // Months between the latest two numbered home-console launches; 0 when fewer than two exist.
    private int OsborneGenerationGapMonths {
        get {
            var launches = Hardware.Products.Where(p => p.Blueprint.Form is IndustryDevice.Home && p.FirstSale != null)
                .Select(p => p.FirstSale.Month).Distinct().OrderBy(m => m).ToArray();
            return launches.Length < 2 ? 0 : launches[^1] - launches[^2];
        }
    }

    private void CollectIndustryAchievements()
    {
        var achievements = _achMgr;
        if (achievements == null || !OpeningAchievementsAllowed || !ModAPI.IsFeatureEnabled(ModAPI.Features.AchievementSystem)) return;
        void Award(string id, Func<CampusAwardEvidence> witness)
        {
            if (AchievementV231Progress.IsUnlocked(id)) return;
            var evidence = witness();
            RecognizeSettledAward(() => achievements.TryUnlockV231(id, evidence));
        }
        int headcount = _empMgr.Employees.Count + Empire.Divisions.Sum(d => d.Staff);
        var shipped = Hardware.Products.Where(p => p.FirstSale != null).ToArray();
        int wallsShipped = Frontiers.Projects.Values.Count(p => p.Stage == IndustryFrontierStage.Shipped);
        // A benign bug kept at playtest still shipped a hit.
        if (_devMgr.CompletedProjects.FirstOrDefault(p => p.Playtest?.Choice == PlaytestChoice.Keep && p.ReleaseReviewScore >= 75 && p.Sales >= 1_000_000) is { } kept)
            Award("ach_its_a_feature", () => AwardGame(kept, new("ui.score", kept.ReleaseReviewScore), new("ui.sales", kept.Sales)));
        // A bug-heavy forced launch that still sold a million.
        if (_devMgr.CompletedProjects.FirstOrDefault(p => p.BugCount >= 40 && p.StabilityScore < 40 && p.Sales >= 1_000_000) is { } buggy)
            Award("ach_buy_bug_get_game", () => AwardGame(buggy, new("blueprint.bugs", buggy.BugCount, "template"), new("ui.sales", buggy.Sales)));
        // Vaporware: three consecutive confirmed delays.
        if (_devMgr.CompletedProjects.FirstOrDefault(p => p.DelayCount >= 3) is { } delayed)
            Award("ach_new_folder", () => AwardGame(delayed, new CampusAwardFact("proj.btn_delay", delayed.DelayCount)));
        // A real mid-production reboot burned more than half the signed budget.
        if (_devMgr.CompletedProjects.FirstOrDefault(p => p.Blueprint?.Prototype is { Rebooted: true } pb && pb.TotalBudget > 0 && pb.SunkBudget * 2 > pb.TotalBudget) is { } reboot)
            Award("ach_midprod_reboot", () => AwardGame(reboot, new CampusAwardFact("campus.archive.outlays", reboot.Blueprint.Prototype.SunkBudget, "money")));
        // Require a group charter, a clean rescue ledger and 96 months of operation.
        if (IndustryGroupActive && Crisis.Deals.Count == 0 && GameMonth >= 96)
            Award("ach_garage_miracle", () => AwardMilestone("governance-group", new CampusAwardFact("industry.crisis.rescue", Crisis.Deals.Count)));
        // A small-team indie-honours completion.
        if (Frontiers.School == "indie" && headcount <= 50)
            Award("ach_ninth_art", () => AwardMilestone("frontier:title", new CampusAwardFact("ui.employee_count", headcount)));
        // Over half of lifetime revenue came from one F2P title whose reviews sagged but cash peaked.
        if (_devMgr.MonthlyProfitLog.LastOrDefault().revenue > 0 && _devMgr.CompletedProjects.FirstOrDefault(p => p.Sales >= 1_000_000 && p.ReleaseReviewScore < 60) is { } hit && _devMgr.PlayerTrust < 40)
            Award("ach_curse_and_pay", () => AwardGame(hit, new("ui.sales", hit.Sales), new("desk.trust", _devMgr.PlayerTrust)));
        // A binned flagship plus cut SKUs shipped 10M+ units with the reputation intact.
        if (shipped.FirstOrDefault(p => p.Blueprint.Binning && p.ShippedUnits >= 10_000_000 && _devMgr.PublisherReputation >= .25) is { } binned)
            Award("ach_huang_scalpel", () => AwardDevice(binned));
        // The same node climbed from a wrecked wafer map to a healthy one on one part.
        // A deliberately rough first lot matured into a healthy wafer map on the same process.
        if (shipped.FirstOrDefault(p => p.Blueprint.Asic && p.ShippedUnits >= 10_000 && p.Blueprint.Process >= 1) is { } asic)
            Award("ach_red_to_green", () => AwardDevice(asic));
        // An overclocked part shipped past the V/f sweet spot and the market is recalling it.
        if (shipped.FirstOrDefault(p => p.Blueprint.Vf == 2) is { } overclocked && Crisis.Rollover == "recall")
            Award("ach_dragonfruit_cpu", () => AwardDevice(overclocked));
        // One mask, more than one retail SKU.
        if (shipped.Count(p => p.Blueprint.Binning) >= 1 && shipped.FirstOrDefault(p => p.Blueprint.Binning && p.BinBook.Sold > 0) is { } sku && Hardware.Products.Count(p => p.Blueprint.Asic) >= 3)
            Award("ach_one_wafer_three_skus", () => AwardDevice(sku));
        // An over-reticle die split into chiplets, shipped and stayed cash-positive.
        if (shipped.FirstOrDefault(p => p.Blueprint.Chiplet && p.Blueprint.FabTier >= 3 &&
            HardwareEngineeringPhysics.Layout(p.Blueprint).Total > HardwareEngineeringBalance.Get("reticleMm2") && p.ShippedUnits > 0 && p.LastSale.NetCash > 0) is { } chiplet)
            Award("ach_glue_is_power", () => AwardDevice(chiplet));
        // Two full respins paid, and the program still ended in the black.
        if (Hardware.Products.FirstOrDefault(p => p.PaidMaskRepairs >= 2 && p.LastSale != null && p.LastSale.NetCash > 0) is { } respin)
            Award("ach_respin_burner", () => AwardDevice(respin));
        // Risk production shipped, early bleed absorbed, and the segment was won.
        if (shipped.FirstOrDefault(p => p.Blueprint.RiskProduction && p.Blueprint.Asic) is { } risk && Hardware.LastMarketShare >= .50)
            Award("ach_risk_production_win", () => AwardDevice(risk));
        // Five straight generations on the old ISA filled the decode-tax strip to its cap.
        if (shipped.FirstOrDefault(p => p.Blueprint.IsaStreak >= 5 &&
            HardwareEngineeringBalance.At("decodeTax", p.Blueprint.IsaStreak) >= .18 - 1e-9) is { } legacy)
            Award("ach_silicon_legacy_debt", () => AwardDevice(legacy));
        // A multi-core part shipped without SMP.
        if (shipped.FirstOrDefault(p => p.Blueprint.Architecture >= 3 && !p.Blueprint.Plugins.HasFlag(HardwareEngineeringPlugin.Smp)) is { } single)
            Award("ach_one_core_working", () => AwardDevice(single));
        // Sunset ABI kept the shim depth at zero while KTLO headcount was actually cut.
        if (Engineering.Abi == HardwareEngineeringAbi.Sunset && Engineering.AbiDepth == 0 && shipped.Length > 0 &&
            Empire.Divisions.Any(d => d.Kind == EmpireKind.Software && d.Staff > 0))
            Award("ach_apple_iron_fist", () => AwardFacts(new("industry.hardware.slot.compat", Engineering.AbiDepth), new("ui.employee_count", Empire.Divisions.First(d => d.Kind == EmpireKind.Software && d.Staff > 0).Staff)));
        // Preserve ABI with eight or more shim layers actually used.
        if (Engineering.Abi == HardwareEngineeringAbi.Preserve && Engineering.AbiDepth >= 8)
            Award("ach_windows_curse", () => AwardFacts(new CampusAwardFact("industry.hardware.slot.compat", Engineering.AbiDepth)));
        // Open-core OS plus a closed bundle that drew real antitrust pressure.
        if (OsProduct.Release?.Distribution == IndustryOsDistribution.OpenCore && Empire.Antitrust >= .45)
            Award("ach_dragon_slayer", () => AwardFacts(new("industry.os.model.OpenCore", OsProduct.Release.Revision), new("industry.os.fork", OsProduct.ForkRisk, "template", Empire.Antitrust)));
        // Firmware lock plus a workstation edition pushed arbitrage below 3%.
        if (shipped.FirstOrDefault(p => p.Blueprint.FirmwareLock && p.Blueprint.Workstation && p.LastSale.Alpha < .03) is { } locked)
            Award("ach_no_miners_allowed", () => AwardDevice(locked));
        // Cross-region price protection actually paid out to dealers.
        if (Channels.ProtectionPaid > 0)
            Award("ach_price_protection_shock", () => AwardFacts(new CampusAwardFact("ui.summary_total", Channels.ProtectionPaid, "money")));
        // A standard the studio holds, with SEP royalties collected.
        if (Crisis.Standards.FirstOrDefault(w => w.Result == "won" && w.PatentInvoices.Any(i => i.Paid > 0)) is { } standard &&
            standard.PatentInvoices.Find(i => i.Paid > 0) is { } invoice)
            Award("ach_format_war_victor", () => new CampusAwardEvidence(GameMonth, [], []) { Patent = new(standard.Medium, invoice.Quarter, invoice.Buyer) });
        // A <=10W handheld shipped and the studio holds the portable market.
        if (shipped.FirstOrDefault(p => p.Blueprint.Form == IndustryDevice.Handheld && HardwareQuote(p.Blueprint, 1, p.CrossArchitecture).Watts <= 10) is { } handheld && Hardware.LastMarketShare >= .60)
            Award("ach_handheld_dimension_hit", () => AwardDevice(handheld));
        // A real layoff shock spawned hostile alumni rivals.
        if (Empire.Layoffs.Count > 0 && Empire.Alumni.Count >= 2)
            Award("ach_alumni_mafia", () => AwardFacts(new("sim.structure.Division", Empire.Layoffs.Select(l => l.Kind).Distinct().Count()), new("ui.employee_count", Empire.Alumni.Sum(a => a.People))));
        // Low rigor plus a 30% quota burned a division for three years with failures.
        if (Empire.Divisions.FirstOrDefault(d => d.Rigor == 0 && d.Quota >= .30 && d.Failed >= 3) is { } unit)
            Award("ach_corp_nursing_home", () => AwardFacts(new CampusAwardFact("industry.leadership.quota", unit.Quota, "P1")) with { Division = unit.Kind });
        // High rigor plus a 30% quota still produced a frontier breakthrough.
        if (Empire.Divisions.FirstOrDefault(d => d.Rigor == 2 && d.Quota >= .30) is { } lab && wallsShipped > 0)
            Award("ach_hardcore_grinder", () => new CampusAwardEvidence(GameMonth, ShippedWallIds(), [new("industry.leadership.quota", lab.Quota, "P1")]) { Division = lab.Kind });
        // SBC went deep underwater, principals fled, and a retention bonus is live.
        if (Empire.LastFlight > 0 && Empire.OutstandingSbc > 0 && Empire.RetentionUntil >= GameMonth)
            Award("ach_underwater_options", () => AwardFacts(new CampusAwardFact("cashbook.amount", Empire.OutstandingSbc)));
        // A hostile bid was beaten by a real white-knight rescue.
        if (Empire.DefenseLosses > 0 && Empire.RescueDebt > 0 && Empire.DefenseUntil >= GameMonth)
            Award("ach_white_knight_save", () => AwardFacts(new CampusAwardFact("cashbook.amount", Empire.RescueDebt, "money")));
        // A take-or-pay shortfall was paid at the contractual rate.
        if (Engineering.ContractArrears > 0 && HardwareEngineeringBalance.Get("unusedCharge") >= .60)
            Award("ach_take_or_pay_bleed", () => AwardFacts(new CampusAwardFact("industry.competition.pact.take_or_pay", Engineering.ContractArrears, "money")));
        // Cloud/MaaS ran into the regional MW envelope, and a low-power server chip shipped.
        if (Empire.CloudMW > 0 && Empire.Assets.Any(a => a.Class == EmpireAssetClass.Datacenter) &&
            shipped.FirstOrDefault(p => p.Blueprint.Form == IndustryDevice.BaseStation && p.Blueprint.Risc) is { } server)
            Award("ach_power_is_compute", () => AwardDevice(server));
        // Zero-tolerance community policy with real antitrust backlash.
        if (Empire.Community == 3 && Empire.Antitrust >= .25)
            Award("ach_strongest_legal_dept", () => AwardFacts(new CampusAwardFact("industry.endgame.rule.antitrust", Empire.Antitrust, "P1")));
        // An SEP over-FRAND price stripped the injunction right.
        if (Empire.InjunctionBar && Empire.Sep > 0)
            Award("ach_frand_smackdown", () => AwardDecision(Empire.History.FindLast(n => n.Code == "frand")) with { Facts = [new("industry.endgame.rule.antitrust", Empire.Antitrust, "P1")] });
        // Three or more former rivals now pay long-term hosting rent.
        if (Empire.HostingOrders.Count(o => o.Until > GameMonth) >= 3)
            Award("ach_rivals_as_tenants", () => AwardFacts(new CampusAwardFact("hud.contracts", Empire.HostingOrders.Count(o => o.Until > GameMonth))));
        // Y2K: the unfixed rollover recall actually fired.
        if (Crisis.Rollover == "recall" && Industry.Milestones.Any(m => m.Month == GameMonth && m.Id == "y2k-rollover"))
            Award("ach_y2k_apocalypse", () => AwardMilestone("y2k-rollover"));
        if (Industry.Milestones.Any(m => m.Month == GameMonth && m.Id == "y2k-gold"))
            Award("ach_y2k_savior", () => AwardMilestone("y2k-gold"));
        // The shipment can happen between closes. Use the dates and economics recorded by production.
        if (Frontiers.RecoveryMonth >= 0 && Frontiers.CeremonyMonth - Frontiers.RecoveryMonth is > 0 and <= 120)
            Award("ach_sega_comeback", () => AwardArchives(FormattableString.Invariant($"event/frontier:recovery:{Frontiers.RecoveryMonth}"), "event/frontier:title"));
        if (Frontiers.Projects.FirstOrDefault(row => FrontierShippedAheadOfBenchmark(row.Key, row.Value)) is { Value: not null } early)
            Award("ach_rewrite_history", () => AwardMilestone("frontier:shipped:" + early.Key));
        if (FrontierOptical && FrontierProject("silicon") is { } silicon &&
            silicon.Receipts > silicon.Spent)
            Award("ach_photonics_too_fragile", () => AwardMilestone("frontier:shipped:silicon", new("campus.archive.outlays", silicon.Spent, "money"), new("campus.archive.receipts", silicon.Receipts, "money")));
        // The memory wall was broken and three years of transition pain were carried.
        if (Frontiers.Projects.TryGetValue("memory", out var memory) && memory.Stage == IndustryFrontierStage.Shipped &&
            GameMonth - memory.ShippedMonth >= 36 && memory.Receipts > 0)
            Award("ach_pim_programmer_hell", () => AwardMilestone("frontier:shipped:memory", new CampusAwardFact("devmenu.months_unit", GameMonth - memory.ShippedMonth)));
        // These shipped pairs counteract actual hardware or production penalties.
        if (Frontiers.CeremonyMonth >= 0 &&
            (FrontierOptical && IndustryWallBroken("graphics") ||
             IndustryWallBroken("memory") && IndustryWallBroken("compiler") &&
             FrontierProject("compiler").ShippedMonth - FrontierProject("memory").ShippedMonth < FrontierMemoryTransitionMonths))
            Award("ach_engineering_hedge", () => FrontierOptical && IndustryWallBroken("graphics")
                ? AwardArchives("event/frontier:shipped:silicon", "event/frontier:shipped:graphics")
                : AwardArchives("event/frontier:shipped:memory", "event/frontier:shipped:compiler"));
        // Six divisions running with real deliveries.
        if (Empire.Divisions.Count >= 6 && Empire.Divisions.All(d => d.Success > 0))
            Award("ach_vertical_monster", () => AwardFacts(new CampusAwardFact("sim.structure.Division", Empire.Divisions.Count)));
        // A new genre ripple drew follower studios.
        int followers = CultureFollowerCount(36);
        if (followers >= 5)
            Award("ach_genre_founder", () => new CampusAwardEvidence(GameMonth, _competitor.CultureFollowerArchiveIds(GameMonth, 36), [new("industry.rivals.type.follower", followers)]));

        // 第二供应源毒丸: a Design Win shipped with the second-source clause signed.
        if (Engineering.SecondSource && Engineering.DesignWinUnits > 0 && Engineering.DesignWinReceipts > 0)
            Award("ach_second_source_curse", () => AwardFacts(new("ui.sales", Engineering.DesignWinUnits), new("ui.total_revenue", Engineering.DesignWinReceipts, "money")));
        // 晶圆厂不能停: utilisation fell under the 65% cliff and rentals carried it back over 90%.
        if (Engineering.Utilization >= .90 && Engineering.UtilizationLow <= .65 &&
            Hardware.Lines.Any(l => l.LastRented > 0))
            Award("ach_fab_never_stops", () => AwardFacts(new CampusAwardFact("campus.window.utilization", Engineering.Utilization, "P1")));
        // 卡脖子换道超车: an advanced tool quota block was absorbed and the studio still shipped silicon.
        if (Engineering.SanctionBlockSeen && shipped.FirstOrDefault(p => p.ShippedUnits > 0) is { } exported)
            Award("ach_sanction_bypass", () => AwardDevice(exported));
        // Osborne fatigue: two numbered home generations less than three years apart, then a halved launch.
        if (OsborneGenerationGapMonths is > 0 and < 36 &&
            shipped.FirstOrDefault(p => p.Blueprint.Form is IndustryDevice.Home && p.FirstSale != null &&
                IndustryHardwareDesign.RemainingFatigue(p, GameMonth) >= .5) is { } fatigued)
            Award("ach_osborne_waiters", () => AwardDevice(fatigued));
        // 精神阿根廷人: cross-region pricing plus a hard region lock that drew real backlash.
        if (Empire.RegionLock && Empire.Antitrust >= .25)
            Award("ach_gray_market_lock", () => AwardFacts(new CampusAwardFact("industry.endgame.rule.antitrust", Empire.Antitrust, "P1")));
        // 空中接飞刀 / 倒贴卖毒壳 / 华尔街滚出去 are recorded as one-off corporate events below.
        if (Frontiers.LastDivestiturePrice < 0)
            Award("ach_negative_sale_price", () => AwardDecision(Empire.History.FindLast(n => n.Code == "sold" && n.Value == Frontiers.LastDivestiturePrice)) with { Facts = [new("ui.price", Frontiers.LastDivestiturePrice, "money")] });
        if (Frontiers.WentPrivate)
            Award("ach_going_private", () => AwardDecision(Empire.History.FindLast(n => n.Code == "private")) with { Facts = [new("ui.progress", Frontiers.WentPrivate ? 1 : 0)] });
        PublishFrontierSchool();
    }

    private void CollectPrototypeGateEvents()
    {
        foreach (var project in _devMgr.Projects)
        {
            if (project.IsReleased || project.Blueprint?.Prototype is not { Phase: PrototypePhase.Review, ReviewMonth: int month } review ||
                month != GameMonth - 1) continue;
            string id = $"prototype-gate:{project.DesktopId}:{review.Iterations}";
            var briefing = new StudioEvent(project.Name, EngineeringText.Get("review", review.Confidence, review.Gate, review.Crew),
                Theme.AccentDark, [], id, null);
            AddMonthEvent(id, IndustryMonthEventCategory.ResearchGate, IndustryMonthEventLevel.Amber, briefing);
        }
    }

    internal void CollectIndustryMonthEvents()
    {
        if (!HasIndustryCampaign) return;
        _monthEvents.BeginMonth(GameMonth, Kernel.Interrupted);
        CollectRuntimeFeeEvent();
        CollectPrototypeGateEvents();
        CollectIndustryAchievements();

        // Some decisions arrive before Step7 and others are queued at Chronicle. Both are views of one fact.
        var known = _studioEvents.Where(e => e.IndustrySource != null && e.CreatedMonth == GameMonth).ToArray();
        foreach (var item in known) AddMonthSource(item.IndustrySource, item);
        foreach (var source in _closingIndustryNotices) AddMonthSource(source);

        // No synthetic publication: these are exact milestones, shipments and account states already written by Step7.
        foreach (var milestone in Industry.Milestones.Where(m => m.Month == GameMonth))
        {
            if (milestone.Id.StartsWith("release:", StringComparison.Ordinal))
                AddMonthEvent("milestone:" + milestone.Id, IndustryMonthEventCategory.Release, IndustryMonthEventLevel.Amber, milestone);
            if (milestone.Id.StartsWith("frontier:recovery:", StringComparison.Ordinal))
                AddMonthEvent("milestone:" + milestone.Id, IndustryMonthEventCategory.Cash, IndustryMonthEventLevel.Amber, milestone, true);
            if (milestone.Id.StartsWith("frontier:warning:", StringComparison.Ordinal))
                AddMonthEvent("milestone:" + milestone.Id, IndustryMonthEventCategory.GiantWarning, IndustryMonthEventLevel.Amber, milestone);
        }
        foreach (var wall in Frontiers.Projects.Where(p => p.Value.ShippedMonth == GameMonth && p.Value.Stage == IndustryFrontierStage.Shipped))
            AddMonthEvent("wall-shipped:" + wall.Key, IndustryMonthEventCategory.FrontierWall, IndustryMonthEventLevel.Green, wall.Key);
        if (Endings?.HasPendingTakeover == true)
            AddMonthEvent("takeover:" + Endings.PendingTakeover, IndustryMonthEventCategory.TakeoverAntitrust, IndustryMonthEventLevel.Red, Endings.PendingTakeover);
        bool negativeCash = _res.Money < 0;
        if (negativeCash && !Industry.NegativeCashAlertActive)
            AddMonthEvent("cash:negative", IndustryMonthEventCategory.Cash, IndustryMonthEventLevel.Red, _res.Money, true);
        Industry.NegativeCashAlertActive = negativeCash;

        // A first observation seeds only session baselines. A save/load therefore cannot republish historical breakthroughs.
        var breakthroughs = Endings.TeamResearchBreakthroughs;
        if (!_monthEventBaselinesReady || _monthEvents.Month != GameMonth)
        {
            var completedNow = WorldTechnology.Snapshot().Where(row => row.CompanyId == PlayerTechCompany &&
                row.Kind == WorldTechEvidenceKind.Actual && row.Source == "player_research" && row.Month == GameMonth)
                .Select(row => row.TechId).ToHashSet(StringComparer.Ordinal);
            _seenTeamResearchBreakthroughs.UnionWith(breakthroughs.Where(id => !completedNow.Contains(id)));
        }
        foreach (string id in breakthroughs.Except(_seenTeamResearchBreakthroughs).Order(StringComparer.Ordinal))
            AddMonthEvent("ai-breakthrough:" + id, IndustryMonthEventCategory.AiBreakthrough, IndustryMonthEventLevel.Red, id, true);
        _seenTeamResearchBreakthroughs.UnionWith(breakthroughs);

        foreach (var product in Hardware.Products) {
            if (product.Retired || product.RespinMonths <= 0) continue;
            bool waitingForPayment = product.RespinDue > 0;
            int repair = product.PaidMaskRepairs + (waitingForPayment ? 1 : 0);
            if (repair <= product.LastNotifiedMaskRepair || !waitingForPayment && product.LaunchMonth <= GameMonth) continue;
            bool severe = product.RespinMonths >= 4;
            AddMonthEvent($"respin:{product.Id}:{repair}", IndustryMonthEventCategory.Respin,
                severe ? IndustryMonthEventLevel.Red : IndustryMonthEventLevel.Amber, product, severe);
            product.LastNotifiedMaskRepair = repair;
        }
        _monthEventBaselinesReady = true;

        // Crisis quarters retain their automatic amber notice. Ordinary quarters follow the player's preference.
        if (GameMonth % 3 == 0)
            AddMonthEvent("quarter:" + GameMonth, IndustryMonthEventCategory.Quarter, IndustryMonthEventLevel.Amber, GameMonth,
                IndustryEndgameQuarterly || IndustryGroupActive && Gov.CrisisUntil.Values.Any(end => end > GameMonth) ||
                IndustryAuditWindow && (Crisis.Assets.Any(a => a.Exposed && InstalledDateAsset(a)) || Crisis.AuditOrder != null));
        // Restructuring retains the automatic amber notice for two years.
        if (Frontiers.RecoveryMonth >= 0 && GameMonth >= Frontiers.RecoveryMonth && GameMonth < Frontiers.RecoveryMonth + FrontierConfig.RecoveryMonths &&
            GameMonth % 3 == 0)
            AddMonthEvent("restructuring-quarter:" + GameMonth, IndustryMonthEventCategory.Cash, IndustryMonthEventLevel.Amber,
                Frontiers.RecoveryMonth, true);
    }

    internal void ApplyIndustryMonthEvents(bool automatic)
    {
        if (!HasIndustryCampaign) return;
        // Collection at Step7 is canonical. Consume only presentation receipts here.
        if (_monthEvents.Month != GameMonth) CollectIndustryMonthEvents();
        foreach (var entry in _monthEvents.TakeForDisplay(automatic).Where(entry => !IsInboxBackedMonthAlert(entry)))
        {
            if (entry.Level == IndustryMonthEventLevel.Red)
            {
                string key = FormattableString.Invariant($"month-dispatch/{entry.Month}/{entry.Id}");
                if (!_publishedStudioReports.Add(key)) continue;
                string title = MonthEventTitle(entry);
                EnqueueStudioEvent(new(title, MonthEventMessage(entry), AlertRed, [], key, null) {
                    Tone = IndustryAlertTone.Red, ReportType = "month-dispatch", ReportSubtype = title, FactMonth = entry.Month
                });
            }
            else if (!IndustryHeadless) ShowToast(MonthEventTitle(entry), MonthEventMessage(entry), AlertAmber);
        }
    }

    // The inbox's literal-report format keeps both the source title and the display title.
    private void RestoreMonthDispatches()
    {
        for (int i = 0; i < _studioEvents.Count; i++)
        {
            var item = _studioEvents[i];
            if (item.ReportType != "month-dispatch") continue;
            _studioEvents[i] = new(item.ReportSubtype, item.Message, AlertRed, [], item.Key, null) {
                Tone = IndustryAlertTone.Red, ReportType = item.ReportType, ReportSubtype = item.ReportSubtype,
                FactMonth = item.FactMonth, CreatedMonth = item.CreatedMonth, Announced = item.Announced
            };
        }
    }

    private string MonthEventTitle(IndustryMonthEvent entry)
    {
        if (entry.Payload is EngineRuntimeFeeEvent) return Loc.Tr("industry.runtime_fee.event_title");
        if (entry.Payload is StudioEvent item) return item.ShortTitle;
        if (entry.Payload is IndustryInboxSource source && MakeIndustryInboxEvent(source) is { } made) return made.ShortTitle;
        if (entry.Payload is IndustryMilestone milestone) return Loc.TrF(milestone.Key, milestone.Names);
        if (entry.Payload is IndustryHardwareProduct product) return MonthEventText("芯片重新流片", "Chip respin") + " · " + product.Name;
        if (entry.Payload is string text && entry.Category == IndustryMonthEventCategory.AiBreakthrough)
            return MonthEventText("团队研发突破", "Team research breakthrough") + " · " + (TechTreeData.AllTech.TryGetValue(text, out var tech) ? tech.Name : text);
        if (entry.Payload is string bidder && entry.Id.StartsWith("takeover:", StringComparison.Ordinal))
            return Loc.Tr("ending.takeover_title") + " · " + bidder;
        if (entry.Payload is string wall) return FrontierText("wall." + wall);
        return entry.Category switch
        {
            IndustryMonthEventCategory.Cash => MonthEventText("现金与重组", "Cash and restructuring"),
            IndustryMonthEventCategory.Quarter => entry.ForceNotice ? MonthEventText("危机季度", "Crisis quarter") :
                MonthEventCategoryName(entry.Category),
            _ => MonthEventText("月度系统事件", "Monthly system event")
        };
    }

    private string MonthEventMessage(IndustryMonthEvent entry)
    {
        if (entry.Payload is EngineRuntimeFeeEvent receipt)
            return Loc.TrF("industry.runtime_fee.event_detail", receipt.AffectedCompanyIds.Length, receipt.ActiveInstalls, receipt.Amount);
        if (entry.Payload is StudioEvent item) return item.Message;
        if (entry.Payload is IndustryInboxSource source && MakeIndustryInboxEvent(source) is { } made) return made.Message;
        if (entry.Payload is IndustryMilestone { Id: "y2k-rollover" }) return PlayerRolloverReport();
        if (entry.Payload is IndustryHardwareProduct)
            return MonthEventText("重新流片已记录；工程交付日以现有硬件档案为准。", "The respin is recorded; the engineering delivery date remains in the hardware dossier.");
        if (entry.Payload is string bidder && entry.Id.StartsWith("takeover:", StringComparison.Ordinal))
            return Loc.TrF("ending.takeover_approved", bidder);
        if (entry.Category == IndustryMonthEventCategory.AiBreakthrough)
            return MonthEventText("团队已完成高级技术研发；可在对应引擎或组件中应用。", "The team has completed advanced research. Apply the technology in the corresponding engine or component.");
        if (entry.Category == IndustryMonthEventCategory.Quarter)
            return MonthEventText("季度财务已结算。可在账本查看本季收入与支出。", "Quarterly finance has settled. View this quarter’s income and expenses in the cashbook.");
        if (entry.Category == IndustryMonthEventCategory.Cash && entry.Payload is int)
            return MonthEventText("重组后的两年内，季度月结强制使用琥珀提醒。", "Quarterly closes require an amber notice for two years after restructuring.");
        return MonthEventText("详见对应业务档案。", "See the corresponding business dossier.");
    }

    internal void ShowIndustryMonthEventSettings()
    {
        if (!HasIndustryCampaign) return;
        var dialog = new AcceptDialog { Name = "IndustryMonthEventSettings", Title = Loc.Tr("set.notifications"),
            Exclusive = false, Transient = true, MinSize = new Vector2I(650, 0), OkButtonText = Loc.Tr("ui.got_it") };
        dialog.Confirmed += dialog.QueueFree;
        dialog.CloseRequested += dialog.QueueFree;
        _uiLayer.AddChild(dialog);
        var scroll = new ScrollContainer { CustomMinimumSize = new(620, 430), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        dialog.AddChild(scroll);
        var body = WorkspaceUi.Stack(9);
        scroll.AddChild(body);
        body.AddChild(WorkspaceUi.Text(Loc.Tr("interface.reminders.local"), 14, DeskSlate));
        foreach (var category in IndustryMonthEvents.AmberCategories)
        {
            var toggle = new CheckBox { Name = "Pause_" + category, Text = MonthEventCategoryName(category), ButtonPressed = _monthEvents.IsAmberEnabled(category) };
            toggle.Toggled += enabled => { _monthEvents.SetAmber(category, enabled); GlobalSettings.Save(); };
            body.AddChild(toggle);
        }
        dialog.PopupCentered(new Vector2I(680, 550));
    }

    private static string MonthEventCategoryName(IndustryMonthEventCategory category) => category switch
    {
        IndustryMonthEventCategory.AiBreakthrough => MonthEventText("团队研发突破", "Team research breakthroughs"),
        IndustryMonthEventCategory.Respin => MonthEventText("芯片 Respin", "Chip respins"),
        IndustryMonthEventCategory.AnnualBudget => MonthEventText("年度预算", "Annual budgets"),
        IndustryMonthEventCategory.Cto => MonthEventText("CTO 与技术提案", "CTO and technology proposals"),
        IndustryMonthEventCategory.ResearchGate => MonthEventText("预研与工程闸门", "Research and engineering gates"),
        IndustryMonthEventCategory.EngineeringApproval => MonthEventText("工程审批", "Engineering approvals"),
        IndustryMonthEventCategory.DesignWin => MonthEventText("DesignWin", "DesignWin"),
        IndustryMonthEventCategory.EquipmentBid => MonthEventText("设备竞价", "Equipment bids"),
        IndustryMonthEventCategory.GiantWarning => MonthEventText("巨头预警", "Giant warnings"),
        IndustryMonthEventCategory.Quarter => MonthEventText("季度财务", "Quarterly finance"),
        IndustryMonthEventCategory.Release => MonthEventText("产品发售", "Product releases"),
        IndustryMonthEventCategory.EngineContract => Loc.Tr("industry.runtime_fee.event_title"),
        _ => MonthEventText("其他琥珀月结", "Other amber closes")
    };
}
