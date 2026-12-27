using System;

internal enum GameReleasePriceAction { SetPrice, SetDiscount, EndDiscount, MakeFree, SetMonetization }

internal sealed record GameReleasePriceChange(GameReleasePriceAction Action, double Value, int Months = 0)
{
    internal static GameReleasePriceChange SetPrice(double price) => new(GameReleasePriceAction.SetPrice, price);
    internal static GameReleasePriceChange SetDiscount(double fraction, int months) => new(GameReleasePriceAction.SetDiscount, fraction, months);
    internal static GameReleasePriceChange EndDiscount() => new(GameReleasePriceAction.EndDiscount, 0);
    internal static GameReleasePriceChange MakeFree(double intensity = 0) => new(GameReleasePriceAction.MakeFree, intensity);
    internal static GameReleasePriceChange SetMonetization(double intensity) => new(GameReleasePriceAction.SetMonetization, intensity);
}

internal sealed record GameReleasePriceTerms(PriceModel Model, double ListPrice, double SalePrice, double UnitValue,
    double MonetizationIntensity, double DiscountFraction, int DiscountMonthsRemaining, int ReviewImpact);
internal sealed record GameReleasePriceStatus(GameReleasePriceTerms Current, GameReleasePriceTerms NextSettlement, int NextSettlementMonth);
internal sealed record GameReleasePricePreview(string ProjectId, GameReleasePriceChange Change, int EffectiveMonth,
    GameReleasePriceTerms Before, GameReleasePriceTerms After)
{
    internal int ReviewDelta => After.ReviewImpact - Before.ReviewImpact;
}

// Dated terms are separate from the original release and the append-only sales receipts.
internal sealed record GameReleasePricePlan(int Month, PriceModel Model, double ListPrice, double MonetizationIntensity,
    double DiscountFraction = 0, int DiscountEndsBefore = 0);

internal static class GameReleasePricing
{
    internal const double MinPaidPrice = ProductPricing.Min;
    internal const double MaxPaidPrice = ProductPricing.Max;

    internal static double FreeUnitValue(double intensity) => 3 * Math.Clamp(intensity, 0, 1);
    internal static double FreeConversion(double intensity) => 2.5 * (1 - .4 * Math.Clamp(intensity, 0, 1));
    internal static double MonetizationReviewCost(double intensity) => 12 * intensity;

    internal static GameReleasePricePlan LaunchTerms(GameProject project, GameSalesAccount account) => new(project.OriginalReleaseMonth,
        project.PriceModel, project.PriceModel == PriceModel.BuyToPlay ? account?.UnitValue ?? Math.Max(0, project.OriginalListPrice) : 0,
        project.PriceModel == PriceModel.Free ? Math.Clamp(project.AdIntensity, 0, 1) : 0);

    internal static GameReleasePricePlan PlanAt(GameProject project, GameSalesAccount account, int month) =>
        account?.PricePlans?.FindLast(plan => plan.Month <= month) ?? LaunchTerms(project, account);

    internal static GameReleasePriceTerms At(GameProject project, GameSalesAccount account, int month) =>
        Terms(project, account, PlanAt(project, account, month), month);

    internal static GameReleasePriceTerms Terms(GameProject project, GameSalesAccount account, GameReleasePricePlan plan, int month)
    {
        int remaining = Math.Max(0, plan.DiscountEndsBefore - month);
        double fraction = remaining > 0 ? plan.DiscountFraction : 0;
        double sale = fraction == 0 ? plan.ListPrice : Math.Max(MinPaidPrice,
            ProductPricing.Round(plan.ListPrice * (1 - fraction)));
        var launch = LaunchTerms(project, account);
        bool launchTerms = plan == launch;
        double unitValue = sale;
        if (plan.Model == PriceModel.Free)
        {
            unitValue = FreeUnitValue(plan.MonetizationIntensity);
        }
        int reviewImpact = 0;
        if (!launchTerms && (launch.Model != plan.Model || launch.ListPrice != sale || launch.MonetizationIntensity != plan.MonetizationIntensity))
        {
            int published = Math.Clamp(project.ReleaseReviewScore, 0, GameProject.MaxScore);
            double reference = account?.BaseReferencePrice is > 0 ? account.BaseReferencePrice
                : account?.ReferencePrice is > 0 ? account.ReferencePrice : GameDevManager.FairPrice(project, published);
            int score = account?.ReviewBeforePrice ?? EstimateReviewBeforePrice(published, launch, reference);
            double originalImpact = launch.Model == PriceModel.BuyToPlay
                ? GameDevManager.PriceReviewAdjustment(score, launch.ListPrice, reference) : -MonetizationReviewCost(launch.MonetizationIntensity);
            double newImpact = plan.Model == PriceModel.Free && launch.Model == PriceModel.Free
                ? -MonetizationReviewCost(plan.MonetizationIntensity)
                : GameDevManager.PriceReviewAdjustment(score, sale, reference) - MonetizationReviewCost(plan.MonetizationIntensity);
            reviewImpact = Math.Clamp((int)Math.Round(newImpact - originalImpact, MidpointRounding.AwayFromZero),
                -published, GameProject.MaxScore - published);
        }
        return new(plan.Model, plan.ListPrice, sale, unitValue, plan.MonetizationIntensity, fraction, remaining, reviewImpact);
    }

    private static int EstimateReviewBeforePrice(int published, GameReleasePricePlan launch, double reference)
    {
        if (launch.Model == PriceModel.Free) return published;
        // Old saves retained the published score but not the input to the price adjustment.
        // Pick the closest reproducible score, preferring a smaller adjustment on ties.
        int nearest = published, error = int.MaxValue;
        for (int score = 0; score <= GameProject.MaxScore; score++)
        {
            int difference = Math.Abs(score + GameDevManager.PriceReviewAdjustment(score, launch.ListPrice, reference) - published);
            if (difference < error || difference == error && Math.Abs(score - published) < Math.Abs(nearest - published))
                (nearest, error) = (score, difference);
        }
        return nearest;
    }

    internal static GameReleasePriceStatus Status(GameProject project, int month)
    {
        var account = project.Market;
        int next = Math.Max(month, account?.LastMonth ?? month) + 1;
        return new(At(project, account, month), At(project, account, next), next);
    }

    internal static GameReleasePricePreview Preview(GameProject project, GameReleasePriceChange request, int month)
    {
        var status = Status(project, month);
        int next = status.NextSettlementMonth;
        var plan = Change(PlanAt(project, project.Market, next), request, next);
        if (plan == null) return null;
        var terms = Terms(project, project.Market, plan, next);
        return status.NextSettlement == terms ? null : new(project.DesktopId, request, next, status.NextSettlement, terms);
    }

    internal static bool Apply(GameProject project, GameReleasePricePreview preview, int month)
    {
        var account = project.Market;
        if (account == null || preview == null || Preview(project, preview.Change, month) != preview) return false;
        int effective = preview.EffectiveMonth;
        var plan = Change(PlanAt(project, account, effective), preview.Change, effective);
        var plans = account.PricePlans ??= new();
        if (plans.Count > 0 && plans[^1].Month == effective) plans[^1] = plan;
        else plans.Add(plan);
        return true;
    }

    private static GameReleasePricePlan Change(GameReleasePricePlan plan, GameReleasePriceChange request, int month)
    {
        if (request == null || !double.IsFinite(request.Value)) return null;
        plan = plan with { Month = month };
        bool paid = plan.Model == PriceModel.BuyToPlay;
        bool intensity = request.Value is >= 0 and <= 1;
        return request.Action switch
        {
            GameReleasePriceAction.SetPrice when paid && ProductPricing.Valid(request.Value) => plan with { ListPrice = request.Value },
            GameReleasePriceAction.SetDiscount when paid && plan.ListPrice > 0 && request.Value is > 0 and < 1 &&
                request.Months > 0 && request.Months <= int.MaxValue - month =>
                plan with { DiscountFraction = request.Value, DiscountEndsBefore = month + request.Months },
            GameReleasePriceAction.EndDiscount when paid && plan.DiscountEndsBefore > month =>
                plan with { DiscountFraction = 0, DiscountEndsBefore = 0 },
            GameReleasePriceAction.MakeFree when paid && intensity => new(month, PriceModel.Free, 0, request.Value),
            GameReleasePriceAction.SetMonetization when !paid && intensity => plan with { MonetizationIntensity = request.Value },
            _ => null
        };
    }
}

public partial class GameDevManager
{
    internal GameReleasePriceStatus GetReleasePricing(GameProject project)
    {
        if (project?.IsReleased != true || (!IsMarketEdition(project) && !IsPaidAddon(project)) || !Projects.Contains(project) ||
            !_gm.CanManageReleasePricing(project) || project.PlatformTarget is { } target &&
            (_gm.ActualTargetLaunch(target) is not int first || first > _gm.GameMonth)) return null;
        return GameReleasePricing.Status(project, _gm.GameMonth);
    }

    internal GameReleasePricePreview PreviewReleasePriceChange(GameProject project, GameReleasePriceChange change)
    {
        if (GetReleasePricing(project) == null) return null;
        if (change?.Action == GameReleasePriceAction.MakeFree && !_gm.EraFreeToPlay) return null;
        return GameReleasePricing.Preview(project, change, _gm.GameMonth);
    }

    internal bool ApplyReleasePriceChange(GameProject project, GameReleasePricePreview preview)
    {
        if (preview == null || PreviewReleasePriceChange(project, preview.Change) != preview) return false;
        EnsureLegacyMarket(project, _gm.GameMonth);
        return GameReleasePricing.Apply(project, preview, _gm.GameMonth);
    }
}

public partial class GameManager
{
    internal bool CanManageReleasePricing(GameProject project) => !HasIndustryCampaign ||
        OwnCatalogueTitle(CatalogueOrigin(project)) && !FranchiseHoldsWork(project.PlatformCatalogId);
}
