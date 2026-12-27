using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private static bool SaveAmount(double value) => double.IsFinite(value) && value >= 0;
    private static bool SavedMonth(int value, int current, int first = 0) => value >= first && value <= current;
    private static bool HasSaveId(string id) => !string.IsNullOrWhiteSpace(id);
    private static bool ValidIds(IEnumerable<string> ids) => ids != null && ids.All(HasSaveId);
    private static bool UniqueRows<T, TKey>(IEnumerable<T> rows, Func<T, TKey> key)
    {
        var seen = new HashSet<TKey>();
        return rows.All(row => seen.Add(key(row)));
    }

    // The project list and its team may both persist the same order. Only distinct owners compete for a vendor slot.
    private static void ValidateCommissionOrders(GameProject project, int month, Dictionary<(CommissionService, int), string> slots, bool active)
    {
        if (project.Commissions == null) throw new JsonException("Null industry commission list");
        if (project.Commissions.Count == 0) return;
        var services = new HashSet<CommissionService>();
        var languages = new HashSet<string>(StringComparer.Ordinal);
        foreach (var order in project.Commissions)
        {
            if (order == null || !Enum.IsDefined(order.Service) || order.Fee <= 0 ||
                !SavedMonth(order.Signed, month) || order.Due <= order.Signed || order.Scheduled < order.Due ||
                order.Received != -1 && !SavedMonth(order.Received, month, order.Scheduled) || !SaveAmount(order.WorkMonths) ||
                (order.Service == CommissionService.Audio ? !(order.AudioScope > 0 && order.AudioScope <= 1) : order.AudioScope != 0))
                throw new JsonException("Invalid industry commission order");
            if (order.Cancelled.HasValue && (order.Delivered || order.JointResearch == null || !SavedMonth(order.Cancelled.Value, month, order.Signed)))
                throw new JsonException("Invalid cancelled joint commission");
            if (order.Service == CommissionService.Localization && order.Localization?.Scope is { } scope)
            {
                // Language queues are independent. Named vendors are scheduled by F17 capacity.
                if (FixF04MarketRules.LanguageShare(scope.Region, scope.Language) <= 0 ||
                    !order.F17Failed && !languages.Add(scope.Language))
                    throw new JsonException("Invalid or duplicate localization language");
                continue;
            }
            if (!services.Add(order.Service)) throw new JsonException("Duplicate industry commission order");
            if (order.Delivered || order.Cancelled.HasValue) continue;
            var slot = (order.Service, order.Scheduled);
            if (!slots.TryAdd(slot, project.DesktopId) && (active || slots[slot] != project.DesktopId))
                throw new JsonException("Industry vendor slot has two owners");
        }
    }

    private static void ValidateIndustryModules(IndustryCampaignData state, int month)
    {
        // The governance DTO validates its own fixed-length allocations on deserialization.
        if (state.Governance == null || !SavedMonth(state.Governance.LastClose, month, -1))
            throw new JsonException("Invalid industry governance close");
        ValidateCompanyFinance(state, month);
        ValidateTechnologyPortfolio(state.Technology, month);
        (state.TechnicalAssets ?? throw new JsonException("Missing company technical assets")).Validate(month);
        ValidateHardwareInventory(state.Hardware, month, state.CompanyRegister?.Companies.Count ?? 0);
        if (state.Hardware.Development is { } development) {
            // SkipUnobserved advances the kernel watermark without a World row for the skipped months.
            bool IsCommittedObservation(int observedMonth) =>
                SavedMonth(observedMonth, Math.Min(month, Math.Min(state.Kernel.Month, state.LastMonth)), 1) &&
                state.Kernel.World.Any(row => row.Month == observedMonth);
            ValidateFoundryInquiryPressure(development, IsCommittedObservation);
            FoundryPaidRevenueSnapshot.ValidateHistory(development.FoundryPaidRevenue, IsCommittedObservation);
            FoundryOperatorEvidenceSnapshot.ValidateHistory(development.FoundryOperatorEvidence,
                development.FoundryPaidRevenue, IsCommittedObservation, state.CompanyRegister?.Companies.Count ?? 0);
        }
        ValidateIndustryDistribution(state.Commerce, month);
        ValidateIndustryRivalRoster(state, month);
        ValidateHardwareVenturePreparations(state);
        (state.Intelligence ?? throw new JsonException("Missing competitor intelligence")).Validate(month);
        ValidateIndustryReports(state.Pacing, month);
    }

    private static void ValidateTechnologyPortfolio(IndustryTechnologyState tech, int month)
    {
        if (tech == null || !SavedMonth(tech.LastSettledMonth, month) || !SaveAmount(tech.ArchitecturePerformance) ||
            !SaveAmount(tech.RivalPerformance) || !SaveAmount(tech.ProcessMaturity) || !SaveAmount(tech.CompilerMaturity) ||
            tech.MonthlyFunding < 0 || tech.AssemblyPercent is < 0 or > 100 || !tech.ValidResearchPriorities ||
            tech.ActiveRouteId == null || tech.Decisions == null || tech.PerformanceHistory == null ||
            tech.PendingReverseEngineering == null || tech.ObservedProductUnits == null || tech.BuildProfiles == null ||
            !ValidIds(tech.ToolchainReleaseIds) || tech.ShippedUnits < 0 || tech.ManufacturedUnits < 0 || tech.AdvancedUnits < 0 ||
            tech.InfrastructureLeadMonths < 0 || tech.TotalRoyalties < 0 ||
            tech.ObservedProductUnits.Any(p => p.Key <= 0 || p.Value < 0))
            throw new JsonException("Invalid industry technology portfolio");
        if (tech.RoutePortfolioWork is double work && (!SaveAmount(work) || tech.ActiveRouteId.Length == 0))
            throw new JsonException("Invalid research portfolio route work");
        var completed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in tech.Decisions)
            if (d == null || !HasSaveId(d.RouteId) || !TechRoadmap.ByRoute.TryGetValue(d.RouteId, out var proposal) ||
                proposal.Id != d.ProposalId || !completed.Add(d.ProposalId) || !SavedMonth(d.StartedMonth, d.CompletedMonth) ||
                !SavedMonth(d.CompletedMonth, month)) throw new JsonException("Invalid industry technology decision");
        if (tech.ActiveRouteId.Length > 0 && (!TechRoadmap.ByRoute.TryGetValue(tech.ActiveRouteId, out var active) ||
            completed.Contains(active.Id) || !SavedMonth(tech.RouteStartedMonth, month)))
            throw new JsonException("Invalid active industry technology route");
        if (tech.PerformanceHistory.Any(h => h == null || !SavedMonth(h.Month, month) || !SaveAmount(h.Player) ||
                !SaveAmount(h.Historical) || !SaveAmount(h.Rival) || !double.IsFinite(h.GainPerThousand)) ||
            tech.PendingReverseEngineering.Any(s => s == null || s.Month < 0 || !SaveAmount(s.Frontier)) ||
            tech.BuildProfiles.Any(p => !HasSaveId(p.Key) || p.Value is not {} b || !SavedMonth(b.Month, month) ||
                b.AssemblyPercent is < 0 or > 100 || !SaveAmount(b.Speed) || !SaveAmount(b.PortLabor) || !SaveAmount(b.BugRate)) ||
            tech.License is {} license && (license.Generation <= 0 || !SavedMonth(license.StartedMonth, month) ||
                !SaveAmount(license.LicensedPerformance) || !SaveAmount(license.LicensedSdk) || !SaveAmount(license.BuyerTarget)))
            throw new JsonException("Invalid industry technology receipts");
    }

    private static bool ValidHardwareBlueprint(IndustryHardwareBlueprint b) => b != null && Enum.IsDefined(b.Form) &&
        Enum.IsDefined(b.Accelerator) && Enum.IsDefined(b.Medium) && Enum.IsDefined(b.Compatibility) && Enum.IsDefined(b.Bid) &&
        b.Architecture >= 1 && b.Architecture <= TechRoadmap.Walls.Length + 1 && b.Process is >= 1 and <= 8 && b.ValidMask &&
        b.Memory is >= 1 and <= 8 && SaveAmount(b.Price) && b.Price > 0;

    private static bool ValidSavedLine(IndustryHardwareLine l) => l != null && IndustryHardwareLine.Valid(l.Cells) &&
        l.Process is >= 1 and <= 8 && Enum.IsDefined(l.Tooling) && l.Reserved >= 0 && l.LastBuilt >= 0 && l.LastRented >= 0 &&
        SaveAmount(l.StaffCapacity) && l.Expansions >= 0 && l.Capacity > 0 && (l.PreAuctionRivalCharge is not {} charge || SaveAmount(charge));

    private static bool ValidFoundryCoverageOrder(string order) => order != null &&
        order.StartsWith("model/", StringComparison.Ordinal) &&
        int.TryParse(order.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out int modelId) &&
        modelId > 0 && order == FormattableString.Invariant($"model/{modelId}");

    private static bool ValidFoundryCoverageDesign(string design) => design is { Length: 64 } &&
        design.All(hex => hex is (>= '0' and <= '9') or (>= 'A' and <= 'F'));

    private static void ValidateFoundryInquiryPressure(IndustryHardwareDevelopmentState development, Func<int, bool> isCommittedObservation)
    {
        if (development.FoundryInquiryPressure is not { } history) return;
        if (history.IsDefault || history.Length is < 1 or > 2)
            throw new JsonException("Invalid foundry inquiry pressure history");
        int previousMonth = 0;
        foreach (var snapshot in history) {
            if (snapshot == null || snapshot.ObservedMonth <= previousMonth || !isCommittedObservation(snapshot.ObservedMonth) || snapshot.Rows.IsDefault)
                throw new JsonException("Invalid foundry inquiry pressure snapshot");
            previousMonth = snapshot.ObservedMonth;
            FoundryInquiryPressureRow previous = null;
            foreach (var row in snapshot.Rows) {
                if (!IndustryHardwareDevelopmentState.ValidFoundryInquiryPressureRow(row))
                    throw new JsonException("Invalid foundry inquiry pressure row");
                if (previous != null) {
                    int siteOrder = string.CompareOrdinal(previous.Site, row.Site);
                    if (siteOrder > 0 || siteOrder == 0 && previous.Process >= row.Process)
                        throw new JsonException("Unsorted or duplicate foundry inquiry pressure row");
                }
                previous = row;
            }
        }
    }

    private static void ValidateHardwareInventory(IndustryHardwareState hardware, int month, int companyCount)
    {
        if (hardware?.Engineering == null || hardware.Engineering.EquipmentMonth > month || !SavedMonth(hardware.LastMonth, month, -1) || !ValidHardwareBlueprint(hardware.Draft) ||
            hardware.DraftName == null || hardware.Lines == null || !hardware.Lines.All(ValidSavedLine) || hardware.Products == null ||
            !ValidIds(hardware.DisclosedProcesses) || hardware.ProcessShipments == null ||
            hardware.ProcessShipments.Any(p => !HasSaveId(p.Key) || p.Value < 0) || !SaveAmount(hardware.DepreciationDue) || hardware.AcquiredProductIdFloor < 0 ||
            (long)hardware.AcquiredProductIdFloor + hardware.Products.Count >= int.MaxValue)
            throw new JsonException("Invalid industry hardware factory");
        if (hardware.Development is { } development) {
            SiliconSupplyRules.Validate(development.SiliconSupply, month);
            if (development.EcoFoundries == null || development.EcoFoundries.Any(line => line == null ||
                line.Coverage is { } coverage && (coverage.Buyer <= 0 || coverage.Buyer > companyCount ||
                    !ValidFoundryCoverageOrder(coverage.Order) || !ValidFoundryCoverageDesign(coverage.Design) || coverage.Units <= 0 ||
                    line.Owner <= 0 || line.Owner > companyCount || !HasSaveId(line.Site) ||
                    line.Units <= 0 || line.Paid <= 0 ||
                    line.Ready <= 0 || line.Expires <= line.Ready)))
                throw new JsonException("Invalid foundry line coverage");
        }
        if (hardware.Engineering.DesignWinTransit.Any(l => !l.ValidFoundryPurchase(month)))
            throw new JsonException("Invalid incoming design-win foundry purchase");
        var ids = new HashSet<int>();
        long shipped = 0;
        foreach (var p in hardware.Products)
        {
            // The campaign keeps earlier generations reserved when the founder starts a new company.
            if (p == null || p.Id <= hardware.AcquiredProductIdFloor || p.Id >= hardware.NextProductId || !ids.Add(p.Id) || !HasSaveId(p.Name) ||
                !ValidHardwareBlueprint(p.Blueprint) || p.LaunchMonth < 0 || p.SourceProductId < 0 || p.SourceProductId >= p.Id || p.PredecessorId < 0 || p.PredecessorId >= p.Id ||
                !SaveAmount(p.RespinDue) || !SaveAmount(p.OriginalMaskNre) || p.PaidMaskRepairs < 0 || p.PaidMaskRepairs > month + 1 ||
                p.LastNotifiedMaskRepair < 0 || p.LastNotifiedMaskRepair > (long)p.PaidMaskRepairs + (p.RespinDue > 0 ? 1 : 0) ||
                (p.RespinDue > 0 || p.OriginalMaskNre > 0) && (!p.Blueprint.Asic || p.RespinMonths is not (1 or 2 or 4 or 5 or 6)) ||
                !SaveAmount(p.InventoryValue) || p.Inventory < 0 || p.StockTarget < 0 ||
                p.PlayerUnits < 0 || p.ShippedUnits < p.PlayerUnits || p.ShippedUnits > long.MaxValue - shipped ||
                p.LastSale == null || !FixF21HardwareOrigin.ValidStock(p) || p.InTransit == null || p.InTransit.Any(l => l == null || l.DueMonth < 0 || l.Units <= 0 || !SaveAmount(l.Cost) || !l.ValidFoundryPurchase(month)))
                throw new JsonException("Invalid industry hardware product or inventory");
            if (!ValidLaunchBundle(p, month)) throw new JsonException("Invalid hardware bundle voucher ledger");
            shipped += p.ShippedUnits;
        }
    }

    private static void ValidateIndustryDistribution(IndustryCommerceState s, int month)
    {
        if (s == null || !s.B01ValidDelivery(month) || !SavedMonth(s.LastMonth, month, -1) || s.Platform == null || s.Format == null || s.Protection == null ||
            s.Campaign == null || s.CampaignTitle == null || s.Fee is < 0 or > 100 || !SaveAmount(s.Accounts) ||
            !SaveAmount(s.Entitlements) || s.Media == null || s.Media.Any(p => !HasSaveId(p.Key) || !HasSaveId(p.Value)) || s.Trials == null)
            throw new JsonException("Invalid industry commerce state");
        foreach (var (id, t) in s.Trials)
            if (!HasSaveId(id) || t == null || !HasSaveId(t.Pioneer) || !SavedMonth(t.Started, month) ||
                !SavedMonth(t.Joined, month, -1) || !SavedMonth(t.Proven, month, -1) || !SavedMonth(t.Failed, month, -1) ||
                !SavedMonth(t.LastOperated, month, -1) || t.QuarterMonths is < 0 or > 3 || !double.IsFinite(t.QuarterNet) ||
                !double.IsFinite(t.ClosedQuarter) || !SaveAmount(t.Customers) || !SaveAmount(t.LastIncome) || !SaveAmount(t.LastCost) ||
                t.Adopters == null || t.Adopters.Any(a => !HasSaveId(a.Key) || !HasSaveId(a.Value)))
                throw new JsonException("Invalid industry commerce trial");
    }

    private static void ValidateLegacyRivalDiplomacyOrders(IndustryCampaignData state)
    {
        if (state.Rivals.PendingReview is {} review && (review.DueMonth != (long)state.LastMonth + 1 ||
            review.Members is not { Count: >= 1 and <= 3 } ||
            review.Members.Any(m => m == null || !HasSaveId(m.Company) || !SaveAmount(m.TargetPerformance)) ||
            !UniqueRows(review.Members, m => m.Company)))
            throw new JsonException("Invalid pending antitrust review");
        if (state.Crisis.Standards.Exists(w => !w.ValidCounteroffer(state.LastMonth)))
            throw new JsonException("Invalid pending standard counteroffer");
    }

    private static void ValidateIndustryRivalRoster(IndustryCampaignData state, int month)
    {
        var models = new AnnualModelLookup(state);
        var rivals = state.Rivals;
        if (rivals == null || !SavedMonth(rivals.Quarter, month / 3, -1) || rivals.Firms == null || rivals.Scientists == null ||
            rivals.Hardware == null || rivals.Wafers == null || rivals.Reports == null || rivals.Entries == null ||
            rivals.EntryNames == null || !ValidIds(rivals.EntryNames.Values) || !ValidIds(rivals.Coalition) ||
            !ValidIds(rivals.Assets) || !ValidIds(rivals.Validated) || rivals.Crisis == null || rivals.Remedy == null ||
            rivals.Complainant == null || rivals.MarketLeader == null) throw new JsonException("Invalid industry rivals");
        if (rivals.Firms.Any(f => f == null || !HasSaveId(f.Name) || !HasSaveId(f.Type) || !HasSaveId(f.Asset) || f.Parent == null ||
                !double.IsFinite(f.MaskToolMaturity) || f.MaskToolMaturity is < 0 or > 1 || f.DivestedLines == null || !f.DivestedLines.All(ValidSavedLine) || !SaveAmount(f.DistributionAccounts) || !SaveAmount(f.DistributionEntitlements) ||
                f.CounterProduct?.Valid(month) == false ||
                f.EmpireHoldings == null || f.EmpireHoldings.Any(h => h == null || h.OperatingSystemRights is {} rights &&
                    (h.Kind != EmpireKind.OS || !rights.Valid(h.Month, month))) ||
                f.ShippedModels == null || f.ShippedModels.Any(m => m.Value == null || !ValidAnnualOrLiveModel(state, f.Name, m.Key, m.Value, month, models) ||
                    m.Value.Players < 0 || m.Value.TotalShipped < m.Value.Players ||
                    m.Value.FirstFlagshipInstall is int flag && (flag < m.Value.FirstShipment || flag > month) ||
                    m.Value.FirstCutInstall is int cut && (cut < m.Value.FirstShipment || cut > month)) ||
                (f.EntrantRecruitment is {} recruitment && !recruitment.ValidAt(month)) ||
                f.Move == null || f.Target == null || !ValidIds(f.Adopted) || !ValidIds(f.Teardowns) || f.Diffusion == null ||
                f.Diffusion.Any(d => d == null || d.Due < 0 || !SaveAmount(d.Performance))) || !UniqueRows(rivals.Firms, f => f.Name) ||
            rivals.Scientists.Any(s => s == null || !HasSaveId(s.Name) || s.Employer == null || s.Recruiter == null ||
                s.Employer == RivalPlayer && s.EmployeeId <= 0) ||
            !UniqueRows(rivals.Scientists.Where(s => s.Employer == RivalPlayer), s => s.EmployeeId))
            throw new JsonException("Invalid industry rival firm or employee ownership");
        if (rivals.Wafers.Any(w => w == null || w.Quarter < 0 || w.MonthlyCapacity < 0 || w.Units == null ||
                w.Units.Any(p => !HasSaveId(p.Key) || p.Value < 0) || w.Units.Values.Sum(n => (long)n) != w.MonthlyCapacity) ||
            !UniqueRows(rivals.Wafers, w => w.Quarter) || rivals.Hardware.Any(h => h == null || !HasSaveId(h.Id) ||
                !SaveAmount(h.Performance) || !SaveAmount(h.Price)) || !UniqueRows(rivals.Hardware, h => h.Id) ||
            rivals.Reports.Any(r => r == null || r.Studio == null || r.Channel == null || r.Subject == null))
            throw new JsonException("Invalid industry rival allocation or history");
    }

    private static void ValidateIndustryReports(IndustryPacingState pacing, int month)
    {
        if (pacing == null || !SavedMonth(pacing.LastClose, month) || !Enum.IsDefined(pacing.LastCycle) ||
            pacing.Pending == null || pacing.Pending.Any(c => !Enum.IsDefined(c)) || !UniqueRows(pacing.Pending, c => c) ||
            pacing.Reports == null || pacing.Reports.Any(r => r == null || !Enum.IsDefined(r.Cycle) ||
                !SavedMonth(r.EndMonth, month) || r.Months < 0 || r.Months > IndustryPacingState.Period(r.Cycle) ||
                r.EndMonth == pacing.LastClose && pacing.Pending.Contains(r.Cycle)) || !UniqueRows(pacing.Reports, r => (r.EndMonth, r.Cycle)))
            throw new JsonException("Invalid or duplicate industry office report");
    }
}
