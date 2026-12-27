using System;
using System.Text.Json.Serialization;

public enum DmUnitCashUse { Games, Hardware, Software, Services }

public readonly record struct DmUnitCashWallet(long Games, long Hardware, long Software, long Services)
{
    [JsonIgnore] public long TotalMinor => checked(Games + Hardware + Software + Services);

    public long For(DmUnitCashUse use) => use switch
    {
        DmUnitCashUse.Games => Games,
        DmUnitCashUse.Hardware => Hardware,
        DmUnitCashUse.Software => Software,
        DmUnitCashUse.Services => Services,
        _ => throw new ArgumentOutOfRangeException(nameof(use))
    };

    public DmUnitCashWallet Plus(DmUnitCashWallet other) => new(checked(Games + other.Games),
        checked(Hardware + other.Hardware), checked(Software + other.Software), checked(Services + other.Services));

    public DmUnitCashWallet Add(DmUnitCashUse use, long delta)
    {
        long balance = checked(For(use) + delta);
        ArgumentOutOfRangeException.ThrowIfNegative(balance);
        return use switch
        {
            DmUnitCashUse.Games => this with { Games = balance },
            DmUnitCashUse.Hardware => this with { Hardware = balance },
            DmUnitCashUse.Software => this with { Software = balance },
            _ => this with { Services = balance }
        };
    }
}

// Per-household payment in the smallest unit of the transaction currency.
public readonly record struct DmUnitCashPayment(long OrdinaryMinor, long SavingsMinor)
{
    public long TotalMinor => checked(OrdinaryMinor + SavingsMinor);
}

public static partial class DmUnitCash
{
    public static long Available(DmCohortLayer layer, DmUnitCashUse? use) => layer.CashByUse is { } cash
        ? Math.Min(layer.AvailableMinor, cash.For(use ?? DmUnitCashUse.Games)) : layer.AvailableMinor;

    internal static void ApplyOrdinary(DmCohortLayer layer, DmUnitCashUse? use, long delta)
    {
        long next = checked(layer.WalletMinor + delta);
        if (next < layer.LockedMinor) throw new InvalidOperationException("Household posting exceeds unlocked cash");
        var purposes = layer.CashByUse;
        if (delta != 0 && purposes is { } cash)
            purposes = cash.Add(use ?? DmUnitCashUse.Games, delta);
        layer.WalletMinor = next;
        layer.CashByUse = purposes;
    }

    internal static void LockPayment(DmCohortLayer layer, DmUnitCashUse? use, DmUnitCashPayment payment)
    {
        if (payment.OrdinaryMinor > Available(layer, use) || payment.SavingsMinor > layer.HardwareSavingsMinor)
            throw new InvalidOperationException("Household payment is no longer available to lock");
        long locked = checked(layer.LockedMinor + payment.OrdinaryMinor);
        var purposes = layer.CashByUse;
        if (purposes is { } cash) purposes = cash.Add(use ?? DmUnitCashUse.Games, -payment.OrdinaryMinor);
        layer.LockedMinor = locked;
        layer.CashByUse = purposes;
        layer.HardwareSavingsMinor -= payment.SavingsMinor;
    }

    internal static void CapturePayment(DmCohortLayer layer, DmUnitCashPayment payment)
    {
        layer.LockedMinor -= payment.OrdinaryMinor;
        layer.WalletMinor -= payment.OrdinaryMinor;
    }

    public static bool TryQuote(long ordinaryMinor, long savingsMinor, long priceMinor, out DmUnitCashPayment payment)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ordinaryMinor);
        ArgumentOutOfRangeException.ThrowIfNegative(savingsMinor);
        ArgumentOutOfRangeException.ThrowIfNegative(priceMinor);

        long savings = Math.Min(savingsMinor, priceMinor);
        long ordinary = priceMinor - savings;
        if (ordinary > ordinaryMinor)
        {
            payment = default;
            return false;
        }
        payment = new(ordinary, savings);
        return true;
    }

    public static DmUnitCashPayment Refund(DmUnitCashPayment original, long alreadyRefundedMinor, long refundMinor)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(original.OrdinaryMinor);
        ArgumentOutOfRangeException.ThrowIfNegative(original.SavingsMinor);
        ArgumentOutOfRangeException.ThrowIfNegative(alreadyRefundedMinor);
        ArgumentOutOfRangeException.ThrowIfNegative(refundMinor);
        long total = original.TotalMinor;
        if (alreadyRefundedMinor > total || refundMinor > total - alreadyRefundedMinor)
            throw new InvalidOperationException("Refund exceeds the original household payment");

        long savingsLeft = original.SavingsMinor - Math.Min(original.SavingsMinor, alreadyRefundedMinor);
        long savings = Math.Min(savingsLeft, refundMinor);
        return new(refundMinor - savings, savings);
    }
}
