using System;
using System.Linq;

// Engine slots are append-only and already persisted in project order. Games keep their own
// royalty terms so later deals cannot change the settlement on an earlier production.
internal sealed record EngineLicense(int EngineSlot, EngineBizModel Model, float Fee, float Royalty, int PaidThrough);

public partial class AIStudio
{
    internal EngineLicense License { get; set; }
    internal float QuarterLicenseExpense { get; set; }
}

public partial class CompetitorAI
{
    internal static double OfferWeight(GameEngine engine, AIStudio studio, double expectedSalesIncome)
    {
        if (engine.IsDeprecated || engine.Generation <= 0 || engine.BizModel == EngineBizModel.Closed) return 0;
        double cash = Math.Max(0, studio.Money);
        double monthlyPayroll = Math.Max(1, studio.EmployeeCount) * 4000d;
        double upfront = engine.BizModel switch { EngineBizModel.Buyout => engine.BuyoutPrice,
            EngineBizModel.Subscription => engine.SubscriptionPrice, _ => 0 };
        if (upfront < 0 || upfront > cash) return 0;
        double cost = engine.BizModel switch { EngineBizModel.Subscription => upfront * 9,
            EngineBizModel.Royalty => expectedSalesIncome * Math.Clamp(engine.RoyaltyRate, 0, 1), _ => upfront };
        double merit = Math.Max(0, engine.QualityScore);
        double productivity = .12 + .88 * merit / (28 + merit);
        double operatingValue = productivity * (3 * monthlyPayroll + .20 * expectedSalesIncome);
        double willingness = operatingValue / (operatingValue + cost);
        double liquidity = (cash - upfront) / (cash - upfront + 2 * monthlyPayroll);
        return (1 + productivity) * willingness * willingness * (.2 + .8 * liquidity);
    }

    private void CheckEnginePurchase(AIStudio studio)
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem) || !_techMgr.EngineOpenForLicense ||
            studio.HasPlayerEngine || !studio.IsOperating) return;
        double expected = studio.Releases.TakeLast(4).Select(r => r.Sales * 20d)
            .DefaultIfEmpty(Math.Max(1, studio.EmployeeCount) * 24000d).Average();
        var weights = _gm.Engines.Select(engine => OfferWeight(engine, studio, expected)).ToArray();
        // Weight one belongs to continuing with the studio's own tools.
        double choice = Random.Shared.NextDouble() * (1 + weights.Sum());
        for (int i = 0; i < weights.Length; i++)
        {
            choice -= weights[i];
            if (choice < 0) { SignEngineLicense(studio, i, _gameMonth); return; }
        }
    }

    internal bool SignEngineLicense(AIStudio buyer, int slot, int month)
    {
        var engine = _gm.Engines[slot];
        if (!buyer.IsOperating || buyer.HasPlayerEngine || engine.IsDeprecated || engine.Generation <= 0 ||
            engine.BizModel == EngineBizModel.Closed) return false;
        float fee = engine.BizModel switch { EngineBizModel.Subscription => engine.SubscriptionPrice,
            EngineBizModel.Buyout => engine.BuyoutPrice, _ => 0 };
        if (!float.IsFinite(fee) || fee < 0 || (fee > 0 && buyer.Money < fee)) return false;
        buyer.License = new(slot, engine.BizModel, fee, engine.BizModel == EngineBizModel.Royalty ? Math.Clamp(engine.RoyaltyRate, 0, 1) : 0, month);
        buyer.HasPlayerEngine = true;
        foreach (var id in engine.AppliedTechs) buyer.TechLevels[id] = true;
        PayEngineFee(buyer, engine, fee);
        engine.LicenseCount++;
        Services.AchievementManager?.TrackLicense(engine, 1);
        return true;
    }

    private void RenewEngineLicense(AIStudio buyer, int month)
    {
        if (buyer.License is not { Model: EngineBizModel.Subscription } contract || contract.PaidThrough >= month) return;
        if (contract.Fee > buyer.Money && contract.Fee > 0)
        {
            buyer.License = null;
            buyer.HasPlayerEngine = false;
            return;
        }
        PayEngineFee(buyer, _gm.Engines[contract.EngineSlot], contract.Fee);
        buyer.License = contract with { PaidThrough = month };
    }

    private void SettleGameRoyalty(AIStudio studio, AIStudio.AIGameRelease game, float proceeds)
    {
        if (game.RoyaltyRate > 0 && game.EngineSlot >= 0 && game.EngineSlot < _gm.Engines.Count)
            PayEngineFee(studio, _gm.Engines[game.EngineSlot], proceeds * game.RoyaltyRate);
    }

    private void PayEngineFee(AIStudio buyer, GameEngine engine, float fee)
    {
        buyer.Money -= fee;
        buyer.QuarterLicenseExpense += fee;
        _res.EarnEngineRevenue(engine, fee);
    }
}
