using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record EcoHireQuote(long ApplicantId, string Region, TalentMarketDomain Domain, int Rank,
    int Salary, int Fees, int Benefits, int BenefitPercent, int Month, string WageSource, string BenefitSource,
    string PoolRegion, int Attraction);

public partial class GameManager
{
    // An economy and its containing region always address the same set of identities.
    private static string EcoPoolRegion(string area) => EconomicRegionCatalog.IsActive(area) ? area :
        area == "EM" ? "SAS" : EconomicRegionCatalog.ForEconomy(area);

    internal double EcoWageIndex(string area)
    {
        string region = EcoPoolRegion(area) ?? HomeRegion;
        string economy = EconomicRegionCatalog.CanonicalEconomy(area);
        if (economy == "IND") {
            // India was the legacy EM wage proxy. Retain its national GNI basis.
            double basis = OpeningSnapshot?.Area("EM").LaborIndex ?? StaffPolicy.RegionalIndex(CampaignStartYear, "EM");
            return basis * (double)(EconomicRegion(region)?.Next.WageMultiplier ?? 1);
        }
        double regional = CurrentRegionalWageIndex(region);
        if (economy == null) return regional;
        int year = CampaignStartYear;
        var nation = EconomyData.Get(economy, year);
        double perConsumer = nation.Low * nation.LowShare + nation.Middle * nation.MiddleShare + nation.High * nation.HighShare;
        double benchmark = EmpireRegionalEconomyData.Annual(region, year).IncomePerConsumer;
        return benchmark > 0 && perConsumer > 0
            ? regional * Math.Sqrt(Math.Clamp(perConsumer / benchmark, .25, 4)) : regional;
    }

    internal string EcoWageSource(string area)
    {
        string pool = EcoPoolRegion(area) ?? HomeRegion;
        string economy = EconomicRegionCatalog.CanonicalEconomy(area);
        if (economy != null && economy != "IND") return $"REGION:{economy}:{CampaignStartYear}";
        var source = economy == "IND" ? OpeningSnapshot?.Area("EM") : OpeningSnapshot?.Area(pool);
        var metric = source?.Data?.GetValueOrDefault("LaborIndex");
        // LaborIndex in the opening dataset is derived from Atlas GNI, never a measured wage.
        if (metric is { IsEstimate: false, Status: "derived", Year: int year } && metric.Area == economy)
            return $"GNI:{economy}:{year}";
        return $"REGION:{pool}:{metric?.Year ?? _calendar.StartYear}";
    }

    internal TalentApplicant EcoHireApplicant(long applicantId) => _recruitment?.ApplicantById(applicantId);

    internal bool EcoHireLive(long applicantId) => _recruitment?.PlayerCommitment(applicantId) == true;

    internal EcoHireQuote[] EcoHireQuotes(string region, TalentMarketDomain domain, int benefitPercent = 0)
    {
        if (!HasIndustryCampaign || _recruitment == null || !Enum.IsDefined(domain) || benefitPercent is < 0 or > 100)
            return Array.Empty<EcoHireQuote>();
        string pool = EcoPoolRegion(region);
        if (!string.IsNullOrEmpty(region) && pool == null) return Array.Empty<EcoHireQuote>();
        string domesticArea = pool == null ? HomeEconomy : null;
        string localPool = pool == null ? HomeRegion : null;
        var result = new List<EcoHireQuote>();
        foreach (var p in Recruitment.ActiveJobseekers(GameMonth).Where(p => p.Domain == domain).OrderBy(p => p.Id)) {
            string origin = CareerApplicantRegion(p);
            if (pool != null && pool != origin || EcoHireLive(p.Id) ||
                !Recruitment.CanJoin(p, TalentMarket.Player, domain, GameMonth)) continue;
            string area = pool != null ? region : origin == localPool ? domesticArea ?? origin : origin;
            int market = EcoHiringMarketWage(p, area);
            int attraction = Math.Clamp(MarketAttraction(domain, market, area: origin) + benefitPercent / 2, 0, 100);
            // A targeted bid can cover a reputation shortfall with higher cash pay.
            int threshold = 30 + 10 * (p.Rank / 3);
            int premium = Math.Max(0, threshold - attraction);
            var job = new TalentVacancy(0, TalentMarket.Player, domain, p.Rank, p.Rank, 1, int.MaxValue,
                Math.Max(threshold, attraction), GameMonth, false, true);
            int expected = Recruitment.QuoteOffer(job, p, market);
            double bid = Math.Max(expected, market * (1 + premium / 100d));
            if (bid > 1_000_000_000) continue;
            int salary = (int)Math.Ceiling(bid / 100) * 100;
            int benefits = (int)(((long)salary * benefitPercent + 99) / 100);
            result.Add(new(p.Id, area, domain, p.Rank, salary, TalentMarket.PostingFee + TalentMarket.OfferFee,
                benefits, benefitPercent, GameMonth, EcoWageSource(area), "POLICY:PCT", origin, job.Attraction));
        }
        return result.ToArray();
    }

    internal bool TryEcoHire(EcoHireQuote quote)
    {
        if (_gameOver || quote == null || quote.Month != GameMonth ||
            !EcoHireQuotes(quote.Region, quote.Domain, quote.BenefitPercent).Contains(quote) ||
            _res.Money < (long)quote.Salary + quote.Fees + quote.Benefits) return false;
        var person = EcoHireApplicant(quote.ApplicantId);
        return Recruitment.TryTargetedBid(person, quote.Salary, EcoHiringMarketWage(person, quote.Region),
            quote.Attraction, quote.Month, quote.Benefits, EcoWageIndex(quote.Region), PayMarketFee);
    }

    private int EcoHiringMarketWage(TalentApplicant person, string area)
    {
        if (EconomicRegionCatalog.IsActive(area)) return MarketWage(person, area);
        double basePay = Recruitment.MedianWage(person.Domain, person.Rank, GameMonth) is int median ? median :
            TalentProgression.MarketPay(person.Rank, person.Ability, 1);
        return Math.Max(1, (int)StaffPolicy.RoundWage((float)(basePay * EcoWageIndex(area))));
    }
}
