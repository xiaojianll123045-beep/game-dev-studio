using System;

internal sealed class B04SoftwareFeedback
{
    private double B04Reviews;
    private double B04Positive;

    internal void B04Observe(SoftwareRelease release, long entrants, long retained, long refunded, double slaLoss)
    {
        var rules = B04SoftwareBalance.B04Current;
        double reviews = entrants * rules.B04NewReviewRate + retained * rules.B04MonthlyReviewRate;
        B04Reviews += reviews + refunded * rules.B04NewReviewRate;
        B04Positive += reviews * Math.Clamp(SoftwareMarket.B04ExpectedApproval(release) - slaLoss, 0, 1);
    }

    internal void B04Publish(SoftwareRelease release)
    {
        double reviews = release.ReviewCarry + B04Reviews;
        long wholeReviews = (long)Math.Floor(reviews);
        double positive = release.PositiveCarry + wholeReviews * (B04Reviews > 0 ? B04Positive / B04Reviews : 0);
        long wholePositive = Math.Min(wholeReviews, (long)Math.Floor(positive));
        release.ReviewCarry = reviews - wholeReviews;
        release.PositiveCarry = positive - wholePositive;
        release.Reviews += wholeReviews;
        release.Positive += wholePositive;
    }
}
