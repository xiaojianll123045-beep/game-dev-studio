using System;

public partial class GameDevManager
{
    // Price plans do not change the launch model or price. A formerly paid add-on stays in the market.
    private static bool IsPaidAddon(GameProject project) => project.PriceModel == PriceModel.BuyToPlay && project.OriginalListPrice > 0 &&
        project.PostRelease is PostReleaseType.Expansion or PostReleaseType.SkinDLC or PostReleaseType.ContentUpdate or PostReleaseType.ModKit;

    private static double AddonTakeRate(PostReleaseType type)
    {
        var rules = ProjectReleaseRules.Settings;
        return type switch
        {
            PostReleaseType.Expansion => rules.ExpansionOwnerTakeRate,
            PostReleaseType.SkinDLC => rules.SkinOwnerTakeRate,
            _ => rules.UpdateOwnerTakeRate
        };
    }

    private void OpenPaidAddonMarket(GameProject addon)
    {
        _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.AssignTrustCollapseToRelease(addon, paidAddon: true);
        var source = addon.BaseProject;
        var sourceAccount = source.Market;
        double reference = sourceAccount?.BaseReferencePrice is > 0 ? sourceAccount.BaseReferencePrice : FairPrice(source, source.ReleaseReviewScore);
        double basis = source.OriginalListPrice > 0 ? source.OriginalListPrice : reference;
        var referenceTitle = new GameProject { OriginalListPrice = basis, Scale = source.Scale };
        // The free default for mod tools is a launch setting, not the reference value of a paid kit.
        var referenceType = addon.PostRelease == PostReleaseType.ModKit ? PostReleaseType.ContentUpdate : addon.PostRelease;
        addon.Market = new GameSalesAccount
        {
            UnitValue = addon.OriginalListPrice,
            BaseReferencePrice = Math.Max(.01, DefaultFollowupPrice(referenceType, referenceTitle) * FollowupEffect(addon))
        };
    }

    private void BookAddonMonth(GameProject addon)
    {
        if (addon.Market is not { } account || addon.BaseProject is not { IsReleased: true } source ||
            account.LastMonth >= _gm.GameMonth || addon.MonthsOnMarket >= addon.SalesLifetimeMonths) return;
        int month = _gm.GameMonth;
        if (!_gm.B07EnsureGameEngine(addon)) return;
        int age = Math.Max(0, month - addon.OriginalReleaseMonth);
        var rules = ProjectReleaseRules.Settings;
        var price = GameReleasePricing.At(addon, account, month);
        double remaining = Math.Max(0, source.Sales - addon.Sales);
        double conversion = price.Model == PriceModel.Free
            ? GameReleasePricing.FreeConversion(price.MonetizationIntensity)
            : Math.Min(1, PaidPriceConversion(price.SalePrice, account.BaseReferencePrice));
        double quality = addon.FinalScore > 0 ? Math.Clamp(addon.FinalScore / 100d, 0, 1) : 1;
        double rate = AddonTakeRate(addon.PostRelease) * FollowupEffect(addon) * quality * Math.Clamp(source.FanSatisfaction, 0, 2) * conversion;
        double monthShare = (1 - rules.AddonMonthlySalesRetention) * Math.Pow(rules.AddonMonthlySalesRetention, age);
        double launchTrust = age == 0
            ? _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.TrustCollapseLaunchFactor(addon) ?? 1f
            : 1f;
        int units = (int)Math.Clamp(Math.Floor(remaining * rate * monthShare * launchTrust), 0, remaining);
        if (_gm.HasIndustryCampaign && price.Model == PriceModel.BuyToPlay)
            units = _gm.EcoServiceSales(source, units, price.UnitValue, $"addon/{addon.DesktopId}/{month}", null);
        double gross = units * price.UnitValue;
        float net = _gm.SettleIndustryGameReceipt(addon, (float)(gross * StoreShare(addon.Platform) * source.GarageStudioRevenueShare));
        account.LastMonth = month;
        account.Gross += gross;
        account.Receipts.Add(new(month, age, monthShare, 1, 1, 0, 1, 1, 1, 1, units, gross, net, null, 0) { Pricing = price });
        addon.SetBookedUnits(addon.Sales + units);
        addon.MonthsOnMarket++;
        RecordMonthlySales(addon, net, false);
        _gm.PostIndustryGameCash(addon, addon.Name, net);
        MonthlyRevenueLog.Add((month, addon.Name, (long)net));
        TotalRevenue += (long)net;
    }
}
