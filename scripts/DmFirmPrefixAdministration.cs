using System;
using System.Collections.Generic;
using System.Globalization;

public partial class GameManager
{
    private const string DmFirmAdministrationTemplate = "company-administration";
    private static readonly DmFirmPrefixVector DmFirmUnitMultiplier = new(1, 1, 1);

    private decimal AccrueCompanyAdministration(int company, string location, int month, decimal bill)
    {
        var enterprise = DynamicMarket?.Enterprise;
        // The old schedule remains authoritative until migration enables enterprise accounting.
        // A studio without a durable company ID continues through the existing payroll path.
        if (enterprise == null || company < 0 || month < enterprise.EffectiveMonth) return bill;

        var state = enterprise.Prefix ?? throw new InvalidOperationException("Firm prefix state is missing");
        string stream = DmFirmPrefixState.StreamId(company, "SIM", DmFirmAdministrationTemplate);
        int from = month - 1;
        long cents = checked((long)(bill * 100m));
        if (bill < 0m || cents / 100m != bill)
            throw new InvalidOperationException("Administrative fees must be exact minor currency units");
        var rate = new DmFirmPrefixVector(0, checked(-cents * DmFirmPrefixState.Denominator), 0);
        string group = enterprise.Units.Month == month ? DmFirmAccountingGroup(enterprise.Units, company) :
            string.Create(CultureInfo.InvariantCulture, $"company/{company}/{location.Length}:{location}");
        string version = string.Create(CultureInfo.InvariantCulture, $"administration/{group}/{cents}");
        if (state.FindReceipt(stream, from, month) is { } prior)
        {
            if (prior.Curve.MonthlyRate != rate ||
                prior.Multiplier != DmFirmUnitMultiplier)
                throw new InvalidOperationException("Administrative fee changed after accrual");
            return 0m;
        }

        var opening = state.Positions.GetValueOrDefault(stream);
        if (opening != null && opening.Boundary < from)
        {
            // The legacy bill is issued only by an observed payroll/administrative close.
            // Missing months do not become new historical obligations on resumption.
            var gap = new DmFirmPrefixCurve("unobserved", opening.Boundary, default);
            state.TryClose(stream, gap, opening.Boundary, from, DmFirmUnitMultiplier, out _);
            opening = state.Positions[stream];
        }
        var curve = opening?.Curve is { } previous && previous.MonthlyRate == rate &&
            previous.Version == version
            ? previous : new DmFirmPrefixCurve(version, from, rate);
        if (!state.TryClose(stream, curve, from, month, DmFirmUnitMultiplier, out var receipt)) return 0m;

        // The caller owns the payable. Its existing payment and accrual reconciliation
        // recognize the expense once; this template makes no cash or statement posting.
        return -(decimal)receipt.Amount.Profit / 100m;
    }
}
