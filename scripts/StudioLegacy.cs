using System;
using System.Text.Json;

internal sealed class StudioLegacy
{
    internal const int SecondsPerPoint = 600;
    internal const int MaxRank = 3;
    private const int TotalCost = 3 * (1 + 2 + 3);
    internal enum Branch { Production, Creativity, Premises }

    public double PlaySeconds { get; set; }
    public int Generation { get; set; } = 1;
    public int Production { get; set; }
    public int Creativity { get; set; }
    public int Premises { get; set; }

    internal int Earned => (int)(PlaySeconds / SecondsPerPoint);
    internal int Available => Earned - Cost(Production) - Cost(Creativity) - Cost(Premises);
    internal bool Complete => Earned == TotalCost;
    internal int SecondsUntilNext => Complete ? 0 : (int)Math.Ceiling((Earned + 1) * SecondsPerPoint - PlaySeconds);
    internal float ProductionMultiplier => 1f + Bonus(Branch.Production, Production) / 100f;
    internal int MonthlyInspiration => Bonus(Branch.Creativity, Creativity);
    internal float RentDiscount => Bonus(Branch.Premises, Premises) / 100f;

    internal static int Bonus(Branch branch, int rank) => rank * (branch switch
    {
        Branch.Production => 5,
        Branch.Creativity => 2,
        _ => 4
    });

    private static int Cost(int rank) => rank * (rank + 1) / 2;

    internal int Rank(Branch branch) => branch switch
    {
        Branch.Production => Production,
        Branch.Creativity => Creativity,
        _ => Premises
    };

    internal bool Unlock(Branch branch, int rank)
    {
        if (rank != Rank(branch) + 1 || rank > MaxRank || rank > Available) return false;
        switch (branch)
        {
            case Branch.Production: Production = rank; break;
            case Branch.Creativity: Creativity = rank; break;
            case Branch.Premises: Premises = rank; break;
        }
        return true;
    }

    internal bool Advance(double seconds)
    {
        if (Complete || !double.IsFinite(seconds) || seconds <= 0) return false;
        int before = Earned;
        PlaySeconds = Math.Min(PlaySeconds + seconds, TotalCost * SecondsPerPoint);
        return Earned > before;
    }

    internal StudioLegacy NextGeneration()
    {
        var next = (StudioLegacy)MemberwiseClone();
        if (next.Generation < int.MaxValue) next.Generation++;
        return next;
    }

    internal static StudioLegacy Read(JsonElement root)
    {
        if (!root.TryGetProperty("studioLegacy", out var value)) return new();
        var legacy = value.Deserialize<StudioLegacy>();
        if (legacy == null || !double.IsFinite(legacy.PlaySeconds) || legacy.PlaySeconds is < 0 or > TotalCost * SecondsPerPoint ||
            legacy.Generation < 1 || legacy.Production is < 0 or > MaxRank || legacy.Creativity is < 0 or > MaxRank ||
            legacy.Premises is < 0 or > MaxRank || legacy.Available < 0)
            throw new JsonException("Invalid studio talent tree");
        return legacy;
    }
}
