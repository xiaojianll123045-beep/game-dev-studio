#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class GameManager
{
    private sealed class FabRevenueAbort : Exception { }

    internal string[] ProbeFabEntryRevenue()
    {
        var require = FabEntryProbe.Require;
        require(GameMonth == 0 && HardwareDevelopment.FoundryPaidRevenue == null, "revenue fixture must start with unknown history");
        var site = RegionalFoundries().Where(row => B08FoundryNodeCapacity(row, 1) > 0)
            .OrderBy(row => row.Id == "na").ThenByDescending(row => row.MonthlyUnits).FirstOrDefault();
        if (site == null) return ["available-foundry"];
        string[] names = CreateFabProbeBuyers(site, 500_000);

        const string operatorName = "QA Revenue Foundry";
        const string idleName = "QA Revenue Unopened Foundry";
        var owner = FundPopulationStartup(EmpireKind.Fab, null, operatorName, 8, null, 500_000, officeRegion: site.Region);
        var idle = FundPopulationStartup(EmpireKind.Fab, null, idleName, 8, null, 500_000, officeRegion: site.Region);
        require(owner != null && idle != null, "could not fund registered Fab operators");
        int ownerId = PopulationCompany(operatorName).Id, idleId = PopulationCompany(idleName).Id;
        HardwareDevelopment.EcoFoundries.Add(new(ownerId, site.Id, 12, 1, 100, 44_000m));
        HardwareDevelopment.EcoFoundries.Add(new(ownerId, site.Id, 12, 3, 100, 44_000m));
        HardwareDevelopment.EcoFoundries.Add(new(idleId, site.Id, 12, 9, 100, 44_000m));

        FoundryPaidRevenueRow prior = null;
        FoundryOperatorEvidenceRow priorOperator = null;
        FoundryOperatorEvidenceRow acceptedOperator = null;
        DmFoundryPaidSpotSample fixturePaid = null;
        (decimal Lower, decimal Upper) expectedBand = default;
        (int Spot, int Lot) openingRoom = default;
        string historyBefore = null;
        int fault = 0, reached = 0;
        bool sealedObserved = false;

        StudioMonthPhaseCompleted += ObservePhase;
        try
        {
            Close(); // Three payments by one permanent buyer, plus excluded payment types.
            require(HardwareDevelopment.FoundryPaidRevenue is { Length: 1 }, "first committed revenue snapshot missing");
            require(RowAt(1) == null, "a single buyer splitting three payments exposed its invoice");
            Close(); // Three independent buyers.
            var published = RowAt(2);
            require(published != null, "three paid, distinct buyers did not publish an amount band");
            require(ReadPriorDmFoundryPaidRevenue(3, site.Id) == null && ReadPriorDmFoundryPaidRevenue(2, site.Id) == null,
                "commit exposed a current or future month through the prior-month reader");
            CheckSaveRoundTrip();
            var monthTwoOperator = OperatorAt(2);
            require(monthTwoOperator is { OwnEffectiveUnits: 12, ReceivedOperatorShare: > 0m }, "month two did not commit actual 12-unit operator evidence");
            RivalStudio(operatorName).EmployeeCount = 16;
            PopulationById(ownerId).Divisions.Single(row => row.Kind == EmpireKind.Fab).Staff = 16;

            AbortAndCheck(1); // Actual cash debited, before the production Seal hook.
            AbortAndCheck(2); // After production Commit, still inside StudioMonthTransaction.Close.
            Close();
            require(HardwareDevelopment.FoundryPaidRevenue is { Length: 2 } history &&
                history[0].ObservedMonth == 2 && history[1].ObservedMonth == 3 && RowAt(2) == published && RowAt(3) != null &&
                OperatorAt(2) == monthTwoOperator && OperatorAt(3) is { OwnEffectiveUnits: 24, ReceivedOperatorShare: > 0m },
                "retry must retain month two exactly and publish a single month-three row");
            Close(); // Commit month four for the two-month business gap preflight fixture.
            CheckSaveRoundTrip();
        }
        finally { StudioMonthPhaseCompleted -= ObservePhase; }
        return [];

        void Close()
        {
            historyBefore = HistoryJson(HardwareDevelopment);
            prior = RowAt(GameMonth);
            priorOperator = OperatorAt(GameMonth);
            sealedObserved = false;
            fixturePaid = null;
            acceptedOperator = null;
            require(StepIndustryMonth() && sealedObserved && TransientEmpty(),
                "monthly commit did not finish and discard the transient collection");
        }

        void AbortAndCheck(int faultPoint)
        {
            int openingMonth = GameMonth;
            string previousHistory = HistoryJson(HardwareDevelopment);
            string previousHash = IndustryWorldHash();
            string[] parties = [.. names, operatorName, idleName];
            decimal[] wallets = parties.Select(name => RivalStudio(name).Wallet.Available).ToArray();
            require(HardwareDevelopment.FoundryPaidRevenue is { Length: 2 }, "fault fixture requires two committed snapshots");
            fault = faultPoint;
            reached = 0;
            try { Close(); }
            catch (FabRevenueAbort) { require(reached == faultPoint, "unexpected revenue fault point"); }
            finally { fault = 0; }
            require(reached == faultPoint && GameMonth == openingMonth && Kernel.Month == openingMonth && !Kernel.InFlight.HasValue &&
                HistoryJson(HardwareDevelopment) == previousHistory && IndustryWorldHash() == previousHash &&
                parties.Select(name => RivalStudio(name).Wallet.Available).SequenceEqual(wallets) && TransientEmpty(),
                $"fault {faultPoint} failed to restore both committed snapshots, buyer cash or temporary revenue");
            GD.Print($"FAB REVENUE rollback after {(faultPoint == 1 ? "payment" : "commit")} restored month={openingMonth}");
        }

        void ObservePhase(MonthClosePhase phase)
        {
            if (phase == MonthClosePhase.MarketPoolUpdate)
            {
                require(ReadPriorDmFoundryPaidRevenue(GameMonth, site.Id) == prior, "reader did not expose exactly the prior committed observation");
                var supplier = RegionalFoundries().Single(row => row.Id == site.Id);
                openingRoom = FabProbeCapacity(supplier, FabProbeProduct(false), 1);
                var before = ReadDmFoundryPaidSpot(GameMonth).SingleOrDefault(row => row.Site == site.Id);
                require(Kernel.InFlight == GameMonth && before == null, "fixture must pay before this site begins natural foundry clearance");
                var previousOwn = ReadDmFoundryOwnSettlements(GameMonth).SingleOrDefault(row => row.Site == site.Id && row.OperatorCompanyId == ownerId);
                var operatorStudio = RivalStudio(operatorName);
                decimal operatorWallet = operatorStudio.Wallet.Available;
                var vouchers = operatorStudio.CashCompany.CashBook.Vouchers;
                int voucherStart = vouchers.Count;
                decimal addedInvoices = 0m;
                for (int order = 0; order < 3; order++)
                    addedInvoices += BuyFabProbeLot(supplier, GameMonth == 1 ? names[0] : names[order], laneZero: false, spot: true, 110m);
                BuyFabProbeLot(supplier, names[1], laneZero: true, spot: true, 2_000m);
                BuyFabProbeLot(supplier, names[2], laneZero: false, spot: false, 2_000m);
                var captured = ReadDmFoundryPaidSpot(GameMonth).Single(row => row.Site == site.Id);
                require(captured.PaidBatches == (before?.PaidBatches ?? 0) + 3 &&
                    captured.DistinctBuyers == (before?.DistinctBuyers ?? 0) + (GameMonth == 1 ? 1 : 3) &&
                    captured.SupplierInvoice == (before?.SupplierInvoice ?? 0m) + addedInvoices && addedInvoices == 330m &&
                    captured.EffectiveSiteUnits == supplier.MonthlyUnits,
                    "anonymous collector included excluded payments or missed distinct fixture buyers");
                int ownUnits = GameMonth <= 2 ? 12 : 24;
                int[] expectedCrews = GameMonth <= 2 ? [12] : [12, 12];
                var actualFees = vouchers.Skip(voucherStart).Where(row => row.Source == "eco-foundry/" + site.Id &&
                    row.Kind == StudioCashKind.Contract && row.Month == GameMonth).Select(row => row.ExactAmount).ToArray();
                var expectedFees = Enumerable.Range(0, 3).SelectMany(_ => expectedCrews.Select(units =>
                    (decimal?)(decimal.Floor(110m * units / supplier.MonthlyUnits * .25m * 100m) / 100m))).ToArray();
                decimal addedShare = expectedFees.Sum() ?? 0m;
                acceptedOperator = ReadDmFoundryOwnSettlements(GameMonth).Single(row => row.Site == site.Id && row.OperatorCompanyId == ownerId);
                require(actualFees.SequenceEqual(expectedFees) && operatorStudio.Wallet.Available - operatorWallet == addedShare &&
                    acceptedOperator.OwnEffectiveUnits == ownUnits && acceptedOperator.EffectiveSiteUnits == supplier.MonthlyUnits &&
                    acceptedOperator.ReceivedOperatorShare == (previousOwn?.ReceivedOperatorShare ?? 0m) + addedShare,
                    "private evidence did not reconcile actual per-line payments and same-month capacity");
                fixturePaid = captured;
                CheckPriorOperator();
            }
            else if (phase == MonthClosePhase.MarketHardwareLifecycle)
            {
                var supplier = RegionalFoundries().Single(row => row.Id == site.Id);
                var after = FabProbeCapacity(supplier, FabProbeProduct(false), 1);
                GD.Print($"FAB REVENUE room month={GameMonth} site={site.Id} marketOpenSpot={openingRoom.Spot} postNaturalSpot={after.Spot} marketOpenLot={openingRoom.Lot} postNaturalLot={after.Lot}");
            }
            else if (phase == MonthClosePhase.MarketDemand)
            {
                require(fixturePaid != null && acceptedOperator != null, "month close reached natural settlement without the early fixture");
                var total = ReadDmFoundryPaidSpot(GameMonth).Single(row => row.Site == site.Id);
                var settled = ReadDmFoundryOwnSettlements(GameMonth).Single(row => row.Site == site.Id && row.OperatorCompanyId == ownerId);
                var actualShare = RivalStudio(operatorName).CashCompany.CashBook.Vouchers
                    .Where(row => row.Kind == StudioCashKind.Contract && row.Month == GameMonth && row.Source == "eco-foundry/" + site.Id)
                    .Sum(row => row.ExactAmount ?? 0m);
                require(total.PaidBatches >= fixturePaid.PaidBatches && total.DistinctBuyers >= fixturePaid.DistinctBuyers &&
                    total.SupplierInvoice >= fixturePaid.SupplierInvoice && total.EffectiveSiteUnits == fixturePaid.EffectiveSiteUnits &&
                    settled.EffectiveSiteUnits == total.EffectiveSiteUnits && settled.OwnEffectiveUnits == acceptedOperator.OwnEffectiveUnits &&
                    settled.ReceivedOperatorShare >= acceptedOperator.ReceivedOperatorShare && settled.ReceivedOperatorShare == actualShare,
                    "natural settlement reset fixture revenue, changed the settled capacity, or failed to reconcile actual operator vouchers");
                if (GameMonth <= 2) require(total == fixturePaid && settled == acceptedOperator, "early anonymity months must preserve their fixed totals");
                if (GameMonth == 3) require(total.PaidBatches > fixturePaid.PaidBatches && total.SupplierInvoice > fixturePaid.SupplierInvoice,
                    "month three must retain natural paid spot trades alongside fixture trades");
                acceptedOperator = settled;
                expectedBand = FoundryPaidRevenueSnapshot.InvoiceBand(total.SupplierInvoice);
                GD.Print($"FAB REVENUE pre-seal month={GameMonth} site={site.Id} batches={total.PaidBatches} natural={total.PaidBatches - fixturePaid.PaidBatches} buyers={total.DistinctBuyers} invoices={total.SupplierInvoice} siteUnits={settled.EffectiveSiteUnits} ownUnits={settled.OwnEffectiveUnits} share={settled.ReceivedOperatorShare}");
                CheckPriorOperator();
                require(_dmPendingFoundryPaidRevenue.Snapshot == null, "revenue sealed before the official Seal phase");
                if (fault == 1) Abort(1);
            }
            else if (phase == MonthClosePhase.MarketOrderFulfillment)
            {
                require(_dmPendingFoundryPaidRevenue.Snapshot is { } && HistoryJson(HardwareDevelopment) == historyBefore &&
                    ReadPriorDmFoundryPaidRevenue(GameMonth, site.Id) == prior &&
                    ReadPriorDmFoundryPaidRevenue(GameMonth + 1, site.Id) == null,
                    "Seal exposed uncommitted revenue or replaced prior revenue");
                var pending = _dmPendingFoundryPaidRevenue.Snapshot.Rows.SingleOrDefault(row => row.Site == site.Id);
                if (GameMonth == 1) require(pending == null, "one buyer cannot publish a revenue row");
                else require(pending != null && (pending.SupplierInvoiceLower, pending.SupplierInvoiceUpper) == expectedBand &&
                    (GameMonth != 2 || expectedBand == (256m, 512m)), "published band disagrees with the full settled total");
                require(_dmPendingFoundryPaidRevenue.OperatorSnapshot?.Rows.Single(row => row.Site == site.Id && row.OperatorCompanyId == ownerId) == acceptedOperator,
                    "Seal did not freeze the same-month private evidence");
                CheckPriorOperator();
                CheckPayback();
                sealedObserved = true;
            }
            else if (phase == MonthClosePhase.SolvencyReview && fault == 2)
            {
                require(sealedObserved && Kernel.Month == GameMonth && Kernel.InFlight == null &&
                    _dmPendingFoundryPaidRevenue.Snapshot == null && RowAt(GameMonth) != null && OperatorAt(GameMonth) == acceptedOperator &&
                    HistoryJson(HardwareDevelopment) != historyBefore, "post-commit fault never reached published history");
                Abort(2);
            }
        }

        bool TransientEmpty() => _dmFoundryPaidSpotMonth == -1 && _dmFoundryPaidSpot.Count == 0 &&
            _dmFoundryOwnSettlementMonth == -1 && _dmFoundryOwnSettlements.Count == 0 &&
            _dmPendingFoundryPaidRevenue.Snapshot == null && _dmPendingFoundryPaidRevenue.OperatorSnapshot == null;

        void CheckPriorOperator()
        {
            var company = PopulationById(ownerId);
            FoundryOperatorMonthEvidence? expected = priorOperator == null ? null :
                new(priorOperator.OwnEffectiveUnits, priorOperator.EffectiveSiteUnits, priorOperator.ReceivedOperatorShare);
            require(ReadPriorDmFoundryOperatorEvidence(GameMonth, site.Id, company) == expected &&
                ReadPriorDmFoundryOperatorEvidence(GameMonth + 1, site.Id, company) == null,
                "private reader exposed a pending month or changed prior payroll evidence");
        }

        void CheckPayback()
        {
            var proposal = new EcoFoundryProposal(GameMonth - 1, site.Id, 1, 4, 0, [], 12);
            var idleCompany = PopulationById(idleId);
            var idlePrior = ReadPriorDmFoundryOperatorEvidence(GameMonth, site.Id, idleCompany);
            var idleProposal = proposal with { Owner = idleId };
            if (GameMonth > 1) require(idlePrior is { OwnEffectiveUnits: 0, ReceivedOperatorShare: 0m }, "unopened operator must have explicit zero settlement evidence");
            if (prior == null)
            {
                require(!EcoFoundryInvestmentPaysBack(proposal, 12, 0m, 0m, 0m, 0m),
                    "missing prior revenue passed a zero-cost proposal");
                require(!EcoFoundryInvestmentPaysBack(idleProposal, 12, 0m, 0m, 0m, 0m), "zero ownership and absent public revenue passed the private fallback");
                if (GameMonth == 2) require(EcoFoundryInvestmentPaysBack(proposal with { Owner = ownerId }, 12, 0m, 0m, 0m, 0m),
                    "paid own settlement did not support an estimate while the public field was suppressed");
                return;
            }
            decimal conservative = prior.SupplierInvoiceLower * (.25m * (12m / (prior.EffectiveSiteUnits + 12m))) * 96m;
            require(EcoFoundryInvestmentPaysBack(idleProposal, 12, conservative / 2, 0m, 0m, 0m), "explicit zero ownership failed to use the public band");
            decimal optimistic = prior.SupplierInvoiceUpper * (.25m * (12m / (prior.EffectiveSiteUnits + 12m))) * 96m;
            require(conservative > 0m && EcoFoundryInvestmentPaysBack(proposal, 12, conservative / 2, 0m, 0m, 0m) &&
                !EcoFoundryInvestmentPaysBack(proposal, 12, (conservative + optimistic) / 2, 0m, 0m, 0m) &&
                !EcoFoundryInvestmentPaysBack(proposal with { ObservedMonth = GameMonth }, 12, 0m, 0m, 0m, 0m),
                "approval estimate ignored the prior invoice lower bound or accepted current-month evidence");
            if (GameMonth == 3)
            {
                decimal previousReturn = LifetimeReturn(prior.EffectiveSiteUnits, 12, prior.SupplierInvoiceLower);
                decimal mixedReturn = LifetimeReturn(prior.EffectiveSiteUnits, 24, prior.SupplierInvoiceLower);
                require(previousReturn > mixedReturn &&
                    EcoFoundryInvestmentPaysBack(proposal with { Owner = ownerId }, 12, (previousReturn + mixedReturn) / 2m, 0m, 0m, 0m),
                    "approval used current ownership instead of the prior settled capacity");
                require(LifetimeReturn(72, 12, 16_384m) >= 44_000m && LifetimeReturn(72, 24, 16_384m) < 44_000m,
                    "the fixed 44,000-cost counterexample must reverse its decision when current ownership is mixed in");
            }

            static decimal LifetimeReturn(int siteUnits, int ownUnits, decimal monthlyInvoices) =>
                monthlyInvoices * .25m * ((ownUnits + 12m) / (siteUnits + 12m) - (decimal)ownUnits / siteUnits) * 96m;
        }

        void Abort(int point) { reached = point; throw new FabRevenueAbort(); }

        FoundryPaidRevenueRow RowAt(int month) => HardwareDevelopment.FoundryPaidRevenue is { } history
            ? history.SingleOrDefault(snapshot => snapshot.ObservedMonth == month)?.Rows.SingleOrDefault(row => row.Site == site.Id)
            : null;

        FoundryOperatorEvidenceRow OperatorAt(int month) => HardwareDevelopment.FoundryOperatorEvidence is { } history
            ? history.SingleOrDefault(snapshot => snapshot.ObservedMonth == month)?.Rows.SingleOrDefault(row => row.Site == site.Id && row.OperatorCompanyId == ownerId)
            : null;

        static string HistoryJson(IndustryHardwareDevelopmentState development) => JsonSerializer.Serialize(new
        {
            development.FoundryPaidRevenue,
            development.FoundryOperatorEvidence
        });

        void CheckSaveRoundTrip()
        {
            var root = JsonNode.Parse(BuildSaveJson());
            using var saved = JsonDocument.Parse(root.ToJsonString());
            var reloaded = ReadIndustryCampaign(saved.RootElement, GameMonth, true, CampaignStartYear);
            string expected = HistoryJson(HardwareDevelopment);
            require(HistoryJson(reloaded.Hardware.Development) == expected, "save roundtrip changed either committed revenue snapshot");
            if (GameMonth == 4) CheckPreflightDates(root);
            using var history = JsonDocument.Parse(JsonSerializer.Serialize(HardwareDevelopment.FoundryPaidRevenue));
            foreach (var row in history.RootElement.EnumerateArray().SelectMany(snapshot => snapshot.GetProperty("Rows").EnumerateArray()))
                require(row.EnumerateObject().Select(field => field.Name).OrderBy(name => name, StringComparer.Ordinal).SequenceEqual(
                    new[] { "EffectiveSiteUnits", "Site", "SupplierInvoiceLower", "SupplierInvoiceUpper" }),
                    "published revenue disclosed buyer or transaction details");
            var transitional = root.DeepClone();
            require(Development(transitional).Remove("FoundryOperatorEvidence"), "save omitted private evidence");
            using var transitionDocument = JsonDocument.Parse(transitional.ToJsonString());
            var transition = ReadIndustryCampaign(transitionDocument.RootElement, GameMonth, true, CampaignStartYear).Hardware.Development;
            require(transition.FoundryOperatorEvidence == null &&
                JsonSerializer.Serialize(transition.FoundryPaidRevenue) == JsonSerializer.Serialize(HardwareDevelopment.FoundryPaidRevenue) &&
                JsonSerializer.Serialize(transition.FoundryInquiryPressure) == JsonSerializer.Serialize(HardwareDevelopment.FoundryInquiryPressure),
                "public-only transitional save did not retain both public windows");
            var development = Development(root);
            require(development.Remove("FoundryPaidRevenue") && development.Remove("FoundryInquiryPressure") && development.Remove("FoundryOperatorEvidence"),
                "save omitted a committed foundry window");
            using var legacy = JsonDocument.Parse(root.ToJsonString());
            var legacyDevelopment = ReadIndustryCampaign(legacy.RootElement, GameMonth, true, CampaignStartYear).Hardware.Development;
            require(legacyDevelopment.FoundryPaidRevenue == null && legacyDevelopment.FoundryInquiryPressure == null && legacyDevelopment.FoundryOperatorEvidence == null,
                "legacy missing foundry windows must remain unknown");
        }

        void CheckPreflightDates(JsonNode saved)
        {
            const string revenue = "FoundryPaidRevenue";
            const string pressure = "FoundryInquiryPressure";
            const string privateWindow = "FoundryOperatorEvidence";
            string[] windows = [pressure, revenue, privateWindow];
            var baseline = ReadCampaign(saved, GameMonth + 1);
            require(baseline.LastMonth == GameMonth && baseline.Kernel.Month == GameMonth,
                "outer month baseline did not retain the original settlement watermarks");
            foreach (string window in windows)
            {
                var future = saved.DeepClone();
                var history = Development(future)[window].AsArray();
                history[history.Count - 1]["ObservedMonth"] = GameMonth + 1;
                Reject(future, GameMonth + 1, window, GameMonth + 1);
            }

            // A gap after month one through month three has no World or Finance rows for months two and three.
            var gap = saved.DeepClone();
            var kernel = gap["industryCampaign"]["Kernel"];
            RemoveSkippedRows(kernel["World"].AsArray());
            RemoveSkippedRows(kernel["Finance"]["Statements"].AsArray());
            kernel["SkippedThrough"].AsArray().Add(3);
            // Keep the installed base, but start the historical SKU series after the unobserved gap.
            var campaign = gap["industryCampaign"];
            var sales = campaign["MarketDeviceSales"].AsArray();
            for (int i = sales.Count - 1; i >= 0; i--)
                if (sales[i]["Month"].GetValue<int>() < GameMonth) sales.RemoveAt(i);
            campaign["MarketDeviceHistoryFromMonth"] = GameMonth;
            campaign["FirstMarketDeviceSaleMonth"] = sales.Count == 0 ? null : JsonValue.Create(GameMonth);
            foreach (string window in windows)
            {
                var history = Development(gap)[window].AsArray();
                for (int i = history.Count - 1; i >= 0; i--)
                    if (history[i]["ObservedMonth"].GetValue<int>() != 4) history.RemoveAt(i);
            }
            var validGap = ReadCampaign(gap, GameMonth);
            var validDevelopment = validGap.Hardware.Development;
            require(validGap.LastMonth == 4 && validGap.Kernel.Month == 4 &&
                validGap.Kernel.SkippedThrough.SequenceEqual(new[] { 3 }) &&
                validGap.Kernel.World.Select(row => row.Month).SequenceEqual(new[] { 1, 4 }) &&
                validGap.Kernel.Finance.Statements.Select(row => row.Month).SequenceEqual(new[] { 1, 4 }) &&
                validDevelopment.FoundryPaidRevenue is { Length: 1 } revenueHistory && revenueHistory[0].ObservedMonth == 4 &&
                validDevelopment.FoundryInquiryPressure is { Length: 1 } pressureHistory && pressureHistory[0].ObservedMonth == 4 &&
                validDevelopment.FoundryOperatorEvidence is { Length: 1 } operatorHistory && operatorHistory[0].ObservedMonth == 4,
                "valid two-month gap must retain all month-four observations");
            foreach (string window in windows)
            {
                foreach (int skippedMonth in new[] { 2, 3 })
                {
                    var bad = gap.DeepClone();
                    var history = Development(bad)[window].AsArray();
                    var forged = history[0].DeepClone();
                    forged["ObservedMonth"] = skippedMonth;
                    // Retain a valid one-snapshot private length so its date check, not its length check, rejects the mutation.
                    if (window == privateWindow) history[0] = forged;
                    else history.Insert(0, forged);
                    Reject(bad, GameMonth, window, skippedMonth);
                }
            }
            var overCapacity = gap.DeepClone();
            var rows = Development(overCapacity)[privateWindow].AsArray()[0]["Rows"].AsArray();
            var ownerRow = rows.Single(row => row["Site"].GetValue<string>() == site.Id &&
                row["OperatorCompanyId"].GetValue<int>() == ownerId);
            var idleRow = rows.Single(row => row["Site"].GetValue<string>() == site.Id &&
                row["OperatorCompanyId"].GetValue<int>() == idleId);
            int siteUnits = ownerRow["EffectiveSiteUnits"].GetValue<int>();
            int ownUnits = ownerRow["OwnEffectiveUnits"].GetValue<int>();
            require(ownUnits > 0 && ownUnits <= siteUnits && idleRow["OwnEffectiveUnits"].GetValue<int>() == 0 &&
                idleRow["EffectiveSiteUnits"].GetValue<int>() == siteUnits, "over-capacity fixture lacks two valid operators at one site");
            idleRow["OwnEffectiveUnits"] = siteUnits - ownUnits;
            ReadCampaign(overCapacity, GameMonth);
            idleRow["OwnEffectiveUnits"] = siteUnits - ownUnits + 1;
            try { ReadCampaign(overCapacity, GameMonth); }
            catch (JsonException error) when (error.Message == "Foundry operators exceed the settled site capacity") { return; }
            require(false, "two individually valid operators exceeded the settled site capacity");

            static void RemoveSkippedRows(JsonArray rows)
            {
                for (int i = rows.Count - 1; i >= 0; i--)
                    if (rows[i]["Month"].GetValue<int>() is 2 or 3) rows.RemoveAt(i);
            }
            IndustryCampaignData ReadCampaign(JsonNode root, int outerMonth)
            {
                using var document = JsonDocument.Parse(root.ToJsonString());
                return ReadIndustryCampaign(document.RootElement, outerMonth, true, CampaignStartYear);
            }
            void Reject(JsonNode root, int outerMonth, string window, int observedMonth)
            {
                string reason = window switch
                {
                    pressure => "Invalid foundry inquiry pressure snapshot",
                    revenue => "Invalid foundry paid revenue snapshot",
                    _ => "Invalid foundry operator evidence month"
                };
                try { ReadCampaign(root, outerMonth); }
                catch (JsonException error) when (error.Message == reason) { return; }
                require(false, $"{window} admitted unobserved month {observedMonth} at outer month {outerMonth}");
            }
        }

        static JsonObject Development(JsonNode root) => root["industryCampaign"]["Hardware"]["Development"].AsObject();
    }

    private static readonly HardwareEngineeringWafer FabProbeWafer = new HardwareEngineeringWafer(200, 10, 1, 0, 1, 1, 1, 200, 0, 0, 100, 1, 1, 0, 200);

    private string[] CreateFabProbeBuyers(RegionalFoundry site, int capital)
    {
        var require = FabEntryProbe.Require;
        string[] names = ["QA Revenue Buyer A", "QA Revenue Buyer B", "QA Revenue Buyer C"];
        foreach (string name in names)
            require(FundPopulationStartup(EmpireKind.Software, null, name, 0, null, capital, officeRegion: site.Region) != null,
                "could not fund a registered revenue fixture buyer");
        require(names.Select(name => Industry.CompanyRegister.Find(IndustryReplay.StudioKey(name))).Distinct().Count() == 3 &&
            names.All(name => Industry.CompanyRegister.Find(IndustryReplay.StudioKey(name)) > 0),
            "fixture buyers must have three distinct permanent identities");
        return names;
    }

    private decimal BuyFabProbeLot(RegionalFoundry supplier, string name, bool laneZero, bool spot, decimal unitPrice)
    {
        var require = FabEntryProbe.Require;
        var buyer = RivalStudio(name);
        var product = FabProbeProduct(laneZero);
        decimal wallet = buyer.Wallet.Available;
        int buyerId = Industry.CompanyRegister.Find(IndustryReplay.StudioKey(name));
        int process = B08FoundryLane(product, FoundryProcess(product.Blueprint));
        var available = FabProbeCapacity(supplier, product, process);
        var before = Room();
        int requested = Math.Min(available.Lot, spot ? available.Spot : 1);
        var receipt = BuyRegionalFoundry(product, GameMonth, supplier, requested, unitPrice, 0m, 1, FabProbeWafer, buyer,
            supplier.Region, "qa-fab-revenue", laneZero, spot: spot);
        if (process == 0 && spot && receipt.Units > 0)
            B08RecordSpotFoundryStarts(supplier, GameMonth, process, receipt.Units);
        var after = Room();
        var invoice = product.InTransit.Count == 1 ? product.InTransit[0].FoundryPurchase?.Invoice : null;
        string trade = $"month={GameMonth} site={supplier.Id} buyer={buyerId} process={process} spot={spot}";
        GD.Print($"FAB REVENUE payment {trade} spotAvailable={available.Spot} lotAvailable={available.Lot} walletBefore={wallet} walletAfter={buyer.Wallet.Available} units={receipt.Units} cash={receipt.Cash} invoice={invoice} materials={before.Materials}/{after.Materials} packageRoom={before.Packages}/{after.Packages}");
        require(available.Lot == 1 && (!spot || available.Spot >= 1), $"fixture could not buy one unreserved unit before natural settlement {trade}");
        require(receipt.Units == 1 && receipt.Cash > 0, $"factory did not settle a paid unit {trade}");
        require(buyer.Wallet.Available < wallet, $"factory payment did not debit buyer wallet {trade}");
        require(invoice == unitPrice, $"factory did not queue one lot with its supplier invoice {trade}");
        return invoice.GetValueOrDefault();

        (double Materials, double Packages) Room()
        {
            var materials = SiliconFoundryMonth(supplier, GameMonth);
            double running = Math.Clamp(1 - FoundryOutage(supplier, GameMonth), 0, 1);
            double packages = process == 0 ? double.PositiveInfinity :
                Math.Max(0, SiliconPackagingCapacity(supplier, process) * running - materials.Packages);
            return (materials.Wafers, packages);
        }
    }

    private (int Spot, int Lot) FabProbeCapacity(RegionalFoundry supplier, IndustryHardwareProduct product, int process) =>
        (B08RemainingSpotUnits(supplier, GameMonth, process, process == 0 ? 1 : B08FoundryLoad(FabProbeWafer),
            packageLoad: 1 + SiliconCutRatio(product, FabProbeWafer)),
            LimitRegionalFoundryLot(product, supplier, GameMonth, process, 1, FabProbeWafer));

    private static IndustryHardwareProduct FabProbeProduct(bool laneZero) =>
        new() { Blueprint = new() { Process = 1, ChipId = laneZero ? "qa-revenue-kit" : null } };
}
#endif
