using System;
using System.Linq;

public partial class GameManager
{
    private sealed record ResearchDecisionRules(int SoftwareBaseManMonths, int SoftwarePrerequisiteManMonths,
        double GenerationValueShare, int JointMonths, double JointCostShare, double JointCashRiskShare,
        double OpenAdoptionCashShare, double OpenIntegrationCostShare, double RivalRouteTimeDiscount, double ResearchMentorBonus);
    private static readonly Lazy<ResearchDecisionRules> ResearchDecisions = new(() =>
        System.Text.Json.JsonSerializer.Deserialize<ResearchDecisionRules>(Godot.FileAccess.GetFileAsString(
            "res://scripts/world_tech/research_decisions.json"), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));

    private static double EstimatedDevelopmentCost(string id)
    {
        if (ThermalData.Equipment.Values.FirstOrDefault(e => e.Tech == id) is {} equipment) return equipment.ResearchCost;
        if (id.StartsWith("os.", StringComparison.Ordinal)) return HardwareEngineeringBalance.Get("osResearchCost");
        if (TechTreeData.AllTech.TryGetValue(id, out var tech) && tech.RequiredManMonths > 0)
            return tech.RequiredManMonths * TechRoadmap.Balance.BudgetUnit;
        var route = TechRoadmap.Route(id) ?? TechRoadmap.Walls.Concat(TechRoadmap.Reviews).SelectMany(w => w.Routes).FirstOrDefault(r => TechRoadmap.DisplayRoute(r.Id) == id);
        if (route != null) return RouteDevelopmentEstimate(route);
        if (TechRoadmap.Walls.Concat(TechRoadmap.Reviews).FirstOrDefault(w => "industry.wall." + w.Id == id) is {} proposal)
            return proposal.Routes.Average(RouteDevelopmentEstimate);
        var rules = ResearchDecisions.Value;
        int prerequisites = WorldTechCatalog.PrerequisitesFor(id)?.Count ?? 0;
        return (rules.SoftwareBaseManMonths + prerequisites * rules.SoftwarePrerequisiteManMonths) * TechRoadmap.Balance.BudgetUnit;
    }

    private static double RouteDevelopmentEstimate(TechRoute route) => route.Cost + route.Months * TechRoadmap.Balance.BudgetUnit;

    private static bool LicenseInForce(WorldTechPaidLicense contract, int month) => contract.Month <= month &&
        (contract.TermMonths is not int term || month - contract.Month < term);

    private bool TechnologyLicenseSlot(string seller, string buyer, string id, bool exclusive) =>
        !Industry.TechnologyLicenses.Any(c => c.TechId == id && LicenseInForce(c, GameMonth) &&
            (c.Buyer == buyer || c.Seller == seller && (exclusive || c.Exclusive))) &&
        !(exclusive && WorldTechnology.ToSave().Evidence.Any(row =>
            !WorldTechnology.IsPublicationWithdrawn(row) &&
            row.TechId == id && row.CompanyId == seller && WorldTechOpenSource.IsPublication(row))) &&
        !WorldTechnology.ToSave().Evidence.Any(row => row.Source == "cross_license" && row.TechId == id &&
            row.Month <= GameMonth && row.LicenseEndMonth > GameMonth &&
            (row.CompanyId == buyer || exclusive && row.SourceCompanyId == seller));

    private double RecordedResearchCost(string techId, string company) => Industry.IndependentResearch?.Projects.Values
        .Where(p => p.TechId == techId && p.CompanyId == company && p.Status == "completed")
        .Sum(p => p.Payments.Where(payment => payment.Resource == "cash").Sum(payment => payment.Charge) +
            (p.PortfolioMonths?.Sum(month => (double)month.Allocation.PortfolioPaid + ResearchNumber(month.Allocation.GrantPaid)) ?? 0)) ?? 0;

    private bool TechnologyPriceIsEstimated(string id, string seller) => RecordedResearchCost(id, seller) <= 0;

    private double MinimumTechnologyPrice(string id, string seller, bool exclusive)
    {
        double cost = RecordedResearchCost(id, seller);
        if (cost <= 0) cost = EstimatedDevelopmentCost(id);
        return Math.Ceiling(cost * TechnologyTrade.Value.DevelopmentCostFloorShare * (exclusive ? TechnologyTrade.Value.ExclusivePremium : 1));
    }

    private double TechnologyBid(AIStudio buyer, string id, int term, bool exclusive)
    {
        string party = TechParty(buyer);
        if (!CanQuoteTechnology(null, buyer) || !TechnologyLicenseSlot(PlayerTechCompany, party, id, exclusive) ||
            !LicensableTechnology(PlayerTechCompany, party).Contains(id)) return 0;
        double opportunity = FundedTechnologyDemand(0).Where(d => d.Buyer == buyer && d.TechId == id)
            .Select(d => d.Opportunity).DefaultIfEmpty(0).Max();
        double settlementBudget = Math.Max(0, Math.Min(CompetitorInvestmentCash(buyer),
            buyer.Money - PopRules.ReservePerWorker * (double)buyer.EmployeeCount));
        double asking = RivalTechnologyPrice(id) * (term / (double)TechnologyTrade.Value.NegotiatedTermMonths[0]) *
            (exclusive ? TechnologyTrade.Value.ExclusivePremium : 1);
        return FrontierPatentPayment(buyer.Money, _res.Money, Math.Min(opportunity, Math.Min(settlementBudget, asking)));
    }

    private bool NegotiateTechnologyLicense(AIStudio other, string id, int month, int term, float price, bool exclusive, bool sell)
    {
        if (settlingTechnologyPurchase || _closingMonth || ModDecisionReadOnly || _gameOver || KernelPhase.HasValue ||
            GameMonth != month || !CanOfferRivalTechnology(other) || !(price > 0 && float.IsFinite(price)) ||
            !TechnologyTrade.Value.NegotiatedTermMonths.Contains(term) || term > int.MaxValue - month) return false;
        var seller = sell ? null : other;
        var buyer = sell ? other : null;
        string from = TechParty(seller), to = TechParty(buyer);
        if (!TechnologyLicenseSlot(from, to, id, exclusive) || !LicensableTechnology(from, to).Contains(id) ||
            !CanPayTechnologyQuote(buyer, seller, price) || price < MinimumTechnologyPrice(id, from, exclusive)) return false;
        if (sell)
        {
            if (price > TechnologyBid(other, id, term, exclusive)) return false;
        }
        else
        {
            double reserve = PopRules.ReservePerWorker * (double)other.EmployeeCount;
            double liquidity = reserve > 0 ? Math.Clamp(other.Money / reserve, 0, 1) : 1;
            double market = RivalTechnologyPrice(id) * (term / (double)TechnologyTrade.Value.NegotiatedTermMonths[0]);
            if (price < Math.Ceiling(market * (1 - (1 - liquidity) * TechnologyTrade.Value.SellerLiquidityDiscount))) return false;
        }
        var undo = IndustryKernelMonthUndo.Begin(this);
        settlingTechnologyPurchase = true;
        try { return SettleTechnologyLicense(new(id, to, from, month, price, term, exclusive), seller, buyer); }
        catch { undo.Restore(); throw; }
        finally { settlingTechnologyPurchase = false; undo.Release(); }
    }
}

public sealed partial class IndustryTechnologyState
{
    internal bool HasNegotiableGeneration(bool frontier)
    {
        int offered = Generation - (frontier ? 0 : 1);
        if (WallsCleared < 2 || offered <= 0) return false;
        bool Title(string id) => Holds(id) && World.ToSave().Evidence.Any(row => row.TechId == id &&
            row.CompanyId == GameManager.PlayerTechCompany && WorldTechOpenSource.HasTitle(row));
        if (offered > 1 && !OpeningImplementation("address") && !Title("wide")) return false;
        if (Generation == 1 && !Title("bank")) return false;
        return TechRoadmap.Walls.Take(Math.Max(1, offered - 1)).All(wall =>
            OpeningImplementation(wall.Id) || Title("industry.wall." + wall.Id));
    }

    internal bool GenerationLicenseSlot(int generation, int buyer, bool exclusive) => License?.Generation != generation &&
        !(GenerationLicenses?.Any(contract => contract.Generation == generation &&
            (contract.BuyerCompanyId == buyer || exclusive || contract.Exclusive)) ?? false);

    internal double GenerationLicensePerformance(bool frontier) => frontier ? EffectivePerformance :
        Math.Min(CeilingFor(Generation - 2) * ComputeFactor(AssemblyRatio), EffectivePerformance / Math.Sqrt(TechRoadmap.Balance.CeilingGrowth));
}

public partial class GameManager
{
    private (double Cost, bool Estimated) GenerationDevelopmentCost(bool frontier)
    {
        var tech = IndustryTech;
        int generation = tech.Generation - (frontier ? 0 : 1);
        double basis = 0;
        bool estimated = false;
        foreach (var wall in TechRoadmap.Walls.Take(Math.Max(1, generation - 1))) {
            var decision = tech.Decisions.FirstOrDefault(d => d.ProposalId == wall.Id);
            var route = decision == null ? null : TechRoadmap.Route(decision.RouteId);
            double paid = RecordedResearchCost("industry.wall." + wall.Id, PlayerTechCompany);
            if (paid > 0 && route != null) basis += paid + tech.PrototypeCost(route);
            else {
                estimated = true;
                basis += route != null ? RouteDevelopmentEstimate(route) : wall.Routes.Average(RouteDevelopmentEstimate);
            }
        }
        return (basis, estimated);
    }

    private double GenerationPriceFloor(bool frontier, int term, bool exclusive) => Math.Max(1,
        Math.Ceiling(GenerationDevelopmentCost(frontier).Cost * TechnologyTrade.Value.DevelopmentCostFloorShare *
            (exclusive ? TechnologyTrade.Value.ExclusivePremium : 1) / term));

    private bool CanPayGenerationLicense(AIStudio buyer, double fee) => double.IsFinite(fee) && fee > 0 &&
        buyer != null && fee <= Math.Min(CompetitorInvestmentCash(buyer), buyer.Money - PopRules.ReservePerWorker * (double)buyer.EmployeeCount) &&
        (double)FrontierPatentPayment(buyer.Money, _res.Money, fee) == fee;

    private (double Bid, double Target) GenerationLicenseBid(IndustryRivalFirm firm, bool frontier, bool exclusive)
    {
        var tech = IndustryTech;
        int generation = tech.Generation - (frontier ? 0 : 1);
        int company = CompetitorCompanyId(firm.Name);
        if (company <= 0 || !IndependentRival(firm) || RivalStudio(firm.Name) is not {} buyer || !CanOfferRivalTechnology(buyer) ||
            !tech.GenerationLicenseSlot(generation, company, exclusive)) return default;
        double? current = Industry.MarketDeviceSales.FindLast(s => s.CompanyId == company && s.ModelQuarter == firm.ModelQuarter &&
            s.Month <= GameMonth && s.Units > 0)?.Performance;
        double? market = ObservedRivalMarketPerformance(GameMonth);
        double scale = current is > 0 && market is > 0 ? current.Value / market.Value : 1;
        double target = tech.GenerationLicensePerformance(frontier) * scale;
        double sdk = tech.SdkEase * (frontier ? 1 : .75);
        if (target <= firm.Performance && sdk <= firm.Sdk) return default;
        double available = Math.Min(CompetitorInvestmentCash(buyer), buyer.Money - PopRules.ReservePerWorker * (double)buyer.EmployeeCount);
        double marketRoyalty = IndustryTechnologyState.Royalty(generation, frontier) * (exclusive ? TechnologyTrade.Value.ExclusivePremium : 1);
        double performanceGain = Math.Max(0, target / Math.Max(1, firm.Performance) - 1);
        double sdkGain = Math.Max(0, sdk - firm.Sdk);
        double value = Math.Max(marketRoyalty, Math.Max(0, buyer.LastQuarterRevenue) / 3d *
            ResearchDecisions.Value.GenerationValueShare * (performanceGain + sdkGain));
        double bid = FrontierPatentPayment(buyer.Money, _res.Money, Math.Max(0, Math.Min(value, available)));
        return (bid, target);
    }

    private bool SignGenerationLicense(IndustryRivalFirm buyer, bool frontier, bool exclusive, int term, double fee, int month)
    {
        var tech = IndustryTech;
        if (_closingMonth || _gameOver || ModDecisionReadOnly || month != GameMonth || !tech.HasNegotiableGeneration(frontier) ||
            !TechnologyTrade.Value.NegotiatedTermMonths.Contains(term) || fee < GenerationPriceFloor(frontier, term, exclusive)) return false;
        var offer = GenerationLicenseBid(buyer, frontier, exclusive);
        if (fee > offer.Bid || !CanPayGenerationLicense(RivalStudio(buyer.Name), fee)) return false;
        int generation = tech.Generation - (frontier ? 0 : 1);
        var contract = new IndustryTechContract(generation, frontier, month, tech.GenerationLicensePerformance(frontier),
            buyer.Name, offer.Target, tech.SdkEase * (frontier ? 1 : .75))
        { BuyerCompanyId = CompetitorCompanyId(buyer.Name), TermMonths = term, MonthlyFee = fee, Exclusive = exclusive };
        (tech.GenerationLicenses ??= new()).Add(contract);
        tech.LastLicensedGeneration = Math.Max(tech.LastLicensedGeneration, generation);
        return true;
    }
}
