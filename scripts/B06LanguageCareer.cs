using System;
using System.Linq;

public partial class GameManager
{
    internal double B06LanguageTraining(string company, string language, int month) =>
        language != null && TechAvailability.GetLanguageReadyMonth(company, language) is int ready && ready > month
            ? FixF11Balance.Current.TrainingEfficiency : 1;

    public B06LanguageResearchQuote B06PreviewPlayerLanguageResearch(LanguageResearchPlan plan)
    {
        if (!CanStartPlayerProductResearch || !B06LanguageQuality.B06ValidPlan(plan))
            return new(null, null, F11Unavailable);
        if (!IsHistoricalOpening && (plan.HistoricalLanguageId != null || FictionalLanguageNames.IsCatalogName(plan.Name) ||
            CareerLanguageNames().Contains(plan.Name.Trim(), StringComparer.OrdinalIgnoreCase)))
            return new(null, null, F11Unavailable);
        if (AcquisitionBusinessBlockReason(EmpireKind.Compiler) != null ||
            plan.InitialSystemId is { } system && (!TechAvailability.IsSystemAvailable(system) ||
                TechAvailability.GetSystemPublisher(system) != ProductResearchCompany))
            return new(null, null, F11Unavailable);
        if (!LanguageResearch.TryQuoteLanguage(plan, ProductResearchCompany, CalendarYearAt(GameMonth), GameMonth % 12 + 1,
            out var quality, out decimal work)) return new(null, null, F11Unavailable);
        return new(quality, LanguageResearchNumbers.Estimate(LanguageResearchNumbers.PersonMonths(work),
            1, PlayerResearchWage()), null);
    }

    public bool B06TryStartPlayerLanguageResearch(LanguageResearchPlan plan, out LanguageResearchProject project) =>
        TryStartPlayerLanguage(plan, out project);

    private bool B06PublishResearchedLanguage(string company, string id)
    {
        if (!IsHistoricalOpening && TechAvailabilityState.ValidId(id) &&
            TechHistoryCatalog.Current.FindLanguage(id.ToUpperInvariant()) != null) return false;
        if (!TechAvailability.PublishLanguage(company, id)) return false;
        B06RecordLanguageTitle(company, id, GameMonth);
        return true;
    }

    private void B06RecordLanguageTitle(string company, string id, int month)
    {
        if (!HasIndustryCampaign) return;
        string owner = company == ProductResearchCompany ? PlayerTechCompany : F11Studio(company) is { } studio ? TechParty(studio) : null;
        string techId = TechHistoryCatalog.Current.FindLanguage(id) == null ? id : WorldTechCatalog.LanguageTechnologyId(id);
        if (owner == null || WorldTechCatalog.PrerequisitesFor(techId) == null) return;
        WorldTechnology.Record(new(techId, owner, WorldTechEvidenceKind.Actual, "language_research", month, "language-research/" + id));
    }

    private void B06RestoreLanguageTitles()
    {
        if (!HasIndustryCampaign) return;
        // Older saves may have portfolio-only custom language provenance. Preserve it without manufacturing
        // a dated research receipt. Named first releases and opening ecosystem languages already persist world evidence.
        foreach (var project in LanguageResearch.Supplement.PublishedLanguages)
        {
            string id = project.LanguageId;
            if (project.OpeningEcosystem || project.Plan?.HistoricalLanguageId != null || WorldTechnology.FirstEvidence(id) != null ||
                TechAvailability.GetLanguagePublisher(id) != project.CompanyId || WorldTechCatalog.PrerequisitesFor(id) == null) continue;
            string owner = project.CompanyId == ProductResearchCompany ? PlayerTechCompany : F11Studio(project.CompanyId) is { } studio ? TechParty(studio) : null;
            if (owner != null) WorldTechnology.Record(new(id, owner, WorldTechEvidenceKind.Legacy, "legacy_language_portfolio", null,
                "language-research/legacy/" + id));
        }
    }

    private PressureProduct B06LanguagePressureProduct(string language, string seller) =>
        new(seller, PressureProductKind.Language, language, F11LanguageLicense(language, seller) == FixF11License.Open);

    private PressureMarketKey B06LanguageMarket(string buyer) => new(StudioOfficeRegion(PressureStudio(buyer)) ?? HomeRegion,
        MarketDeviceForm.Computer.ToString(), "language");

    private bool B06CommercialLanguageAllowed(string buyer, string language, string seller)
    {
        var product = B06LanguagePressureProduct(language, seller);
        var market = B06LanguageMarket(buyer);
        string customer = PressureRecipient(buyer, PressureProductKind.Language);
        var rights = Pressure.GetEffects(product, customer, GameMonth, market);
        return rights.CanLicense && (rights.ApprovalMonth is not int approval || approval <= GameMonth) &&
            (rights.MandatoryAccess || !F24ExclusiveAlternative(product, customer, market, GameMonth, language));
    }

    private (decimal Invoice, decimal Royalty, F24LicenseAccount Account, int? EndMonth) B06LanguageInvoice(
        string buyer, string language, string seller, decimal price)
    {
        if (price <= 0) return default;
        var market = B06LanguageMarket(buyer);
        var rights = Pressure.GetEffects(B06LanguagePressureProduct(language, seller),
            PressureRecipient(buyer, PressureProductKind.Language), GameMonth, market);
        decimal royalty = decimal.Round(price * (1 + rights.ExtraRoyaltyPoints / 100m), 2);
        var account = F24Account(rights, market, GameMonth, royalty);
        if (account is { InvoiceMonth: < 0 })
            account = account with { Guarantee = decimal.Round(account.Guarantee / FixF11Balance.Current.LicenseMonths, 2) };
        int? end = rights.Terms.HasFlag(PressureLicenseTerms.LimitedTerm) && rights.ContractRule is { } rule
            ? PressureState.B06TermEnd(rule) : null;
        return (F24ContractInvoice(account, GameMonth, royalty), royalty, account, end);
    }

    private void B06BookLanguageLicense(string seller, string language, PressureMarketKey market, decimal amount)
    {
        if (!HasIndustryCampaign || amount <= 0) return;
        BookPressureRevenue(seller, market, (double)amount);
        var studio = F11Studio(seller);
        if (seller == ProductResearchCompany || studio != null)
            RecordF22ProductReceipt(studio == null ? 0 : CompetitorCompanyId(studio.Name), language, (double)amount, license: true);
    }

    private bool B06LanguageContractActive(F24LicenseAccount account) =>
        TechAvailability.GetLanguagePublisher(account.Product.ProductId) == account.Product.OwnerId &&
        F11LanguageLicense(account.Product.ProductId, account.Product.OwnerId) == FixF11License.Paid;

    private PressureProduct B06CurrentLicenseProduct(PressureProduct product) => product.Kind == PressureProductKind.Language
        ? B06LanguagePressureProduct(product.ProductId, product.OwnerId) : product;
}

public sealed partial class PressureState
{
    internal static int B06TermEnd(PressureRestriction rule) =>
        rule.EffectiveMonth + (rule.Measure.TermMonths > 0 ? rule.Measure.TermMonths : Window);
}

public sealed partial class WorldTechState
{
    internal bool B06HasLanguagePublication(string language, string publisher, int month) =>
        (technologies.TryGetValue(language, out var tech) ||
            technologies.TryGetValue(WorldTechCatalog.LanguageTechnologyId(language), out tech)) &&
            tech.CompanyEvidence(publisher).Any(row => row.Month <= month &&
            WorldTechOpenSource.IsPublication(row) && !IsPublicationWithdrawn(row));
}
