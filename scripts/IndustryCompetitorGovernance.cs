using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

[JsonConverter(typeof(JsonStringEnumConverter<CompetitorGovernanceMode>))]
public enum CompetitorGovernanceMode { FOUNDER_PRIVATE, PUBLIC_INSTITUTIONAL, CONGLOMERATE_BACKED }

public partial class IndustryCampaignData
{
    public List<IndustryCompetitorGovernance> CompetitorBoards { get; set; } = new();
}

public sealed class IndustryCompetitorGovernance : IJsonOnDeserialized
{
    public int CompanyId { get; set; }
    public CompetitorSpecies Species { get; set; }
    public CompetitorGovernanceMode Mode { get; set; }
    // risk, hardware R&D, pricing, litigation, compatibility, acquisitions (spec §VIII order).
    public double[] Dna { get; set; } = new double[6];
    public string Chief { get; set; } = "";
    public int Appointed { get; set; }
    public int AgeAtAppointment { get; set; }
    public int CareerMonths { get; set; }
    public int Succession { get; set; }
    public int LastReview { get; set; } = -1;
    public double MarketCapPeak { get; set; }
    public int DrawdownQuarters { get; set; }
    public int LaunchQuarter { get; set; } = -1;
    public int PreviousOrders { get; set; }
    public string LastController { get; set; } = "";
    public double[] ChannelReach { get; set; } = new double[3];
    public string ApprovedPivot { get; set; } = "";
    public double PivotNpv { get; set; }
    public IndustryHardwareBlueprint PendingMask { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SignedMaskResearch PendingMaskResearch { get; set; }
    public int Stepping { get; set; }
    public int GenreBucket { get; set; }
    public int ModuleBucket { get; set; }
    public int RebootMonth { get; set; } = -1;
    public CompetitorWallOrder WallOrder { get; set; }
    public string PilotWall { get; set; } = "";
    public string PilotRoute { get; set; } = "";
    public string ParallelRoute { get; set; } = "";
    public int WallPhase { get; set; }
    public int TenureMonths(int month) => Math.Max(0, month - Appointed);
    public int Age(int month) => AgeAtAppointment + TenureMonths(month) / 12;
    public int DecisionPhase => CompanyId % 3;
    // DNA stays read-only during a review. Channel reach is copied on the first channel vote.
    internal IndustryCompetitorGovernance DraftReview() => (IndustryCompetitorGovernance)MemberwiseClone();
    internal bool Scheduled(int month) => CompanyId > 0 && DecisionPhase == month % 3 && LastReview != month;
    public void OnDeserialized()
    {
        if (CompanyId <= 0 || Dna?.Length != 6 || ChannelReach?.Length != 3 ||
            Dna.Concat(ChannelReach).Any(x => !double.IsFinite(x) || x < 0 || x > 1) || !Enum.IsDefined(Species) || !Enum.IsDefined(Mode) ||
            string.IsNullOrWhiteSpace(Chief) || Appointed < 0 || AgeAtAppointment <= 0 || CareerMonths <= 0 ||
            !double.IsFinite(MarketCapPeak) || MarketCapPeak < 0 || !double.IsFinite(PivotNpv) || LastReview < -1 || WallPhase is < 0 or > 2)
            throw new JsonException("Invalid competitor board");
    }
}

public sealed record CompetitorWallOrder(int Signed, string Wall, string Backup);

internal sealed record GovernanceRules(Dictionary<string,double[]> SpeciesDna, Dictionary<string,double[]> MoveFeatures,
    int[] ModeHorizon, double[] ModeCliffWeight, double[] ModeFriction, double QuarterDiscount, double TemperatureMin,
    double TemperatureMax, double DnaVariation, double LegacyUtilityScale, double CashRiskWeight, double DnaWeight,
    double QuarterlyChannelMigration, double PhysicalCliff, double CliffThreshold, double DigitalMargin,
    int RetireYearsMin, int RetireYearsMax, int StartAgeMin, int StartAgeMax, double CapDrawdown, int CapQuarters,
    int LaunchReviewQuarters, double LaunchFailureShare, double PrototypeGate, double[] OverrideOdds,
    double RebootProgressMin, double RebootProgressMax, double AggressiveHardware, double EcoHardware, double RiskTapeout,
    double FabMaturityPenalty, double ArchDefectRate, double EdaPenalty, double MinDefect, double MaxDefect,
    double PilotCostShare, double ExperimentalYield, int DualStaff, double DualCashMultiple,
    string[] WallNames, string[] GivenNames, string[] FamilyNames)
{
    internal static GovernanceRules Read(JsonElement section)
    {
        var r = section.Deserialize<GovernanceRules>();
        var speciesNames = Enum.GetNames<CompetitorSpecies>();
        if (r?.SpeciesDna == null || r.SpeciesDna.Count != speciesNames.Length ||
            !speciesNames.All(name => r.SpeciesDna.TryGetValue(name, out var dna) && dna?.Length == 6 && dna.All(v => v is >= 0 and <= 1)) ||
            r.MoveFeatures.Values.Any(v => v.Length != 6 || v.Any(x => !double.IsFinite(x))) || r.ModeHorizon.Length != 3 || r.ModeHorizon.Any(x => x <= 0) ||
            r.ModeCliffWeight.Length != 3 || r.ModeFriction.Length != 3 || r.OverrideOdds.Length != 3 || r.TemperatureMin <= 0 || r.TemperatureMax < r.TemperatureMin ||
            r.QuarterDiscount <= 0 || r.GivenNames.Length == 0 || r.FamilyNames.Length == 0 || r.WallNames.Length != 4)
            throw new JsonException("Invalid governance balance");
        return r;
    }

    internal double Annuity(CompetitorGovernanceMode mode) => (1 - Math.Pow(1 + QuarterDiscount, -ModeHorizon[(int)mode])) / QuarterDiscount;
}

internal static class CompetitorBoardPolicy
{
    // A stateless draw. Lanes separate multiple samples within one decision (DNA, names, plans).
    internal static double Draw(ulong seed, int month, int id, int decision, int lane = 0)
    {
        static ulong Mix(ulong x) { x ^= x >> 30; x *= 0xbf58476d1ce4e5b9UL; x ^= x >> 27; x *= 0x94d049bb133111ebUL; return x ^ (x >> 31); }
        ulong key = Mix(seed ^ ((ulong)(uint)month << 32 | (uint)id));
        return (Mix(key ^ ((ulong)(uint)decision << 32 | (uint)lane)) >> 11) * (1.0 / 9007199254740992.0);
    }

    internal static int Softmax(ReadOnlySpan<double> utility, double tau, double draw)
    {
        if (utility.Length == 0) return -1;
        double peak = utility[0];
        foreach (double u in utility) peak = Math.Max(peak, u);
        double sum = 0;
        foreach (double u in utility) sum += Math.Exp((u - peak) / tau);
        double target = draw * sum;
        for (int i = 0; i < utility.Length; i++) {
            target -= Math.Exp((utility[i] - peak) / tau);
            if (target < 0) return i;
        }
        return utility.Length - 1;
    }

    internal static void Appoint(IndustryCompetitorGovernance b, GovernanceRules r, ulong seed, int month)
    {
        double Sample(int lane) => Draw(seed, month, b.CompanyId, 1, b.Succession * 16 + lane);
        int Index(int lane, int length) => (int)(Sample(lane) * length);
        b.Chief = r.GivenNames[Index(6,r.GivenNames.Length)] + " " + r.FamilyNames[Index(7,r.FamilyNames.Length)];
        b.AgeAtAppointment = r.StartAgeMin + Index(8,r.StartAgeMax - r.StartAgeMin + 1);
        b.CareerMonths = 12 * (r.RetireYearsMin + Index(9,r.RetireYearsMax - r.RetireYearsMin + 1));
        var baseline = r.SpeciesDna[b.Species.ToString()];
        for (int i = 0; i < b.Dna.Length; i++) b.Dna[i] = baseline[i] * (1 - r.DnaVariation) + Sample(i) * r.DnaVariation;
        b.Appointed = month; b.Succession++; b.DrawdownQuarters = 0; b.MarketCapPeak = 0;
        b.ApprovedPivot = "";
    }

    internal static bool ObserveValuation(IndustryCompetitorGovernance b, GovernanceRules r, double cap, bool consecutive)
    {
        if (!consecutive) b.DrawdownQuarters = 0;
        b.MarketCapPeak = Math.Max(b.MarketCapPeak, cap);
        b.DrawdownQuarters = b.MarketCapPeak > 0 && cap <= b.MarketCapPeak * r.CapDrawdown ? b.DrawdownQuarters + 1 : 0;
        return b.DrawdownQuarters >= r.CapQuarters;
    }

    internal static double Temperature(IndustryCompetitorGovernance b, GovernanceRules r, int month)
    {
        double experience = Math.Clamp(b.TenureMonths(month) / (double)b.CareerMonths, 0, 1);
        return r.TemperatureMin + (r.TemperatureMax - r.TemperatureMin) * (1 - experience * (1 - r.ModeFriction[(int)b.Mode]));
    }

    internal static double Utility(IndustryCompetitorGovernance b, GovernanceRules r, IndustryCompetitorChoice c, IndustryCompetitorFrame close, double cash, double reserve, double profit)
    {
        var v = r.MoveFeatures[c.Move];
        double dot = 0;
        for (int j = 0; j < v.Length; j++) dot += b.Dna[j] * v[j];
        double outlay = c.Cost + c.Bid;
        // Express a forecast in quarterly operating dollars before comparing it with the signed outlay.
        // Markets with no shipments have no extrapolated hardware margin. Prior returns and DNA still permit exploration.
        double margin = Math.Max(0, close.Orders * (close.Price - close.Cost));
        double upside = c.Move switch {
            "fab" or "generation" or "research" => margin * Math.Clamp(close.Lead - 1, 0, 1),
            "sdk" or "flagship" => Math.Max(margin, Math.Max(0, profit)) * (1 - close.Sdk),
            "discount" or "slim" => margin * (close.PriceWar ? 1 - close.Share : Math.Max(0, close.Gain)),
            "launcher" or "copy" => Math.Max(0, profit) * (1 - close.Share),
            "acquire" => Math.Max(0, close.Fit) * c.Bid / r.ModeHorizon[(int)b.Mode],
            _ => 0
        };
        double discounted = upside * r.Annuity(b.Mode) / Math.Pow(1 + r.QuarterDiscount, c.Months / 3d);
        double netValue = (discounted - outlay) / Math.Max(reserve, Math.Max(Math.Abs(profit), cash));
        double runway = Math.Max(1, cash - reserve);
        double risk = outlay / runway * r.CashRiskWeight * (1 - b.Dna[0]);
        double cliff = Math.Max(0, c.Cost / Math.Max(4, c.Months / 3d) - Math.Max(0, profit) * r.CliffThreshold);
        return netValue + c.Utility * r.LegacyUtilityScale + r.DnaWeight * dot - risk
            - r.ModeCliffWeight[(int)b.Mode] * cliff / Math.Max(reserve, Math.Abs(profit));
    }

    internal static double PivotValue(IndustryCompetitorGovernance b, GovernanceRules r, int index, double signal,
        double retail, double software, double profit, double switching, double quarterlyOpex, double threat)
    {
        // Channel conversion is bounded by the customers reachable at this close. Weak evidence can reverse it.
        double total = retail + software;
        double physical = retail / Math.Max(1,total);
        double step = r.QuarterlyChannelMigration * (1 - physical * r.DigitalMargin);
        double reach = b.ChannelReach[index] + Math.Clamp(signal - b.ChannelReach[index], -step, step);
        b.ChannelReach[index] = reach;
        double cliff = retail * (1 - reach) * r.PhysicalCliff;
        double gain = total * reach * r.DigitalMargin + Math.Max(0, profit) * threat * reach * physical - quarterlyOpex;
        double nextFourDecline = Math.Max(0, cliff - Math.Max(0,profit) * r.CliffThreshold);
        return r.Annuity(b.Mode) * gain - switching - cliff - r.ModeCliffWeight[(int)b.Mode] * nextFourDecline;
    }
}
