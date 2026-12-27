using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed partial class IndustryRivalFirm
{
    public CompetitorManufacturingBook Manufacturing { get; set; }
}

public sealed record CompetitorFactoryOrder(int Month, int Model, int Units, int Lead, int Reserve, double ContractUnit, double ClearancePrice);
public sealed record CompetitorFactoryPlan(int CompanyId, string Company, int SignedMonth, bool ObservedSales,
    double Ewma, double UnfilledEwma, double Boom, CompetitorFactoryOrder Order);

public partial class IndustryCampaignData
{
    public List<CompetitorFactoryPlan> FactoryPlans { get; set; } = new();
}

public sealed record CompetitorClearanceOffer(int Month, int Model, double Price);
public sealed record CompetitorFabContract(int Model, int Start, int End, int Monthly, double Unit, double DepositRate, double UnusedRate)
{
    public string Foundry { get; init; }
    public int Process { get; init; }
    public int Lead { get; init; }
    public string Origin { get; init; }
    public FixF21ForeignAmount ForeignUnit { get; init; }
}
public sealed record CompetitorMaskProject(IndustryHardwareProduct Product, double Performance, double Nre, bool Funded);

public sealed class CompetitorManufacturingBook : IJsonOnDeserialized
{
    public IndustryWarehouseBook Warehouse { get; set; } = new();
    public List<IndustryHardwareProduct> Models { get; set; } = new();
    public IndustryDistributionState Dealers { get; set; } = new();
    public Dictionary<int,double> WaferStarts { get; set; } = new();
    public CompetitorFactoryOrder Order { get; set; }
    public CompetitorClearanceOffer Clearance { get; set; }
    public CompetitorFabContract Contract { get; set; }
    public CompetitorMaskProject Mask { get; set; }
    public int PlanMonth { get; set; } = -1;
    public int ProductionMonth { get; set; } = -1;
    public int MarketMonth { get; set; } = -1;
    public int? QuarterCloseMonth { get; set; }
    public List<CompetitorRetailMonth> RecentRetail { get; set; } = new();
    public int BilledThrough { get; set; } = -1;
    public int Quarter { get; set; } = -1;
    public Dictionary<string,int> RegionalSales { get; set; } = new(StringComparer.Ordinal);
    public int RetailOrders { get; set; }
    public int CutOrders { get; set; }
    public Dictionary<string,int> CutSalesByRegion { get; set; } = new(StringComparer.Ordinal);
    internal int FlagshipSales => Sales - CutSalesByRegion.Values.Sum();
    internal int FlagshipOrders => RetailOrders - CutOrders;
    public double QuarterCash { get; set; }
    public double ClosedCash { get; set; }
    public int Sales { get; set; }
    public int Built { get; set; }
    public double FabUtilization { get; set; } = 1;
    public bool ObservedSales { get; set; }
    public double UnfilledEwma { get; set; }
    public double Ewma { get; set; }
    public double Boom { get; set; }
    public double PenaltyDue { get; set; }
    public double PenaltyPaid { get; set; }
    public double WriteDown { get; set; }
    internal long OnHand => Models.Sum(p => (long)p.Inventory + p.BinBook.Stock) + Dealers.Shelves.Sum(l => (long)l.Units);
    internal long Pipeline => Models.Sum(p => p.InTransit.Sum(l => (long)l.Units) + p.BinBook.Pending.Sum(l => (long)l.Units));

    public void OnDeserialized()
    {
        static bool Amount(double x) => x >= 0 && double.IsFinite(x);
        static bool MarketRegion(string key) => Enum.TryParse(key, out WorldEconomy.Area area) && Enum.IsDefined(area) && area.ToString() == key;
        if (RegionalSales == null || RegionalSales.Any(r => !MarketRegion(r.Key) || r.Value < 0) || Models == null || Dealers == null || WaferStarts == null || Models.Any(p => p == null || p.Id < 1 || p.Blueprint == null || p.BinBook == null || p.Inventory < 0 ||
            !Amount(p.InventoryValue) || !FixF21HardwareOrigin.ValidStock(p) || p.InTransit == null || p.InTransit.Any(l => l == null || l.Units <= 0 || !Amount(l.Cost) || !l.ValidFoundryPurchase(ProductionMonth))) ||
            Models.Select(p => p.Id).Distinct().Count() != Models.Count || Dealers.Shelves.Any(l => !Models.Any(p => p.Id == l.Device)) ||
            WaferStarts.Any(v => v.Key is < 1 or > 8 || !Amount(v.Value)) || !Amount(Ewma) || !Amount(UnfilledEwma) || !Amount(Boom) || !Amount(PenaltyDue) || !Amount(PenaltyPaid) || !Amount(WriteDown) ||
            RecentRetail == null || RecentRetail.Count > 3 || RecentRetail.Any(r => r == null || r.Month < 0 || r.Month > MarketMonth ||
                r.Products == null || r.Regions == null || r.CutRegions == null || r.Products.Any(p => p == null || p.Model < 1 ||
                    p.Units < 0 || p.Orders < p.Units || p.CutUnits < 0 || p.CutUnits > p.Units || p.CutOrders < p.CutUnits || p.CutOrders > p.Orders || !Amount(p.Gross) || !Amount(p.Basis)) ||
                r.Regions.Any(v => v.Value < 0 || !MarketRegion(v.Key)) || r.CutRegions.Any(v => v.Value < 0 || v.Value > r.Regions.GetValueOrDefault(v.Key))) ||
            RecentRetail.Count > 0 && (RecentRetail[^1].Month != MarketMonth || !RecentRetail.Select(r => r.Month).SequenceEqual(RecentRetail.Select(r => r.Month).Order())) ||
            QuarterCloseMonth is int closed && (closed < 0 || closed > MarketMonth || closed / 3 != Quarter) ||
            RecentRetail.Select(r => r.Month).Distinct().Count() != RecentRetail.Count || !Amount(FabUtilization) || FabUtilization > 1 || CutOrders < 0 || CutOrders > RetailOrders || CutSalesByRegion == null ||
            CutSalesByRegion.Any(r => r.Value < 0 || r.Value > RegionalSales.GetValueOrDefault(r.Key) || !MarketRegion(r.Key)) ||
            CutSalesByRegion.Values.Sum(v => (long)v) > Math.Min(CutOrders, Sales) || RetailOrders < 0 || Sales < 0 || Built < 0 || !double.IsFinite(QuarterCash) || !double.IsFinite(ClosedCash) ||
            Order is {} o && (o.Month != PlanMonth || o.Model < 1 || o.Units < 0 || o.Lead < 1 || o.Reserve < 0 || !Amount(o.ContractUnit) || !Amount(o.ClearancePrice)) ||
            Clearance is {} offer && (offer.Month != ProductionMonth || offer.Model < 1 || !(offer.Price > 0) || !Amount(offer.Price)) ||
            Contract is {} c && (c.Model < 1 || c.Monthly <= 0 || c.End <= c.Start || !(c.Unit > 0) || !(0 <= c.DepositRate && c.DepositRate < c.UnusedRate && c.UnusedRate <= 1)) ||
            Mask is {} mask && (mask.Product?.Blueprint == null || !(mask.Nre > 0) || !(mask.Performance > 0) || !Amount(mask.Product.RespinDue)))
            throw new JsonException("Invalid competitor manufacturing book");
    }
}

internal sealed record CompetitorManufacturingRules(double EwmaWeight, double Optimism, double ForecastNoise,
    double DealerCoverMonths, int DealerTermMonths, double ClearanceCoverMonths, double ClearanceFactor, double ClearanceFloorShare, double ContractBoomThreshold)
{
    internal static CompetitorManufacturingRules Read(JsonElement section)
    {
        var r = section.Deserialize<CompetitorManufacturingRules>();
        if (r is not { EwmaWeight: > 0 and <= 1, Optimism: >= 0, ForecastNoise: >= 0 and < 1,
            DealerCoverMonths: >= 1, DealerTermMonths: >= 2 and <= 4, ClearanceCoverMonths: > 0,
            ClearanceFactor: > 0 and < 1, ClearanceFloorShare: > 0 and <= 1, ContractBoomThreshold: > 0 }) throw new JsonException("Invalid manufacturing rules");
        return r;
    }
}

public partial class GameManager
{
    private static readonly Lazy<CompetitorManufacturingRules> FactoryRules = new(() => CompetitorManufacturingRules.Read(IndustryCompetitorSpec.Section("manufacturing")));
    private IEnumerable<IndustryRivalFirm> ManufacturingFirms() => MarketRivals.Firms.Where(PopulationDeviceMaker).OrderBy(f => CompetitorCompanyId(f.Name));
    private CompetitorManufacturingBook FactoryBook(IndustryRivalFirm f) => f.Manufacturing ??= new() {
        ObservedSales = f.ShippedModels.Count > 0 && f.LastOrders > 0, Ewma = f.ShippedModels.Count > 0 ? f.LastOrders / 3d : 0
    };
    private IndustryHardwareProduct FactoryModel(IndustryRivalFirm f)
    {
        var book = FactoryBook(f);
        DiscardUnqualifiedRivalStock(f, book);
        if (f.AcquiredPlayerHardware) return AcquiredFactoryModel(f);
        int id = f.ModelQuarter + 1;
        if (book.Models.Find(p => p.Id == id) is {} saved) {
            HardwareDevelopment.RestoreChipBoards([saved.Blueprint, f.ModelBlueprints.GetValueOrDefault(f.ModelQuarter)]);
            return saved;
        }
        var p = new IndustryHardwareProduct { Id = id, Name = f.Name };
        var design = QualifyRivalModel(f);
#if DEBUG
        if (ObservingDmHardwareSupply) DmHardwareSupplyRowFor(f, id).Design = design == null
            ? "qualification_returned_no_design" : "design_qualified";
#endif
        // Retail still closes orders and settles older stock while this generation waits for a buildable design.
        if (design == null) return p;
        design = SelectRivalChipSource(f, design);
        f.ModelBlueprints[f.ModelQuarter] = design;
        p.Blueprint = design with { Price = f.Price };
        if (f.ShippedModels.GetValueOrDefault(f.ModelQuarter)?.TotalShipped is not > 0)
            p.TechRestorationGrade = BoardRestorationGrade(RivalTechCompany(f.Name), p.Blueprint);
        if (f.ShippedModels.GetValueOrDefault(f.ModelQuarter)?.TotalShipped is not > 0) GuardRivalLaunchPrice(f, p);
        book.Models.Add(p);
        return p;
    }

    private void DiscardUnqualifiedRivalStock(IndustryRivalFirm firm, CompetitorManufacturingBook book)
    {
        if (firm.AcquiredPlayerHardware) return;
        book.Models.RemoveAll(p => {
            if (firm.ShippedModels.ContainsKey(p.Id - 1) || !IndustryHardwareDesign.IsGeneralPurpose(p.Blueprint.Form)) return false;
            if (RivalGeneralPurposeDesignFits(firm, p.Blueprint)) {
                firm.ModelBlueprints[p.Id - 1] = p.Blueprint;
                return false;
            }
            // An old save can contain paid stock for a design that cannot be sold. Keep the original cash obligations.
            book.WriteDown += p.InventoryValue + p.InTransit.Sum(l => l.Cost) + p.BinBook.TotalInventoryValue;
            book.Dealers.Shelves.RemoveAll(l => l.Device == p.Id);
            if (book.Order?.Model == p.Id) book.Order = null;
            if (book.Clearance?.Model == p.Id) book.Clearance = null;
            return true;
        });
    }

    private void CloseRivalFactoryInventory()
    {
        foreach (var firm in ManufacturingFirms()) {
            if (firm.Manufacturing is not {} s || s.PlanMonth >= GameMonth) continue;
            // Match the player stock book: age only factory inventory still held after retail.
            foreach (var sku in s.Models) {
                var age = new IndustryHardwareSale();
                IndustryHardwareFactory.AgeStock(sku, age);
                s.WriteDown += age.WriteDown;
            }
        }
    }

    private readonly record struct FactoryClose(int CompanyId, string Name, int Month, int Model, int Lead,
        bool Observed, bool Recent, bool SoldThisMonth, int Sales, int Orders, double DemandAverage, double UnfilledAverage,
        long Stock, long Pipeline, long CurrentModelStock, double Price, double CataloguePrice, double ShelfPrice,
        double Noise, double Risk, double Boom, bool CanContract, double ContractUnit, int SalesMonths, bool DmDesktop = false);

    internal void TickCompetitorManufacturing()
    {
        var rules = FactoryRules.Value;
        double macro = EmpireRules.Value.Regions.Average(r => EconomyDemand(r.Id));
        double boom = Math.Max(0, macro - 1);
        int embargoDelay = FoundryEmbargoDelay;
        foreach (var firm in ManufacturingFirms()) {
            if (firm.Manufacturing is not {} book || GameMonth <= book.PlanMonth || !firm.AcquiredPlayerHardware && !IndustryDecisionRosterIncludes(firm.Name)) {
#if DEBUG
                if (TracedAnnualFactory(firm) is { } skipped)
                    TraceAnnualFactory(skipped, firm.ModelQuarter + 1, "decision", new { firstReject = firm.Manufacturing == null
                        ? "no_manufacturing_book" : GameMonth <= firm.Manufacturing.PlanMonth ? "already_planned" : "outside_decision_roster" });
#endif
                continue;
            }
            var model = firm.AcquiredPlayerHardware ? AcquiredFactoryModel(firm) : book.Models.Find(product => product.Id == firm.ModelQuarter + 1);
            int id = CompetitorCompanyId(firm.Name);
            var close = ReadCompetitorFactoryClose(firm, book, model, id, boom, embargoDelay, rules);
            var plan = PlanCompetitorFactory(close, rules);
            if (model != null && RivalStudio(firm.Name) is { } studio) {
                plan = PlanDmFirmCapacity(firm, studio, model, close, plan);
            }
#if DEBUG
            if (ObservingDmHardwareSupply) DmHardwareSupplyRowFor(firm, model?.Id ?? firm.ModelQuarter + 1).NextPlan =
                new { close.Observed, close.Recent, close.Orders, close.Sales, close.Stock, close.Pipeline, plan.Order };
            if (TracedAnnualFactory(firm) is { } annualId) TraceAnnualFactoryPlan(annualId, firm, model, close, plan);
#endif
            QueueFactoryPlan(plan, book);
        }
    }

    private FactoryClose ReadCompetitorFactoryClose(IndustryRivalFirm firm, CompetitorManufacturingBook book,
        IndustryHardwareProduct model, int id, double boom, int embargoDelay, CompetitorManufacturingRules rules)
    {
        int month = GameMonth;
        long stock = 0, pipeline = 0, currentStock = model?.Inventory ?? 0;
        if (model != null) {
            // Match the unconditional retail shelf gates for older models. Stock that cannot
            // be listed is still an asset, but it cannot substitute for this replenishment order.
            var substitutes = new HashSet<int>();
            foreach (var row in book.Models) {
                if (row.Id != model.Id && (row.LaunchMonth > month || row.RespinDue > 0 || row.F13Service.Incident != null)) continue;
                substitutes.Add(row.Id);
                stock += row.Inventory;
                foreach (var lot in row.InTransit) pipeline += lot.Units;
            }
            foreach (var lot in book.Dealers.Shelves) {
                if (!substitutes.Contains(lot.Device)) continue;
                stock += lot.Units;
                if (lot.Device == model.Id) currentStock += lot.Units;
            }
        }
        bool ownFab = model != null && (model.Blueprint.ChipId != null || OwnRivalFab(firm));
        int lead = model == null ? 0 : ownFab ? IndustryHardwareFactory.OwnLead : IndustryHardwareFactory.FoundryLead(model.Blueprint.Bid, embargoDelay + (RivalOpeningSupply(firm)?.ExtraChipMonths ?? 0));
        bool canContract = model != null && month % 3 == id % 3 && boom >= rules.ContractBoomThreshold &&
            book.Contract == null && book.PenaltyDue == 0 && !ownFab;
        var retail = book.RecentRetail.LastOrDefault();
        var close = new FactoryClose(id, firm.Name, month, model?.Id ?? 0, lead,
            book.ObservedSales, book.MarketMonth >= 0 && month - book.MarketMonth is >= 0 and < 3,
            book.MarketMonth == month, retail?.Products.Sum(p => p.Units - p.CutUnits) ?? book.FlagshipSales,
            retail?.Products.Sum(p => p.Orders - p.CutOrders) ?? book.FlagshipOrders, book.Ewma, book.UnfilledEwma,
            stock, pipeline, currentStock, firm.Price, model?.Blueprint.Price ?? 0,
            model == null ? 0 : CurrentCompetitorShelfPrice(firm),
            model == null ? 0 : rules.ForecastNoise * (2 * RivalDraw(MarketRivals.Seed, month, "forecast/" + id, 10001) / 10000d - 1),
            model == null ? 0 : BoardFor(id)?.Dna[0] ?? .5, boom, canContract,
            canContract ? RivalBoardQuote(firm, model.Blueprint, model).FoundryInvoice : 0, retail == null ? 3 : 1);
        return TryReadDmDesktopFactoryClose(firm, model, close, out var desktop) ? desktop : close;
    }

    private static CompetitorFactoryPlan PlanCompetitorFactory(in FactoryClose close, CompetitorManufacturingRules rules)
    {
        bool observed = close.Observed;
        double demandAverage = close.DemandAverage;
        double unfilledAverage = close.UnfilledAverage;
        if (close.SoldThisMonth) {
            if (observed || close.Sales > 0) {
                demandAverage = observed ? demandAverage + rules.EwmaWeight * (close.Sales / (double)close.SalesMonths - demandAverage) : close.Sales / (double)close.SalesMonths;
                observed = true;
            }
            double unfilled = Math.Max(0, close.Orders - close.Sales) / (double)close.SalesMonths;
            unfilledAverage += rules.EwmaWeight * (unfilled - unfilledAverage);
        }
        if (close.Model == 0)
            return new(close.CompanyId, close.Name, close.Month, observed, demandAverage, unfilledAverage, close.Boom, null);
        // A stockout censors sales. Estimate unfilled demand at the observed monthly rate.
        double missing = close.Recent ? Math.Clamp(close.Orders / (double)close.SalesMonths - demandAverage, 0, unfilledAverage) : 0;
        double demand = demandAverage + (close.Orders > close.Sales ? missing : 0);
        double target = close.DmDesktop ? close.Orders :
            observed ? demand * (1 + rules.Optimism * (0.5 + close.Risk) * close.Boom + close.Noise) * close.Lead :
            close.Recent ? close.Orders : 0;
        int units = (int)Math.Clamp(Math.Ceiling(target - close.Stock - close.Pipeline), 0, int.MaxValue);
        int reserve = close.CanContract && observed ? Math.Min(units, (int)Math.Min(int.MaxValue,
            Math.Max(HardwareEngineeringBalance.Int("contractUnits"), Math.Ceiling(target / close.Lead)))) : 0;
        double cut = observed && close.CurrentModelStock > Math.Max(close.Orders, rules.ClearanceCoverMonths * Math.Max(1, demand))
            ? Math.Min(close.Price, Math.Max(close.CataloguePrice * rules.ClearanceFloorShare, close.ShelfPrice * rules.ClearanceFactor)) : 0;
        var order = new CompetitorFactoryOrder(close.Month, close.Model, units, close.Lead, reserve,
            reserve > 0 ? close.ContractUnit : 0, cut);
        return new(close.CompanyId, close.Name, close.Month, observed, demandAverage, unfilledAverage, close.Boom, order);
    }

    private void QueueFactoryPlan(CompetitorFactoryPlan plan, CompetitorManufacturingBook book)
    {
        if (KernelPhase == null) CommitFactoryPlan(plan, book);
        else Industry.FactoryPlans.Add(plan);
    }

    private static void CommitFactoryPlan(CompetitorFactoryPlan plan, CompetitorManufacturingBook book)
    {
        book.PlanMonth = plan.SignedMonth;
        book.ObservedSales = plan.ObservedSales;
        book.Ewma = plan.Ewma;
        book.UnfilledEwma = plan.UnfilledEwma;
        book.Boom = plan.Boom;
        book.Order = plan.Order;
    }

    private void ApplyCompetitorFactoryPlans()
    {
        var plans = Industry.FactoryPlans;
        if (plans.Count == 0 || plans[0].SignedMonth >= GameMonth) return;
        if (plans[0].SignedMonth == GameMonth - 1) {
            var firms = MarketRivals.Firms.ToDictionary(f => f.Name, StringComparer.Ordinal);
            foreach (var plan in plans)
                if (firms.TryGetValue(plan.Company, out var firm) && firm.Manufacturing is {} book &&
                    CompetitorCompanyId(plan.Company) == plan.CompanyId && book.PlanMonth < plan.SignedMonth)
                    CommitFactoryPlan(plan, book);
        }
        plans.Clear();
    }

    private static void ValidateCompetitorFactoryPlans(IndustryCampaignData state)
    {
        static bool Amount(double value) => value >= 0 && double.IsFinite(value);
        var plans = state.FactoryPlans;
        if (plans == null || plans.Any(p => p == null || p.CompanyId <= 0 || string.IsNullOrEmpty(p.Company) ||
            p.SignedMonth != state.LastMonth || !Amount(p.Ewma) || !Amount(p.UnfilledEwma) || !Amount(p.Boom) ||
            p.Order is {} o && (o.Month != p.SignedMonth || o.Model <= 0 || o.Units < 0 || o.Lead <= 0 ||
                o.Reserve < 0 || !Amount(o.ContractUnit) || !Amount(o.ClearancePrice))) ||
            plans.Select(p => p.CompanyId).Distinct().Count() != plans.Count)
            throw new JsonException("Invalid queued competitor factory plans");
    }

    private bool OwnRivalFab(IndustryRivalFirm f)
    {
        var company = PopulationCompany(f.Name);
        return company == null ? f.DivestedLines.Count > 0 : CompetitorOperatesDepartment(company.Id, EmpireKind.Fab);
    }
    private static bool PayFactory(AIStudio studio, double amount)
    {
        if (!(amount > 0 && amount <= studio.Money)) return false;
        float closing = (float)(studio.Money - amount);
        if (closing == studio.Money) return false;
        studio.PostCash(-amount,StudioCashKind.Expense,"factory-invoice");
        return true;
    }

#if DEBUG
    private static void TraceRivalFactory(int month, int company, string name, int? sku, string phase, object data) =>
        Godot.GD.Print("RIVAL_FACTORY_TRACE " + JsonSerializer.Serialize(new { month, company, name, sku, phase, data }));

    private static object RivalFactoryTraceLots(IEnumerable<IndustryHardwareLot> lots) => lots.Select(lot => new {
        lot.DueMonth, lot.Units, lot.Cost, lot.Origin, lot.ClearedRegion, lot.OwnLine, lot.FoundryPurchase
    }).ToArray();
#endif

    internal void ProduceCompetitorManufacturing()
    {
#if DEBUG
        BeginDmHardwareSupply();
        bool traceFactories = GameMonth is >= 60 and <= 73 && Environment.GetEnvironmentVariable("DSH_RIVAL_FACTORY_TRACE") == "1";
#endif
        InstallDmFirmAssemblyInvestments();
        OpenRivalLeaseDelivery();
        foreach (var firm in MarketRivals.Firms) {
            if (firm.Manufacturing?.Contract is not { Foundry: null } old) continue;
            var model = firm.Manufacturing.Models.Find(p => p.Id == old.Model);
            if (LegacyRivalFoundry(old, model) is { } supplier)
                firm.Manufacturing.Contract = old with { Foundry = supplier.Id,
                    Process = model == null ? 1 : FoundryProcess(model.Blueprint), Lead = supplier.LeadMonths };
        }
        int productionCompany = 0;
        int? productionTotal = null;
        foreach (var f in MarketRivals.Firms.OrderByDescending(f => f.Manufacturing?.Models
            .Find(p => p.Id == f.ModelQuarter + 1)?.Blueprint.Bid).ThenBy(f => CompetitorCompanyId(f.Name))) {
#if DEBUG
            string annualId = TracedAnnualFactory(f);
#endif
            if (!RivalFactorySettlement(f)) {
#if DEBUG
                if (ObservingDmHardwareSupply) ObserveDmHardwareFactory(f, false, null);
                if (annualId != null) TraceAnnualFactory(annualId, f.ModelQuarter + 1, "startup", new { firstReject = "factory_ineligible" });
#endif
                if (f.DivestedLines.Count > 0 && !CourtFrozen(f.Name) && RivalStudio(f.Name) != null)
                    ObserveRivalLinesWithoutModel(f);
                continue;
            }
            bool buildsDevices = PopulationDeviceMaker(f);
#if DEBUG
            if (ObservingDmHardwareSupply) ObserveDmHardwareFactory(f, true, buildsDevices);
            if (annualId != null && !buildsDevices)
                TraceAnnualFactory(annualId, f.ModelQuarter + 1, "startup", new { firstReject = "not_device_maker" });
#endif
            if (!buildsDevices) {
                ObserveRivalLinesWithoutModel(f);
                if (f.Manufacturing == null) continue;
            }
            var s = FactoryBook(f);
            if (GameMonth <= s.ProductionMonth) continue;
            if (buildsDevices) {
                // Take the count on entry to real production, after the normal firm sort has resolved company IDs.
                productionTotal ??= MonthDetailDue(1, 1) ? MarketRivals.Firms.Count(firm =>
                    GameMonth > (firm.Manufacturing?.ProductionMonth ?? -1) && PopulationDeviceMaker(firm)) : 0;
                if (productionTotal is > 0 && MonthDetailDue(++productionCompany, productionTotal.Value))
                    DrawMonthDetail("month.progress.production", productionCompany, productionTotal.Value);
            }
            s.ProductionMonth = GameMonth;
            s.Clearance = null;
            var studio = RivalStudio(f.Name);
            double opening = studio.Money;
#if DEBUG
            var factoryCash = MarkFactoryCash(studio, s);
            int traceCompany = traceFactories || annualId != null ? Industry.CompanyRegister.Find(IndustryReplay.StudioKey(f.Name)) : 0;
            bool trace = annualId != null || traceCompany is 8 or 125;
            void Log(int? sku, string phase, object data) {
                if (annualId != null) TraceAnnualFactory(annualId, sku, phase, data);
                else TraceRivalFactory(GameMonth, traceCompany, f.Name, sku, phase, data);
            }
            int CashMark() => studio.CashCompany?.CashBook?.Vouchers.Count ?? 0;
            object PaymentsSince(int mark) => studio.CashCompany?.CashBook?.Vouchers.Skip(mark)
                .Select((v, index) => new { voucherIndex = mark + index, v.Month, v.Kind, v.Source, v.Amount, v.ExactAmount }).ToArray();
            if (annualId != null) Log(f.ModelQuarter + 1, "plan", new { buildsDevices, s.PlanMonth, s.Order, cash = studio.Wallet.Available });
            else if (trace) Log(f.ModelQuarter + 1, "plan", new { buildsDevices, s.PlanMonth, s.Order, studio.EmployeeCount,
                cash = studio.Wallet.Available });
#endif
            if (!buildsDevices) {
                // A migrated issuer still owes old invoices. Close existing commitments without opening a device order.
                s.Order = null; s.Mask = null; s.Built = 0; f.LastOrders = 0;
                DiscardUnqualifiedRivalStock(f, s);
                foreach (var sku in s.Models) {
                    ReceiveRivalManufacturingLot(f, sku
#if DEBUG
                        , trace ? traceCompany : 0
#endif
                    );
                    OpenRivalHardwareService(f, studio, sku);
                }
                double receipts = F21CollectDealerInvoices(s.Dealers, studio);
                s.Dealers.LastClose = GameMonth;
                if (receipts > 0) ReceiveStudioRevenue(studio,(float)receipts, StudioCashKind.Hardware, "dealer-invoices");
                CloseFactoryMinimum(s,studio,0);
                PayCourtSuppliers(studio,s);
                s.QuarterCash += studio.Money - opening;
#if DEBUG
                ObserveFactoryCash(factoryCash, f, null, "no-device", studio, s);
#endif
                continue;
            }
            AdvanceCompetitorMask(f, studio);
            var p = FactoryModel(f);
            foreach (var mediaLine in f.DivestedLines.Where(line => line.Tooling != IndustryTooling.Assembly))
                IndustryHardwareFactory.PrepareLine(mediaLine, GameMonth, 1, 1);
            foreach (var sku in s.Models) {
                ReceiveRivalManufacturingLot(f, sku
#if DEBUG
                        , trace ? traceCompany : 0
#endif
                    );
                OpenRivalHardwareService(f, studio, sku);
            }
            var order = s.Order;
            bool hasQualifiedModel = p != null && s.Models.Contains(p) && p.F13Service.Incident == null &&
                (!DmFirmHouseholdDesktop(p.Blueprint) || OpenDmFirmCapacity == null || f.AcquiredPlayerHardware ||
                 p.LaunchMonth <= 0 || WorldTechnology.IsAvailable(DmFirmDesktopFormTech) || CanUseValidatedDmDesktop(f, p.Blueprint));
            if (!hasQualifiedModel || order?.Month != GameMonth - 1 || order.Model != p.Id) order = null;
#if DEBUG
            if (ObservingDmHardwareSupply) ObserveDmHardwareQualification(f, p, hasQualifiedModel, order);
            if (trace) Log(p?.Id, "qualified", new { hasQualifiedModel, acceptedOrder = order,
                retired = p?.Retired, runout = p?.Runout, firstReject = !hasQualifiedModel ? "model_not_qualified" :
                    order == null ? "no_matching_prior_month_order" : order.Units <= 0 ? "no_ordered_units" : null });
#endif
            if (order is { ClearancePrice: > 0 } && (p.Inventory > 0 || s.Dealers.Shelves.Any(l => l.Device == p.Id && l.Units > 0)))
                s.Clearance = new(GameMonth, p.Id, Math.Min(f.Price, order.ClearancePrice));
            ProtectCompetitorShelves(f, studio);
            if (!hasQualifiedModel) {
                foreach (var model in s.Models) model.F13Components.ReceiveContracts(GameMonth);
                ObserveRivalLinesWithoutModel(f);
                s.Built = 0;
                CloseFactoryMinimum(s, studio, 0);
                s.QuarterCash += studio.Money - opening;
#if DEBUG
                ObserveFactoryCash(factoryCash, f, p?.Id, "unqualified", studio, s);
#endif
                continue;
            }
            StockCompetitorDealers(f, p, studio);
            int process = FoundryProcess(p.Blueprint);
            if (s.Contract is { } completed && completed.End <= GameMonth && s.BilledThrough >= completed.End - 1) s.Contract = null;
            if (order is { Reserve: > 0 } && s.Contract == null && s.PenaltyDue == 0) {
                int start = GameMonth + HardwareEngineeringBalance.Int("contractLeadMonths");
                int months = HardwareEngineeringBalance.Int("contractMonths");
                int end = start + months;
                var load = B08FoundryLoads(p, f);
                int lane = B08FoundryLane(p, process);
                var (vendor, availableSlots) = FirstContractSite(p.Blueprint.Bid, lane, start, end, load);
                if (vendor != null) {
                    int reservedUnits = Math.Min(order.Reserve, availableSlots);
                    decimal price = SiliconContractPrice(vendor, lane, (decimal)(order.ContractUnit * vendor.PriceFactor));
                    var contract = new CompetitorFabContract(p.Id, start, end, reservedUnits, (double)price,
                        HardwareEngineeringBalance.Get("contractDeposit"), HardwareEngineeringBalance.Get("unusedCharge")) {
                        Foundry = vendor.Id, Process = process, Lead = vendor.LeadMonths, Origin = vendor.Region,
                        ForeignUnit = F21ForeignUnit(vendor.Region, BankArea(f.Name).ToString(),
                            price, GameMonth)
                    };
#if DEBUG
                    int depositMark = annualId != null ? CashMark() : 0;
#endif
                    if (PayFactory(studio, contract.Monthly * months * contract.Unit * contract.DepositRate)) {
                        s.Contract = contract;
                        s.BilledThrough = start - 1;
#if DEBUG
                        if (annualId != null) Log(p.Id, "capacity-deposit", new { supplier = vendor.Id, start, end, reservedUnits,
                            vouchers = PaymentsSince(depositMark) });
#endif
                    }
                }
            }
            var c = s.Contract;
            var lease = ReadCompetitorFactoryLeaseAllocation(f);
            int capacity = ReadCompetitorProductionCapacity(f, studio, lease.Incoming - lease.Outgoing
#if DEBUG
                , traceCompany: trace ? traceCompany : 0
#endif
            );
#if DEBUG
            int componentMark = trace ? CashMark() : 0;
            decimal componentCash = trace ? studio.Wallet.Available : 0m;
#endif
            string destination = BankArea(f.Name).ToString();
            OpenAssemblySupply(p, order?.Units ?? 0, destination, f);
            foreach (var model in s.Models) model.F13Components.ReceiveContracts(GameMonth);
            bool planComponentKit = HasIndustryCampaign && _closingMonth && Kernel.InFlight == GameMonth;
            if (planComponentKit) TransferRivalKitStock(p, f, capacity);
            else BalanceAssemblySupply(p, destination, f, studio);
            int units = Math.Min(Math.Min(order?.Units ?? 0, capacity), p.F13Components.Available);
#if DEBUG
            if (trace) Log(p.Id, "components", new { planned = order?.Units ?? 0, capacity,
                lease.Incoming, lease.Outgoing, p.F13Components.Memory, p.F13Components.Media, p.F13Components.Available,
                p.F13Components.MemoryContractArrived, p.F13Components.MediaContractArrived, units,
                before = componentCash, after = studio.Wallet.Available, vouchers = PaymentsSince(componentMark),
                firstReject = order is not { Units: > 0 } ? null : capacity <= 0 ? "no_capacity" :
                    p.F13Components.Available <= 0 ? "no_components" : null });
#endif
            var quote = ApplyProductionRamp(RivalBoardQuote(f, p.Blueprint, p), p);
            string owner = RivalTechCompany(f.Name);
            string componentOrder = RivalAssemblyOrder(f, p);
            if (p.Blueprint.ChipId != null) {
                QueueAssemblyComponents(p, componentOrder, owner, order?.Units ?? 0);
                units = Math.Min(units, HardwareDevelopment.AllocatedChips.GetValueOrDefault(componentOrder));
            }
            bool assembly = p.Blueprint.ChipId != null;
            bool ownFab = assembly || OwnRivalFab(f);
            var wafer = ownFab ? quote.Wafer : quote.Foundry;
            if (!assembly && !MaskFits(p.Blueprint)) units = 0;
#if DEBUG
            if (trace) Log(p.Id, "production-limit", new { units, assembly, ownFab, wafer.GoodPerWafer,
                maskFits = assembly ? (bool?)null : MaskFits(p.Blueprint),
                firstReject = units > 0 || order is not { Units: > 0 } ? null :
                    capacity <= 0 || p.F13Components.Available <= 0 ? null : assembly ? "no_allocated_chips" : "mask_unfit",
                allocatedChips = assembly ? (int?)HardwareDevelopment.AllocatedChips.GetValueOrDefault(componentOrder) : null });
#endif
            var contractFoundry = c == null ? null : RegionalFoundries().FirstOrDefault(f => f.Id == c.Foundry);
            int deliverable = !assembly && c != null && c.Model == p.Id && c.Start <= GameMonth && GameMonth < c.End
                ? B08FoundryDeliverable(contractFoundry, B08FoundryLane(p, c.Process), GameMonth, c.Monthly) : 0;
            int delay = FoundryPdkDelay(studio);
#if DEBUG
            int contractMark = trace ? CashMark() : 0;
            int contractLots = trace ? p.InTransit.Count : 0;
            decimal contractCash = trace ? studio.Wallet.Available : 0m;
#endif
            int used = deliverable == 0 ? 0 : BuyRegionalFoundry(p, GameMonth, contractFoundry, Math.Min(units, deliverable),
                (decimal)c.Unit, (decimal)c.DepositRate, c.Lead + delay, quote.Foundry, studio, destination,
                $"contract/{p.Id}/{c.Foundry}/{c.Start}", true, foreign: c.ForeignUnit).Units;
#if DEBUG
            if (trace) Log(p.Id, "contract-purchase", new { supplier = contractFoundry?.Id, deliverable, requested = Math.Min(units, deliverable),
                paidUnits = used, before = contractCash, after = studio.Wallet.Available,
                vouchers = PaymentsSince(contractMark), lots = RivalFactoryTraceLots(p.InTransit.Skip(contractLots)) });
#endif
            if (ownFab) f.LastUnitCost = quote.FabInvoice;
            else if (used > 0) f.LastUnitCost = (double)F21FoundryUnit(c.Origin ?? contractFoundry.Region, (decimal)c.Unit, c.ForeignUnit, GameMonth);

            if (f.LastUnitCost <= 0) f.LastUnitCost = quote.FoundryInvoice;
            int inherited = f.AcquiredPlayerHardware ? FillAcquiredFoundry(f, studio, p, units - used, quote.Foundry) : 0;
            int unfilled = units - used - inherited;
            bool deferredProduction = false;
            Action signComponentKit = FixF13ComponentKitPlan.Once(() => {
                if (planComponentKit) BalanceRivalComponentKit(p, destination, f, studio, capacity, quote);
            });

            void FinishProduction(int additional)
            {
                s.Built = used + inherited + additional;
#if DEBUG
                if (ObservingDmHardwareSupply) {
                    var row = DmHardwareSupplyRowFor(f, p.Id);
                    row.Built = s.Built;
                    row.Run = new { capacity, components = p.F13Components.Available, unitsAfterLimits = units,
                        wafer.GoodPerWafer, used, inherited, additional, s.Built };
                }
                if (trace) Log(p.Id, "production-result", new { used, inherited, additional, s.Built,
                    firstReject = units > 0 && s.Built == 0 ? "no_paid_production_batch" : null });
#endif
                if (s.Built > 0) p.ProductionStartMonth ??= GameMonth;
                p.F13Components.Use(s.Built);
                if (s.Built > 0 && p.FirstSale == null)
                    RecordFundedRivalDateAsset(studio, p.Blueprint.Form == IndustryDevice.Arcade ? "arcade" : "bios",
                        FormattableString.Invariant($"hw/{p.Id}"), p.Name);
                PostEconomy(GameMonth, IndustryReplay.StudioKey(f.Name), "factory",
                    p.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), BankArea(f.Name),
                    new WorldEconomy.Goods(EconomyProduct(p.Blueprint), capacity, s.Built));
                int node = p.Blueprint.Process;
                if (ownFab && !assembly) {
                    int owned = EffectiveRivalAssemblySlots(RivalOwnedAssemblySlots(f, studio), LegacyWaferCapacityFactor);
                    int madeHere = Math.Min(additional, Math.Max(0, owned - lease.Outgoing));
                    s.FabUtilization = (madeHere + (double)lease.Outgoing) / Math.Max(1, owned);
                    if (FindRivalFabRegion(f.Name) is {} region)
                        PostFabActivity(IndustryReplay.StudioKey(f.Name), "owned-lines", region,
                            owned, madeHere, lease.Outgoing);
                    if (additional > 0) s.WaferStarts[node] = s.WaferStarts.GetValueOrDefault(node) + IndustryHardwareFactory.WaferStarts(additional, wafer);
                }
                int external = used + inherited + (ownFab ? 0 : additional);
                if (external > 0) {
                    Engineering.FoundryStarts[node] = Engineering.FoundryStarts.GetValueOrDefault(node) + IndustryHardwareFactory.WaferStarts(external, quote.Foundry);
                    Engineering.SharedNodes.Add(node);
                }
            }

            if (ownFab) {
                int feasible = B08LimitOwnedSilicon(owner, p.Blueprint, unfilled, wafer);
#if DEBUG
                int ownedMark = trace ? CashMark() : 0;
                int ownedLots = trace ? p.InTransit.Count : 0;
                decimal ownedCash = trace ? studio.Wallet.Available : 0m;
#endif
                int built = assembly || wafer.GoodPerWafer > 0 ? IndustryHardwareFactory.FundBatch(feasible, f.LastUnitCost, studio.Money,
                    amount => PayFactory(studio, amount)) : 0;
                if (built > 0 && !assembly && p.Blueprint.Asic)
                    B08DebitOwnedWafers(owner, IndustryHardwareFactory.WaferStarts(built, wafer));
                if (built > 0) F21QueueRivalOwnedLots(f, studio, p, built, f.LastUnitCost, assembly ? null : wafer, lease,
                    TakeAssemblyChips(p, componentOrder, built));
#if DEBUG
                if (trace) Log(p.Id, "owned-purchase", new { requested = unfilled, feasible, paidUnits = built,
                    before = ownedCash, after = studio.Wallet.Available,
                    vouchers = PaymentsSince(ownedMark), lots = RivalFactoryTraceLots(p.InTransit.Skip(ownedLots)) });
#endif
                FinishProduction(built);
            } else if (wafer.GoodPerWafer > 0 && unfilled > 0) {
                deferredProduction = true;
                s.Built = used + inherited;
                int spot = 0;
                Action completeSpot = FixF13ComponentKitPlan.Once(() => {
                    double beforeCompletion = studio.Money;
#if DEBUG
                    var completionCash = MarkFactoryCash(studio, s);
#endif
                    FinishProduction(spot);
                    signComponentKit();
                    s.QuarterCash += studio.Money - beforeCompletion;
#if DEBUG
                    ObserveFactoryCash(completionCash, f, p.Id, "spot-end", studio, s, paidUnits: spot);
#endif
                });
                QueueFoundrySpot(owner, CapacityKey(p), p, delay, 0, _ => spot < unfilled, foundry => {
                    if (foundry == null) {
                        completeSpot();
                        return;
                    }
                    double before = studio.Money;
                    decimal baseUnit = (decimal)(quote.FoundryInvoice * foundry.PriceFactor);
                    decimal spotUnit = SiliconSpotPrice(p, foundry, baseUnit);
#if DEBUG
                    var batchCash = MarkFactoryCash(studio, s);
                    int spotMark = trace ? CashMark() : 0;
                    int spotLots = trace ? p.InTransit.Count : 0;
                    decimal spotCash = trace ? studio.Wallet.Available : 0m;
#endif
                    var batch = BuyFoundrySpot(p, foundry, unfilled - spot, baseUnit,
                        delay, wafer, studio, destination, $"spot/{p.Id}", true);
#if DEBUG
                    if (trace) Log(p.Id, "spot-purchase", new { supplier = foundry.Id, requested = unfilled - spot,
                        paidUnits = batch.Units, before = spotCash, after = studio.Wallet.Available,
                        vouchers = PaymentsSince(spotMark), lots = RivalFactoryTraceLots(p.InTransit.Skip(spotLots)) });
#endif
                    spot += batch.Units;
                    if (batch.Units > 0) f.LastUnitCost = (double)spotUnit;
                    s.QuarterCash += studio.Money - before;
#if DEBUG
                    ObserveFactoryCash(batchCash, f, p.Id, "spot-batch", studio, s, foundry.Id, batch.Units);
#endif
                }, B08FoundryLoad(wafer), 1 + SiliconCutRatio(p, wafer), entryRequest: () => spot < unfilled
                    ? new(f, CapacityKey(p), p, unfilled - spot, wafer, destination, quote.FoundryInvoice) : null);
            } else {
                FinishProduction(0);
            }
            CloseFactoryMinimum(s, studio, used);
            if (!deferredProduction) signComponentKit();
            s.QuarterCash += studio.Money - opening;
#if DEBUG
            ObserveFactoryCash(factoryCash, f, p.Id, deferredProduction ? "spot-open" : "sync", studio, s);
#endif
        }
    }
    private void ReceiveRivalManufacturingLot(IndustryRivalFirm firm, IndustryHardwareProduct sku
#if DEBUG
        , int traceCompany
#endif
    )
    {
#if DEBUG
        string annualId = TracedAnnualFactory(firm);
        if (traceCompany != 0 || annualId != null) {
            var dueLots = sku.InTransit.Where(lot => lot.DueMonth <= GameMonth).ToArray();
            var due = RivalFactoryTraceLots(dueLots);
            int inventory = sku.Inventory;
            int inTransit = sku.InTransit.Count;
            var stockBefore = annualId == null ? null : DmAnnualRuntimeStock(sku, firm.Manufacturing.Dealers);
            ReceiveRivalProcessLot(firm, sku);
            var intake = new {
                due, inventoryBefore = inventory, inventoryAfter = sku.Inventory, received = sku.Inventory - inventory,
                transitBefore = inTransit, transitAfter = sku.InTransit.Count
            };
            if (annualId != null) TraceAnnualFactory(annualId, sku.Id, "intake", new {
                sku = RivalRegionalModel(firm, sku), intake, dueUnits = dueLots.Sum(lot => (long)lot.Units),
                receivedByRegion = dueLots.GroupBy(lot => lot.ClearedRegion).Select(group => new {
                    clearedRegion = group.Key, units = group.Sum(lot => (long)lot.Units) }).ToArray(),
                stockBefore, stockAfter = DmAnnualRuntimeStock(sku, firm.Manufacturing.Dealers),
                attribution = "fungible_inventory" });
            else TraceRivalFactory(GameMonth, traceCompany, firm.Name, sku.Id, "intake", intake);
            return;
        }
#endif
        ReceiveRivalProcessLot(firm, sku);
    }

    private void CloseFactoryMinimum(CompetitorManufacturingBook s,AIStudio studio,int used)
    {
        if (s.Contract is {} c) {
            int through = Math.Min(GameMonth, c.End - 1);
            int first = Math.Max(c.Start, s.BilledThrough + 1);
            var supplier = RegionalFoundries().FirstOrDefault(f => f.Id == c.Foundry);
            for (int month = first; month <= through; month++) {
                int available = B08FoundryDeliverable(supplier, B08FoundryLane(s.Models.Find(p => p.Id == c.Model), c.Process), month, c.Monthly);
                var (minimum, refund) = FixF14Foundry.CloseMonth(c.Monthly, available, month == GameMonth ? used : 0,
                    (decimal)c.Unit, (decimal)c.DepositRate, (decimal)c.UnusedRate);
                decimal current = F21FoundryUnit(c.Origin ?? supplier?.Region, (decimal)c.Unit, c.ForeignUnit, month);
                s.PenaltyDue += c.Unit > 0 ? (double)(minimum * current / (decimal)c.Unit) : (double)minimum;
                RefundFoundryDeposit(studio, refund);
            }
            s.BilledThrough = Math.Max(s.BilledThrough, through);
            if (GameMonth >= c.End) s.Contract = null;
        }
        double pay = Math.Min(s.PenaltyDue,Math.Max(0,studio.Money));
        if (PayFactory(studio,pay)) { s.PenaltyDue -= pay; s.PenaltyPaid += pay; }
    }
    // Attribute the contracted part of a paid customer batch to its supplier. The market already posted aggregate starts.
    private void RecordContractFoundryStarts(int node,double starts)
    {
        if (MarketRivals.Firms.Find(f => f.Name == Diplomacy.Foundry) is not {} f) return;
        var q = FactoryBook(f).WaferStarts;
        q[node] = q.GetValueOrDefault(node) + starts;
    }
    private void RecordContractFoundryStarts(IndustryHardwareProduct model, int units, double starts)
    {
        string supplier = Diplomacy.Foundry;
        if (string.IsNullOrEmpty(supplier)) return;
        int node = model.Blueprint.Process;
        RecordContractFoundryStarts(node, starts);
        if (FindRivalFabRegion(supplier) is {} region)
            PostEconomy(GameMonth, IndustryReplay.StudioKey(supplier), "contract-foundry-start", RivalHardwareId(model),
                EconomyArea(region), new WorldEconomy.ContractFoundryStart(node, units, starts));
    }

    private int CompetitorProductionCapacity(IndustryRivalFirm f, AIStudio studio)
    {
        if (KernelPhase != IndustryKernelPhase.Rivals) return ReadCompetitorProductionCapacity(f, studio);
        if (_rivalDecisionCapacities.TryGetValue(f.Name, out int capacity)) return capacity;
        capacity = ReadCompetitorProductionCapacity(f, studio);
        _rivalDecisionCapacities.Add(f.Name, capacity);
        return capacity;
    }

    private bool HasOpticalOrders(IndustryRivalFirm firm)
    {
        var book = firm.Manufacturing;
        if (book?.Order is { Units: > 0 } order && GameMonth - order.Month is >= 0 and <= 1 &&
            book.Models.Any(p => p.Id == order.Model && p.Blueprint.Medium == IndustryMedium.Disc)) return true;
        return book is { RetailOrders: > 0, MarketMonth: >= 0 } && GameMonth - book.MarketMonth is >= 0 and < 3 &&
            firm.ModelQuarter <= book.MarketMonth / 3 &&
            (firm.ModelBlueprints.GetValueOrDefault(firm.ModelQuarter)?.Medium ?? firm.ShippedModels.GetValueOrDefault(firm.ModelQuarter)?.Medium) == IndustryMedium.Disc;
    }

    private bool RivalLineAvailable(IndustryRivalFirm firm, IndustryHardwareLine line) =>
        GameMonth >= line.RetoolUntil && (line.Tooling != IndustryTooling.Disc || !WorldTechnology.IsAvailable("media.Digital") || HasOpticalOrders(firm));

    private void ObserveRivalLinesWithoutModel(IndustryRivalFirm firm)
    {
        if (firm.DivestedLines.Count == 0 || IndustryRivalFactoryAvailability(firm) == 0 ||
            PopulationCompany(firm.Name) is not {} company ||
            !CompetitorOperatesDepartment(company.Id, EmpireKind.Fab) || GameMonth <= Industry.LastMonth) return;
        string owner = IndustryReplay.StudioKey(firm.Name);
        // A supplier need not have a manufacturing book or a ProductionMonth stamp.
        if (EBook.Pending.Any(v => v.Id.Close == GameMonth && v.Id.Actor == owner && v.Entry is WorldEconomy.FabActivity)) return;
        string hub = RivalFabHub(firm.Name, firm);
        var sites = firm.DivestedLines.Where(line => line.Tooling == IndustryTooling.Assembly && line.Capacity > 0 && RivalLineAvailable(firm, line))
            .GroupBy(line => LatestFactoryReceipt([line])?.Region ?? hub).ToArray();
        int leased = ReadCompetitorFactoryLeaseAllocation(firm).Outgoing;
        // Leases identify a seller, but have no line ID or site split. A paid wafer batch has no line allocation at all.
        if (leased > 0 && sites.Length != 1) return;
        foreach (var site in sites) {
            if (!EmpireRules.Value.Regions.Any(region => region.Id == site.Key)) continue;
            long capacity = (long)Math.Floor(site.Sum(line => (long)line.Capacity) * LegacyWaferCapacityFactor);
            if (leased <= capacity) PostFabActivity(owner, "owned-lines", site.Key, capacity, 0, leased);
        }
    }

    private (int Incoming, int Outgoing) ReadCompetitorFactoryLeaseAllocation(IndustryRivalFirm firm)
    {
        if (IndustryRivalFactoryAvailability(firm) == 0) return default;
        return CompetitorLeaseAllocation(firm.Name);
    }

    private double RivalStaffProductionCapacity(IndustryRivalFirm firm, AIStudio studio) => MarketPeriodAt(GameMonth) is {} era
        ? EmpireExploration.SplitStaff(CompetitorDepartmentStaff(firm, EmpireKind.Hardware),
            PopulationExplorationQuota(studio, PopulationCompany(firm.Name)?.Divisions.Find(d => d.Kind == EmpireKind.Hardware))).Delivery * era.Rules.RivalMonthlyUnitsPerWorker
        : IndustryHardwareDesign.BidCapacity(IndustryBid.Economy);

    private double RivalOwnedAssemblySlots(IndustryRivalFirm firm, AIStudio studio
#if DEBUG
        , int traceCompany = 0
#endif
        , double? staffedSlots = null)
    {
        double slots = staffedSlots ?? RivalStaffProductionCapacity(firm, studio);
#if DEBUG
        double staffSlots = slots;
#endif
        if (OwnRivalFab(firm))
            foreach (var line in firm.DivestedLines)
                if (line.Tooling == IndustryTooling.Assembly && RivalLineAvailable(firm, line)) slots += line.Capacity;
#if DEBUG
        if (traceCompany != 0) TraceRivalFactory(GameMonth, traceCompany, firm.Name, firm.ModelQuarter + 1, "assembly-sources", new {
            hardwareStaff = CompetitorDepartmentStaff(firm, EmpireKind.Hardware), staffSlots, lineSlots = slots - staffSlots
        });
#endif
        return slots;
    }

    private int ReadRivalLeaseSlots(IndustryRivalFirm firm)
    {
        if (CourtFrozen(firm.Name) ||
            RivalStudio(firm.Name) is not { IsOperating: true } studio || IndustryRivalFactoryAvailability(firm) == 0) return 0;
        // A Fab department is not an assembly seat. Only delivery staff and qualified owned lines count.
        return EffectiveRivalAssemblySlots(RivalOwnedAssemblySlots(firm, studio), LegacyWaferCapacityFactor);
    }

    private static int EffectiveRivalAssemblySlots(double slots, double availability) =>
        (int)Math.Clamp(Math.Floor(slots * availability), 0, int.MaxValue);

    private static int RivalNetAssemblySlots(int own, int incoming, int outgoing) =>
        (int)Math.Clamp((long)own - outgoing + incoming, 0, int.MaxValue);

    private void F21QueueRivalOwnedLots(IndustryRivalFirm firm, AIStudio studio, IndustryHardwareProduct model, int funded,
        double unitCost, HardwareEngineeringWafer wafer, (int Incoming, int Outgoing) lease, double componentBasis = 0)
    {
        string hub = F21RivalFactoryRegion(firm);
        var paid = IndustryHardwareFactory.PaidLot(model, GameMonth, IndustryHardwareFactory.OwnLead,
            funded, unitCost, true, wafer, componentBasis);
        int outgoing = lease.Outgoing;
        int ownSlots = EffectiveRivalAssemblySlots(RivalOwnedAssemblySlots(firm, studio), LegacyWaferCapacityFactor);
        double nominalThroughSite = 0;
        int counted = 0;
        void Queue(string region, int count)
        {
            int units = Math.Min(count, funded);
            if (units <= 0) return;
            model.InTransit.Add(paid with { Units = units, Cost = paid.Cost * units / paid.Units,
                LearningWafers = paid.LearningWafers * units / paid.Units, Origin = region });
            funded -= units;
        }
        void QueueOwned(string region, double nominal)
        {
            // Apply the same effective total, distributing the floor remainder once across sites.
            nominalThroughSite += nominal;
            int throughSite = Math.Min(ownSlots, EffectiveRivalAssemblySlots(nominalThroughSite, LegacyWaferCapacityFactor));
            int capacity = throughSite - counted;
            counted = throughSite;
            int rented = Math.Min(capacity, outgoing);
            outgoing -= rented;
            Queue(region, capacity - rented);
        }

        QueueOwned(hub, RivalStaffProductionCapacity(firm, studio));
        if (OwnRivalFab(firm))
            foreach (var line in firm.DivestedLines.Where(l => l.Tooling == IndustryTooling.Assembly && RivalLineAvailable(firm, l)))
                QueueOwned(LatestFactoryReceipt([line])?.Region ?? hub, line.Capacity);
        if (funded > 0 && lease.Incoming > 0)
            foreach (var (contract, slots) in ReadRivalLeaseDelivery()) {
                if (contract.Buyer != firm.Name || slots <= 0 || FindRivalFirm(contract.Seller) is not {} supplier) continue;
                Queue(F21RivalFactoryRegion(supplier), slots);
                if (funded == 0) break;
            }
        // No artificial fallback: the paid count must fit independently sourced slots.
        if (funded > 0) throw new InvalidOperationException("Rival assembly lot exceeds allocated slots");
    }

    private int ReadCompetitorProductionCapacity(IndustryRivalFirm f, AIStudio studio, int? leaseCapacity = null
#if DEBUG
        , int traceCompany = 0
#endif
        , double? staffedSlots = null)
    {
        // Only new starts stop. Production still receives paid lots and stocks existing units for retail.
        if (IndustryRivalFactoryAvailability(f) == 0) {
#if DEBUG
            if (traceCompany != 0) TraceRivalFactory(GameMonth, traceCompany, f.Name, f.ModelQuarter + 1, "capacity", new { factoryOpen = false, effective = 0 });
#endif
            return 0;
        }
        double ownedSlots = RivalOwnedAssemblySlots(f, studio
#if DEBUG
            , traceCompany
#endif
            , staffedSlots: staffedSlots);
        var lease = leaseCapacity.HasValue ? default : ReadCompetitorFactoryLeaseAllocation(f);
        int delta = leaseCapacity ?? (lease.Incoming - lease.Outgoing);
        double? waferSlots = f.Stage > 0 && MarketRivals.Wafers.Find(a => a.Quarter == RivalQuarter) is {} quota
            ? quota.Units.GetValueOrDefault(f.Name) : null;
        var (owned, beforeWaferLimit, capacity) = RivalAssemblyCapacity(ownedSlots, delta, waferSlots, LegacyWaferCapacityFactor);
        int effective = CompetitorExperimentalUnits(f.Name, capacity);
#if DEBUG
        if (traceCompany != 0) TraceRivalFactory(GameMonth, traceCompany, f.Name, f.ModelQuarter + 1, "capacity", new {
            factoryOpen = true, owned, netLease = delta, beforeWaferLimit, afterWaferLimit = capacity, effective
        });
#endif
        return effective;
    }

    private static (int Owned, int BeforeWaferLimit, int Capacity) RivalAssemblyCapacity(
        double ownedSlots, int netLease, double? waferSlots, double availability)
    {
        int owned = EffectiveRivalAssemblySlots(ownedSlots, availability);
        int net = RivalNetAssemblySlots(owned, Math.Max(0, netLease), Math.Max(0, -netLease));
        int capacity = waferSlots.HasValue ? Math.Min(net, EffectiveRivalAssemblySlots(waferSlots.Value, availability)) : net;
        return (owned, net, capacity);
    }

    // Legacy careers may still have a market-wide memory wafer disruption already scheduled.
    private double LegacyWaferCapacityFactor => ActiveIncident("fire") ? .65 : 1;
}
