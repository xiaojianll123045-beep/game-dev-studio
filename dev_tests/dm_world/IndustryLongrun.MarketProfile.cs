#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class IndustryLongrun
{
    private const int MarketProfileLastMonth = 120;
    private const long MarketProfileMemoryBudget = 4L * 1024 * 1024 * 1024;
    // Extended isolated profiling budgets: permit M30 trend measurement without changing production.
    private static readonly TimeSpan MarketProfileStepBudget = TimeSpan.FromSeconds(180);
    private static readonly TimeSpan MarketProfileRunBudget = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan MarketCheckpointStepBudget = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MarketCheckpointRunBudget = TimeSpan.FromMinutes(3);

    private static bool IsMarketProfile(string policy) => policy is "market-profile-v1" or "market-profile-hash-v1";

    private readonly record struct MarketMemory(long WorkingSetBytes, long PeakWorkingSetBytes,
        long PrivateBytes, long ManagedBytes, long GcHeapAtLastCollectionBytes, long TotalAllocatedBytes,
        int Gen0, int Gen1, int Gen2)
    {
        internal static MarketMemory Read(Process process)
        {
            process.Refresh();
            return new(process.WorkingSet64, process.PeakWorkingSet64, process.PrivateMemorySize64,
                GC.GetTotalMemory(forceFullCollection: false), GC.GetGCMemoryInfo().HeapSizeBytes,
                GC.GetTotalAllocatedBytes(precise: false), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        }

        internal bool OverBudget => PeakWorkingSetBytes >= MarketProfileMemoryBudget || PrivateBytes >= MarketProfileMemoryBudget;
    }

    private void EmitCheckpointMemory(Process process, int month, string stage, string boundary,
        MarketMemory? sampledMemory = null)
    {
        var memory = sampledMemory ?? MarketMemory.Read(process);
        Emit(new { kind = "profile_checkpoint_memory", month, stage, boundary,
            timestampMs = Stopwatch.GetElapsedTime(0, Stopwatch.GetTimestamp()).TotalMilliseconds, memory,
            gcCommittedAtLastCollectionBytes = GC.GetGCMemoryInfo().TotalCommittedBytes,
            memoryBudgetBytes = MarketProfileMemoryBudget,
            peakWorkingSetReachedBudget = memory.PeakWorkingSetBytes >= MarketProfileMemoryBudget,
            privateBytesReachedBudget = memory.PrivateBytes >= MarketProfileMemoryBudget });
    }

    private void SampleCheckpointLoadMemory(int loadedMonth, string stage, string boundary)
    {
        int nextMonth = loadedMonth + 1;
        if (!SteamManager.QaIsolationActive ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GDT_CHECKPOINT_DIAGNOSTIC_COMPANIES")) ||
            !int.TryParse(Environment.GetEnvironmentVariable("GDT_CHECKPOINT_DIAGNOSTIC_FIRST"), out int first) ||
            !int.TryParse(Environment.GetEnvironmentVariable("GDT_CHECKPOINT_DIAGNOSTIC_LAST"), out int last) ||
            nextMonth < first || nextMonth > last) return;
        using var process = Process.GetCurrentProcess();
        EmitCheckpointMemory(process, loadedMonth, stage, boundary);
    }

    private readonly record struct MarketCounts(int Groups, long ExactLayers, int FrozenAudiences, int FrozenGenreRows,
        long Arrivals, long Pending, long Contacts, int SurveySamples, int RetailReceipts, int BusinessLedger, int SurveyLedger)
    {
        internal static MarketCounts Read(DmCoreState market)
        {
            long layers = 0;
            foreach (var group in market.Cohorts.Groups) layers += group.Layers.Count;
            var genre = market.Genre;
            return new(market.Cohorts.Groups.Count, layers, genre.FrozenAudiences.Count, genre.Frozen.Count,
                genre.Arrivals.RowCount, CountRows(genre.Pending), CountRows(genre.Contacts),
                market.Survey.RecentSamples.Count, market.Retail.Receipts.Count,
                market.Business.Ledger.Count, market.Survey.Ledger.Count);
        }

        private static long CountRows<T>(SortedDictionary<int, List<T>> buckets)
        {
            long count = 0;
            foreach (var bucket in buckets) count += bucket.Value.Count;
            return count;
        }
    }

    private async Task<int> RunMarketProfile(int through, bool includeHash, DateOnly? checkpointEpoch = null,
        string output = null, bool save = false, string actualSlot = null)
    {
        bool diagnostics = Environment.GetEnvironmentVariable("DM_RETAIL_DIAGNOSTICS") == "1";
        bool phaseTrace = Environment.GetEnvironmentVariable("GDT_MARKET_PHASE_TRACE") == "1";
        bool retailTiming = !phaseTrace && Environment.GetEnvironmentVariable("GDT_MARKET_RETAIL_TIMING") == "1";
        bool extendedTiming = retailTiming && Environment.GetEnvironmentVariable("GDT_MARKET_STAGE_TIMING") == "1";
        var monthBudget = checkpointEpoch.HasValue ? MarketCheckpointStepBudget : MarketProfileStepBudget;
        var runBudget = checkpointEpoch.HasValue ? MarketCheckpointRunBudget : MarketProfileRunBudget;
        bool qaCloseHash = checkpointEpoch.HasValue && last > 0 && through - last == 1 && !save &&
            SteamManager.QaIsolationActive && !SteamManager.Initialized && Godot.DisplayServer.GetName() == "headless" &&
            Environment.GetEnvironmentVariable("GDT_QA_POST_CLOSE_HASH") == "1";
        bool enterpriseDiagnostics = diagnostics && Environment.GetEnvironmentVariable("GDT_MARKET_ENTERPRISE_TRACE") == "1";
        using var process = Process.GetCurrentProcess();
        var total = Stopwatch.StartNew();
        var epoch = checkpointEpoch ?? Epoch;
        var checkpointCompanies = (checkpointEpoch.HasValue ?
            Environment.GetEnvironmentVariable("GDT_CHECKPOINT_DIAGNOSTIC_COMPANIES") ?? "" : "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        int.TryParse(Environment.GetEnvironmentVariable("GDT_CHECKPOINT_DIAGNOSTIC_FIRST"), out int diagnosticFirst);
        int.TryParse(Environment.GetEnvironmentVariable("GDT_CHECKPOINT_DIAGNOSTIC_LAST"), out int diagnosticLast);
        bool ObserveCheckpointMemory(int month) => checkpointCompanies.Count > 0 &&
            month >= diagnosticFirst && month <= diagnosticLast;
        void Sample(int month, string stage, string boundary, MarketMemory? memory = null)
        {
            if (ObserveCheckpointMemory(month)) EmitCheckpointMemory(process, month, stage, boundary, memory);
        }
        if (checkpointEpoch.HasValue) {
            int days = epoch.AddMonths(last).DayNumber - epoch.DayNumber;
            Require(World.LastMonth == last && game.SettledBusinessDays == days, "wrong checkpoint opening watermark");
        }
        Emit(new { kind = "profile_start", month = last, seed, through, includeHash,
            boundarySnapshots = false, monthBudgetMs = monthBudget.TotalMilliseconds,
            runBudgetMs = runBudget.TotalMilliseconds, memoryBudgetBytes = MarketProfileMemoryBudget,
            assemblyMvid = typeof(GameManager).Assembly.ManifestModule.ModuleVersionId });
        if (enterpriseDiagnostics && World.AnnualHistory is { } annual)
            Emit(new { kind = "profile_annual_rules", month = last, annual.StartYear, annual.WorldSeed,
                annual.RulesVersion, annual.GenerationId, annual.DataFingerprint, annual.ModFingerprint, annual.SnapshotHash });
        if (checkpointEpoch.HasValue && last > 0) {
            // A loaded checkpoint is the input to the next selected month.
            Sample(last + 1, "load_world_hash", "before");
            long started = Stopwatch.GetTimestamp();
            string hash = game.IndustryWorldHash();
            var elapsed = Stopwatch.GetElapsedTime(started);
            var memory = MarketMemory.Read(process);
            Sample(last + 1, "load_world_hash", "after", memory);
            if (memory.OverBudget || elapsed >= monthBudget || total.Elapsed >= runBudget)
                return MarketProfileStop(memory.OverBudget ? "memory_budget" : "checkpoint_time_budget", last, memory,
                    ObserveCheckpointMemory(last + 1) ? "load_world_hash" : null);
            Emit(new { kind = "profile_checkpoint_loaded", month = last, hash, game.SettledBusinessDays,
                hashMs = elapsed.TotalMilliseconds });
        }
        for (int month = last + 1; month <= through; month++)
        {
            await Frame();
            var beforeCounts = MarketCounts.Read(game.DynamicMarket);
            var before = MarketMemory.Read(process);
            Sample(month, "month_opening", "before", before);
            if (before.OverBudget || total.Elapsed >= runBudget)
                return MarketProfileStop(before.OverBudget ? "memory_budget" : "run_time_budget", month, before,
                    ObserveCheckpointMemory(month) ? "month_opening" : null);
            // Flush the pre-step line so a blocked native or managed step still leaves its last boundary.
            Emit(new { kind = "profile_before", month, memory = before, counts = beforeCounts });
            bool checkpointDiagnostic = checkpointCompanies.Count > 0 && month >= diagnosticFirst && month <= diagnosticLast;
            if (checkpointDiagnostic) EmitCheckpointInventory(month, "opening", checkpointCompanies);
            CohortStorageSample? opening = null;
            var populationEvents = enterpriseDiagnostics ? new List<CompetitorPopulationEvent>() : null;
            var priorCompanies = enterpriseDiagnostics ? World.Population.Active.Select(company => company.Id).ToHashSet() : null;
            void ObservePopulation(CompetitorPopulationEvent row) => populationEvents.Add(row);
            double? openingSampleMs = null;
            var previousObserver = game.EcoPhaseElapsed;
            var trace = phaseTrace ? new MarketPhaseTrace(this, process, month) : null;
            var priorRivalSample = GameManager.RivalCloseSample;
            double? freezeRetailMs = null, decideRepresentativesMs = null;
            var phaseMetrics = extendedTiming ? new Dictionary<string, double>(StringComparer.Ordinal) : null;
            var detailMetrics = extendedTiming ? new Dictionary<string, (double Ms, long Bytes, int Calls)>(StringComparer.Ordinal) : null;
            if (retailTiming)
                GameManager.RivalCloseSample = (sampleMonth, name, elapsed, allocatedBytes) =>
                {
                    if (sampleMonth != month) return;
                    if (detailMetrics != null)
                    {
                        var prior = detailMetrics.GetValueOrDefault(name);
                        detailMetrics[name] = (prior.Ms + elapsed, prior.Bytes + allocatedBytes, prior.Calls + 1);
                    }
                    if (name == "MarketPool.FreezeRetail") freezeRetailMs = (freezeRetailMs ?? 0) + elapsed;
                    if (name == "MarketPool.Retail.DecideRepresentatives")
                        decideRepresentativesMs = (decideRepresentativesMs ?? 0) + elapsed;
                };
            if (trace != null) game.StudioMonthPhaseCompleted += trace.PhaseCompleted;
            if (diagnostics || phaseTrace || extendedTiming)
                game.EcoPhaseElapsed = (phase, elapsed) =>
                {
                    trace?.PhaseReturned(phase, elapsed);
                    if (phaseMetrics != null) phaseMetrics[phase.ToString()] = elapsed;
                    previousObserver?.Invoke(phase, elapsed);
                    if (diagnostics && phase == MonthClosePhase.MarketPoolUpdate && game.DynamicMarketMonth?.Month == month)
                    {
                        long sampleStart = Stopwatch.GetTimestamp();
                        opening = CohortStorageSample.Read(game.DynamicMarket, month);
                        openingSampleMs = Stopwatch.GetElapsedTime(sampleStart).TotalMilliseconds;
                    }
                };
            Sample(month, "month_close", "before");
            long allocationStart = GC.GetTotalAllocatedBytes(precise: false);
            long start = Stopwatch.GetTimestamp();
            bool closed;
            if (enterpriseDiagnostics) game.CompetitorPopulationChanged += ObservePopulation;
            string priorPhaseTrace = checkpointDiagnostic ? Environment.GetEnvironmentVariable("GDT_MARKET_PHASE_TRACE") : null;
            if (checkpointDiagnostic) Environment.SetEnvironmentVariable("GDT_MARKET_PHASE_TRACE", "1");
            try { closed = game.StepIndustryMonth(); }
            finally {
                if (checkpointDiagnostic) Environment.SetEnvironmentVariable("GDT_MARKET_PHASE_TRACE", priorPhaseTrace);
                if (enterpriseDiagnostics) game.CompetitorPopulationChanged -= ObservePopulation;
                if (diagnostics || phaseTrace || extendedTiming) game.EcoPhaseElapsed = previousObserver;
                if (trace != null) game.StudioMonthPhaseCompleted -= trace.PhaseCompleted;
                trace?.Dispose();
                if (retailTiming) GameManager.RivalCloseSample = priorRivalSample;
            }
            var step = Stopwatch.GetElapsedTime(start);
            long allocated = GC.GetTotalAllocatedBytes(precise: false) - allocationStart;
            var after = MarketMemory.Read(process);
            Sample(month, "month_close", "after", after);
            var afterCounts = MarketCounts.Read(game.DynamicMarket);
            bool clocksMatch = game.GameMonth == month && game.Kernel.Month == month && World.LastMonth == month &&
                game.SettledBusinessDays == epoch.AddMonths(month).DayNumber - epoch.DayNumber;
            if (closed && clocksMatch) last = month;
            Emit(new { kind = "profile_close", month, closeMs = step.TotalMilliseconds,
                allocatedBytes = allocated,
                productionRetailDiagnosticsEnabled = diagnostics, openingSampleMs,
                closed, clocksMatch, game.GameMonth, kernelMonth = game.Kernel.Month, game.SettledBusinessDays,
                memory = after, counts = afterCounts });
            Require(closed && clocksMatch, $"incomplete production close {month}");
            if (retailTiming)
            {
                Require(afterCounts.ExactLayers == 0, $"live cohort layers after close {month}");
                Emit(new { kind = "profile_retail_timing", month, freezeRetailMs, decideRepresentativesMs });
                if (extendedTiming)
                    Emit(new { kind = "profile_stage_timing", month, phases = phaseMetrics,
                        details = detailMetrics.Select(entry => new { stage = entry.Key, ms = entry.Value.Ms,
                            allocatedBytes = entry.Value.Bytes, calls = entry.Value.Calls }) });
            }
            if (checkpointDiagnostic) {
                EmitCheckpointInventory(month, "committed", checkpointCompanies);
                EmitCheckpointHouseholdLedger(month, checkpointCompanies);
                Emit(new { kind = "profile_checkpoint_diagnostic_end", month });
            }
            bool stopForTime = total.Elapsed >= runBudget;
            if (diagnostics)
            {
                long sampleStart = Stopwatch.GetTimestamp();
                var afterClose = CohortStorageSample.Read(game.DynamicMarket, month);
                if (retailTiming)
                    Require(opening is { } beforeClose && beforeClose.Households == afterClose.Households &&
                        afterClose.LiveLayers == 0, $"cohort conservation after close {month}");
                Emit(new { kind = "profile_cohort_boundaries", month,
                    openingPhase = "MarketPoolUpdate.completed", afterClosePhase = "StepIndustryMonth.returned",
                    representativeUnitScope = "frozen_classified_partitions",
                    opening, afterClose });
                EmitMarketActivity(month);
                if (enterpriseDiagnostics) {
                    EmitEnterpriseMarketActivity(month);
                    EmitMarketAcceptance(month, populationEvents, priorCompanies);
                }
                Emit(new { kind = "profile_diagnostic_cost", month, openingSampleMs,
                    postCloseSamplingAndWriteMs = Stopwatch.GetElapsedTime(sampleStart).TotalMilliseconds });
            }
            bool runTimeExceeded = stopForTime || total.Elapsed >= runBudget;
            string stopReason = after.OverBudget ? "memory_budget" : step >= monthBudget ?
                "month_time_budget" : runTimeExceeded ? "run_time_budget" : null;
            if (stopReason != null) {
                // Use the original close sample for the verdict, even when an optional hash is observed.
                if (qaCloseHash && !after.OverBudget && !runTimeExceeded)
                    ObserveQaCloseHash(process, month, step, total, stopReason);
                return MarketProfileStop(stopReason, month, after, ObserveCheckpointMemory(month) ? "month_close" : null);
            }
            if (qaCloseHash && ObserveQaCloseHash(process, month, step, total, stopReason) is { } hashStop)
                return hashStop;

            if (includeHash)
            {
                var hashBefore = MarketMemory.Read(process);
                Emit(new { kind = "profile_hash_before", month, memory = hashBefore });
                allocationStart = GC.GetTotalAllocatedBytes(precise: false);
                start = Stopwatch.GetTimestamp();
                string hash = game.IndustryWorldHash();
                var hashTime = Stopwatch.GetElapsedTime(start);
                allocated = GC.GetTotalAllocatedBytes(precise: false) - allocationStart;
                var hashAfter = MarketMemory.Read(process);
                Emit(new { kind = "profile_hash", month, hash, hashMs = hashTime.TotalMilliseconds,
                    allocatedBytes = allocated, memory = hashAfter });
                if (hashAfter.OverBudget || hashTime >= monthBudget || total.Elapsed >= runBudget)
                    return MarketProfileStop(hashAfter.OverBudget ? "memory_budget" : hashTime >= monthBudget ?
                        "hash_time_budget" : "run_time_budget", month, hashAfter);
            }
        }
        if (save) {
            Sample(last, "pre_save_world_hash", "before");
            var timer = Stopwatch.StartNew();
            string beforeHash = game.IndustryWorldHash();
            var memory = MarketMemory.Read(process);
            Sample(last, "pre_save_world_hash", "after", memory);
            if (memory.OverBudget || timer.Elapsed >= monthBudget || total.Elapsed >= runBudget)
                return MarketProfileStop(memory.OverBudget ? "memory_budget" : "checkpoint_time_budget", last, memory,
                    ObserveCheckpointMemory(last) ? "pre_save_world_hash" : null);
            if (checkpointCompanies.Count > 0 && last >= diagnosticFirst && last <= diagnosticLast)
                EmitCheckpointCompetitorPrices(last);
            var method = typeof(GameManager).GetMethod("SaveGame", Access, null, [typeof(string)], null);
            Sample(last, "save_game", "before");
            bool saved = (bool)method.Invoke(game, [Slot]);
            Sample(last, "save_game", "after");
            Require(saved, "official SaveGame failed");
            Sample(last, "save_inspection", "before");
            Require(SaveFileIO.Inspect(Slot, out _, out bool draft) && !draft, "saved checkpoint failed inspection");
            Sample(last, "save_inspection", "after");
            Sample(last, "post_save_world_hash", "before");
            string afterHash = game.IndustryWorldHash();
            Require(beforeHash == afterHash, "save changed canonical world hash");
            memory = MarketMemory.Read(process);
            Sample(last, "post_save_world_hash", "after", memory);
            if (memory.OverBudget || timer.Elapsed >= monthBudget || total.Elapsed >= runBudget)
                return MarketProfileStop(memory.OverBudget ? "memory_budget" : "checkpoint_time_budget", last, memory,
                    ObserveCheckpointMemory(last) ? "post_save_world_hash" : null);
            string checkpoint = Path.Combine(output, "checkpoint.json");
            Sample(last, "checkpoint_copy", "before");
            File.Copy(actualSlot, checkpoint);
            Sample(last, "checkpoint_copy", "after");
            Sample(last, "checkpoint_file_hash", "before");
            string checkpointSha = Sha(checkpoint);
            memory = MarketMemory.Read(process);
            Sample(last, "checkpoint_file_hash", "after", memory);
            if (memory.OverBudget || timer.Elapsed >= monthBudget || total.Elapsed >= runBudget)
                return MarketProfileStop(memory.OverBudget ? "memory_budget" : "checkpoint_time_budget", last, memory,
                    ObserveCheckpointMemory(last) ? "checkpoint_file_hash" : null);
            Emit(new { kind = "profile_checkpoint_saved", month = last, hash = beforeHash, checkpointSha,
                bytes = new FileInfo(checkpoint).Length, elapsedMs = timer.Elapsed.TotalMilliseconds });
        }
        Emit(new { kind = "profile_end", month = last, elapsedMs = total.Elapsed.TotalMilliseconds });
        return 0;
    }

    private int? ObserveQaCloseHash(Process process, int month, TimeSpan step, Stopwatch total, string closeStopReason)
    {
        var before = MarketMemory.Read(process);
        bool canObserve = !before.OverBudget && total.Elapsed < MarketCheckpointRunBudget;
        Emit(new { kind = "profile_qa_post_close_hash_before", month, closeMs = step.TotalMilliseconds,
            closeStopReason, canObserve, memory = before, checkpointVerified = false });
        string observationStopReason = before.OverBudget ? "memory_budget" : canObserve ? null : "run_time_budget";
        if (canObserve) {
            string hash = null;
            string error = null;
            long started = Stopwatch.GetTimestamp();
            try { hash = game.IndustryWorldHash(); }
            catch (Exception ex) { error = ex.GetType().Name; }
            var elapsed = Stopwatch.GetElapsedTime(started);
            var after = MarketMemory.Read(process);
            observationStopReason = after.OverBudget ? "memory_budget" : elapsed >= MarketCheckpointStepBudget ?
                "hash_time_budget" : total.Elapsed >= MarketCheckpointRunBudget ? "run_time_budget" : null;
            Emit(new { kind = "profile_qa_post_close_hash", month, closeStopReason, observationStopReason, error,
                hash = observationStopReason == null ? hash : null, hashMs = elapsed.TotalMilliseconds,
                allocatedBytes = after.TotalAllocatedBytes - before.TotalAllocatedBytes, memory = after, checkpointVerified = false });
            if (observationStopReason != null && closeStopReason == null)
                return MarketProfileStop(observationStopReason, month, after, "qa_post_close_hash");
        } else if (closeStopReason == null) {
            return MarketProfileStop(observationStopReason, month, before, "qa_post_close_hash");
        }
        return null;
    }

    private int MarketProfileStop(string reason, int attempted, MarketMemory memory, string stage = null)
    {
        if (stage != null) Emit(new { kind = "profile_checkpoint_budget_boundary", month = last, attempted, stage, reason,
            timestampMs = Stopwatch.GetElapsedTime(0, Stopwatch.GetTimestamp()).TotalMilliseconds,
            memoryBudgetBytes = MarketProfileMemoryBudget,
            peakWorkingSetReachedBudget = memory.PeakWorkingSetBytes >= MarketProfileMemoryBudget,
            privateBytesReachedBudget = memory.PrivateBytes >= MarketProfileMemoryBudget });
        Emit(new { kind = "profile_budget_stop", month = last, attempted, reason, memory });
        return 4;
    }

    private void EmitMarketActivity(int month)
    {
        var market = game.DynamicMarket;
        var studios = Rivals.Studios;
        var queued = Rivals.UpcomingReleases;
        var books = new HashSet<GameSalesAccount>();
        int releases = 0;
        foreach (var studio in studios)
        {
            foreach (var release in studio.Releases)
            {
                if (release.ReleaseMonth == month) releases++;
                if (release.MarketSales?.Account is { } account) books.Add(account);
            }
            foreach (var release in studio.DelistedSales.Values)
                if (release.Sales?.Account is { } account) books.Add(account);
        }
        if (World.ArchivedOriginalSales is { } archive)
            foreach (var entry in archive.Values)
                if (entry.Terms.Account is { } account) books.Add(account);
        var titles = books.Select(b => Booked(b, month)).ToArray();
        var retail = market.Retail.Receipts.Values.Where(r => r.Month == month)
            .GroupBy(r => (r.CategoryId, Source: r.Source ?? "unspecified"))
            .Select(g => new { g.Key.CategoryId, g.Key.Source, receipts = g.Count(),
                units = g.Sum(r => r.Units), paidReceipts = g.Count(r => r.UnitMinor > 0),
                paidUnits = g.Sum(r => r.UnitMinor > 0 ? r.Units : 0),
                grossMinor = g.Sum(r => checked(r.UnitMinor * r.Units)),
                payerSlices = g.Sum(r => r.Payers.Count) }).ToArray();
        var refunds = market.Retail.Refunds.Values.Where(r => r.Month == month)
            .GroupBy(r => market.Retail.Receipts.GetValueOrDefault(r.ReceiptId)?.CategoryId ?? "unmatched")
            .Select(g => new { categoryId = g.Key, entries = g.Count(), minor = g.Sum(r => r.Minor),
                revokingEntries = g.Count(r => r.Revokes) }).ToArray();
        var institution = market.Business.Ledger.Where(r => r.Month == month).GroupBy(r => r.Outcome)
            .Select(g => new { outcome = g.Key.ToString(), rows = g.Count(), seats = g.Sum(r => r.Seats), cents = g.Sum(r => r.Cents) }).ToArray();
        var surveyRows = market.Survey.Ledger.Values.Where(r => r.Month == month).ToArray();
        Emit(new { kind = "profile_market_activity", month, operatingAiStudios = studios.Count(s => s.IsOperating),
            queuedAiTitles = queued.Count, aiTitlesInProduction = queued.Count(r => r.game.Production != null),
            aiNewReleasesInCurrentRoster = releases, titleBookUnits = titles.Sum(r => r.Units),
            titleBookGross = titles.Sum(r => r.Gross), retail, refunds, institution,
            retainedSurveySamples = market.Survey.RecentSamples.Count,
            currentObservedSurveySamples = market.Survey.RecentSamples.Count(r => r.ObservedMonth == month),
            surveyLedgerRows = surveyRows.Length, surveyAcceptedMinor = surveyRows.Sum(r => r.AcceptedPrice) });
    }
}
#endif
