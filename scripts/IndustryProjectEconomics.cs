using System;

internal readonly record struct IndustryProjectQuote(int Generation, int Staff, float Debt, long Production, long Coordination, long Rework)
{
    internal long Development => Production + Coordination + Rework;

    internal long EngineeringBudget { get; init; }
    internal long DueNow { get; init; }
    internal long ContractValue => EngineeringBudget > 0 ? EngineeringBudget : Development;
    internal long SigningFee => EngineeringBudget > 0 ? DueNow : Development;

    internal string Breakdown()
    {
        if (Generation == 0) return "";
        const string key = "industry.economics.quote";
        string text = Loc.TrF(key, Generation, Production, Staff, Coordination, Debt, Rework);
        if (EngineeringBudget > 0) return EngineeringText.Get("funding", EngineeringBudget, DueNow, EngineeringBudget - DueNow);
        if (text != key) return text;
        return $"{Loc.Tr("industry.gov.area.product")} ¥{Production:N0} · {Loc.Tr("crew.members")} ({Staff}) ¥{Coordination:N0} · {Loc.TrF("dev.debt_val", Debt)} ¥{Rework:N0}";
    }
}

public partial class GameDevManager
{
    private const float FlagshipScale = .7f;

    internal IndustryProjectQuote QuoteProjectEconomics(float scale, GameProject sequelSource = null, DesignBlueprint design = null)
    {
        long sequel = sequelSource == null ? 0 : QuoteFollowupBaseCost(PostReleaseType.Sequel, sequelSource);
        if (_gm?.HasIndustryCampaign != true) return new(0, 0, 0, sequel, 0, 0);

        int generation = _gm.QualifiedHardwareGeneration;
        int staff = _empMgr.Employees.Count;
        double scope = Math.Clamp(scale, 0f, 1f);
        long flagship = 0;
        float debt = 0;
        if (scope >= FlagshipScale)
        {
            double extent = (scope - FlagshipScale) / (1d - FlagshipScale);
            flagship = (long)Math.Round(24_000 * (1 + extent) * Math.Pow(2.5, generation - 1));
            debt = Math.Clamp(DebtMgr.ComputeTotalDebt(), 0, 100);
        }
        // Preproduction coordination services are booked per title. Staff wages are already paid by payroll.
        int excess = Math.Max(0, staff - 10);
        long coordination = (long)Math.Round((30 + 90 * scope) * excess * (1 + excess / 100d));
        long rework = (long)Math.Round(flagship * (debt / 200d));
        // The predecessor-derived fee already funds production on the sequel.
        var quote = new IndustryProjectQuote(generation, staff, debt, Math.Max(sequel, flagship), coordination, rework);
        if (design?.Engineering == null) return quote;
        long total = quote.Development + _gm.IndustryOsArtBudget(design.Engineering);
        return quote with { EngineeringBudget = total, DueNow = DesignBlueprint.Rules.Prototype(total, scale) };
    }
}

public partial class GameManager
{
    internal double NewDesignRoute(string projectId) => ReviewDesignRoute(
        IndustryFrontierResearch.InitialDifficulty(Crisis.Seed, projectId, FrontierConfig.RouteSigma));
    internal double ReviewDesignRoute(double difficulty) => IndustryFrontierResearch.Review(difficulty, FrontierCoreReview);
}
