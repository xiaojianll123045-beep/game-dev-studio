#if DEBUG
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class GameManager
{
    private static readonly string[] FabR34Required = [
        "single-site-inquiry", "duplicate-inquiry", "uncontacted-site", "anonymous-next-month",
        "same-buyer-cross-site-budget", "same-site-shared-resources", "same-lane-zero-net", "late-net-cancellation",
        "cross-process-opportunity",
        "inquiry-preserves-real-transactions",
        "no-current-month-lookahead", "observed-empty-vs-legacy-unknown", "empty-to-positive-pressure", "pressure-save-roundtrip",
        "no-response", "unaffordable-inquiry", "packaging-limited-inquiry", "materials-limited-inquiry",
        "rival-wallet-isolation", "rival-project-isolation", "own-project-deduplication", "concurrent-investors",
        "frozen-applications", "multiple-feasible-projects", "unauthorized-transfer-rejected",
        "funding-shortfall", "staff-shortfall", "pre-clearance-no-supply", "legacy-save",
        "real-funding-and-hires", "staffed-commissioning", "paid-spot", "rollback-and-retry",
    ];

    private sealed class FabR34Abort : Exception { }

    // Observers must use formal production evidence. The M snapshot must be unknown to M applicants
    // and exposed in M+1 by site and process. A committed empty observation must remain distinct from legacy unknown.
    // Compare the complete frozen application set before the first settlement with each later resource recheck.
    // Two feasible applications can settle in the same month and at the same site. Track authorization on transfers.
    partial void ObserveFabR34Recovery(HashSet<string> observed);
    partial void ObserveFabR34Committed(HashSet<string> observed);

    internal string[] ProbeFabEntryR34(int months)
    {
        var require = FabEntryProbe.Require;
        require(EcoDeviceSettlementProbe == null && KernelAfterFinanceProbe == null, "Fab R34 probe hooks already occupied");
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var observed = new HashSet<string>(StringComparer.Ordinal);
        var activeStartups = new List<EcoFoundryLine>();
        EcoFoundryLine[] openingLines = [];
        EcoFoundryLine[] attempt = [];
        EcoFoundryLine[] aborted = null;
        FoundryInquiryPressureSnapshot expectedPrior = null;
        FoundryInquiryPressureSnapshot abortedPressure = null;
        ImmutableArray<EcoFoundryProposal> frozen = default;
        var reviews = new List<(EcoFoundryProposal Proposal, EcoFoundryLine Line)>();
        var inquiries = new List<FoundryInquiryObservation>();
        FoundryInquiryObservation[] abortedInquiries = null;
        JsonElement? realTrades = null;
        int inquiryMonth = -1;
        int completedInquiryBatches = 0;
        EcoFoundryLine[] priorLines = [];
        (int Lines, int Draws, int Register, int FabVouchers, int Hires) priorResources = default;
        Dictionary<string, int> priorSiteSupply = null;
        require(EcoFoundryProposalsFrozen == null && EcoFoundryProposalReviewed == null, "proposal observers already occupied");
        require(FoundryInquiryObserver == null && FoundryInquiryBoundaryObserver == null, "inquiry observers already occupied");
        FoundryInquiryBoundaryObserver = OnInquiryBoundary;
        FoundryInquiryObserver = OnInquiry;
        EcoFoundryProposalsFrozen = OnFrozen;
        EcoFoundryProposalReviewed = OnReviewed;
        EcoDeviceSettlementProbe = BeforeRecovery;
        StudioMonthPhaseCompleted += AfterMarket;
        KernelAfterFinanceProbe = FailAfterFunding;
        try
        {
            CheckLegacySave();
            CheckPressureStore();
            CheckNetBandExamples();
            for (int close = 0; close < months && !FabR34Required.All(covered.Contains); close++)
            {
                int openingMonth = GameMonth;
                expectedPrior = HardwareDevelopment.ReadPriorFoundryInquiryPressure(openingMonth + 1);
                string openingHash = covered.Contains("rollback-and-retry") ? null : IndustryWorldHash();
                openingLines = HardwareDevelopment.EcoFoundries.ToArray();
                ResetAttempt();
                try { require(StepIndustryMonth(), "formal month close did not advance"); }
                catch (FabR34Abort)
                {
                    require(GameMonth == openingMonth && Kernel.Month == openingMonth && !Kernel.InFlight.HasValue &&
                        HardwareDevelopment.EcoFoundries.SequenceEqual(openingLines) && IndustryWorldHash() == openingHash,
                        "rollback left funding, hires, projects or other month state behind");
                    require(SamePressure(HardwareDevelopment.ReadPriorFoundryInquiryPressure(openingMonth + 1), expectedPrior),
                        "rollback exposed uncommitted inquiry pressure");
                    ResetAttempt();
                    require(StepIndustryMonth() && attempt.SequenceEqual(aborted), "retry did not restore the same funded project(s)");
                    require(SamePressure(HardwareDevelopment.ReadPriorFoundryInquiryPressure(GameMonth + 1), abortedPressure),
                        "retry did not reseal the same inquiry pressure");
                    require(inquiries.SequenceEqual(abortedInquiries), "retry changed or duplicated the actual inquiry responses");
                    if (inquiries.Count > 0) observed.Add("duplicate-inquiry");
                    covered.Add("rollback-and-retry");
                    GD.Print($"FAB R34 rollback/retry month={GameMonth} projects={attempt.Length}");
                }
                require(GameMonth == openingMonth + 1 && Kernel.Month == GameMonth && !Kernel.InFlight.HasValue,
                    "Fab R34 sample must end at a committed month boundary");
                activeStartups.AddRange(attempt);
                CheckCommittedPressure();
                ObserveFabR34Committed(observed);
                foreach (var startup in activeStartups) ObserveSupply(startup);
                covered.UnionWith(observed);
            }
        }
        finally
        {
            FoundryInquiryObserver = null;
            FoundryInquiryBoundaryObserver = null;
            EcoFoundryProposalsFrozen = null;
            EcoFoundryProposalReviewed = null;
            KernelAfterFinanceProbe = null;
            StudioMonthPhaseCompleted -= AfterMarket;
            EcoDeviceSettlementProbe = null;
        }
        return FabR34Required.Where(label => !covered.Contains(label)).ToArray();

        void BeforeRecovery()
        {
            var prior = HardwareDevelopment.ReadPriorFoundryInquiryPressure(GameMonth);
            require(SamePressure(prior, expectedPrior), "the decision month only sees the previous committed observation");
            priorSiteSupply = RegionalFoundries().ToDictionary(site => site.Id, site => site.MonthlyUnits, StringComparer.Ordinal);
            GD.Print($"FAB R34 recovery month={GameMonth} visiblePressureRows={prior?.Rows.Length ?? -1}");
            require(realTrades == null && (inquiries.Count == 0 || completedInquiryBatches > 0),
                "actual inquiries must be bracketed before recovery");
            var sealedThisMonth = HardwareDevelopment.ReadPriorFoundryInquiryPressure(GameMonth + 1);
            require(sealedThisMonth == null || sealedThisMonth.Rows.IsEmpty || completedInquiryBatches > 0,
                "nonempty sealed pressure is missing its inquiry boundary callbacks");
            if (sealedThisMonth is { Rows.IsEmpty: true } && completedInquiryBatches == 0)
                GD.Print($"FAB R34 inquiry month={GameMonth} empty seal without a batch");
            ObserveFabR34Recovery(observed);
        }

        void ResetAttempt()
        {
            observed.Clear();
            reviews.Clear();
            inquiries.Clear();
            realTrades = null;
            completedInquiryBatches = 0;
            inquiryMonth = -1;
            frozen = default;
            attempt = [];
        }

        void OnInquiry(FoundryInquiryObservation inquiry)
        {
            require(inquiry.Month == GameMonth && inquiry.BuyerOrdinal > 0 && inquiry.OrderOrdinal == inquiries.Count + 1 &&
                inquiry.Requested > 0 && inquiry.Process is >= 0 and <= 8 && !string.IsNullOrEmpty(inquiry.Site),
                "inquiry must yield one ordered response with one site and process");
            require(realTrades.HasValue && inquiryMonth == GameMonth, "response outside the inquiry batch");
            RequireSameInquiryTrades(realTrades.Value, CaptureInquiryTrades(), $"response={inquiry.OrderOrdinal}");
            CheckScenario(inquiry.Baseline, inquiry.Requested);
            CheckScenario(inquiry.Expanded, inquiry.Requested);
            var previousBuyer = inquiries.LastOrDefault(row => row.BuyerOrdinal == inquiry.BuyerOrdinal);
            if (previousBuyer != null)
            {
                require(previousBuyer.Baseline.After.Budget == inquiry.Baseline.Before.Budget &&
                    previousBuyer.Expanded.After.Budget == inquiry.Expanded.Before.Budget,
                    "the same buyer reused its projected budget");
                if (previousBuyer.Site != inquiry.Site) observed.Add("same-buyer-cross-site-budget");
            }
            var priorLane = inquiries.LastOrDefault(row => row.Site == inquiry.Site && row.Process == inquiry.Process);
            var priorSite = inquiries.LastOrDefault(row => row.Site == inquiry.Site && (row.Process == 0) == (inquiry.Process == 0));
            if (priorLane != null)
            {
                require(Close(priorLane.Baseline.After.NodeLoad, inquiry.Baseline.Before.NodeLoad) &&
                    Close(priorLane.Expanded.After.NodeLoad, inquiry.Expanded.Before.NodeLoad), "same lane reclaimed node load");
                if (priorSite == priorLane)
                {
                    require(Close(priorLane.Baseline.After.Packages, inquiry.Baseline.Before.Packages) &&
                        Close(priorLane.Expanded.After.Packages, inquiry.Expanded.Before.Packages), "same lane reclaimed packages");
                    observed.Add("same-site-shared-resources");
                }
            }
            if (priorSite != null)
            {
                require(Close(priorSite.Baseline.After.SiteLoad, inquiry.Baseline.Before.SiteLoad) &&
                    Close(priorSite.Expanded.After.SiteLoad, inquiry.Expanded.Before.SiteLoad) &&
                    Close(priorSite.Baseline.After.MaterialLoad, inquiry.Baseline.Before.MaterialLoad) &&
                    Close(priorSite.Expanded.After.MaterialLoad, inquiry.Expanded.Before.MaterialLoad),
                    "a second node reused site or material load");
            }
            inquiries.Add(inquiry);
            observed.Add("single-site-inquiry");
        }

        void CheckScenario(FoundryInquiryScenario response, int requested)
        {
            var before = response.Before;
            var after = response.After;
            require(response.Allocated >= 0 && response.Allocated == Math.Min(response.Affordable, response.Offered) &&
                response.Allocated <= requested && after.Budget >= 0m && after.Budget <= before.Budget &&
                Remaining(before.SiteLoad, after.SiteLoad) && Remaining(before.NodeLoad, after.NodeLoad) &&
                Remaining(before.Packages, after.Packages) && Remaining(before.MaterialLoad, after.MaterialLoad),
                "projection cannot create resources or allocate unpaid or undeliverable units");
            if (response.Allocated == 0) require(before == after, "no allocation must leave every projected resource unchanged");
        }

        void OnInquiryBoundary(bool entering)
        {
            if (entering)
            {
                require(realTrades == null, "duplicate inquiry entry before exit");
                inquiryMonth = GameMonth;
                realTrades = CaptureInquiryTrades();
                return;
            }
            require(realTrades.HasValue && inquiryMonth == GameMonth, "inquiry exit without matching entry");
            RequireSameInquiryTrades(realTrades.Value, CaptureInquiryTrades(), "batch exit");
            realTrades = null;
            inquiryMonth = -1;
            completedInquiryBatches++;
            if (inquiries.Count > 0) observed.Add("inquiry-preserves-real-transactions");
            GD.Print($"FAB R34 inquiry batch month={GameMonth} batches={completedInquiryBatches} responses={inquiries.Count}");
        }

        void RequireSameInquiryTrades(JsonElement before, JsonElement after, string boundary)
        {
            if (before.GetRawText() == after.GetRawText()) return;
            var differences = new List<string>();
            Compare(before, after, "trade");
            require(differences.Count == 0, $"inquiry changed actual transactions month={GameMonth} {boundary}{System.Environment.NewLine}{string.Join(System.Environment.NewLine, differences)}");

            void Compare(JsonElement left, JsonElement right, string path)
            {
                if (left.ValueKind == JsonValueKind.Object && right.ValueKind == JsonValueKind.Object)
                {
                    var keys = left.EnumerateObject().Select(field => field.Name).Union(right.EnumerateObject().Select(field => field.Name));
                    foreach (string key in keys)
                    {
                        left.TryGetProperty(key, out var oldValue);
                        right.TryGetProperty(key, out var newValue);
                        Compare(oldValue, newValue, path + "." + key);
                    }
                }
                else if (left.ValueKind == JsonValueKind.Array && right.ValueKind == JsonValueKind.Array)
                {
                    int oldCount = left.GetArrayLength(), newCount = right.GetArrayLength();
                    if (oldCount != newCount) differences.Add($"{path}.Count before={oldCount} after={newCount}");
                    for (int i = 0; i < Math.Max(oldCount, newCount); i++)
                        Compare(i < oldCount ? left[i] : default, i < newCount ? right[i] : default, $"{path}[{i}]");
                }
                else
                {
                    string oldValue = left.ValueKind == JsonValueKind.Undefined ? "<missing>" : left.GetRawText();
                    string newValue = right.ValueKind == JsonValueKind.Undefined ? "<missing>" : right.GetRawText();
                    if (oldValue != newValue) differences.Add($"{path} before={oldValue} after={newValue}");
                }
            }
        }

        JsonElement CaptureInquiryTrades() => JsonSerializer.SerializeToElement(new
        {
            Firms = MarketRivals.Firms.Where(firm => firm.Manufacturing != null).Select(firm => new
            {
                firm.Name,
                Wallet = RivalStudio(firm.Name)?.Wallet.Available,
                Vouchers = RivalStudio(firm.Name)?.CashCompany?.CashBook.Vouchers.Where(row => row.Month == GameMonth &&
                    (row.Source == "factory-invoice" || row.Source == "input-vat")),
                Models = firm.Manufacturing.Models.Select(model => new { model.Id, model.Inventory, model.InTransit, model.BinBook.Pending }),
            }),
            PlayerLots = Industry.Hardware.Products.Select(model => new { model.Id, model.Inventory, model.InTransit, model.BinBook.Pending }),
            Silicon = HardwareDevelopment.SiliconSupply.OrderBy(row => row.Key, StringComparer.Ordinal),
            Starts = spotFoundryStarts.OrderBy(row => row.Key.Supplier, StringComparer.Ordinal).ThenBy(row => row.Key.Process)
                .Select(row => new { row.Key.Supplier, row.Key.Process, row.Value }),
        });

        void CheckInquiryRows(FoundryInquiryPressureSnapshot snapshot)
        {
            var groups = inquiries.GroupBy(row => (row.Site, row.Process)).ToArray();
            require(snapshot.Rows.Length == groups.Length && groups.All(group => snapshot.Rows.Any(row =>
                row.Site == group.Key.Site && row.Process == group.Key.Process &&
                row.VolumeBand == ExpectedBand(group.Select(order => (order.Baseline.Allocated, order.Expanded.Allocated))))),
                "a published lane must use its signed net increase, with no row for uncontacted sites");
            if (groups.Length > 0 && RegionalFoundries().Any(site => groups.All(group => group.Key.Site != site.Id)))
                observed.Add("uncontacted-site");
            if (snapshot.Rows.Any(row => row.VolumeBand > 0)) observed.Add("anonymous-next-month");
            foreach (var site in groups.GroupBy(group => group.Key.Site))
            {
                // A positive lane can be an opportunity even when another lane at the same site loses work.
                var signed = site.Select(group => group.Sum(row => (long)row.Expanded.Allocated - row.Baseline.Allocated)).ToArray();
                if (signed.Sum() == 0 && signed.Any(units => units > 0)) observed.Add("cross-process-opportunity");
            }
            foreach (var group in groups)
            {
                var moves = group.Select(row => (row.Baseline.Allocated, row.Expanded.Allocated)).ToArray();
                long net = moves.Sum(row => (long)row.Item2 - row.Item1);
                if (net == 0 && moves.Any(row => row.Item2 > row.Item1) && moves.Any(row => row.Item2 < row.Item1))
                    observed.Add("same-lane-zero-net");
                long prefix = 0;
                if (net == 1 && moves.Any(row => (prefix += (long)row.Item2 - row.Item1) > 1000))
                    observed.Add("late-net-cancellation");
                foreach (var inquiry in group.Where(row => row.Expanded.Allocated <= row.Baseline.Allocated))
                {
                    var limits = inquiry.Expanded.Limits;
                    if ((limits & FoundryInquiryLimits.Payment) != 0) observed.Add("unaffordable-inquiry");
                    if ((limits & FoundryInquiryLimits.Packaging) != 0) observed.Add("packaging-limited-inquiry");
                    if ((limits & FoundryInquiryLimits.Materials) != 0) observed.Add("materials-limited-inquiry");
                }
            }
        }

        void CheckNetBandExamples()
        {
            require(ExpectedBand(new[] { (1, 2), (1, 0) }) == 0 && ExpectedBand(new[] { (0, 1), (1, 0) }) == 0,
                "same-lane order substitution adds no capacity");
            require(ExpectedBand(new[] { (0, 1101), (1100, 0) }) == 1,
                "subtract the full negative leg before converting the total to a pressure band");
            require(ExpectedBand(new[] { (0, 10) }) == 2 && ExpectedBand(new[] { (10, 0) }) == 0 &&
                ExpectedBand(new[] { (0, 10), (10, 0) }) == 0, "a lane opportunity is not net site production or revenue");
        }

        static int ExpectedBand(IEnumerable<(int Baseline, int Expanded)> quantities)
        {
            long units = quantities.Sum(row => (long)row.Expanded - row.Baseline);
            return units switch { >= 1000 => 4, >= 100 => 3, >= 10 => 2, >= 1 => 1, _ => 0 };
        }

        static bool Close(double a, double b) => Math.Abs(a - b) <= 1e-8;
        static bool Remaining(double before, double after) => after >= 0 && (after <= before || Close(after, before));
        void OnFrozen(int month, ImmutableArray<EcoFoundryProposal> proposals)
        {
            require(month == GameMonth && frozen.IsDefault && !proposals.IsDefault, "proposal batch must freeze once in the approval month");
            frozen = proposals;
            priorLines = HardwareDevelopment.EcoFoundries.ToArray();
            priorResources = Resources();
            require(priorSiteSupply != null && RegionalFoundries().All(site => priorSiteSupply.TryGetValue(site.Id, out int units) &&
                units == site.MonthlyUnits), "freeze added active supply before approval");
            foreach (var proposal in proposals)
            {
                require(proposal.ObservedMonth == month - 1 && expectedPrior != null && expectedPrior.Rows.Any(row =>
                    row.Site == proposal.Site && row.Process == proposal.Process && row.VolumeBand == proposal.VolumeBand && row.HighUtilization),
                    "an application used a signal outside the released public pressure");
                require(proposal.Owner == 0 ? proposal.FounderIds.Length == PopRules.Founders : proposal.FounderIds.IsEmpty,
                    "application did not identify an existing company or a full founder team");
            }
            var existing = proposals.Where(row => row.Owner > 0).ToArray();
            require(existing.Select(row => row.Owner).Distinct().Count() == existing.Length &&
                existing.All(row => priorLines.All(line => line.Owner != row.Owner || !line.Pending(GameMonth))),
                "an owner reapplied for its own project while already pending");
            if (proposals.GroupBy(row => (row.Site, row.Process)).Any(group => group.Count() >= 2))
                observed.Add("concurrent-investors");
            if (existing.Any(row => priorLines.Any(line => line.Owner != row.Owner && line.Site == row.Site && line.Pending(GameMonth))))
                observed.Add("rival-project-isolation");
            GD.Print($"FAB R34 frozen month={month} applications={proposals.Length}");
        }

        void OnReviewed(int month, EcoFoundryProposal proposal, EcoFoundryLine line)
        {
            require(month == GameMonth && !frozen.IsDefault && reviews.Count < frozen.Length &&
                frozen[reviews.Count] == proposal, "review order differs from the frozen application order");
            var now = Resources();
            if (line == null)
                require(now == priorResources, "a rejected application used money, hires, registration or construction");
            else
            {
                require(now.Lines == priorResources.Lines + 1 && now.FabVouchers == priorResources.FabVouchers + 1 &&
                    now.Draws == priorResources.Draws + (proposal.Owner == 0 ? 1 : 0) &&
                    now.Hires == priorResources.Hires + proposal.FounderIds.Length &&
                    line.Site == proposal.Site && (proposal.Owner == 0 || line.Owner == proposal.Owner) &&
                    line.Units == proposal.Units && line.Ready == month + 4 && line.Coverage == null && EcoLineUnits(line) == 0,
                    "one approval must post one project with the corresponding resources and zero construction supply");
                var studio = RivalStudio(PopulationById(line.Owner)?.Name);
                require(studio?.CashCompany.CashBook.Vouchers.Count(row => row.Month == month && row.Kind == StudioCashKind.Investment &&
                    row.Source == "eco-foundry/" + line.Site && row.ExactAmount == -44_000m) == 1, "approved owner lacks its exact build debit");
            }
            priorResources = now;
            reviews.Add((proposal, line));
            if (reviews.Count == frozen.Length && reviews.Count > 0)
            {
                observed.Add("frozen-applications");
                observed.Add("pre-clearance-no-supply");
                GD.Print($"FAB R34 reviewed month={month} committed={reviews.Count(row => row.Line != null)} rejected={reviews.Count(row => row.Line == null)}");
            }
        }

        (int Lines, int Draws, int Register, int FabVouchers, int Hires) Resources() =>
            (HardwareDevelopment.EcoFoundries.Count, Industry.CapitalWindow?.Draws.Count ?? 0, Industry.CompanyRegister.Companies.Count,
             Population.Active.Select(company => RivalStudio(company.Name)?.CashCompany?.CashBook.Vouchers).Where(rows => rows != null)
                 .Sum(rows => rows.Count(row => row.Month == GameMonth && row.Kind == StudioCashKind.Investment &&
                     row.Source?.StartsWith("eco-foundry/", StringComparison.Ordinal) == true)),
             Population.Active.Sum(company => Recruitment.Roster(company.Name).Count));

        void AfterMarket(MonthClosePhase phase)
        {
            if (phase != MonthClosePhase.MarketOrderFulfillment) return;
            require(!frozen.IsDefault && reviews.Count == frozen.Length, "every frozen application must be reviewed once");
            require(priorLines.All(HardwareDevelopment.EcoFoundries.Contains), "an existing line changed without a transfer listing");
            var admitted = new List<EcoFoundryLine>();
            foreach (var (proposal, line) in reviews.Where(row => row.Line != null))
            {
                var company = PopulationById(line.Owner);
                require(company != null, "approved line has no registered operating company");
                var studio = RivalStudio(company.Name);
                var draw = Industry.CapitalWindow?.Draws.SingleOrDefault(row => row.CompanyId == line.Owner && row.Startup && row.Month == GameMonth);
                if (proposal.Owner > 0) { admitted.Add(line); continue; }
                require(company.Founded == GameMonth && draw != null, "new founder team has no real startup draw");
                string source = "eco-foundry/" + line.Site;
                var vouchers = studio.CashCompany.CashBook.Vouchers;
                string region = RegionalFoundries().Single(site => site.Id == line.Site).Region;
                var hires = Recruitment.Roster(company.Name);
                require(company.ParentId == -1 && !ControlsCorporateStudio(studio) && company.RegisteredOffice?.Region == region &&
                    company.Divisions.Count == 1 && company.Divisions[0].Kind == EmpireKind.Fab &&
                    company.Funding is { } funding && funding.Cash == (double)draw.Amount && draw.Round == CompanyEquityRound.Venture &&
                    vouchers.Count(row => row.Month == GameMonth && row.Kind == StudioCashKind.PaidIn && row.ExactAmount == draw.Amount) == 1 &&
                    vouchers.Count(row => row.Month == GameMonth && row.Kind == StudioCashKind.Investment && row.Source == source && row.ExactAmount == -44_000m) == 1 &&
                    line.Paid == 44_000m && line.Ready == GameMonth + 4 && EcoLineUnits(line) == 0 &&
                    hires.Count == PopRules.Founders && hires.Select(person => person.Id).Order().SequenceEqual(proposal.FounderIds) &&
                    hires.All(person => CareerApplicantRegion(person) == region) && EcoFabStaff(line.Owner) == hires.Count,
                    "startup must reconcile paid F22, the investment, local employees and the construction window");
                admitted.Add(line);
                GD.Print($"FAB R34 funded month={GameMonth} company={line.Owner} site={line.Site} equity={draw.Amount} investment={line.Paid} ready={line.Ready}");
            }
            attempt = admitted.OrderBy(line => line.Owner).ThenBy(line => line.Site, StringComparer.Ordinal).ToArray();
            if (reviews.Any(row => row.Proposal.Owner == 0 && row.Line != null)) observed.Add("real-funding-and-hires");
            if (reviews.GroupBy(row => row.Proposal.Site).Any(site => site.Count(row => row.Line != null) >= 2))
                observed.Add("multiple-feasible-projects");
            if (attempt.Length > 0 && priorLines.Any(line => line.Ready <= GameMonth && EcoLineUnits(line) == 0 &&
                attempt.Any(build => build.Site == line.Site))) observed.Add("unauthorized-transfer-rejected");
        }

        void FailAfterFunding()
        {
            if (aborted != null || attempt.Length == 0) return;
            aborted = attempt;
            abortedInquiries = inquiries.ToArray();
            abortedPressure = HardwareDevelopment.ReadPriorFoundryInquiryPressure(GameMonth + 1);
            throw new FabR34Abort();
        }

        void ObserveSupply(EcoFoundryLine startup)
        {
            var lines = HardwareDevelopment.EcoFoundries;
            var line = lines.FirstOrDefault(row => ReferenceEquals(row, startup)) ?? lines.FirstOrDefault(row => row == startup);
            if (line == null) return;
            var activeSites = AvailableEcoFoundrySites();
            var ready = lines.Where(row => row.Owner == line.Owner && row.Paid > 0 && row.Units > 0 && row.Ready >= 0 &&
                row.Ready <= GameMonth && GameMonth < row.Expires && activeSites.Contains(row.Site)).OrderBy(row => row.Ready).ToArray();
            int position = Array.FindIndex(ready, row => ReferenceEquals(row, line));
            int remainingStaff = Math.Max(0, EcoFabStaff(line.Owner) - Math.Max(0, position) * EcoFoundryLine.CrewSize);
            int expected = position < 0 ? 0 : EcoFoundryLine.StaffedUnits(line.Units, remainingStaff);
            int actual = EcoLineUnits(line);
            require(actual == expected,
                "Fab capacity must follow the committed line schedule and actual employees");
            if (actual > 0 && GameMonth == line.Ready) observed.Add("staffed-commissioning");
            var studio = RivalStudio(PopulationById(line.Owner)?.Name);
            string source = "eco-foundry/" + line.Site;
            bool fee = studio?.CashCompany.CashBook.Vouchers.Any(row => row.Month == GameMonth &&
                row.Kind == StudioCashKind.Contract && row.Source == source && row.ExactAmount > 0m) == true;
            if (!fee) return;
            require(ready.Any(row => row.Site == line.Site && EcoLineUnits(row) > 0) &&
                HardwareDevelopment.SiliconSupply.TryGetValue("vendor/" + line.Site, out var usage) &&
                usage.Month == GameMonth && usage.SpotWafers > 0 && usage.Billed > 0, "operator fee without an active site and paid spot evidence");
            observed.Add("paid-spot");
        }

        void CheckLegacySave()
        {
            var root = JsonNode.Parse(BuildSaveJson());
            var development = root?["industryCampaign"]?["Hardware"]?["Development"];
            if (development?["EcoFoundries"] is not JsonArray lines) return;
            using var original = JsonDocument.Parse(root.ToJsonString());
            var fresh = ReadIndustryCampaign(original.RootElement, GameMonth, true, CampaignStartYear);
            require(fresh.Hardware.Development.ReadPriorFoundryInquiryPressure(GameMonth + 1) == null,
                "a save without an observation must retain unknown pressure");
            // Exercise a legacy structural record through the normal reader, without touching running state.
            var old = new JsonObject { ["Owner"] = 1, ["Site"] = "legacy-qa", ["Units"] = 8,
                ["Ready"] = 4, ["Expires"] = 100, ["Paid"] = 44_000m };
            int index = lines.Count;
            lines.Add(old);
            using var legacy = JsonDocument.Parse(root.ToJsonString());
            var loaded = ReadIndustryCampaign(legacy.RootElement, GameMonth, true, CampaignStartYear);
            var line = loaded.Hardware.Development.EcoFoundries[index];
            require(line.Owner == 1 && line.Site == "legacy-qa" && line.Units == 8 && line.Ready == 4 &&
                line.Expires == 100 && line.Paid == 44_000m, "read must preserve the base legacy line fields");
            require(loaded.Hardware.Development.ReadPriorFoundryInquiryPressure(GameMonth + 1) == null,
                "a legacy production line cannot imply a pressure observation");
            covered.Add("legacy-save");
        }

        void CheckPressureStore()
        {
            var state = new IndustryHardwareDevelopmentState();
            require(state.ReadPriorFoundryInquiryPressure(2) == null, "new storage has unknown pressure");
            state.SealFoundryInquiryPressure(1, Array.Empty<FoundryInquiryPressureRow>());
            var empty = state.ReadPriorFoundryInquiryPressure(2);
            require(empty is { ObservedMonth: 1 } && !empty.Rows.IsDefault && empty.Rows.IsEmpty,
                "sealed empty pressure must differ from missing legacy history");
            string site = FoundryMarketRules.Config.Value.Offers.First().Id;
            var rows = new[] { new FoundryInquiryPressureRow(site, 0, 0, false),
                new FoundryInquiryPressureRow(site, 8, 4, true) };
            state.SealFoundryInquiryPressure(2, rows);
            state.SealFoundryInquiryPressure(2, Array.Empty<FoundryInquiryPressureRow>());
            require(state.ReadPriorFoundryInquiryPressure(3).Rows.SequenceEqual(rows), "second seal changed the same observed month");
            var packed = JsonSerializer.Serialize(state);
            var copy = JsonSerializer.Deserialize<IndustryHardwareDevelopmentState>(packed);
            var published = copy.ReadPriorFoundryInquiryPressure(3);
            require(published is { ObservedMonth: 2 } && published.Rows.SequenceEqual(rows) &&
                copy.ReadPriorFoundryInquiryPressure(4) == null && SamePressure(copy.ReadPriorFoundryInquiryPressure(2), empty),
                "pressure round trip lost rows or exposed an observation outside the following month");
            var emptyCopy = JsonSerializer.Deserialize<IndustryHardwareDevelopmentState>(JsonSerializer.Serialize(EmptyPressure()));
            require(emptyCopy.ReadPriorFoundryInquiryPressure(2) is { ObservedMonth: 1 } roundtrip &&
                !roundtrip.Rows.IsDefault && roundtrip.Rows.IsEmpty, "empty pressure must survive a round trip");

            static IndustryHardwareDevelopmentState EmptyPressure()
            {
                var state = new IndustryHardwareDevelopmentState();
                state.SealFoundryInquiryPressure(1, Array.Empty<FoundryInquiryPressureRow>());
                return state;
            }
        }

        void CheckCommittedPressure()
        {
            var justObserved = HardwareDevelopment.ReadPriorFoundryInquiryPressure(GameMonth + 1);
            var visibleNow = HardwareDevelopment.ReadPriorFoundryInquiryPressure(GameMonth);
            require(visibleNow == null || visibleNow.ObservedMonth == GameMonth - 1,
                "an investor received current, future or stale pressure");
            if (inquiries.Count > 0) require(justObserved != null, "real inquiries were never sealed");
            if (justObserved == null) return;
            CheckInquiryRows(justObserved);
            require(justObserved.ObservedMonth == GameMonth && !justObserved.Rows.IsDefault, "committed pressure must describe this close");
            if (visibleNow == null || visibleNow.ObservedMonth != justObserved.ObservedMonth) observed.Add("no-current-month-lookahead");
            if (justObserved.Rows.IsEmpty && covered.Contains("legacy-save")) observed.Add("observed-empty-vs-legacy-unknown");
            require(justObserved.Rows.All(row => !string.IsNullOrEmpty(row.Site) && row.Process is >= 0 and <= 8 &&
                row.VolumeBand is >= 0 and <= 4) && justObserved.Rows.Select(row => (row.Site, row.Process)).Distinct().Count() == justObserved.Rows.Length,
                "pressure must be one valid anonymized row per site and process");
            using var publicView = JsonDocument.Parse(JsonSerializer.Serialize(justObserved));
            RequireKeys(publicView.RootElement, nameof(FoundryInquiryPressureSnapshot.ObservedMonth), nameof(FoundryInquiryPressureSnapshot.Rows));
            foreach (var row in publicView.RootElement.GetProperty(nameof(FoundryInquiryPressureSnapshot.Rows)).EnumerateArray())
                RequireKeys(row, nameof(FoundryInquiryPressureRow.Site), nameof(FoundryInquiryPressureRow.Process),
                    nameof(FoundryInquiryPressureRow.VolumeBand), nameof(FoundryInquiryPressureRow.HighUtilization));
            GD.Print($"FAB R34 pressure observed={GameMonth} visible={GameMonth + 1} rows={justObserved.Rows.Length} positive={justObserved.Rows.Count(row => row.VolumeBand > 0)}");
            bool emptyToPositive = visibleNow is { Rows.IsEmpty: true } && justObserved.Rows.Any(row => row.VolumeBand > 0);
            if (covered.Contains("pressure-save-roundtrip") && covered.Contains("empty-to-positive-pressure")) return;
            using var saved = JsonDocument.Parse(BuildSaveJson());
            var reloaded = ReadIndustryCampaign(saved.RootElement, GameMonth, true, CampaignStartYear);
            require(SamePressure(reloaded.Hardware.Development.ReadPriorFoundryInquiryPressure(GameMonth + 1), justObserved) &&
                SamePressure(reloaded.Hardware.Development.ReadPriorFoundryInquiryPressure(GameMonth), visibleNow),
                "formal save/load lost pressure or moved its release month");
            if (justObserved.Rows.Any(row => row.VolumeBand > 0)) observed.Add("pressure-save-roundtrip");
            if (emptyToPositive) observed.Add("empty-to-positive-pressure");
        }

        void RequireKeys(JsonElement value, params string[] allowed) => require(
            value.EnumerateObject().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal)
                .SequenceEqual(allowed.OrderBy(name => name, StringComparer.Ordinal)),
            "public pressure contains an unexpected field");

        static bool SamePressure(FoundryInquiryPressureSnapshot first, FoundryInquiryPressureSnapshot second) =>
            first == null ? second == null : second != null && first.ObservedMonth == second.ObservedMonth && first.Rows.SequenceEqual(second.Rows);
    }
}
#endif
