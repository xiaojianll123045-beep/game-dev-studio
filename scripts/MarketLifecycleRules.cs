using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public enum MarketDeviceForm { Computer, Console, Handheld, Mobile, Arcade, Peripheral, BaseStation }
public enum MarketChannelKind { Game, Software }

public static class MarketConversion
{
    // numeric/数值稿.md §5.8. These are score penalties, only for a switch from an incumbent.
    public static double Software(int monthsUsed, bool hasImporter) =>
        Math.Max(0, Math.Min(.40, Math.Max(0, monthsUsed) * .01) - (hasImporter ? .15 : 0));

    public static double Language(int deployedMonths, bool largeCodebase) =>
        largeCodebase ? .35 : Math.Min(.35, Math.Max(0, deployedMonths) * .003);

    public static double System(int purchasedApplications, bool replacingDevice) =>
        replacingDevice ? Math.Min(.30, Math.Max(0, purchasedApplications) * .01) : 0;

    public static double NewReleaseVisibility(int monthsSinceRelease) =>
        2 - Math.Clamp(monthsSinceRelease, 0, 12) / 12d;
}

public static class MarketDeviceLife
{
    // numeric/数值稿.md §5.9. Age is measured from each actual shipment.
    public static int Lifetime(MarketDeviceForm form) => form switch {
        MarketDeviceForm.Console or MarketDeviceForm.Handheld => 72,
        MarketDeviceForm.Computer => 54,
        MarketDeviceForm.Mobile => 30,
        MarketDeviceForm.Arcade => 60,
        MarketDeviceForm.Peripheral => 36,
        MarketDeviceForm.BaseStation => 84,
        _ => throw new ArgumentOutOfRangeException(nameof(form))
    };

    public static double Survival(MarketDeviceForm form, int age)
    {
        if (age < 0) return 0;
        double life = Lifetime(form);
        return 1 / (1 + Math.Exp((age - life) / (life / 6)));
    }

    // A device on the sales receipt starts alive. Conditional survival avoids counting
    // the logistic curve's small non-unit intercept as a lost new unit.
    public static double Retention(MarketDeviceForm form, int age, int elapsed)
    {
        double previous = Survival(form, age);
        return previous > 0 ? Survival(form, checked(age + elapsed)) / previous : 0;
    }

    public static double UnsupportedSoftware(int month, int? endOfSupportMonth) =>
        endOfSupportMonth is int end && month > end ? Math.Pow(.90, month - end) : 1;
}

public sealed record MarketChannelFee(decimal Entry, decimal Monthly);
public sealed record MarketChannelCharge(string OwnerId, MarketChannelKind Kind, string RegionId, int Month,
    decimal Entry, decimal Monthly);

public sealed class MarketChannelAccount
{
    public string OwnerId { get; set; }
    public MarketChannelKind Kind { get; set; }
    public string RegionId { get; set; }
    public bool Enabled { get; set; }
    public int? EnteredMonth { get; set; }
    public int? LastAttemptMonth { get; set; }
    public int? PaidThrough { get; set; }
}

public sealed partial class MarketChannelState : IJsonOnDeserialized
{
    public List<MarketChannelAccount> Accounts { get; set; } = new();

    public static bool ValidRegion(string region) => EconomicRegionCatalog.IsActive(region);

    // numeric/数值稿.md §5.8. Software costs are flat; game costs scale with regional purchasing power.
    public static MarketChannelFee Quote(MarketChannelKind kind, decimal purchasingPower) => kind switch {
        MarketChannelKind.Game when purchasingPower > 0 => new(200_000m * purchasingPower, 10_000m * purchasingPower),
        MarketChannelKind.Software => new(600_000m, 30_000m),
        _ => throw new ArgumentOutOfRangeException(nameof(purchasingPower))
    };

    public void SetEnabled(string ownerId, MarketChannelKind kind, string regionId, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(ownerId) || !Enum.IsDefined(kind) || !ValidRegion(regionId))
            throw new ArgumentException("Invalid market channel");
        var account = Accounts.Find(x => x.OwnerId == ownerId && x.Kind == kind && x.RegionId == regionId);
        if (account != null) account.Enabled = enabled;
        else if (enabled) Accounts.Add(new() { OwnerId = ownerId, Kind = kind, RegionId = regionId, Enabled = true });
    }

    public bool IsOpen(string ownerId, MarketChannelKind kind, string regionId, int month) =>
        Accounts.Any(x => x.OwnerId == ownerId && x.Kind == kind && x.RegionId == regionId && x.Enabled && x.PaidThrough == month);

    // Called before discovery. Charge the first month in a single transaction so a failed
    // settlement cannot leave a partially entered market. Reopening never repeats entry.
    public void CloseMonth(int month, Func<string, decimal> purchasingPower, Func<MarketChannelCharge, bool> tryPay)
    {
        foreach (var account in Accounts.Where(x => x.Enabled && !(x.LastAttemptMonth >= month))
            .OrderBy(x => x.OwnerId, StringComparer.Ordinal).ThenBy(x => x.Kind).ThenBy(x => x.RegionId, StringComparer.Ordinal).ToArray()) {
            var fee = Quote(account.Kind, account.Kind == MarketChannelKind.Game ? purchasingPower(account.RegionId) : 1);
            var charge = new MarketChannelCharge(account.OwnerId, account.Kind, account.RegionId, month,
                account.EnteredMonth == null ? fee.Entry : 0, fee.Monthly);
            account.LastAttemptMonth = month;
            if (!tryPay(charge)) continue;
            account.EnteredMonth ??= month;
            account.PaidThrough = month;
        }
    }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Accounts == null || Accounts.Any(x => x == null || string.IsNullOrWhiteSpace(x.OwnerId) ||
            !ValidRegion(x.RegionId) || !Enum.IsDefined(x.Kind) || x.EnteredMonth < 0 || x.LastAttemptMonth < 0 || x.PaidThrough < 0 ||
            (x.EnteredMonth == null) != (x.PaidThrough == null) || x.PaidThrough is int paid &&
            (x.LastAttemptMonth == null || paid > x.LastAttemptMonth || paid < x.EnteredMonth)) ||
            Accounts.GroupBy(x => (x.OwnerId, x.Kind, x.RegionId)).Any(g => g.Count() > 1))
            throw new JsonException("Invalid market channel ledger");
    }
}
