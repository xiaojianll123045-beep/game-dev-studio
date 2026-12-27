using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ResearchPortfolio;

public sealed partial class IndustryRivalFirm
{
    // A missing field denotes a pre-revision entrant. Its established business remains intact.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompetitorEntrantCommerce EntrantCommerce { get; set; }
}

public sealed record CompetitorEntrantCommerceOrder(string Activity, string Product, int Signed, double Budget);

public sealed partial class CompetitorEntrantCommerce : IJsonOnDeserialized
{
    public int LastMonth { get; set; } = -1;
    public int ServerPaidMonth { get; set; } = -1;
    public ServerTier Server { get; set; }
    public long F18ServerArrears { get; set; }
    public FixF18PrivacyBook F18Privacy { get; set; } = new();
    public long F18PrivacyArrears { get; set; }
    public double CompilerMaturity { get; set; }
    public IndustryCommerceState Channels { get; set; } = new();
    public EmpireState Enterprise { get; set; }
    public List<CompetitorEntrantCommerceOrder> Orders { get; set; } = new();

    public void OnDeserialized()
    {
        if (B09ServerOverloadMonths < 0 || B09LastServerDemand < 0 || LastMonth < -1 || ServerPaidMonth < -1 || ServerPaidMonth > LastMonth || !Enum.IsDefined(Server) ||
            Server == ServerTier.None && ServerPaidMonth >= 0 || !double.IsFinite(CompilerMaturity) || CompilerMaturity is < 0 or > 100 ||
            Channels?.Trials == null || !double.IsFinite(Channels.Accounts) || Channels.Accounts < 0 ||
            !double.IsFinite(Channels.Entitlements) || Channels.Entitlements < Channels.Accounts ||
            Channels.Trials.Any(p => p.Key is not ("store" or "subscription" or "f2p") || p.Value == null ||
                p.Value.Joined < 0 || p.Value.Joined > LastMonth || p.Value.Started != p.Value.Joined ||
                p.Value.LastOperated < -1 || p.Value.LastOperated > LastMonth ||
                !double.IsFinite(p.Value.Customers) || p.Value.Customers < 0) ||
            Orders == null || Orders.Any(o => o == null || o.Signed < 0 || !double.IsFinite(o.Budget) || o.Budget <= 0 ||
                (o.Activity == "enterprise" ? string.IsNullOrEmpty(o.Product) : o.Product != "" ||
                    o.Activity is not ("games" or "server" or "sdk" or "store" or "subscription" or "f2p"))) ||
            Orders.Select(o => o.Activity).Distinct(StringComparer.Ordinal).Count() != Orders.Count)
            throw new JsonException("Invalid entrant commerce state");
    }
}

public sealed partial class EmpireState
{
    internal double CloseEntrantEnterprise(EmpireFrame frame)
    {
        double income = 0, costs = 0;
        if (IndustryDateRules.AuditWindow(frame.Year) && frame.Pay != null)
            foreach (var product in Products.OrderBy(p => p.Id, StringComparer.Ordinal))
                if (CanAuditSoftwareDate(frame, product) && frame.Pay(SoftwareDateAuditQuote(frame, product, Find(EmpireKind.Software)?.Staff ?? 0), "software"))
                    product.Audited = true;
        SoftwareMonth(frame, ref income, ref costs);
        return income;
    }
}

public partial class GameManager
{
    internal static bool SteamDeckTechnologyReady(WorldTechState world) =>
        world.IsAvailable("device.Handheld") && world.IsAvailable("media.Digital");

    internal bool HasProvenWorldReleaseChannel(string channel) =>
        HasProvenReleaseChannel(channel) || HasProvenEntrantReleaseChannel(channel);

    internal bool HasProvenEntrantReleaseChannel(string channel) =>
        MarketRivals.Firms.Any(firm =>
            firm.EntrantCommerce?.Channels.Trials.GetValueOrDefault(channel) is { Proven: >= 0 } trial &&
            trial.Proven <= GameMonth);

    private static bool EntrantDigitalChannel(string idea) => idea is "store" or "subscription" or "f2p";

    private static double CommerceSwitchQuote(IndustryCommerceConcept idea, double retail, double revenue,
        double minimumRevenue = 1) => idea.Setup + (EntrantDigitalChannel(idea.Id)
            ? EmpireState.RetailCost(retail / Math.Max(minimumRevenue, revenue), retail) : 0);

    private static bool EntrantCanUseLegacyCommerceProject(IndustryRivalFirm firm, string move, string target) =>
        firm.EntrantCommerce == null || move switch {
            "copy" or "launcher" => false,
            "sdk" => target == "eda",
            _ => true
        };

    private static void InitializeEntrantCommerce(IndustryRivalFirm firm)
    {
        firm.EntrantCommerce = new();
        firm.DistributionAccounts = firm.DistributionEntitlements = firm.Sdk = 0;
        firm.EnterpriseAccounts = 0;
        firm.Adopted.RemoveWhere(EntrantDigitalChannel);
    }
}


public partial class GameManager
{
    private const string EntrantCompilerDomain = "compilers_and_development_tools";

    private int EntrantChannelCompetition(string idea, string excluding)
    {
        if (!EntrantDigitalChannel(idea)) return 0;
        return MarketRivals.Firms.Count(f => f.Name != excluding && f.Parent.Length == 0 &&
            f.EntrantCommerce?.Channels.Trials.GetValueOrDefault(idea) is { LastOperated: >= 0 } trial &&
            trial.LastOperated >= GameMonth - 1 && IndependentRival(f));
    }

    internal bool EntrantCanLaunchFreeTitle(AIStudio studio) => HasIndustryCampaign && EraFreeToPlay && PopulationPublishesGames(studio.Name);

    private CommerceMarket EntrantCommerceMarket(IndustryRivalFirm firm, AIStudio studio, CommerceMarket market, int closed, double capacity,
        IReadOnlyDictionary<AIStudio.AIGameRelease, int> closedConnections = null)
    {
        var games = F18EntrantProducts(studio, closed).Select(p => {
            var receipt = p.Release.MarketSales.Account.Receipts.LastOrDefault(x => x.Month == closed);
            return new CommerceGame(p.Game, receipt?.Units ?? 0, receipt, false, closedConnections?.GetValueOrDefault(p.Release) ?? 0);
        }).ToArray();
        double demand = ServerData.ComputeDemand(games.Select(g => g.Product), closed);
        var competitors = market.Rivals.Where(r => r.Owner != studio && !CourtFrozen(r.Owner.Name)).ToArray();
        double installs = firm.ShippedModels.Values.Where(m => m.FirstShipment is >= 0 && m.FirstShipment <= closed)
            .Sum(m => (double)m.Players);
        return market with { Games = games, Rivals = competitors, Capacity = Math.Max(0, Math.Floor(Math.Max(0, capacity - demand) * ServerData.Data[firm.EntrantCommerce.Server].Reliability) -
            SoftwareHostedUnits(MarketOwner(studio.Name), GameMonth)), Installs = installs };
    }

    private static bool EntrantStoreOperating(CompetitorEntrantCommerce commerce, int month) =>
        commerce.Channels.Trials.TryGetValue("store", out var store) && store.LastOperated == month;

    private void SignEntrantCommerce(Dictionary<string,IndustryCompetitorDesk> desks)
    {
        if (KernelPhase != IndustryKernelPhase.Rivals) return;
        CommerceMarket market = null;
        foreach (var firm in MarketRivals.Firms) {
            if (firm.EntrantCommerce is not {} commerce || !IndependentRival(firm) ||
                !IndustryDecisionRosterIncludes(firm.Name) || RivalStudio(firm.Name) is not {} studio ||
                studio.FoundedMonth >= GameMonth || CourtFrozen(studio.Name) || commerce.Orders.Count != 0) continue;

            double available = CompetitorOperatingWallet(firm, studio) - Outstanding(desks.GetValueOrDefault(firm.Name)?.Project) -
                Industry.CompetitorChannelOrders.Where(o => o.Company == firm.Name && o.Signed == GameMonth).Sum(o => o.Budget);
            int serverCapacity = FixF18Rules.Capacity(commerce.Server, EraOnline, IndustryYear);
            bool serversEnabled = ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem);
            if (EraFreeToPlay || serversEnabled && F18NetworkGamesAvailable) {
                if (CanFoundEntrantGames(firm, studio)) {
                    double quote = 0;
                    FoundEntrantGames(amount => { quote = amount; return false; }, out _);
                    Sign("games", "", quote);
                } else if (serversEnabled && PopulationPublishesGames(studio.Name)) {
                    Sign("server", "", B09RivalServerOrder(commerce, Math.Min(available, (double)studio.Wallet.Available)));
                }
            }

            var channels = commerce.Channels;
            if (serversEnabled && commerce.ServerPaidMonth == GameMonth) {
                market ??= ReadCommerceMarket();
                var inputs = EntrantCommerceMarket(firm, studio, market, GameMonth, serverCapacity);
                foreach (var idea in IndustryCommerceConcept.All) {
                    if (!EntrantDigitalChannel(idea.Id) || channels.Trials.ContainsKey(idea.Id) || !CommerceWindow(idea) ||
                        !CommerceReady(idea.Id, inputs, channels, EntrantStoreOperating(commerce, GameMonth))) continue;
                    Sign(idea.Id, "", CommerceRivalSwitchCost(idea, studio, firm));
                }
            }

            double sdkBudget = TechRoadmap.FundingLevels.FirstOrDefault(n => n > 0);
            if (firm.Sdk < IndustryTechnologyState.SdkFromCompiler(100, 1) && EntrantCompilerStaff(firm) > 0)
                Sign("sdk", "", sdkBudget);
            if (commerce.Enterprise == null && EntrantEnterpriseFrame(firm, studio, out var business, out var frame) &&
                business.Available(frame, business.Find(EmpireKind.Software)) >= 3) {
                var product = frame.Rules.Products.FirstOrDefault(p => p.Family == "Enterprise" && business.PrototypeReady(frame, p));
                if (product != null) Sign("enterprise", product.Id, EmpireState.SoftwareLaunchCost(product));
            }

            void Sign(string activity, string product, double budget)
            {
                if (!(budget > 0) || budget > available) return;
                commerce.Orders.Add(new(activity, product, GameMonth, budget));
                available -= budget;
            }
        }
    }

    private bool CanFoundEntrantGames(IndustryRivalFirm firm, AIStudio studio) => studio.EmployeeCount > 0 &&
        !PopulationPublishesGames(firm.Name) && PopulationCompany(firm.Name) is {} company &&
        CompetitorCanAcquireDepartment(company.Id, EmpireKind.Games);

    private bool FoundEntrantGames(Func<double, bool> pay, out EmpireDivision division)
    {
        var formation = new EmpireState { Divisions = new() };
        bool founded = formation.Found(new EmpireFrame { Month = GameMonth, Pay = (amount, _) => pay(amount) }, EmpireKind.Games);
        division = formation.Find(EmpireKind.Games);
        return founded;
    }

    private bool PayEntrantCommerce(IndustryRivalFirm firm, AIStudio studio, double amount, string source,
        StudioCashKind kind = StudioCashKind.Expense)
    {
        if (!double.IsFinite(amount) || amount < 0 || amount > CompetitorOperatingWallet(firm, studio) ||
            amount > (double)studio.Wallet.Available) return false;
        decimal debit = -(decimal)amount;
        studio.PostCash((double)debit, kind, source, exact: debit);
        return true;
    }

    private bool EntrantEnterpriseFrame(IndustryRivalFirm firm, AIStudio studio, out EmpireState business, out EmpireFrame frame)
    {
        var law = PopulationCompany(firm.Name);
        int staff = CompetitorDepartmentStaff(firm, EmpireKind.Software);
        business = firm.EntrantCommerce.Enterprise ?? new();
        frame = null;
        if (staff == 0 || law == null) return false;
        var division = business.Find(EmpireKind.Software);
        if (division == null) {
            division = new() { Kind = EmpireKind.Software };
            business.Divisions.Add(division);
        }
        division.Staff = staff;
        if (law.Divisions.Find(d => d.Kind == EmpireKind.Software) is {} unit) {
            division.Knowledge = unit.Knowledge;
            division.Quota = unit.Quota;
        }
        string owner = RivalTechCompany(studio.Name);
        frame = new() {
            Month = GameMonth, Year = IndustryYear, Rules = EmpireRules.Value, Listed = studio.IsListed,
            IsTechnologyAvailable = WorldTechnology.IsAvailable, RegionalDemand = EconomyDemand,
            SoftwareTechnologyGrade = id => OwnedSoftwareTechnologyGrade(owner, id),
            ShipSoftwareTechnology = (product, tech) => RecordEnterpriseSoftwareShipment(owner, product, tech),
            EnterpriseReach = SoftwareEnterpriseReach(business),
            EnterpriseBidCompetition = Math.Log(1 + Math.Max(0, MarketRivals.Firms.Where(f => f != firm && f.EnterpriseAccounts > 0 &&
                IndependentRival(f)).Sum(f => (double)f.EnterpriseAccounts) +
                Empire.Products.Where(p => p.Users > 0 && EmpireRules.Value.Products.Any(d => d.Id == p.Id && d.Family == "Enterprise"))
                    .Sum(p => p.Users)) / KernelRules.ReferenceUsers),
            Pay = (n, _) => PayEntrantCommerce(firm, studio, n, "commerce/enterprise")
        };
        return true;
    }

    private int EntrantCompilerStaff(IndustryRivalFirm firm) =>
        CompetitorDepartmentStaff(firm, EmpireKind.Compiler) + CompetitorDepartmentStaff(firm, EmpireKind.Engine) +
        CompetitorDepartmentStaff(firm, EmpireKind.OS) + CompetitorDepartmentStaff(firm, EmpireKind.Hardware) +
        CompetitorDepartmentStaff(firm, EmpireKind.Games);

    private void FundEntrantSdk(IndustryRivalFirm firm, AIStudio studio, double budget)
    {
        int company = CompetitorCompanyId(firm.Name), staff = EntrantCompilerStaff(firm);
        if (company <= 0 || staff <= 0 || !TechRoadmap.FundingLevels.Contains((int)budget)) return;
        var lead = new LeadId("company", company.ToString(CultureInfo.InvariantCulture));
        var plan = new ResearchPolicy(company, GameMonth, BudgetMode.Fixed, SignedResearchMoney(budget), 0,
            [.. ResearchRules.DomainIds.Select(id => new DomainShare(id, id == EntrantCompilerDomain ? Ratio.One : Ratio.Zero))],
            [new(lead, EntrantCompilerDomain, Ratio.One)]);
        var input = new CompanyMonth(company, GameMonth, null, SignedResearchMoney(CompetitorOperatingWallet(firm, studio)),
            [new(lead.Id, ResearchFraction(staff) * ResearchRules.ReferenceHours)],
            [new(company, lead, [lead.Id], new(Ratio.One, Ratio.One, Ratio.One, Ratio.One, ResearchRegionCapacity(HomeRegion)))]);
        var quote = PortfolioMath.Quote(ResearchRules, plan, input);
        if (quote.Payable <= 0 || !PayEntrantCommerce(firm, studio, quote.Payable, "commerce/sdk")) return;
        var close = PortfolioMath.Evaluate(ResearchRules, plan, input, quote.Payable, []);
        double work = ResearchNumber(close.Domains.First(d => d.DomainId == EntrantCompilerDomain).EffectiveInvestment);
        double effort = Math.Pow(1 + work / TechRoadmap.Balance.BudgetUnit, TechRoadmap.Balance.BudgetExponent) - 1;
        var commerce = firm.EntrantCommerce;
        commerce.CompilerMaturity = IndustryTechnologyState.AdvanceCompiler(commerce.CompilerMaturity, PublishedCompilerAvailable, effort);
        firm.Sdk = Math.Max(firm.Sdk, IndustryTechnologyState.SdkFromCompiler(commerce.CompilerMaturity, 1));
    }

    private void SettleEntrantCommerce()
    {
        CommerceMarket market = null;
        foreach (var firm in MarketRivals.Firms) {
            if (!IndependentRival(firm) || RivalStudio(firm.Name) is not {} studio || studio.FoundedMonth >= GameMonth ||
                CourtFrozen(studio.Name)) continue;
            if (firm.EntrantCommerce is not {} commerce)
            {
                CloseF18LegacyRival(firm, studio);
                continue;
            }
            if (commerce.LastMonth >= GameMonth) continue;
            commerce.LastMonth = GameMonth;
            var orders = commerce.Orders.Where(o => o.Signed == GameMonth - 1).ToArray();
            commerce.Orders.RemoveAll(o => o.Signed < GameMonth);
            bool serversEnabled = ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem);
            if ((EraFreeToPlay || serversEnabled && F18NetworkGamesAvailable) && orders.FirstOrDefault(o => o.Activity == "games") is {} games &&
                CanFoundEntrantGames(firm, studio) && FoundEntrantGames(amount => amount <= games.Budget &&
                    PayEntrantCommerce(firm, studio, amount, "commerce/games/setup"), out var gamesDivision)) {
                var company = PopulationCompany(firm.Name);
                string region = (company.RegisteredOffice ?? ResolveCompanyOffice(company)).Region;
                gamesDivision.Hub = region;
                gamesDivision.Hubs = [region];
                company.Divisions.Add(gamesDivision);
                SyncPopulationJobs(company, studio, firm);
            }
            if (serversEnabled && orders.FirstOrDefault(o => o.Activity == "server") is {} serverOrder && PopulationPublishesGames(studio.Name)) {
                int price = B09RivalServerOrder(commerce, Math.Min(CompetitorOperatingWallet(firm, studio), (double)studio.Wallet.Available));
                if (price > 0 && price <= serverOrder.Budget && PayEntrantCommerce(firm, studio, price, "commerce/server/setup", StudioCashKind.Investment))
                {
                    commerce.Server = ServerData.NextTier(commerce.Server);
                    commerce.B09ServerOverloadMonths = 0;
                }
            }
            int capacity = FixF18Rules.Capacity(commerce.Server, EraOnline, IndustryYear);
            var products = F18EntrantProducts(studio, GameMonth - 1);
            var requests = products.ToDictionary(p => p.Game, p => ServerData.TitleDemand(p.Game, GameMonth - 1, closing: true));
            int demand = (int)Math.Min(int.MaxValue, requests.Values.Sum(n => (long)n));
            var hosting = ServerData.Quote(commerce.Server, demand, capacity: capacity);
            if (serversEnabled && commerce.Server != ServerTier.None)
            {
                if (PayEntrantCommerce(firm, studio, FixF18Rules.AccrueServerDebt(commerce.F18ServerArrears, hosting.Fee), "commerce/server/service"))
                {
                    commerce.ServerPaidMonth = GameMonth;
                    commerce.F18ServerArrears = 0;
                }
                else commerce.F18ServerArrears = FixF18Rules.AccrueServerDebt(commerce.F18ServerArrears,
                    commerce.F18ServerArrears == 0 ? hosting.Fee : hosting.BaseFee);
            }
            int served = commerce.ServerPaidMonth == GameMonth ? hosting.Served : 0;
            commerce.B09LastServerDemand = B09RivalServerDemand(firm, studio, demand);
            commerce.B09ServerOverloadMonths = FixF18Rules.B09ObserveServerLoad(commerce.B09ServerOverloadMonths,
                commerce.B09LastServerDemand, commerce.ServerPaidMonth == GameMonth ? capacity : 0);
            CloseF18RivalGames(firm, studio, commerce, products, requests, demand, served);
            if (commerce.Server != ServerTier.None || commerce.Channels.Trials.Count != 0) {
                market ??= ReadCommerceMarket();
                var connections = products.ToDictionary(row => row.Release,
                    row => FixF18Rules.Share(requests[row.Game], demand, served));
                var inputs = EntrantCommerceMarket(firm, studio, market, GameMonth - 1,
                    commerce.ServerPaidMonth == GameMonth ? capacity : 0, connections);
                CloseEntrantChannels(firm, studio, inputs, orders);
            }
            CloseF18RivalPrivacy(firm, studio, commerce);
            if (EntrantEnterpriseFrame(firm, studio, out var business, out var frame)) {
                if (commerce.Enterprise != null) {
                    PostEntrantCommerceIncome(studio, "enterprise", business.CloseEntrantEnterprise(frame));
                    firm.EnterpriseAccounts = (int)Math.Min(int.MaxValue, business.Products.Sum(p => p.Users));
                } else if (orders.FirstOrDefault(o => o.Activity == "enterprise") is {} order &&
                    frame.Rules.Products.FirstOrDefault(p => p.Family == "Enterprise" && p.Id == order.Product) is {} product &&
                    EmpireState.SoftwareLaunchCost(product) <= order.Budget &&
                    business.Launch(frame, product.Id, (PopulationCompany(firm.Name).RegisteredOffice ?? ResolveCompanyOffice(PopulationCompany(firm.Name))).Region)) {
                    commerce.Enterprise = business;
                }
            } else if (commerce.Enterprise is {} existing) {
                // The player's maintenance rules freeze unsupported products and reduce their reach.
                var division = existing.Find(EmpireKind.Software);
                if (division != null) division.Staff = 0;
                existing.CloseEntrantEnterprise(new() { Month = GameMonth, Year = IndustryYear, Rules = EmpireRules.Value });
                firm.EnterpriseAccounts = (int)Math.Min(int.MaxValue, existing.Products.Sum(p => p.Users));
            }
            if (orders.FirstOrDefault(o => o.Activity == "sdk") is {} sdk) FundEntrantSdk(firm, studio, sdk.Budget);
        }
    }

    private void CloseEntrantChannels(IndustryRivalFirm firm, AIStudio studio, CommerceMarket inputs, CompetitorEntrantCommerceOrder[] orders)
    {
        var commerce = firm.EntrantCommerce;
        var state = commerce.Channels;
        state.LastMonth = GameMonth;
        state.LastFeeIncome = state.LastTrafficCost = 0;
        var capacity = new FixF18CapacityBudget(inputs.Capacity);
        int deliveryReserve = state.B01ReserveStoreDelivery(capacity, 0, GameMonth);
        foreach (var idea in IndustryCommerceConcept.All) {
            if (!EntrantDigitalChannel(idea.Id)) continue;
            inputs = inputs with { Capacity = capacity.Remaining, Closing = true };
            bool ready = CommerceWindow(idea) && CommerceReady(idea.Id, inputs, state, EntrantStoreOperating(commerce, GameMonth));
            if (!state.Trials.TryGetValue(idea.Id, out var trial)) {
                var order = orders.FirstOrDefault(o => o.Activity == idea.Id);
                if (order == null || !ready) continue;
                double setup = CommerceRivalSwitchCost(idea, studio, firm);
                if (setup > order.Budget || !PayEntrantCommerce(firm, studio, setup, "commerce/" + idea.Id + "/setup")) continue;
                trial = new() { Pioneer = studio.Name, Started = GameMonth, Joined = GameMonth, Quarter = GameMonth / 3, QuarterNet = -setup };
                state.Trials.Add(idea.Id, trial);
                firm.Adopted.Add(idea.Id);
                if (idea.Id is "store" or "subscription") {
                    ApplyCommerceTransitionTerms(trial, studio.IsListed);
                    state.RetailPressure = CommerceTransitionPressure(state.RetailPressure, setup, idea.Setup);
                }
                continue;
            }
            var q = ready && trial.Joined < GameMonth && !trial.Paused ? QuoteCommerceMonth(idea, trial, inputs, state, firm.Sdk, firm.Performance) : null;
            bool funded = q != null && PayEntrantCommerce(firm, studio, Math.Ceiling(q.Cost), "commerce/" + idea.Id + "/service");
            trial.LastIncome = trial.LastCost = trial.LastRightsPayment = 0;
            if (funded) {
                if (idea.Id == "store") F02BookStoreSales(studio, []);
                capacity.Use(FixF18Rules.CommerceLoad(idea.Id, EntrantStoreOperating(commerce, GameMonth)) * q.Customers);
                trial.LastOperated = GameMonth;
                if (idea.Id is "store" or "subscription")
                    RecordFundedRivalDateAsset(studio, "billing", "commerce/" + idea.Id, studio.Name);
                trial.Customers = q.Customers;
                trial.LastCost = Math.Ceiling(q.Cost);
                double income = q.Income;
                if (q.PartnerPayments != null) {
                    foreach (var (partner, amount) in q.PartnerPayments) {
                        if (amount <= 0) continue;
                        if (idea.Id == "subscription") {
                            ReceiveStudioRevenue(partner, amount, StudioCashKind.Contract, "commerce/subscription");
                            trial.LastRightsPayment += amount;
                        } else {
                            int fee = (int)Math.Min(amount, (double)partner.Wallet.Available);
                            partner.PostCash(-fee, StudioCashKind.Contract, "commerce/store", exact: -fee);
                            income -= amount - fee;
                        }
                    }
                }
                trial.LastIncome = idea.Id == "store" ? q.Fees :
                    Math.Floor(income * (GameMonth < trial.CliffUntil ? 1 - trial.CliffCut : 1));
                if (idea.Id != "store") PostEntrantCommerceIncome(studio, idea.Id, trial.LastIncome);
                if (idea.Id == "store") {
                    state.Accounts = q.Customers;
                    state.Entitlements = q.Entitlements;
                    state.LastShare = q.Reach;
                    state.LastFeeIncome = q.Fees;
                    state.LastTrafficCost = trial.LastCost;
                    if (!trial.Paused) F02UpdateStore(state, inputs, studio);
                }
            } else trial.Customers *= .93;
            IndustryCommerceModel.RecordEvidence(trial, GameMonth, trial.LastIncome, trial.LastCost, trial.Customers / inputs.MarketSize, funded);
        }
        bool live = state.Trials.TryGetValue("store", out var store) && store.LastOperated == GameMonth;
        state.B01OpenStoreDelivery(GameMonth, live ? deliveryReserve + capacity.Remaining : 0);
        CloseCommerceStoreState(state, live, false);
        firm.DistributionAccounts = state.Accounts;
        firm.DistributionEntitlements = state.Entitlements;
    }

    private void PostEntrantCommerceIncome(AIStudio studio, string activity, double amount)
    {
        if (amount > 0) ReceiveStudioRevenue(studio, (float)amount, StudioCashKind.Royalty, "commerce/" + activity,
            enjoinable: activity is "enterprise" or "cloud");
    }
}
