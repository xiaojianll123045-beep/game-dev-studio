using System;
using System.Linq;

public static partial class DmCohortService
{
    private static DmCohortMemoryPolicy MemoryPolicy(DmCohortMemoryPolicy policy)
    {
        policy ??= new();
        if (policy.ActiveMonths < 0 || policy.CoolingMonths <= policy.ActiveMonths || policy.LongTermMonths <= policy.CoolingMonths ||
            !Unit(policy.MonthlyFatigueRetention) || !Unit(policy.MonthlyInterestRetention) || policy.FatigueMinutes <= 0 || policy.MaxSummaries < 0)
            throw new ArgumentException("Invalid cohort memory policy");
        return policy;
    }

    private static bool Unit(double value) => double.IsFinite(value) && value >= 0 && value <= 1;
    private static DmCohortMemoryStage Stage(int age, DmCohortMemoryPolicy policy) => age <= policy.ActiveMonths ? DmCohortMemoryStage.Active :
        age <= policy.CoolingMonths ? DmCohortMemoryStage.Cooling : age <= policy.LongTermMonths ? DmCohortMemoryStage.LongTerm : DmCohortMemoryStage.Dormant;

    public static void AgeMemory(DmCohortLayer layer, int month, DmCohortMemoryPolicy policy = null) => AgeMemory(layer, month, MemoryPolicy(policy), false);

    private static void AgeMemory(DmCohortLayer layer, int month, DmCohortMemoryPolicy policy, bool pressure)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(month);
        if (!layer.HasCategories && !layer.HasProducts && !layer.HasMemorySummaries) return;
        // Dictionary.Remove permits continuing enumeration on .NET. Aging only removes entries.
        if (layer.HasCategories)
        foreach (var (id, category) in layer.Categories)
        {
            if (category.LastMeaningfulMonth > month || category.LastAgedMonth > month) throw new ArgumentException("Cohort memory from future month");
            int age = month - category.LastMeaningfulMonth;
            int delta = month - Math.Max(category.LastAgedMonth, category.LastMeaningfulMonth);
            double decay = Math.Pow(policy.MonthlyInterestRetention, delta);
            category.Stage = Stage(age, policy);
            category.Fatigue *= Math.Pow(policy.MonthlyFatigueRetention, delta);
            category.Exposure *= decay;
            category.Seeking *= decay;
            category.Recommendation *= decay;
            category.WaitMonths = Math.Max(0, category.WaitMonths - delta);
            category.LastAgedMonth = month;
            if (category.Stage == DmCohortMemoryStage.Dormant)
            {
                layer.MemorySummaries.Add(new(id, "", category.LastMeaningfulMonth, category.Liking));
                layer.Categories.Remove(id);
            }
        }
        if (layer.HasProducts)
        foreach (var (id, product) in layer.Products)
        {
            if (product.LastMeaningfulMonth > month) throw new ArgumentException("Cohort memory from future month");
            product.Stage = Stage(month - product.LastMeaningfulMonth, policy);
            if (product.Stage == DmCohortMemoryStage.Dormant || pressure && product.Stage >= DmCohortMemoryStage.LongTerm)
            {
                layer.MemorySummaries.Add(new(product.CategoryId, product.SeriesId, product.LastMeaningfulMonth, product.Satisfaction ?? 0));
                layer.Products.Remove(id);
            }
            else if (product.Stage == DmCohortMemoryStage.LongTerm)
            {
                // Authority for reviews/support is the referenced event ledger, not soft recall.
                product.ReviewId = product.SupportId = "";
                product.UseMinutes = product.UseMinutes / 60 * 60;
            }
        }
        if (!layer.HasMemorySummaries) return;
        if (layer.MemorySummaries.Count == 1 && layer.MemorySummaries[0] is { } summary)
        {
            layer.MemorySummaries = policy.MaxSummaries == 0 ? new() : [summary];
            return;
        }
        layer.MemorySummaries = layer.MemorySummaries.GroupBy(row => (row.CategoryId, row.SeriesId))
            .Select(group => group.OrderByDescending(row => row.LastMeaningfulMonth).ThenByDescending(row => row.Recall).First())
            .OrderByDescending(row => row.LastMeaningfulMonth).ThenByDescending(row => row.Recall)
            .ThenBy(row => row.CategoryId, Ordinal).ThenBy(row => row.SeriesId, Ordinal).Take(policy.MaxSummaries).ToList();
    }

    public static void RecordUse(DmCohortLayer layer, string categoryId, string productId, string seriesId, int month, int minutes,
        double satisfaction, DmCohortMemoryPolicy policy = null)
    {
        if (!HasId(categoryId) || !HasId(productId) || minutes <= 0 || !Unit(satisfaction)) throw new ArgumentException("Invalid cohort use");
        policy = MemoryPolicy(policy);
        AgeMemory(layer, month, policy, false);
        if (!layer.Categories.TryGetValue(categoryId, out var category)) layer.Categories[categoryId] = category = new();
        if (!layer.Products.TryGetValue(productId, out var product)) layer.Products[productId] = product = new();
        category.Fatigue = Math.Min(1, category.Fatigue + minutes / (double)policy.FatigueMinutes);
        category.LastMeaningfulMonth = category.LastAgedMonth = month;
        category.Stage = product.Stage = DmCohortMemoryStage.Active;
        product.CategoryId = categoryId;
        product.SeriesId = seriesId ?? "";
        product.LastMeaningfulMonth = product.LastUseMonth = month;
        product.Satisfaction = satisfaction;
        product.UseMinutes = checked(product.UseMinutes + minutes);
    }

    public static double Recall(DmCohortLayer layer, string categoryId, string seriesId = "") => layer.MemorySummaries
        .Where(row => row.CategoryId == categoryId && (!HasId(seriesId) || row.SeriesId == seriesId))
        .Select(row => row.Recall).DefaultIfEmpty(0).Max();
}
