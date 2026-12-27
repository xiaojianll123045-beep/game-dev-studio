using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;

public enum IndustryChipKind { FlagshipCpu, Coprocessor, Graphics, Soc }
public enum IndustryInstructionSetMode { New, PreviousGeneration, PublicCompatible, LicensedImplementation, LicensedCore }
public enum IndustryHardwareAiType { Platform, Technology, Content, Other }

public sealed record IndustryChipArchitecture(string Id, int Complexity, bool Risc);
public sealed record IndustryInstructionSetDesign(string Id, IndustryInstructionSetMode Mode, double Difference = 0)
{
    public string CoreId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public IsaExtension Extensions { get; init; }
}
public sealed record IndustryChipSpec(string Id, string Name, string OwnerId, IndustryChipKind Kind,
    IndustryChipArchitecture Architecture, IndustryInstructionSetDesign InstructionSet, int Process, bool SellExternally = false)
{
    public int FirstBatchWafers { get; init; }
    public IndustryBid FoundryBid { get; init; }
    public bool AllowFoundry { get; init; } = true;
    public IndustryChipManufacturing? Manufacturing { get; init; }
    public bool Binning { get; init; }
    public int? MaskIndex { get; init; }
    public int FabTier { get; init; }
    public int Redundancy { get; init; }
    public int Frequency { get; init; } = 1;
    public bool Chiplet { get; init; }
    public IndustryAccelerator? Accelerator { get; init; }
}

public sealed class IndustryChipProject
{
    private IndustryChipSpec spec;
    public IndustryChipSpec Spec { get => spec; init => spec = value; }
    internal void TransferTo(string owner) => spec = spec with { OwnerId = owner };
    [JsonIgnore] public string Id => Spec.Id;
    [JsonIgnore] public double ArchitecturePersonYears => IndustryHardwareDevelopmentState.ChipDesignPersonYears(Spec.Kind, Spec.Process) *
        (Spec.InstructionSet.Mode == IndustryInstructionSetMode.LicensedCore ? F15ChipRules.Balance.CoreWorkShare : 1);
    [JsonIgnore] public double InstructionSetPersonYears => IndustryHardwareDevelopmentState.InstructionSetPersonYears(Spec.InstructionSet);
    [JsonIgnore] public double DesignPersonYears => ArchitecturePersonYears + InstructionSetPersonYears;
    public double ArchitectureWork { get; set; }
    public double InstructionSetWork { get; set; }
    [JsonIgnore] public double RemainingPersonYears => Math.Max(0, ArchitecturePersonYears - ArchitectureWork) +
        Math.Max(0, InstructionSetPersonYears - InstructionSetWork);
    public int? TapeoutDueMonth { get; set; }
    public int ValidationRounds { get; set; }
    public int? ValidationDueMonth { get; set; }
    public bool TapeoutPassed { get; set; }
    public int MaskRevision { get; set; }
    public double MaskSpent { get; set; }
    public int? PublishedMonth { get; set; }
    public int? ProductionStartMonth { get; set; }
    public IndustryHardwareProduct Stock { get; set; }
    public IndustryChipSupplyTerms SupplyTerms { get; set; }
    public IndustryChipPolicy ProductionPolicy { get; set; }
    public double? InitialWaferStarts { get; set; }

    internal IndustryChipPolicy OperatingPolicy => ProductionPolicy ?? new(Spec.Manufacturing ??
        (Spec.AllowFoundry ? IndustryChipManufacturing.OwnThenFoundry : IndustryChipManufacturing.OwnOnly), Spec.SellExternally, Spec.FoundryBid);
    internal double InitialWafersRemaining => InitialWaferStarts is double started ? Math.Max(0, Spec.FirstBatchWafers - started) :
        ProductionStartMonth.HasValue ? 0 : Spec.FirstBatchWafers;

    public void AdvanceDesign(double personYears)
    {
        if (!double.IsFinite(personYears) || personYears <= 0) return;
        double architecture = Math.Min(personYears, ArchitecturePersonYears - ArchitectureWork);
        AdvanceArchitecture(architecture);
        AdvanceInstructionSet(personYears - architecture);
    }

    public void AdvanceArchitecture(double personYears)
    {
        if (double.IsFinite(personYears) && personYears > 0)
            ArchitectureWork = Math.Min(ArchitecturePersonYears, ArchitectureWork + personYears);
    }

    public void AdvanceInstructionSet(double personYears)
    {
        if (double.IsFinite(personYears) && personYears > 0)
            InstructionSetWork = Math.Min(InstructionSetPersonYears, InstructionSetWork + personYears);
    }

    // The roll is sampled once per paid mask and the outcome survives saving and loading.
    public bool TryTapeout(int month, int leadMonths, double eda, double formal, double roll,
        Func<double, bool> pay, double multiplier = 1)
    {
        if (month < 0 || leadMonths <= 0 || leadMonths > int.MaxValue - month || RemainingPersonYears > 0 ||
            PublishedMonth.HasValue || TapeoutDueMonth.HasValue || !double.IsFinite(eda) || !double.IsFinite(formal) ||
            !double.IsFinite(multiplier) || multiplier < 0 || !(roll >= 0 && roll < 1)) return false;
        double cost = IndustryHardwareDevelopmentState.MaskCost(Spec.Process);
        if (!pay(cost)) return false;
        MaskRevision++;
        MaskSpent += cost;
        TapeoutDueMonth = month + leadMonths;
        TapeoutPassed = roll >= Math.Clamp(IndustryHardwareDevelopmentState.MaskFailure(Spec.Architecture.Complexity,
            eda, formal, MaskRevision) * multiplier, 0, 1);
        return true;
    }

    public void AdvanceTapeout(int month)
    {
        if (TapeoutDueMonth is not int due || due > month) return;
        TapeoutDueMonth = null;
        if (TapeoutPassed) PublishedMonth = due;
    }

    public bool MaySupply(string buyerId, bool licenseGranted, bool existingContract = false) => PublishedMonth.HasValue &&
        (buyerId == Spec.OwnerId || (OperatingPolicy.SellExternally || existingContract) && licenseGranted);
}

public sealed class IndustrySystemDesignProject
{
    public string Id { get; init; }
    private string ownerId;
    public string OwnerId { get => ownerId; init => ownerId = value; }
    internal void TransferTo(string owner) => ownerId = owner;
    public string Name { get; init; }
    public IndustryHardwareBlueprint Blueprint { get; init; }
    public int FirstBatch { get; init; }
    public double WorkDone { get; set; }
    public int? ProductId { get; set; }
    [JsonIgnore] public double RemainingPersonYears => Math.Max(0,
        IndustryHardwareDevelopmentState.SystemDesignPersonYears(Blueprint.Form) - WorkDone);

    public void AdvanceDesign(double personYears)
    {
        if (double.IsFinite(personYears) && personYears > 0)
            WorkDone = Math.Min(IndustryHardwareDevelopmentState.SystemDesignPersonYears(Blueprint.Form), WorkDone + personYears);
    }
}

public enum IndustryChipAllocationPriority { Contract, Flagship, Slim, Spot }
public enum IndustryChipSupplyStatus { Filled, CapacityCut, LicenseRefused, Unavailable, Unfunded }

public sealed record IndustryChipOrder(string Id, string BuyerId, string ChipId, int Units,
    IndustryChipAllocationPriority Priority, int ContractUnits, double Relationship, double UnitPrice, int DeliveryMonth = 0)
{
    public string AllocationId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool B08CutChip { get; init; }
}
public sealed record IndustryChipSupplyReceipt(int Month, string OrderId, string ChipId, string SupplierId,
    int Requested, int Delivered, IndustryChipSupplyStatus Status);
public sealed record IndustryPreloadRoyalty(string BatchId, string BuyerId, string SupplierId, string ProductName, double Amount)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string ProductId { get; init; }
}
public sealed record IndustryFoundryReduction(int Month, int ProductId, string SupplierId, int CutUnits)
{
    public string ChipId { get; init; }
}
public sealed partial record IndustryHardwareSystemSale(int Month, string SystemId, int MajorVersion, string HardwareId,
    IndustryDevice Form, string Region, long Units, double Performance, int? OsInstallMonth = null, string EnterpriseAgreementId = null)
{
    public string HardwareOwner { get; init; }
    public double? MemoryMb { get; init; }
}
public sealed record IndustryHardwareSystemMarket(double ActiveUnits, long NewUnits, double MeanPerformance);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FoundryInquiryPressureRow([property: JsonRequired] string Site,
    [property: JsonRequired] int Process, [property: JsonRequired] int VolumeBand, [property: JsonRequired] bool HighUtilization);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FoundryInquiryPressureSnapshot([property: JsonRequired] int ObservedMonth,
    [property: JsonRequired] ImmutableArray<FoundryInquiryPressureRow> Rows);

public sealed partial class IndustryHardwareDevelopmentState
{
    public List<IndustryChipProject> Chips { get; set; } = new();
    public List<IndustrySystemDesignProject> Systems { get; set; } = new();
    public List<IndustryChipOrder> Orders { get; set; } = new();
    public List<IndustryChipSupplyAgreement> ChipAgreements { get; set; } = new();
    public List<IndustryChipSale> ChipSales { get; set; } = new();
    public List<IndustryChipSupplyReceipt> LastSupply { get; set; } = new();
    public List<IndustryFoundryReduction> FoundryReductions { get; set; } = new();
    public Dictionary<string, double> F13ChipBasis { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> AllocatedChips { get; set; } = new(StringComparer.Ordinal);
    public List<IndustryHardwareSystemSale> HardwareSystemSales { get; set; } = new();
    public List<IndustryPreloadRoyalty> PreloadRoyaltiesDue { get; set; } = new();
    public int LastSupplyMonth { get; set; } = -1;

    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal ImmutableArray<FoundryInquiryPressureSnapshot>? FoundryInquiryPressure { get; private set; }

    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal ImmutableArray<FoundryPaidRevenueSnapshot>? FoundryPaidRevenue { get; private set; }

    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal ImmutableArray<FoundryOperatorEvidenceSnapshot>? FoundryOperatorEvidence { get; private set; }

    internal void CommitFoundryPaidRevenue(FoundryPaidRevenueSnapshot snapshot, FoundryOperatorEvidenceSnapshot operatorSnapshot)
    {
        var history = FoundryPaidRevenue ?? ImmutableArray<FoundryPaidRevenueSnapshot>.Empty;
        if (history.Length > 0 && snapshot.ObservedMonth <= history[^1].ObservedMonth) return;
        if (operatorSnapshot.ObservedMonth != snapshot.ObservedMonth)
            throw new ArgumentException("Foundry observations must commit for the same month", nameof(operatorSnapshot));
        var operatorHistory = FoundryOperatorEvidence ?? ImmutableArray<FoundryOperatorEvidenceSnapshot>.Empty;
        var nextOperatorHistory = operatorHistory.Length == 0
            ? ImmutableArray.Create(operatorSnapshot) : ImmutableArray.Create(operatorHistory[^1], operatorSnapshot);
        var nextPublicHistory = history.Length == 0
            ? ImmutableArray.Create(snapshot) : ImmutableArray.Create(history[^1], snapshot);
        FoundryPaidRevenue = nextPublicHistory;
        FoundryOperatorEvidence = nextOperatorHistory;
    }

    internal void SealFoundryInquiryPressure(int observedMonth, IEnumerable<FoundryInquiryPressureRow> rows)
    {
        if (observedMonth <= 0) throw new ArgumentOutOfRangeException(nameof(observedMonth));
        var history = FoundryInquiryPressure ?? ImmutableArray<FoundryInquiryPressureSnapshot>.Empty;
        // A repeated or late call must not replace a completed observation, even with an empty input.
        if (history.Length > 0 && observedMonth <= history[^1].ObservedMonth) return;

        ArgumentNullException.ThrowIfNull(rows);
        var byKey = new Dictionary<(string Site, int Process), FoundryInquiryPressureRow>();
        foreach (var row in rows) {
            if (!ValidFoundryInquiryPressureRow(row)) throw new ArgumentException("Invalid foundry inquiry pressure", nameof(rows));
            if (!byKey.TryAdd((row.Site, row.Process), row) && byKey[(row.Site, row.Process)] != row)
                throw new ArgumentException("Conflicting foundry inquiry pressure for the same site and process", nameof(rows));
        }
        var ordered = byKey.Values.OrderBy(row => row.Site, StringComparer.Ordinal).ThenBy(row => row.Process).ToImmutableArray();
        var snapshot = new FoundryInquiryPressureSnapshot(observedMonth, ordered);
        FoundryInquiryPressure = history.Length == 0
            ? ImmutableArray.Create(snapshot) : ImmutableArray.Create(history[^1], snapshot);
    }

    internal FoundryInquiryPressureSnapshot ReadPriorFoundryInquiryPressure(int visibleMonth)
    {
        if (visibleMonth <= 1 || FoundryInquiryPressure is not { } history) return null;
        foreach (var snapshot in history)
            if (snapshot.ObservedMonth == visibleMonth - 1) return snapshot;
        return null;
    }

    internal static bool ValidFoundryInquiryPressureRow(FoundryInquiryPressureRow row) =>
        row is { Process: >= 0 and <= 8, VolumeBand: >= 0 and <= 4 } && !string.IsNullOrWhiteSpace(row.Site) &&
        FoundryMarketRules.Config.Value.Offers.Any(offer => string.Equals(offer.Id, row.Site, StringComparison.Ordinal));

    internal bool ValidChipSpec(IndustryChipSpec spec, int maxProcess) =>
        !(spec?.Architecture == null || spec.InstructionSet == null || string.IsNullOrWhiteSpace(spec.Id) ||
            string.IsNullOrWhiteSpace(spec.Name) || string.IsNullOrWhiteSpace(spec.OwnerId) ||
            string.IsNullOrWhiteSpace(spec.Architecture.Id) || string.IsNullOrWhiteSpace(spec.InstructionSet.Id) ||
            spec.Architecture.Complexity is < 0 or > 3 || spec.Process is < 1 or > 8 || spec.Process > maxProcess ||
            !Enum.IsDefined(spec.Kind) || !Enum.IsDefined(spec.InstructionSet.Mode) || !Enum.IsDefined(spec.FoundryBid) ||
            spec.Accelerator is { } accelerator && !Enum.IsDefined(accelerator) || spec.Name.Trim().Length > 60 || spec.FirstBatchWafers < 0 || spec.Manufacturing is { } route && !Enum.IsDefined(route) || spec.FabTier is < 0 or > 3 || spec.Redundancy is < 0 or > 3 || spec.Frequency is < 0 or > 2 ||
            spec.MaskIndex is int mask && (spec.Process < 2 || mask <= HardwareEngineeringBalance.DefaultMaskIndex(spec.Process - 1) ||
                mask >= HardwareEngineeringBalance.DefaultMaskIndex(spec.Process)) ||
            !double.IsFinite(spec.InstructionSet.Difference) || spec.InstructionSet.Difference is < 0 or > 1 ||
            !TechIsaRules.ValidExtensions(spec.InstructionSet.Extensions) ||
            (spec.InstructionSet.Extensions & IsaExtension.Vector) != 0 && spec.Architecture.Complexity < 2 ||
            (spec.InstructionSet.Extensions & IsaExtension.Crypto) != 0 && spec.Architecture.Complexity < 3 ||
            Chips.Any(p => p.Id == spec.Id));

    public IndustryChipProject TryStartChip(IndustryChipSpec spec, int maxProcess, int year = 0, int month = int.MaxValue)
    {
        if (!ValidChipSpec(spec, maxProcess) || !ValidInstructionSet(spec, year, month)) return null;
        var project = new IndustryChipProject { Spec = spec };
        Chips.Add(project);
        return project;
    }

    // Numeric v1 §3.5. Architecture implementation and ISA design are separate work estimates.
    public static double ChipDesignPersonYears(IndustryChipKind kind, int process) => 20 * Math.Pow(1.6, process - 1) * (kind switch {
        IndustryChipKind.Coprocessor => .5, IndustryChipKind.Graphics or IndustryChipKind.Soc => 2, _ => 4
    });
    public static double InstructionSetPersonYears(IndustryInstructionSetDesign isa) => (isa.Mode switch {
        IndustryInstructionSetMode.New => 150, IndustryInstructionSetMode.PreviousGeneration or IndustryInstructionSetMode.LicensedCore => 5,
        _ => 20 + 60 * Math.Clamp(isa.Difference, 0, 1)
    }) + (isa.Mode == IndustryInstructionSetMode.LicensedCore ? 0 : 5 * TechIsaRules.ExtensionCount(isa.Extensions));
    public static double MaskCost(int process) => 200_000 * Math.Pow(3, process - 1);
    public static double MaskFailure(int complexity, double eda, double formal, int revision = 1) =>
        F15ChipRules.MaskFailure(complexity, eda, formal, revision);
    public static double SystemDesignPersonYears(IndustryDevice form, double chipPersonYears = 0) => 8 * (form switch {
        IndustryDevice.Peripheral => .3, IndustryDevice.Arcade => .5, IndustryDevice.Handheld => .8,
        IndustryDevice.Touch => 1.2, IndustryDevice.BaseStation => 2.5, _ => 1
    }) + Math.Max(0, chipPersonYears);
    public static double YieldMultiplier(double verifiedWafers) => .5 + .5 * (1 - Math.Pow(.4, Math.Max(0, verifiedWafers)));
    public static double PreviousNodeCost(double previousNodeCost, double frontierCost, int monthsSinceFrontier) =>
        previousNodeCost <= frontierCost ? previousNodeCost : frontierCost + (previousNodeCost - frontierCost) * Math.Pow(.97, Math.Max(0, monthsSinceFrontier));

    // Numeric v1 §1.5. The language project supplies the difference to a supported ISA.
    public static double BackendPersonYears(double firstVersionPersonYears, double difference) =>
        Math.Max(0, firstVersionPersonYears) * (.05 + .25 * Math.Clamp(difference, 0, 1));
    public bool RequiresAssembly(string chipId, Func<string, bool> supportsInstructionSet)
    {
        var chip = Chips.Find(p => p.Id == chipId);
        return chip != null && (!chip.PublishedMonth.HasValue || !supportsInstructionSet(chip.Spec.InstructionSet.Id));
    }

    // Numeric v1 §3.6. Use the equation and its scale H. The prose example's +22 units contradicts it.
    public static double AdaptationWeight(long units, double regionalInstalled, bool driver = false)
    {
        double threshold = Math.Max(driver ? 5_000 : 2_000, .005 * regionalInstalled);
        return units <= threshold ? 0 : 1 - Math.Exp(-(units - threshold) / ((driver ? 10 : 20) * threshold));
    }
    public static double AdaptationWillingness(long units, double regionalInstalled, double openness, double royaltyRate,
        double toolsScore, double compilerMaturity, int firstPartyExclusives, double pressureFactor) =>
        F05PlatformEconomics.Willingness(GameManager.PlatformEcologyRules, units, regionalInstalled, openness,
            royaltyRate, toolsScore, compilerMaturity, firstPartyExclusives, pressureFactor);
    public static int AdaptationDecisionThreshold(IndustryHardwareAiType type) => type switch {
        IndustryHardwareAiType.Platform => 20, IndustryHardwareAiType.Technology => 35, _ => 50
    };
    public static double DriverWillingness(long osInstalled, double regionalInstalled, IndustryHardwareAiType type) =>
        AdaptationWeight(osInstalled, regionalInstalled, driver: true) * (type switch {
            IndustryHardwareAiType.Platform => 1, IndustryHardwareAiType.Technology => .8,
            IndustryHardwareAiType.Content => .3, _ => .1
        });

    public bool PlaceOrder(IndustryChipOrder order)
    {
        if (order == null || string.IsNullOrWhiteSpace(order.Id) || string.IsNullOrWhiteSpace(order.BuyerId) ||
            order.Units <= 0 || order.ContractUnits < 0 || order.DeliveryMonth < 0 || !double.IsFinite(order.Relationship) ||
            !double.IsFinite(order.UnitPrice) || order.UnitPrice < 0 || !double.IsFinite(order.Units * order.UnitPrice) ||
            order.B08CutChip && (order.ContractUnits > 0 || order.Priority == IndustryChipAllocationPriority.Contract) ||
            !Enum.IsDefined(order.Priority) || Orders.Any(o => o.Id == order.Id) || !Chips.Any(p => p.Id == order.ChipId)) return false;
        Orders.Add(order);
        return true;
    }

    internal double ConsumeAllocation(string orderId, int used, double legacyUnit = 0)
    {
        if (used <= 0) return 0;
        int opening = AllocatedChips.GetValueOrDefault(orderId);
        int remaining = opening - used;
        if (remaining < 0) throw new InvalidOperationException("Assembly used chips outside its allocation");
        double basis = F13ChipBasis.GetValueOrDefault(orderId, opening * legacyUnit);
        double transferred = basis * used / opening;
        if (remaining == 0) {
            AllocatedChips.Remove(orderId);
            F13ChipBasis.Remove(orderId);
        } else {
            AllocatedChips[orderId] = remaining;
            F13ChipBasis[orderId] = basis - transferred;
        }
        return transferred;
    }

    internal IndustryChipOrder[] PrioritizedOrders(int month) => Orders.Where(o => o.DeliveryMonth <= month)
        .OrderBy(o => o.Priority).ThenByDescending(o => o.ContractUnits)
        .ThenByDescending(o => o.Relationship).ThenBy(o => o.Id, StringComparer.Ordinal).ToArray();

    // Every fulfilled chip moves once from the supplier's inventory to an order-specific assembly buffer.
    public void CloseSupply(int month, Func<IndustryChipProject, IndustryChipOrder, bool> license,
        Func<IndustryChipProject, IndustryChipOrder, double, bool> settlePayment) =>
        CloseSupply(month, license, (chip, order, quoted) => settlePayment(chip, order, quoted) ? quoted : null, null, null);

    internal void CloseSupply(int month, Func<IndustryChipProject, IndustryChipOrder, bool> license,
        Func<IndustryChipProject, IndustryChipOrder, double, double?> settleInvoice,
        Action<IndustryChipProject, IndustryChipOrder, IndustryChipSupplyReceipt> observe,
        Func<IndustryChipProject, IndustryChipOrder, bool> mandatoryAccess)
    {
        if (month <= LastSupplyMonth) return;
        LastSupplyMonth = month;
        LastSupply.Clear();
        foreach (var order in PrioritizedOrders(month)) {
            var chip = Chips.Find(p => p.Id == order.ChipId);
            int delivered = 0;
            var status = IndustryChipSupplyStatus.Unavailable;
            if (chip?.PublishedMonth is int published && published <= month) {
                status = IndustryChipSupplyStatus.LicenseRefused;
                if (chip.MaySupply(order.BuyerId, license(chip, order), order.ContractUnits > 0) || mandatoryAccess?.Invoke(chip, order) == true) {
                    string buffer = order.AllocationId ?? order.Id;
                    int quantity = Math.Min(order.Units, Math.Min(int.MaxValue - AllocatedChips.GetValueOrDefault(buffer),
                        Math.Max(0, (order.B08CutChip ? chip.Stock?.BinBook.Stock : chip.Stock?.Inventory) ?? 0)));
                    status = IndustryChipSupplyStatus.CapacityCut;
                    if (quantity > 0) {
                        status = IndustryChipSupplyStatus.Unfunded;
                        double quoted = quantity * order.UnitPrice;
                        if (settleInvoice(chip, order, quoted) is double paid) {
                            double manufacturing = order.B08CutChip ? chip.Stock.BinBook.B08ReleaseChipStock(month, quantity, paid) :
                                quantity * FixF14ChipTrade.StockBasis(chip.Stock);
                            bool inHouse = chip.Spec.OwnerId == order.BuyerId;
                            if (!inHouse) ChipSales.Add(new(month, chip.Id, chip.Spec.OwnerId,
                                order.BuyerId, quantity, order.UnitPrice, manufacturing, order.Id)
                                { InvoiceTotal = paid != quoted ? paid : null, B08CutChip = order.B08CutChip });
                            int opening = AllocatedChips.GetValueOrDefault(buffer);
                            double basis = inHouse ? manufacturing : paid;
                            double legacyUnit = inHouse ? manufacturing / quantity : order.UnitPrice;
                            F13ChipBasis[buffer] = F13ChipBasis.GetValueOrDefault(buffer, opening * legacyUnit) + basis;
                            if (!order.B08CutChip) IndustryHardwareMarkets.RemoveStock(chip.Stock, quantity);
                            AllocatedChips[buffer] = opening + quantity;
                            delivered = quantity;
                            status = quantity < order.Units ? IndustryChipSupplyStatus.CapacityCut : IndustryChipSupplyStatus.Filled;
                        }
                    }
                }
            }
            var receipt = new IndustryChipSupplyReceipt(month, order.Id, order.ChipId, chip?.Spec.OwnerId, order.Units, delivered, status);
            LastSupply.Add(receipt);
            observe?.Invoke(chip, order, receipt);
        }
        Orders.RemoveAll(o => o.DeliveryMonth <= month);
    }
}
