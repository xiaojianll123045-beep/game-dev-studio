using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class IndustryCampaignData
{
    public IndustryCompetitorState Competitors { get; set; } = new();
}

// Money belongs to AIStudio. This ledger keeps only signed commitments and the last observed market.
public sealed class IndustryCompetitorState
{
    public int DecisionMonth { get; set; } = -1;
    public int Month { get; set; } = -1;
    public List<IndustryCompetitorDesk> Firms { get; set; } = new();
    public List<IndustryCompetitorDesk> PendingDecisions { get; set; } = new();
    public IndustryCompetitorEntrySignals Entry { get; set; } = new(false, false, 0, false, false);
    public List<IndustryCompetitorLease> Leases { get; set; } = new();
    public int ObservedClose { get; set; } = -1;
    public int HighMarginMonths { get; set; }
    public Dictionary<int, int> ArrivalMonths { get; set; } = new();
    public Dictionary<int, CompetitorEntryFunding> EntryFunding { get; set; } = new();
    public int EntryQuarter { get; set; } = -1;
    public List<int> ObservedEntrants { get; set; } = new();
}

public sealed class IndustryCompetitorDesk
{
    public string Name { get; set; } = "";
    public IndustryCompetitorFrame Close { get; set; }
    public IndustryCompetitorProject Project { get; set; }
    public int RecoveryAfter { get; set; }
    public List<IndustryCompetitorReceipt> AwaitingSales { get; set; } = new();
    public Dictionary<string, double> Returns { get; set; } = new();

    internal IndustryCompetitorDesk DraftDecision(bool learn)
    {
        var draft = (IndustryCompetitorDesk)MemberwiseClone();
        if (learn && AwaitingSales.Count > 0) {
            draft.AwaitingSales = new(AwaitingSales);
            draft.Returns = new(Returns);
        }
        return draft;
    }
}

public sealed record IndustryCompetitorProject(string Move, string Target, int Start, int Due,
    double Budget, double Spent, double Bid, bool Hostile, bool Legacy = false)
{
    // Start is the current funding stage. A respin or checkpoint gap keeps the original commitment identity.
    public bool FundFromNextMonth { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool FundByPortfolio { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double PortfolioEffectiveInvestment { get; init; }
    public CompetitorProjectPlan OpeningPlan { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string SignedPilotRoute { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int PaidResearchMonths { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double PaidResearchCash { get; init; }
    public int SignedMonth { get; init; } = Start;
    public string EvidenceKey() => "project/" + SignedMonth.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
public sealed record CompetitorProjectPlan(IndustryHardwareBlueprint Mask = null, int GenreBucket = 0,
    int ModuleBucket = 0, int RebootMonth = -1, string Wall = "", string Route = "", string ParallelRoute = "")
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SignedMaskResearch Research { get; init; }
}
public sealed record IndustryCompetitorLease(string Seller, string Buyer, int Start, int Until, int MonthlyUnits, double Prepaid = 0);
public sealed record IndustryCompetitorReceipt(string Move, int ClosingQuarter, double Share, double Contribution);
public sealed record IndustryCompetitorFrame(double Cash, int Staff,
    [property: System.Text.Json.Serialization.JsonRequired] double Price, double Cost, double Sdk,
    double Share, int Orders, int Age, double Lead, double Gain, bool AtWall, bool PriceWar, bool Challenge,
    string Innovation, double SwitchCost, string Deal, double Ask, bool Hostile, double Fit, bool CanLease,
    bool HasRights, bool HasModel, double? RealizedContribution = null, bool CanSlim = true, bool CanDiscount = true, double? BidLimit = null)
{
    public string[] AllowedMoves { get; init; }
    public double? StoreSwitchCost { get; init; }
    internal double? ArchitectureResearchCost { get; init; }
    public double? OperatingWallet { get; init; }
    public double SoftwareProfit { get; init; }
    public int OrderDeclineMonths { get; init; }
    public long? LatestMonthlyUnits { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unlisted { get; init; }
}
public sealed record IndustryCompetitorEntrySignals(bool Optical, bool GeneralOs, double StoreProfit, bool LowPower, bool Wireless,
    bool Containers = false, bool PowerCluster = false, double CloudCustomers = 0, double GraphicsFees = 0,
    double Turnover = 0, double CostOfSales = 0);
public sealed record CompetitorEntryFunding(string Source, int Month, double Opening, double Transferred, double Remaining);

internal sealed record IndustryCompetitorAction(string Move, int Months, double Cost, Dictionary<CompetitorSpecies, double> Bias, double PriceFloor = 0);
internal sealed record IndustryCompetitorRules(int TopK, double CashFloor, double CashPerEmployee, double MaxWalletShare,
    int CycleMonths, double LeadRatio, double WallSlope, double SafeMargin, double WarPriceRatio, double Dominance,
    double CommissionLimit, int RecoveryMonths, double FeedbackWeight, double PressureWeight, double AssetPremium,
    double MaxWatts, double StoreTaxProfit, IndustryCompetitorAction[] Actions, int CloudDemandUsers = 10000,
    double CloudDemandShare = .01)
{
    internal static IndustryCompetitorRules Read(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Read(doc.RootElement.TryGetProperty("policy", out var section) ? section : doc.RootElement.GetProperty("Competitors"));
    }
    internal static IndustryCompetitorRules Read(JsonElement section)
    {
        var rules = section.Deserialize<IndustryCompetitorRules>();
        var species = Enum.GetValues<CompetitorSpecies>();
        if (rules?.Actions == null || rules.TopK < 1 || rules.TopK > rules.Actions.Length || rules.CashFloor <= 0 ||
            rules.CashPerEmployee <= 0 || rules.MaxWalletShare is <= 0 or > 1 || rules.FeedbackWeight is <= 0 or > 1 ||
            rules.CycleMonths <= 0 || rules.LeadRatio <= 1 || rules.SafeMargin is <= 0 or >= 1 || rules.MaxWatts <= 0 ||
            rules.CloudDemandUsers <= 0 ||
            !double.IsFinite(rules.CloudDemandShare) || rules.CloudDemandShare is <= 0 or > 1 || rules.StoreTaxProfit <= 0 || rules.PressureWeight <= 0 || rules.AssetPremium <= 0 || rules.RecoveryMonths < 1 ||
            rules.Actions.Any(a => a == null || a.Months < 1 || a.Cost < 0 || a.Bias?.Count != species.Length ||
                !species.All(kind => a.Bias.TryGetValue(kind, out double weight) && double.IsFinite(weight) && weight >= 0)) ||
            rules.Actions.Select(a => a.Move).Distinct(StringComparer.Ordinal).Count() != rules.Actions.Length)
            throw new JsonException("Invalid competitor policy");
        return rules;
    }
    internal double ActionPriceFloor(string move) => Actions.First(a => a.Move == move).PriceFloor;
    internal double Reserve(int staff) => Math.Max(CashFloor, CashPerEmployee * staff);
    internal double Wallet(double cash, int staff) => Math.Max(0, Math.Min(cash - Reserve(staff), cash * MaxWalletShare));
}

internal readonly record struct IndustryCompetitorChoice(string Move, string Target, int Months, double Cost,
    double Bid, bool Hostile, double Utility);

internal static class IndustryCompetitorPolicy
{
    internal static void Learn(IndustryCompetitorDesk desk, int quarter, double share, double contribution, IndustryCompetitorRules rules)
    {
        for (int i = desk.AwaitingSales.Count - 1; i >= 0; i--)
        {
            var project = desk.AwaitingSales[i];
            if (quarter <= project.ClosingQuarter) continue;
            double change = (contribution - project.Contribution) / Math.Max(rules.CashFloor, Math.Abs(project.Contribution));
            double signal = Math.Clamp(share - project.Share + change, -1, 1);
            double prior = desk.Returns.GetValueOrDefault(project.Move);
            desk.Returns[project.Move] = prior + rules.FeedbackWeight * (signal - prior);
            desk.AwaitingSales.RemoveAt(i);
        }
    }

    // Keep only K candidates. Stable tie order is independent of JSON order and process hash randomization.
    internal static int Rank(IndustryCompetitorRules r, CompetitorSpecies species, IndustryCompetitorDesk desk, int month, Span<IndustryCompetitorChoice> pool, bool strategic = true, FixF23Difficulty difficulty = null, bool sustainedDecline = false)
    {
        var s = desk.Close;
        if (s == null) return 0;
        double wallet = s.OperatingWallet ?? r.Wallet(s.Cash, s.Staff);
        double margin = s.Price > 0 ? (s.Price - s.Cost) / s.Price : 0;
        bool distressed = s.Cash < r.Reserve(s.Staff) || wallet <= 0 || margin < 0;
        int count = 0;
        foreach (var action in r.Actions)
        {
            string move = action.Move;
            if (!strategic && move is not ("lease" or "sellrights" or "discount" or "slim")) continue;
            if (move == "slim" && (difficulty?.PromotionAge == 0 && s.PriceWar || !strategic && !s.PriceWar)) continue;
            if (s.AllowedMoves is {} allowed && !allowed.Contains(move)) continue;
            bool recovery = move is "lease" or "sellrights";
            double bias = action.Bias[species];
            // A legal owner may sell eligible assets in distress even if the species has no default bias for that sale.
            if (recovery && bias == 0 && s.AllowedMoves != null) bias = action.Bias.Values.Max();
            if (bias == 0 || distressed != recovery || recovery && month < desk.RecoveryAfter) continue;
            string target = "";
            double pressure = 0, cost = action.Cost, bid = 0;
            switch (move)
            {
                case "lease" when s.CanLease: case "sellrights" when s.HasRights:
                    cost = 0; pressure = 1; break;
                case "fab" when !(s.AtWall && s.Gain < r.WallSlope): pressure = Math.Max(0, 1 - s.Share); break;
                case "flagship" when s.HasModel: pressure = 1 - s.Share; break;
                case "sdk" when s.Sdk < 1: pressure = 1 - s.Sdk; break;
                case "slim" when s.CanSlim: pressure = s.PriceWar || margin < r.SafeMargin ? 1 : Math.Max(0, 1 - s.Share); break;
                case "generation" when s.Age >= r.CycleMonths * (difficulty?.GenerationAgeRatio ?? 1) ||
                    (difficulty?.GenerationLeadRatio ?? 1) > 0 && s.Lead >= r.LeadRatio * (difficulty?.GenerationLeadRatio ?? 1):
                    // The board ranks the actual mask quotation below. There is no separate design installment.
                    cost = 0; pressure = Math.Max(s.Age / (double)r.CycleMonths, s.Lead / r.LeadRatio); break;
                case "research" when s.AtWall && (s.ArchitectureResearchCost.HasValue || s.Gain < r.WallSlope):
                    cost = s.ArchitectureResearchCost ?? cost;
                    pressure = 1 + Math.Max(0, r.WallSlope - s.Gain);
                    break;
                case "copy" when s.Innovation.Length > 0:
                    target = s.Innovation; cost += s.SwitchCost; pressure = 1 + Math.Max(0, s.Lead - 1); break;
                case "discount" when s.CanDiscount && margin > r.SafeMargin &&
                    (difficulty == null ? s.PriceWar : difficulty.PromotionAge > 0 &&
                        (difficulty.GenerationLeadRatio == 0 ? sustainedDecline : s.PriceWar || sustainedDecline)):
                    pressure = 1 + margin; break;
                case "launcher" when s.Challenge: pressure = 1 + s.Sdk; break;
                case "acquire" when s.Ask > 0 && s.Fit > 0:
                    bid = Math.Min(Math.Min(wallet, s.BidLimit ?? wallet), Math.Ceiling(s.Ask * (1 + r.AssetPremium * s.Fit)));
                    if (bid < s.Ask) continue;
                    target = s.Deal; pressure = 1 + s.Fit; break;
                default: continue;
            }
            if (cost > wallet) continue;
            double utility = bias * (1 + r.PressureWeight * pressure) + desk.Returns.GetValueOrDefault(move)
                - (cost + bid) / Math.Max(1, wallet);
            var candidate = new IndustryCompetitorChoice(move, target, action.Months, cost, bid, move == "acquire" && s.Hostile, utility);
            int position = 0;
            while (position < count && (pool[position].Utility > utility || pool[position].Utility == utility &&
                string.CompareOrdinal(pool[position].Move, move) < 0)) position++;
            if (position >= pool.Length) continue;
            count = Math.Min(pool.Length, count + 1);
            for (int j = count - 1; j > position; j--) pool[j] = pool[j - 1];
            pool[position] = candidate;
        }
        return count;
    }

    internal static bool EntryGate(int key, IndustryCompetitorEntrySignals s, IndustryCompetitorRules r) => key switch {
        1 => s.Optical, 2 => s.GeneralOs || s.StoreProfit + s.GraphicsFees >= r.StoreTaxProfit, 3 => s.LowPower && s.Wireless,
        4 => s.Containers && s.PowerCluster && s.CloudCustomers >= r.CloudDemandUsers, _ => false };
}
