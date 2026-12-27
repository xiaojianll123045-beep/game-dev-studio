using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static double EstimatePrivateAcquisitionStake(double cash, int employees, double reputation) =>
        AcquisitionRules.Value.PrivateValue(cash, employees, reputation);

    private double RivalAcquisitionEstimate(IndustryRivalFirm firm, AIStudio studio, bool hostile, string buyer)
    {
        string holder = buyer == RivalPlayer ? StudioShares.Player : buyer;
        if (studio.IsListed) return RivalDealPrice(firm, studio, hostile, holder);
        double stake = ObserveCompetitorIntelligence(buyer, studio.Name)?.Valuation is {} value
            ? Midpoint(value.Range) : IntelConfig.Value.PrivatePrior;
        return AcquisitionRules.Value.Ask(stake * IndustryRolloverAcquisitionFactor(firm.Name, holder), hostile);
    }

    private (string Name, double Ask, bool Hostile, double Fit, double Limit) CompetitorTarget(IndustryRivalFirm buyer,
        AcquisitionClose close, double wallet)
    {
        var rules = CompetitorConfig.Value;
        (string Name, double Ask, bool Hostile, double Fit, double Limit) best = ("", 0, false, 0, 0);
        if (!close.Buyers.TryGetValue(buyer.Name, out var investor)) return best;
        double bestValue = 0;
        foreach (var target in close.Issuers) {
            var evidence = target.Evidence;
            if (evidence.Earnings <= 0 && investor.Contribution <= 0 && evidence.DisclosedResearchAssets == 0) continue;
            bool strategic = investor.Species switch
            {
                CompetitorSpecies.PERF_HARDWARE_JUNKIE or CompetitorSpecies.IDM_SILICON_TITAN => target.Asset is "foundry" or "patent",
                CompetitorSpecies.PURE_FOUNDRY_GIANT => target.Asset is "foundry" or "packaging",
                CompetitorSpecies.PURE_IP_NPE => target.Asset is "npe" or "pure_ip" or "patent" or "compiler",
                CompetitorSpecies.BLUE_OCEAN_TOYMASTER => target.Asset is "studio" or "retail",
                CompetitorSpecies.ECOSYSTEM_HEGEMON => target.Asset is "compiler" or "lab" or "studio",
                CompetitorSpecies.FAST_FOLLOWER_CLONER => target.Asset == "retail",
                _ => throw new ArgumentOutOfRangeException(nameof(buyer))
            };
            var belief = Intel.Observe(investor.Id, target.Id, GameMonth, close.Seed, !target.Listed, IntelConfig.Value);
            bool hasFiling = belief?.Accounts != null;
            if (!strategic && !hasFiling) continue;
            int held = target.Register?.GetValueOrDefault(buyer.Name) ?? 0;
            if (!CanQuoteCompetitorAcquisition(close, investor, target, held)) continue;
            double cash = belief?.EstimatedCash ?? IntelConfig.Value.PrivatePrior;
            bool distressed = hasFiling && cash < IntelConfig.Value.DistressCash;
            if (!distressed && !strategic) continue;

            int shares = target.Outstanding / 2 + 1 - held;
            double stake = target.Listed ? target.Price * Math.Max(0, shares) :
                (belief?.Valuation is {} worth ? Midpoint(worth.Range) : IntelConfig.Value.PrivatePrior) *
                (target.Register == null ? 1 : (double)shares / target.Outstanding);
            double ask = AcquisitionRules.Value.Ask(stake, hostile: !distressed);
            if (ask <= 0 || ask > wallet) continue;

            double fit = (strategic ? 1 : rules.AssetPremium) + (distressed ? rules.AssetPremium : 0);
            // Filings disclose debt/assets, not the maturity ladder. Discount dividends as a risk estimate;
            // the real buyer still has to fund settlement from available cash.
            double cashEstimate = Math.Max(0, cash) / (1 + evidence.DebtRatio);
            double dividend;
            if (target.Listed && target.Outstanding > 0) {
                double perShare = Math.Max(0, Math.Min(Math.Min(evidence.Earnings * target.DividendRate, cashEstimate) /
                    target.Outstanding, target.Price - 3d));
                dividend = Math.Floor(perShare * 100) / 100 * shares * (60d / 101);
            } else {
                double payout = Math.Min(evidence.Earnings * .2, cashEstimate);
                dividend = target.Outstanding > 0 && target.Register != null ? payout * shares / target.Outstanding : payout;
            }
            double observed = belief?.EstimatedPerformance ?? 0;
            double improvement = Math.Clamp(observed / investor.Performance - 1, 0, 1);
            // An observed benchmark only bounds a commercial forecast; it is not an acquired production stat.
            // The published patent component uses the existing license base fee as a conservative replacement proxy.
            double researchValue = strategic ? evidence.DisclosedResearchAssets * (double)TechnologyTrade.Value.BaseLicenseFee : 0;
            double limit = (dividend + investor.Contribution * improvement) * rules.CycleMonths / 3 + researchValue;
            if (limit <= ask) continue;
            double value = fit * (limit - ask) / ask;
            if (value <= bestValue) continue;
            best = (target.Name, ask, !distressed, fit, limit);
            bestValue = value;
        }
        return best;
    }

    private bool ExecutableCompetitorBid(string buyer, string target, double bid, bool hostile, bool checkLock = true)
    {
        var seller = MarketRivals.Firms.Find(f => f.Name == target);
        var acquirer = MarketRivals.Firms.Find(f => f.Name == buyer);
        if (acquirer == null || !IndependentRival(acquirer) || seller == null || !IndependentRival(seller) ||
            RivalStudio(target) is not {} issuer || RivalStudio(buyer) is not {} studio ||
            !double.IsFinite(bid) || bid <= 0 || bid > Math.Min(CompetitorOperatingWallet(acquirer, studio), (double)RivalResearchAvailableCash(studio))) return false;
        if (checkLock && RivalAcquisitionLocked(seller)) return false;
        return !issuer.IsListed || RivalRestriction(seller, buyer, checkLock: false).Length == 0 &&
            (hostile || issuer.Money < CompetitorConfig.Value.Reserve(issuer.EmployeeCount)) &&
            bid >= RivalDealPrice(seller, issuer, hostile, buyer);
    }

    internal double CompetitorStandingBid(string target) => Industry.Competitors.Firms.Where(d =>
        d.Project is { Move: "acquire", Legacy: false } p && p.Target == target &&
        ExecutableCompetitorBid(d.Name, target, p.Bid, p.Hostile, checkLock: false))
        .Select(d => d.Project.Bid).DefaultIfEmpty().Max();

    private bool SettleCompetitorBid(string buyer, IndustryCompetitorProject offer)
    {
        var target = MarketRivals.Firms.Find(f => f.Name == offer.Target);
        if (target == null || RivalStudio(target.Name) is not {} issuer) return false;
        // A due signed bid is submitted to the seller. Only the seller checks the actual reserve and price.
        bool Accepts(string bidder, IndustryCompetitorProject signed) =>
            ExecutableCompetitorBid(bidder, signed.Target, signed.Bid, signed.Hostile) &&
            CanBuyRival(target, bidder) && (signed.Hostile || issuer.Money < CompetitorConfig.Value.Reserve(issuer.EmployeeCount)) &&
            signed.Bid >= RivalDealPrice(target, issuer, signed.Hostile, bidder);
        if (!Accepts(buyer, offer)) return false;
        double next = Industry.Competitors.Firms.Where(d => d.Name != buyer && d.Project is { Move: "acquire" } p &&
            p.Target == offer.Target && p.Due <= GameMonth && Accepts(d.Name, p))
            .Select(d => d.Project.Bid).DefaultIfEmpty().Max();
        double ask = RivalDealPrice(target, issuer, offer.Hostile, buyer);
        if (next > offer.Bid) return false;
        // Debit the entire clearing price before deciding how many retained research seats can be funded.
        return CloseRivalAcquisition(target, buyer, offer.Hostile, offer, clearingPremium: Math.Max(0, next - ask)).Success;
    }

    private int AvailableRivalLeaseUnits(IndustryRivalFirm seller)
    {
        if (!MarketPeriodAt(GameMonth).HasValue) return 0;
        // Only this supplier's own assembly pool is offered; incoming leases cannot be resold.
        int slots = ReadRivalLeaseSlots(seller);
        double local = seller.Manufacturing?.RetailOrders / 3d ?? 0;
        return Math.Max(0, slots - (int)Math.Min(int.MaxValue, Math.Ceiling(local)));
    }

    private IndustryCampaignData _rivalLeaseCampaign;
    private int _rivalLeaseMonth = -1;
    private (IndustryCompetitorLease Contract, int Slots)[] _rivalLeaseDelivery;

    private void OpenRivalLeaseDelivery()
    {
        _rivalLeaseCampaign = Industry;
        _rivalLeaseMonth = GameMonth;
        _rivalLeaseDelivery = QuoteRivalLeaseDelivery();
    }

    private (IndustryCompetitorLease Contract, int Slots)[] ReadRivalLeaseDelivery() =>
        ReferenceEquals(_rivalLeaseCampaign, Industry) && _rivalLeaseMonth == GameMonth && _rivalLeaseDelivery != null
            ? _rivalLeaseDelivery : QuoteRivalLeaseDelivery();

    private (IndustryCompetitorLease Contract, int Slots)[] QuoteRivalLeaseDelivery()
    {
        if (!MarketPeriodAt(GameMonth).HasValue || Industry.Competitors.Leases.Count == 0) return [];
        return AllocateRivalLeaseSlots(Industry.Competitors.Leases, GameMonth, seller =>
            FindRivalFirm(seller) is {} firm ? ReadRivalLeaseSlots(firm) : 0,
            buyer => RivalStudio(buyer) is { IsOperating: true });
    }

    // Legacy overlapping obligations share the same seller pool. Earlier contracts have
    // priority; names and original save order resolve ties deterministically.
    private static (IndustryCompetitorLease Contract, int Slots)[] AllocateRivalLeaseSlots(
        IEnumerable<IndustryCompetitorLease> contracts, int month, Func<string, int> capacity, Func<string, bool> operatingBuyer)
    {
        var balances = new Dictionary<string, int>(StringComparer.Ordinal);
        var rows = new List<(IndustryCompetitorLease Contract, int Slots)>();
        foreach (var lease in contracts.Where(l => l.Start <= month && month <= l.Until)
            .OrderBy(l => l.Start).ThenBy(l => l.Seller, StringComparer.Ordinal).ThenBy(l => l.Buyer, StringComparer.Ordinal).ThenBy(l => l.Until)) {
            if (!balances.TryGetValue(lease.Seller, out int free)) free = Math.Max(0, capacity(lease.Seller));
            int delivered = operatingBuyer(lease.Buyer) ? Math.Min(free, lease.MonthlyUnits) : 0;
            balances[lease.Seller] = free - delivered;
            rows.Add((lease, delivered));
        }
        return rows.ToArray();
    }

    internal int CompetitorLeaseCapacity(string name)
    {
        var (incoming, outgoing) = CompetitorLeaseAllocation(name);
        return incoming - outgoing;
    }

    private (int Incoming, int Outgoing) CompetitorLeaseAllocation(string name)
    {
        long incoming = 0, outgoing = 0;
        foreach (var (contract, slots) in ReadRivalLeaseDelivery()) {
            if (contract.Seller == name) outgoing += slots;
            if (contract.Buyer == name) incoming += slots;
        }
        return ((int)Math.Min(int.MaxValue, incoming), (int)Math.Min(int.MaxValue, outgoing));
    }

    private bool SellCompetitorAsset(IndustryRivalFirm firm, IndustryCompetitorDesk desk, AIStudio seller, string move)
    {
        var r = CompetitorConfig.Value;
        float payment = (float)r.Actions.First(a => a.Move == move).Cost;
        int units = move == "lease" ? AvailableRivalLeaseUnits(firm) : 0;
        var pending = _competitor.UpcomingReleases.Where(x => x.studio == seller && x.game.Distribution?.Exclusive != true &&
                _devMgr.F17PortfolioTitle(seller.Name, x.game.WorkSerial) == null && !F17HoldRightsForFirstLook(seller.Name, x.game.WorkSerial))
            .OrderBy(x => x.game.ReleaseMonth).ThenBy(x => x.game.WorkSerial).ToArray();
        if (move == "lease" && (units <= 0 || Industry.Competitors.Leases.Any(l => l.Seller == seller.Name && l.Until >= GameMonth))) return false;
        if (move == "sellrights" && pending.Length == 0) return false;
        var buyers = MarketRivals.Firms.Where(f => f != firm && IndependentRival(f)).Select(f => (Firm:f,Studio:RivalStudio(f.Name)))
            .Where(b => CompetitorOperatingWallet(b.Firm,b.Studio) >= payment)
            .OrderByDescending(b => move == "lease" ? Math.Max(0,b.Firm.RetailMargin) : b.Firm.Sdk * b.Firm.MarketShare)
            .ThenBy(b => IndustryReplay.StudioKey(b.Firm.Name),StringComparer.Ordinal);
        foreach (var b in buyers)
        {
            if (move == "lease")
            {
                if (!PopulationDeviceMaker(b.Firm) || b.Firm.Manufacturing is not {} plant || plant.RetailOrders <= 0) continue;
                double demand = plant.RetailOrders / 3d - (plant.OnHand + plant.Pipeline) / (double)r.RecoveryMonths;
                int shortfall = (int)Math.Clamp(Math.Ceiling(demand - CompetitorProductionCapacity(b.Firm,b.Studio)),0,units);
                double margin = CurrentCompetitorShelfPrice(b.Firm) - b.Firm.LastUnitCost;
                if (shortfall == 0 || shortfall * r.RecoveryMonths * margin < payment) continue;
                Industry.Competitors.Leases.Add(new(firm.Name,b.Firm.Name,GameMonth+1,GameMonth+r.RecoveryMonths,shortfall,payment));
            }
            else
            {
                var candidates = StudioPlatforms(seller, GameMonth, funded: true).ToArray();
                var model = candidates.FirstOrDefault(t => t.Maker == b.Firm.Name && t.Quarter == b.Firm.ModelQuarter);
                if (model == null || DipOpenAccess(b.Firm.Name)) continue;
                var item = pending[0];
                if (F05HasPaidSigning(seller, item.game)) continue;
                var schedule = F05ScheduleDistribution(item.game, model);
                double ask = Math.Ceiling(DiplomacyAsk(seller,item.game,model,candidates,false) + F05StudioPortFunding(seller, schedule.Delay));
                if (!double.IsFinite(ask) || ask <= 0 || ask > int.MaxValue || ask > CompetitorOperatingWallet(b.Firm,b.Studio)) continue;
                payment=(float)ask;
                if (!schedule.Prelaunch) DipPact(b.Firm.Name,seller.Name,CompetitorPact.Exclusive,int.MaxValue);
                int slot = _competitor.UpcomingReleases.IndexOf(item);
                item.game.ReleaseMonth = schedule.Launch;
                item.game.Distribution = new(model,true,item.game.Distribution?.Alternative ?? 0) {
                    F05Launch = schedule.Prelaunch ? F05NewLaunchContract(model, schedule.Launch, (int)ask, 0) : null,
                    F05SupportThrough = schedule.Launch + PlatformEcologyRules.ExitReviewMonths - 1
                };
                item.monthsUntil += schedule.Delay;
                _competitor.UpcomingReleases[slot] = item;
                if (schedule.Prelaunch) {
                    b.Studio.PostCash(-payment, StudioCashKind.Contract, seller.Name);
                    payment = 0;
                }
            }
            if (payment > 0) {
                b.Studio.PostCash(-payment, StudioCashKind.Contract, seller.Name);
                ReceiveStudioRevenue(seller, payment, StudioCashKind.Contract, b.Studio.Name);
            }
            DipDelivered(b.Firm.Name,seller.Name);
            if (move=="lease") { DipPact(b.Firm.Name,seller.Name,CompetitorPact.TakeOrPay,GameMonth+r.RecoveryMonths+1); DipSupply(b.Firm.Name,seller.Name,payment,payment,0); }
            desk.RecoveryAfter = GameMonth + r.RecoveryMonths;
            RivalReport(RivalQuarter,b.Firm.Name,"trade",move,RivalQuarter);
            return true;
        }
        desk.RecoveryAfter = GameMonth + 1;
        return false;
    }

    private bool QueueCompetitorFlagship(IndustryRivalFirm f, AIStudio studio, double paidDevelopment)
    {
        var genres = EraGenres();
        var themes = Enum.GetValues<GameTheme>();
        var eligibleThemes = Array.FindAll(themes, theme => GameInitialUnlocks.IsThemeUnlocked(theme, WorldTechnology));
        if (genres.Length == 0 || eligibleThemes.Length == 0) return false;
        if (!PopulationProjectAllowed(f,"flagship","")) return false;
        if (Industry.Competitors.Firms.Find(row => row.Name == f.Name)?.Project is { Legacy: false } &&
            BoardFor(CompetitorCompanyId(f.Name)) is { ModuleBucket: not 0 } board && !EraGenre((GameGenre)board.GenreBucket)) return false;
        var model = StudioPlatforms(studio,GameMonth).FirstOrDefault(t => t.Maker == f.Name && t.Quarter == f.ModelQuarter);
        if (model == null) return false;
        int seed = RivalDraw(MarketRivals.Seed,GameMonth,"flagship/"+IndustryReplay.StudioKey(f.Name),int.MaxValue);
        var theme = themes[seed % themes.Length];
        if (Array.IndexOf(eligibleThemes, theme) < 0) theme = eligibleThemes[seed % eligibleThemes.Length];
        var genre = genres[seed % genres.Length];
        double score = Math.Clamp((studio.Reputation + 100 * model.Sdk) / 2,1,100);
        int forecast = (int)Math.Clamp(Math.Ceiling((model.Installed + studio.Fans) * (score / 100)),1,int.MaxValue);
        _competitor.QueueIndustryCompetitorTitle(studio,model,GameMonth,seed,genre,theme,(float)score,forecast,paidDevelopment);
        return true;
    }
}

public partial class CompetitorAI
{
    internal void QueueIndustryCompetitorTitle(AIStudio studio, IndustryStudioPlatform model, int month, int seed,
        GameGenre genre, GameTheme theme, float score, int forecast, double paidDevelopment = 0)
    {
        // The common release queue handles shelf age, demand, exclusivity, income, news and save/load.
        var title = new AIStudio.AIGameRelease { Name = GameTitles.LimitName(GameTitles.Generate(theme,new Random(seed))),
            ProductionCost = paidDevelopment, WorkSerial = ReserveWorkSerial(studio), ReleaseMonth = month + 1, Genre = genre, Theme = theme, Score = score,
            Sales = forecast, EngineSlot = studio.License?.EngineSlot ?? -1, RoyaltyRate = studio.License?.Royalty ?? 0,
            Distribution = new(model,true,0) };
        _gm.SignRivalSoftwareImplementation(studio, ref title);
        UpcomingReleases.Add((studio,title,1));
    }
}
