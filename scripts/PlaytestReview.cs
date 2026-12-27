using System;
using System.Linq;
using Godot;

public enum PlaytestChoice { Rework = 1, Trim = 2, Keep = 3 }
public enum PlaytestFocus { Gameplay, Graphics, Stability }
public sealed partial record PlaytestDecision(PlaytestChoice Choice, PlaytestFocus Focus, int Fee, int ReleaseFromMonth);

public sealed record PlaytestQA(int Found, int Fixed, System.Collections.Generic.Dictionary<string, float> Scores);

public partial class GameProject
{
    internal PlaytestQA QAWorksheet { get; set; }
    public PlaytestDecision Playtest { get; internal set; }
}

public partial class GameDevManager
{
    public const float PlaytestThreshold = 0.5f;

    /// <summary>Read-only workbench query. Final candidates also qualify in saves predating playtests.</summary>
    public static bool NeedsPlaytestReview(GameProject p) => p != null && !p.IsReleased &&
        UsesFullProduction(p) && p.Playtest == null && p.Blueprint?.Prototype is not { Phase: not PrototypePhase.Production } &&
        ((p.Phase is DevPhase.Developing or DevPhase.Marketing) && p.DevProgress >= PlaytestThreshold || IsReleaseCandidate(p));

    public static bool IsReleaseCandidate(GameProject p) => p != null && !p.IsReleased &&
        p.Phase is DevPhase.Polishing or DevPhase.Testing or DevPhase.ReadyToRelease;

    public bool CanReleaseNow(GameProject p) => ReleaseBlockReason(p) == null;
    private static bool ExtensionReleaseHold(GameProject p) => GameplayInterceptors.Listening("game.release_hold") &&
        GameplayInterceptors.Number("game.release_hold", ModBridge.MarketProject(p), () => 0, 0, 1) >= .5;

    internal string ReleaseBlockReason(GameProject p) => B02ReleasePreparationBlock(p) ?? F05ReleaseBlock(p);

    internal string B02ReleasePreparationBlock(GameProject p)
    {
        if (p?.Blueprint?.Prototype is { Phase: not PrototypePhase.Production }) return "release.unavailable";
        if (!IsReleaseCandidate(p) || !Projects.Contains(p)) return "release.unavailable";
        if (p.PostRelease == PostReleaseType.GameOfTheYear && (p.BaseProject?.IsReleased != true ||
            p.IncludedContent is not { Length: > 0 } || p.DevProgress < 1 || p.MonthsSpent <= 0)) return "release.not_edition";
        // A pre-link add-on could finish production without its source and be parked in polishing.
        if (!IsMarketEdition(p) && p.PostRelease != PostReleaseType.ConsoleHardware &&
            (!Enum.IsDefined(p.PostRelease) || p.DevProgress < 1 || p.BaseProject?.IsReleased != true)) return "release.not_edition";
        if (IsMarketEdition(p) && !_gm.HasGamePlatformSdk(p))
            return GameManager.SdkRequired;
        if (_gm.B07PreviewGameEngineRenewal(p).BlockKey is { } licenseBlock) return licenseBlock;
        if (p.Commissions.Any(order => order.B07AwaitingDelivery)) return "release.commission";
        if (IsMarketEdition(p) && ExtensionReleaseHold(p)) return "release.extension_hold";
        if (NeedsPlaytestReview(p)) return "release.review";
        if ((p.Playtest?.ReleaseFromMonth ?? 0) > _gm.GameMonth) return "hold";
        return null;
    }

    // The preview is also used to settle the choice. No reroll on closing the panel or loading a save.
    internal sealed record PlaytestOffer(PlaytestFocus Focus, float Before, float After, int Fee,
        int ReworkBugs, int TrimBugs, float ReworkProgress, float TrimProgress);

    internal static PlaytestOffer PreviewPlaytest(GameProject p)
    {
        // Crashes take priority over design feedback once the build has eight outstanding bugs.
        float fun = p.EffectiveGameplayScore;
        var focus = p.BugCount >= 8 ? PlaytestFocus.Stability : DesignBlueprint.Diagnose(p)?.Focus ??
            (p.StabilityScore < Math.Min(fun, p.GraphicsScore) ? PlaytestFocus.Stability :
                p.GraphicsScore < fun ? PlaytestFocus.Graphics : PlaytestFocus.Gameplay);
        float score = focus switch { PlaytestFocus.Graphics => p.GraphicsScore, PlaytestFocus.Stability => p.StabilityScore, _ => fun };
        float improvement = focus == PlaytestFocus.Gameplay ? p.PreviewGameplayGain(10f) : 10f;
        int fee = 6000 + (int)MathF.Round(Math.Clamp(p.Scale, 0, 1) * 18000);
        float productionLimit = Math.Max(p.DevProgress, ProductionProgressLimit(p, p.MonthsSpent));
        return new(focus, score, Math.Max(score, Math.Min(100, score + improvement)), fee,
            Math.Min(4, Math.Max(0, p.BugCount)), Math.Min(6, Math.Max(0, p.BugCount)),
            Math.Max(0, p.DevProgress - 0.08f), Math.Min(productionLimit, p.DevProgress + 0.08f));
    }

    public bool TryApplyPlaytest(GameProject p, PlaytestChoice choice)
    {
        if (!NeedsPlaytestReview(p) || !Projects.Contains(p) || !Enum.IsDefined(choice)) return false;
        var offer = PreviewPlaytest(p);
        bool developing = p.Phase == DevPhase.Developing;
        int fee = choice == PlaytestChoice.Rework ? offer.Fee : 0;
        if (fee > 0 && !_res.SpendMoney(fee, "playtest_rework", p.Name)) return false;
        if (fee > 0) _gm.RecordPaidService("qa", fee);

        // The project owns the receipt. Loading restores it without running effects or billing again.
        int releaseFrom = choice == PlaytestChoice.Rework && !developing ? _gm.GameMonth + 1 : 0;
        p.Playtest = new(choice, offer.Focus, fee, releaseFrom) { WorkingLoad = IndustryPlaytestLegacy.WorkingLoad(p, choice) };
        if (choice == PlaytestChoice.Rework)
        {
            p.RecordExternalDevelopment();
            p.DevelopmentCost += fee;
            switch (offer.Focus)
            {
                case PlaytestFocus.Gameplay: p.AdjustGameplay(10f); break;
                case PlaytestFocus.Graphics: p.GraphicsScore = offer.After; break;
                case PlaytestFocus.Stability: p.StabilityScore = offer.After; break;
            }
            p.FixBugs(offer.ReworkBugs);
            if (developing) p.DevProgress = offer.ReworkProgress;
        }
        else if (choice == PlaytestChoice.Trim)
        {
            p.BugCount -= offer.TrimBugs;
            if (developing) p.DevProgress = offer.TrimProgress;
        }
        IndustryPlaytestLegacy.Resolve(p, _gm.GameMonth);
        p.DevLog.Add(PlaytestText.Result(p.Playtest));
        if (developing && choice == PlaytestChoice.Trim) CheckProductionMilestone(p, ProductionTeam(p));
        return true;
    }

    internal static float PlaytestDemand(PlaytestChoice choice) => choice switch
    {
        PlaytestChoice.Rework => 1.04f, PlaytestChoice.Trim => 0.94f, _ => 1f
    };
}
