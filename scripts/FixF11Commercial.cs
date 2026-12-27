using System;
using System.Collections.Generic;
using System.Linq;

public enum FixF11License { Paid, Open, Proprietary }
public enum FixF11Promotion { Documentation, Conference, Education }
public enum FixF11VersionChange { Compatible, Breaking, LongTermSupport }
public sealed record FixF11Quote(decimal Cost, string ReasonKey = null, int ReadyMonth = 0, decimal SupplierRevenue = 0,
    int Major = 1, int Minor = 0)
{
    public bool Allowed => ReasonKey == null;
    public string DisabledReason => Allowed ? null : Loc.Tr(ReasonKey);
}

internal sealed record FixF11LicenseReceipt(string Buyer, string Language, string Seller, decimal Fee, int Expires);
internal sealed record FixF11PromotionRecord(string Language, FixF11Promotion Kind, int Month);
internal sealed record FixF11Release(int Major = 1, int Minor = 0, int? SupportUntil = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? UpdatedMonth { get; init; }
}
internal sealed record FixF11LanguageBusiness(string Language, FixF11License License = FixF11License.Paid,
    bool Services = false, bool Standard = false, FixF11Release[] Versions = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LanguageBusinessOperation Operation { get; init; }
}
internal sealed record FixF11Binding(string Language, string EngineVersion, string Target, string Company, int CompletedMonth, int Major = 1);
internal sealed record FixF11Certification(string Language, string Company, int Major);
internal sealed class FixF11Career
{
    public List<FixF11LanguageBusiness> Businesses { get; set; } = new();
    public List<FixF11LicenseReceipt> Licenses { get; set; } = new();
    public List<FixF11PromotionRecord> Promotions { get; set; } = new();
    public List<FixF11Binding> Bindings { get; set; } = new();
    public List<FixF11Migration> Migrations { get; set; } = new();
    public List<FixF11Support> Support { get; set; } = new();
    public List<FixF11Certification> Certifications { get; set; } = new();
    public FixF11LanguageBusiness Business(string language) =>
        Businesses.Find(row => string.Equals(row.Language, language, StringComparison.OrdinalIgnoreCase)) ?? new(language);
    public void Update(FixF11LanguageBusiness business)
    {
        int index = Businesses.FindIndex(row => string.Equals(row.Language, business.Language, StringComparison.OrdinalIgnoreCase));
        if (index < 0) Businesses.Add(business);
        else Businesses[index] = business;
    }
}

public sealed partial class TechAvailabilityState
{
    internal FixF11Career LanguageCommerce { get; private set; } = new();

    internal bool HasLanguageTraining(string companyId, int month) =>
        _languageReadyMonths.TryGetValue(companyId, out var languages) && languages.Values.Any(ready => ready > month);

    internal IEnumerable<string> TrainedLanguageCompanies(string language) => _languageReadyMonths
        .Where(row => row.Value.TryGetValue(language, out int month) && month <= Month).Select(row => row.Key);
}

public partial class GameManager
{
    private const string F11Unavailable = "fix.f11.unavailable";
    private const string F11Funds = "fix.f11.funds";
    private FixF11Career F11Commerce => TechAvailability.LanguageCommerce;

    private static readonly object WizardLanguageStudios = new();

    private AIStudio F11Studio(string id) => _planningStudios != null && id != null
        ? _planningStudios.GetValueOrDefault(id)
        : id != null && _competitor != null && GameWizardPreview is { } preview
            ? preview.Get(WizardLanguageStudios, ReadLanguageStudios).GetValueOrDefault(id)
            : _competitor?.Studios.Find(studio => CompetitorAI.IndustryStudioId(studio) == id);

    private Dictionary<string, AIStudio> ReadLanguageStudios()
    {
        var studios = new Dictionary<string, AIStudio>(StringComparer.Ordinal);
        foreach (var studio in _competitor.Studios) studios.TryAdd(CompetitorAI.IndustryStudioId(studio), studio);
        return studios;
    }

    private FixF11License F11LanguageLicense(string language, string seller)
    {
        var canonical = TechAvailability.AvailableLanguageIds.FirstOrDefault(id => string.Equals(language, id, StringComparison.OrdinalIgnoreCase)) ?? language;
        language = canonical;
        var license = F11Commerce.Business(language).License;
        if (license == FixF11License.Open || seller == null || !HasIndustryCampaign ||
            LanguageResearch.Supplement.FindPublishedLanguage(language) == null) return license;
        string publisher = seller == ProductResearchCompany ? PlayerTechCompany :
            F11Studio(seller) is { } studio ? TechParty(studio) : null;
        return publisher != null &&
            WorldTechnology.B06HasLanguagePublication(language, publisher, GameMonth) ? FixF11License.Open : license;
    }

    private bool F11LanguageAllowed(string buyer, string language)
    {
        string seller = TechAvailability.GetLanguagePublisher(language);
        if (seller == null || ControlledResearchPublisher(buyer, seller)) return true;
        language = TechAvailability.AvailableLanguageIds.First(id => string.Equals(language, id, StringComparison.OrdinalIgnoreCase));
        return F11LanguageLicense(language, seller) switch
        {
            FixF11License.Open => true,
            FixF11License.Proprietary => false,
            _ => B06CommercialLanguageAllowed(buyer, language, seller)
        };
    }

    private TalentApplicant[] F11ServiceStaff(AIStudio studio) => F19SignedRivalRoster(studio)
        .Where(p => (p.Domain is TalentMarketDomain.Software or TalentMarketDomain.Languages) && F19Work(p).Course == null).ToArray();

    private decimal F11Payroll(string company) => company == ProductResearchCompany
        ? SoftwareLeadRoster().Where(person => !person.IsFounder).Sum(person => Math.Max(0m, (decimal)person.Salary))
        : F11Studio(company) is { } studio
            ? F11ServiceStaff(studio).Sum(person => (decimal)person.Salary) : 0;

    private bool F11CanPay(string company, decimal amount) => company == ProductResearchCompany
        ? _res.AvailableForBank(amount) >= amount
        : F11Studio(company) is { IsOperating: true } studio && !CourtFrozen(studio.Name) && TechFreeCapital(studio) >= amount;

    private bool F11Pay(string buyer, decimal amount, string seller = null, decimal supplierRevenue = 0)
    {
        AIStudio supplier = seller == null || seller == ProductResearchCompany ? null : F11Studio(seller);
        if (amount < 0 || supplierRevenue < 0 || supplierRevenue > amount || !F11CanPay(buyer, amount)) return false;
        if (supplierRevenue > 0 && seller != ProductResearchCompany &&
            (supplier is not { IsOperating: true } || CourtFrozen(supplier.Name))) return false;
        bool settled = buyer == ProductResearchCompany
            ? _res.PostExactCorporateCash(-amount, "software", "industry.tech.toolchain")
            : TrySpendRivalResearch(F11Studio(buyer), amount, "language");
        if (!settled || supplierRevenue <= 0) return settled;
        if (seller == ProductResearchCompany)
            _res.PostExactCorporateCash(supplierRevenue, "software", "industry.tech.toolchain", operatingIncome: true);
        else
        {
            supplier.OpenOperatingBooks(StudioPostingMonth);
            supplier.PostCash((double)supplierRevenue, StudioCashKind.Royalty, "language/" + buyer, exact: supplierRevenue);
        }
        return true;
    }

    internal bool F11LanguageEntitled(string company, string language) =>
        TechAvailability.IsLanguageDeployedBy(company, language) && F11ExistingProjectEntitled(company, language);

    internal bool F11ExistingProjectEntitled(string company, string language)
    {
        string publisher = TechAvailability.GetLanguagePublisher(language);
        if (publisher != null && (F11LanguageLicense(language, publisher) == FixF11License.Proprietary ||
            publisher != ProductResearchCompany && F11Studio(publisher) is not { IsOperating: true }) &&
            TechAvailability.IsLanguageDeployedBy(company, language) &&
            F11Commerce.Licenses.Exists(row => EcoTechEstate.ValidLicense(row, company, language, publisher, GameMonth))) return true;
        if (!F11LanguageAllowed(company, language)) return false;
        if (ControlledResearchPublisher(company, TechAvailability.GetLanguagePublisher(language))) return true;
        if (F11LanguageLicense(language, TechAvailability.GetLanguagePublisher(language)) != FixF11License.Paid) return true;
        var receipt = F11Commerce.Licenses.Find(row => row.Buyer == company &&
            string.Equals(row.Language, language, StringComparison.OrdinalIgnoreCase));
        return receipt == null || receipt.Seller == TechAvailability.GetLanguagePublisher(language) && receipt.Expires > GameMonth;
    }

    public FixF11Quote PreviewPlayerLanguageDeployment(string id) => F11PreviewDeployment(ProductResearchCompany, id);
    public bool TryDeployPlayerLanguage(string id) => CanStartPlayerProductResearch && F11Deploy(ProductResearchCompany, id);

    internal FixF11Quote F11PreviewDeployment(string buyer, string id)
    {
        var blocked = new FixF11Quote(0, F11Unavailable);
        if (!TechAvailability.IsLanguageAvailable(id) || string.Equals(id, "ASM", StringComparison.OrdinalIgnoreCase)) return blocked;
        id = TechAvailability.AvailableLanguageIds.First(language => string.Equals(language, id, StringComparison.OrdinalIgnoreCase));
        if (!F11LanguageAllowed(buyer, id)) return blocked;
        int? ready = TechAvailability.GetLanguageReadyMonth(buyer, id);
        if (ready != null && (ready > TechAvailability.Month || F11LanguageEntitled(buyer, id))) return blocked;
        string seller = TechAvailability.GetLanguagePublisher(id);
        bool commercial = seller != null && !ControlledResearchPublisher(buyer, seller) && F11LanguageLicense(id, seller) == FixF11License.Paid;
        if (HasIndustryCampaign && LanguageResearch.Supplement.FindPublishedLanguage(id) != null)
        {
            int buyerId = buyer == ProductResearchCompany ? 0 : F11Studio(buyer) is { } studio ? CompetitorCompanyId(studio.Name) : -1;
            if (!CanFinanceCompany(buyerId, out _) || GetCompanyFinance(buyerId).Frozen) return blocked;
            if (commercial)
            {
                int sellerId = seller == ProductResearchCompany ? 0 : F11Studio(seller) is { } vendor ? CompetitorCompanyId(vendor.Name) : -1;
                if (!CanFinanceCompany(sellerId, out _) || GetCompanyFinance(sellerId).Frozen) return blocked;
            }
        }
        decimal payroll = F11Payroll(buyer);
        var rules = FixF11Balance.Current;
        if (commercial && seller != ProductResearchCompany && F11Studio(seller) == null) return blocked;
        decimal price = commercial ? decimal.Round(Math.Max(rules.LicenseMinimum, payroll * rules.LicensePayrollMonths)) : 0;
        var license = B06LanguageInvoice(buyer, id, seller, price);
        decimal ease = LanguageBusinessEase(id, seller);
        int readyMonth = ready ?? TechAvailability.Month + (int)Math.Ceiling(Math.Clamp(3m - ease / 50m, 1m, 3m));
        if (license.EndMonth <= Math.Max(readyMonth, GameMonth)) return blocked;
        decimal amount = ready.HasValue ? license.Invoice : license.Invoice + payroll / 2m;
        return new(amount, F11CanPay(buyer, amount) ? null : F11Funds, readyMonth, license.Invoice);
    }

    internal bool F11Deploy(string buyer, string id)
    {
        var quote = F11PreviewDeployment(buyer, id);
        if (!quote.Allowed) return false;
        id = TechAvailability.AvailableLanguageIds.First(language => string.Equals(language, id, StringComparison.OrdinalIgnoreCase));
        string seller = TechAvailability.GetLanguagePublisher(id);
        var rules = FixF11Balance.Current;
        bool commercial = seller != null && !ControlledResearchPublisher(buyer, seller) && F11LanguageLicense(id, seller) == FixF11License.Paid;
        var license = B06LanguageInvoice(buyer, id, seller, commercial
            ? decimal.Round(Math.Max(rules.LicenseMinimum, F11Payroll(buyer) * rules.LicensePayrollMonths)) : 0);
        bool Pay(decimal amount) => F11Pay(buyer, amount, seller, quote.SupplierRevenue);
        decimal ease = LanguageBusinessEase(id, seller);
        bool renewed = TechAvailability.GetLanguageReadyMonth(buyer, id).HasValue;
        bool paid = renewed ? Pay(quote.Cost) : TechAvailability.DeployLanguage(buyer, id,
            new(ease, F11Payroll(buyer), quote.SupplierRevenue), Pay);
        if (!paid) return false;
        if (!renewed && F11Latest(id).Major > 1)
            F11Commerce.Migrations.Add(new(buyer, id, F11Latest(id).Major, quote.ReadyMonth));
        if (commercial)
        {
            F11Commerce.Licenses.RemoveAll(row => row.Buyer == buyer && string.Equals(row.Language, id, StringComparison.OrdinalIgnoreCase));
            F11Commerce.Licenses.Add(new(buyer, id, seller, quote.SupplierRevenue,
                Math.Min(license.EndMonth ?? int.MaxValue, Math.Max(quote.ReadyMonth, GameMonth) + rules.LicenseMonths)));
            F24RecordLicenseInvoice(license.Account, GameMonth, license.Royalty);
            B06BookLanguageLicense(seller, id, B06LanguageMarket(buyer), quote.SupplierRevenue);
        }
        return true;
    }

    public FixF11Quote PreviewPlayerLanguageLicense(string language, FixF11License license) =>
        F11PreviewLicense(ProductResearchCompany, language, license);

    internal FixF11Quote F11PreviewLicense(string company, string language, FixF11License license)
    {
        var current = F11Commerce.Business(language);
        if (TechAvailability.GetLanguagePublisher(language) != company || !Enum.IsDefined(license) ||
            current.License == license || F11LanguageLicense(language, company) == FixF11License.Open ||
            license == FixF11License.Open && LanguageBusinessExclusiveActive(language, company) ||
            license == FixF11License.Proprietary && current.Operation?.Options.OpenSourceCompiler == true)
            return new(0, F11Unavailable);
        return new(0);
    }

    public bool TrySetPlayerLanguageLicense(string language, FixF11License license)
    {
        if (!CanStartPlayerProductResearch || !PreviewPlayerLanguageLicense(language, license).Allowed) return false;
        F11Commerce.Update(F11Commerce.Business(language) with { License = license });
        return true;
    }
}
