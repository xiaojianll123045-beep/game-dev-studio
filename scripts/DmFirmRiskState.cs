using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public readonly record struct DmFirmRiskPoint(int Month, int Phase) : IComparable<DmFirmRiskPoint>
{
    public int CompareTo(DmFirmRiskPoint other) => Month != other.Month ? Month.CompareTo(other.Month) : Phase.CompareTo(other.Phase);
}

public readonly record struct DmFirmRiskAccount(int CompanyId, string Currency);

// Amounts use minor currency units. Legacy settlements can carry sub-minor precision.
public sealed record DmFirmCashEvidence(decimal Cash, decimal Restricted, string Source)
{
    internal decimal Available => Math.Max(0m, Cash - Restricted);
}

public sealed record DmFirmRiskForecast(DmFirmRiskAccount Account, DmFirmRiskPoint CheckedAt, int Version,
    string Dependency, string CurveVersion, DmFirmCashEvidence Cash, DmFirmRiskPoint RecheckAt, int? RunwayMonth,
    DmUnitRisk Risk, DmFirmRiskPoint? NextDue = null);

public sealed record DmFirmHardDue(string Id, DmFirmRiskAccount Account, DmFirmRiskPoint At,
    int Version, decimal Amount, string Source);

public sealed record DmFirmHardReceipt(DmFirmHardDue Due, DmFirmCashEvidence Cash, decimal Unpaid,
    DmFirmRiskPoint SettledAt);

public sealed partial class DmFirmRiskState
{
    public Dictionary<string, DmFirmRiskForecast> Forecasts { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmFirmHardDue> Pending { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmFirmHardReceipt> Receipts { get; set; } = new(StringComparer.Ordinal);
    public DmFirmRiskForecast CommittedPlayer { get; set; }

    internal static string AccountKey(DmFirmRiskAccount account) =>
        FormattableString.Invariant($"{account.CompanyId}/{account.Currency}");

    private static bool Valid(DmFirmRiskPoint p, int through) => p.Month >= 0 && p.Month <= through && p.Phase >= 0;
    private static bool Valid(DmFirmRiskAccount a) => a.CompanyId >= 0 && !string.IsNullOrWhiteSpace(a.Currency);
    private static bool Valid(DmFirmCashEvidence e) => e != null && e.Cash >= 0 && e.Restricted >= 0 &&
        !string.IsNullOrWhiteSpace(e.Source);
    private static bool Valid(DmFirmHardDue d) => d != null && Valid(d.Account) && Valid(d.At, int.MaxValue) &&
        d.Version > 0 && d.Amount > 0 && !string.IsNullOrWhiteSpace(d.Source) && !string.IsNullOrWhiteSpace(d.Id);
    private static bool Valid(DmFirmRiskForecast f, int month) => f != null && Valid(f.Account) &&
        Valid(f.CheckedAt, month) && f.Version > 0 && !string.IsNullOrWhiteSpace(f.Dependency) &&
        !string.IsNullOrWhiteSpace(f.CurveVersion) && Valid(f.Cash) && Valid(f.RecheckAt, int.MaxValue) &&
        f.RecheckAt.CompareTo(f.CheckedAt) >= 0 && (!f.RunwayMonth.HasValue || f.RunwayMonth >= f.CheckedAt.Month) &&
        (!f.NextDue.HasValue || Valid(f.NextDue.Value, int.MaxValue) && f.NextDue.Value.CompareTo(f.CheckedAt) >= 0) &&
        Enum.IsDefined(f.Risk);

    internal void Validate(int month)
    {
        if (Forecasts == null || Pending == null || Receipts == null ||
            Forecasts.Any(row => !Valid(row.Value, month) || row.Key != AccountKey(row.Value.Account)) ||
            Pending.Any(row => !Valid(row.Value) || row.Key != row.Value.Id || row.Value.At.Month <= month || Receipts.ContainsKey(row.Key)) ||
            Receipts.Any(row => row.Value == null || !Valid(row.Value.Due) || row.Key != row.Value.Due.Id ||
                !Valid(row.Value.Cash) || row.Value.Unpaid < 0 || row.Value.Unpaid > row.Value.Due.Amount ||
                !Valid(row.Value.SettledAt, month) || row.Value.SettledAt.CompareTo(row.Value.Due.At) != 0) ||
            CommittedPlayer != null && (!Valid(CommittedPlayer, month) || CommittedPlayer.CheckedAt.Month != month ||
                CommittedPlayer.Account.CompanyId != 0 || !Forecasts.ContainsKey(AccountKey(CommittedPlayer.Account))))
            throw new JsonException("Invalid enterprise liquidity evidence");
    }
}

public sealed partial class DmEnterpriseState
{
    public DmFirmRiskState Risk { get; set; } = new();

    partial void ValidateRisk(int committedMonth)
    {
        if (Risk == null) throw new JsonException("Missing enterprise liquidity state");
        Risk.Validate(committedMonth);
    }
}
