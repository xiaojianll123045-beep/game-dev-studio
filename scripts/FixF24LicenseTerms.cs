using System;
using System.Collections.Generic;
using System.Linq;

public sealed record F24LicenseAccount(int RuleId, PressureProduct Product, string Buyer, PressureMarketKey Market,
    int SignedMonth, decimal ReferenceRevenue, decimal Upfront, decimal Guarantee, decimal MonthRoyalties, int InvoiceMonth, decimal Arrears = 0)
{
    public PressureRestriction B09SignedRule { get; init; }
}

public partial class IndustryCampaignData
{
    public List<F24LicenseAccount> F24LicenseAccounts { get; set; } = new();
}

public partial class GameManager
{
    private F24LicenseAccount F24Account(PressureEffects effects, PressureMarketKey market, int month, decimal reference)
    {
        var rule = effects.ContractRule;
        if (rule == null || !HasIndustryCampaign) return null;
        var account = Industry.F24LicenseAccounts.FirstOrDefault(a => a.RuleId == rule.EntryId && a.Product == rule.Product &&
            a.Buyer == rule.TargetId && a.Market == market);
        if (account != null) return account;
        int Rate(PressureLicenseTerms flag, int rate) => rule.Measure.Terms.HasFlag(flag) ? (rate > 0 ? rate : 20) : 0;
        return new(rule.EntryId, rule.Product, rule.TargetId, market, month, reference,
            decimal.Round(reference * Rate(PressureLicenseTerms.Upfront, rule.Measure.UpfrontRevenuePercent) / 100, 2),
            decimal.Round(reference * Rate(PressureLicenseTerms.MinimumGuarantee, rule.Measure.GuaranteeRevenuePercent) / 100, 2), 0, -1)
        {
            B09SignedRule = PressureState.B09TermMonths(rule.Measure) > 0 ? rule : null
        };
    }

    private static decimal F24ContractInvoice(F24LicenseAccount account, int month, decimal baseRoyalty)
    {
        if (account == null) return baseRoyalty;
        decimal prior = account.InvoiceMonth == month ? account.MonthRoyalties : 0;
        decimal firstPayment = account.InvoiceMonth < 0 ? account.Upfront : 0;
        return account.Arrears + firstPayment + Math.Max(account.Guarantee, prior + baseRoyalty) -
            (account.InvoiceMonth == month ? Math.Max(account.Guarantee, prior) : 0);
    }

    private void F24RecordLicenseInvoice(F24LicenseAccount account, int month, decimal baseRoyalty)
    {
        if (account == null) return;
        int index = Industry.F24LicenseAccounts.IndexOf(account);
        var updated = account with { InvoiceMonth = month, Arrears = 0,
            MonthRoyalties = baseRoyalty + (account.InvoiceMonth == month ? account.MonthRoyalties : 0) };
        if (index < 0) Industry.F24LicenseAccounts.Add(updated);
        else Industry.F24LicenseAccounts[index] = updated;
    }

    private void CloseF24LicenseGuarantees()
    {
        for (int i = 0; i < Industry.F24LicenseAccounts.Count; i++) {
            var account = Industry.F24LicenseAccounts[i];
            var rights = B09LicenseEffects(B06CurrentLicenseProduct(account.Product), account.Buyer, GameMonth, account.Market);
            bool newGuarantee = (account.Product.Kind != PressureProductKind.Language || B06LanguageContractActive(account)) &&
                account.Guarantee > 0 && account.InvoiceMonth < GameMonth && rights.CanLicense &&
                rights.ContractRule?.EntryId == account.RuleId;
            decimal due = account.Arrears + (newGuarantee ? account.Guarantee : 0);
            if (due <= 0) continue;
            decimal paid = F24AvailableCash(account.Buyer, due);
            if (account.Product.Kind == PressureProductKind.Language)
            {
                if (!F11Pay(account.Buyer, paid, account.Product.OwnerId, paid)) paid = 0;
                B06BookLanguageLicense(account.Product.OwnerId, account.Product.ProductId, account.Market, paid);
            }
            else if (!TransferF24LicenseFee(account.Buyer, account.Product.OwnerId, account.Market, paid)) paid = 0;
            Industry.F24LicenseAccounts[i] = account with { Arrears = due - paid,
                InvoiceMonth = newGuarantee ? GameMonth : account.InvoiceMonth, MonthRoyalties = newGuarantee ? 0 : account.MonthRoyalties };
        }
    }

    private bool TransferF24LicenseFee(string buyer, string seller, PressureMarketKey market, decimal amount, bool operatingRevenue = true)
    {
        if (amount == 0) return true;
        var studio = PressureStudio(seller);
        if (!PlayerPressureId(seller) && studio == null || !PayF24CorporateCost(buyer, amount, "cashbook.tx.engine_license")) return false;
        if (studio == null) _res.PostExactCorporateCash(amount, operatingRevenue ? "engine_license" : "corporate_recovery", "cashbook.tx.engine_license");
        else studio.PostCash((double)amount, StudioCashKind.Royalty, "license_terms", exact: amount);
        if (operatingRevenue) BookPressureRevenue(seller, market, (double)amount);
        return true;
    }

    internal bool AcceptF24EngineTerms(AIStudio buyer, int slot, int month, float regularFee)
    {
        if (!HasIndustryCampaign) return true;
        var market = CareerEngineMarket(buyer);
        if (slot < 0 || slot >= Engines.Count) return false;
        var product = new PressureProduct(PlayerTechCompany, PressureProductKind.Engine, slot.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Engines[slot].BizModel == EngineBizModel.OpenSource);
        var buyerId = CompetitorAI.IndustryStudioId(buyer);
        var rights = CareerEnginePressure(buyer, slot);
        if (!rights.CanLicense || !rights.MandatoryAccess && F24ExclusiveAlternative(product, buyerId, market, month, buyerId)) return false;
        double reference = buyer.Releases.TakeLast(4).Select(r => r.Sales * 20d).DefaultIfEmpty(Math.Max(1, buyer.EmployeeCount) * 24000d).Average() / 12;
        var account = F24Account(rights, market, month, (decimal)Math.Max(regularFee, reference));
        if (account == null) return true;
        decimal charge = F24ContractInvoice(account, month, (decimal)regularFee) - (decimal)regularFee;
        if (buyer.Wallet.Available < charge + (decimal)regularFee || !TransferF24LicenseFee(buyerId, product.OwnerId, market, charge)) return false;
        F24RecordLicenseInvoice(account, month, (decimal)regularFee);
        return true;
    }

    internal float F24EngineRoyalty(AIStudio buyer, int slot, float amount)
    {
        if (!HasIndustryCampaign || amount <= 0) return amount;
        var market = CareerEngineMarket(buyer);
        var rights = CareerEnginePressure(buyer, slot);
        var account = rights.CanLicense || rights.Contract == null || PressureState.B09TermMonths(rights.Contract) == 0
            ? F24Account(rights, market, GameMonth, (decimal)amount) : null;
        if (account?.InvoiceMonth is not >= 0) return amount;
        decimal charge = F24ContractInvoice(account with { Arrears = 0 }, GameMonth, (decimal)amount);
        decimal paid = F24AvailableCash(account.Buyer, charge);
        if (!TransferF24LicenseFee(account.Buyer, account.Product.OwnerId, market, paid)) paid = 0;
        F24RecordLicenseInvoice(account, GameMonth, (decimal)amount);
        int index = Industry.F24LicenseAccounts.FindIndex(a => a.RuleId == account.RuleId && a.Product == account.Product && a.Buyer == account.Buyer && a.Market == account.Market);
        Industry.F24LicenseAccounts[index] = Industry.F24LicenseAccounts[index] with { Arrears = account.Arrears + charge - paid };
        return 0;
    }

    private bool F24ExclusiveAlternative(PressureProduct selected, string buyer, PressureMarketKey market, int month, string cohort)
    {
        if (!HasIndustryCampaign || market == null || cohort == null) return false;
        uint bucket = 2166136261;
        foreach (char ch in cohort) bucket = unchecked((bucket ^ ch) * 16777619);
        return Industry.F24LicenseAccounts.Any(a => a.Buyer == buyer && a.Market == market &&
            (a.Product.OwnerId != selected.OwnerId || a.Product.Kind != selected.Kind || a.Product.ProductId != selected.ProductId) &&
            F24ExclusivityApplies(a, month, bucket % 100));
    }

    private bool F24ExclusivityApplies(F24LicenseAccount account, int month, uint bucket)
    {
        var rights = B09LicenseEffects(B06CurrentLicenseProduct(account.Product), account.Buyer, month, account.Market);
        var terms = rights.Contract;
        return (account.Product.Kind != PressureProductKind.Language || B06LanguageContractActive(account)) &&
            rights.CanLicense && rights.ContractRule?.EntryId == account.RuleId && terms.Terms.HasFlag(PressureLicenseTerms.Exclusive) &&
            !Pressure.HasBundleRemedy(account.Product.OwnerId, account.Market, month, account.Product.ProductId) &&
            month < account.SignedMonth + (terms.ExclusiveMonths > 0 ? terms.ExclusiveMonths : 12) &&
            bucket < (terms.ExclusiveCoveragePercent > 0 ? terms.ExclusiveCoveragePercent : 100);
    }
}
