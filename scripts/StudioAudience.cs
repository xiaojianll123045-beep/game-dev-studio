using System;

internal readonly record struct StudioAudience(int Titles, double ReviewPoints)
{
    internal double Rating => 50 + 50 * ReviewPoints / (8 + Math.Abs(ReviewPoints));
    internal double PurchaseIntent => 1 + (Rating - 50) * .009;
    internal double PricePremium => 1 + (Rating - 50) * .004;

    internal static bool Counts(GameProject project) => project.IsReleased &&
        project.PostRelease is PostReleaseType.None or PostReleaseType.Sequel;

    internal static double Points(int launchReview) => (Math.Clamp(launchReview, 0, 100) - 65) / 25d;
    private static double Maturity(int month) => Math.Max(0, month) / (120d + Math.Max(0, month));
    internal static double MarketIntent(int month) => 1 + .55 * Maturity(month);
    internal static double MarketPrice(int month) => 1 + .75 * Maturity(month);
}

public partial class GameDevManager
{
    private StudioAudience _studioAudience;
    private int _audienceCatalogueVersion = -1;

    internal StudioAudience AudienceProfile()
    {
        if (_audienceCatalogueVersion == CompletedProjects.Count) return _studioAudience;
        int titles = 0;
        double points = 0;
        foreach (var project in CompletedProjects)
        {
            if (!StudioAudience.Counts(project)) continue;
            titles++;
            points += StudioAudience.Points(project.ReleaseReviewScore);
        }
        _audienceCatalogueVersion = CompletedProjects.Count;
        return _studioAudience = new(titles, points);
    }

    internal void InvalidateAudienceProfile() => _audienceCatalogueVersion = -1;
}
