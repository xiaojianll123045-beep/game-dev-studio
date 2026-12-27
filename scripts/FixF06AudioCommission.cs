using System;
using System.Linq;

public partial class GameProject
{
    internal float InHouseAudioLimit => 1 - (Commissions.FirstOrDefault(order =>
        order.Service == CommissionService.Audio && order.B07AwaitingDelivery)?.AudioScope ?? 0);
}

public partial class GameManager
{
    internal sealed record AudioCommissionPreview(CommissionOrder Order, float ModuleShare, float ExpectedQuality, string BlockedReason);

    internal AudioCommissionPreview PreviewAudioCommission(GameProject project, float scope)
    {
        if (project == null || !float.IsFinite(scope) || scope <= 0 || !CommissionProjects().Contains(project) ||
            !CanCommission(project, CommissionService.Audio))
            return new(null, 0, 0, Loc.Tr("fix.f06.audio_unavailable"));
        float share = Math.Min(scope, 1 - project.ModuleProgressAudio);
        var order = QuoteAudioCommission(project, share);
        return new(order, share, share * F06Development.Rules.AudioQuality,
            order.Fee > _res.Money ? Loc.Tr("ui.insufficient_funds") : null);
    }

    private CommissionOrder QuoteAudioCommission(GameProject project, float scope)
    {
        long cost = Math.Max(1, (long)Math.Ceiling(F06Development.Rules.AudioFeeAtFullScale * project.Scale * scope));
        return QuoteCommissionSlot(CommissionService.Audio, cost, GameMonth + F06Development.Rules.AudioDeliveryMonths)
            with { AudioScope = scope };
    }

    internal bool PlaceAudioCommission(GameProject project, float scope)
    {
        var preview = PreviewAudioCommission(project, scope);
        return preview.BlockedReason == null && PlaceCommission(project, preview.Order);
    }
}
