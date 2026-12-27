using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal bool DmRetailManaged(string region, string productId) =>
        DynamicMarketMonth?.Retail?.Managed.Contains((region, productId)) == true;

    private static bool DmRetailRoute(DmRetailOffer offer, long price, string platform, string system, int major, string hardware) =>
        offer.UnitMinor == price && (platform == null || offer.PlatformId == platform) &&
        (system == null || offer.SystemId == null || offer.SystemId == system) &&
        (major <= 0 || offer.SystemMajor <= 0 || offer.SystemMajor == major) &&
        (hardware == null || offer.RequiredDeviceId == null || offer.RequiredDeviceId == hardware);

    internal int DmRetailLimit(string region, string productId, int requested, long unitMinor,
        string platformId = null, string systemId = null, int alreadyPlanned = 0, int systemMajor = 0, string hardwareId = null, string offerKey = null)
    {
        if (!DmRetailManaged(region, productId)) return requested;
        var active = DynamicMarketMonth;
        long live = DmRetailCheckoutSlices(active, region, productId, unitMinor, platformId, systemId, systemMajor, hardwareId, offerKey)
            .Sum(slice => slice.Units);
        return (int)Math.Min(Math.Max(0, requested), Math.Max(0, live - alreadyPlanned));
    }

    internal void DmRetailDelivered(string region, string productId, string receiptId, int units, long unitMinor,
        string platformId = null, string systemId = null, int systemMajor = 0, string hardwareId = null, string offerKey = null)
    {
        if (units <= 0 || !DmRetailManaged(region, productId)) return;
        var active = DynamicMarketMonth;
        var book = DynamicMarket.Retail;
        string fingerprint = DmExposurePools.Key(region, productId, DmExposurePools.Number(unitMinor),
            platformId, systemId, DmExposurePools.Number(systemMajor), hardwareId, offerKey);
        if (book.Receipts.TryGetValue(receiptId, out var posted))
        {
            if (posted.Month != active.Month || posted.ProductId != productId || posted.Units != units || posted.UnitMinor != unitMinor ||
                posted.QuoteFingerprint != null && posted.QuoteFingerprint != fingerprint)
                throw new InvalidOperationException("Conflicting household retail receipt");
            return;
        }
        var hardwareCheckout = active.Retail.HardwareCheckouts.GetValueOrDefault((region, productId));
        if (hardwareCheckout != null && (hardwareCheckout.Units != units || hardwareCheckout.UnitMinor != unitMinor))
            throw new InvalidOperationException("Hardware delivery differs from its approved checkout");
        IEnumerable<DmRetailCheckoutSlice> slices = hardwareCheckout?.Slices ?? DmRetailCheckoutSlices(active, region, productId, unitMinor,
            platformId, systemId, systemMajor, hardwareId, offerKey);
        int left = units;
        DmRetailOffer fulfilled = null;
        var audience = new List<DmRetailAudience>();
        var equipped = new List<DmRetailLayer>();
        var payers = new List<DmRetailPayerSlice>();
        var planned = new List<(DmRetailCheckoutSlice Slice, DmCohortFulfilment Result)>();
        foreach (var slice in slices)
        {
            if (left == 0) break;
            var (intent, layer, authorized, payment) = slice;
            var offer = intent.Offer;
            long take = Math.Min(left, authorized);
            if ((offer.Kind == DmExposureProductKind.Hardware) != (hardwareCheckout != null) ||
                intent.Buyer.Layer != layer || !intent.Buyer.Group.Layers.Contains(layer) || intent.Remaining < take ||
                !DmRetailEligibility(layer, offer, active.Month).Eligible ||
                !TryDmRetailPayment(layer, offer, out var now) || now != payment)
                throw new InvalidOperationException("Retail delivery lost the authorized household slots");
            if (fulfilled != null && (fulfilled.Kind != offer.Kind || fulfilled.License != offer.License ||
                fulfilled.DeviceId != offer.DeviceId || fulfilled.VendorId != offer.VendorId || fulfilled.TermMonths != offer.TermMonths))
                throw new InvalidOperationException("Retail delivery mixed distinct entitlements");
            var action = DmRetailDeliveryAction(layer, offer, receiptId, active.Month);
            var result = DmCohortService.PlanFulfilment(layer, take, take, action, unchecked((uint)active.Seed),
                active.Month, "retail-delivery", intent.Round, receiptId);
            if (result.Units != take || result.TotalPaidMinor != checked(take * unitMinor) ||
                layer.WalletMinor - result.Delivered.WalletMinor != payment.OrdinaryMinor ||
                layer.HardwareSavingsMinor - result.Delivered.HardwareSavingsMinor != payment.SavingsMinor ||
                layer.HardwareSavingsPendingMinor != result.Delivered.HardwareSavingsPendingMinor)
                throw new InvalidOperationException("Invalid retail fulfillment");
            if (offer.Kind == DmExposureProductKind.Renewal)
            {
                var right = DmRetailRenewable(result.Delivered, offer.License, active.Month);
                int extended = checked(Math.Max(right.EndMonthExclusive.Value, active.Month) + offer.TermMonths);
                var terms = new Dictionary<string, int>(right.RenewalTerms, DmRetailOrdinal)
                { [receiptId] = extended - right.EndMonthExclusive.Value };
                result.Delivered.Entitlements[right.Id] = right with
                {
                    InitialEndMonthExclusive = right.InitialEndMonthExclusive ?? right.EndMonthExclusive,
                    EndMonthExclusive = extended,
                    RenewalTerms = terms
                };
            }
            planned.Add((slice, result));
            foreach (var span in DmCountryUnits.Households(result.Delivered))
                payers.Add(new(intent.Buyer.Group.EconomyId, intent.Buyer.Group.CurrencyId, span, payment.OrdinaryMinor, payment.SavingsMinor));
            left -= (int)take;
            fulfilled = offer;
            audience.Add(new(intent.Buyer.Group.EconomyId, intent.Buyer.Group.ClassId, take));
        }
        long savings = payers.Sum(p => checked(p.SavingsMinorPerUnit * p.Household.Count));
        long ordinary = payers.Sum(p => checked(p.OrdinaryMinorPerUnit * p.Household.Count));
        if (left != 0 || payers.Sum(p => p.Household.Count) != units ||
            checked(savings + ordinary) != checked(units * unitMinor) ||
            hardwareCheckout != null && savings != hardwareCheckout.SavingsMinor)
            throw new InvalidOperationException("Retail delivery did not reconcile");
        if (hardwareCheckout != null)
            ChargeHousehold(region, active.Month, HouseholdUse.Hardware, hardwareCheckout.PaymentId,
                checked(savings + ordinary), hardwareSavingsCents: savings);
        foreach (var (slice, result) in planned)
        {
            var intent = slice.Intent;
            var offer = intent.Offer;
            long take = result.Units;
            ReplaceDmRetailLayer(intent.Buyer, result.Delivered, result.Unselected);
            intent.Remaining -= take;
            if (offer.Kind == DmExposureProductKind.Hardware) equipped.Add(new(intent.Buyer.Group, result.Delivered));
            if (offer.Kind == DmExposureProductKind.Content)
                active.Retail.Trades.Add(new(DmExposurePools.Key(receiptId, slice.Layer.Id), intent.Buyer.Group.EconomyId, offer.CategoryId, take));
        }
        var receipt = new DmRetailReceipt(receiptId, productId, fulfilled.CategoryId, active.Month, units, unitMinor)
        {
            Region = region, RegionalPaymentId = hardwareCheckout?.PaymentId, QuoteFingerprint = fingerprint,
            Payers = payers.OrderBy(p => p.Household.SourceId, DmRetailOrdinal).ThenBy(p => p.Household.Start).ToList(),
            CashUse = DmRetailCashUse(fulfilled),
            TermMonths = fulfilled.TermMonths, HardwareId = fulfilled.DeviceId,
            VendorId = fulfilled.VendorId, Content = fulfilled.Kind == DmExposureProductKind.Content,
            Audiences = audience.GroupBy(a => (a.EconomyId, a.ClassId)).Select(g => new DmRetailAudience(g.Key.EconomyId, g.Key.ClassId, g.Sum(a => a.Units))).ToList(),
            UseProfile = fulfilled.Kind == DmExposureProductKind.Content && fulfilled.ActualQuality is double quality
                ? new(fulfilled.ProductId, fulfilled.CategoryId, fulfilled.License, fulfilled.SeriesId, fulfilled.VendorId, fulfilled.StudioId,
                    fulfilled.PlatformId, fulfilled.SystemId, fulfilled.SystemMajor, fulfilled.RequiredDeviceId, quality) : null,
            RenewalLicenseId = fulfilled.Kind == DmExposureProductKind.Renewal ? fulfilled.License : null
        };
        book.Receipts.Add(receiptId, receipt);
        if (hardwareCheckout != null) active.Retail.HardwareCheckouts.Remove((region, productId));
        if (fulfilled.Kind == DmExposureProductKind.Hardware && fulfilled.PlatformId == nameof(Platform.PC) && unitMinor > 0)
            RecordDmUnitHardwarePurchase(active, fulfilled, receipt);
#if DEBUG
        if (active.Retail.Diagnostics is { } diagnostics)
        {
            diagnostics.Get(fulfilled.Kind).Delivered += units;
            diagnostics.Get(fulfilled.Kind, region).Delivered += units;
        }
#endif
        if (equipped.Count > 0) DecideDmRetailRepresentatives(active, equipped, 1, useOnly: false, contentOnly: true);
    }

    private static DmCohortAction DmRetailDeliveryAction(DmCohortLayer layer, DmRetailOffer offer, string receiptId, int month)
    {
        var existing = layer.Devices.Values.Where(d => DmRetailDeviceMatches(d, offer)).OrderBy(d => d.Id, DmRetailOrdinal).FirstOrDefault();
        DmCohortDevice device = offer.DeviceId == null ? null : new(receiptId, offer.PlatformId,
            offer.InstalledSystemId ?? "", offer.DeviceId, offer.InstalledSystemMajor);
        string remove = null;
        if (device == null && !string.IsNullOrEmpty(offer.InstalledSystemId) && existing != null)
        {
            device = existing with { SystemId = offer.InstalledSystemId, SystemMajor = offer.InstalledSystemMajor };
            remove = existing.Id;
        }
        int? end = offer.TermMonths <= 0 ? null : checked(month + offer.TermMonths);
        DmCohortEntitlement grant = offer.Kind == DmExposureProductKind.Renewal ? null :
            new(receiptId, offer.License, DmRetailSeat, receiptId, month, end,
                device?.Id ?? "", offer.BaseLicenseId ?? "");
        return new(offer.UnitMinor, 0, Grant: grant, AddDevice: device, RemoveDeviceId: remove,
            RequiredLicenseId: offer.BaseLicenseId, SeatId: DmRetailSeat, UseHardwareSavings: offer.Kind == DmExposureProductKind.Hardware,
            CashUse: DmRetailCashUse(offer));
    }

    // Scoped to one representative pass, which only replaces slots and appends residual layers.
    private sealed class DmRetailLayerIndices
    {
        private readonly Dictionary<DmCohortGroup, Dictionary<DmCohortLayer, int>> _groups = new();
        private readonly Dictionary<DmCohortGroup, long> _householdCounts = new();
        private readonly Dictionary<(string Product, string Category, string Vendor, string Studio, string Series), DmTrustAttribution[]>
            _useAttributions = new();

        internal Dictionary<DmCohortLayer, int> For(DmCohortGroup group)
        {
            if (_groups.TryGetValue(group, out var indices)) return indices;
            var layers = group.Layers;
            indices = new(layers.Count);
            for (int i = 0; i < layers.Count; i++) indices.Add(layers[i], i);
            _groups.Add(group, indices);
            return indices;
        }

        // Slot replacement and residual appends conserve the group population throughout the pass.
        internal long HouseholdCount(DmCohortGroup group)
        {
            if (_householdCounts.TryGetValue(group, out long count)) return count;
            count = group.Count;
            _householdCounts.Add(group, count);
            return count;
        }

        internal DmTrustAttribution[] UseAttributions(DmRetailOffer offer)
        {
            var key = (offer.ProductId, offer.CategoryId, offer.VendorId, offer.StudioId, offer.SeriesId);
            if (_useAttributions.TryGetValue(key, out var attributions)) return attributions;
            attributions = DmRetailUseAttributions(offer);
            _useAttributions.Add(key, attributions);
            return attributions;
        }
    }

    private static int ReplaceDmRetailLayer(DmRetailLayer parent, DmCohortLayer branch, DmCohortLayer rest,
        DmRetailLayerIndices layerIndices = null)
    {
        var layers = parent.Group.Layers;
        var indices = layerIndices?.For(parent.Group);
        int index = indices == null ? layers.IndexOf(parent.Layer) : indices.GetValueOrDefault(parent.Layer, -1);
        if (index < 0 || index >= layers.Count || layers[index] != parent.Layer)
            throw new InvalidOperationException("Stale retail cohort");
        layers[index] = branch;
        if (indices != null)
        {
            indices.Remove(parent.Layer);
            indices.Add(branch, index);
        }
        if (rest != null)
        {
            indices?.Add(rest, layers.Count);
            layers.Add(rest);
        }
        parent.Layer = rest;
        return index;
    }

    private static DmTrustAttribution[] DmRetailUseAttributions(DmRetailOffer offer) =>
        DmRetailIdentities(offer).Select(identity => new DmTrustAttribution(identity.Kind, identity.Id, DmTrustAxis.Q)).ToArray();

    private void UseDmRetailProduct(DmCoreMonth active, DmRetailLayer buyer, DmRetailOffer offer, long count, int round, string actionId,
        DmRetailLayerIndices layerIndices)
    {
        if (offer.ActualQuality is not double quality || buyer.Layer.TimeMinutes < DmRetailPlayMinutes) return;
        string eventId = DmExposurePools.Key("retail-use", DmExposurePools.Number(active.Month), buyer.Layer.Id,
            DmExposurePools.Number(round), actionId);
        var (used, rest) = DmCohortService.Split(buyer.Layer, count, unchecked((uint)active.Seed), active.Month, "retail-use", round, actionId);
        used.TimeMinutes -= DmRetailPlayMinutes;
        quality = Math.Clamp(quality, 0, 1);
        DmCohortService.RecordUse(used, offer.CategoryId, offer.ProductId, offer.SeriesId, active.Month, DmRetailPlayMinutes, quality);
        ReplaceDmRetailLayer(buyer, used, rest, layerIndices);
        var group = buyer.Group;
        active.Retail.Experiences.Add(new(eventId, group.EconomyId, group.ClassId, offer.CategoryId, count, DmRetailPlayMinutes / 60d, quality, offer.ProductId));
        var evidence = new DmTrustEvidence
        {
            Id = eventId, WorkId = offer.ProductId, SourceEconomyId = group.EconomyId, ObservedMonth = active.Month,
            Quality = quality, Affinity = quality, Weight = Math.Min(1, count / 1000d),
            Attributions = layerIndices?.UseAttributions(offer) ?? DmRetailUseAttributions(offer)
        };
        active.Retail.Feedback.Add((evidence, new(new(group.ClassId, group.EconomyId, offer.CategoryId), "owner-review", eventId,
            Reach: Math.Min(1, count / (double)(layerIndices?.HouseholdCount(group) ?? group.Count)))));
    }

    internal void CloseDmRetail()
    {
        if (DynamicMarketMonth is not { Retail: { Closed: false } retail } active) return;
        if (retail.HardwareCheckouts.Count != 0) throw new InvalidOperationException("Unreconciled hardware checkout");
        bool Playable(DmCohortLayer layer) => layer.TimeMinutes >= DmRetailPlayMinutes && layer.HasEntitlements &&
            layer.Entitlements.Values.Any(right => DynamicMarket.Retail.Receipts.GetValueOrDefault(right.OrderId)?.UseProfile != null);
        // Only the relative order of eligible layers is consumed in the use round.
        var players = new List<DmRetailLayer>();
        foreach (var group in DynamicMarket.Cohorts.Groups) {
            if (group.SavingsBuckets != null) throw new InvalidOperationException("Retail requires open layers");
            foreach (var layer in group.Layers)
                if (Playable(layer)) players.Add(new(group, layer));
        }
        players.Sort((a,b) => {
            int region = DmRetailOrdinal.Compare(a.Group.EconomyId, b.Group.EconomyId);
            return region != 0 ? region : DmRetailOrdinal.Compare(a.Layer.Id, b.Layer.Id);
        });
#if DEBUG
        if (Environment.GetEnvironmentVariable("GDT_VERIFY_PLAYERS") == "1") {
            var prior = DmRetailWorkLayers(DynamicMarket.Cohorts.Groups).Where(row => row.Layer.TimeMinutes >= DmRetailPlayMinutes &&
                row.Layer.Entitlements.Values.Any(right => DynamicMarket.Retail.Receipts.GetValueOrDefault(right.OrderId)?.UseProfile != null));
            if (!prior.SequenceEqual(players.Select(p => (p.Group, p.Layer)))) throw new InvalidOperationException("Retail play order mismatch");
            Godot.GD.Print($"PLAY PASS month={active.Month} players={players.Count} savingCuts={_savingCuts} purchaseCuts={_purchaseCuts}");
        }
#endif
        DecideDmRetailRepresentatives(active, players, 2, useOnly: true);
        foreach (var (evidence, route) in retail.Feedback) RecordDmTrustFeedback(evidence, [route]);
        CloseDmGenre(retail.Experiences, routes: null, trades: retail.Trades);
        retail.Closed = true;
#if DEBUG
        PublishDmRetailDiagnostics(active);
#endif
    }
}
