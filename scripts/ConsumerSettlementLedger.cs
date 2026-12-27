using System;
using System.Collections.Generic;
using System.Linq;
using WorldEconomy;

internal sealed record ConsumerPoolKey(int BusinessMonth, string Region, int IncomeBand);
internal sealed record ConsumerPurchaseKey(int BusinessMonth, int SellerLegalId, string Work, string Region,
    string Route, string Slice);
internal sealed record ConsumerBudgetEvent(int Sequence, string Kind, ConsumerPurchaseKey Purchase,
    long AvailableBeforeCents, long HeldBeforeCents, long AvailableAfterCents, long HeldAfterCents, long AmountCents);
internal sealed record ConsumerSellerControlFact(int SellerLegalId, string VoucherActor, int[] ControlChain);
internal sealed record ConsumerLineSource(int Month, string Work, string Region, double Price, ConsumerAward Award,
    ConsumerSettlementLedger Wallet, ConsumerSellerControlFact Seller, int AccountingMonth, bool OpeningProven, GameTradeSku Sku);
internal sealed record ConsumerTradeAuthorization(ConsumerPurchaseKey Purchase, ConsumerPoolKey Pool, int Units, long UnitCents,
    ConsumerSellerControlFact Seller, ConsumerAward Award = null, ConsumerSettlementLedger Wallet = null, int AccountingMonth = 0, GameTradeSku Sku = null);
internal sealed record ConsumerDelivery(int AccountingMonth, string DeliveryId, long DeliveredUnits,
    long ImmediateRefundUnits, long GrossCents, long ImmediateRefundCents, int SellerControlRoot,
    VoucherId PostedSource = null, string SellerControlChain = null);
internal sealed record ConsumerCapture(ConsumerPurchaseKey Purchase, ConsumerPoolKey Pool,
    long AuthorizedUnits, long UnitPriceCents, ConsumerDelivery Delivery, VoucherId Voucher);
internal sealed record ConsumerOpeningFunding(string Basis, decimal[] OpeningOpportunitiesByTaste, long[] FundsPerOpportunityCentsByTaste);
internal sealed record ConsumerPoolEvidence(ConsumerPoolKey Pool, ConsumerOpeningFunding Funding, long OpeningCents,
    ConsumerBudgetEvent[] Events, long AvailableCents, long HeldCents);
internal sealed record ConsumerSavedAuthorization(ConsumerPurchaseKey Purchase, ConsumerPoolKey Pool, long Units, long UnitPriceCents);
internal sealed record ConsumerSettlementSnapshot(int Version, ConsumerPoolEvidence[] Pools, ConsumerSavedAuthorization[] Authorizations, ConsumerCapture[] Captures, int SealedThrough);
internal sealed record ConsumerSettlementCoverage(string Channel = "directDigital", bool Preorders = false,
    bool DelayedRefunds = false, bool Hardware = false, bool Complete = false);
internal sealed record ConsumerSettlementEvidence(int Version, int AccountingMonth,
    ConsumerPoolEvidence[] Pools, ConsumerCapture[] Captures, ConsumerSettlementCoverage Coverage);

// Business-month pools. A new pool has one immutable source amount. Keep this object in the
// same save/rollback state as consumer choice once integrated. Host serializes checkout calls.
internal sealed class ConsumerSettlementLedger
{
    private sealed class Pool
    {
        internal readonly ConsumerOpeningFunding Funding;
        internal readonly long Opening;
        internal long Available;
        internal long Held;
        internal long HeldUnits;
        internal long ConsumedUnits;
        internal long OpeningUnits => checked((long)decimal.Floor(Funding.OpeningOpportunitiesByTaste.Sum()));
        internal readonly List<ConsumerBudgetEvent> Events = new();
        internal Pool(ConsumerOpeningFunding funding, long opening)
        {
            Funding = CloneFunding(funding);
            Opening = Available = opening;
        }
    }

    private sealed record Authorization(ConsumerPoolKey Pool, long Units, long UnitPriceCents, long Reserved);
    private readonly Dictionary<ConsumerPoolKey, Pool> pools = new();
    private readonly Dictionary<ConsumerPurchaseKey, Authorization> authorizations = new();
    private readonly Dictionary<ConsumerPurchaseKey, ConsumerCapture> captures = new();
    private readonly HashSet<ConsumerPurchaseKey> released = new();
    private readonly HashSet<string> deliveries = new(StringComparer.Ordinal);
    private int sealedThrough = -1;

    internal void OpenPool(ConsumerPoolKey key, ConsumerOpeningFunding funding)
    {
        if (key.BusinessMonth < 0 || string.IsNullOrEmpty(key.Region) || key.IncomeBand is < 0 or > 2 ||
            funding is not { Basis: "simulatedGameOpeningV1", OpeningOpportunitiesByTaste.Length: 4, FundsPerOpportunityCentsByTaste.Length: 4 } ||
            funding.OpeningOpportunitiesByTaste.Any(value => value < 0) || funding.FundsPerOpportunityCentsByTaste.Any(value => value < 0) ||
            funding.FundsPerOpportunityCentsByTaste.Distinct().Count() != 1)
            throw new ArgumentException("Invalid consumer opening funding");
        long opening = checked((long)decimal.Floor(funding.OpeningOpportunitiesByTaste
            .Zip(funding.FundsPerOpportunityCentsByTaste, (opportunities, cap) => opportunities * cap).Sum()));
        if (pools.TryGetValue(key, out var prior))
        {
            if (!prior.Funding.OpeningOpportunitiesByTaste.SequenceEqual(funding.OpeningOpportunitiesByTaste) ||
                !prior.Funding.FundsPerOpportunityCentsByTaste.SequenceEqual(funding.FundsPerOpportunityCentsByTaste))
                throw new InvalidOperationException("Conflicting consumer opening funding");
            return;
        }
        if (key.BusinessMonth <= sealedThrough) throw new InvalidOperationException("Consumer business month already sealed");
        pools.Add(key, new(funding, opening));
    }

    private static ConsumerOpeningFunding CloneFunding(ConsumerOpeningFunding funding) =>
        new(funding.Basis, funding.OpeningOpportunitiesByTaste.ToArray(), funding.FundsPerOpportunityCentsByTaste.ToArray());

    internal long AffordableUnits(ConsumerPoolKey key, long unitPriceCents)
    {
        if (unitPriceCents <= 0 || key.BusinessMonth <= sealedThrough || !pools.TryGetValue(key, out var pool) ||
            unitPriceCents > pool.Funding.FundsPerOpportunityCentsByTaste[0]) return 0;
        return Math.Min(pool.Available / unitPriceCents, pool.OpeningUnits - pool.HeldUnits - pool.ConsumedUnits);
    }

    internal static string RouteKey(GameTradeRoute route, IndustryMedium medium, string channelOwner) =>
        channelOwner != null ? null : route switch
        {
            GameTradeRoute.DirectDigital when medium == IndustryMedium.Digital => "directDigital",
            GameTradeRoute.DirectPhysical when Enum.IsDefined(medium) && medium != IndustryMedium.Digital => "directPhysical",
            _ => null
        };

    private static bool RouteSupported(string route, int version) =>
        route == "directDigital" || version == 2 && route == "directPhysical";

    private static bool ValidIntent(ConsumerPurchaseKey purchase, ConsumerPoolKey key, long units, long unitPriceCents) =>
        purchase != null && key != null && purchase.BusinessMonth == key.BusinessMonth && purchase.Region == key.Region &&
        purchase.SellerLegalId >= 0 && RouteSupported(purchase.Route, 2) && !string.IsNullOrEmpty(purchase.Work) &&
        !string.IsNullOrEmpty(purchase.Slice) && units > 0 && unitPriceCents > 0;

    internal bool TryAuthorize(ConsumerPurchaseKey purchase, ConsumerPoolKey key, long units, long unitPriceCents)
    {
        if (!ValidIntent(purchase, key, units, unitPriceCents)) throw new ArgumentException("Invalid consumer authorization");
        var intent = new Authorization(key, units, unitPriceCents, checked(units * unitPriceCents));
        if (authorizations.TryGetValue(purchase, out var prior))
        {
            if (prior != intent) throw new InvalidOperationException("Conflicting consumer authorization");
            return !released.Contains(purchase) && !captures.ContainsKey(purchase);
        }
        if (key.BusinessMonth <= sealedThrough || !pools.TryGetValue(key, out var pool) || pool.Available < intent.Reserved ||
            unitPriceCents > pool.Funding.FundsPerOpportunityCentsByTaste[0] ||
            units > pool.OpeningUnits - pool.HeldUnits - pool.ConsumedUnits) return false;
        Append(pool, purchase, "authorize", -intent.Reserved, intent.Reserved, intent.Reserved);
        pool.HeldUnits += units;
        authorizations.Add(purchase, intent);
        return true;
    }

    internal ConsumerCapture Capture(ConsumerPurchaseKey purchase, ConsumerDelivery delivery, VoucherId voucher)
    {
        if (!authorizations.TryGetValue(purchase, out var auth) || released.Contains(purchase))
            throw new InvalidOperationException("Consumer delivery has no live authorization");
        if ((long)delivery.AccountingMonth - purchase.BusinessMonth is < 0 or > 1 || string.IsNullOrEmpty(delivery.DeliveryId) || delivery.SellerControlRoot < 0 ||
            (delivery.PostedSource != null && delivery.PostedSource != voucher) ||
            (voucher == null && delivery.DeliveredUnits != delivery.ImmediateRefundUnits) ||
            (voucher != null && (voucher.Close != delivery.AccountingMonth || voucher.Business != "title-direct" ||
                voucher.Document != purchase.Work || voucher.Line <= 0 || string.IsNullOrEmpty(voucher.Actor))) ||
            delivery.DeliveredUnits <= 0 || delivery.DeliveredUnits > auth.Units ||
            delivery.ImmediateRefundUnits < 0 || delivery.ImmediateRefundUnits > delivery.DeliveredUnits ||
            delivery.GrossCents != checked(delivery.DeliveredUnits * auth.UnitPriceCents) ||
            delivery.ImmediateRefundCents != checked(delivery.ImmediateRefundUnits * auth.UnitPriceCents))
            throw new InvalidOperationException("Consumer delivery does not match authorization or voucher");
        var result = new ConsumerCapture(purchase, auth.Pool, auth.Units, auth.UnitPriceCents, delivery, voucher);
        if (captures.TryGetValue(purchase, out var prior))
        {
            if (prior != result) throw new InvalidOperationException("Conflicting consumer capture");
            return prior;
        }
        if (deliveries.Contains(delivery.DeliveryId)) throw new InvalidOperationException("Consumer delivery already captured");
        if (voucher != null && captures.Values.Any(c => c.Voucher == voucher &&
            (c.Purchase.Region != purchase.Region || c.Purchase.Route != purchase.Route ||
             c.Purchase.SellerLegalId != purchase.SellerLegalId ||
             c.UnitPriceCents != auth.UnitPriceCents || c.Delivery.SellerControlRoot != delivery.SellerControlRoot)))
            throw new InvalidOperationException("Incompatible consumer slices for one voucher");
        long net = delivery.GrossCents - delivery.ImmediateRefundCents;
        var pool = pools[auth.Pool];
        Append(pool, purchase, "capture", auth.Reserved - net, -auth.Reserved, net);
        pool.HeldUnits -= auth.Units;
        pool.ConsumedUnits += delivery.DeliveredUnits;
        captures.Add(purchase, result);
        deliveries.Add(delivery.DeliveryId);
        return result;
    }

    internal void Release(ConsumerPurchaseKey purchase)
    {
        if (!authorizations.TryGetValue(purchase, out var auth) || released.Contains(purchase)) return;
        if (captures.ContainsKey(purchase)) throw new InvalidOperationException("Cannot release captured consumer authorization");
        var pool = pools[auth.Pool];
        Append(pool, purchase, "release", auth.Reserved, -auth.Reserved, auth.Reserved);
        pool.HeldUnits -= auth.Units;
        released.Add(purchase);
    }

    private static void Append(Pool pool, ConsumerPurchaseKey purchase, string kind,
        long availableDelta, long heldDelta, long amount)
    {
        long available = checked(pool.Available + availableDelta);
        long held = checked(pool.Held + heldDelta);
        if (available < 0 || held < 0) throw new InvalidOperationException("Consumer budget overdrawn");
        pool.Events.Add(new(checked(pool.Events.Count + 1), kind, purchase, pool.Available, pool.Held, available, held, amount));
        pool.Available = available;
        pool.Held = held;
    }

    internal void SealThrough(int businessMonth)
    {
        if (businessMonth < sealedThrough) return;
        if (pools.Any(pair => pair.Key.BusinessMonth <= businessMonth && pair.Value.HeldUnits != 0))
            throw new InvalidOperationException("Consumer business month retains open authorizations");
        sealedThrough = businessMonth;
    }

    internal static ConsumerOpeningFunding OpeningFunding(ConsumerRegionDemand market, int band)
    {
        int count = ConsumerChoice.CohortCount / ConsumerChoice.IncomeBands;
        int start = band * count;
        return new("simulatedGameOpeningV1",
            market.Opening.Skip(start).Take(count).Select(value => (decimal)value).ToArray(),
            market.Funds.Skip(start).Take(count).Select(value => checked((long)decimal.Floor((decimal)value * 100))).ToArray());
    }

    internal bool ValidForFrame(int month, IReadOnlyDictionary<string, ConsumerRegionDemand> regions)
    {
        if (month < 0 || sealedThrough != month - 1 ||
            !(EconomicRegionCatalog.ActiveIds.ToHashSet(StringComparer.Ordinal).SetEquals(regions.Keys) ||
              EconomicRegionCatalog.LegacyIds.ToHashSet(StringComparer.Ordinal).SetEquals(regions.Keys)) ||
            pools.Keys.Any(key => key.BusinessMonth > month || EconomicRegionCatalog.LegacyId(key.Region) == null ||
                key.BusinessMonth == month && !regions.ContainsKey(key.Region)))
            return false;
        try
        {
            foreach (var (region, market) in regions)
                for (int band = 0; band < ConsumerChoice.IncomeBands; band++)
                {
                    if (!pools.TryGetValue(new(month, region, band), out var pool)) return false;
                    var expected = OpeningFunding(market, band);
                    if (!pool.Funding.OpeningOpportunitiesByTaste.SequenceEqual(expected.OpeningOpportunitiesByTaste) ||
                        !pool.Funding.FundsPerOpportunityCentsByTaste.SequenceEqual(expected.FundsPerOpportunityCentsByTaste)) return false;
                }
        }
        catch (OverflowException) { return false; }
        return true;
    }

    internal static int[] SplitPaidReach(int requested, long[] weights, long[] caps)
    {
        int count = ConsumerChoice.IncomeBands;
        if (requested < 0 || weights.Length != count || caps.Length != count ||
            Enumerable.Range(0, count).Any(i => weights[i] < 0 || caps[i] < 0 || caps[i] > weights[i]))
            throw new ArgumentException("Invalid consumer digital allocation");
        var result = new int[count];
        var active = Enumerable.Range(0, count).Where(i => caps[i] > 0).ToList();
        int left = (int)Math.Min(requested, caps.Sum());
        while (left > 0)
        {
            long totalWeight = active.Sum(i => weights[i]);
            var saturated = active.Where(i => (Int128)left * weights[i] >= (Int128)caps[i] * totalWeight).ToArray();
            if (saturated.Length != 0)
            {
                foreach (int i in saturated)
                {
                    result[i] = (int)caps[i];
                    left -= result[i];
                    active.Remove(i);
                }
                continue;
            }
            var remainders = new long[count];
            int extras = left;
            foreach (int i in active)
            {
                Int128 numerator = (Int128)left * weights[i];
                result[i] = (int)(numerator / totalWeight);
                remainders[i] = (long)(numerator % totalWeight);
                extras -= result[i];
            }
            foreach (int i in active.OrderByDescending(i => remainders[i]).ThenBy(i => i).Take(extras))
                result[i]++;
            break;
        }
        return result;
    }

    internal static bool HasOpeningTranche(ConsumerAward award, int requested, Func<int, long> allocated)
    {
        // An indivisible posting is unknown when opening provenance does not cover all requested copies.
        long fresh = Enumerable.Range(0, ConsumerChoice.IncomeBands)
            .Sum(band => Math.Max(0, award.OpeningAwardUnits(band) - allocated(band)));
        return requested > 0 && fresh >= requested;
    }

    internal static void RequireLiveAward(ConsumerChoiceState state, ConsumerSellerControlFact seller,
        string work, ConsumerAward quoted, ConsumerAward current, double price)
    {
        if (seller == null || state.CheckedOut.Contains(work) || current == null ||
            !ReferenceEquals(quoted, current) || price != current.Price)
            throw new InvalidOperationException("Covered consumer delivery lacks live provenance");
    }

    internal void ValidateAndAuthorizeLines(ConsumerChoiceState state, GameTradeLine[] lines, string work, int month,
        int accountingMonth, ConsumerSellerControlFact control)
    {
        if (!ReferenceEquals(this, state.Settlement) || state.LastMonth != month || state.CheckedOut.Contains(work) ||
            control == null || accountingMonth - month is < 0 or > 1)
            throw new InvalidOperationException("Stale consumer checkout context");
        foreach (var line in lines)
        {
            var source = line.ConsumerSource;
            var slices = line.ConsumerAuthorizations;
            if (source == null && slices == null && line.ConsumerPaymentShortfall == 0) continue;
            string route = RouteKey(line.Route, line.Sku.Medium, line.ChannelOwner);
            if (source == null || !ReferenceEquals(source.Wallet, this) || source.Month != month || source.Work != work ||
                source.Region != line.Region || source.Price != line.Price || source.AccountingMonth != accountingMonth ||
                source.Sku == null || source.Sku != line.Sku || route == null ||
                line.ConsumerPaymentShortfall < 0 || line.ConsumerPaymentShortfall > 0 && (route != "directPhysical" || !source.OpeningProven) ||
                line.ImportSource != null || line.Preorders != 0 || line.Used != 0 ||
                source.Seller == null || source.Seller.SellerLegalId != control.SellerLegalId || source.Seller.VoucherActor != control.VoucherActor ||
                !source.Seller.ControlChain.SequenceEqual(control.ControlChain) || source.OpeningProven != (slices != null) ||
                slices != null && slices.Sum(slice => (long)(slice?.Units ?? 0)) != (long)line.Paid + line.Refunds)
                throw new InvalidOperationException("Stale consumer delivery line");
            var award = state.Regions.GetValueOrDefault(line.Region)?.Awards.GetValueOrDefault(work);
            RequireLiveAward(state, control, work, source.Award, award, line.Price);
            foreach (var slice in slices ?? [])
                if (slice == null || !ValidIntent(slice.Purchase, slice.Pool, slice.Units, slice.UnitCents) ||
                    slice.Purchase.Route != route || slice.Purchase.BusinessMonth != source.Month || slice.Purchase.Work != source.Work ||
                    slice.Purchase.Region != source.Region || slice.Pool.Region != source.Region ||
                    slice.Purchase.SellerLegalId != source.Seller.SellerLegalId || !ReferenceEquals(slice.Seller, source.Seller) ||
                    !ReferenceEquals(slice.Award, source.Award) || !ReferenceEquals(slice.Wallet, source.Wallet) ||
                    slice.AccountingMonth != source.AccountingMonth || slice.Sku != source.Sku ||
                    slice.UnitCents / 100m != (decimal)source.Price)
                    throw new InvalidOperationException("Consumer authorization slice does not belong to this line");
        }
        AuthorizeBatch(lines.SelectMany(line => line.ConsumerAuthorizations ?? []).ToArray());
    }

    internal void AuthorizeBatch(ConsumerTradeAuthorization[] slices)
    {
        var keys = new HashSet<ConsumerPurchaseKey>();
        foreach (var slice in slices)
            if (slice == null || !ValidIntent(slice.Purchase, slice.Pool, slice.Units, slice.UnitCents) ||
                !keys.Add(slice.Purchase) || authorizations.ContainsKey(slice.Purchase))
                throw new InvalidOperationException("Duplicate or malformed consumer authorization batch");
        foreach (var group in slices.GroupBy(slice => slice.Pool))
        {
            long needed = group.Sum(slice => (long)slice.Units);
            long price = group.First().UnitCents;
            if (group.Any(slice => slice.UnitCents != price) || needed > AffordableUnits(group.Key, price))
                throw new InvalidOperationException("Consumer authorization batch exceeds opening budget");
        }
        foreach (var slice in slices)
            if (!TryAuthorize(slice.Purchase, slice.Pool, slice.Units, slice.UnitCents))
                throw new InvalidOperationException("Consumer authorization changed during commit");
    }

    internal static int[] RefundsBySlice(GameTradeLine line) => GameTradeMath.Split(line.Refunds,
        line.ConsumerAuthorizations.Select(slice => (double)slice.Units).ToArray());

    internal void RequireUnpostedLine(GameTradeLine line)
    {
        if (line.ConsumerAuthorizations.Any(slice => !authorizations.ContainsKey(slice.Purchase) ||
            released.Contains(slice.Purchase) || captures.ContainsKey(slice.Purchase)))
            throw new InvalidOperationException("Consumer delivery is not a fresh authorized line");
    }

    internal void CapturePostedLine(GameTradeLine line, Voucher posted)
    {
        var slices = line.ConsumerAuthorizations;
        var first = slices[0];
        var seller = first.Seller;
        var id = posted?.Id;
        long net = checked(first.UnitCents * line.Paid);
        string route = RouteKey(line.Route, line.Sku.Medium, line.ChannelOwner);
        if (id == null || posted.Entry is not Sale sale || sale.Product != Product.Games || !sale.CountsAsFinalConsumption ||
            sale.TicketPrice != first.UnitCents / 100m || sale.Gross != net / 100m || sale.Units != line.Paid ||
            id.Actor != seller.VoucherActor || id.Document != first.Purchase.Work || id.Business != "title-direct" ||
            posted.Area.ToString() != line.Region || route == null ||
            line.ImportSource != null || line.Preorders != 0 || line.Used != 0 || line.Refunds < 0 ||
            slices.Sum(slice => (long)slice.Units) != (long)line.Paid + line.Refunds ||
            slices.Any(slice => slice.Purchase.Work != id.Document || slice.Purchase.Region != line.Region || slice.Purchase.Route != route ||
                slice.UnitCents != first.UnitCents || slice.Seller != seller || slice.Purchase.SellerLegalId != seller.SellerLegalId) ||
            seller.ControlChain is not { Length: > 0 } || seller.ControlChain[0] != seller.SellerLegalId ||
            seller.ControlChain.Distinct().Count() != seller.ControlChain.Length)
            throw new InvalidOperationException("Consumer checkout does not match its original published line");
        var item = RegionalEconometrics.Key(Product.Games.ToString(), id.Actor, id.Document,
            line.Sku.Form.ToString(), line.Sku.ModelId, line.Sku.Medium.ToString(), line.Route.ToString(),
            line.B01System, line.B01SystemMajor.ToString(System.Globalization.CultureInfo.InvariantCulture),
            line.B01Device, line.ChannelOwner, line.ImportSource, null);
        if (sale.PriceItem != item) throw new InvalidOperationException("Consumer voucher SKU differs from delivery");
        var refundCounts = RefundsBySlice(line);
        for (int i = 0; i < slices.Length; i++)
        {
            var slice = slices[i];
            string deliveryId = FormattableString.Invariant($"{id.Close}/{id.Line}/{i}");
            var delivery = new ConsumerDelivery(id.Close, deliveryId, slice.Units, refundCounts[i],
                checked(slice.UnitCents * slice.Units), checked(slice.UnitCents * refundCounts[i]), seller.ControlChain[^1], id,
                string.Join("/", seller.ControlChain.Select(legal => legal.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            Capture(slice.Purchase, delivery, id);
        }
    }

    internal bool HasCapture(ConsumerPurchaseKey purchase) => captures.ContainsKey(purchase);

    internal bool MatchesVoucher(VoucherId voucher, long netUnits, long netCents)
    {
        if (voucher == null || netUnits <= 0 || netCents <= 0) return false;
        var slices = captures.Values.Where(c => c.Voucher == voucher).ToArray();
        return slices.Length > 0 && slices.Sum(c => c.Delivery.DeliveredUnits - c.Delivery.ImmediateRefundUnits) == netUnits &&
            slices.Sum(c => c.Delivery.GrossCents - c.Delivery.ImmediateRefundCents) == netCents;
    }

    internal ConsumerSettlementEvidence Read(int accountingMonth)
    {
        var observed = captures.Values.Where(c => c.Delivery.AccountingMonth == accountingMonth)
            .OrderBy(c => c.Voucher?.Line ?? 0).ThenBy(c => c.Purchase.BusinessMonth)
            .ThenBy(c => c.Purchase.Region, StringComparer.Ordinal).ThenBy(c => c.Purchase.SellerLegalId)
            .ThenBy(c => c.Purchase.Work, StringComparer.Ordinal).ThenBy(c => c.Purchase.Slice, StringComparer.Ordinal).ToArray();
        var relevant = observed.Select(c => c.Pool).ToHashSet();
        var evidencePools = pools.Where(p => relevant.Contains(p.Key) || p.Key.BusinessMonth == accountingMonth)
            .OrderBy(p => p.Key.BusinessMonth).ThenBy(p => p.Key.Region, StringComparer.Ordinal).ThenBy(p => p.Key.IncomeBand)
            .Select(p => new ConsumerPoolEvidence(p.Key, CloneFunding(p.Value.Funding), p.Value.Opening, p.Value.Events.ToArray(), p.Value.Available, p.Value.Held))
            .ToArray();
        bool physical = evidencePools.Any(pool => pool.Events.Any(ev => ev.Purchase.Route == "directPhysical"));
        return new(physical ? 2 : 1, accountingMonth, evidencePools, observed,
            physical ? new(Channel: "directDigital+directPhysical") : new());
    }

    internal ConsumerSettlementSnapshot Snapshot()
    {
        var orderedPools = pools.OrderBy(p => p.Key.BusinessMonth).ThenBy(p => p.Key.Region, StringComparer.Ordinal)
            .ThenBy(p => p.Key.IncomeBand)
            .Select(p => new ConsumerPoolEvidence(p.Key, CloneFunding(p.Value.Funding), p.Value.Opening,
                p.Value.Events.ToArray(), p.Value.Available, p.Value.Held)).ToArray();
        var intents = orderedPools.SelectMany(p => p.Events.Where(e => e.Kind == "authorize"))
            .Select(e => new ConsumerSavedAuthorization(e.Purchase, authorizations[e.Purchase].Pool,
                authorizations[e.Purchase].Units, authorizations[e.Purchase].UnitPriceCents)).ToArray();
        var completed = orderedPools.SelectMany(p => p.Events.Where(e => e.Kind == "capture"))
            .Select(e => captures[e.Purchase]).ToArray();
        int version = intents.Any(intent => intent.Purchase.Route == "directPhysical") ? 2 : 1;
        return new(version, orderedPools, intents, completed, sealedThrough);
    }

    internal static ConsumerSettlementLedger Restore(ConsumerSettlementSnapshot snapshot)
    {
        if (snapshot.Version is not (1 or 2)) throw new InvalidOperationException("Unknown consumer ledger version");
        if (snapshot.Authorizations.Any(a => !RouteSupported(a?.Purchase?.Route, snapshot.Version)) ||
            snapshot.Captures.Any(c => !RouteSupported(c?.Purchase?.Route, snapshot.Version)) ||
            snapshot.Pools.SelectMany(p => p.Events).Any(e => !RouteSupported(e?.Purchase?.Route, snapshot.Version)))
            throw new InvalidOperationException("Unsupported saved consumer checkout route");
        var ledger = new ConsumerSettlementLedger();
        var intents = snapshot.Authorizations.ToDictionary(a => a.Purchase);
        var completed = snapshot.Captures.ToDictionary(c => c.Purchase);
        foreach (var saved in snapshot.Pools)
        {
            if (ledger.pools.ContainsKey(saved.Pool)) throw new InvalidOperationException("Duplicate saved consumer pool");
            ledger.OpenPool(saved.Pool, saved.Funding);
            var pool = ledger.pools[saved.Pool];
            foreach (var ev in saved.Events)
            {
                int expectedSequence = checked(pool.Events.Count + 1);
                if (ev.Sequence != expectedSequence) throw new InvalidOperationException("Noncontiguous saved consumer events");
                if (ev.Kind != "authorize" && (!ledger.authorizations.TryGetValue(ev.Purchase, out var live) || live.Pool != saved.Pool))
                    throw new InvalidOperationException("Saved consumer event belongs to a different pool");
                switch (ev.Kind)
                {
                    case "authorize":
                        if (!intents.Remove(ev.Purchase, out var auth) || auth.Pool != saved.Pool ||
                            !ledger.TryAuthorize(ev.Purchase, auth.Pool, auth.Units, auth.UnitPriceCents))
                            throw new InvalidOperationException("Invalid saved consumer authorization");
                        break;
                    case "capture":
                        if (!completed.Remove(ev.Purchase, out var capture) ||
                            ledger.Capture(ev.Purchase, capture.Delivery, capture.Voucher) != capture)
                            throw new InvalidOperationException("Invalid saved consumer capture");
                        break;
                    case "release": ledger.Release(ev.Purchase); break;
                    default: throw new InvalidOperationException("Invalid saved consumer event kind");
                }
                if (pool.Events.Count != expectedSequence || pool.Events.LastOrDefault() != ev)
                    throw new InvalidOperationException("Saved consumer event fails replay");
            }
        }
        foreach (var saved in snapshot.Pools)
        {
            var pool = ledger.pools[saved.Pool];
            if (pool.Opening != saved.OpeningCents || pool.Available != saved.AvailableCents || pool.Held != saved.HeldCents ||
                pool.HeldUnits < 0 || pool.ConsumedUnits < 0 || pool.HeldUnits + pool.ConsumedUnits > pool.OpeningUnits)
                throw new InvalidOperationException("Saved consumer pool fails reconciliation");
        }
        if (intents.Count != 0 || completed.Count != 0) throw new InvalidOperationException("Unmatched saved consumer records");
        if (snapshot.SealedThrough < -1) throw new InvalidOperationException("Invalid sealed consumer month");
        ledger.SealThrough(snapshot.SealedThrough);
        return ledger;
    }

}
