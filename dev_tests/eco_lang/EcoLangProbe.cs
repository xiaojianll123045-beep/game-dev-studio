#if DEBUG
using System;
using System.Linq;
using System.Text.Json;

// Include in an isolated game assembly. Call Run on an initialized industry campaign.
internal static class EcoLangProbe
{
    internal static void Run(GameManager gm)
    {
        static void Check(bool ok, string label) { if (!ok) throw new Exception(label); }
        int first = GameManager.EcoTranslationAllocation(160, 0, 15);
        int second = GameManager.EcoTranslationAllocation(160 - first, first, 100);
        Check(first == 15 && second == 25 && GameManager.EcoTranslationAllocation(120, first + second, 1) == 0, "shared hours");
        Check(GameManager.EcoTranslationAllocation(0, 0, 40) == 0, "leave");
        var game = new GameProject { WizardPlan = new() { LanguageId = "ASM" }, Scale = 1, Genre = GameGenre.RPG };
        var region = RegionalMarket.Regions.First(r => !gm.CanAdapt(game, "0", r, gm.GameMonth));
        string lang = gm.GameLocalizationLanguages(region).First();
        game.WizardPlan = game.WizardPlan with { LanguageId = lang };
        Check(!gm.CanAdapt(game, "0", region, gm.GameMonth), "programming language leak");
        var scope = new GameLocalizationScope(region, lang) { Owner = new TranslationOwner("team") };
        var plain = GameManager.QuoteGameLocalization(game, scope with { Qa = false }, 0, -1);
        var proof = GameManager.QuoteGameLocalization(game, scope, 0, -1);
        Check(proof.Fee > plain.Fee && proof.ConversionBoost > plain.ConversionBoost, "proofreading");
        var order = new CommissionOrder(CommissionService.Localization, 1, 0, 1, 1)
            { Localization = new(scope, 100, 0, 0, .1) { StaffHours = 2, CompletedHours = 1 } };
        game.Commissions.Add(order);
        bool Open() => gm.CanAdapt(game, "0", region, gm.GameMonth);
        Check(!GameManager.EcoLocalizationReady(order) && !Open(), "pending");
        var restored = JsonSerializer.Deserialize<CommissionOrder>(JsonSerializer.Serialize(order));
        Check(restored.Localization.CompletedHours == 1 && !GameManager.EcoLocalizationReady(restored), "save progress");
        order.Localization.CompletedHours++;
        Check(GameManager.EcoLocalizationReady(order) && !Open(), "waiting for delivery");
        order.Received = gm.GameMonth;
        Check(Open(), "delivered");
        var lift = gm.LocalizedGameConversion(game, "0", region);
        game.Commissions.Add(order with { });
        Check(lift > 1 && lift == gm.LocalizedGameConversion(game, "0", region), "duplicate boost");
        var legacy = order with { Localization = new(scope, 100, 0, 0, .1) };
        Check(GameManager.EcoLocalizationReady(legacy), "legacy missing hours");
    }
}
#endif
