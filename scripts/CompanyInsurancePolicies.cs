using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal sealed record InsuranceMarketCarrier(string Id, string Translation, decimal AnnualRateFactor,
    decimal UnprotectedFireFactor, decimal UnprotectedTheftFactor)
{
    internal static readonly InsuranceMarketCarrier[] All = ThermalData.Read<InsuranceMarketCarrier[]>("insurance_market.json");
}

public partial class GameManager
{
    private const string CompanyInsuranceSiteId = "company/all";

    private static IEnumerable<InsuranceRules> InsuranceOptions()
    {
        var basis = InsuranceRules.Current;
        yield return basis;
        foreach (var carrier in InsuranceMarketCarrier.All.Where(c => c.Id != basis.InsurerId))
            yield return basis with {
                InsurerId = carrier.Id,
                Products = basis.Products.Select(p => p with {
                    AnnualRate = p.AnnualRate * carrier.AnnualRateFactor,
                    UnprotectedFireShare = p.UnprotectedFireShare * carrier.UnprotectedFireFactor,
                    UnprotectedTheftShare = p.UnprotectedTheftShare * carrier.UnprotectedTheftFactor
                }).ToArray()
            };
    }

    private static string InsuranceCarrierName(string id) => id == "insurer.independent.mutual" ? InsuranceName("insurer")
        : InsuranceMarketCarrier.All.FirstOrDefault(c => c.Id == id) is { } carrier ? InsuranceName(carrier.Translation) : id;

    private IEnumerable<InsuranceSite> InsuranceOfferSites()
    {
        var sites = InsurableSites().ToArray();
        if (sites.Length > 0) yield return new(CompanyInsuranceSiteId, Loc.Tr("insurance.blanket"),
            sites.All(s => s.Fire), sites.All(s => s.Security), sites.Any(s => s.Notice));
        foreach (var site in sites) yield return site;
    }

    private static bool ValidInsuranceAmounts(decimal limit, decimal deductible) => limit > 0 && limit <= InsuranceRiskData.Current.MaximumPolicyAmount &&
        deductible >= 0 && deductible < limit && limit == decimal.Round(limit, 2) && deductible == decimal.Round(deductible, 2);

    private static bool EquivalentInsuranceQuote(InsuranceQuote a, InsuranceQuote b) =>
        a.Product.Id == b.Product.Id && a.Product.AnnualRate == b.Product.AnnualRate &&
        a.Product.UnprotectedFireShare == b.Product.UnprotectedFireShare && a.Product.UnprotectedTheftShare == b.Product.UnprotectedTheftShare &&
        (a with { Product = b.Product }) == b;

    private Dictionary<string,InsuranceQuote> FreezeInsuranceQuotes(IEnumerable<string> policies, int day) =>
        policies.ToDictionary(id => id, id => _insurance.Policies[id].At(day), StringComparer.Ordinal);

    private decimal InsuranceMonthsLeft(InsurancePolicy policy)
    {
        decimal MonthOffset(int day)
        {
            int month = _calendar.MonthOf(day);
            return month + (decimal)(day - _calendar.Start(month) - 1) / _calendar.MonthLength(month);
        }
        return Math.Clamp((MonthOffset(policy.EndDay) - MonthOffset(BusinessDay)) /
            (MonthOffset(policy.EndDay) - MonthOffset(policy.Signed.Day)), 0, 1);
    }

    private decimal ProratedInsurancePremium(InsurancePolicy policy, decimal annualDifference) =>
        decimal.Round(annualDifference * InsuranceMonthsLeft(policy), 2);

    private InsuranceQuote EndorsementQuote(InsurancePolicy policy, decimal limit, decimal deductible)
    {
        var active = policy.At(BusinessDay);
        if (limit < active.Limit || !ValidInsuranceAmounts(limit, deductible)) return null;
        decimal factor = Math.Max(policy.Terms.MinimumDeductibleFactor, 1 - deductible / limit * policy.Terms.DeductibleCredit);
        var revised = active with { Limit = limit, Deductible = deductible, DeductibleFactor = factor, Month = GameMonth, Day = BusinessDay };
        return revised with { Premium = CompanyRatedInsurancePremium(revised, policy.Terms, active.CompanyRiskLoading, active.AddedEquipmentBasis) };
    }

    private string EndorseInsurance(InsurancePolicy policy, InsuranceQuote shown, bool cancel)
    {
        if (ModDecisionReadOnly || !policy.Effective(GameMonth, BusinessDay)) return "changed";
        var old = policy.At(BusinessDay);
        var updated = cancel || shown == null ? null : EndorsementQuote(policy, shown.Limit, shown.Deductible);
        if (!cancel && (updated == null || updated != shown)) return "changed";
        decimal charge = ProratedInsurancePremium(policy, (updated?.Premium ?? 0) - old.Premium);
        string posting = _res.PostInsurancePremium(charge, policy.Id);
        if (posting != null) return posting;
        if (cancel)
        {
            policy.Cancelled = true;
            policy.VoidDay = BusinessDay;
            policy.AutoRenew = false;
        }
        else policy.Endorsements.Add(updated);
        _insuranceRevision++;
        return "bound";
    }

    private string RenewInsurance(InsurancePolicy policy)
    {
        int month = _calendar.MonthOf(BusinessDay);
        var site = InsuranceOfferSites().FirstOrDefault(s => s.Id == policy.Signed.Site.Id);
        var insurer = InsuranceOptions().FirstOrDefault(r => r.InsurerId == policy.Insurer);
        var product = insurer?.Products.FirstOrDefault(p => p.Id == policy.Signed.Product.Id);
        if (BusinessDay < policy.EndDay || policy.VoidDay != null || site == null || product == null) return "changed";
        var prior = policy.At(policy.EndDay - 1);
        var quote = CurrentInsuranceQuote(product, site, prior.Limit, prior.Deductible, month, BusinessDay, insurer)
            with { AutomaticDeclaration = true };
        return BindInsurance(quote, policy.Insurer, policy.AutoRenew);
    }

    private void AdvanceInsuranceRenewals()
    {
        var latest = _insurance.Policies.Values.GroupBy(p => (p.Signed.Site.Id, p.Signed.Product.Id))
            .Select(g => g.OrderByDescending(p => p.Signed.Day).ThenByDescending(p => p.Id,StringComparer.Ordinal).First()).ToArray();
        foreach (var policy in latest.Where(p => p.AutoRenew && p.VoidDay == null && p.EndDay <= BusinessDay))
        {
            var output = RenewInsurance(policy);
            if (policy.EndDay == BusinessDay || output == "bound")
                QueueStudioReport("insurance", "renewal", GameMonth, policy.Id + "/" + output, InsuranceName("desk"),
                    policy.Id + " · " + Loc.Tr("insurance.auto_renew") + " · " + InsuranceName(output), DeskTeal);
        }
    }

    private void AdvanceAutomaticInsuranceClaims()
    {
        if (_insurance.ManualClaims) return;
        int earliest = Math.Max(1, BusinessDay - InsuranceRiskData.Current.AutomaticClaimLookbackDays + 1);
        foreach (var incident in _insurance.Incidents.Values.Where(i => (i.RecordedDay ?? i.Facts.Day) >= earliest && !IsMitigationOnly(i)))
        foreach (string id in incident.Policies)
        {
            var product = _insurance.Policies[id].At(incident.Facts.Day).Product;
            if (product.Perils.Contains(incident.Facts.Peril) && incident.Facts.Lines.Any(l => product.LossKinds.Contains(l.Kind)))
                FileInsuranceClaim(incident.Facts.Id, id, false);
        }
    }
}

public partial class ResourceManager
{
    internal string PostInsurancePremium(decimal amount, string reference)
    {
        if (amount == 0) return null;
        if (!float.IsFinite(Money) || !OpeningAmount.TryRead(amount.ToString(CultureInfo.InvariantCulture), out var exact, true)) return "precision";
        var wallet = _wallet ?? OpeningAmount.FromFloat(Money);
        if (amount > 0 && wallet.CompareTo(exact) < 0) return "funds";
        if (!_wallet.HasValue) RestoreOpeningWallet(wallet);
        if (amount > 0)
            SpendOperatingMoney((float)amount, "insurance_premium", reference, "insurance.name.insurance_premium", exact);
        else
        {
            OpenMonthlyLedger();
            RecordCashChange(Money, "insurance_premium", reference, "insurance.name.insurance_premium", (float)-amount, exactDebit: exact);
            MonthlyExpense += (float)amount;
        }
        return null;
    }
}
