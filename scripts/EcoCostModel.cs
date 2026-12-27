using System;

public sealed partial record ExecutivePolicy
{
    public bool AutoInvest { get; init; }
    public bool AutoAcceptOrders { get; init; }
    public bool AllowOverseas { get; init; }
    public bool AllowRemote { get; init; }
    public bool AllowOutsource { get; init; }
    public bool ProtectCore { get; init; } = true;
    public bool GlobalLanguages { get; init; }
    public bool InternalFirst { get; init; } = true;
    public bool OutsourceOverflow { get; init; }
    public bool AllowCrossIndustry { get; init; }
    public bool AllowAcquisition { get; init; }
    public int TalentMode { get; init; }
    public int WagePremiumPct { get; init; }
    public int MinSavingsPct { get; init; }
    public int DelayMonths { get; init; }
    public int MaxPaybackMonths { get; init; } = 36;
    public long CashReserve { get; init; }
    public long MaxLoss { get; init; }
    public long OverseasLimit { get; init; }
    public long SingleLimit { get; init; }
    public string PreferredVendor { get; init; } = "";
    public string StrategicLanguages { get; init; } = "";

    internal bool Valid => TalentMode is >= 0 and <= 2 && WagePremiumPct is >= 0 and <= 100
        && MinSavingsPct is >= 0 and <= 100 && DelayMonths is >= 0 and <= 120
        && MaxPaybackMonths is >= 0 and <= 120 && CashReserve >= 0 && MaxLoss >= 0
        && OverseasLimit >= 0 && SingleLimit >= 0 && PreferredVendor is { Length: <= 256 }
        && StrategicLanguages is { Length: <= 256 } && Technology is { Valid: true };
}

public partial class IndustryCampaignData
{
    public ExecutivePolicy GroupPolicy { get; set; } = new();
    public int EcoPolicyMonth { get; set; } = -1;
    public string EcoPolicyAction { get; set; } = "";
}

// Only deltas belong in Upfront/Monthly. Cost allocations are totals over Months.
internal sealed record EcoCostOffer(string Id, string Name, string Detail, long Upfront, long Monthly,
    long MonthlyReturn, int Months, Func<bool> Execute)
{
    internal long Payroll, Office, OfficeSetup, Training, Purchase, Rework, LostOrders, DelayLoss, Units, JoiningBonus;
    internal int Work, Quality, Deadline, RiskPct, ReturnDelay;
    internal string Vendor = "", Language = "", Reason = "", Source = "";
    internal bool Recurring, Acquisition, Overseas;
}

internal sealed record EcoCostView(EcoCostPlan[] Plans, ExecutivePolicy Policy);

internal sealed record EcoCostPlan(string Business, int Years, int Scenario, int QuotedMonth,
    string Id, string Name, string Detail, string Reason, string Source, string Vendor, string Language,
    int Work, int Quality, int Deadline, int Months, int Horizon, int RiskPct,
    long Upfront, long JoiningBonus, long Monthly, long MonthlyReturn, long CashNet, long CashFloor, int LowMonth,
    long Payroll, long Office, long Training, long Purchase, long Rework, long FullCost,
    long LostOrders, long DelayLoss, long CapitalCost, long OpportunityCost,
    long Investment, long UnitCost, long Savings, long Profit, long Npv, int PaybackMonths, long BreakEvenUnits)
{
    internal int DebtKnownMonths { get; init; }
    internal long DebtPayments { get; init; }
    internal bool CanExecute => Reason == "";
}
