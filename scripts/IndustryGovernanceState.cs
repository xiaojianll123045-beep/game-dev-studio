using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    public IndustryGovernanceState Governance { get; set; } = new();
}

public enum IndustryCharter { Independent, Group, Divisions }
public enum IndustryPolicy { Elite, Laboratory, Crunch, Hibernation }
public enum IndustryDepartment { Production, Plant, Research }
public sealed record IndustryBudgetReceipt(int Month, string Area, double Paid, double Effective);
public sealed record IndustryFlightRisk(int EmployeeId, int LockedMonth, int DueMonth, string Rival, float Offer);

public sealed class IndustryGovernanceState : IJsonOnDeserialized
{
    internal static readonly string[] Areas = ["architecture", "process", "compiler", "product", "plant", "marketing"];
    internal const int ReserveFloor = 15;
    public int LastClose { get; set; } = -1;
    public IndustryCharter Charter { get; set; }
    public int GroupMonth { get; set; } = -1;
    public int IndependentReview { get; set; } = -1;
    public IndustryPolicy[] Policies { get; set; } = [IndustryPolicy.Elite, IndustryPolicy.Elite, IndustryPolicy.Elite];
    public int[] TrustMonths { get; set; } = [0, 0, 0];
    public int[] CrunchMonths { get; set; } = [0, 0, 0];
    public Dictionary<int, int> EliteService { get; set; } = new();
    public double EmployerStanding { get; set; } = 65;
    public int HiringEmbargoUntil { get; set; }
    public int CapitalMonth { get; set; } = -1;
    public int MandateDue { get; set; } = -1;
    public string Mandate { get; set; } = "";
    public int MandateStart { get; set; }
    public int MandateResult { get; set; }
    public bool BoardObserved { get; set; }
    public int MandateReleaseCount { get; set; }
    public int EnforcedUntil { get; set; }
    public int LastReview { get; set; } = -1;
    public Dictionary<string,int> CrisisUntil { get; set; } = new();
    public int FiscalYear { get; set; }
    public bool FiscalClosePending { get; set; }
    public double PriorSurplus { get; set; }
    public double AnnualLimit { get; set; }
    public double CashReserve { get; set; }
    public int ApprovedYear { get; set; } = -1;
    public int PaymentMonthsLeft { get; set; }
    public double[] MonthlyPlan { get; set; } = new double[6];
    public double[] Supplement { get; set; } = new double[6];
    public double[] EffectiveMonth { get; set; } = new double[6];
    public List<IndustryBudgetReceipt> Receipts { get; set; } = new();
    public Dictionary<int,double[]> InvestmentMonths { get; set; } = new();
    public double[] EarlierInvestment { get; set; } = new double[6];
    public IndustryFlightRisk Flight { get; set; }
    public int LastFlightMonth { get; set; } = -12;
    public string DelegatedWork { get; set; } = "";
    public List<string> DelegatedProjects { get; set; } = new();
    public int LastDelegationYear { get; set; } = -1;

    void IJsonOnDeserialized.OnDeserialized()
    {
        static bool Amount(double v) => double.IsFinite(v) && v >= 0;
        static bool Allocation(double[] a) => a?.Length == Areas.Length && a.All(Amount);
        if (!Enum.IsDefined(Charter) || Policies?.Length != 3 || Policies.Any(p => !Enum.IsDefined(p)) ||
            TrustMonths?.Length != 3 || TrustMonths.Any(m => m is < 0 or > 24) ||
            EliteService == null || EliteService.Any(r => r.Key <= 1 || r.Value is < 1 or > 36) ||
            CrunchMonths?.Length != 3 || CrunchMonths.Any(m => m < 0) || !double.IsFinite(EmployerStanding) || EmployerStanding is < 0 or > 100 ||
            !double.IsFinite(PriorSurplus) || !Amount(AnnualLimit) || !Amount(CashReserve) || CashReserve > AnnualLimit ||
            PaymentMonthsLeft is < 0 or > 12 || !Allocation(MonthlyPlan) || !Allocation(Supplement) || !Allocation(EffectiveMonth) ||
            !Allocation(EarlierInvestment) || InvestmentMonths == null || InvestmentMonths.Any(r => r.Key < 0 || !Allocation(r.Value)) ||
            Receipts == null || Receipts.Any(r => r == null || r.Month < 0 || !Areas.Contains(r.Area) || !Amount(r.Paid) || !Amount(r.Effective) || r.Effective > r.Paid) ||
            CrisisUntil == null || CrisisUntil.Any(r => r.Key is not ("rival" or "restructuring") || r.Value < 0) ||
            DelegatedProjects == null || DelegatedProjects.Any(string.IsNullOrEmpty) ||
            Mandate is not ("" or "sequel" or "monetize") || DelegatedWork is not ("" or "sequel" or "dlc" or "port") ||
            (Flight is {} f && (f.EmployeeId <= 1 || f.DueMonth <= f.LockedMonth || string.IsNullOrEmpty(f.Rival) || !Amount(f.Offer))))
            throw new JsonException("Invalid studio governance state");
    }

    internal void Record(int month, string area, double amount)
    {
        int i = Array.IndexOf(Areas, area);
        if (i < 0 || month < 0 || !double.IsFinite(amount) || amount <= 0) return;
        if (!InvestmentMonths.TryGetValue(month, out var row)) InvestmentMonths.Add(month, row = new double[Areas.Length]);
        row[i] += amount;
    }

    internal void RollHistory(int month)
    {
        foreach (int old in InvestmentMonths.Keys.Where(key => key < month - 24).ToArray())
        {
            var row = InvestmentMonths[old];
            for (int i = 0; i < Areas.Length; i++) EarlierInvestment[i] += row[i];
            InvestmentMonths.Remove(old);
        }
    }

    internal (int[] Percent, int Tilt, double RecentShare) Recommend(int month)
    {
        var recent = new double[Areas.Length];
        var earlier = (double[])EarlierInvestment.Clone();
        foreach (var (date, row) in InvestmentMonths)
        {
            if (date >= month) continue;
            var bucket = date >= month - 24 ? recent : earlier;
            for (int i = 0; i < Areas.Length; i++) bucket[i] += row[i];
        }
        double newTotal = recent.Sum(), oldTotal = earlier.Sum();
        int tilt = Array.IndexOf(recent, recent.Max());
        double share = newTotal > 0 ? recent[tilt] / newTotal : 0;
        double[] percentages = new double[Areas.Length];
        for (int i = 0; i < Areas.Length; i++)
        {
            double oldShare = oldTotal > 0 ? earlier[i] / oldTotal : 1d / Areas.Length;
            double newShare = newTotal > 0 ? recent[i] / newTotal : oldShare;
            double weight = share > .35 ? .65 * newShare + .35 * oldShare : 1d / Areas.Length;
            percentages[i] = (100 - ReserveFloor) * weight;
        }
        int[] whole = percentages.Select(x => (int)Math.Floor(x)).ToArray();
        foreach (int i in Enumerable.Range(0, Areas.Length).OrderByDescending(i => percentages[i] - whole[i]).Take(85 - whole.Sum())) whole[i]++;
        return (whole, share > .35 ? tilt : -1, share);
    }

    internal static double SupplementEfficiency(int month) => .716 - .016 * (month % 12);
    internal static bool HighPay(IndustryPolicy p) => p is IndustryPolicy.Elite or IndustryPolicy.Laboratory;
    internal static bool Strict(IndustryPolicy p) => p is IndustryPolicy.Elite or IndustryPolicy.Crunch;
    internal static float Delivery(IndustryPolicy p) => p switch { IndustryPolicy.Elite => 1.25f, IndustryPolicy.Laboratory => .85f, IndustryPolicy.Crunch => 1.12f, _ => .32f };
    internal static float Research(IndustryPolicy p, int trust) => p switch { IndustryPolicy.Elite => .35f, IndustryPolicy.Laboratory => .35f + 1.25f * Math.Clamp(trust, 0, 24) / 24, IndustryPolicy.Crunch => 0, _ => .15f };

    internal void AdvanceFunding()
    {
        for (int i = 0; i < Areas.Length; i++)
        {
            EffectiveMonth[i] = Supplement[i] + (PaymentMonthsLeft > 0 ? MonthlyPlan[i] : 0);
            Supplement[i] = 0;
        }
        if (PaymentMonthsLeft > 0) PaymentMonthsLeft--;
    }
}
