using System.Collections.Generic;
using System;
using System.Linq;

public partial class GameManager
{
    private sealed record CommerceSettlement(double Customers, double Income, double Cost, double Reach = 0,
        double Fees = 0, double Entitlements = 0, Dictionary<AIStudio, int> PartnerPayments = null,
        double RemoteClients = 0, int GiftMembers = 0);

    private CommerceSettlement QuoteCommerceMonth(IndustryCommerceConcept idea, IndustryCommerceTrial t, CommerceMarket m,
        IndustryCommerceState company = null, double? sdk = null, double? performance = null, CounterProductClose counterMarket = null)
    {
        bool player = company == null;
        var s = company ?? Distribution;
        int competitors = player ? t.Adopters.Count :
            (CommerceTrial(idea.Id)?.Adopters.Keys.Count(name => name != t.Pioneer) ?? 0) + (CommerceOperating(idea.Id) ? 1 : 0);
        competitors += EntrantChannelCompetition(idea.Id, player ? IndustryCommerceModel.Player : t.Pioneer);
        int age = GameMonth - t.Joined;
        double ramp = Math.Clamp(age / 18.0, 0, 1);
        double pool = Math.Min(50000 * ramp, m.MarketSize);
        var publishers = m.Rivals.GroupBy(r => r.Owner).ToArray();
        double competition = 1 / (1 + .08 * competitors);
        double demand, income, cost = idea.Monthly;
        // Retained accounts are not current billable sessions; never bill beyond real connected payment accounts.
        double paidOnline = InternetCommercialAccountLimit(GameMonth, InternetUse.Download, paid: true);
        double incrementalPaymentLoad = FixF18Rules.CommerceLoad(idea.Id, m.Closing && s.Trials.GetValueOrDefault("store")?.LastOperated == GameMonth);
        switch (idea.Id) {
            case "royalty": {
                var ledger = s.GameTradeIncome?.Read(GameMonth - 1);
                return new(ledger?.LicensedCopies ?? 0, ledger?.MediaFees ?? 0, cost);
            }
            case "expansion": {
                var expansions = m.Games.Where(g => g.Expansion);
                // Extra catalogue sales come from existing expansion owners. The base game's booked sales stay in its own account.
                demand = expansions.Sum(g => g.Buyers * .15 + Math.Min(1200, g.Product.Sales * .001) *
                    Math.Clamp(1 - (GameMonth - g.Product.OriginalReleaseMonth) / 96.0, 0, 1));
                demand = Math.Min(pool, demand * ramp * competition);
                income = demand * 6;
                cost += .9 * demand;
                break;
            }
            case "store": {
                bool closed = s.Platform == "closed";
                double ceiling = Math.Min(Math.Min(m.Capacity, paidOnline), closed ? m.Installs : m.MarketSize * 6);
                bool promotion = s.CampaignUntil >= GameMonth;
                if (!closed && counterMarket != null) competitors = CountStoreAdopters(t, counterMarket.Firms);
                double share = IndustryCommerceModel.Reach(s, ceiling, age, competitors, promotion);
                bool bypass = player && CommerceComputeBypass;
                if (bypass) share *= .65;
                string storeOwner = player ? F02Player : F02Owner(RivalStudio(t.Pioneer));
                var listed = m.Games.Where(g => CommerceListed(s, g.Product) && F02StoreListed(g.Product, null, storeOwner)).ToArray();
                double ownUnits = listed.Sum(g => g.Buyers * (g.Product.Platform == Platform.All ? .5 : 1));
                double thirdPartyAppeal = StoreServiceQuality(sdk ?? IndustryTech.SdkEase, performance ?? IndustryTech.EffectivePerformance);
                double EligibleStoreBuyers(CommerceRivalGame r) {
                    if (!F02StoreListed(r, storeOwner)) return 0;
                    if (closed) return r.Buyers;
                    var tactic = counterMarket?.Firms.Contains(r.Owner.Name) == true ? null :
                        (player ? t : CommerceTrial(idea.Id))?.Adopters.GetValueOrDefault(r.Owner.Name);
                    return tactic switch {
                        "exclusive" => 0, "giveaway" => r.Buyers * .45,
                        "discount" when s.Fee > 12 => r.Buyers * .60, _ => r.Buyers
                    };
                }
                var publisherDemand = publishers.ToDictionary(g => g.Key, g => g.Sum(EligibleStoreBuyers));
                double contestable = publisherDemand.Values.Sum();
                double beforeCompetition = contestable;
                if (!closed && counterMarket is { DivertedShare: > 0 }) {
                    foreach (var group in publishers)
                        publisherDemand[group.Key] -= CounterProductDiversion(group, counterMarket, EligibleStoreBuyers);
                    contestable = publisherDemand.Values.Sum();
                }
                double Appeal(double buyers) => Math.Min(pool, buyers * thirdPartyAppeal * (s.Fee > 30 ? .56 : 1));
                double attracted = Appeal(contestable);
                // A giveaway costs cash and earns no platform fee. An exclusive draws its licensed title to this store.
                double featured = promotion ? m.Rivals.Where(r => r.Release.Name == s.CampaignTitle && F02StoreListed(r, storeOwner)).Sum(r => r.Buyers) : 0;
                double exclusive = s.Campaign == "exclusive" ? featured * .35 : 0;
                double gifts = s.Campaign == "giveaway" ? Math.Min(ceiling * .12, featured * .20) : 0;
                double ThirdPartyOrders(double attraction) => listed.Length == 0 ? 0 : Math.Min(ceiling * .30, (attraction * share + exclusive) * ramp);
                double third = ThirdPartyOrders(attracted);
                double loyalty = .91 + .077 * IndustryCommerceModel.LockIn(s) - Math.Max(0, s.Fee - 30) * .012;
                if (s.Trials.GetValueOrDefault("subscription") is { Paused: false, Failed: < 0 } subscription && subscription.LastOperated == GameMonth - 1 && s.Accounts > 0)
                    loyalty += .012 * Math.Min(1, subscription.Customers / s.Accounts);
                if (bypass) loyalty -= .08;
                double retained = s.Accounts * loyalty;
                double StoreAccounts(double orders) => Math.Min(ceiling, retained + Math.Min(pool, (ownUnits * share + orders) * .60 + gifts * .80));
                double accounts = StoreAccounts(third);
                double transactions = Math.Min(accounts * 1.4, ownUnits * share + third);
                var ledger = s.GameTradeIncome?.Read(GameMonth - 1);
                double fees = ledger?.StoreFees ?? 0;
                double delivery = (gifts + (ledger?.ExternalStoreOrders ?? 0)) * StoreDeliveryCost;
                double shelfFees = ownUnits * .7 * s.RetailPressure;
                if (s.Protection == "service") delivery *= 1.25;
                double priorThird = ThirdPartyOrders(Appeal(beforeCompetition));
                var (reach, entitlementLimit) = AdjustStoreCompetition(share, ownUnits, third, priorThird, accounts,
                    StoreAccounts(priorThird), s.Entitlements * loyalty);
                return new(accounts, fees, cost + delivery + shelfFees, reach, fees,
                    Math.Clamp(s.Entitlements * loyalty + transactions + gifts, accounts, entitlementLimit));
            }
            case "f2p": {
                double active = 0;
                demand = m.Games.Where(CommerceMicrotransactions).Sum(g => {
                    // Compare actual purchasing power with a same-quality full-price title.
                    double benchmark = 15 + 25 * Math.Clamp((g.Product.ReleaseReviewScore - 20) / 60d, 0, 1) + 20 * g.Product.Scale;
                    double budget = g.Receipt?.PurchasePrice > 0 ? Math.Clamp(1 - g.Receipt.PurchasePrice / benchmark, 0, 1) : 0;
                    double intensity = GameReleasePricing.PlanAt(g.Product, g.Product.Market, GameMonth).MonetizationIntensity;
                    double sessions = !player ? g.ServicedSessions ?? 0 : _serverMgr.CanHost(g.Product)
                        ? m.Closing ? _serverMgr.ClosedConnections(g.Product) : _serverMgr.ForecastConnections(g.Product) : 0;
                    sessions *= InternetGameServiceReach(g.Product, GameMonth);
                    active += sessions * intensity;
                    return Math.Min(g.Buyers, sessions) * intensity * ((g.Product.Platform == Platform.Mobile ? .15 : .08) + .08 * budget);
                });
                demand = Math.Min(Math.Min(paidOnline, pool), Math.Min(Math.Min(active, m.Capacity / incrementalPaymentLoad), (t.Customers * .74 + demand) * competition));
                income = demand * (1.2 + 1.8 * ramp);
                cost += demand * .50;
                break;
            }
            case "subscription": {
                double ceiling = Math.Min(paidOnline, Math.Min(m.Capacity / incrementalPaymentLoad, s.Accounts));
                double signups = Math.Min(s.Accounts * .04, m.Games.Where(g => CommerceListed(s, g.Product)).Sum(g => (double)g.Buyers) * .09);
                demand = Math.Min(ceiling, Math.Max(0, t.Customers - (player ? PriorGiftMembers(t.LastOperated) : 0)) * (.91 + .06 * IndustryCommerceModel.LockIn(s)) + signups * ramp * competition);
                income = demand * 8;
                double peerUnits = publishers.Sum(g => g.Sum(r => r.Buyers));
                double advances = Math.Min(6000, peerUnits * .09);
                var rights = publishers.ToDictionary(g => g.Key, g => (int)Math.Floor(advances * g.Sum(r => r.Buyers) / peerUnits));
                int gifts = player ? BundleMemberships((int)Math.Clamp(ceiling - demand, 0, int.MaxValue), false) : 0;
                return new(demand + gifts, income, cost + (demand + gifts) * 3.5 + rights.Values.Sum(), PartnerPayments: rights, GiftMembers: gifts);
            }
            default: {
                double buyers = m.Games.Sum(g => (double)g.Buyers);
                // Demand lost at a signed machine's install ceiling can buy a stream without buying that machine.
                double unserved = m.Games.Where(g => g.Receipt?.Target != null && g.Receipt.Audit != null)
                    .Sum(g => Math.Max(0, Math.Floor(g.Receipt.Audit.Orders) - g.Receipt.Target.Installed));
                double remote = Math.Floor(unserved * .055 * ramp * competition);
                double connectedStream = InternetCommercialAccountLimit(GameMonth, InternetUse.Interactive, paid: true, minimum: 5);
                double ceiling = Math.Floor(Math.Min(connectedStream, Math.Min(50000 * ramp, m.Capacity / FixF18Rules.Rules.StreamLoad)));
                double regular = Math.Floor(t.Customers * .84 + buyers * .055 * ramp * competition);
                demand = Math.Min(ceiling, regular + remote);
                double fill = demand / Math.Max(1, m.Capacity / FixF18Rules.Rules.StreamLoad);
                cost += demand * (4.5 + (3.5 + 6 * fill) / Math.Clamp(IndustryTech.StorageBandwidthMultiplier, 1, 5));
                return new(demand, demand * 12, cost, RemoteClients: Math.Min(remote, Math.Max(0, ceiling - regular)));
            }
        }
        return new(demand, income, cost);
    }

    private void OperateIndustryCommerce(IndustryCommerceConcept idea, IndustryCommerceTrial t, CommerceMarket m,
        CounterProductClose counterMarket, FixF18CapacityBudget capacity)
    {
        var s = Distribution;
        var q = !t.Paused && CommerceReady(idea.Id, m) ? QuoteCommerceMonth(idea, t, m, counterMarket: counterMarket) : null;
        // No sales, accounts or evidence get booked for a month that could not be serviced.
        bool funded = q != null && _res.SpendMoney((float)Math.Ceiling(q.Cost), "publishing", null, "industry.commerce.cost." + idea.Id);
        t.LastCost = funded ? Math.Ceiling(q.Cost) : 0;
        bool bookedAtTrade = idea.Id is "royalty" or "store";
        var ledger = s.GameTradeIncome?.Read(GameMonth - 1);
        t.LastIncome = bookedAtTrade ? (idea.Id == "royalty" ? ledger?.MediaFees : ledger?.StoreFees) ?? 0 :
            funded ? Math.Floor(q.Income * (GameMonth < t.CliffUntil ? 1 - t.CliffCut : 1)) : 0;
        t.LastLicensedCopies = idea.Id == "royalty" ? (int)Math.Min(int.MaxValue, ledger?.LicensedCopies ?? 0) : 0;
        if (idea.Id == "store") s.LastFeeIncome = t.LastIncome;
        t.LastRightsPayment = funded && idea.Id == "subscription" ? q.PartnerPayments.Values.Sum() : 0;
        t.LastRemoteClients = funded ? q.RemoteClients : 0;
        if (funded) {
            if (q.PartnerPayments != null)
                foreach (var (owner, amount) in q.PartnerPayments) ReceiveStudioRevenue(owner, idea.Id == "subscription" ? amount : -amount, StudioCashKind.Contract, idea.Id);
            foreach (var g in m.Games.Where(g => g.Buyers > 0)) {
                if (idea.Id == "f2p" && t.LastIncome > 0 && CommerceMicrotransactions(g)) ReportCommerceBacklash("f2p", g.Product, 10);
                if (idea.Id == "store" && IndustryCommerceDrmActive && CommerceListed(g.Product))
                    ReportCommerceBacklash("drm", g.Product, 8);
                if (idea.Id == "expansion" && g.Expansion) {
                    var addons = CommerceAddons(g.Product);
                    if (addons.Count(p => p.PostRelease == PostReleaseType.SkinDLC && p.SuggestedPrice > 0) >
                        1 + addons.Count(p => p.PostRelease == PostReleaseType.Expansion)) ReportCommerceBacklash("expansion", g.Product, 12);
                }
            }
            if (idea.Id == "store") F02BookStoreSales(null, []);
            double used = FixF18Rules.CommerceLoad(idea.Id, s.Trials.GetValueOrDefault("store")?.LastOperated == GameMonth) * q.Customers;
            capacity.Use(used);
            if (used > 0) s.F18CapacityUsed[idea.Id] = used;
            t.LastOperated = GameMonth;
            if (q.GiftMembers > 0) BundleMemberships(q.GiftMembers, true);
            t.Customers = q.Customers;
            if (!bookedAtTrade)
                _res.EarnMoney((float)t.LastIncome, "publishing_royalty", null, "industry.commerce.income." + idea.Id,
                    enjoinableShare: idea.Id == "cloud" ? 1 : 0);
            if (idea.Id == "store") {
                s.Accounts = q.Customers; s.Entitlements = q.Entitlements; s.LastShare = q.Reach;
                s.LastTrafficCost = t.LastCost;
                F02UpdateStore(s, m);
            }
        } else t.Customers *= .93;
        if (t.Pioneer == IndustryCommerceModel.Player && t.Proven < 0) {
            double audience = idea.Id == "royalty" ? Math.Max(5000, m.ConsoleBuyers + m.Installs) : m.MarketSize;
            // Hardware already collected the discounted price. Its lost margin counts against proof without a second cash debit.
            double discount = idea.Id == "royalty" ? Industry.Hardware.Products.Where(p => IndustryHardwareDesign.IsPlatform(p.Blueprint.Form) && p.LastSale?.Month == GameMonth)
                .Sum(p => {
                    var cut = p.BinBook.Months.GetValueOrDefault(GameMonth);
                    return Math.Max(0, (p.LastSale.Units - (cut?.Sold ?? 0)) * p.Blueprint.Price + (cut?.Gross ?? 0) - p.LastSale.HardwareGross);
                }) : 0;
            IndustryCommerceModel.RecordEvidence(t, GameMonth, t.LastIncome, t.LastCost + discount, t.Customers / audience, funded);
        }
    }

    private double CommerceCampaignPrice(string tactic, CommerceRivalGame game) => game == null ? 0 :
        Math.Ceiling((tactic == "exclusive" ? 45000 : 15000) + Math.Min(80000, game.Buyers * (tactic == "exclusive" ? 5 : 2)));

    private CommerceRivalGame CommerceCampaignTitle(CommerceMarket m) => m.Rivals.OrderByDescending(r => r.Buyers).FirstOrDefault();
    private void RunCommerceCampaign(string tactic)
    {
        var s = Distribution;
        if (!CommerceOperating("store") || s.Platform != "open" || s.CampaignUntil >= GameMonth || tactic == "exclusive" && IndustryRivalAccessOrder || tactic is not ("exclusive" or "giveaway")) return;
        var title = CommerceCampaignTitle(ReadCommerceMarket());
        if (title == null) return;
        double price = CommerceCampaignPrice(tactic, title);
        if (!_res.SpendMoney((float)price, "publishing", title.Release.Name, "industry.commerce.cost." + tactic)) return;
        ReceiveStudioRevenue(title.Owner, (float)price, StudioCashKind.Contract, title.Release.WorkSerial.ToString());
        s.Campaign = tactic; s.CampaignUntil = GameMonth + 3; s.CampaignTitle = title.Release.Name;
        if (CommerceTrial("store") is { Proven: < 0 } t) t.QuarterNet -= price;
    }
}
