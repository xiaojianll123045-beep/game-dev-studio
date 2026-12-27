using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private int OpeningRivalSeed() => MarketRivals.Seed != 0 ? MarketRivals.Seed : Industry.Crisis.Seed != 0 ? Industry.Crisis.Seed :
        1 + RivalDraw(17, 0, string.Join("/", _competitor.Studios.Select(s => s.Name).Order(StringComparer.Ordinal)), int.MaxValue - 1);
    private AIStudio[] OpeningRivalFounders()
    {
        if (Population.ExchangeMigrated) return Population.OpeningFounders.Select(id => RivalStudio(PopulationById(id)?.Name)).ToArray();
        int seed = OpeningRivalSeed();
        // Founding operators must finance their own payroll through first delivery. A software
        // studio that cannot fund a launch still trades on its original balance sheet.
        int lead = IndustryHardwareDesign.LeadMonths(IndustryBid.Economy);
        return _competitor.OperatingStudios.Where(s => !ControlsCorporateStudio(s) && s.EmployeeCount > 0 &&
                CanFundOpeningOffice(s, lead))
            .OrderBy(s => s.IsListed)
            .ThenBy(s => RivalDraw(seed, 0, s.Name, int.MaxValue)).Take(RivalAssets.Length).ToArray();
    }

    private static bool CanFundOpeningOffice(AIStudio studio, int lead)
    {
        // The founder register is being built. Price the required premises prospectively;
        // the first operating close chooses the actual regions and posts signed leases.
        var quote = studio.Payroll?.Offices is { Count: > 0 } ? default : studio.QuoteOffice(null, studio.EmployeeCount, 0);
        return (double)studio.Wallet.Available >= studio.SeniorPayrollDue + quote.MoveCost +
            lead * (studio.MonthlyStaffCost + quote.AdditionalRent) + CompetitorConfig.Value.Reserve(studio.EmployeeCount);
    }

    private void RegisterOpeningMarketRivals()
    {
        if (_competitor == null || MarketRivals.Quarter >= 0) return;
        if (MarketRivals.Seed == 0) MarketRivals.Seed = OpeningRivalSeed();
        var founders = OpeningRivalFounders();
        int quarter = RivalQuarter;
        for (int i = 0; i < founders.Length; i++)
            if (founders[i] is {} studio && !MarketRivals.Firms.Exists(f => f.Name == studio.Name))
                AddRival(studio, OpeningConsumerProfiles[i % OpeningConsumerProfiles.Length], RivalAssets[i], quarter, 0);
    }

    private void TickIndustryRivals()
    {
        if (!HasIndustryCampaign || _competitor == null) return;
#if DEBUG
        void Boundary(string stage, bool started) => RivalCloseBoundary?.Invoke(GameMonth, stage, started);
        Boundary("TickIndustryRivals.EnforceIndustryAccessOrder", true);
#endif
        EnforceIndustryAccessOrder();
#if DEBUG
        Boundary("TickIndustryRivals.EnforceIndustryAccessOrder", false);
        Boundary("TickIndustryRivals.SettleRivalDiffusion", true);
#endif
        SettleRivalDiffusion();
#if DEBUG
        Boundary("TickIndustryRivals.SettleRivalDiffusion", false);
        Boundary("TickIndustryRivals.ObserveValidatedRivalMasks", true);
#endif
        ObserveValidatedRivalMasks();
#if DEBUG
        Boundary("TickIndustryRivals.ObserveValidatedRivalMasks", false);
        Boundary("TickIndustryRivals.SettleWorldTechReverseEngineering", true);
#endif
        SettleWorldTechReverseEngineering();
#if DEBUG
        Boundary("TickIndustryRivals.SettleWorldTechReverseEngineering", false);
#endif
        if (MarketRivals.Quarter >= RivalQuarter) return;
#if DEBUG
        Boundary("TickIndustryRivals.QuarterOpening", true);
#endif
        int q = RivalQuarter;
        var state = MarketRivals;
        if (state.Seed == 0) state.Seed = OpeningRivalSeed();
        state.Quarter = q;
#if DEBUG
        Boundary("TickIndustryRivals.QuarterOpening", false);
        Boundary("TickIndustryRivals.ObserveRivalMarkets", true);
#endif
        ObserveRivalMarkets(q);
        if (KernelPhase == null) BookIndustryWafers(q);
#if DEBUG
        Boundary("TickIndustryRivals.ObserveRivalMarkets", false);
        Boundary("TickIndustryRivals.TickRivalTalent", true);
#endif
        TickRivalTalent(q);
#if DEBUG
        Boundary("TickIndustryRivals.TickRivalTalent", false);
        Boundary("TickIndustryRivals.SettleRivalHoldings", true);
#endif
        SettleRivalHoldings();
#if DEBUG
        Boundary("TickIndustryRivals.SettleRivalHoldings", false);
        Boundary("TickIndustryRivals.HoldingsReceiptsAndExpo", true);
#endif
        var active = state.Firms.Where(IndependentRival).ToArray();
        foreach (var f in active)
        {
            if (!IndependentRival(f)) continue;
            var studio = RivalStudio(f.Name);
            if (f.EmpireCliffUntil > GameMonth) studio.PostCash(-((float)(Math.Max(0,studio.LastQuarterRevenue)*f.EmpireCliffCut)), StudioCashKind.Expense, "restructuring");
            foreach (var holding in f.EmpireHoldings) {
                int age = GameMonth - holding.Month;
                // Historical turnover prices a divested division. Cash requires a current delivery.
                double receipts = studio.Audited ? 0 : 3 * holding.MonthlyReceipts * Math.Pow(.98,age);
                ReceiveStudioRevenue(studio, (float)(receipts - (age < 24 ? holding.Liability / 8 : 0)), StudioCashKind.Contract, holding.Kind.ToString(), receipts,
                    enjoinable: holding.Kind is EmpireKind.Hardware or EmpireKind.Fab or EmpireKind.AdvancedPackaging or EmpireKind.Software or EmpireKind.Cloud);
            }
            if (f.Move == "generation" && (q % 4 == 0 || q == f.Due - 4)) {
                var project = Industry.Competitors.Firms.Find(d => d.Name == f.Name)?.Project;
                string evidence = project is { Move: "generation" } ? project.EvidenceKey() : "";
                RivalReport(q, f.Name, "expo", f.Move, f.Due, evidence);
            }
        }
#if DEBUG
        Boundary("TickIndustryRivals.HoldingsReceiptsAndExpo", false);
        Boundary("TickIndustryRivals.UpdateRivalMarketShares", true);
#endif
        UpdateRivalMarketShares(q);
#if DEBUG
        Boundary("TickIndustryRivals.UpdateRivalMarketShares", false);
#endif
        // Retail scores stay in the market ledger. Research, teardowns and licenses settle the engineering index.
    }

    private string ReserveEntryName(int year, string proposed)
    {
        if (MarketRivals.EntryNames.TryGetValue(year, out var saved)) return saved;
        string name = proposed;
        for (int i = 2; _competitor.Studios.Any(s => s.Name == name); i++) name = proposed + " " + i;
        return MarketRivals.EntryNames[year] = name;
    }

    private void AddRival(AIStudio studio, string type, string asset, int q, int year)
    {
        var f = new IndustryRivalFirm { Name = studio.Name, Type = type, Asset = asset, EntrantYear = year,
            Performance = (ObservedRivalMarketPerformance(GameMonth) ?? RivalBasePerformance) * (type == "silicon" ? 1.18 : type == "toys" ? .77 : .94),
            Price = type == "toys" ? 155 : type == "follower" ? 175 : 260,
            Sdk = type == "platform" ? .94 : type == "silicon" ? .36 : .65, ModelQuarter = q };
        studio.Strategy = RivalStrategy(CompetitorSpeciesIdentity.FromLegacyProfile(type, asset));
        MarketRivals.Firms.Add(f);
        RegisterPopulationRival(studio, f);
    }

    private const double RivalBasePerformance = 12;
    private double RivalBenchmark(int q) => ObservedRivalMarketPerformance(Math.Min(GameMonth, q * 3 + 2)) ?? RivalBasePerformance;
    private static string RivalHardwareId(IndustryHardwareProduct product) => "hw/" + product.Id;
    private bool RivalPriceWarActive => GameMonth >= 3 &&
        (EconomicEpisode(EconomyHome.ToString(), WorldEconomy.Imbalance.ExcessCapacity) ||
            ObservedPlayerHardwareDiscount((double)EconomyRules.PriceWarShare)) &&
        ShippedConsumerModels().Select(m => m.Board.Form).Distinct().Any(form =>
            MarketRivals.Firms.Count(f => f.ShippedModels.Any(row => row.Value.Players > 0 &&
                StoredRivalBlueprint(f, row.Key)?.Form == form)) +
            (Hardware.Products.Any(p => p.PlayerUnits > 0 && p.Blueprint.Form == form) ? 1 : 0) >= 2 &&
            HardwareRetailInBothMonths(b => b.Form == form, GameMonth - 2, GameMonth - 1));

    // Legacy announced incidents and the live market can describe the same slump. Emit each label once.
    private IEnumerable<string> ActiveRivalMarketSignals()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var incident in AllIndustryIncidents().Where(IsActiveShock))
            if (seen.Add(incident.Kind)) yield return incident.Kind;
        if (HasEconomicRecession && seen.Add("slump")) yield return "slump";
        if (RivalPriceWarActive && seen.Add("pricewar")) yield return "pricewar";
    }

    private void ObserveRivalMarkets(int q)
    {
        foreach (var trial in Industry.Commerce.Trials.Where(kv => kv.Value.Proven >= 0)) RecordIndustryRivalInnovation(trial.Key);
        RecordIndustryStoreCommission(CommerceOperating("store") ? Industry.Commerce.Fee / 100d : 0);
        foreach (var p in Industry.Hardware.Products.Where(p => p.ShippedUnits > 0 && (!p.Retired || !MarketRivals.Hardware.Any(h => h.Id == RivalHardwareId(p)))))
        {
            var b = p.Blueprint;
            double raw = HardwareQuote(b, HardwareEfficiency(b), p.CrossArchitecture).Performance;
            string id = RivalHardwareId(p);
            RecordIndustryRivalHardware(id, raw, b.Price, IndustryTech.SdkEase, Math.Clamp(Math.Log10(1 + p.PlayerUnits) / 6, 0, 1));
        }
        MarketRivals.Crisis = ActiveRivalMarketSignals().FirstOrDefault() ?? "";
        foreach (var race in Industry.Frontiers.Races.Where(r => !r.Beaten))
        {
            if ((race.StrikeMonth >= 0 || race.Deadline - GameMonth <= 12) && ActiveFrontierRival(race) is { } rival)
            {
                rival.Stage = Math.Max(rival.Stage, race.StrikeMonth >= 0 ? 2 : 1);
                if (race.StrikeMonth >= 0) rival.StageQuarter = race.StrikeMonth / 3;
            }
        }
    }

    // A change of control ends independent investment. The original issuer still owns its
    // paid stock and its dealer contracts until deliveries clear or the court takes control.
    private bool RivalRetailVendor(IndustryRivalFirm firm) => !HardwareVenturePreparing(firm.Name) &&
        (PopulationDeviceMaker(firm) || firm.Manufacturing is { OnHand: > 0 } && !CourtFrozen(firm.Name) && RivalStudio(firm.Name) != null);

    private bool RivalFactorySettlement(IndustryRivalFirm firm) => !HardwareVenturePreparing(firm.Name) && (IndependentRival(firm) || PopulationDeviceMaker(firm) ||
        firm.Manufacturing is {} book && !CourtFrozen(firm.Name) && RivalStudio(firm.Name) != null &&
        (book.OnHand > 0 || book.Pipeline > 0 || book.Dealers.Invoices.Count > 0 || book.Contract != null || CourtTradeDue(book) > 0));

    internal IEnumerable<IndustryHardwareOffer> IndustryRivalOffers() => ReadRivalRetailShelf().SelectMany(sku => sku.Offers());

    // Suppliers book monthly equivalents of finished leading-edge chips three quarters ahead.
    // Conventional fabrication and the installed base do not consume these allocations.
    private List<IndustryRivalWaferBid> _rivalWaferBidBuffer;

    private IndustryRivalWaferBid[] ReadRivalWaferBids()
    {
        var bids = _rivalWaferBidBuffer ??= new();
        bids.Clear();
        foreach (var firm in MarketRivals.Firms)
            if (PopulationDeviceMaker(firm) && RivalSpecies(firm) != CompetitorSpecies.FAST_FOLLOWER_CLONER)
                bids.Add(new(firm.Name, 1 + (firm.Asset == "foundry" ? 1 : 0) + Math.Min(2, firm.DivestedLines.Count) + (firm.Stage > 0 ? 1 : 0)));
        int playerBid = 1 + Math.Min(2, Hardware.Lines.Count) + (HasIndustryRivalAsset("foundry") ? 1 : 0);
        if (Empire.Find(EmpireKind.Fab) is {} fab) playerBid = RegionalWaferBid(playerBid, IndustryYear, fab.Hub);
        bids.Add(new(RivalPlayer, playerBid));
        var orders = bids.ToArray();
        bids.Clear();
        return orders;
    }

    private bool FrontierWaferSupplyAvailable => WorldTechnology.IsAvailable("fab.wafer_12in") ||
        WorldTechnology.IsAvailable("fab.wafer_12in_advanced_package");

    private static int RegionalWaferBid(int bid, int year, string hub)
    {
        var regions = EmpireRules.Value.Regions;
        string legacy = EconomicRegionCatalog.LegacyId(hub);
        var region = regions.FirstOrDefault(row => row.Id == hub) ?? regions.FirstOrDefault(row => row.Id == legacy);
        if (region == null) throw new ArgumentException("Unknown wafer bid region", nameof(hub));
        double risk = EmpireState.Tariff(year, region);
        return risk >= .60 ? 0 : Math.Max(1, (int)Math.Round(bid * (1 - risk)));
    }

    private void BookIndustryWafers(int q) => AwardIndustryWafers(q, ReadRivalWaferBids());

    private void AwardIndustryWafers(int q, IReadOnlyList<IndustryRivalWaferBid> offers)
    {
        var awards = MarketRivals.Wafers;
        awards.RemoveAll(a => a.Quarter < q - 1);
        // Equipment can be commissioned independently of the frontier validation lots that draw on this pool.
        if (!FrontierWaferSupplyAvailable) return;
        for (int delivery = q; delivery <= q + 3; delivery++) {
            if (awards.Any(a => a.Quarter == delivery)) continue;
            var bids = offers.ToDictionary(bid => bid.Company, bid => bid.Weight, StringComparer.Ordinal);
            int supply = Math.Max(12, (int)RivalLimit("rival_monthly_frontier_chips", 480));
            var lead = bids.Keys.Where(n => n != RivalPlayer).OrderByDescending(n => bids[n]).ThenBy(n => RivalDraw(MarketRivals.Seed, delivery, n, int.MaxValue)).FirstOrDefault();
            if (lead != null) bids[lead]++;
            int total = bids.Values.Sum();
            if (total == 0) { awards.Add(new(delivery, "", 0, new())); continue; }
            var units = bids.ToDictionary(b => b.Key, b => (int)((long)supply * b.Value / total), StringComparer.Ordinal);
            units[lead ?? RivalPlayer] += supply - units.Values.Sum();
            awards.Add(new(delivery, lead ?? "", supply, units));
        }
    }
    internal int IndustryRivalMaterialQuota => MarketRivals.Wafers.Find(a => a.Quarter == RivalQuarter)?.Units.GetValueOrDefault(RivalPlayer) ?? int.MaxValue;

    private void UpdateRivalMarketShares(int q)
    {
        var state = MarketRivals;
        foreach (var f in state.Firms.Where(f => f.Manufacturing?.MarketMonth == GameMonth)) {
            f.LastGain = f.PriorPerformance <= 0 ? 1 : f.Performance / f.PriorPerformance - 1;
            f.PriorPerformance = f.Performance;
        }
        foreach (var f in state.Firms.Where(f => f.Manufacturing?.MarketMonth == GameMonth))
            IndustryCompetitorOperations.CloseManufacturing(f);
        var leader = state.Firms.Where(IndependentRival).MaxBy(f => f.MarketShare);
        string top = leader == null || IndustryRivalPlayerShare > leader.MarketShare ? RivalPlayer : leader.Name;
        if (state.MarketLeader.Length > 0 && top != state.MarketLeader && (top == RivalPlayer || state.MarketLeader == RivalPlayer))
        {
            string peer = top == RivalPlayer ? state.MarketLeader : top;
            string kind = "history.overtake";
            if (top == RivalPlayer)
            {
                bool returning = Frontiers.RecoveryMonth >= 0 && Industry.Milestones.Any(m => m.Key == RivalPrefix + "history.lead" && m.Month <= Frontiers.RecoveryMonth) &&
                    !Industry.Milestones.Any(m => m.Key == RivalPrefix + "history.comeback" && m.Month >= Frontiers.RecoveryMonth);
                kind = returning ? "history.comeback" : "history.lead";
            }
            RivalMilestone("lead/" + q, kind, peer);
        }
        state.MarketLeader = top;
    }

    internal bool IndustryRivalAccessOrder => HasIndustryCampaign && IndustryEndlessRuleEnabled("antitrust") &&
        MarketRivals.Remedy == "access" && RivalQuarter < MarketRivals.ReviewAfter;
    private void EnforceIndustryAccessOrder()
    {
        if (IndustryRivalAccessOrder)
        {
            Industry.Commerce.Platform = "open";
            Industry.Commerce.Fee = Math.Min(25, Industry.Commerce.Fee);
            if (Industry.Commerce.Campaign == "exclusive") Industry.Commerce.CampaignUntil = Math.Min(Industry.Commerce.CampaignUntil, GameMonth);
        }
    }
    internal bool IndustryRivalCanPioneer(string studio) => MarketRivals.Firms.Find(f => f.Name == studio) is { } firm
        ? RivalSpecies(firm) != CompetitorSpecies.FAST_FOLLOWER_CLONER : RivalStudio(studio)?.Strategy != AIStrategy.Copycat;

    private void PlanRivalMove(IndustryRivalFirm f, AIStudio studio, int q)
    {
        double safety = Math.Max(50000, studio.EmployeeCount * 24000d);
        string move, target = "";
        var others = MarketRivals.Firms.Where(g => g != f && IndependentRival(g)).ToArray();
        var bargain = others.Where(g => g.EntrantYear == 0 && !RivalAcquisitionLocked(g) &&
                ObserveCompetitorIntelligence(f.Name, g.Name)?.EstimatedCash < safety)
            .Select(g => (Firm: g, Ask: RivalAcquisitionEstimate(g, RivalStudio(g.Name), false, f.Name)))
            .OrderBy(g => g.Ask).FirstOrDefault();
        var idea = IndustryCommerceConcept.All.Where(CommerceWindow).FirstOrDefault(c => !f.Adopted.Contains(c.Id) && studio.Money > safety + CommerceRivalSwitchCost(c,studio,f))?.Id;
        bool priceWar = RivalPriceWarActive;
        double leader = Math.Max(others.Select(g => g.Performance).DefaultIfEmpty().Max(), MarketRivals.Hardware.Select(h => h.Performance).DefaultIfEmpty().Max());
        if (studio.Money < safety) move = RivalSpecies(f) is CompetitorSpecies.PERF_HARDWARE_JUNKIE or CompetitorSpecies.IDM_SILICON_TITAN ? "lease" : "sellrights";
        else if (MarketRivals.Complainant == f.Name && q - f.LastCounter >= 8) move = "launcher";
        else if (RivalSpecies(f) != CompetitorSpecies.FAST_FOLLOWER_CLONER && f.Stage == 0 &&
            f.Performance >= RivalBenchmark(q) && q - f.ModelQuarter >= 4 && f.LastGain < .025 &&
            WorldTechnology.IsAvailable("industry.wall.frequency")) move = "research";
        else if (RivalSpecies(f) != CompetitorSpecies.FAST_FOLLOWER_CLONER && (q - f.ModelQuarter >= RivalLimit("rival_generation_quarters", 18) || leader > f.Performance * RivalLimit("rival_generation_lead", 1.35f))) move = "generation";
        else if (idea != null && (RivalSpecies(f) == CompetitorSpecies.FAST_FOLLOWER_CLONER || f.Sdk >= .55)) { move = "copy"; target = idea; }
        else if (priceWar && q - f.LastCounter >= 4) move = f.Price * .90 - RivalUnitCost(f) > f.Price * .2 ? "discount" : "slim";
        else if (bargain.Firm != null && studio.Money > bargain.Ask + safety && RivalSpecies(f) == CompetitorSpecies.ECOSYSTEM_HEGEMON) { move = "acquire"; target = bargain.Firm.Name; }
        else move = RivalSpecies(f) switch
        {
            CompetitorSpecies.PERF_HARDWARE_JUNKIE or CompetitorSpecies.IDM_SILICON_TITAN or CompetitorSpecies.PURE_FOUNDRY_GIANT => "fab",
            CompetitorSpecies.ECOSYSTEM_HEGEMON or CompetitorSpecies.PURE_IP_NPE => "sdk",
            CompetitorSpecies.BLUE_OCEAN_TOYMASTER => "flagship",
            CompetitorSpecies.FAST_FOLLOWER_CLONER => "slim",
            _ => throw new ArgumentOutOfRangeException(nameof(f))
        };
        f.Move = move;
        f.Target = target;
        f.Due = q + (move is "generation" or "research" ? 4 : move is "fab" or "acquire" ? 2 : 1);
        if (move is "research" or "generation" && Empire.Cases.Any(c=>c.Mad && c.Target==f.Name)) f.Due+=2;
        string channel = move is "generation" or "research" or "fab" ? "patent" : move is "flagship" or "sdk" or "acquire" ? "jobs" : "trade";
        RivalReport(q, f.Name, channel, move, f.Due);
    }

    private bool ResolveRivalMove(IndustryRivalFirm f, string move, int q)
    {
        if (HardwareVenturePreparing(f.Name)) return false;
        switch (move)
        {
            case "generation":
                f.Performance *= RivalSpecies(f) is CompetitorSpecies.PERF_HARDWARE_JUNKIE or CompetitorSpecies.IDM_SILICON_TITAN ? (Empire.EmbargoUntil > GameMonth ? 1.12 : 1.30) : 1.17;
                f.ModelQuarter = q;
                var disclosure = Intel.Find(CompetitorCompanyId(f.Name));
                var project = Industry.Competitors.Firms.Find(d => d.Name == f.Name)?.Project;
                if (disclosure?.Promise is {} promise && project != null && promise.Product == project.EvidenceKey())
                    disclosure.Promise = promise with { Product = "model/"+q };
                break;
            case "research": f.Stage = 1; f.StageQuarter = q; break;
            case "fab": f.Performance *= 1.035; break;
            case "sdk": f.Sdk = Math.Min(1, f.Sdk + .05); break;
            case "launcher":
                f.Sdk = Math.Min(1, f.Sdk + .05);
                RegisterCompetitorCounterProduct(f, GameMonth);
                break;
            case "discount": case "slim":
                double price = RivalReducedPrice(f, move);
                if (price >= f.Price) return false;
                f.Price = price;
                break;
            default: return false;
        }
        if (move is "discount" or "slim" or "launcher") f.LastCounter = q;
        return true;
    }
    private void ApplyRivalAdoption(IndustryRivalFirm f)
    {
        if (Industry.Commerce.Trials.TryGetValue(f.Target, out var trial) && trial.Pioneer != f.Name)
            trial.Adopters.TryAdd(f.Name, RivalSpecies(f) == CompetitorSpecies.ECOSYSTEM_HEGEMON ? "exclusive" : "discount");
    }
}
