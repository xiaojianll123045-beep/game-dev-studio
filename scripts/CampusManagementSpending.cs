using System;
using System.Collections.Generic;

public enum CampusManagedRule { Expansion, Fire, Climate, Computers }

// Store with the title. Totals use the month in which the debit actually posted.
public sealed class CampusManagementSpending
{
    public int? Month { get; set; }
    public Dictionary<CampusManagedRule, double> Current { get; set; } = new();
    public Dictionary<CampusManagedRule, double> Previous { get; set; } = new();

    internal void Record(int month, CampusManagedRule rule, double paid)
    {
        if (month < 0 || Month > month || !Enum.IsDefined(rule) || !double.IsFinite(paid) || paid < 0)
            throw new ArgumentOutOfRangeException(nameof(paid));
        if (Month != month)
        {
            Previous = Month == month - 1 ? Current : new();
            Current = new();
            Month = month;
        }
        double total = Current.GetValueOrDefault(rule) + paid;
        if (!double.IsFinite(total)) throw new ArgumentOutOfRangeException(nameof(paid));
        if (paid > 0) Current[rule] = total;
    }

    internal double ThisMonth(int month, CampusManagedRule rule) => Month == month ? Current.GetValueOrDefault(rule) : 0;

    internal double LastMonth(int month, CampusManagedRule rule) => Month == month
        ? Previous.GetValueOrDefault(rule) : Month == month - 1 ? Current.GetValueOrDefault(rule) : 0;
}
