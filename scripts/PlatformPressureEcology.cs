using System;
using System.Collections.Generic;
using System.Linq;

public sealed record PressureAdoptionBoost(PressureProduct Product, int Month, string HitId);

public sealed partial class PressureState
{
    // 数值稿 2.1、2.3。口碑历史及当前适配意愿使用同一计点来源。
    private const int AmplificationYear = 1995;
    private static int EraMultiplier(int year) => year >= AmplificationYear ? 2 : 1;
    public List<PressureAdoptionBoost> AdoptionBoosts { get; set; } = new();

    public double ReputationLoss(string ownerId, int month) => Entries
        .Where(e => e.Month <= month && e.Product.OwnerId == ownerId).Sum(e => e.Points) / 10d;

    public double AdjustReputation(string ownerId, int month, double baseReputation) =>
        Math.Clamp(baseReputation - ReputationLoss(ownerId, month), 0, 100);

    public double AdaptationWillingness(string ownerId, int month, int year) => Math.Max(.60,
        1 - .02 * EraMultiplier(year) * Entries.Where(e => e.Product.OwnerId == ownerId && InWindow(e.Month, month))
            .Sum(e => e.Points) / 10d);

    public double InstallationGrowth(PressureProduct product, int month, int year) => product.Kind != PressureProductKind.System ? 1 :
        Math.Max(.70, 1 - .05 * EraMultiplier(year) * Entries.Count(e => e.Refusal && SameProduct(e.Product, product) && InWindow(e.Month, month)));

    public double RefusalTrustLoss(string ownerId, int month)
    {
        double loss = 0;
        int previousQuarter = 0;
        foreach (var e in Entries.Where(e => e.Refusal && e.Product.OwnerId == ownerId && e.Month <= month).OrderBy(e => e.Month)) {
            loss = Math.Min(1, Math.Max(0, loss - .025 * (e.Month / 3 - previousQuarter)) + .10 * EraMultiplier(e.Year));
            previousQuarter = e.Month / 3;
        }
        return Math.Max(0, loss - .025 * (month / 3 - previousQuarter));
    }

    public void RecordAdoptionBoost(PressureProduct product, int month, string hitId)
    {
        if (product.Kind == PressureProductKind.Language && !string.IsNullOrWhiteSpace(hitId) &&
            !AdoptionBoosts.Exists(b => SameProduct(b.Product, product) && b.HitId == hitId))
            AdoptionBoosts.Add(new(product, month, hitId));
    }

    // Returns the temporary loss from unpenalized adoption, with 0–100 clamping left to the market.
    public double AdoptionLoss(PressureProduct product, int month)
    {
        var adjustments = Entries.Where(e => e.Refusal && SameProduct(e.Product, product) && e.Month <= month)
            .Select(e => (Month: e.Month, Loss: (double)(10 * EraMultiplier(e.Year))))
            .Concat(AdoptionBoosts.Where(b => SameProduct(b.Product, product) && b.Month <= month).Select(b => (b.Month, Loss: -5d)));
        double loss = 0;
        int previousMonth = 0;
        foreach (var group in adjustments.GroupBy(e => e.Month).OrderBy(g => g.Key)) {
            loss = Math.Clamp(Math.Max(0, loss - .5 * (group.Key - previousMonth)) + group.Sum(e => e.Loss), 0, 100);
            previousMonth = group.Key;
        }
        return Math.Max(0, loss - .5 * (month - previousMonth));
    }
}
