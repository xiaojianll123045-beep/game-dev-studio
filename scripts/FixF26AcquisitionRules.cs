using System;
using System.Text.Json;

internal sealed record FixF26AcquisitionRules(double PrivateMinimum, double CashWeight, double StaffValue,
    double ReputationValue, decimal FriendlyPremium, decimal HostilePremium, decimal NegotiationHeadroom,
    decimal EarningsMultiple, decimal SynergyMultiple, int OfferMonths, int RetryMonths, int NonCompeteMonths,
    decimal FounderGainsTax, decimal FriendlyRetention, decimal HostileRetention)
{
    internal static FixF26AcquisitionRules Read(string json) => JsonSerializer.Deserialize<FixF26AcquisitionRules>(json)
        ?? throw new JsonException("Missing acquisition rules");

    internal double PrivateValue(double cash, int employees, double reputation) =>
        Math.Max(PrivateMinimum, CashWeight * Math.Max(0, cash) + StaffValue * employees + ReputationValue * reputation);

    internal decimal Premium(bool hostile) => hostile ? HostilePremium : FriendlyPremium;

    internal double Ask(double value, bool hostile) => Math.Ceiling(Math.Max(1, value) * (double)(1 + Premium(hostile)));

    internal static int ControlShares(int outstanding, int alreadyHeld, int tendered) =>
        outstanding > 0 && alreadyHeld >= 0 && alreadyHeld <= outstanding / 2 && (long)alreadyHeld + tendered > outstanding / 2
            ? outstanding / 2 + 1 - alreadyHeld : 0;

    internal static bool CanFund(decimal cost, decimal available) => cost > 0 && cost <= available;

    internal static bool CanAcquireDepartments(uint required, uint allowed) => (required & ~allowed) == 0;

    internal static decimal PerShare(decimal equity, int outstanding) => Math.Max(.01m, Math.Ceiling(equity / outstanding * 100) / 100);

    internal FixF26Proceeds Proceeds(decimal price, int founderShares, decimal costBasis)
    {
        decimal gross = price * founderShares;
        decimal tax = Math.Round(Math.Max(0, gross - costBasis) * FounderGainsTax, 2, MidpointRounding.AwayFromZero);
        return new(gross, tax, gross - tax);
    }

    internal static decimal? Counter(decimal current, decimal requested, decimal limit, decimal immediateLimit)
    {
        if (requested <= current || limit <= current) return null;
        if (requested <= immediateLimit) return requested;
        if (requested <= limit) return current + Math.Floor((requested - current) / 2 * 100) / 100;
        return null;
    }

    internal int Retained(int count, bool hostile) => (int)Math.Round(count * (hostile ? HostileRetention : FriendlyRetention), 0,
        MidpointRounding.AwayFromZero);
}

internal readonly record struct FixF26Proceeds(decimal Gross, decimal Tax, decimal Net);
