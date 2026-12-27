using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record WorldTechRestorationOrder(string CompanyId, string TechId, int OrderedMonth,
    int DueMonth, float Fee, double FromGrade, int? CompletedMonth);

public sealed record WorldTechSoftwareSample(string CompanyId, int Number, int Month, string ReleaseId,
    SortedDictionary<string, double> Technologies);

public sealed record WorldTechReverseEngineeringPayment(string CompanyId, int Month, float Fee);

public partial class IndustryCampaignData
{
    // Missing in legacy saves. The detached load indexes orders already paid under the former format.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, WorldTechReverseEngineeringPayment> ReverseEngineeringPayments { get; set; }
    public int LastRivalReverseEngineeringQuarter { get; set; } = -1;
    public List<WorldTechRestorationOrder> RestorationOrders { get; set; } = new();
    public List<WorldTechSoftwareSample> SoftwareSamples { get; set; } = new();
}

public partial class GameManager
{
    private const string RestorationSource = "reverse_engineering_restoration";
    private const string SoftwareShipmentSource = "shipped_software";
    private sealed record ReverseEngineeringRules(float TeardownFee, int QuarterMonths, int TeardownMinimumQuarters,
        int TeardownQuarterVariants, double SoftwareGrade, float RestoreFeePerMissingShare, int RestoreMonthsPerMissingShare,
        double RivalPayrollReserveMonths, float RivalSoftwareTechScore);
    private static readonly Lazy<ReverseEngineeringRules> ReverseEngineeringBalance = new(() => {
        var rules = JsonSerializer.Deserialize<ReverseEngineeringRules>(Godot.FileAccess.GetFileAsString(
            "res://scripts/world_tech/reverse_engineering.json"), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return rules is { TeardownFee: > 0, QuarterMonths: > 0, TeardownMinimumQuarters: > 0, TeardownQuarterVariants: > 0,
            SoftwareGrade: > 0 and < 1, RestoreFeePerMissingShare: > 0, RestoreMonthsPerMissingShare: > 0,
            RivalPayrollReserveMonths: >= 0, RivalSoftwareTechScore: > 0 }
            ? rules : throw new JsonException("Invalid reverse-engineering rules");
    });

    private static string SoftwareShipmentReceiptId(int number) => FormattableString.Invariant($"software.shipment/{number}");
    private static string SampleReceiptId(string source, int sample, string kind) => kind == "software"
        ? SoftwareShipmentReceiptId(sample) : source == PlayerTechCompany
            ? PlayerHardwareShipmentReceiptId(sample) : ProductReceiptId(source, sample);

    private static string TeardownSampleReceiptId(WorldTechTeardownOrder order) => order.AcquiredHardwareSample
        ? PlayerHardwareShipmentReceiptId(order.ModelQuarter) : SampleReceiptId(order.SourceCompanyId, order.ModelQuarter, order.SourceKind);

    private static string TeardownReceiptId(WorldTechTeardownOrder order) => order.Buyer == null && order.SampleKind == null
        ? "teardown/" + ProductReceiptId(order.SourceCompanyId, order.ModelQuarter)
        : "teardown/" + order.CompanyId + "/" + TeardownSampleReceiptId(order);

    private static WorldTechEvidence TeardownEvidence(WorldTechTeardownOrder order, int month) =>
        new(order.TechId, order.CompanyId, WorldTechEvidenceKind.Acquisition, TeardownSource, month,
            TeardownReceiptId(order), order.SourceCompanyId, order.Grade);

    private static string RestorationReceiptId(WorldTechRestorationOrder order) =>
        FormattableString.Invariant($"restoration/{order.CompanyId}/{order.OrderedMonth}");

    private static string PaymentId(WorldTechTeardownOrder order) => TeardownReceiptId(order) + "/" + order.TechId;
    private static string PaymentId(WorldTechRestorationOrder order) => RestorationReceiptId(order) + "/" + order.TechId;

    private static WorldTechEvidence RestorationEvidence(WorldTechRestorationOrder order, int month) =>
        new(order.TechId, order.CompanyId, WorldTechEvidenceKind.Acquisition, RestorationSource, month,
            RestorationReceiptId(order), RestorationGrade: 1);

    private static bool IsShipmentReceipt(WorldTechEvidence row, string source, int month, string kind) =>
        row != null && row.Kind == WorldTechEvidenceKind.Actual && row.CompanyId == source && row.Month == month &&
        row.Source == (kind == "software" ? SoftwareShipmentSource : RivalProductSource);

    private WorldTechTeardownOrder QuoteRivalTeardown(IndustryRivalFirm firm, int quarter, string tech) =>
        firm != null && IndependentRival(firm) ? QuoteTeardown(PlayerTechCompany, RivalTechCompany(firm.Name), quarter, tech, "hardware") : null;

    private WorldTechTeardownOrder QuoteTeardown(string buyer, string seller, int sample, string tech, string kind)
    {
        if (!HasIndustryCampaign || buyer == seller || !ValidReverseEngineeringCompany(buyer) ||
            !ValidReverseEngineeringCompany(seller) || !CanQuoteTeardownTechnology(buyer, tech)) return null;
        return QuoteEligibleTeardown(buyer, seller, sample, tech, kind);
    }

    // Evidence grades are strictly positive (or default to 1). CanUse checks the same
    // receipt eligibility as UsableRestorationGrade and stops at the first usable receipt.
    private bool CanQuoteTeardownTechnology(string buyer, string tech) =>
        FreeReverseEngineeringSlots(buyer) > 0 && !string.IsNullOrWhiteSpace(tech) && WorldTechnology.IsAvailable(tech) && !WorldTechnology.CanUse(buyer, tech) &&
        !Industry.TeardownOrders.Any(o => o.CompanyId == buyer && o.TechId == tech);

    private WorldTechTeardownOrder QuoteEligibleTeardown(string buyer, string seller, int sample, string tech, string kind)
    {
        var rules = ReverseEngineeringBalance.Value;
        int first;
        double grade;
        if (kind == "software") {
            if (Industry.SoftwareSamples.Find(s => s.CompanyId == seller && s.Number == sample) is not {} release ||
                !release.Technologies.TryGetValue(tech, out double shippedGrade)) return null;
            first = release.Month;
            if (WorldTechnology.Receipt(tech, SoftwareShipmentReceiptId(sample)) is not {} softwareReceipt ||
                (softwareReceipt.RestorationGrade ?? 1) != shippedGrade) return null;
            grade = rules.SoftwareGrade;
        } else if (kind == "hardware") {
            IndustryHardwareBlueprint board;
            if (seller == PlayerTechCompany) {
                var product = Hardware.Products.Find(p => p.Id == sample);
                if (!TryPlayerTeardownSample(Industry, product, GameMonth, out first, out board)) return null;
            } else {
                var firm = MarketRivals.Firms.Find(f => RivalTechCompany(f.Name) == seller);
                if (firm == null || (buyer == PlayerTechCompany && !IndependentRival(firm)) ||
                    !HasRivalSample(firm, sample, GameMonth, out var sale, out board)) return null;
                first = sale.FirstShipment;
            }
            if (!ValidHardwareBlueprint(board) || !RivalProductTechnologies(board).Contains(tech, StringComparer.Ordinal)) return null;
            grade = RivalArchitectureVisibility(board, first);
        } else return null;
        return QuoteTeardownShipment(buyer, seller, sample, tech, kind, first, grade);
    }

    private WorldTechTeardownOrder QuoteTeardownShipment(string buyer, string seller, int sample, string tech, string kind, int first, double grade)
    {
        string receipt = SampleReceiptId(seller, sample, kind);
        if (first < 0 || first > GameMonth || WorldTechnology.Receipt(tech, receipt) is not {} shipment ||
            !IsShipmentReceipt(shipment, seller, first, kind)) return null;
        return TeardownOrderFromShipment(buyer, new(seller, sample, tech, kind, first, grade * (shipment.RestorationGrade ?? 1)));
    }

    private WorldTechTeardownOrder TeardownOrderFromShipment(string buyer, TeardownShipment sample)
    {
        var rules = ReverseEngineeringBalance.Value;
        string receipt = SampleReceiptId(sample.Seller, sample.Sample, sample.Kind);
        int quarter = GameMonth / rules.QuarterMonths;
        int months = rules.QuarterMonths * (rules.TeardownMinimumQuarters +
            RivalDraw(MarketRivals.Seed, quarter, receipt + "/" + buyer, rules.TeardownQuarterVariants));
        return new(sample.Seller, sample.Sample, sample.Tech, sample.FirstShipment, GameMonth, checked(GameMonth + months), rules.TeardownFee, sample.Grade, null) {
            Buyer = buyer == PlayerTechCompany ? null : buyer,
            SampleKind = sample.Kind == "hardware" ? null : sample.Kind
        };
    }

    internal WorldTechTeardownOrder[] ListWorldTechTeardownSamples() => !HasIndustryCampaign ? [] :
        ListRivalTeardownSamples().Concat(QuoteSoftwareTeardowns(PlayerTechCompany)).ToArray();

    private IEnumerable<WorldTechTeardownOrder> QuoteSoftwareTeardowns(string buyer)
    {
        if (!HasIndustryCampaign || !ValidReverseEngineeringCompany(buyer)) yield break;
        // Both callers consume the sequence before submitting any orders. Availability,
        // usable evidence and prior orders are invariant for one buyer/technology in that scan.
        var eligibility = new Dictionary<string, bool>(StringComparer.Ordinal);
        for (int index = Industry.SoftwareSamples.Count - 1; index >= 0; index--) {
            var sample = Industry.SoftwareSamples[index];
            if (sample.CompanyId == buyer || !ValidReverseEngineeringCompany(sample.CompanyId)) continue;
            foreach (string tech in sample.Technologies.Keys) {
                if (!eligibility.TryGetValue(tech, out bool eligible)) {
                    eligible = CanQuoteTeardownTechnology(buyer, tech);
                    eligibility.Add(tech, eligible);
                }
                if (!eligible) continue;
                var quote = QuoteEligibleTeardown(buyer, sample.CompanyId, sample.Number, tech, "software");
                if (quote != null) yield return quote;
            }
        }
    }

    internal bool OrderWorldTechReverseEngineering(string sourceCompanyId, int modelQuarter, string techId)
    {
        if (!HasIndustryCampaign) return false;
        var firm = MarketRivals.Firms.Find(f => RivalTechCompany(f.Name) == sourceCompanyId);
        return OrderWorldTechReverseEngineering(QuoteRivalTeardown(firm, modelQuarter, techId));
    }

    internal bool OrderWorldTechReverseEngineering(WorldTechTeardownOrder quote) =>
        quote?.CompanyId == PlayerTechCompany && CommitTeardown(quote, null);

    private bool _orderingTeardown;
    private bool CommitTeardown(WorldTechTeardownOrder quote, AIStudio studio)
    {
        if (quote == null || _orderingTeardown || ModDecisionReadOnly ||
            quote != QuoteTeardown(quote.CompanyId, quote.SourceCompanyId, quote.ModelQuarter, quote.TechId, quote.SourceKind)) return false;
        return CommitReverseEngineering(studio, PaymentId(quote), new(quote.CompanyId, quote.OrderedMonth, quote.Fee),
            () => Industry.TeardownOrders.Add(quote));
    }

    internal WorldTechRestorationOrder QuoteWorldTechRestoration(string techId) => QuoteRestoration(PlayerTechCompany, techId);
    internal WorldTechRestorationOrder[] ListWorldTechRestorationQuotes() => !HasIndustryCampaign ? [] :
        WorldTechnology.UsableTechIds(PlayerTechCompany).Select(QuoteWorldTechRestoration).Where(q => q != null).ToArray();

    private WorldTechRestorationOrder QuoteRestoration(string company, string tech)
    {
        if (!HasIndustryCampaign || FreeReverseEngineeringSlots(company) <= 0 || !WorldTechnology.IsAvailable(tech) ||
            !Industry.TeardownOrders.Any(o => o.CompanyId == company && o.TechId == tech && o.CompletedMonth.HasValue &&
                HasReverseEngineeringPayment(PaymentId(o), o.CompanyId, o.OrderedMonth, o.Fee)) ||
            Industry.RestorationOrders.Any(o => o.CompanyId == company && o.TechId == tech)) return null;
        double grade = WorldTechnology.UsableRestorationGrade(company, tech);
        if (grade is <= 0 or >= 1) return null;
        var (fee, months) = RestorationTerms(grade);
        return new(company, tech, GameMonth, checked(GameMonth + months), fee, grade, null);
    }

    private static (float Fee, int Months) RestorationTerms(double grade)
    {
        var rules = ReverseEngineeringBalance.Value;
        double missing = 1 - grade;
        return ((float)Math.Max(1, Math.Ceiling(Math.Round(rules.RestoreFeePerMissingShare * missing, 8))),
            Math.Max(1, (int)Math.Ceiling(Math.Round(rules.RestoreMonthsPerMissingShare * missing, 8))));
    }

    internal bool OrderWorldTechRestoration(WorldTechRestorationOrder quote) =>
        quote?.CompanyId == PlayerTechCompany && CommitRestoration(quote, null);

    private bool CommitRestoration(WorldTechRestorationOrder quote, AIStudio studio)
    {
        if (quote == null || _orderingTeardown || ModDecisionReadOnly || quote != QuoteRestoration(quote.CompanyId, quote.TechId)) return false;
        return CommitReverseEngineering(studio, PaymentId(quote), new(quote.CompanyId, quote.OrderedMonth, quote.Fee),
            () => Industry.RestorationOrders.Add(quote));
    }

    private bool CommitReverseEngineering(AIStudio studio, string receipt, WorldTechReverseEngineeringPayment payment, Action addOrder)
    {
        if (studio == null) {
            if (payment.CompanyId != PlayerTechCompany) return false;
        } else if (payment.CompanyId != RivalTechCompany(studio.Name) || !studio.IsOperating ||
            ControlsCorporateStudio(studio) || CourtFrozen(studio.Name)) return false;
        if (Industry.ReverseEngineeringPayments?.ContainsKey(receipt) == true) return false;
        // The AI planner shares the closing month's undo. Purchases from the desk own their rollback.
        var undo = _closingMonth ? null : IndustryKernelMonthUndo.Begin(this);
        _orderingTeardown = true;
        try {
            if (!PayReverseEngineering(studio, payment.Fee, receipt)) return false;
            Industry.ReverseEngineeringPayments ??= new(StringComparer.Ordinal);
            Industry.ReverseEngineeringPayments.Add(receipt, payment);
            addOrder();
            return true;
        } catch {
            undo?.Restore();
            throw;
        } finally {
            _orderingTeardown = false;
            undo?.Release();
        }
    }

    private bool HasReverseEngineeringPayment(string receipt, string buyer, int month, float fee) =>
        Industry.ReverseEngineeringPayments?.TryGetValue(receipt, out var payment) == true &&
        payment.CompanyId == buyer && payment.Month == month && payment.Fee == fee;

    private static void ValidateReverseEngineeringPayments(IndustryCampaignData data, int month)
    {
        if (data.LastRivalReverseEngineeringQuarter < -1 || data.LastRivalReverseEngineeringQuarter > month / 3)
            throw new JsonException("Invalid reverse-engineering planning quarter");
        var expected = new Dictionary<string, WorldTechReverseEngineeringPayment>(StringComparer.Ordinal);
        foreach (var order in data.TeardownOrders ?? throw new JsonException("Missing reverse-engineering order book")) {
            if (order == null) throw new JsonException("Null reverse-engineering order");
            if (order.SourceCompanyId == PlayerTechCompany && order.SourceKind == "hardware" &&
                (!TryPlayerTeardownSample(data, data.Hardware.Products.Find(p => p.Id == order.ModelQuarter), month, out int first, out var board) ||
                 first != order.FirstShipment || !RivalProductTechnologies(board).Contains(order.TechId, StringComparer.Ordinal)))
                throw new JsonException("Reverse-engineering order differs from the player's archived shipment");
            Expect(PaymentId(order), new(order.CompanyId, order.OrderedMonth, order.Fee));
        }
        foreach (var order in data.RestorationOrders ?? throw new JsonException("Missing restoration order book")) {
            if (order == null) throw new JsonException("Null restoration order");
            Expect(PaymentId(order), new(order.CompanyId, order.OrderedMonth, order.Fee));
        }
        if (data.ReverseEngineeringPayments == null) {
            // The old order book was written only after the debit and had no separate payment entries.
            // The rest of detached validation still checks the sample and any completed settlement.
            if (expected.Count > 0) data.ReverseEngineeringPayments = expected;
        } else if (data.ReverseEngineeringPayments.Count != expected.Count ||
            expected.Any(p => !data.ReverseEngineeringPayments.TryGetValue(p.Key, out var entry) || entry != p.Value)) {
            throw new JsonException("Reverse-engineering payment differs from its order");
        }
        // The old planner ran before marking the same market quarter closed.
        if (data.LastRivalReverseEngineeringQuarter == -1 && data.Rivals.Quarter is >= 0 && data.Rivals.Quarter <= month / 3)
            data.LastRivalReverseEngineeringQuarter = data.Rivals.Quarter;

        void Expect(string receipt, WorldTechReverseEngineeringPayment payment)
        {
            if (!float.IsFinite(payment.Fee) || payment.Fee <= 0 || payment.Month < 0 || payment.Month > month ||
                !expected.TryAdd(receipt, payment)) throw new JsonException("Invalid or duplicate reverse-engineering payment");
        }
    }

    private bool PayReverseEngineering(AIStudio studio, float fee, string receipt)
    {
        if (studio == null) {
            float due = StudioDue;
            if (!_res.CanSpendExactMoney(fee) || !float.IsFinite(due)) return false;
            if (_res.ExactCash is {} exact) {
                var required = OpeningAmount.FromFloat(due).Plus(OpeningAmount.FromFloat(fee));
                if (!OpeningAmount.TryRead(exact, out var balance, signed: true) || balance.CompareTo(required) < 0) return false;
            } else if ((double)_res.Money - fee < due) return false;
            return _res.SpendMoney(fee, "research", receipt, "industry.topology.source.reverse_engineering");
        }
        double payroll = ((double?)studio.Payroll?.WagesDue ?? 0) +
            studio.MonthlyStaffCost * ReverseEngineeringBalance.Value.RivalPayrollReserveMonths;
        decimal available = studio.Wallet.Available - (studio.Payroll?.RentBalance ?? 0);
        if (available < (decimal)fee || !double.IsFinite(payroll) || payroll < 0 || payroll >= (double)decimal.MaxValue ||
            available - (decimal)fee < (decimal)payroll) return false;
        if (!EcoGameStartupAllowsSpend(studio, (decimal)fee)) return false;
        studio.PostCash(-fee, StudioCashKind.Expense, receipt, exact: -(decimal)fee);
        return true;
    }

#if DEBUG
    internal void QaStartupTeardownProtection(AIStudio studio)
    {
        if (!SteamManager.QaIsolationActive || !EcoGameStartupProtected(studio))
            throw new InvalidOperationException("protected startup fixture required");
        float fee = ReverseEngineeringBalance.Value.TeardownFee;
        decimal reserve = EcoGameStartupReserve(studio);
        decimal ordinary = (decimal)((double)(studio.Payroll?.WagesDue ?? 0) +
            studio.MonthlyStaffCost * ReverseEngineeringBalance.Value.RivalPayrollReserveMonths) + (studio.Payroll?.RentBalance ?? 0);
        decimal starting = studio.Wallet.Available;
        var vouchers = studio.CashCompany.CashBook.Vouchers;
        decimal due = reserve + (decimal)fee;
        if (reserve - .01m < ordinary)
            throw new InvalidOperationException($"fixture reserve {reserve} must exceed ordinary payroll {ordinary} at startup cash {starting}");
        const string receipt = "teardown/qa-startup";
        try {
            foreach (decimal margin in new[] { -.01m, 0m, .01m }) {
                decimal available = due + margin;
                decimal adjust = available - studio.Wallet.Available;
                studio.PostCash((double)adjust, adjust < 0m ? StudioCashKind.Expense : StudioCashKind.Grant, "qa-startup-budget", exact: adjust);
                int before = vouchers.Count;
                bool accepted = PayReverseEngineering(studio, fee, receipt);
                decimal debit = available - studio.Wallet.Available;
                if (accepted != (margin >= 0m) || debit != (accepted ? (decimal)fee : 0m) ||
                    vouchers.Count != before + (accepted ? 1 : 0) || accepted &&
                    (vouchers[^1].ExactAmount != -(decimal)fee || vouchers[^1].Source != IndustryReplay.StudioKey(receipt)))
                    throw new InvalidOperationException($"teardown payment disagrees with the first-title balance at margin {margin}");
                Godot.GD.Print($"ECO STARTUP TEARDOWN reserve={reserve} ordinary={ordinary} margin={margin} accepted={accepted} paid={debit} remaining={studio.Wallet.Available}");
            }
        } finally {
            decimal restore = starting - studio.Wallet.Available;
            if (restore != 0m) studio.PostCash((double)restore, StudioCashKind.Grant, "qa-startup-budget-restore", exact: restore);
        }
    }
#endif

    private void SettleWorldTechReverseEngineering()
    {
#if DEBUG
        using var trace = BeginReverseEngineeringStage("settle");
        using (BeginReverseEngineeringStage("due-teardowns", Industry.TeardownOrders.Count))
#endif
            SettleDueTeardowns();
#if DEBUG
        using (BeginReverseEngineeringStage("due-restorations", Industry.RestorationOrders.Count))
#endif
            SettleDueRestorations();
        if (MarketRivals.Quarter < RivalQuarter) {
#if DEBUG
            using var planning = BeginReverseEngineeringStage("quarterly-planning");
#endif
            PlanRivalReverseEngineering();
        }
    }

    private void SettleDueTeardowns()
    {
        var orders = Industry.TeardownOrders;
        for (int i = 0; i < orders.Count; i++) {
            var order = orders[i];
            if (order.CompletedMonth.HasValue || order.DueMonth > GameMonth || !WorldTechnology.IsAvailable(order.TechId) ||
                !HasReverseEngineeringPayment(PaymentId(order), order.CompanyId, order.OrderedMonth, order.Fee)) continue;
            int completed = RecordReverseEngineeringSettlement(TeardownEvidence(order, GameMonth), order.DueMonth);
            orders[i] = order with { CompletedMonth = completed };
        }
    }

    private void SettleDueRestorations()
    {
        var restorations = Industry.RestorationOrders;
        for (int i = 0; i < restorations.Count; i++) {
            var order = restorations[i];
            if (order.CompletedMonth.HasValue || order.DueMonth > GameMonth || !WorldTechnology.IsAvailable(order.TechId) ||
                !HasReverseEngineeringPayment(PaymentId(order), order.CompanyId, order.OrderedMonth, order.Fee)) continue;
            int completed = RecordReverseEngineeringSettlement(RestorationEvidence(order, GameMonth), order.DueMonth);
            restorations[i] = order with { CompletedMonth = completed };
        }
    }

    private int RecordReverseEngineeringSettlement(WorldTechEvidence evidence, int dueMonth)
    {
        if (WorldTechnology.Receipt(evidence.TechId, evidence.EvidenceId) is {} existing) {
            if (existing.Month is int completed && completed >= dueMonth && completed <= GameMonth &&
                existing == (evidence with { Month = completed })) return completed;
            throw new InvalidOperationException("Conflicting reverse-engineering settlement");
        }
        WorldTechnology.Record(evidence);
        return GameMonth;
    }

    private void PlanRivalReverseEngineering()
    {
        if (!HasIndustryCampaign || _competitor == null || ModDecisionReadOnly ||
            Industry.LastRivalReverseEngineeringQuarter >= RivalQuarter) return;
        Industry.LastRivalReverseEngineeringQuarter = RivalQuarter;
#if DEBUG
        bool compareQuotes = SteamManager.QaIsolationActive &&
            Environment.GetEnvironmentVariable("GDT_QA_REVERSE_ENGINEERING_EQUIVALENCE") == "1";
#endif
        ReverseEngineeringPlanning planning;
#if DEBUG
        using (BeginReverseEngineeringStage("planning-setup"))
#endif
            planning = new ReverseEngineeringPlanning(this);
        foreach (var studio in _competitor.OperatingStudios.Where(s => !ControlsCorporateStudio(s) && !CourtFrozen(s.Name))
                     .OrderBy(s => RivalTechCompany(s.Name), StringComparer.Ordinal)) {
            string buyer = RivalTechCompany(studio.Name);
            planning.ObserveBuyer();
            if (Slots() <= 0) continue;
#if DEBUG
            var paid = _reverseQa is { Baseline: true } ? null : planning.PaidTeardownTechnologies(buyer);
#else
            var paid = planning.PaidTeardownTechnologies(buyer);
#endif
            foreach (string tech in paid is { Count: 0 } ? Enumerable.Empty<string>() : WorldTechnology.UsableTechIds(buyer)) {
                if (paid != null && !paid.Contains(tech)) continue;
                var restoration = QuoteRestoration(buyer, tech);
                if (restoration == null) continue;
                bool accepted = CommitRestoration(restoration, studio);
#if DEBUG
                _reverseQa?.Restorations.Add((restoration, accepted));
#endif
                if (!accepted) continue;
                planning.RecordCommit(buyer);
                if (Slots() <= 0) break;
            }
            if (Slots() <= 0) continue;
            var dna = BoardFor(CompetitorCompanyId(studio.Name))?.Dna;
            var committed = new HashSet<string>(StringComparer.Ordinal);
            double Fit(string tech) => ResearchStrategicFit(WorldTechCatalog.BuiltIn.Find(tech)?.Domain, dna, studio.Strategy);
#if DEBUG
            IOrderedEnumerable<WorldTechTeardownOrder> Baseline() => QuoteSoftwareTeardowns(buyer).Concat(QuoteHardwareTeardowns(buyer))
                    .OrderByDescending(q => q.Grade * Fit(q.TechId) / (q.DueMonth - q.OrderedMonth))
                    .ThenByDescending(q => q.FirstShipment).ThenBy(q => q.SourceCompanyId, StringComparer.Ordinal)
                    .ThenBy(q => q.TechId, StringComparer.Ordinal);
            var sorted = _reverseQa is { Baseline: true } ? Baseline() : OrderRivalTeardownQuotes(planning.QuoteBuyer(buyer), Fit);
            if (compareQuotes) {
                if (!sorted.SequenceEqual(Baseline()))
                    throw new InvalidOperationException($"Reverse engineering quote order differs for {buyer}");
            }
            var orderedQuotes = _reverseQa == null ? (IEnumerable<WorldTechTeardownOrder>)sorted : sorted.ToArray();
            _reverseQa?.ObserveQuotes(buyer, orderedQuotes);
#else
            var orderedQuotes = OrderRivalTeardownQuotes(planning.QuoteBuyer(buyer), Fit);
#endif
            foreach (var quote in orderedQuotes) {
#if DEBUG
                if (_reverseQa is not { Baseline: true } && committed.Contains(quote.TechId)) {
                    _reverseQa?.ObserveTeardown(quote, false);
                    continue;
                }
#else
                if (committed.Contains(quote.TechId)) continue;
#endif
                planning.ObserveCommitAttempt();
                bool accepted = CommitTeardown(quote, studio);
#if DEBUG
                _reverseQa?.ObserveTeardown(quote, accepted);
#endif
                if (!accepted) continue;
                committed.Add(quote.TechId);
                planning.RecordCommit(buyer);
                if (Slots() <= 0) break;
            }
            planning.ReportProgress();

            int Slots()
            {
#if DEBUG
                if (_reverseQa is { Baseline: true }) return FreeReverseEngineeringSlots(buyer);
#endif
                return planning.FreeSlots(buyer, studio);
            }
        }
        planning.Report();
    }

    private static IOrderedEnumerable<WorldTechTeardownOrder> OrderRivalTeardownQuotes(IEnumerable<WorldTechTeardownOrder> quotes,
        Func<string, double> strategicFit)
    {
        var fits = new Dictionary<string, double>(StringComparer.Ordinal);
        double Fit(string tech)
        {
            if (!fits.TryGetValue(tech, out double fit)) fits.Add(tech, fit = strategicFit(tech));
            return fit;
        }
        return quotes.OrderByDescending(q => q.Grade * Fit(q.TechId) / (q.DueMonth - q.OrderedMonth))
            .ThenByDescending(q => q.FirstShipment).ThenBy(q => q.SourceCompanyId, StringComparer.Ordinal)
            .ThenBy(q => q.TechId, StringComparer.Ordinal);
    }
}
