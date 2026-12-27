using System;
using System.Collections.Generic;

public partial class IndustryCampaignData
{
    public IndustryCommerceState Commerce { get; set; } = new();
}

public sealed partial class IndustryCommerceState
{
    public int LastMonth { get; set; } = -1;
    public string Platform { get; set; } = "open";
    public string Format { get; set; } = "cartridge";
    public string Protection { get; set; } = "none";
    internal const int DefaultStoreFee = 30;
    public int Fee { get; set; } = DefaultStoreFee;
    public int CampaignUntil { get; set; } = -1;
    public string Campaign { get; set; } = "none";
    public string CampaignTitle { get; set; } = "";
    public double Accounts { get; set; }
    public double Entitlements { get; set; }
    public double RetailPressure { get; set; }
    public double LastShare { get; set; }
    public double LastFeeIncome { get; set; }
    public double LastTrafficCost { get; set; }
    public int F18StreamReservePercent { get; set; }
    public Dictionary<string, double> F18CapacityUsed { get; set; } = new();
    public Dictionary<string, IndustryCommerceTrial> Trials { get; set; } = new();
    // Each edition retains its original physical medium. A port is a separate catalogue entry.
    public Dictionary<string, string> Media { get; set; } = new();
}

public sealed class IndustryCommerceTrial
{
    public string Pioneer { get; set; } = "";
    public int Started { get; set; } = -1;
    public int Proven { get; set; } = -1;
    public int Joined { get; set; } = -1;
    public int Failed { get; set; } = -1;
    public double QuarterNet { get; set; }
    public double ClosedQuarter { get; set; }
    public int QuarterMonths { get; set; }
    public int Quarter { get; set; } = -1;
    public double Penetration { get; set; }
    public int LastOperated { get; set; } = -1;
    public double LastIncome { get; set; }
    public double LastCost { get; set; }
    public int CliffUntil { get; set; }
    public double CliffCut { get; set; }
    public bool Paused { get; set; }
    public int LastLicensedCopies { get; set; }
    public double LastRightsPayment { get; set; }
    public double LastRemoteClients { get; set; }
    public double Customers { get; set; }
    // Studio names are the stable identities used by CompetitorAI's release and finance records.
    public Dictionary<string, string> Adopters { get; set; } = new();
}

internal sealed record IndustryCommerceConcept(string Id, int From, int Until, int Setup, int Monthly)
{
    internal static readonly IndustryCommerceConcept[] All = [
        new("royalty", 1983, 1986, 9000, 420), new("expansion", 1994, 1998, 15000, 650),
        new("store", 2003, 2008, 45000, 1500), new("f2p", 2006, 2012, 26000, 1050),
        new("subscription", 2015, 2020, 85000, 4600), new("cloud", 2022, 2030, 160000, 8500)
    ];
}

internal static class IndustryCommerceModel
{
    internal const string Player = "@player";
    internal static double LockIn(IndustryCommerceState s) => LockIn(s.Accounts, s.Entitlements);
    internal static double LockIn(double accounts, double entitlements) => accounts <= 0 ? 0 :
        Math.Clamp((entitlements / accounts - 1) / 6, 0, 1);

    internal static bool Compatible(string platform, Platform target) => target == Platform.All ||
        (platform == "open" ? target == Platform.PC : target == Platform.Console);

    internal static double Piracy(string medium, string protection, double serviceMaturity)
    {
        double exposure = medium switch { "cartridge" => .035, "disc" => .30, "pc" => .37, "mobile" => .12, _ => .23 };
        double remaining = protection switch {
            "chip" when medium is "cartridge" or "disc" => .28,
            "drm" => .27, "service" => 1 - .80 * Math.Clamp(serviceMaturity, 0, 1), _ => 1
        };
        return exposure * remaining;
    }

    internal static double Reach(IndustryCommerceState s, double ceiling, int months, int rivals, bool promotion)
    {
        if (s.Platform == "closed") return 1; // Exclusive storefront on the installed hardware only.
        double feeAppeal = Math.Clamp(1.20 - (s.Fee - 12) * .028, .35, 1.20);
        double installed = Math.Min(.25, s.Accounts / Math.Max(1000, ceiling));
        double recruitment = (.10 + installed) * feeAppeal / (1 + .23 * rivals);
        return Math.Clamp((recruitment + .24 * LockIn(s) + (promotion ? .10 : 0)) * Math.Min(1, (months + 1) / 12.0), .005, .85);
    }

    internal static void RecordEvidence(IndustryCommerceTrial trial, int month, double income, double cost, double penetration, bool funded)
    {
        trial.Penetration = Math.Clamp(penetration, 0, 1);
        if (trial.Quarter != month / 3) {
            trial.Quarter = month / 3;
            trial.QuarterMonths = 0;
            trial.QuarterNet = 0;
        }
        trial.QuarterNet += income - cost;
        trial.QuarterMonths += funded ? 1 : 0;
        bool quarterEnd = (month + 1) % 3 == 0;
        bool profitable = quarterEnd && trial.QuarterMonths == 3 && trial.QuarterNet > 0;
        if (quarterEnd) {
            trial.ClosedQuarter = trial.QuarterNet;
            trial.QuarterNet = 0;
            trial.QuarterMonths = 0;
        }
        int age = month - trial.Started;
        if (trial.Proven >= 0 || trial.Failed >= 0) return;
        if (age >= 12 && funded && profitable) trial.Proven = month;
        else if (age >= 36 && trial.Joined < 0) trial.Failed = month;
    }
}
