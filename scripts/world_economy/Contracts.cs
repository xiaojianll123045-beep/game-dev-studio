using System;
using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace WorldEconomy;

internal enum Area { NA, EU, EA, EM, AU, CAM, CAR, SAM, SEA, SAS, CAS, WAS, NAF, EAF, WAF, MAF, SAF }
internal enum Product { Chips, Devices, Games }
internal enum Transmission { Credit, EnergySupply, DeliverableCapacity, OnsiteDemand, TradeAccess }
internal enum Factor { ElectricityKwh, FuelMwh, LaborHours, LandM2, LeaseM2Month }
internal enum Imbalance { ExcessCapacity, CreditDefaults, OfficeVacancy, Recession, Shakeout }

// Service month 1 is January of the origin year. The next quote is published only after close.
internal sealed record VoucherId(int Close, string Actor, string Business, string Document, int Line = 0);
internal sealed record Voucher(VoucherId Id, Area Area, Entry Entry);
[JsonPolymorphic(TypeDiscriminatorPropertyName = "entry")]
[JsonDerivedType(typeof(Goods), "goods")]
[JsonDerivedType(typeof(FabActivity), "fab-activity")]
[JsonDerivedType(typeof(ContractFoundryStart), "contract-foundry-start")]
[JsonDerivedType(typeof(Sale), "sale")]
[JsonDerivedType(typeof(Credit), "principal")]
[JsonDerivedType(typeof(BilledPrincipal), "billed-principal-balance")]
[JsonDerivedType(typeof(FactorBill), "factor")]
[JsonDerivedType(typeof(ImportClearance), "import")]
[JsonDerivedType(typeof(Activity), "activity")]
[JsonDerivedType(typeof(CompanyAccounts), "accounts")]
[JsonDerivedType(typeof(WideCompanyAccounts), "wide-accounts")]
internal abstract record Entry;
// Available capacity and finished units are period flows. Receipts are arrivals, never orders in transit.
internal sealed record Goods(Product Product, long Capacity, long Made, long Arrived = 0, long Scrapped = 0, decimal? ArrivalUnitMonths = null, long BoundaryIn = 0, long BoundaryOut = 0) : Entry;
// Physical starts and occupied leased slots are observations from the capacity owner's region.
internal sealed record FabActivity(long Capacity, long Made, long LeasedOut) : Entry, IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized() => FabClose.ValidateSaved(Capacity, Made, LeasedOut);
}
// Supplier and customer model are the voucher actor and document. Capacity is unobserved.
internal sealed record ContractFoundryStart(int Process, int Units, double WaferStarts) : Entry, IJsonOnDeserialized
{
    [JsonIgnore] internal bool Valid => Process is >= 1 and <= 8 && Units > 0 && double.IsFinite(WaferStarts) && WaferStarts > 0;
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (!Valid) throw new System.Text.Json.JsonException("Invalid saved contract foundry start");
    }
}
// Orders are qualified orders before rationing. Gross is consumer spending after refunds, with taxes included.
internal sealed record Sale(Product Product, long Orders, long Units, decimal Gross) : Entry
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Intermediate { get; init; }
    // Free access is market activity. Blended monetization has no household-payment receipt.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UnclassifiedFinalUse { get; init; }
    // Stable matched-price stratum: edition/model and transaction channel, not voucher sequence.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string PriceItem { get; init; }
    // Observed ticket before invoice rounding. The journal still posts the settled gross.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? TicketPrice { get; init; }
    internal bool CountsAsFinalConsumption => !Intermediate && !UnclassifiedFinalUse;
}
internal sealed record FactorBill(Factor Factor, decimal Quantity, decimal Gross) : Entry;
// Foreign invoice and converted customs value are before duties. Buyer settlement includes fees and carriage.
internal sealed record ImportClearance(Area Origin, Product Product, string Currency, long Requested, long Cleared,
    decimal ForeignInvoice, decimal CustomsValue, decimal Duty, decimal Freight, decimal BuyerPaid) : Entry;
internal sealed record FactorPrice(Factor Factor, decimal Quantity, decimal Gross, decimal? UnitPrice);
internal sealed record TradeClose(Area Origin, Product Product, string Currency, long Requested, long Cleared,
    decimal? BasePerForeign, decimal? DutyRate, decimal? RestrictedShare, decimal LandedCost);
internal sealed record Credit(decimal Drawn, decimal Repaid, decimal WrittenOff, decimal Due,
    decimal Accelerated = 0, decimal Prepaid = 0, decimal Converted = 0, bool ContractBasis = false) : Entry
{
    internal static Credit Book(decimal drawn = 0, decimal repaid = 0, decimal loss = 0, decimal due = 0,
        decimal accelerated = 0, decimal prepaid = 0, decimal converted = 0) =>
        new(drawn, repaid, loss, due, accelerated, prepaid, converted, true);
}
internal sealed record BilledPrincipal(decimal Outstanding) : Entry;
internal sealed record CreditBreakdown(decimal ScheduledDue, decimal Accelerated, decimal Prepaid, decimal Converted,
    decimal ClosingBilled, decimal? DefaultExposure, decimal LegacyDue);
internal sealed record Activity(int Hires = 0, int Layoffs = 0, int Opened = 0, int Exited = 0,
    decimal BuiltArea = 0, decimal RemovedArea = 0, decimal LetArea = 0, decimal ReturnedArea = 0,
    decimal NominalValueAdded = 0, decimal ConstantPriceValueAdded = 0, int? ClosedFirms = null) : Entry;
// Cross-check only. A company statement can cover many markets and must never become a product sale.
internal sealed record CompanyAccounts(decimal Opening, decimal Closing, decimal Receipts, decimal Payments,
    decimal Debt, decimal Capex, decimal Profit, decimal Interest) : Entry;
internal sealed record WideCompanyAccounts(double Opening, double Closing, double Receipts, double Payments,
    double Debt, double Capex, double Profit, double Interest, string ExactClosing) : Entry;
internal sealed record Sector(Product Product, decimal BasePrice, decimal Quote, bool Stocked, bool FinalConsumption, long Stock);
internal sealed record Pressure(Imbalance Kind, decimal Memory = 0, int? Began = null, decimal Peak = 0);
internal sealed record B12PriceObservation(int Month, decimal Index);
internal sealed record Region(Area Area, ImmutableArray<Sector> Sectors, long Workforce, long Employed,
    long Firms, decimal Debt, decimal FloorArea, decimal Occupied, decimal RentIndex, decimal Confidence,
    decimal? NominalOutput, decimal? RealOutput, decimal? RealConsumption, decimal? Basket, ImmutableArray<Pressure> Pressures, decimal PriorCreditExpansion = 0)
{
    public decimal ImportPressure { get; init; }
    public decimal? MonetaryPolicyRate { get; init; }
    public decimal? ExpectedInflation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public B12PriceObservation B12BasketAnchor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public MatchedRetailBasket RetailBasket { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RegionalMacroSeed MacroSeed { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public decimal? OpeningUnemployment { get; init; }
    public decimal NominalIncomeMultiplier { get; init; } = 1;
    public decimal RealIncomeMultiplier { get; init; } = 1;
    public int? Jobseekers { get; init; }
    public decimal WageMultiplier { get; init; } = 1;
    public decimal EnergyPriceMultiplier { get; init; } = 1;
    public decimal OnsiteDemandMultiplier { get; init; } = 1;
}
internal sealed record World(int OriginYear, int Closed, ulong Seed, ImmutableArray<Region> Regions)
{
    public ImmutableArray<string> AppliedExternalIds { get; init; } = [];
    public ImmutableArray<EconomyIncident> Incidents { get; init; } = [];
}
// The caller attests complete coverage for each initialized region/sector, including observed zero flows.
internal sealed record Envelope(Area Area, bool Complete, ImmutableDictionary<string, decimal> EventExposure);
internal sealed record ExternalEvent(string Id, DateOnly Effective, Area Origin, decimal Impulse, Transmission Channel = Transmission.Credit, int DurationMonths = 1)
{
    internal decimal RemainingImpulse(int year, int month)
    {
        long elapsed = ((long)year - Effective.Year) * 12 + month - Effective.Month;
        return elapsed >= 0 && elapsed < DurationMonths ? Impulse * (DurationMonths - elapsed) / DurationMonths : 0;
    }
}
internal sealed record SectorClose(Sector Next, long Opening, long Capacity, long Made, long Arrived, long Scrapped,
    long Orders, long Sold, decimal Gross, decimal OpeningQuote, decimal? PaidPrice, decimal? Utilization,
    long Unfilled, decimal? BacklogMonths, decimal? ObservedLeadMonths, decimal PriceChange, long BoundaryIn, long BoundaryOut);
internal sealed record FabClose(long Capacity, long Made, long LeasedOut) : IJsonOnDeserialized
{
    public decimal? Utilization => EconomyClose.Ratio((decimal)Made + LeasedOut, Capacity);
    internal static bool Valid(long capacity, long made, long leasedOut) =>
        made >= 0 && made <= capacity && leasedOut >= 0 && leasedOut <= capacity - made;
    internal static void ValidateSaved(long capacity, long made, long leasedOut)
    {
        if (!Valid(capacity, made, leasedOut)) throw new System.Text.Json.JsonException("Invalid saved fab counts");
    }
    void IJsonOnDeserialized.OnDeserialized() => ValidateSaved(Capacity, Made, LeasedOut);
}
internal sealed record CrisisClose(Pressure Next, decimal? Signal, string Transition, int? EpisodeStart, decimal EpisodePeak);
internal sealed record RegionalClose(Region Next, ImmutableArray<SectorClose> Markets, ImmutableArray<CrisisClose> Crises,
    decimal Drawn, decimal Repaid, decimal WrittenOff, decimal Due, decimal? DefaultRate, decimal? Vacancy,
    decimal? Unemployment, decimal NominalOutput, decimal? Growth, decimal NominalConsumption,
    decimal RealConsumption, decimal? Inflation, decimal CreditEase, decimal NextAnnualLoanRate,
    decimal ExternalCreditStress, decimal PublishedLeadingIndex, ImmutableArray<FactorPrice> Factors, ImmutableArray<TradeClose> Trade, ImmutableArray<decimal> ExternalStressByChannel)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FabClose Fab { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public CreditBreakdown CreditBook { get; init; }
    // The paid electricity quote already includes the multiplier used during service.
    public decimal BilledEnergyMultiplier { get; init; } = 1;
    public int MatchedRetailItems { get; init; }
}
internal sealed record MonthClose(World Next, ImmutableArray<RegionalClose> Regions, ImmutableArray<string> ExternalIds,
    ImmutableArray<Voucher> Applied, ImmutableArray<ExternalEvent> Facts)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SoftwareExpenditurePublication SoftwareExpenditure { get; init; }
}
