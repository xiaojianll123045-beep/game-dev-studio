#if DEBUG
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

public partial class IndustryLongrun
{
    private sealed class MarketPhaseTrace : IDisposable
    {
        private const string SoftwareQuoteStage = "Rival.Research.SoftwareQuote";
        private static readonly FieldInfo PhaseField = typeof(GameManager).GetField("_dmFirmRiskPhase",
            BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly IndustryLongrun probe;
        private readonly Process process;
        private readonly int month;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly object gate = new();
        private readonly Dictionary<string, (int Count, double MaxMs)> stageTotals = new();
        private readonly Dictionary<string, (int Count, double TotalMs, double MinMs, double MaxMs)> researchStageTotals = new();
        private readonly Timer ticker;
        private readonly Action<int, string, double, long> previousRivalSample;
        private readonly Action<int, string, bool> previousRivalBoundary;
        private readonly bool sampleFirstSoftwareQuote;
        private Action<FormattableString> previousSoftwareCandidateSample;
        private bool softwareQuoteSeen;
        private bool softwareQuoteSampling;
        private IncrementalHash softwareQuoteHash;
        private int softwareEventRows;
        private int softwareCandidates;
        private int softwareSystemRows;
        private int softwareQuoteRows;
        private string softwareWinner;
        private readonly Stack<(string Stage, double WallMs)> activeRivalStages = new();
        private MonthClosePhase? lastPhase;
        private MonthClosePhase? completed;
        private double lastCompletedAtMs;
        private double lastHeartbeatAtMs;
        private bool stopped;
        private bool rivalSettlementReturned;

        internal MarketPhaseTrace(IndustryLongrun probe, Process process, int month)
        {
            this.probe = probe;
            this.process = process;
            this.month = month;
            sampleFirstSoftwareQuote = month == 1 && Environment.GetEnvironmentVariable("GDT_MARKET_SOFTWARE_CANDIDATES") == "1";
            probe.Emit(new { kind = "profile_step_enter", month });
            previousRivalSample = GameManager.RivalCloseSample;
            GameManager.RivalCloseSample = SampleRival;
            previousRivalBoundary = GameManager.RivalCloseBoundary;
            GameManager.RivalCloseBoundary = RivalStageBoundary;
            ticker = new Timer(_ => Heartbeat(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
        }

        internal void PhaseCompleted(MonthClosePhase phase) => completed = phase;

        internal void PhaseReturned(MonthClosePhase phase, double elapsed)
        {
            lock (gate) {
                bool confirmed = completed == phase;
                double wall = clock.Elapsed.TotalMilliseconds;
                if (confirmed) {
                    lastPhase = phase;
                    lastCompletedAtMs = wall;
                    if (phase == MonthClosePhase.RivalSettlement) rivalSettlementReturned = true;
                }
                probe.Emit(new { kind = "profile_phase_returned", month, phase = phase.ToString(),
                    phaseMs = elapsed, wallMs = wall, completed = confirmed });
                if (confirmed && phase is MonthClosePhase.MarketPoolUpdate or MonthClosePhase.MarketHardwareLifecycle or
                    MonthClosePhase.MarketOrderFulfillment or MonthClosePhase.MarketReputationUpdate)
                    SampleMarketBoundary(phase, elapsed, wall);
            }
        }

        private void SampleMarketBoundary(MonthClosePhase phase, double elapsed, double wall)
        {
            bool opening = phase == MonthClosePhase.MarketPoolUpdate;
            var active = probe.game.DynamicMarketMonth;
            var retail = active?.Month == month ? active.Retail : null;
            var work = opening && retail != null ? probe.game.ReadDmRetailWorkSnapshot() : null;
            var quotes = opening ? retail?.Offers.Values.ToLookup(offer => offer.Kind) : null;
            var counters = retail?.Diagnostics?.Counters;
            var categories = Enum.GetValues<DmExposureProductKind>().Select(kind =>
            {
                var quoteRows = quotes?[kind];
                var saleQuotes = quoteRows?.Where(offer => offer.OnSale && offer.HouseholdRetail).ToArray();
                var counter = counters?.GetValueOrDefault(("all", kind));
                return new { kind = kind.ToString(), frozenQuotes = quoteRows?.Count(),
                    frozenSaleQuotes = saleQuotes?.Length,
                    minSaleUnitMinor = saleQuotes?.Length > 0 ? saleQuotes.Min(offer => offer.UnitMinor) : (long?)null,
                    candidateEvents = counter?.CandidateEvents, eligiblePersonOffers = counter?.BuyerQualifications,
                    incompatiblePersonOffers = counter?.Blocks.GetValueOrDefault(DmExposureBlock.Incompatible),
                    selectedPersonOffers = counter?.Decisions,
                    stockRequestedUnits = counter is { StockObserved: true } ? counter.StockRequested : (decimal?)null,
                    dynamicPaidOrFreeUnits = counter?.Delivered,
                    legacyDeliveredUnits = counter is { LegacyDeliveryObserved: true } ? counter.LegacyDelivered : (decimal?)null };
            }).ToArray();
            probe.Emit(new { kind = "profile_market_boundary", month, phase = phase.ToString(), phaseMs = elapsed,
                wallMs = wall, committed = false, retailClosed = retail?.Closed,
                freezeAndOpeningDecisionReturned = opening && retail != null,
                frozenQuoteCount = quotes == null ? (int?)null : retail.Offers.Count,
                managedProductRegions = retail?.Managed.Count, publicProductRegions = retail?.PublicListings.Count,
                retailWork = work,
                categories });
        }

        private void SampleRival(int productionMonth, string stage, double elapsed, long allocated)
        {
            previousRivalSample?.Invoke(productionMonth, stage, elapsed, allocated);
            lock (gate) {
                if (productionMonth == month && stage.StartsWith("Rival.Research", StringComparison.Ordinal))
                {
                    var totals = researchStageTotals.GetValueOrDefault(stage);
                    researchStageTotals[stage] = (totals.Count + 1, totals.TotalMs + elapsed,
                        totals.Count == 0 ? elapsed : Math.Min(totals.MinMs, elapsed), Math.Max(totals.MaxMs, elapsed));
                }
                var prior = stageTotals.GetValueOrDefault(stage);
                int count = prior.Count + 1;
                stageTotals[stage] = (count, Math.Max(prior.MaxMs, elapsed));
                if (count > 1 && count % 100 != 0 && elapsed < 1000) return;
                probe.Emit(new { kind = "profile_phase_detail", month, productionMonth, stage,
                    phaseMs = elapsed, wallMs = clock.Elapsed.TotalMilliseconds, allocatedBytes = allocated,
                    samples = count, maxMs = stageTotals[stage].MaxMs });
            }
        }

        private object ResearchTimingSnapshot(bool final) => new { final, rivalSettlementReturned,
            stages = researchStageTotals.ToDictionary(row => row.Key, row => new {
                count = row.Value.Count, totalMs = row.Value.TotalMs, minMs = row.Value.MinMs, maxMs = row.Value.MaxMs }) };

        private void Heartbeat()
        {
            lock (gate) {
                if (stopped) return;
                int marker = (int?)PhaseField?.GetValue(probe.game) ?? 0;
                string observedPhase = marker > 0 ? ((MonthClosePhase)(marker - 1)).ToString() : null;
                double wall = clock.Elapsed.TotalMilliseconds;
                process.Refresh();
                var stage = activeRivalStages.Count > 0 ? activeRivalStages.Peek() : ((string Stage, double WallMs)?)null;
                probe.Emit(new { kind = "profile_phase_progress", month, wallMs = wall,
                    sincePreviousHeartbeatMs = wall - lastHeartbeatAtMs,
                    researchTiming = ResearchTimingSnapshot(final: false),
                    observedPhase, lastCompletedPhase = lastPhase?.ToString(),
                    activeRivalStage = stage?.Stage, activeRivalStageMs = stage.HasValue ? wall - stage.Value.WallMs : (double?)null,
                    firstSoftwareQuoteProgress = softwareQuoteSampling ? new { candidateCount = softwareCandidates,
                        systemRows = softwareSystemRows, quoteRows = softwareQuoteRows, eventRows = softwareEventRows,
                        complete = false } : null,
                    sinceLastPhaseReturnedMs = wall - lastCompletedAtMs,
                    workingSetBytes = process.WorkingSet64, peakWorkingSetBytes = process.PeakWorkingSet64,
                    privateBytes = process.PrivateMemorySize64 });
                lastHeartbeatAtMs = wall;
            }
        }

        private void RivalStageBoundary(int productionMonth, string stage, bool started)
        {
            previousRivalBoundary?.Invoke(productionMonth, stage, started);
            lock (gate) {
                double wall = clock.Elapsed.TotalMilliseconds;
                if (started) {
                    activeRivalStages.Push((stage, wall));
                    probe.Emit(new { kind = "profile_rival_stage_enter", month, productionMonth, stage, wallMs = wall });
                    if (sampleFirstSoftwareQuote && !softwareQuoteSeen && productionMonth == month && stage == SoftwareQuoteStage)
                    {
                        softwareQuoteSeen = true;
                        softwareQuoteHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        softwareQuoteSampling = true;
                        previousSoftwareCandidateSample = GameManager.SoftwareCandidateSample;
                        GameManager.SoftwareCandidateSample = SampleSoftwareCandidate;
                    }
                } else {
                    double? elapsed = activeRivalStages.TryPeek(out var active) && active.Stage == stage
                        ? wall - activeRivalStages.Pop().WallMs : null;
                    probe.Emit(new { kind = "profile_rival_stage_return", month, productionMonth, stage,
                        wallMs = wall, stageMs = elapsed });
                    if (softwareQuoteSampling && stage == SoftwareQuoteStage)
                    {
                        StopSoftwareSampling();
                        EmitSoftwareQuoteSummary(wall, elapsed.HasValue && softwareWinner != null);
                    }
                }
            }
        }

        private void SampleSoftwareCandidate(FormattableString sample)
        {
            previousSoftwareCandidateSample?.Invoke(sample);
            lock (gate) {
                string row = sample.ToString(CultureInfo.InvariantCulture);
                byte[] utf8 = Encoding.UTF8.GetBytes(row);
                Span<byte> length = stackalloc byte[sizeof(uint)];
                BinaryPrimitives.WriteUInt32BigEndian(length, (uint)utf8.Length);
                softwareQuoteHash.AppendData(length);
                softwareQuoteHash.AppendData(utf8);
                softwareEventRows++;
                string format = sample.Format;
                if (format.StartsWith("candidate|", StringComparison.Ordinal)) softwareCandidates++;
                else if (format.StartsWith("system|", StringComparison.Ordinal)) softwareSystemRows++;
                else if (format.StartsWith("quote|", StringComparison.Ordinal)) softwareQuoteRows++;
                else if (format.StartsWith("winner|", StringComparison.Ordinal))
                    softwareWinner = row;
            }
        }

        private void StopSoftwareSampling()
        {
            GameManager.SoftwareCandidateSample = previousSoftwareCandidateSample;
            softwareQuoteSampling = false;
        }

        private void EmitSoftwareQuoteSummary(double wall, bool complete)
        {
            bool? selected = complete ? !softwareWinner.EndsWith("|none", StringComparison.Ordinal) : null;
            string hash = complete ? Convert.ToHexString(softwareQuoteHash.GetHashAndReset()) : null;
            softwareQuoteHash.Dispose();
            softwareQuoteHash = null;
            probe.Emit(new { kind = "profile_first_software_quote", month, wallMs = wall,
                complete, eventRows = softwareEventRows, orderedRowsSha256 = hash,
                hashFormat = "sha256-u32be-length-utf8-v1",
                candidateCount = softwareCandidates, systemRows = softwareSystemRows, quoteRows = softwareQuoteRows,
                winnerObserved = softwareWinner != null, selected, winnerEvidence = softwareWinner,
                unselectedReason = selected == false ? "production_reported_no_winner_without_reason" : null,
                evidenceScope = "quote_selection" });
        }

        public void Dispose()
        {
            lock (gate) {
                stopped = true;
                ticker.Dispose();
                if (softwareQuoteSampling) {
                    StopSoftwareSampling();
                    EmitSoftwareQuoteSummary(clock.Elapsed.TotalMilliseconds, false);
                }
                GameManager.RivalCloseSample = previousRivalSample;
                GameManager.RivalCloseBoundary = previousRivalBoundary;
                probe.Emit(new { kind = "profile_step_leave", month, wallMs = clock.Elapsed.TotalMilliseconds,
                    researchTiming = ResearchTimingSnapshot(final: true) });
            }
        }
    }
}
#endif
