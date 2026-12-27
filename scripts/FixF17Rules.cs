using System;
using System.Text.Json;
using Godot;

internal sealed class FixF17Balance
{
    internal static FixF17Balance Value => Config.Value;
    private static readonly Lazy<FixF17Balance> Config = new(() => JsonSerializer.Deserialize<FixF17Balance>(
        FileAccess.GetFileAsString("res://scripts/fix_f17_balance.json")) ?? throw new JsonException("Missing F17 balance"));

    public int OfferMonths { get; init; }
    public int MinimumPublisherCash { get; init; }
    public int AdvancePerRemainingMonth { get; init; }
    public int MaximumAdvance { get; init; }
    public float QualificationReview { get; init; }
    public float DefaultShare { get; init; }
    public float MinimumShare { get; init; }
    public float MaximumShare { get; init; }
    public int MinimumPromotion { get; init; }
    public int MaximumPromotion { get; init; }
    public int RegionalTerm { get; init; }
    public int RegionalNotice { get; init; }
    public int RegionalExitFee { get; init; }
    public int RegionalStandardSettlementMonths { get; init; }
    public int RegionalNetworkSettlementMonths { get; init; }
    public double RegionalBaseReach { get; init; }
    public double RegionalReachPerShare { get; init; }
    public double RegionalHomeReach { get; init; }
    public double RegionalMaxReach { get; init; }
    public int FrameworkTerm { get; init; }
    public int FrameworkRetainer { get; init; }
    public int FrameworkFirstLook { get; init; }
    public int FrameworkMinimumDeliveries { get; init; }
    public int VendorSlotsPerWorker { get; init; }
    public int VendorDelayLimit { get; init; }
    public long ArtFee { get; init; }
    public long LocalizationFee { get; init; }
    public double VendorLoadPremium { get; init; }
    public int NamedWorkSkill { get; init; }
    public float NamedWorkDifficulty { get; init; }
    public float NamedWorkReviewGain { get; init; }
}

public sealed record FixF17PublishingQuote(string Counterparty, long Advance, long Promotion, float PublisherShare, string DisabledReason)
{
    public long SigningPayment => Advance - Advance / 2;
    public long MilestonePayment => Advance / 2;
    public long TotalCommitment => Advance + Promotion;
    internal bool Available => string.IsNullOrEmpty(DisabledReason);
}

public sealed class FixF17PublishingAccount
{
    public string Counterparty { get; set; }
    public long SigningPayment { get; set; }
    public long ReservedMilestone { get; set; }
    public long ReservedPromotion { get; set; }
    public long PromotionSpent { get; set; }
    public float PublisherShare { get; set; }
    public double Unrecouped { get; set; }
    public double Recouped { get; set; }
    public double SharedNet { get; set; }
    public bool Launched { get; set; }
    public bool Closed { get; set; }

    internal FixF17PublishingAccount Snapshot() => (FixF17PublishingAccount)MemberwiseClone();

    [System.Text.Json.Serialization.JsonConstructor]
    public FixF17PublishingAccount(string counterparty) => Counterparty = counterparty;

    internal static FixF17PublishingAccount Sign(FixF17PublishingQuote quote) => new(quote.Counterparty) {
        SigningPayment = quote.SigningPayment, ReservedMilestone = quote.MilestonePayment,
        ReservedPromotion = quote.Promotion, PublisherShare = quote.PublisherShare, Unrecouped = quote.SigningPayment
    };

    internal long AcceptMilestone()
    {
        long amount = ReservedMilestone;
        ReservedMilestone = 0;
        Unrecouped += amount;
        return amount;
    }

    internal void Launch()
    {
        if (Launched || Closed) return;
        Launched = true;
        PromotionSpent = ReservedPromotion;
        ReservedPromotion = 0;
        Unrecouped += PromotionSpent;
    }

    internal long Cancel()
    {
        if (Closed || Launched) return 0;
        Closed = true;
        long refund = ReservedMilestone + ReservedPromotion;
        ReservedMilestone = ReservedPromotion = 0;
        return refund;
    }

    internal float Allocate(float net)
    {
        if (!Launched || Closed || !float.IsFinite(net) || net <= 0) return 0;
        double priority = Math.Min(Unrecouped, net);
        Unrecouped -= priority;
        Recouped += priority;
        double residual = net - priority;
        SharedNet += residual;
        return (float)(priority + residual * Math.Clamp(PublisherShare, 0, 1));
    }
}
