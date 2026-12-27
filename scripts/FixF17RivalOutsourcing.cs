using System;
using System.Collections.Generic;
using System.Linq;

public sealed record FixF17RivalCommission(string Buyer, long WorkSerial, CommissionOrder Order)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public L3RivalCommissionTerms BackgroundTerms { get; init; }
}

public partial class IndustryCampaignData
{
    public List<FixF17RivalCommission> F17RivalCommissions { get; set; } = new();
}

public partial class GameManager
{
    private const CommissionService F17RivalService = CommissionService.Art;
    private static int F17CommissionDuration(CommissionService service) => service == CommissionService.ConsolePort ? 3 : 2;

    private bool F17CanProcure(AIStudio buyer, AIStudio.AIGameRelease game, int remaining, int workMonths) =>
        game.WorkSerial > 0 && remaining >= workMonths && F17IndependentCompany(buyer.Name) &&
        !Industry.F17ProcuredWork.Contains(CompetitorAI.GetRivalWorkId(buyer, game));

    private static bool F17BuyerCanFund(AIStudio buyer, decimal price) =>
        buyer.Wallet.Available >= price + buyer.EmployeeCount * (decimal)PopRules.ReservePerWorker;

    private bool F17CanFundNewRivalCommission(AIStudio buyer, decimal escrow) =>
        F17BuyerCanFund(buyer, escrow) && EcoGameStartupAllowsSpend(buyer, escrow);

#if DEBUG
    internal Action<AIStudio, long, string, decimal> QaBeforeF17RivalEscrow;
#endif

    // Valid for one synchronous matching pass. Only the winner gains a booking.
    private sealed record F17Bid(AIStudio Vendor, CommissionOrder Order, bool Preferred, long Revenue);

    private sealed class F17BidBook
    {
        private readonly GameManager _game;
        private readonly int _duration;
        private readonly Dictionary<string, F17Bid> _byVendor = new(StringComparer.Ordinal);
        private readonly SortedSet<F17Bid> _offers = new(Comparer<F17Bid>.Create((a, b) => {
            int result = a.Order.Fee.CompareTo(b.Order.Fee);
            if (result == 0) result = b.Preferred.CompareTo(a.Preferred);
            if (result == 0) result = a.Revenue.CompareTo(b.Revenue);
            if (result == 0) result = b.Vendor.Reputation.CompareTo(a.Vendor.Reputation);
            return result != 0 ? result : StringComparer.Ordinal.Compare(a.Vendor.Name, b.Vendor.Name);
        }));

        internal F17BidBook(GameManager game, int duration, AIStudio[] vendors)
        {
            _game = game;
            _duration = duration;
            foreach (var vendor in vendors) Offer(vendor);
        }

        private void Offer(AIStudio vendor)
        {
            if (_game.F17VendorBookings(vendor.Name) >= _game.F17VendorCapacity(vendor)) return;
            var order = _game.F17QuoteNamedCommission(F17RivalService, F17ServiceFee(F17RivalService), _game.GameMonth + _duration, vendor);
            if (!_game.EcoVendorAccepts(vendor, order.F17Escrow, _duration)) return;
            var bid = new F17Bid(vendor, order, _game.EcoIsSpecialistVendor(vendor.Name) || _game.EcoVendorHasBusiness(vendor.Name),
                _game.EcoVendorQuarterRevenue(vendor.Name, _game.GameMonth));
            _offers.Add(bid);
            _byVendor.Add(vendor.Name, bid);
        }

        internal F17Bid Select(AIStudio buyer)
        {
            // Affordability decreases monotonically with fee. Skip self, then test the best external bid.
            foreach (var bid in _offers)
                if (bid.Vendor.Name != buyer.Name) return _game.F17CanFundNewRivalCommission(buyer, bid.Order.F17Escrow) ? bid : null;
            return null;
        }

        internal void Signed(AIStudio vendor)
        {
            if (_byVendor.Remove(vendor.Name, out var previous)) _offers.Remove(previous);
            Offer(vendor);
        }
    }

    private F17Bid F17LimitedRivalBid(AIStudio buyer, AIStudio[] vendors, int duration, VentureDepth depth)
    {
        F17Bid best = null;
        foreach (var vendor in EcoLimitedVendors(buyer, vendors, 1701))
        {
            if (F17VendorBookings(vendor.Name) >= F17VendorCapacity(vendor)) continue;
            var order = F17QuoteNamedCommission(F17RivalService, F17ServiceFee(F17RivalService), GameMonth + duration, vendor);
            if (!F17CanFundNewRivalCommission(buyer, order.F17Escrow) || !EcoVendorAccepts(vendor, order.F17Escrow, duration)) continue;
            if (depth == VentureDepth.Light) return new(vendor, order, false, 0);
            if (best == null || order.Fee < best.Order.Fee) best = new(vendor, order, false, 0);
        }
        return best;
    }

    private void F17MatchRivalCommissions()
    {
        if (!HasIndustryCampaign || _gameOver || _competitor == null) return;
        EcoAutoAcceptOrders();
        int duration = F17CommissionDuration(F17RivalService);
        var publicOffers = OutsourceTaskPool.Where(task => task.F17Client != null && !task.Accepted && task.F17OfferMonth == GameMonth)
            .Select(task => (task.F17Client, task.F17Work)).ToHashSet();
        var busyBuyers = Industry.F17RivalCommissions.Select(contract => contract.Buyer).ToHashSet(StringComparer.Ordinal);
        AIStudio[] vendors = null;
        AIStudio[] limitedVendors = null;
        F17BidBook bids = null;
#if DEBUG
        bool reference = Environment.GetEnvironmentVariable("ECO_REFERENCE_PATH") == "1";
#endif
        bool demand = false;
        long baseFee = F17ServiceFee(F17RivalService);
        foreach (var (buyer, game, remaining) in _competitor.UpcomingReleases.OrderBy(row => row.monthsUntil)
            .ThenBy(row => row.studio.Name, StringComparer.Ordinal).ThenBy(row => row.game.WorkSerial))
        {
            if (busyBuyers.Contains(buyer.Name) || publicOffers.Contains((buyer.Name, game.WorkSerial)) ||
                !F17CanProcure(buyer, game, remaining, duration)) continue;
            demand = true;
            if (!F17CanFundNewRivalCommission(buyer, baseFee)) {
                EcoOrderTrace(EmpireKind.Games, "fundsRejected", buyer.Name);
                continue;
            }
            var depth = VentureDetail(buyer);
            F17Bid quote;
            if (depth != VentureDepth.Full)
            {
                limitedVendors ??= _competitor.OperatingStudios.Where(vendor => EcoCanSupplyServices(vendor, F17RivalService)).ToArray();
                quote = F17LimitedRivalBid(buyer, limitedVendors, duration, depth);
            }
            else
            {
                vendors ??= F17CommissionVendors(F17RivalService).ToArray();
#if DEBUG
                if (reference) {
                    var best = vendors.Where(vendor => vendor.Name != buyer.Name && F17VendorBookings(vendor.Name) < F17VendorCapacity(vendor))
                        .Select(vendor => (Vendor: vendor, Order: F17QuoteNamedCommission(F17RivalService, F17ServiceFee(F17RivalService), GameMonth + duration, vendor)))
                        .Where(bid => F17CanFundNewRivalCommission(buyer, bid.Order.F17Escrow) &&
                            EcoVendorAccepts(bid.Vendor, bid.Order.F17Escrow, duration))
                        .OrderBy(bid => bid.Order.Fee)
                        .ThenByDescending(bid => EcoIsSpecialistVendor(bid.Vendor.Name) || EcoVendorHasBusiness(bid.Vendor.Name))
                        .ThenBy(bid => EcoVendorQuarterRevenue(bid.Vendor.Name, GameMonth))
                        .ThenByDescending(bid => bid.Vendor.Reputation)
                        .ThenBy(bid => bid.Vendor.Name, StringComparer.Ordinal).FirstOrDefault();
                    quote = best.Order == null ? null : new(best.Vendor, best.Order, false, 0);
                } else
#endif
                {
                    bids ??= new(this, duration, vendors);
                    quote = bids.Select(buyer);
                }
            }
            string workId = CompetitorAI.GetRivalWorkId(buyer, game);
            if (quote == null)
            {
                if (!L3QueueRivalArt(buyer, game.WorkSerial, workId, baseFee, duration))
                {
                    var candidates = depth == VentureDepth.Full ? vendors : limitedVendors;
                    EcoOrderTrace(EmpireKind.Games, candidates.Length == 0 ? "noVendor" : "quoteRejected", buyer.Name);
                    continue;
                }
            }
            else
            {
#if DEBUG
                if (SteamManager.QaIsolationActive) QaBeforeF17RivalEscrow?.Invoke(buyer, game.WorkSerial, quote.Vendor.Name, quote.Order.F17Escrow);
#endif
                if (!F17CanFundNewRivalCommission(buyer, quote.Order.F17Escrow)) {
                    EcoOrderTrace(EmpireKind.Games, "fundsRejected", buyer.Name);
                    continue;
                }
                buyer.PostCash(-quote.Order.F17Escrow, StudioCashKind.Contract, "commission/" + workId, exact: -quote.Order.F17Escrow);
                Industry.F17RivalCommissions.Add(new(buyer.Name, game.WorkSerial, quote.Order));
                bids?.Signed(quote.Vendor);
                EcoOrderTrace(EmpireKind.Games, "signed", buyer.Name);
            }
            Industry.F17ProcuredWork.Add(workId);
            busyBuyers.Add(buyer.Name);
            OutsourceTaskPool.RemoveAll(task => !task.Accepted && task.F17Client == buyer.Name && task.F17Work == game.WorkSerial);
        }
        if (!demand) EcoOrderTrace(EmpireKind.Games, "noDemand");
    }

    private void F17SettleRivalCommissions(HashSet<CommissionOrder> assignments)
    {
        if (Industry.F17RivalCommissions.Count == 0) return;
        var workSlots = new Dictionary<(string Buyer, long WorkSerial), int>();
        for (int i = 0; i < _competitor.UpcomingReleases.Count; i++)
        {
            var row = _competitor.UpcomingReleases[i];
            workSlots.TryAdd((row.studio.Name, row.game.WorkSerial), i);
        }
        foreach (var contract in Industry.F17RivalCommissions)
        {
            var order = contract.Order;
            int slot = workSlots.GetValueOrDefault((contract.Buyer, contract.WorkSerial), -1);
            string source = $"{contract.Buyer}/{contract.WorkSerial}";
            bool buyerReady = slot >= 0 && F17IndependentCompany(contract.Buyer);
            if (contract.BackgroundTerms != null)
            {
                L3SettleRivalArt(contract, slot, buyerReady);
                continue;
            }
            if (buyerReady && F17AdvanceCommission(order, assignments.Contains(order)))
            {
                F17ApplyRivalCommission(slot, order.F17Escrow);
                F17PayCommission(order, contract.Buyer, source);
            }
            else if (!buyerReady || F17CommissionExpired(order))
            {
                EcoRefundBuyer(contract.Buyer, order.F17Escrow, "commission/refund/" + source);
                order.F17Escrow = 0;
                order.F17Failed = true;
            }
        }
        Industry.F17RivalCommissions.RemoveAll(contract => contract.Order.Delivered || contract.Order.F17Failed);
    }
}
