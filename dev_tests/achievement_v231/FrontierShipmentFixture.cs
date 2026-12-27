using System;

public partial class GameManager
{
    internal void AssertFrontierShipmentContract()
    {
        const string rewrite = "ach_rewrite_history", photonics = "ach_photonics_too_fragile";
        const string hedge = "ach_engineering_hedge", blurry = "ach_ai_blurry_mess", comeback = "ach_sega_comeback";
        static void Check(bool condition, string detail)
        {
            if (!condition) throw new InvalidOperationException("Frontier shipment: " + detail);
        }
        static bool Earned(string id) => AchievementV231Progress.IsUnlocked(id);
        Check(LoadGame("user://qa-frontier-school-start.json"), "open an unsigned career");
        Frontiers.RecoveryMonth = GameMonth - 1;
        Frontiers.Restructurings = 1;
        var flagship = new GameProject { Name = "QA neural flagship", IsReleased = true };
        _devMgr.CompletedProjects.Add(flagship);
        string flagshipId = flagship.DesktopId;
        var graphics = new IndustryWallProject
        {
            Route = "neural", Stage = IndustryFrontierStage.Validation,
            Validation = FrontierConfig.ProofTarget, Flagship = flagshipId
        };
        Frontiers.Projects["graphics"] = graphics;
        Frontiers.Active = "graphics";
        _devMgr.PlayerTrust = 40;
        Check(!Earned(rewrite) && ShipIndustryFrontier("graphics"), "ship a validated wall outside the monthly close");
        int shipped = GameMonth;
        const string delivered = "user://qa-frontier-shipped.json";
        Check(SaveGame(delivered) && LoadGame(delivered) && StepIndustryMonth() && GameMonth > shipped,
            "close the following month after saving and reloading the shipment");
        Check(Earned(rewrite) && Earned(comeback) && !Earned(blurry) && !Earned(hedge),
            "the dated shipment qualifies for the early wall and comeback, low reputation alone does not qualify");

        Frontiers.Adopted[flagshipId] = NeuralReviewPending;
        Check(StepIndustryMonth() && Earned(blurry) && (Frontiers.Adopted[flagshipId] & NeuralReviewPending) == 0,
            "a recorded neural overload awards only when the later reputation penalty settles");
        Frontiers.Projects["compiler"] = new()
        {
            Route = "verified", Stage = IndustryFrontierStage.Validation,
            Validation = FrontierConfig.ProofTarget, Flagship = flagshipId
        };
        Frontiers.Active = "compiler";
        Check(ShipIndustryFrontier("compiler") && StepIndustryMonth() && !Earned(hedge), "two unrelated shipped walls are insufficient");

        var silicon = new IndustryWallProject
        {
            Route = "photonics", Stage = IndustryFrontierStage.Validation, Spent = 1000,
            Validation = FrontierConfig.CommercialYield, Lots = 1, Accepted = 1
        };
        Frontiers.Projects["silicon"] = silicon;
        Frontiers.Active = "silicon";
        Check(ShipIndustryFrontier("silicon") && StepIndustryMonth() && Earned(hedge) && !Earned(photonics),
            "photonics offsets neural bandwidth pressure after the first ceremony, but a shipment is not yet profitable");
        var sale = new IndustryHardwareSale { Month = GameMonth, Units = 100 };
        Hardware.Products.Add(new() { Id = 1, Name = "QA royalties", LastSale = sale });
        SettleFrontierLicenses();
        CollectIndustryMonthEvents();
        Check(silicon.Receipts == 900 && !Earned(photonics), "positive royalties below cost are insufficient");
        sale.Units = 20;
        SettleFrontierLicenses();
        CollectIndustryMonthEvents();
        Check(silicon.Receipts == 1080 && Earned(photonics), "royalty profitability after the shipment month awards the achievement");
        Godot.GD.Print("FRONTIER_SHIPMENT_CONTRACT_PASS");
    }
}
