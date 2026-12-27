using System;
using System.Collections.Generic;
using System.Linq;

public static partial class DmCohortService
{
    public static bool SameEntitlement(DmCohortEntitlement first, DmCohortEntitlement second)
    {
        if (ReferenceEquals(first, second)) return true;
        if (first == null || second == null) return false;
        int? InitialEnd(DmCohortEntitlement right) => right.InitialEndMonthExclusive ??
            (right.RenewalTerms.Count == 0 ? right.EndMonthExclusive : null);
        return first.Id == second.Id && first.LicenseId == second.LicenseId && first.SeatId == second.SeatId &&
            first.OrderId == second.OrderId && first.StartMonth == second.StartMonth && first.EndMonthExclusive == second.EndMonthExclusive &&
            first.BoundDeviceId == second.BoundDeviceId && first.BaseLicenseId == second.BaseLicenseId &&
            first.RevokedMonth == second.RevokedMonth && InitialEnd(first) == InitialEnd(second) &&
            first.RenewalTerms.Count == second.RenewalTerms.Count && first.RenewalTerms.All(term =>
                second.RenewalTerms.TryGetValue(term.Key, out int months) && months == term.Value);
    }

    public static DmCohortEligibility HasLicense(DmCohortLayer layer, string licenseId, string seatId, int month) =>
        HasLicense(layer, licenseId, seatId, month, new HashSet<string>(Ordinal));

    private static DmCohortEligibility HasLicense(DmCohortLayer layer, string licenseId, string seatId, int month, HashSet<string> chain)
    {
        if (!chain.Add(licenseId)) return DmCohortEligibility.Unknown;
        try
        {
            bool unknown = !layer.RightsComplete || layer.UnverifiedLicenseIds.Contains(licenseId) || HistoricalHolders(layer, licenseId) > 0;
            foreach (var right in layer.Entitlements.Values)
            {
                if (right.LicenseId != licenseId || right.SeatId != seatId || right.StartMonth > month ||
                    right.EndMonthExclusive <= month || right.RevokedMonth <= month ||
                    HasId(right.BoundDeviceId) && !layer.Devices.ContainsKey(right.BoundDeviceId)) continue;
                if (!HasId(right.BaseLicenseId)) return DmCohortEligibility.Yes;
                switch (HasLicense(layer, right.BaseLicenseId, seatId, month, chain))
                {
                    case DmCohortEligibility.Yes: return DmCohortEligibility.Yes;
                    case DmCohortEligibility.Unknown: unknown = true; break;
                }
            }
            return unknown ? DmCohortEligibility.Unknown : DmCohortEligibility.No;
        }
        finally { chain.Remove(licenseId); }
    }

    public static DmCohortEligibility HasJointLicenses(DmCohortLayer layer, IEnumerable<string> licenseIds, string seatId, int month)
    {
        bool unknown = false;
        foreach (string id in licenseIds)
        {
            var result = HasLicense(layer, id, seatId, month);
            if (result == DmCohortEligibility.No) return result;
            unknown |= result == DmCohortEligibility.Unknown;
        }
        return unknown ? DmCohortEligibility.Unknown : DmCohortEligibility.Yes;
    }

    public static DmCohortEligibility CheckAction(DmCohortLayer layer, DmCohortAction action, int month)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (month < 0 || action.PriceMinor < 0 || action.TimeMinutes < 0 || action.Attention < 0)
            throw new ArgumentException("Invalid cohort action");
        if (!TryQuoteActionPayment(layer, action, out _) ||
            layer.TimeMinutes < action.TimeMinutes || layer.Attention < action.Attention)
            return DmCohortEligibility.No;
        if (HasId(action.RemoveDeviceId) && !layer.Devices.ContainsKey(action.RemoveDeviceId)) return DmCohortEligibility.No;
        if (action.AddDevice is { } added && (!HasId(added.Id) || !HasId(added.PlatformId) ||
            layer.Devices.ContainsKey(added.Id) && added.Id != action.RemoveDeviceId)) return DmCohortEligibility.No;
        bool Matches(DmCohortDevice device) => (!HasId(action.RequiredPlatformId) || action.RequiredPlatformId == device.PlatformId) &&
            (!HasId(action.RequiredSystemId) || action.RequiredSystemId == device.SystemId);
        if ((HasId(action.RequiredPlatformId) || HasId(action.RequiredSystemId)) &&
            !(action.AddDevice is { } supplied && Matches(supplied)) &&
            !layer.Devices.Values.Any(device => device.Id != action.RemoveDeviceId && Matches(device)))
            return layer.DevicesComplete ? DmCohortEligibility.No : DmCohortEligibility.Unknown;
        if (HasId(action.RequiredLicenseId))
        {
            var required = HasLicense(layer, action.RequiredLicenseId, action.SeatId, month);
            if (required != DmCohortEligibility.Yes) return required;
        }
        if (action.Grant is { } grant)
        {
            if (!HasId(grant.Id) || !HasId(grant.LicenseId) || !HasId(grant.SeatId) || !HasId(grant.OrderId) ||
                grant.StartMonth != month || grant.EndMonthExclusive <= month || grant.RevokedMonth.HasValue ||
                layer.Entitlements.ContainsKey(grant.Id) || grant.BaseLicenseId == grant.LicenseId ||
                HasId(grant.BoundDeviceId) && action.AddDevice?.Id != grant.BoundDeviceId &&
                (action.RemoveDeviceId == grant.BoundDeviceId || !layer.Devices.ContainsKey(grant.BoundDeviceId)))
                return DmCohortEligibility.No;
            var existing = HasLicense(layer, grant.LicenseId, grant.SeatId, month);
            if (existing == DmCohortEligibility.Yes) return DmCohortEligibility.No;
            if (existing == DmCohortEligibility.Unknown) return existing;
            if (HasId(grant.BaseLicenseId)) return HasLicense(layer, grant.BaseLicenseId, grant.SeatId, month);
        }
        return DmCohortEligibility.Yes;
    }

    public static bool TryQuoteActionPayment(DmCohortLayer layer, DmCohortAction action, out DmUnitCashPayment payment) =>
        DmUnitCash.TryQuote(DmUnitCash.Available(layer, PaymentUse(action)),
            action.UseHardwareSavings && PaymentUse(action) == DmUnitCashUse.Hardware ? layer.HardwareSavingsMinor : 0,
            action.PriceMinor, out payment);

    private static DmUnitCashUse? PaymentUse(DmCohortAction action) =>
        action.CashUse ?? (action.UseHardwareSavings ? DmUnitCashUse.Hardware : null);

    // Build a proposal only. The caller commits the branches with verified stock and the authoritative cash journal.
    public static DmCohortFulfilment PlanFulfilment(DmCohortLayer layer, long selected, long availableStock, DmCohortAction action,
        ulong seed, int month, string stage, int decisionOrdinal, string actionId, DmCohortSplitEvidence evidence = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(availableStock);
        var (intent, unselected) = Split(layer, selected, seed, month, stage, decisionOrdinal, actionId, evidence);
        if (intent == null) return new(null, null, unselected, 0, 0);
        long units = CheckAction(intent, action, month) == DmCohortEligibility.Yes ? Math.Min(selected, availableStock) : 0;
        // An evidence-free split already made an independent proposal in canonical history order.
        // Evidence can change joint bucket order, so those proposals still take the regular delivery split.
        if (evidence == null && units == 0) return new(null, intent, unselected, 0, 0);
        var (delivered, blocked) = evidence == null && units == selected ? (intent, (DmCohortLayer)null) :
            Split(intent, units, seed, month, stage, decisionOrdinal, Key(actionId, "delivery"));
        if (delivered == null) return new(null, blocked, unselected, 0, 0);
        long total = checked(units * action.PriceMinor);
        if (!TryQuoteActionPayment(delivered, action, out var payment))
            throw new InvalidOperationException("Household funding changed during fulfilment");
        DmUnitCash.LockPayment(delivered, PaymentUse(action), payment);
        if (PaymentUse(action) == DmUnitCashUse.Hardware)
            delivered.HardwareSavingRoomMinor = Math.Max(0, delivered.HardwareSavingRoomMinor - payment.OrdinaryMinor);
        delivered.TimeMinutes -= action.TimeMinutes;
        delivered.Attention -= action.Attention;
        if (HasId(action.RemoveDeviceId)) delivered.Devices.Remove(action.RemoveDeviceId);
        if (action.AddDevice is { } device) delivered.Devices.Add(device.Id, device);
        if (action.Grant is { } entitlement) delivered.Entitlements.Add(entitlement.Id, CopyEntitlement(entitlement));
        DmUnitCash.CapturePayment(delivered, payment);
        return new(delivered, blocked, unselected, units, total);
    }

    // Partial returns must first split exactly the members named by the authoritative original order.
    // This function marks rights only. The refund amount and stock disposition belong to the cash/stock transaction.
    public static bool RevokeOrderRights(DmCohortLayer layer, string orderId, int month)
    {
        if (!HasId(orderId) || month < 0) throw new ArgumentException("Invalid entitlement revocation");
        var matches = layer.Entitlements.Values.Where(right => right.OrderId == orderId).ToArray();
        if (matches.Any(right => right.StartMonth > month || right.RevokedMonth > month))
            throw new InvalidOperationException("Conflicting entitlement revocation");
        foreach (var right in matches.Where(right => !right.RevokedMonth.HasValue))
            layer.Entitlements[right.Id] = right with { RevokedMonth = month };
        return matches.Length != 0;
    }
}
