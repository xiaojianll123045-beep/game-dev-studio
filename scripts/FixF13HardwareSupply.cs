using System;
using System.Collections.Generic;
using System.Linq;
using WorldEconomy;

public sealed record FixF13ComponentContract(bool Memory, int Monthly, int NextDelivery, int RemainingMonths, double Fee);
public sealed record FixF13ComponentTransfer(int Month, int Source, int Target, bool Memory, int Units);

public sealed class FixF13Components
{
    public int LastMonth { get; set; } = -1;
    public int Memory { get; set; }
    public int Media { get; set; }
    public int MemoryOrdered { get; set; }
    public int MediaOrdered { get; set; }
    public int Due { get; set; }
    public int TargetMonths { get; set; } = 1;
    public int Desired { get; set; }
    public int MemoryArrived { get; set; }
    public int MediaArrived { get; set; }
    public bool AutoReplenish { get; set; }
    public List<FixF13ComponentContract> Contracts { get; set; } = new();
    public List<FixF13ComponentTransfer> Transfers { get; set; } = new();
    public int MemoryContractArrived { get; set; }
    public int MediaContractArrived { get; set; }
    internal int Available => Math.Min(Memory, Media);
    private bool rivalConsignment;
    private int rivalConsignmentDemand;
    private bool openedRivalConsignmentSlot;

    internal void Open(int month, int demand, int target, double memoryFill, double mediaFill, bool planRivalConsignment = false)
    {
        if (LastMonth >= month) return;
        rivalConsignment = planRivalConsignment;
        rivalConsignmentDemand = demand;
        openedRivalConsignmentSlot = rivalConsignment && Due <= month;
        LastMonth = month;
        Desired = (int)Math.Clamp((long)demand + target, 0, int.MaxValue);
        MemoryArrived = MediaArrived = 0;
        if (Due > month) {
            ReceiveContracts(month);
            return;
        }
        static int Fill(int requested, double rate, int stock) => rate > 0
            ? (int)Math.Min(int.MaxValue - stock, Math.Ceiling(requested * Math.Min(1, rate))) : 0;
        MemoryArrived = Fill(MemoryOrdered, memoryFill, Memory);
        MediaArrived = Fill(MediaOrdered, mediaFill, Media);
        Memory += MemoryArrived;
        Media += MediaArrived;
        ReceiveContracts(month);
        // The supplier reserves consignment stock a month ahead. The invoice covers kits actually issued.
        if (rivalConsignment) {
            // The old order has arrived. Calculate the replacement after production and contract signing.
            MemoryOrdered = MediaOrdered = 0;
        } else {
            RequiredBuffer = (long)demand * TargetMonths + target;
            UpdateOrder();
        }
        Due = month + 1;
    }

    internal void CloseRivalConsignment(int month, int capacity, int stockTarget)
    {
        if (!openedRivalConsignmentSlot || LastMonth != month || Due != (long)month + 1) return;
        RequiredBuffer = (long)Math.Clamp(rivalConsignmentDemand, 0, Math.Max(0, capacity)) * TargetMonths + stockTarget;
        long NextOrder(bool memory)
        {
            long committed = Contracts.Where(contract => contract.Memory == memory && contract.RemainingMonths > 0 &&
                contract.NextDelivery <= Due && (long)contract.NextDelivery + contract.RemainingMonths > Due)
                .Sum(contract => (long)contract.Monthly);
            return Math.Clamp(RequiredBuffer - Stock(memory) - committed, 0, int.MaxValue);
        }
        MemoryOrdered = (int)NextOrder(true);
        MediaOrdered = (int)NextOrder(false);
    }

    public long RequiredBuffer { get; set; }

    internal int AddLocalMedia(int capacity)
    {
        int missing = Math.Max(0, Math.Min(Memory, Desired) - Media);
        int made = Math.Min(capacity, missing);
        Media += made;
        UpdateOrder();
        return made;
    }

    public int ContractDeliveryMonth { get; set; } = -1;

    internal void ReceiveContracts(int month)
    {
        if (ContractDeliveryMonth >= month) return;
        ContractDeliveryMonth = month;
        MemoryContractArrived = MediaContractArrived = 0;
        for (int i = Contracts.Count - 1; i >= 0; i--) {
            var contract = Contracts[i];
            int elapsed = Math.Clamp(month - contract.NextDelivery + 1, 0, contract.RemainingMonths);
            if (elapsed == 0) continue;
            int arrived = (int)Math.Min((long)contract.Monthly * elapsed, int.MaxValue - Stock(contract.Memory));
            if (contract.Memory) Memory += arrived;
            else Media += arrived;
            if (contract.Memory) MemoryContractArrived += arrived;
            else MediaContractArrived += arrived;
            if (elapsed == contract.RemainingMonths) Contracts.RemoveAt(i);
            else Contracts[i] = contract with { NextDelivery = contract.NextDelivery + elapsed, RemainingMonths = contract.RemainingMonths - elapsed };
        }
    }

    internal int Stock(bool memory) => memory ? Memory : Media;

    internal void ChangeStock(bool memory, int change, bool preserveOrder = false)
    {
        if (memory) Memory += change;
        else Media += change;
        if (!preserveOrder) UpdateOrder();
    }

    private void UpdateOrder()
    {
        if (rivalConsignment) return;
        MemoryOrdered = (int)Math.Clamp(RequiredBuffer - Memory, 0, int.MaxValue);
        MediaOrdered = (int)Math.Clamp(RequiredBuffer - Media, 0, int.MaxValue);
    }

    internal void Use(int units)
    {
        if (units < 0 || units > Available) throw new InvalidOperationException("Assembly used components outside its allocation");
        Memory -= units;
        Media -= units;
        UpdateOrder();
    }
}

public partial class GameManager
{
    private void OpenAssemblySupply(IndustryHardwareProduct model, int demand, string region, IndustryRivalFirm firm = null)
    {
        var book = model.F13Components;
        if (book.LastMonth >= GameMonth) return;
#if DEBUG
        string annualId = firm == null ? null : TracedAnnualFactory(firm);
        var openingStock = annualId == null ? null : AnnualComponentStock(book);
#endif
        var b = model.Blueprint;
        double memoryShock = Math.Max(EngineeringMemoryPrice, EconomyQuote(region, WorldEconomy.Product.Chips));
        double mediaShock = EconomyQuote(region, WorldEconomy.Product.Devices);
        double fire = (double)ModelIncidentImpact(region, EconomyIncidentKind.FactoryFire);
        double fill(double index) => Math.Clamp(1 - Math.Max(0, index - 1) * HardwareEngineeringBalance.Get("f13ComponentScarcity"), 0, 1);
        if (book.LastMonth < 0 && model.ShippedUnits > 0 &&
            (firm == null || (book.Due == 0 && book.MemoryOrdered == 0 && book.MediaOrdered == 0))) {
            // An operating pre-F13 SKU had implicit component coverage. Open it with one outstanding delivery.
            int opening = Math.Min((int)Math.Clamp((long)demand + model.StockTarget, 0, int.MaxValue),
                Math.Max(HardwareEngineeringBalance.Int("f13LegacyComponentOpening"), model.LastSale.Orders));
            book.MemoryOrdered = book.MediaOrdered = opening;
        }
        double memoryFill = fill(memoryShock) * (1 - fire);
        double mediaFill = b.Medium == IndustryMedium.Digital ? 1 : fill(mediaShock) * (1 - fire);
        bool planRivalConsignment = firm != null && HasIndustryCampaign && _closingMonth && Kernel.InFlight == GameMonth;
        book.Open(GameMonth, demand, model.StockTarget, memoryFill, mediaFill, planRivalConsignment);
        var tooling = b.Medium switch {
            IndustryMedium.Disc => IndustryTooling.Disc,
            IndustryMedium.Cartridge => IndustryTooling.Cartridge,
            _ => IndustryTooling.Assembly
        };
        foreach (var line in (firm == null ? Hardware.Lines : firm.DivestedLines).Where(l => tooling != IndustryTooling.Assembly && l.Tooling == tooling && GameMonth >= l.RetoolUntil)) {
            int capacity = IndustryHardwareCapacityPlan.LineUnits(line, firm == null ? LineProductionFactor(line) : 1 - fire);
            line.LastBuilt += book.AddLocalMedia(capacity);
        }
#if DEBUG
        if (annualId != null) TraceAnnualFactory(annualId, model.Id, "component-open", new {
            region, demand, model.LaunchMonth, model.StockTarget, memoryShock, mediaShock, fire, memoryFill, mediaFill,
            opening = openingStock, after = AnnualComponentStock(book) });
#endif
    }

    private static bool SharedAssemblyComponent(IndustryHardwareProduct source, IndustryHardwareProduct target, bool memory) =>
        memory ? source.Blueprint.Memory == target.Blueprint.Memory && source.Blueprint.BusTier == target.Blueprint.BusTier :
        source.Blueprint.Medium == target.Blueprint.Medium;

    private static int TransferableAssemblyStock(IndustryHardwareProduct source, IndustryHardwareProduct target, bool memory, bool inactiveSource = false)
    {
        if (source == null || target == null || source == target || target.Retired || target.Runout ||
            !SharedAssemblyComponent(source, target, memory)) return 0;
        var book = source.F13Components;
        long reserved = inactiveSource || source.Runout || source.Retired ? 0 : Math.Max(book.RequiredBuffer, (long)source.LastSale.Orders + source.StockTarget);
        return (int)Math.Clamp(book.Stock(memory) - reserved, 0, int.MaxValue - target.F13Components.Stock(memory));
    }

    private void MoveAssemblyStock(IndustryHardwareProduct source, IndustryHardwareProduct target, bool memory, int units,
        bool preserveSourceOrder = false)
    {
        source.F13Components.ChangeStock(memory, -units, preserveSourceOrder);
        target.F13Components.ChangeStock(memory, units);
        var receipt = new FixF13ComponentTransfer(GameMonth, source.Id, target.Id, memory, units);
        foreach (var model in new[] { source, target }) {
            model.F13Components.Transfers.RemoveAll(t => t.Month < GameMonth - 12);
            model.F13Components.Transfers.Add(receipt);
        }
    }

    internal (bool Allowed, int Available, string Reason) PreviewHardwareComponentTransfer(int sourceId, int targetId, bool memory, int units)
    {
        int amount = TransferableAssemblyStock(Hardware.Products.Find(p => p.Id == sourceId), Hardware.Products.Find(p => p.Id == targetId), memory);
        bool allowed = units > 0 && units <= amount;
        return (allowed, amount, allowed ? "" : Loc.Tr("fix.f13.invalid"));
    }

    internal bool TransferHardwareComponents(int sourceId, int targetId, bool memory, int units)
    {
        if (!PreviewHardwareComponentTransfer(sourceId, targetId, memory, units).Allowed) return false;
        MoveAssemblyStock(Hardware.Products.Find(p => p.Id == sourceId), Hardware.Products.Find(p => p.Id == targetId), memory, units);
        return true;
    }

    private (bool Allowed, double Cost, int Start, int Months, string Reason) QuoteComponentContract(
        IndustryHardwareProduct model, bool memory, int monthly, string region, double cash
#if DEBUG
        , Action<object> observe = null
#endif
        )
    {
        int months = HardwareEngineeringBalance.Int("f13ComponentContractMonths");
        string rejection = model == null ? "no_model" : model.Retired ? "retired" : model.Runout ? "runout" :
            monthly <= 0 ? "no_requested_units" : !memory && model.Blueprint.Medium == IndustryMedium.Digital ? "digital_media" :
            model.F13Components.Contracts.Any(c => c.Memory == memory) ? "existing_contract" : null;
        if (rejection != null) {
#if DEBUG
            observe?.Invoke(new { firstReject = rejection });
#endif
            return (false, 0, 0, months, Loc.Tr("fix.f13.invalid"));
        }
        double index = EconomyQuote(region, memory ? WorldEconomy.Product.Chips : WorldEconomy.Product.Devices);
        double rate = HardwareEngineeringBalance.Get("f13ComponentReservationFee");
        double fee = (double)monthly * months * Math.Max(1, index) * rate;
        bool allowed = cash >= fee;
#if DEBUG
        observe?.Invoke(new { index, rate, firstReject = allowed ? null : "quote_cash_limit" });
#endif
        return (allowed, fee, GameMonth + 1, months, allowed ? "" : Loc.Tr("fix.f13.cash"));
    }

    private bool SignComponentContract(IndustryHardwareProduct model, bool memory, int monthly, string region, double cash, Func<double, bool> pay
#if DEBUG
        , Action<object> observe = null
#endif
        )
    {
#if DEBUG
        object pricing = null;
        var quote = QuoteComponentContract(model, memory, monthly, region, cash, observe == null ? null : data => pricing = data);
#else
        var quote = QuoteComponentContract(model, memory, monthly, region, cash);
#endif
        bool? paid = quote.Allowed ? pay(quote.Cost) : null;
#if DEBUG
        observe?.Invoke(new { pricing, cash, quote.Allowed, quote.Cost, quote.Start, quote.Months,
            paymentAccepted = paid, paymentReject = paid == false ? "payment_denied" : null });
#endif
        if (paid != true) return false;
        model.F13Components.Contracts.Add(new(memory, monthly, quote.Start, quote.Months, quote.Cost));
        return true;
    }

    internal (bool Allowed, double Cost, int Start, int Months, string Reason) PreviewHardwareComponentContract(int id, bool memory, int monthly) =>
        QuoteComponentContract(Hardware.Products.Find(p => p.Id == id), memory, monthly, EngineeringFabRegion, _res.Money);

    private bool PayPlayerComponentReservation(IndustryHardwareProduct model, double amount)
    {
        if (!HardwareSpend(amount, "production", model.Name)) return false;
        Empire.PendingOpex += amount;
        return true;
    }

    internal bool SignHardwareComponentContract(int id, bool memory, int monthly)
    {
        var model = Hardware.Products.Find(p => p.Id == id);
        return SignComponentContract(model, memory, monthly, EngineeringFabRegion, _res.Money, amount => PayPlayerComponentReservation(model, amount));
    }

    internal bool SetHardwareComponentAutomation(int id, bool enabled)
    {
        var model = Hardware.Products.Find(p => p.Id == id && !p.Retired && !p.Runout);
        if (model == null) return false;
        model.F13Components.AutoReplenish = enabled;
        return true;
    }

    private void BalanceAssemblySupply(IndustryHardwareProduct model, string region, IndustryRivalFirm firm = null, AIStudio studio = null)
    {
        var book = model.F13Components;
        if (firm == null && !book.AutoReplenish) return;
#if DEBUG
        string annualId = firm == null ? null : TracedAnnualFactory(firm);
#endif
        var models = firm == null ? Hardware.Products : firm.Manufacturing.Models;
        foreach (bool memory in new[] { true, false }) {
            int missing = Math.Max(0, book.Desired - book.Stock(memory));
#if DEBUG
            int initialMissing = missing;
            var opening = annualId == null ? null : AnnualComponentStock(book);
#endif
            foreach (var source in models.OrderBy(p => p.Id)) {
                int units = Math.Min(missing, TransferableAssemblyStock(source, model, memory, firm != null && source.Id != firm.ModelQuarter + 1));
                if (units <= 0) continue;
                MoveAssemblyStock(source, model, memory, units);
                missing -= units;
                if (missing == 0) break;
            }
#if DEBUG
            object purchase = null;
#endif
            bool signed = missing != 0 && SignComponentContract(model, memory, missing, region, studio?.Money ?? _res.Money,
                amount => studio == null ? PayPlayerComponentReservation(model, amount) : PayFactory(studio, amount)
#if DEBUG
                , annualId == null ? null : data => purchase = data
#endif
                );
#if DEBUG
            if (annualId != null) TraceAnnualFactory(annualId, model.Id, "component-purchase", new {
                region, memory, opening, initialMissing, requested = missing, transferred = initialMissing - missing,
                noQuoteReason = missing == 0 ? "no_requested_units" : null,
                supplierAvailability = "not_checked_by_component_contract", purchase, signed,
                after = AnnualComponentStock(book), walletAfter = studio?.Wallet.Available });
#endif
        }
    }

    internal (bool Allowed, double Cost, int OnlineMonth, string Reason) PreviewHardwareLine(int process, int existingLine = 0)
    {
        var line = existingLine == 0 ? null : Hardware.Lines.Find(l => l.CapitalId == existingLine);
        if (process < 1 || process > HardwareLimits.Process ||
            (existingLine == 0 ? !HardwareWorkshopReady || HardwareDateChoiceNeeded : line == null || line.Process >= process || GameMonth < line.RetoolUntil))
            return (false, 0, 0, Loc.Tr("fix.f13.invalid"));
        double cost = existingLine == 0 ? HardwareLinePrice(process) : IndustryHardwareFactory.LinePrice(0, process) * .36;
        int due = GameMonth + HardwareEngineeringBalance.Int(existingLine == 0 ? "f13LineBuildMonths" : "f13NodeInstallMonths");
        return (_res.Money >= cost, cost, due, _res.Money >= cost ? "" : Loc.Tr("fix.f13.cash"));
    }

    internal bool ScheduleHardwareLine(int process, int existingLine = 0)
    {
        if (!PreviewHardwareLine(process, existingLine).Allowed) return false;
        return existingLine == 0 ? BuyHardwareLine(process) : UpgradeHardwareLine(Hardware.Lines.First(l => l.CapitalId == existingLine), process);
    }

    internal (bool Allowed, double Cost, int TargetMonths, int Memory, int Media, string Reason) PreviewHardwareComponentBuffer(int id, int months)
    {
        var p = Hardware.Products.Find(m => m.Id == id && !m.Retired && !m.Runout);
        if (p == null || months is < 1 or > 3) return (false, 0, 0, 0, 0, Loc.Tr("fix.f13.invalid"));
        return (true, 0, months, p.F13Components.Memory, p.F13Components.Media, "");
    }

    internal bool SetHardwareComponentBuffer(int id, int months)
    {
        if (!PreviewHardwareComponentBuffer(id, months).Allowed) return false;
        Hardware.Products.Find(p => p.Id == id).F13Components.TargetMonths = months;
        return true;
    }
}
