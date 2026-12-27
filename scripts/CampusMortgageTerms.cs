using System;
using System.Collections.Generic;

internal sealed record CampusMortgageTerms(double Principal, int Months, double AnnualInterest)
{
    internal static CampusMortgageTerms Quote(double valuation, string location, double amount, int months,
        double annualInterest, IReadOnlyDictionary<string, double> rates)
    {
        if (!rates.TryGetValue(location, out double cap) || !double.IsFinite(cap) || cap < 0 || cap > 1 ||
            !double.IsFinite(valuation) || valuation <= 0 || !double.IsFinite(amount) || amount <= 0 ||
            amount > valuation * cap || months <= 0 || !double.IsFinite(annualInterest) || annualInterest < 0 ||
            !double.IsFinite(amount * (annualInterest / 12)))
            throw new CampusPlanError("mortgage");
        return new(amount, months, annualInterest);
    }

    internal double MonthlyInterest(double balance)
    {
        ValidateBalance(balance);
        return balance * (AnnualInterest / 12);
    }

    internal double ScheduledPrincipal(double balance, int monthsRemaining)
    {
        ValidateBalance(balance);
        if (monthsRemaining < 0 || monthsRemaining > Months) throw new ArgumentOutOfRangeException(nameof(monthsRemaining));
        return monthsRemaining <= 1 ? balance : Math.Min(balance, Principal / Months);
    }

    internal double AfterPrepayment(double balance, double payment)
    {
        ValidateBalance(balance);
        if (!double.IsFinite(payment) || payment <= 0 || payment > balance) throw new CampusPlanError("mortgage");
        return balance - payment;
    }

    private void ValidateBalance(double balance)
    {
        if (!double.IsFinite(balance) || balance < 0 || balance > Principal) throw new ArgumentOutOfRangeException(nameof(balance));
    }
}
