using System;
using System.Collections.Generic;

internal readonly record struct DmFirmCashJump(DmFirmRiskPoint At, decimal ConfirmedChange);

internal static class DmFirmRunway
{
    // Caller supplies cleared inputs in business order, including the order of same-phase payments.
    // Incomplete coverage ends at its first unknown point; no income estimate extends that boundary.
    internal static (int? Runway, DmFirmRiskPoint Wake) Estimate(DmFirmRiskPoint now, decimal available,
        DmFirmRiskPoint horizon, IReadOnlyList<DmFirmCashJump> jumps, decimal monthlyBurn = 0,
        decimal warningFloor = 0, int warningSteps = 0)
    {
        if (available < 0 || monthlyBurn < 0 || warningFloor < 0 || warningSteps < 0 || horizon.CompareTo(now) <= 0)
            throw new ArgumentException("Invalid enterprise forecast interval");
        var wake = horizon;
        var last = now;
        int? runway = available == 0 ? now.Month : null;
        decimal warning = Math.Max(warningFloor, checked(monthlyBurn * warningSteps));
        foreach (var jump in jumps)
        {
            if (jump.At.CompareTo(last) < 0 || jump.At.CompareTo(now) <= 0 || jump.At.CompareTo(horizon) > 0)
                throw new ArgumentException("Enterprise cash jumps must follow business order within the evidenced interval");
            Advance(jump.At);
            available += jump.ConfirmedChange;
            Observe(jump.At);
        }
        Advance(horizon);
        return (runway, wake);

        void Observe(DmFirmRiskPoint at)
        {
            if (available <= warning && at.CompareTo(wake) < 0) wake = at;
            if (available <= 0) runway ??= at.Month;
        }

        void Advance(DmFirmRiskPoint to)
        {
            int through = to.Phase >= now.Phase ? to.Month : to.Month - 1;
            int previous = Math.Max(now.Month, last.Phase >= now.Phase ? last.Month : last.Month - 1);
            int steps = through - previous;
            if (monthlyBurn > 0 && steps > 0)
            {
                decimal consumed = checked(monthlyBurn * steps);
                if (available > 0 && available <= consumed)
                    runway ??= previous + (int)Math.Max(1, decimal.Ceiling(available / monthlyBurn));
                decimal toWarning = Math.Max(0, available - warning);
                if (toWarning <= consumed)
                {
                    var crossing = new DmFirmRiskPoint(previous + (int)Math.Max(1, decimal.Ceiling(toWarning / monthlyBurn)), now.Phase);
                    if (crossing.CompareTo(wake) < 0) wake = crossing;
                }
                available -= consumed;
            }
            last = to;
        }
    }
}
