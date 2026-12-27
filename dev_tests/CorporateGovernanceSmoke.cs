#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class CorporateGovernanceSmoke : Node
{
    public override void _Ready()
    {
        try {
            int assertions = 0;
            void Check(bool success, string assertion) {
                assertions++;
                if (!success) throw new InvalidOperationException(assertion);
            }
            var rows = Enumerable.Range(13, 12).Select(i => new CompanyFinancePeriod(i, 100_000, 20_000)).ToArray();
            CorporateValuation Value(CompanyFinancePeriod[] evidence, int through, bool distress = false) =>
                CorporateGovernance.Value(evidence, through, 300_000, 200_000, 100_000, 0, 1, 0, distress);
            Check(Value(rows.Take(5).ToArray(), 17).Stage == CorporateValuationStage.Seed, "5 closes: seed");
            Check(Value(rows.Take(6).ToArray(), 18).Stage == CorporateValuationStage.Growth, "6 closes: growth");
            var mature = Value(rows, 24);
            Check(mature.Stage == CorporateValuationStage.Established && mature.Equity == 1_920_000, "12 profitable closes: 8x real profit");
            Check(Value(rows.Select(r => r with { AfterTaxProfit = 10_000 }).ToArray(), 24).Equity == 960_000, "profit-only change halves P/E equity");
            Check(Math.Abs(Value(rows, 24, true).Equity - 210_000) < .001, "distress: cash plus haircut noncash less liabilities");
            Check(CorporateGovernance.Passes(100, 51, 0) && !CorporateGovernance.Passes(100, 50, 0) &&
                CorporateGovernance.Passes(100, 50, 1), "strict majority of all existing shares");
            Check(CompanyFinanceRules.NewShares(101, .20) == 26, "integer dilution rounds up");
            var fixedDebt = CorporateGovernance.DebtCapacity(20_000, 5_000, 100_000, .06, 36, false, 1_000_000);
            Check(fixedDebt.MonthlyNewService == 11_000, "cash DSCR minus signed service");
            Check(CorporateGovernance.DebtCapacity(20_000, 5_000, 100_000, .08, 36, false, 1_000_000).MaximumNewDebt < fixedDebt.MaximumNewDebt,
                "higher stressed rate reduces capacity");
            Check(CorporateGovernance.DebtCapacity(20_000, 5_000, 100_000, .06, 36, false, 25_000).MaximumNewDebt == 25_000,
                "collateral ceiling binds");
            Check(CorporateGovernance.DebtCapacity(6_000, 5_000, 100_000, .06, 36, false, 1_000_000).MaximumNewDebt == 0,
                "existing service blocks new debt");
            Check(CorporateGovernance.ConversionFraction(60_000, 40_000) == .6 && CorporateGovernance.ConversionFraction(60_000, 0) == .95,
                "debt conversion uses post-money and caps insolvency dilution");
            var projection = CorporateGovernance.Project(100, 0, 50, new double[] { 170, 20 });
            Check(projection.EndingCash == 10 && projection.MinimumCash == -20 && !projection.Funded, "interim cash failure not cured by later balance");
            var integration = new CorporateIntegration("Target", 24, .55, 23_456.78);
            var state = new IndustryCampaignData();
            state.CorporateIntegrations["player/"] = integration;
            var json = JsonSerializer.Serialize(state.CorporateIntegrations);
            Check(JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, CorporateIntegration>>(json)["player/"] == integration,
                "integration record round-trips");
            GD.Print($"CAPITAL_SMOKE_OK assertions={assertions}");
            GetTree().Quit();
        } catch (Exception e) { GD.PushError(e.ToString()); GetTree().Quit(1); }
    }
}
#endif
