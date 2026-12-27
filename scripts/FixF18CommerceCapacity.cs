using System;

internal sealed class FixF18CapacityBudget(double capacity)
{
    internal double Remaining { get; private set; } = Math.Max(0, capacity);
    internal double Available(string channel, double streamReserve) => channel == "cloud" ? Remaining : Math.Max(0, Remaining - streamReserve);
    internal void Use(double amount) => Remaining = Math.Max(0, Remaining - amount);
}

public partial class GameManager
{
    internal sealed record StreamingReservePreview(int Percent, double ExpectedTotal, double Reserved, int ReservedStreams, string Reason);

    internal StreamingReservePreview PreviewStreamingReserve(int percent)
    {
        double total = CommerceCapacity;
        var stream = HasIndustryCampaign ? CommerceTrial("cloud") : null;
        string reason = percent is < 0 or > 100 || stream is not { Joined: >= 0, Failed: < 0 } ||
            !CommerceHasGpuCluster ? Loc.Tr("fix.f18.unavailable") : null;
        double reserved = reason == null ? Math.Floor(total * percent / 100) : 0;
        return new(percent, total, reserved, (int)(reserved / FixF18Rules.Rules.StreamLoad), reason);
    }

    internal bool ApplyStreamingReserve(StreamingReservePreview preview)
    {
        if (preview == null || preview.Reason != null || preview != PreviewStreamingReserve(preview.Percent)) return false;
        Distribution.F18StreamReservePercent = preview.Percent;
        return true;
    }
}

internal static partial class FixF18Rules
{
    internal static double CommerceLoad(string channel, bool storeLive) => channel switch
    {
        "store" => 1,
        "f2p" or "subscription" => storeLive ? Rules.StorePaymentLoad : Rules.DedicatedPaymentLoad,
        "cloud" => Rules.StreamLoad,
        _ => 0
    };
}
