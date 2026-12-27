using System.Collections.Generic;
using System.Linq;

public enum B11AllianceKind { Oem, Standard, NonSolicitation }

public sealed record B11CommercialPact(int Id, B11AllianceKind Kind, int Sponsor, int[] Members,
    string Subject, int Major, double UnitFee, int? Target, int Proposed, int OfferEnds)
{
    public HashSet<int> Signed { get; init; } = new();
    public Dictionary<int, int> Withdrawals { get; init; } = new();
    public int? Start { get; set; }
    public int? End { get; set; }
    public bool Declined { get; set; }

    internal bool B11Pending(int month) => !Declined && Start == null && month < OfferEnds;
    internal bool B11Includes(int id, int month) => Start <= month && End > month && Signed.Contains(id) &&
        (!Withdrawals.TryGetValue(id, out int exits) || month < exits);
}

internal static class B11AllianceTerms
{
    internal static int[] B11PaidPoolMembers(IEnumerable<int> paid, bool playerConsents) => paid.Distinct()
        .Where(id => id > 0 || id == 0 && playerConsents).Order().ToArray();

    internal static bool B11PoolProtection(CompetitorDiplomat pool, int a, int b, int month)
    {
        if (pool.PoolNonSolicitationUntil <= month) return false;
        var members = pool.B11PaidNonSolicitationMembers ?? B11PaidPoolMembers(pool.PoolMembers ?? [], false);
        return members.Contains(a) && members.Contains(b);
    }
}
