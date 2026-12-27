using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record FixF10MajorQuote(string BlockReason, int Version, int Rating, long PaidLicenses, int UpgradeMonths,
    IReadOnlyDictionary<string, long> EstimatedFirstMonthOrders);

internal static class FixF10SoftwareUpgrades
{
    internal static Dictionary<int, long> Licenses(SoftwareRegionLedger account, int major) =>
        account.PaidLicenses ??= new() { [major] = Math.Max(0, account.Orders - account.Returns) };

    internal static long Eligible(SoftwareRegionLedger account, int major) =>
        (account.PaidLicenses ?? new()).Where(entry => entry.Key < major).Sum(entry => entry.Value);

    internal static double MonthlyRate(int price, int listPrice, double purchasingPower, int rating, int improvement,
        FixF10SoftwareBalance balance)
    {
        if (price == 0) return 1;
        double value = Math.Clamp(rating / 100d + Math.Max(0, improvement) / 100d, .1, 1);
        double willingness = Math.Max(1, listPrice * purchasingPower * balance.UpgradePriceFraction * value);
        double ratio = price / willingness;
        return balance.UpgradeMonthlyRate * value / (1 + ratio * ratio);
    }

    internal static long Close(SoftwareRelease release, string region, SoftwareRegionLedger account, int month)
    {
        var line = release.ProductLine;
        if (release.Plan.Mode != SoftwareMode.Buyout || line.Retired || release.F09ServiceEnded || line.LastMajorMonth < 0 || month < line.LastMajorMonth ||
            account.LastUpgradeMonth >= month || Eligible(account, line.MajorVersion) == 0) return 0;
        var balance = FixF10SoftwareBalance.Current;
        if (month - line.LastMajorMonth >= balance.UpgradeMonths) return 0;
        long eligible = Eligible(account, line.MajorVersion);
        double exact = eligible * MonthlyRate(line.UpgradePrice, release.Plan.Price, RegionalMarket.PurchasingPower(region),
            release.Rating, release.Rating - line.LastMajorRating, balance) + account.UpgradeCarry;
        long units = Math.Min(eligible, (long)Math.Floor(exact));
        long receipts = checked(units * line.UpgradePrice);
        long totalReceipts = checked(line.UpgradeReceipts + receipts);
        var licenses = account.PaidLicenses;
        long remaining = units;
        foreach (int version in licenses.Keys.Where(v => v < line.MajorVersion).OrderByDescending(v => v).ToArray())
        {
            long moved = Math.Min(remaining, licenses[version]);
            licenses[version] -= moved;
            remaining -= moved;
            if (licenses[version] == 0) licenses.Remove(version);
            if (remaining == 0) break;
        }
        licenses[line.MajorVersion] = licenses.GetValueOrDefault(line.MajorVersion) + units;
        account.UpgradeCarry = exact - Math.Floor(exact);
        account.LastUpgradeMonth = month;
        line.UpgradeReceipts = totalReceipts;
        return receipts;
    }
}

public partial class GameManager
{
    internal FixF10MajorQuote PreviewSoftwareMajor(SoftwareRelease release, int upgradePrice)
    {
        FixF10MajorQuote Block(string key) => new(Loc.Tr(key), 0, 0, 0, 0, new Dictionary<string, long>());
        if (release?.ProductLine is not { Retired: false } line || !_software.Library.Contains(release) ||
            IndustryServiceLifeSoftwareEnded(release.Plan.DesktopId) || GameMonth + 1 <= line.LastMajorMonth ||
            upgradePrice != 0 && (release.Plan.Mode != SoftwareMode.Buyout || !ProductPricing.Valid(upgradePrice)))
            return Block("software.line.invalid_plan");
        if (SoftwareUpdateReserved(release)) return Block("fix.f10.update_slot");
        if (!CanScheduleTechSoftwareUpdate(release, SoftwareUpdate.Content) ||
            !SoftwareDevelopmentEntitled(release.Plan.ProductLine, line.SupportedSystems)) return Block("fix.f06.maintenance_unavailable");
        if (line.ContentUpdates < SoftwareProductLine.MajorThreshold((SoftwareCategory)release.Plan.Genre))
            return Block("software.line.invalid_plan");
        var balance = FixF10SoftwareBalance.Current;
        var estimates = new Dictionary<string, long>(StringComparer.Ordinal);
        long total = 0;
        if (release.Plan.Mode == SoftwareMode.Buyout)
            foreach (var (region, account) in line.Regions)
            {
                long paid = account.PaidLicenses?.Values.Sum() ?? Math.Max(0, account.Orders - account.Returns);
                total += paid;
                estimates[region] = (long)Math.Floor(paid * FixF10SoftwareUpgrades.MonthlyRate(upgradePrice,
                    release.Plan.Price, RegionalMarket.PurchasingPower(region), release.Rating, 0, balance));
            }
        return new(null, line.MajorVersion + 1, release.Rating, total, balance.UpgradeMonths, estimates);
    }

    internal bool TryPublishSoftwareMajor(SoftwareRelease release, int upgradePrice) =>
        PreviewSoftwareMajor(release, upgradePrice).BlockReason == null && TryPublishSoftwareMajor(release, upgradePrice,
            SoftwareProductLine.MajorThreshold((SoftwareCategory)release.Plan.Genre), FixF10SoftwareBalance.Current.MajorDemandRecovery,
            release.Rating);
}
