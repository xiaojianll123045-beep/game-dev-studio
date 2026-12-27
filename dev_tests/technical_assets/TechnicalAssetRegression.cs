#if DEBUG
using System;
using System.Collections.Generic;
using System.Text.Json;

internal static class TechnicalAssetRegression
{
    internal static void Run()
    {
        const string Audio = TechnicalAssetPortfolio.Audio, Build = TechnicalAssetPortfolio.Build;
        var stock = new TechnicalAssetPortfolio();
        var delivery = new Dictionary<string, double> { [Audio] = .15, [Build] = .1 };
        Require(stock.Level(Audio) == 0, "No synthetic opening stock");
        Require(stock.RecordDelivery("game/example", delivery), "Project completion contributes");
        Require(!stock.RecordDelivery("game/example", delivery) && stock.Level(Audio) == .15, "Completion cannot be counted twice");
        Require(stock.RecordVerifiedRoute("game/example", "C", "DOS", delivery), "First released route contributes");
        Require(!stock.RecordVerifiedRoute("game/example", "C", "DOS", delivery), "Repeated route cannot be counted twice");
        Require(stock.Reuse(Audio, "C", "DOS") > stock.Reuse(Audio, "PASCAL", "DOS") &&
            stock.Reuse(Audio, "PASCAL", "DOS") > stock.Reuse(Audio, "C", "WIN"), "Route reuse is scoped");
        Require(stock.Reuse(Audio, "C", "DOS", "rival-other") == 0, "Other companies cannot reuse the player's assets");
        Require(stock.RecordVerifiedRoute("game/example", "C", "WIN", delivery), "A later batch can add a newly released route");

        stock.GrantLicense(Audio, new("historical/audio", "vendor", 4, 100, .5, ["DOS"]));
        stock.GrantLicense(Audio, new("rival/audio", "vendor2", 4, 120, .6, ["WIN"]));
        Require(stock.Reuse(Audio, "C", "DOS") == .5 && stock.Reuse(Audio, "C", "WIN") == .6 &&
            stock.Reuse(Audio, "C", "MAC") < .5 && stock.OwnedLevel(Audio) == .15, "Licenses remain compatibility-scoped and do not convey ownership");

        stock.Start(Build, new("crew", 4, 121, 3, 3, 3, .3, 1000));
        Require(!stock.Progress(Build, 4, 1, "crew"), "Partially staffed research does not complete");
        Require(!stock.Progress(Build, 4, 99, "crew") && stock.Pending(Build)?.RemainingWork == 2, "A month cannot be credited twice");
        var data = new IndustryCampaignData { TechnicalAssets = stock };
        var serialized = JsonSerializer.Serialize(data.TechnicalAssets);
        var restored = JsonSerializer.Deserialize<TechnicalAssetPortfolio>(serialized)!;
        restored.Validate(5);
        Require(restored.Pending(Build)?.RemainingWork == 2 && restored.Reuse(Audio, "C", "WIN") == .6, "Research and licenses persist");
        Require(!restored.RecordDelivery("game/example", delivery) &&
            !restored.RecordVerifiedRoute("game/example", "C", "WIN", delivery), "Delivery receipts persist");
        Require(restored.Progress(Build, 5, 2, "crew") && restored.Pending(Build) == null && restored.Level(Build) > .1,
            "Research continues after load and produces durable capital");
        restored.Validate(6);
        Require(JsonSerializer.Deserialize<TechnicalAssetPortfolio>("{}")!.Level(Audio) == 0 &&
            new IndustryCampaignData().TechnicalAssets.Level(Audio) == 0, "Old saves and successor companies start without unearned capabilities");
        var corrupted = JsonSerializer.Deserialize<TechnicalAssetPortfolio>("""{"Capabilities":{"audio":{"Owned":-1}}}""")!;
        try { corrupted.Validate(6); } catch (JsonException) { return; }
        throw new InvalidOperationException("Technical assets: invalid maturity accepted");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Technical assets: " + message);
    }
}
#endif
