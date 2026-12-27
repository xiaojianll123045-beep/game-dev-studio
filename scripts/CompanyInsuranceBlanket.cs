using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private decimal BlanketExposure(InsuranceSite site, InsuranceProduct product, InsuranceRules rules)
    {
        var risk = InsuranceRiskData.Current;
        string region = site.Region ?? HomeRegion;
        decimal value = 0;
        if (product.LossKinds.Any(kind => kind is "property" or "cash" or "interruption"))
            value += site.PropertyValue;
        if (product.LossKinds.Contains("computer")) value += site.ComputerValue;
        value = Math.Max(value, risk.MinimumLocationExposure);
        decimal weight = 1 + (!site.Fire && product.Perils.Contains("fire") ? rules.MissingFireLoading : 0) +
            (!site.Security && product.Perils.Contains("theft") ? rules.MissingSecurityLoading : 0) +
            (site.Notice ? rules.OpenNoticeLoading : 0);
        if (product.Perils.Contains("theft") && site.TheftRate > 0)
            weight += risk.LocationHazardWeight * (site.TheftRate / (decimal)BuildRules.TheftRisk - 1);
        if (product.Perils.Contains("natural_disaster"))
            weight += risk.LocationHazardWeight * ((decimal)risk.FloodReturnMonths / risk.FloodMonths(region) - 1);
        if (product.Perils.Contains("workplace_injury"))
            weight += risk.LocationHazardWeight * ((decimal)risk.AccidentReturnDays / risk.AccidentDays(region) - 1);
        return value * Math.Max(risk.LocationHazardWeight, weight);
    }

    private InsuranceQuote CurrentInsuranceQuote(InsuranceProduct product, InsuranceSite site, decimal limit,
        decimal deductible, int month, int day, InsuranceRules rules)
    {
        decimal? exposure = site.Id == CompanyInsuranceSiteId
            ? InsurableSites().Sum(location => BlanketExposure(location, product, rules)) : null;
        decimal equipmentValue = !exposure.HasValue && product.LossKinds.Contains("computer") ? CompanyEquipmentInsuranceValue(site.Id) : 0;
        var quote = _insurance.Quote(product, site, DeclareActualInsuranceSite(site), limit, deductible, month, day, rules, exposure);
        decimal loading = CompanyInsuranceLoading(month);
        return quote with { CompanyRiskLoading = loading, AddedEquipmentBasis = equipmentValue,
            Premium = CompanyRatedInsurancePremium(quote, rules, loading, equipmentValue) };
    }

    private static decimal CompanyRatedInsurancePremium(InsuranceQuote quote, InsuranceRules rules, decimal loading, decimal equipmentValue)
    {
        decimal premium = CompanyInsuranceBook.RatedPremium(quote.Limit + equipmentValue, quote.Product, rules,
            quote.Risk, quote.Experience, quote.DeductibleFactor, quote.BlanketExposure);
        return decimal.Round(premium * loading, 2);
    }

    private void AdvanceBlanketLocations()
    {
        int month = _calendar.MonthOf(BusinessDay);
        var policies = _insurance.Policies.Values.Where(p => p.Signed.Site.Id == CompanyInsuranceSiteId &&
            p.Effective(month, BusinessDay)).ToArray();
        if (policies.Length == 0) return;
        var locations = InsurableSites().ToArray();
        foreach (var policy in policies)
        {
            var added = locations.Where(s => !policy.DeclaredLocations.ContainsKey(s.Id)).ToArray();
            if (added.Length == 0) continue;
            var prior = policy.At(BusinessDay);
            decimal originalExposure = prior.BlanketExposure ?? policy.DeclaredLocations.Values.Sum(s => BlanketExposure(
                locations.FirstOrDefault(current => current.Id == s.Id) ?? s, prior.Product, policy.Terms));
            decimal exposure = originalExposure + added.Sum(s => BlanketExposure(s, prior.Product, policy.Terms));
            // Keep the opening price of older contracts. Charge only the increment for the new site(s).
            decimal Rated(decimal amount) => CompanyInsuranceBook.RatedPremium(prior.Limit, prior.Product, policy.Terms,
                prior.Risk, prior.Experience, prior.DeductibleFactor, amount) * prior.CompanyRiskLoading;
            decimal premium = decimal.Round(prior.Premium + Rated(exposure) - Rated(originalExposure), 2);
            decimal charge = ProratedInsurancePremium(policy, premium - prior.Premium);
            if (_res.PostInsurancePremium(charge, policy.Id) != null) continue;
            foreach (var location in added) policy.DeclaredLocations.Add(location.Id, location);
            policy.Endorsements.Add(prior with { Month = month, Day = BusinessDay, BlanketExposure = exposure, Premium = premium });
            _insuranceRevision++;
        }
    }
}
