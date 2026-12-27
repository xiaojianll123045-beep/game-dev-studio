using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    public IndustryLeadershipState Leadership { get; set; } = new();
}

public sealed record IndustryLeadershipAxes(int Rigor, [property: JsonConverter(typeof(EmpireExplorationQuotaConverter))] double Quota, bool PremiumPay)
{
    internal bool Valid => Rigor is >= 0 and <= 100 && EmpireExploration.Valid(Quota);
    internal static IndustryLeadershipAxes FromLegacy(IndustryPolicy policy) => policy switch {
        IndustryPolicy.Elite => new(85, .15, true), IndustryPolicy.Laboratory => new(20, .30, true),
        IndustryPolicy.Crunch => new(95, 0, false), IndustryPolicy.Hibernation => new(20, 0, false),
        _ => throw new ArgumentOutOfRangeException(nameof(policy)) };
    internal IndustryLeadershipAxes WithTierSelection(int rigor, int quota, bool pay) =>
        new(rigor < 0 ? Rigor : rigor, quota < 0 ? Quota : quota / 100d, pay);
    internal IndustryLeadershipAxes BoardLimit(bool quotaLocked) => this with { Rigor = Math.Max(50, Rigor), Quota = EmpireExploration.Effective(Quota, quotaLocked) };
    internal IndustryPolicy Legacy => (Rigor >= 50, PremiumPay) switch {
        (true,true) => IndustryPolicy.Elite, (true,false) => IndustryPolicy.Crunch,
        (false,true) => IndustryPolicy.Laboratory, _ => IndustryPolicy.Hibernation };
    internal float Delivery => .80f + .0045f * Rigor;
    internal float PlantYield => .91f + .0017f * Rigor;
    internal float Research(int trust) => (float)(.12 + Quota / .30 * ( .55 + .90 * Math.Clamp(trust, 0, 24) / 24d));
    internal double Pressure => Rigor / 100d;
    internal double Fatigue => -.8 + 2.6 * Pressure + (PremiumPay ? 0 : .3);
    internal double Morale => .65 - 1.25 * Pressure + (PremiumPay ? .25 : -.45);
    internal bool Exhaustive => Rigor >= 75 && !PremiumPay;
    internal double ShockFrom(IndustryLeadershipAxes old) => Math.Max(0, Rigor - old.Rigor) / 100d + (old.PremiumPay && !PremiumPay ? .65 : 0);
}

public sealed record IndustryLeadershipPlacement(int Mentor, int Junior, int Start, int PaidMonths = 0);
public sealed record IndustryLeadershipSignal(int Quarter, string Firm, string Source, string Subject, int Due,
    string Route, double Low, double High, double Yield, double Sdk, int Stage, int Hiring, double Cost, int Resolved = -1, string Outcome = "", double Actual = 0, string Evidence = "");
public sealed record IndustryLeadershipCommitment(string Project, double Progress, double Expected);

public sealed class IndustryLeadershipState : IJsonOnDeserialized
{
    // Null means the first command/read should translate the three policies of the loaded campaign.
    public IndustryLeadershipAxes[] Departments { get; set; }
    public int LastClose { get; set; } = -1;
    public List<IndustryLeadershipPlacement> Placements { get; set; } = new();
    public List<int> Graduates { get; set; } = new();
    public string Coverage { get; set; } = "";
    public List<IndustryLeadershipSignal> Signals { get; set; } = new();
    public List<IndustryLeadershipCommitment> Commitments { get; set; } = new();
    public double QuarterEarned { get; set; }
    public double QuarterExpected { get; set; }
    public int LastKpiMonth { get; set; } = -1;
    public double LastEarned { get; set; }
    public double LastExpected { get; set; }
    internal const int SeatHours = 25, TrainingFee = 1800, TrainingMonths = 6;
    internal static int SignalFee(string source) => source switch { "patent" => 1200, "jobs" => 900, "expo" => 3200, "insider" => 0, _ => -1 };
    internal bool Assigned(int id) => Placements.Any(p => p.Junior == id || p.Mentor == id);
    internal bool AddPlacement(int mentor, int junior, int month)
    {
        if (mentor < 1 || junior <= 1 || mentor == junior || month < 0 || Assigned(mentor) || Assigned(junior)) return false;
        Placements.Add(new(mentor, junior, month));
        return true;
    }
    internal bool Observe(IndustryLeadershipSignal signal, Func<double,bool> pay)
    {
        int cost = SignalFee(signal.Source);
        if (cost < 0 || signal.Cost != cost || (signal.Source != "insider" && Coverage != signal.Firm) ||
            Signals.Any(s => s.Quarter == signal.Quarter && s.Source == signal.Source && s.Firm == signal.Firm && s.Subject == signal.Subject &&
                s.Due == signal.Due && (string.IsNullOrEmpty(s.Evidence) || string.IsNullOrEmpty(signal.Evidence) || s.Evidence == signal.Evidence)) ||
            cost > 0 && !pay(cost)) return false;
        Signals.Add(signal);
        if (Signals.Count > 96) Signals.RemoveAt(0);
        return true;
    }
    internal void Measure(Func<string,double?> progress, List<IndustryLeadershipCommitment> next, int month)
    {
        foreach (var c in Commitments)
        {
            // A cancelled or abandoned job still owes its already promised progress this month.
            QuarterExpected += c.Expected;
            QuarterEarned += Math.Clamp((progress(c.Project) ?? c.Progress) - c.Progress, 0, c.Expected);
        }
        Commitments = next;
        if (month % 3 != 0) return;
        LastKpiMonth = month;
        LastEarned = QuarterEarned; LastExpected = QuarterExpected;
        QuarterEarned = QuarterExpected = 0;
    }
    internal void ValidateMonth(int month)
    {
        if (LastClose > month || Placements.Any(p => p.Start > month) || Signals.Any(s => s.Quarter > month / 3 || s.Resolved > month / 3))
            throw new JsonException("Leadership evidence exceeds campaign date");
    }
    void IJsonOnDeserialized.OnDeserialized()
    {
        static bool Amount(double n) => double.IsFinite(n) && n >= 0;
        static bool Unit(double n) => Amount(n) && n <= 1;
        if (Departments != null && (Departments.Length != 3 || Departments.Any(p => p?.Valid != true)) ||
            LastClose < -1 || LastKpiMonth < -1 || LastKpiMonth > LastClose || Coverage == null ||
            Placements == null || Placements.Any(p => p == null || p.Mentor < 1 || p.Junior <= 1 || p.Junior == p.Mentor || p.Start < 0 || p.PaidMonths is < 0 or >= TrainingMonths) ||
            Placements.SelectMany(p => new[] { p.Junior, p.Mentor }).Distinct().Count() != Placements.Count * 2 ||
            Graduates == null || Graduates.Any(id => id <= 1) || Graduates.Count != Graduates.Distinct().Count() ||
            Signals == null || Signals.Count > 96 || Signals.Any(s => s == null || SignalFee(s.Source) < 0 || s.Cost != SignalFee(s.Source) || s.Quarter < 0 ||
                string.IsNullOrEmpty(s.Firm) || s.Subject == null || s.Route == null || !Amount(s.Low) || !Amount(s.High) || s.High < s.Low || !Unit(s.Yield) || !Unit(s.Sdk) || s.Hiring < 0 || s.Resolved < -1 || s.Resolved >= 0 && s.Resolved < s.Quarter || s.Outcome == null || !Amount(s.Actual)) ||
            Commitments == null || Commitments.Any(c => c == null || string.IsNullOrEmpty(c.Project) || !Unit(c.Progress) || !Unit(c.Expected)) ||
            Commitments.Select(c => c.Project).Distinct().Count() != Commitments.Count || !Amount(QuarterEarned) || !Amount(QuarterExpected) ||
            !Amount(LastEarned) || !Amount(LastExpected) || LastEarned > LastExpected || QuarterEarned > QuarterExpected)
            throw new JsonException("Invalid industry leadership state");
    }
}

