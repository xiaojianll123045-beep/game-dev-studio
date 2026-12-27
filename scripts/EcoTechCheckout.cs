using System;

// Software invoices settle in whole currency units. OS retail settles in cents.
internal static class EcoTechCheckout
{
    internal static long Limit(long requested, long available, Func<long, decimal> invoice)
    {
        if (requested <= 0 || available <= 0) return 0;
        if (invoice(requested) <= available) return requested;
        long low = 0, high = requested;
        while (low < high)
        {
            long next = high - (high - low) / 2;
            if (invoice(next) <= available) low = next;
            else high = next - 1;
        }
        return low;
    }

    internal static decimal RetailCents(long units, double price) =>
        decimal.Round((decimal)(units * price) * 100m, 0, MidpointRounding.AwayFromZero);

    internal static (long Renewals, long Entrants, long Lost) Allocate(long renewals, long entrants, long funded)
    {
        long kept = Math.Min(renewals, funded);
        return (kept, Math.Min(entrants, funded - kept), renewals - kept);
    }
}
