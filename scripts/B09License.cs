using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private PressureEffects B09LicenseEffects(PressureProduct product, string buyer, int month,
        PressureMarketKey market, string approvalId = null, SoftwareQuoteLookups lookups = null
#if DEBUG
        , SoftwareQuoteDiagnostics diagnostics = null
#endif
        )
    {
        PressureEffects offered;
        IEnumerable<PressureRestriction> rules;
#if DEBUG
        using (diagnostics?.Measure("SoftwareQuote.Setup.PressureRules") ?? default)
#endif
        {
            rules = lookups?.Rules(product, buyer);
            offered = Pressure.B09GetEffects(product, buyer, month, market, approvalId, orderedRules: rules);
        }
        if (product.OpenSource || offered.MandatoryAccess || !HasIndustryCampaign || Industry.F24LicenseAccounts == null) return offered;
        var accountMarket = market ?? offered.ContractRule?.Market;
        F24LicenseAccount signed;
#if DEBUG
        using (diagnostics?.Measure("SoftwareQuote.Setup.SignedLicenseAccounts") ?? default)
#endif
            signed = lookups != null ? lookups.SignedAccount(product, buyer, accountMarket, month) :
                Industry.F24LicenseAccounts.Where(account => account.Buyer == buyer &&
                    account.Product.OwnerId == product.OwnerId && account.Product.Kind == product.Kind && account.Product.ProductId == product.ProductId &&
                    account.Market == accountMarket && account.SignedMonth <= month)
                .OrderByDescending(account => account.SignedMonth).ThenByDescending(account => account.RuleId).FirstOrDefault();
        var rule = signed?.B09SignedRule ?? (offered.ContractRule?.EntryId == signed?.RuleId ? offered.ContractRule : null);
        if (rule == null || PressureState.B09TermMonths(rule.Measure) == 0) return offered;
        if ((long)month - signed.SignedMonth >= PressureState.B09TermMonths(rule.Measure))
            return offered.ContractRule?.EntryId != signed.RuleId ? offered : offered with { CanLicense = product.PublicInstructionSet };
#if DEBUG
        using var signedRulesTiming = diagnostics?.Measure("SoftwareQuote.Setup.PressureRules") ?? default;
#endif
        return Pressure.B09GetEffects(product, buyer, month, market, approvalId, rule with { EffectiveMonth = signed.SignedMonth }, rules);
    }
}
