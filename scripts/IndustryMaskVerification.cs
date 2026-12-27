using System;
using System.Linq;

public partial class GameManager
{
    private HardwareMaskVerification PlayerMaskVerification()
    {
        double maturity = 0;
        foreach (var suite in Empire.Products) {
            if (suite.Frozen || suite.Users < 1 || !EmpireRules.Value.Products.Any(p => p.Id == suite.Id && p.Hook == "tapeout")) continue;
            maturity = Math.Max(maturity, suite.ImplementationGrade / (1 + suite.CodeDebt));
        }
        var compiler = FrontierProject("compiler");
        double formal = compiler?.Stage switch {
            IndustryFrontierStage.Shipped => 1,
            IndustryFrontierStage.Validation => Math.Clamp(compiler.Validation / FrontierConfig.ProofTarget, 0, 1),
            _ => 0
        };
        return new(maturity, formal);
    }

    private double ReadCompetitorEdaSavings(IndustryRivalFirm firm)
    {
        var factory = firm.Manufacturing;
        if (factory == null) return 0;
        var last = factory.Models.FindLast(p => p.Blueprint.Asic);
        var board = factory.Mask?.Product.Blueprint ?? last?.Blueprint;
        if (board == null) return 0;
        double nre = factory.Mask?.Nre ?? IndustryHardwareDesign.MaskNre(board);
        double metalShare = HardwareEngineeringBalance.Get("respinMetalShare");
        double repairCost = nre * (1 - metalShare + metalShare * HardwareEngineeringBalance.Get("metalNreRatio"));
        var current = CompetitorMaskVerification(firm);
        var improved = current with { EdaMaturity = NextEdaMaturity(firm) };
        return repairCost * (current.FailureChance(board.Architecture) - improved.FailureChance(board.Architecture));
    }

    private static double NextEdaMaturity(IndustryRivalFirm firm) =>
        firm.MaskToolMaturity + (1 - firm.MaskToolMaturity) * Math.Clamp(firm.Sdk, 0, 1);

    private HardwareMaskVerification CompetitorMaskVerification(IndustryRivalFirm firm)
    {
        bool verified = Frontiers.Races.Exists(r => r.Studio == firm.Name && r.Wall == "compiler" && r.StrikeMonth >= 0);
        return new(firm.MaskToolMaturity, verified ? 1 : 0);
    }
}
