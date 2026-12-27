using System;
using System.Globalization;
using System.Linq;

public partial class GameDevManager
{
    internal GameProject CreateRefundPatch(GameProject source) => CreateFollowup(source, PostReleaseType.BugFixPatch,
        PostReleaseStrategy.Balanced, false, inHouseRefundPatch: true);
}

public partial class ResourceManager
{
    internal void BookStoryRefund(float amount, string game)
    {
        if (float.IsFinite(amount) && amount > 0) SpendOperatingMoney(amount, "game_refund", game, "sim.release.refund_after_patch");
    }
}

public partial class StoryEvents
{
    private bool StartRefundPatch(GameProject source, GameDevManager dev, float share)
    {
        float amount = RefundAmount(source, share);
        var patch = dev.CreateRefundPatch(source);
        if (patch == null) return false;
        TryMarkCampaignEvent(FormattableString.Invariant($"refund-patch/{patch.DesktopId}/{amount:R}"));
        return true;
    }

    internal void FinishRefundPatch(GameProject patch)
    {
        if (patch.PostRelease != PostReleaseType.BugFixPatch || patch.BaseProject == null) return;
        string prefix = $"refund-patch/{patch.DesktopId}/";
        var pending = _triggeredEvents.FirstOrDefault(key => key.StartsWith(prefix, StringComparison.Ordinal));
        if (pending == null || !float.TryParse(pending.AsSpan(prefix.Length), NumberStyles.Float,
            CultureInfo.InvariantCulture, out float amount) || !_triggeredEvents.Remove(pending)) return;
        amount = ApplyStoryRefund(patch.BaseProject, amount, prefix);
        if (amount <= 0) return;
        patch.BaseProject.DevLog.Add(Loc.TrF("sim.release.refund_paid", patch.BaseProject.Name, amount));
    }

    private static float RefundAmount(GameProject source, float share) => MathF.Round(Math.Max(0, source.Revenue) * share);

    private float ApplyStoryRefund(GameProject source, float amount, string eventId)
    {
        if (!float.IsFinite(amount) || amount <= 0) return 0;
        amount = _gm.EcoRefundGame(source, eventId, amount);
        if (amount <= 0) return 0;
        _res.BookStoryRefund(amount, source.Name);
        source.Revenue = Math.Max(0, source.Revenue - amount);
        return amount;
    }
}
