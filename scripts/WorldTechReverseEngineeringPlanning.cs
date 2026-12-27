using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record TeardownShipment(string Seller, int Sample, string Tech, string Kind, int FirstShipment, double Grade);

#if DEBUG
    private ReverseEngineeringStage BeginReverseEngineeringStage(string stage, int orders = -1) =>
        Environment.GetEnvironmentVariable("GDT_QA_REVERSE_ENGINEERING_TRACE") == "1" ? new(GameMonth, stage, orders) : null;

    private sealed class ReverseEngineeringStage : IDisposable
    {
        private readonly int _month;
        private readonly string _stage;
        private readonly System.Diagnostics.Stopwatch _timer;

        internal ReverseEngineeringStage(int month, string stage, int orders)
        {
            _month = month;
            _stage = stage;
            _timer = System.Diagnostics.Stopwatch.StartNew();
            Godot.GD.Print(FormattableString.Invariant($"REVERSE_ENGINEERING month={month} stage={stage} phase=begin orders={orders}"));
        }

        public void Dispose() => Godot.GD.Print(FormattableString.Invariant(
            $"REVERSE_ENGINEERING month={_month} stage={_stage} phase=end ms={_timer.Elapsed.TotalMilliseconds:F3}"));
    }
#endif

    private sealed class ReverseEngineeringPlanning
    {
        private readonly GameManager _game;
        private readonly ILookup<string, WorldTechTeardownOrder> _existing;
        private readonly Dictionary<string, int> _active;
        private List<TeardownShipment> _shipments;
#if DEBUG
        private readonly bool _trace = Environment.GetEnvironmentVariable("GDT_QA_REVERSE_ENGINEERING_TRACE") == "1";
        private long _indexTicks, _quoteTicks, _buyerCount, _shipmentChecks, _quoted, _attempts;
#endif

        internal ReverseEngineeringPlanning(GameManager game)
        {
            _game = game;
            // Each buyer is visited once. Its successful orders are tracked in the commit loop.
            // Restoration eligibility reads the completed book, which this phase never completes.
            _existing = game.Industry.TeardownOrders.ToLookup(order => order.CompanyId, StringComparer.Ordinal);
            _active = game.Industry.TeardownOrders.Where(order => !order.CompletedMonth.HasValue).Select(order => order.CompanyId)
                .Concat(game.Industry.RestorationOrders.Where(order => !order.CompletedMonth.HasValue).Select(order => order.CompanyId))
                .GroupBy(buyer => buyer, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        }

        internal int FreeSlots(string buyer, AIStudio studio) => ReverseEngineeringSlots(studio.EmployeeCount, _active.GetValueOrDefault(buyer));

        internal void RecordCommit(string buyer) => _active[buyer] = checked(_active.GetValueOrDefault(buyer) + 1);

        internal HashSet<string> PaidTeardownTechnologies(string buyer) => _existing[buyer]
            .Where(order => order.CompletedMonth.HasValue &&
                _game.HasReverseEngineeringPayment(PaymentId(order), buyer, order.OrderedMonth, order.Fee))
            .Select(order => order.TechId).ToHashSet(StringComparer.Ordinal);

        internal List<WorldTechTeardownOrder> QuoteBuyer(string buyer)
        {
            var quotes = new List<WorldTechTeardownOrder>();
            if (!ValidReverseEngineeringCompany(buyer)) return quotes;
            _shipments ??= ReadShipments();
#if DEBUG
            long start = _trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
#endif
            var existing = _existing[buyer].Select(order => order.TechId).ToHashSet(StringComparer.Ordinal);
            var eligible = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var sample in _shipments) {
                if (sample.Seller == buyer) continue;
                if (!eligible.TryGetValue(sample.Tech, out bool canQuote)) {
                    canQuote = !string.IsNullOrWhiteSpace(sample.Tech) && !existing.Contains(sample.Tech) &&
                        !_game.WorldTechnology.CanUse(buyer, sample.Tech);
                    eligible.Add(sample.Tech, canQuote);
                }
                if (canQuote) quotes.Add(_game.TeardownOrderFromShipment(buyer, sample));
            }
#if DEBUG
            if (_trace) {
                _quoteTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
                _shipmentChecks += _shipments.Count;
                _quoted += quotes.Count;
            }
#endif
            return quotes;
        }

        private List<TeardownShipment> ReadShipments()
        {
#if DEBUG
            using var stage = _game.BeginReverseEngineeringStage("shipment-index");
            long start = _trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
#endif
            var samples = new List<TeardownShipment>();
            foreach (var sample in _game.Industry.SoftwareSamples.AsEnumerable().Reverse())
                foreach (var (tech, grade) in sample.Technologies)
                    Add(sample.CompanyId, sample.Number, tech, "software", sample.Month, ReverseEngineeringBalance.Value.SoftwareGrade, grade);
            foreach (var product in _game.Hardware.Products)
                if (TryPlayerTeardownSample(_game.Industry, product, _game.GameMonth, out int first, out var board))
                    Hardware(PlayerTechCompany, product.Id, first, board);
            foreach (var firm in _game.MarketRivals.Firms) {
                string seller = RivalTechCompany(firm.Name);
                foreach (int model in firm.ShippedModels.Keys)
                    if (HasRivalSample(firm, model, _game.GameMonth, out var sale, out var board))
                        Hardware(seller, model, sale.FirstShipment, board);
            }
#if DEBUG
            if (_trace) _indexTicks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
#endif
            return samples;

            void Hardware(string seller, int id, int first, IndustryHardwareBlueprint board)
            {
                double grade = _game.RivalArchitectureVisibility(board, first);
                foreach (string tech in RivalProductTechnologies(board)) Add(seller, id, tech, "hardware", first, grade);
            }

            void Add(string seller, int id, string tech, string kind, int first, double grade, double? softwareGrade = null)
            {
                if (first < 0 || first > _game.GameMonth || !ValidReverseEngineeringCompany(seller) ||
                    !_game.WorldTechnology.IsAvailable(tech) ||
                    _game.WorldTechnology.Receipt(tech, SampleReceiptId(seller, id, kind)) is not { } receipt ||
                    !IsShipmentReceipt(receipt, seller, first, kind) ||
                    softwareGrade is double shipped && (receipt.RestorationGrade ?? 1) != shipped) return;
                samples.Add(new(seller, id, tech, kind, first, grade * (receipt.RestorationGrade ?? 1)));
            }
        }

        [System.Diagnostics.Conditional("DEBUG")]
        internal void ObserveBuyer()
        {
#if DEBUG
            if (_trace) _buyerCount++;
#endif
        }

        [System.Diagnostics.Conditional("DEBUG")]
        internal void ObserveCommitAttempt()
        {
#if DEBUG
            if (_trace) _attempts++;
#endif
        }

        [System.Diagnostics.Conditional("DEBUG")]
        internal void ReportProgress()
        {
#if DEBUG
            if (_trace && (_buyerCount == 1 || _buyerCount % 64 == 0)) Report();
#endif
        }

        [System.Diagnostics.Conditional("DEBUG")]
        internal void Report()
        {
#if DEBUG
            if (_trace) {
                double scale = 1000d / System.Diagnostics.Stopwatch.Frequency;
                Godot.GD.Print(FormattableString.Invariant($"REVERSE_ENGINEERING month={_game.GameMonth} buyers={_buyerCount} indexed={_shipments?.Count ?? 0} indexMs={_indexTicks * scale:F3} quoteMs={_quoteTicks * scale:F3} shipmentChecks={_shipmentChecks} quotes={_quoted} commitAttempts={_attempts}"));
            }
#endif
        }
    }
}
