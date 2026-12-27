using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record FixF13RetailBatch(int Month, string Region, int Units, double WarrantyReserve,
    long Repaired = 0, long Patched = 0);
public sealed record FixF13SiliconIncident(int Month, bool RecallRequired, int? FirstBatchMonth = null, bool PatchApplied = false);
public sealed record FixF13RepairBatch(int RetailIndex, int Month, string Region, string Location,
    long Affected, long Repaired = 0, long Patched = 0, int ReadyMonth = 0)
{
    [JsonIgnore] public long Remaining => Affected - Repaired - Patched;
}
public sealed record FixF13SiliconRepair(int Month, bool Recall, long ConsumerUnits, long ChannelUnits,
    long FactoryUnits, int SpareChips, double Paid, int Completes = 0);

public sealed class FixF13HardwareService
{
    public List<FixF13RetailBatch> Retail { get; set; } = new();
    public int LastMonth { get; set; } = -1;
    public long OlderUnits { get; set; }
    public int OlderMonth { get; set; } = -1;
    public double WarrantyDue { get; set; }
    public double WarrantyPaid { get; set; }
    public double LastPayment { get; set; }
    public double PerformanceFactor { get; set; } = 1;
    public FixF13SiliconIncident Incident { get; set; }
    public int RepairDue { get; set; }
    public List<FixF13RepairBatch> RecallBatches { get; set; }
    public List<FixF13RepairBatch> PatchCoverage { get; set; } = new();
    public List<FixF13RepairBatch> LastCoverage { get; set; } = new();
    public int RecallMonthlyCapacity { get; set; }
    public int RecallWorkedMonth { get; set; } = -1;
    public long OlderRepaired { get; set; }
    public long OlderPatched { get; set; }
    public bool Initialized { get; set; }
    public int RepairedThrough { get; set; } = -1;
    public List<FixF13SiliconRepair> Repairs { get; set; } = new();

    internal static int WarrantyMonths => HardwareEngineeringBalance.Int("f13WarrantyMonths");
    [JsonIgnore] internal double Liability => WarrantyDue + Retail.Sum(b => b.WarrantyReserve);

    internal void AddRetail(int month, string region, int units, double basis, double failureRate)
    {
        if (units <= 0) return;
        double servicePerUnit = basis * HardwareEngineeringBalance.Get("f13WarrantyRepairShare") + HardwareEngineeringBalance.Get("f13ServiceHandling");
        Retail.Add(new(month, region, units, units * servicePerUnit * failureRate));
    }

    internal void Open(int month)
    {
        if (LastMonth >= month) return;
        LastPayment = 0;
        for (int i = 0; i < Retail.Count; i++) {
            var b = Retail[i];
            int remaining = WarrantyMonths - Math.Max(0, LastMonth - b.Month);
            int elapsed = Math.Max(0, month - Math.Max(LastMonth, b.Month));
            if (remaining <= 0 || elapsed == 0 || b.WarrantyReserve <= 0) continue;
            double claims = b.WarrantyReserve * Math.Min(remaining, elapsed) / remaining;
            WarrantyDue += claims;
            Retail[i] = b with { WarrantyReserve = b.WarrantyReserve - claims };
        }
        LastMonth = month;
    }

    internal void PayClaims(double balance, Func<double, bool> pay)
    {
        double payment = Math.Min(WarrantyDue, Math.Max(0, balance));
        if (payment <= 0 || !pay(payment)) return;
        WarrantyDue -= payment;
        WarrantyPaid += payment;
        LastPayment += payment;
    }
}

public sealed record FixF13RepairQuote(bool Allowed, double Cost, long Consumers, long Channel, long Factory,
    int SpareChips, double PerformanceFactor, string Reason, int Completes = 0,
    long UpdateUnits = 0, long Uncovered = 0, int MonthlyCapacity = 0,
    IReadOnlyList<FixF13RepairBatch> Batches = null);

public partial class GameManager
{
    private double HardwareWarrantyLiability => Hardware.Products.Sum(p => p.F13Service.Liability);

    private static double WarrantyFailureRate(IndustryHardwareQuote q) => Math.Clamp(
        HardwareEngineeringBalance.Get("f13WarrantyBaseFailure") + Math.Max(0, q.Alpha) * HardwareEngineeringBalance.Get("f13WarrantyQualityWeight"), 0, 1);

    private void RecordHardwareWarranty(IndustryHardwareProduct model, string region, int units, IndustryHardwareQuote quote) =>
        model.F13Service.AddRetail(GameMonth, region, units, Math.Max(quote.FabInvoice, IndustryHardwareMarkets.StockUnitBasis(model)), WarrantyFailureRate(quote));

    private void OpenHardwareService(IndustryHardwareProduct model, IndustryDistributionState dealers, bool player)
    {
        var service = model.F13Service;
        InitializeHardwareService(model, dealers);
        service.Open(GameMonth);
        if (service.RecallBatches != null) AdvanceHardwareRecall(model, player);
        else if (service.RepairDue > 0 && GameMonth >= service.RepairDue) {
            // Older saves already paid and consumed the parts for their scheduled recall.
            service.RepairedThrough = service.Incident?.Month ?? service.RepairedThrough;
            FinishHardwareRecall(service, player);
        }
        if (service.Incident == null) {
            var form = MarketForm(model.Blueprint.Form);
            service.Retail.RemoveAll(b => b.WarrantyReserve <= 0 && InService(form, b.Month, b.Units) == 0);
            if (InService(form, service.OlderMonth, service.OlderUnits) == 0) service.OlderUnits = 0;
        }
    }

    private static void InitializeHardwareService(IndustryHardwareProduct model, IndustryDistributionState dealers)
    {
        var service = model.F13Service;
        if (service.Initialized) return;
        if (service.LastMonth < 0 && model.ShippedUnits > 0) {
            long channel = dealers.Shelves.Where(l => l.Device == model.Id).Sum(l => (long)l.Units);
            service.OlderUnits = Math.Max(0, model.ShippedUnits - channel - service.Retail.Sum(b => (long)b.Units));
            service.OlderMonth = model.LastSale.Units > 0 ? model.LastSale.Month : model.FirstSale?.Month ?? model.LaunchMonth;
        }
        service.Initialized = true;
    }

    private void FinishHardwareRecall(FixF13HardwareService service, bool player)
    {
        service.RecallBatches = null;
        service.RecallMonthlyCapacity = 0;
        service.Incident = null;
        service.RepairDue = 0;
        if (player) Empire.Defect = -1;
    }

    private static int RecallCapacity(IndustryHardwareProduct model) => Math.Max(
        HardwareEngineeringBalance.Int("f13RecallMinimumCapacity"), model.LastSale.Orders / 2);

    private void AdvanceHardwareRecall(IndustryHardwareProduct model, bool player)
    {
        var service = model.F13Service;
        if (service.RecallWorkedMonth >= GameMonth) return;
        service.RecallWorkedMonth = GameMonth;
        int capacity = service.RecallMonthlyCapacity > 0 ? service.RecallMonthlyCapacity : RecallCapacity(model);
        long consumers = 0, channel = 0, factory = 0;
        var batches = service.RecallBatches;
        for (int i = 0; i < batches.Count && capacity > 0; i++) {
            var batch = batches[i];
            if (batch.ReadyMonth > GameMonth) continue;
            int units = (int)Math.Min(capacity, batch.Remaining);
            if (units == 0) continue;
            capacity -= units;
            batches[i] = batch with { Repaired = batch.Repaired + units };
            switch (batch.Location) {
                case "retail": consumers += units; break;
                case "channel": channel += units; break;
                default: factory += units; break;
            }
            RecordBatchService(model, batch, units, true);
        }
        service.Repairs.Add(new(GameMonth, true, consumers, channel, factory, 0, 0, service.RepairDue));
        if (batches.All(b => b.Remaining == 0)) {
            service.LastCoverage = batches;
            FinishHardwareRecall(service, player);
        }
    }

    private void RecordBatchService(IndustryHardwareProduct model, FixF13RepairBatch batch, long units, bool recall)
    {
        if (batch.Location != "retail") return;
        var service = model.F13Service;
        if (batch.RetailIndex < 0) {
            if (recall) service.OlderRepaired += units;
            else service.OlderPatched += units;
            return;
        }
        var sale = service.Retail[batch.RetailIndex];
        service.Retail[batch.RetailIndex] = recall ? sale with { Repaired = sale.Repaired + units } : sale with { Patched = sale.Patched + units };
        RecordDmTrustHardwareService(model, batch, units, recall, service.Incident?.Month ?? GameMonth);
    }

    private long InService(MarketDeviceForm form, int month, long sold) => month > GameMonth || sold <= 0 ? 0 :
        (long)Math.Round(sold * MarketDeviceLife.Retention(form, 0, GameMonth - month));

    private double? InstalledHardwareVintage(string model, string region, int vintage)
    {
        if (model == null || !Empire.Markets.TryGetValue(region, out var area) || area.Books.LastOrDefault() is not { } book ||
            book.Month < vintage || book.Month > GameMonth) return null;
        double? active = null;
        foreach (string key in new[] { model, EngineeringCutId(model) }) {
            if (!area.Models.TryGetValue(key, out var row)) continue;
            active = (active ?? 0) + row.Vintages.GetValueOrDefault(vintage) *
                MarketDeviceLife.Retention(row.DeviceForm, book.Month - vintage, GameMonth - book.Month);
        }
        return active;
    }

    private List<FixF13RepairBatch> AffectedHardwareBatches(IndustryHardwareProduct model, IndustryDistributionState dealers)
    {
        var service = model.F13Service;
        var incident = service.Incident;
        var form = MarketForm(model.Blueprint.Form);
        var batches = new List<FixF13RepairBatch>();
        void Add(int index, int month, string region, string location, long units, int readyMonth = 0)
        {
            if (units > 0) batches.Add(new(index, month, region, location, units, ReadyMonth: readyMonth));
        }
        bool Affected(int month) => month > service.RepairedThrough && month <= incident.Month &&
            month >= (incident.FirstBatchMonth ?? int.MinValue);
        if (Affected(service.OlderMonth)) Add(-1, service.OlderMonth, "", "retail",
            InService(form, service.OlderMonth, service.OlderUnits - service.OlderRepaired - service.OlderPatched));
        bool player = Hardware.Products.Contains(model);
        var firm = player ? null : MarketRivals.Firms.Find(f => f.Manufacturing?.Models.Contains(model) == true);
        string modelKey = player ? RivalHardwareId(model) : firm != null ? RivalRegionalModel(firm, model) : null;
        foreach (var group in service.Retail.Select((sale, index) => (sale, index)).Where(row => Affected(row.sale.Month))
            .GroupBy(row => (row.sale.Month, row.sale.Region))) {
            long sold = group.Sum(row => (long)row.sale.Units);
            double active = Math.Min(InService(form, group.Key.Month, sold),
                InstalledHardwareVintage(modelKey, group.Key.Region, group.Key.Month) ?? sold);
            double assigned = 0;
            foreach (var (sale, index) in group) {
                // Allocate the observed vintage across retail receipts without rounding each receipt up independently.
                double next = assigned + active * (sale.Units - sale.Repaired - sale.Patched) / sold;
                long units = (long)Math.Round(next) - (long)Math.Round(assigned);
                Add(index, sale.Month, sale.Region, "retail", units);
                assigned = next;
            }
        }
        if (incident.PatchApplied) return batches;
        foreach (var shelf in dealers.Shelves.Where(l => l.Device == model.Id))
            Add(-1, incident.Month, shelf.Region, "channel", shelf.Units);
        Add(-1, incident.Month, "", "factory", model.Inventory);
        foreach (var lot in model.InTransit) Add(-1, lot.FoundryPurchase?.OrderedMonth ?? lot.DueMonth - 1, "", "transit", lot.Units, lot.DueMonth);
        Add(-1, incident.Month, "", "cut", model.BinBook.Stock);
        foreach (var lot in model.BinBook.Pending) Add(-1, lot.Month - 1, "", "cut-transit", lot.Units, lot.Month);
        return batches;
    }

    private static void MigrateLegacyHardwareDefect(IEnumerable<IndustryHardwareProduct> models, EmpireState empire)
    {
        if (empire == null || empire.Defect < 0 || models.Any(p => p.F13Service.Incident != null)) return;
        var model = models.Where(p => p.ShippedUnits > 0).OrderByDescending(p => p.LastSale.Units > 0 ? p.LastSale.Month : p.FirstSale?.Month ?? p.LaunchMonth)
            .ThenByDescending(p => p.ShippedUnits).FirstOrDefault();
        if (model != null) model.F13Service.Incident = new(empire.Defect, false);
        else empire.Defect = -1;
    }

    private void OpenPlayerHardwareService()
    {
        MigrateLegacyHardwareDefect(Hardware.Products, Empire);
        foreach (var model in Hardware.Products) OpenHardwareService(model, Channels, true);
        foreach (var model in Hardware.Products)
            model.F13Service.PayClaims(_res.Money, amount => HardwareSpend(amount, "production", model.Name));
    }

    private void CheckFieldDefect(IEnumerable<IndustryHardwareProduct> models, int seed, bool player)
    {
        if (models.Any(p => p.F13Service.Incident != null)) return;
        var batch = models.Select(p => (Model: p, Units: p.F13Service.Retail.Where(b => b.Month == GameMonth).Sum(b => (long)b.Units)))
            .Where(row => row.Units > 0).OrderByDescending(row => row.Units).ThenBy(row => row.Model.Id).FirstOrDefault();
        if (batch.Model == null) return;
        double baseline = HardwareEngineeringBalance.Get("f13DefectChance");
        double risk = batch.Model.Blueprint.RiskProduction && GameMonth < batch.Model.RiskUntil ? 2 : 1;
        double probability = 1 - Math.Pow(1 - baseline, risk * batch.Units / KernelRules.ReferenceUsers);
        if (EmpireState.Draw(seed, GameMonth, 81) >= probability) return;
        var model = batch.Model;
        bool recall = EmpireState.Draw(seed, GameMonth, 83) < HardwareEngineeringBalance.Get("f13DefectSafetyShare");
        model.F13Service.Incident = new(GameMonth, recall,
            GameMonth - HardwareEngineeringBalance.Int("f13DefectBatchLookback"));
        if (player) {
            Empire.Defect = GameMonth;
            Empire.Note(GameMonth, EmpireSeverity.Brief, "defect", model.Name);
        }
    }

    private FixF13RepairQuote QuoteSiliconRepair(IndustryHardwareProduct model, IndustryDistributionState dealers,
        string componentOrder, double estimatedUnit, bool recall, bool hasUpdateChannel, double cash)
    {
        if (model?.F13Service.Incident is not { } incident)
            return new(false, 0, 0, 0, 0, 0, 1, Loc.Tr("fix.f13.invalid"));
        var service = model.F13Service;
        if (service.RepairDue > 0)
            return new(false, 0, 0, 0, 0, 0, service.PerformanceFactor, Loc.Tr("fix.f13.invalid"), service.RepairDue,
                MonthlyCapacity: service.RecallMonthlyCapacity, Batches: service.RecallBatches?.ToArray());
        var batches = AffectedHardwareBatches(model, dealers);
        long consumers = batches.Where(b => b.Location == "retail").Sum(b => b.Affected);
        long channel = batches.Where(b => b.Location == "channel").Sum(b => b.Affected);
        long factory = batches.Sum(b => b.Affected) - consumers - channel;
        long affected = consumers + channel + factory;
        bool canUpdate = hasUpdateChannel && !incident.RecallRequired && !incident.PatchApplied;
        if (!recall && canUpdate) {
            double reach = HardwareEngineeringBalance.Get(EraOnline ? "f13OnlinePatchReach" : "f13OfflinePatchReach");
            for (int i = 0; i < batches.Count; i++) {
                var batch = batches[i];
                long units = batch.Location == "retail" ? (long)Math.Floor(batch.Affected * reach) : batch.Affected;
                batches[i] = batch with { Patched = units };
            }
        }
        long covered = batches.Sum(b => b.Patched);
        int spares = recall && model.Blueprint.ChipId != null ? (int)Math.Min(affected, HardwareDevelopment.AllocatedChips.GetValueOrDefault(componentOrder)) : 0;
        double handling = HardwareEngineeringBalance.Get("f13ServiceHandling");
        double cost = recall
            ? HardwareEngineeringBalance.Get("f13RecallSetup") + (affected - spares) * estimatedUnit * HardwareEngineeringBalance.Get("f13RecallChipShare") +
                handling * (2 * consumers + channel + factory)
            : HardwareEngineeringBalance.Get("f13MicrocodeSetup") + handling * covered * HardwareEngineeringBalance.Get("f13MicrocodeHandlingShare");
        string reason = !recall && (!canUpdate || covered == 0) ? Loc.Tr("fix.f13.patch") :
            cash < cost ? Loc.Tr("fix.f13.cash") : "";
        int capacity = RecallCapacity(model);
        int completes = recall ? EstimateRecallCompletion(batches, capacity) : GameMonth;
        return new(reason.Length == 0, cost, consumers, channel, factory, spares,
            recall ? service.PerformanceFactor : service.PerformanceFactor * HardwareEngineeringBalance.Get("f13MicrocodePerformance"), reason,
            completes, covered, recall ? affected : affected - covered, recall ? capacity : 0, batches);
    }

    private int EstimateRecallCompletion(List<FixF13RepairBatch> batches, int capacity)
    {
        long work = 0;
        foreach (var batch in batches.OrderBy(b => b.ReadyMonth)) {
            long ready = (long)Math.Max(0, batch.ReadyMonth - GameMonth - 1) * capacity;
            work = Math.Max(work, ready) + batch.Affected;
        }
        return GameMonth + (int)Math.Max(1, (work + capacity - 1) / capacity);
    }

    private bool ApplySiliconRepair(IndustryHardwareProduct model, string order, bool recall, FixF13RepairQuote quote, Func<double, bool> pay)
    {
        if (!quote.Allowed || !pay(quote.Cost)) return false;
        double spareBasis = TakeAssemblyChips(model, order, quote.SpareChips);
        var service = model.F13Service;
        service.PerformanceFactor = quote.PerformanceFactor;
        if (recall) {
            service.RepairDue = quote.Completes;
            service.RecallBatches = quote.Batches.ToList();
            service.RecallMonthlyCapacity = quote.MonthlyCapacity;
            service.RecallWorkedMonth = GameMonth;
            service.Repairs.Add(new(GameMonth, true, 0, 0, 0, quote.SpareChips, quote.Cost + spareBasis, quote.Completes));
        } else {
            service.PatchCoverage = quote.Batches.ToList();
            service.Repairs.Add(new(GameMonth, false, quote.Batches.Where(b => b.Location == "retail").Sum(b => b.Patched),
                quote.Channel, quote.Factory, 0, quote.Cost, quote.Completes));
            foreach (var batch in quote.Batches) RecordBatchService(model, batch, batch.Patched, false);
            service.Incident = quote.Uncovered == 0 ? null : service.Incident with { PatchApplied = true };
        }
        return true;
    }

    internal int HardwareDefectModel => Hardware.Products.Find(p => p.F13Service.Incident != null)?.Id ?? 0;

    internal FixF13RepairQuote PreviewHardwareDefect(int modelId, bool recall)
    {
        var p = Hardware.Products.Find(p => p.Id == modelId);
        return QuoteSiliconRepair(p, Channels, p == null ? "" : PlayerAssemblyOrder(p),
            p == null ? 0 : HardwareQuote(p.Blueprint, 1, p.CrossArchitecture).UnitBom, recall, Empire.Has(EmpireKind.OS), _res.Money);
    }

    internal bool ResolveHardwareDefect(int modelId, bool recall)
    {
        var quote = PreviewHardwareDefect(modelId, recall);
        if (!quote.Allowed) return false;
        var p = Hardware.Products.Find(p => p.Id == modelId);
        if (!ApplySiliconRepair(p, PlayerAssemblyOrder(p), recall, quote, amount => HardwareSpend(amount, "production", p.Name))) return false;
        if (p.F13Service.Incident == null) Empire.Defect = -1;
        Empire.PendingOpex += p.F13Service.Repairs[^1].Paid;
        Empire.Note(GameMonth, EmpireSeverity.Chronicle, recall ? "recall" : "microcode", p.Name, quote.Cost);
        return true;
    }

    private void OpenRivalHardwareService(IndustryRivalFirm firm, AIStudio studio, IndustryHardwareProduct model)
    {
        var dealers = firm.Manufacturing.Dealers;
        OpenHardwareService(model, dealers, false);
        var service = model.F13Service;
        service.PayClaims(studio.Money, amount => PayFactory(studio, amount));
        if (service.Incident is not { } incident) return;
        string order = RivalAssemblyOrder(firm, model);
        double unit = RivalBoardQuote(firm, model.Blueprint, model).UnitBom;
        bool updates = PopulationCompany(firm.Name) is { } company && CompetitorOperatesDepartment(company.Id, EmpireKind.OS);
        bool recall = incident.RecallRequired || incident.PatchApplied || !updates;
        var quote = QuoteSiliconRepair(model, dealers, order, unit, recall, updates, studio.Money);
        if (!ApplySiliconRepair(model, order, recall, quote, amount => PayFactory(studio, amount)) && !recall && quote.UpdateUnits == 0)
            ApplySiliconRepair(model, order, true, QuoteSiliconRepair(model, dealers, order, unit, true, updates, studio.Money),
                amount => PayFactory(studio, amount));
    }
}
