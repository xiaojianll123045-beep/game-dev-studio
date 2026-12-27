using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

internal sealed record FollowupTerms(double? Price, float Scale, float Months)
{
    internal bool IsValid => (!Price.HasValue || ProductPricing.Valid(Price.Value)) &&
        float.IsFinite(Scale) && Scale is > 0 and <= 1 && float.IsFinite(Months) && Months >= 1;

    internal static Func<FollowupTerms> AddInputs(Container card, GameProject source, PostReleaseType type,
        out SpinBox duration, out SpinBox scopeField)
    {
        SpinBox Add(string name, string label, double min, double max, double step, double value)
        {
            card.AddChild(WorkspaceUi.Text(label, 13));
            var input = new SpinBox { Name = name, MinValue = min, MaxValue = max, Step = step, Value = value };
            GameManager.StyleBusinessNumber(input);
            card.AddChild(input);
            return input;
        }

        SpinBox price = null;
        if (type == PostReleaseType.BugFixPatch)
        {
            WorkspaceUi.Heading(card, Loc.Tr("development.followup.patch_free"), Loc.Tr("development.followup.patch_free_reason"));
        }
        else
            price = Add(type == PostReleaseType.GameOfTheYear ? "AnnualEditionPrice" : "FollowupPrice",
                Loc.Tr("dev.custom_price"), ProductPricing.Min, ProductPricing.Max, ProductPricing.Step,
                GameDevManager.DefaultFollowupPrice(type, source));
        var scope = Add("FollowupScale", Loc.Tr("dev.scale"), 1, 100, 1, GameDevManager.DefaultFollowupScale(type, source) * 100);
        scope.Editable = GameDevManager.AdjustsFollowupScope(type);
        scopeField = scope;
        float months = GameDevManager.QuotePostReleaseMonths(type, source, GameDevManager.PostReleaseStrategy.Balanced);
        var time = Add("FollowupMonths", Loc.Tr("devmenu.months_unit"), 1, Math.Max(60, months), .01, months);
        duration = time;
        return () => new(price == null ? null : ProductPricing.Round(price.Value), (float)(scope.Value / 100), (float)time.Value);
    }
}

public partial class GameDevManager
{
    internal IEnumerable<Platform> PortPlatforms(GameProject source)
    {
        if (source?.IsReleased != true || !IsMarketEdition(source) || source.PostRelease == PostReleaseType.Port ||
            source.Platform == Platform.All || source.PostRelease == PostReleaseType.Remaster && source.MonthsOnMarket == 0)
            yield break;
        foreach (var platform in new[] { Platform.PC, Platform.Console, Platform.Mobile })
            if (platform != source.Platform && PlatformAvailable(platform) && _gm.HasGamePlatformSdk(platform, null) && !Projects.Any(p =>
                p.PostRelease == PostReleaseType.Port && p.BaseProject == source && p.PlatformTarget == null && p.Platform == platform))
                yield return platform;
    }

    internal static float DefaultFollowupScale(PostReleaseType type, GameProject source) => type switch
    {
        PostReleaseType.BugFixPatch => .10f,
        PostReleaseType.ContentUpdate => .15f,
        PostReleaseType.SkinDLC => .08f,
        PostReleaseType.Expansion => .50f,
        PostReleaseType.GameOfTheYear => source.Scale,
        PostReleaseType.Remaster => .70f,
        PostReleaseType.Port => .30f,
        PostReleaseType.Sequel => SequelScale(source),
        PostReleaseType.ModKit => .05f,
        _ => .20f
    };

    internal static double DefaultFollowupPrice(PostReleaseType type, GameProject source) => ProductPricing.Round(type switch
    {
        PostReleaseType.GameOfTheYear => AnnualEditionPrice(source),
        PostReleaseType.Expansion => source.OriginalListPrice * .50,
        PostReleaseType.Remaster => source.OriginalListPrice * .80,
        PostReleaseType.Port => source.OriginalListPrice * .70,
        PostReleaseType.SkinDLC => Math.Max(5, source.OriginalListPrice * .20),
        PostReleaseType.ContentUpdate => source.OriginalListPrice * .15,
        PostReleaseType.BugFixPatch or PostReleaseType.ModKit => 0,
        _ => source.OriginalListPrice * .30
    });

    internal GameProject CreateConfiguredFollowup(GameProject source, PostReleaseType type, PostReleaseStrategy strategy,
        FollowupTerms terms, IndustryPlatformTarget model = null, Platform? portPlatform = null)
    {
        if (type == PostReleaseType.Sequel) return null;
        if (model == null) return CreateFollowup(source, type, strategy, false, terms: terms, portPlatform: portPlatform);
        return type == PostReleaseType.Port && RivalPortTargets(source).FirstOrDefault(t => t.SameModel(model)) is { } current
            ? CreateFollowup(source, type, strategy, false, portMachine: current, terms: terms) : null;
    }
}
