using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record CompetitorPackagingOrder(int CompanyId, int SignedMonth, int Duration, double Cost);
public sealed record CompetitorSpecialistLicenseOrder(int SellerId, int BuyerId, int SignedMonth, EmpireKind Department,
    double Knowledge, float Fee, string TechId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool AtMarketPrice = false);

public sealed partial class IndustryCompetitorPopulation
{
    public List<CompetitorPackagingOrder> PackagingOrders { get; set; } = new();
    public List<CompetitorSpecialistLicenseOrder> LicenseOrders { get; set; } = new();
}

public partial class GameManager
{
    private readonly record struct LicenseSeller(int Id, float Cash, EmpireKind Department, double Knowledge);
    private readonly record struct LicenseBuyer(int Id, float Cash, double WorkingCapitalReserve, int Orders, double Margin, double Sdk);

    private void PlanCompetitorPopulationInvestments()
    {
        List<LicenseBuyer> buyers = null;
        int month = GameMonth;
        double reservePerWorker = PopRules.ReservePerWorker;
        foreach (var company in Population.Active) {
            if (company.Id == 0 || company.Id % 3 != GameMonth % 3 || company.Founded >= GameMonth ||
                company.InRestructuring || RivalStudio(company.Name) is not {} studio || ControlsCorporateStudio(studio)) continue;
            if (company.Divisions.Exists(unit => unit.Kind == EmpireKind.AdvancedPackaging) &&
                FindRivalFirm(company.Name) is {} maker &&
                ReadCompetitorPackagingOrder(company, maker, studio) is {} packaging)
                Population.PackagingOrders.Add(packaging);
            if (ReadCompetitorLicenseDepartment(company) is not {} department) continue;
            var seller = new LicenseSeller(company.Id, studio.Money, department.Kind, department.Knowledge);
            buyers ??= ReadCompetitorLicenseBuyers(reservePerWorker);
            foreach (var buyer in buyers) {
                if (buyer.Id == seller.Id || seller.Knowledge <= buyer.Sdk) continue;
                double value = buyer.Orders * buyer.Margin * (seller.Knowledge - buyer.Sdk);
                var client = RivalStudio(PopulationById(buyer.Id).Name);
                var implementation = SpecialistTechnologyQuotes(studio, client, department.Kind)
                    .FirstOrDefault(q => q.Price <= value && CanPayTechnologyQuote(client, studio, q.Price));
                float fee = implementation?.Price ?? FrontierPatentPayment(buyer.Cash, seller.Cash,
                    Math.Min(value, buyer.Cash - buyer.WorkingCapitalReserve));
                if (fee <= 0) continue;
                Population.LicenseOrders.Add(new(seller.Id, buyer.Id, month, department.Kind, department.Knowledge,
                    fee, implementation?.TechId, AtMarketPrice: implementation != null));
                break;
            }
        }
    }

    private CompetitorPackagingOrder ReadCompetitorPackagingOrder(CompetitorLegalCompany company, IndustryRivalFirm firm, AIStudio studio)
    {
        if (!EcoCanResearch(studio) || company.Divisions.Find(unit => unit.Kind == EmpireKind.AdvancedPackaging) is not { Staff: > 0, PackageStudy: null } ||
            !CompetitorOperatesDepartment(company.Id, EmpireKind.AdvancedPackaging) || RivalEquipmentTier(firm.Name) < 2 ||
            TechRoadmap.Route("stack") is not {} route || CompetitorConfig.Value.Wallet(studio.Money, studio.EmployeeCount) < route.Cost)
            return null;
        return new(company.Id, GameMonth, route.Months, route.Cost);
    }

    private EmpireDivision ReadCompetitorLicenseDepartment(CompetitorLegalCompany company)
    {
        if (company.Divisions.Count == 0) return null;
        bool patentHouse = BoardFor(company.Id)?.Species == CompetitorSpecies.PURE_IP_NPE;
        if (!patentHouse) return company.Divisions.Where(d => d.Staff > 0 && d.Knowledge > 0 &&
            TechnologyTrade.Value.SpecialistDomains.ContainsKey(d.Kind) && CompetitorOperatesDepartment(company.Id,d.Kind))
            .OrderByDescending(d => d.Knowledge).ThenBy(d => d.Kind).FirstOrDefault();
        if (!CompetitorOperatesDepartment(company.Id, EmpireKind.Legal)) return null;
        var source = company.Divisions.Find(unit => unit.Kind == EmpireKind.ArchitectureLab)
            ?? company.Divisions.Find(unit => unit.Kind == EmpireKind.Legal);
        return source is { Staff: > 0 } ? source : null;
    }

    private List<LicenseBuyer> ReadCompetitorLicenseBuyers(double reservePerWorker)
    {
        var buyers = new List<LicenseBuyer>();
        foreach (var firm in MarketRivals.Firms) {
            if (firm.LastOrders <= 0 || firm.RetailMargin <= 0 || !PopulationDeviceMaker(firm) ||
                PopulationCompany(firm.Name) is not { Id: > 0, InRestructuring: false } company ||
                company.Founded >= GameMonth || RivalStudio(firm.Name) is not {} studio || ControlsCorporateStudio(studio)) continue;
            buyers.Add(new(company.Id, studio.Money, reservePerWorker * studio.EmployeeCount,
                firm.LastOrders, firm.RetailMargin / firm.LastOrders, firm.Sdk));
        }
        buyers.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        return buyers;
    }

    private void ApplyCompetitorPopulationInvestments()
    {
        foreach (var order in Population.PackagingOrders) {
            if (order.SignedMonth != GameMonth - 1 || PopulationById(order.CompanyId) is not { InRestructuring: false } company ||
                !CanExecuteDiplomacyOrder(company.Id) || RivalEquipmentTier(company.Name) < 2 ||
                company.Divisions.Find(unit => unit.Kind == EmpireKind.AdvancedPackaging) is not { Staff: > 0, PackageStudy: null } department ||
                !CompetitorOperatesDepartment(company.Id, EmpireKind.AdvancedPackaging)) continue;
            var studio = RivalStudio(company.Name);
            if (CompetitorConfig.Value.Wallet(studio.Money, studio.EmployeeCount) < order.Cost) continue;
            float before = studio.Money;
            if (PayFactory(studio, order.Cost))
                department.PackageStudy = new(GameMonth, GameMonth + order.Duration, before - studio.Money, 0, 0, 0);
        }
        foreach (var order in Population.LicenseOrders) {
            if (order.SignedMonth != GameMonth - 1 || !CanExecuteDiplomacyOrder(order.SellerId) || !CanExecuteDiplomacyOrder(order.BuyerId) ||
                PopulationById(order.SellerId) is not { InRestructuring: false } seller ||
                PopulationById(order.BuyerId) is not { InRestructuring: false } buyer ||
                ReadCompetitorLicenseDepartment(seller) is not {} department || department.Kind != order.Department ||
                MarketRivals.Firms.Find(firm => firm.Name == buyer.Name) is not {} target ||
                !PopulationDeviceMaker(target) || target.Sdk >= order.Knowledge) continue;
            var licensee = RivalStudio(buyer.Name);
            var licensor = RivalStudio(seller.Name);
            if (!CanDeliverSpecialistTechnology(seller.Name, buyer.Name, department.Kind, order.TechId)) continue;
            if (order.AtMarketPrice) {
                var quote = new RivalTechnologyQuote(TechParty(licensor), order.TechId, GameMonth, order.Fee, TechParty(licensee));
                if (!SettleTechnologyQuote(quote, licensor, licensee)) continue;
            } else {
                // General SDK know-how and implementation orders signed in earlier saves retain their terms.
                double available = licensee.Money - PopRules.ReservePerWorker * (double)licensee.EmployeeCount;
                if (order.Fee > available || FrontierPatentPayment(licensee.Money, licensor.Money, order.Fee) != order.Fee) continue;
                licensee.PostCash(-order.Fee, StudioCashKind.Contract, seller.Name);
                ReceiveStudioRevenue(licensor, order.Fee, StudioCashKind.Contract, buyer.Name);
                RecordSpecialistTechnology(seller.Name, buyer.Name, order.TechId, order.Fee);
            }
            target.Sdk = order.Knowledge;
            department.Success++;
            seller.UnclosedLicenseRevenue += order.Fee;
        }
        Population.PackagingOrders.Clear();
        Population.LicenseOrders.Clear();
        ApplyIndustryGroupInvestments();
    }

    private static void ValidateCompetitorPopulationInvestments(IndustryCampaignData data, int month)
    {
        var population = data.Population;
        bool Registered(int id) => id > 0 && id <= data.CompanyRegister.Companies.Count;
        if (population.PackagingOrders == null || population.PackagingOrders.Any(order => order == null ||
            !Registered(order.CompanyId) || order.SignedMonth != month || order.CompanyId % 3 != month % 3 ||
            order.Duration <= 0 || !double.IsFinite(order.Cost) || order.Cost <= 0) ||
            population.PackagingOrders.Select(order => order.CompanyId).Distinct().Count() != population.PackagingOrders.Count ||
            population.LicenseOrders == null || population.LicenseOrders.Any(order => order == null || !Registered(order.SellerId) ||
            !Registered(order.BuyerId) || order.BuyerId == order.SellerId || order.SignedMonth != month ||
            order.SellerId % 3 != month % 3 || order.AtMarketPrice && order.TechId == null || order.TechId != null && string.IsNullOrWhiteSpace(order.TechId) || !Enum.IsDefined(order.Department) || !double.IsFinite(order.Knowledge) ||
            order.Knowledge is <= 0 or > 1 || !float.IsFinite(order.Fee) || order.Fee <= 0) ||
            population.LicenseOrders.Select(order => order.SellerId).Distinct().Count() != population.LicenseOrders.Count)
            throw new JsonException("Invalid queued packaging or specialist license orders");
    }
}
