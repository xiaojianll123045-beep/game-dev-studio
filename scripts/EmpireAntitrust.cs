using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

public sealed record IssuerCovenant(int MinimumRigor, double ExplorationCap)
{
    internal bool Valid => MinimumRigor is >= 0 and <= 2 && EmpireExploration.Valid(ExplorationCap);
}

internal sealed record EmpireAntitrustRules(double Threshold, int ComplianceMonths, int ReviewMonths,
    double RoyaltyReduction, double CommissionCapPercent)
{
    internal static readonly Lazy<EmpireAntitrustRules> Config = new(() => JsonSerializer.Deserialize<EmpireAntitrustRules>(
        FileAccess.GetFileAsString("res://scripts/world_economy/antitrust.json")));
}

public sealed partial class EmpireState
{
    public int AntitrustDeadline { get; set; } = -1;
    public int AntitrustReviewUntil { get; set; }

    internal bool ApplyAntitrustRemedy(EmpireFrame f, string remedy)
    {
        if (AntitrustDeadline < 0 || f.ExecuteAntitrustRemedy?.Invoke(remedy) != true) return false;
        var rules = EmpireAntitrustRules.Config.Value;
        Antitrust = Math.Max(0, Antitrust - rules.RoyaltyReduction);
        AntitrustReviewUntil = f.Month + rules.ReviewMonths;
        AntitrustDeadline = -1;
        Note(f.Month, EmpireSeverity.Urgent, remedy == "license" ? "antitrust_open" : "antitrust_divest");
        return true;
    }

    private void AntitrustMonth(EmpireFrame f)
    {
        if (f.ExecuteAntitrustRemedy == null) return;
        if (AntitrustDeadline >= 0) {
            if (f.Month >= AntitrustDeadline) ApplyAntitrustRemedy(f, "license");
            return;
        }
        var rules = EmpireAntitrustRules.Config.Value;
        if (!f.UnifiedPressureAntitrust && f.Month >= AntitrustReviewUntil && Math.Max(Antitrust, f.RelevantMarketShare) > rules.Threshold) {
            AntitrustDeadline = f.Month + rules.ComplianceMonths;
            Note(f.Month, EmpireSeverity.Urgent, "antitrust_order", value: AntitrustDeadline);
        }
    }
}

public partial class GameManager
{
    private bool EnforceEmpireAntitrust(EmpireFrame frame, string remedy)
    {
        if (remedy == "divest") {
            var division = Empire.Divisions.Where(d => d.Kind is EmpireKind.Hardware or EmpireKind.OS or EmpireKind.Store)
                .OrderByDescending(d => Empire.SalePrice(frame,d)).FirstOrDefault();
            if (division == null || !Empire.DisposeDivision(frame,division,true,EmpireTerms.Standard)) return false;
        } else if (remedy != "license") return false;
        var rules = EmpireAntitrustRules.Config.Value;
        Empire.InjunctionBar = true;
        Empire.Sep = Math.Min(1, Empire.Sep);
        Empire.PoolUntil = frame.Month + rules.ReviewMonths;
        foreach (var firm in MarketRivals.Firms.Where(IndependentRival))
            Empire.Licenses[firm.Name] = Math.Max(Empire.Licenses.GetValueOrDefault(firm.Name), Empire.PoolUntil);
        Industry.Commerce.Platform = "open";
        Industry.Commerce.Fee = Math.Min(Industry.Commerce.Fee, (int)rules.CommissionCapPercent);
        return true;
    }
}
