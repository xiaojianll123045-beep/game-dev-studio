#if DEBUG
using System;
using System.Text.Json;

internal static class EcoTechRegression
{
    internal static void Run()
    {
        static void Require(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("eco-tech: " + label);
        }
        Require(!GameManager.IndependentOsMarket(0, 40, 100m, 200m) && !GameManager.IndependentOsMarket(2.9, 40, 100m, 200m) &&
            !GameManager.IndependentOsMarket(3, 40, 100m, 99m) && GameManager.IndependentOsMarket(3, 40, 100m, 100m),
            "independent OS needs cash and an addressable fleet");
        var wallet = HouseholdWallet.Open([100000L, 0L, 0L], 1);
        const HouseholdUse software = HouseholdUse.Software;
        long count = EcoTechCheckout.Limit(20, wallet.Available(software), n => EcoTechCheckout.RetailCents(n, 33.335));
        Require(count == 2 && EcoTechCheckout.RetailCents(1, 33.335) == 3334, "OS batch rounding");
        wallet.Post(software, "os:test", new(6667, 0, 0, null));
        wallet.Post(software, "os:test", new(6667, 0, 0, null));
        Require(wallet.Available(software) == 3333, "receipt uniqueness");
        Require(EcoTechCheckout.Limit(25, wallet.Available(software), n => 1200m * n) == 2, "shared retail limit");
        wallet.Post(software, "b04:test", new(2400, 1200, 0, null));
        Require(wallet.Available(software) == 2133 && wallet.Available(HouseholdUse.Services) == 30000, "refund and separation");
        Require(EcoTechCheckout.Allocate(5, 4, 3) == (3L, 0L, 2L), "unfunded churn");
        Require(EcoTechCheckout.Allocate(5, 4, 7) == (5L, 2L, 0L), "renewal priority");
        Require(EcoTechCheckout.Limit(long.MaxValue, 0, n => n) == 0, "empty budget");
        var lot = new CompetitorCourtLot { Kind = CompetitorLotKind.Division, Seller = 4, Winner = 0, Result = CompetitorLotResult.NoBid };
        Require(!EcoTechEstate.SoldDivision(lot), "no bid preserves estate");
        lot.Result = CompetitorLotResult.Sold;
        Require(EcoTechEstate.SoldDivision(lot), "court transfer to player");
        lot.Kind = CompetitorLotKind.Line;
        Require(!EcoTechEstate.SoldDivision(lot), "equipment conveys no publisher rights");
        var license = new FixF11LicenseReceipt("buyer", "lang", "estate", 20m, 12);
        Require(EcoTechEstate.ValidLicense(license, "buyer", "lang", "estate", 11) &&
            !EcoTechEstate.ValidLicense(license, "buyer", "lang", "estate", 12) &&
            !EcoTechEstate.ValidLicense(license, "other", "lang", "estate", 11), "existing license term and identity");
        var state = new RivalProductResearchState { LastProgressMonth = 8 };
        state.Active.Add(new() { Kind = RivalProductKind.Compiler, CompanyId = "firm", Id = "compiler",
            DirectionId = "compiler", RequiredPersonMonths = 12m, CompletedPersonMonths = 3m, StartedMonth = 5 });
        var root = JsonSerializer.SerializeToElement(new { rivalProductResearch = state });
        var restored = RivalProductResearchState.Read(root, 8);
        Require(restored.LastProgressMonth == 8 && restored.Active[0].CompletedPersonMonths == 3m, "compiler work survives reload");
    }
}
#endif
