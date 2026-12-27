using System;
using System.Collections.Generic;
using System.Linq;

public sealed record FixF12CertificationPolicy(bool Open, double? Fee = null);
public sealed record FixF12DriverCertificate(string HardwareId, string DriverCompanyId, double DriverQuality,
    int Month, double Fee, double LabCost);

public sealed partial class OsVersion
{
    public FixF12CertificationPolicy CertificationPolicy { get; set; }
    public List<FixF12DriverCertificate> DriverCertificates { get; init; } = new();

    internal bool DriverIsCertified(OsDriver driver) => DriverCertificates.Any(certificate =>
        certificate.HardwareId == driver.HardwareId && certificate.DriverCompanyId == driver.CompanyId && certificate.DriverQuality == driver.Quality);
}

public partial class GameManager
{
    public FixF12OsActionQuote PreviewPlayerDriverCertificationPolicy(string os, int major, FixF12CertificationPolicy policy) =>
        new(CanStartPlayerProductResearch && OsProjects.FindProduct(os) is { } product && product.CompanyId == ProductResearchCompany &&
            product.FindVersion(major) is { SupportEndedMonth: null } && policy != null &&
            (policy.Fee == null || double.IsFinite(policy.Fee.Value) && policy.Fee.Value >= 0 && policy.Fee.Value <= FixF12OsRules.Balance.MaximumFee)
            ? null : "fix.f12.invalid_offer");

    public bool TrySetPlayerDriverCertificationPolicy(string os, int major, FixF12CertificationPolicy policy)
    {
        if (!PreviewPlayerDriverCertificationPolicy(os, major, policy).Available) return false;
        OsProjects.FindProduct(os).FindVersion(major).CertificationPolicy = policy;
        return true;
    }

    public FixF12OsActionQuote PreviewPlayerDriverCertification(string os, int major, string hardware) => CanStartPlayerProductResearch
        ? PreviewDriverCertification(ProductResearchCompany, os, major, hardware, PublishedDriverModels().FirstOrDefault(model => model.Id == hardware), RivalResearchStudios())
        : new("fix.f12.unavailable");

    public bool TryCertifyPlayerDriver(string os, int major, string hardware) => CanStartPlayerProductResearch &&
        TryCertifyDriver(ProductResearchCompany, os, major, hardware, PublishedDriverModels().FirstOrDefault(model => model.Id == hardware), RivalResearchStudios());

    private FixF12OsActionQuote PreviewDriverCertification(string maker, string os, int major, string hardware, DriverModel model,
        IReadOnlyDictionary<string, AIStudio> studios)
    {
        var product = OsProjects.FindProduct(os);
        var version = product?.FindVersion(major);
        if (model?.OwnerId != maker || version is not { SupportEndedMonth: null } || version.ReleasedMonth > GameMonth || !product.SupportsHardware(hardware, major) ||
            version.CertificationPolicy is { Open: false } || !OsDriverAuthorized(product, version, model, GameMonth) ||
            version.Drivers.Find(driver => driver.HardwareId == hardware && driver.CompanyId == maker) is not { } candidate ||
            version.DriverIsCertified(candidate)) return new("fix.f12.unavailable");
        var provider = studios.GetValueOrDefault(product.CompanyId);
        var applicant = studios.GetValueOrDefault(maker);
        if (product.CompanyId != ProductResearchCompany && provider?.IsOperating != true || maker != ProductResearchCompany && applicant?.IsOperating != true)
            return new("fix.f12.unavailable");
        double effort = DriverPersonYears(model.Form) * FixF12OsRules.Balance.DriverCertificationEffortShare;
        double wage = provider == null ? (double)PlayerResearchWage() : RivalRegionalStartingPay(provider);
        double labCost = effort * OsProjectRules.CostPerPersonYear(wage);
        double fee = maker == product.CompanyId ? 0 : version.CertificationPolicy?.Fee ?? labCost;
        if (!CanPayCertification(applicant, (decimal)fee) || !CanPayCertification(provider, (decimal)labCost, (decimal)fee))
            return new("fix.f12.funds", fee, effort, labCost);
        return new(null, fee, effort, labCost);
    }

    private bool CanPayCertification(AIStudio studio, decimal debit, decimal incomingFee = 0)
    {
        if (debit == 0) return true;
        if (studio == null)
        {
            var playerWallet = _res.ExactCash is { } cash && OpeningAmount.TryRead(cash, out var exact, signed: true)
                ? exact : OpeningAmount.FromFloat(_res.Money);
            return playerWallet.Plus(CertificationAmount(incomingFee)).CompareTo(CertificationAmount(debit)) >= 0;
        }
        var wallet = studio.Wallet;
        if (incomingFee != 0) wallet = wallet.Post((double)incomingFee, StudioCashRounding.Nearest, incomingFee);
        return wallet.Available - (decimal)studio.SeniorPayrollDue - RivalResearchDebtDue(studio) >= debit;
    }

    private static OpeningAmount CertificationAmount(decimal amount)
    {
        OpeningAmount.TryRead(amount.ToString(System.Globalization.CultureInfo.InvariantCulture), out var exact);
        return exact;
    }

#if DEBUG
    internal Func<bool> QaRejectCertificationLabPayment;
#endif

    private bool TryCertifyDriver(string maker, string os, int major, string hardware, DriverModel model, IReadOnlyDictionary<string, AIStudio> studios)
    {
        var quote = PreviewDriverCertification(maker, os, major, hardware, model, studios);
        if (!quote.Available) return false;
        var product = OsProjects.FindProduct(os);
        var version = product.FindVersion(major);
        string id = FormattableString.Invariant($"driver-cert/{os}/{major}/{hardware}");
        var applicant = studios.GetValueOrDefault(maker);
        var provider = studios.GetValueOrDefault(product.CompanyId);
        decimal fee = (decimal)quote.Fee;
        decimal labCost = (decimal)quote.ProviderCost;
        var undo = IndustryKernelMonthUndo.Begin(this);
        bool committed = false;
        try
        {
            if (!PayCertification(applicant, fee, id) || !ReceiveCertificationFee(product, provider, fee, id)) return false;
#if DEBUG
            if (SteamManager.QaIsolationActive && QaRejectCertificationLabPayment?.Invoke() == true) return false;
#endif
            if (!PayCertification(provider, labCost, id)) return false;
            var driver = version.Drivers.Find(entry => entry.HardwareId == hardware && entry.CompanyId == maker);
            version.DriverCertificates.Add(new(hardware, maker, driver.Quality, GameMonth, quote.Fee, quote.ProviderCost));
            committed = true;
            return true;
        }
        finally
        {
            try { if (!committed) undo.Restore(); }
            finally { undo.Release(); }
        }
    }

    private bool ReceiveCertificationFee(OsProduct product, AIStudio studio, decimal fee, string id)
    {
        if (fee == 0) return true;
        if (studio == null)
            return _res.PostExactCorporateCash(fee, "engine_license", "fix.f12.certification_cash", operatingIncome: true, detail: product.Name);
        ReceiveStudioRevenue(studio, (float)fee, StudioCashKind.Royalty, id, gross: (double)fee, exact: fee);
        return true;
    }

    private bool PayCertification(AIStudio studio, decimal amount, string id) => amount == 0 || (studio == null
        ? _res.PostExactCorporateCash(-amount, "research", "fix.f12.certification_cash", detail: id)
        : TrySpendRivalResearch(studio, amount, id));

    private void SettleRivalDriverCertifications()
    {
        var studios = RivalResearchStudios();
        var models = PublishedDriverModels().Where(model => model.OwnerId != ProductResearchCompany)
            .DistinctBy(model => model.Id).ToDictionary(model => model.Id, StringComparer.Ordinal);
        foreach (var product in OsProjects.Products)
        foreach (var version in product.Versions.Where(version => !version.SupportEndedMonth.HasValue))
        foreach (var driver in version.Drivers.Where(driver => driver.Source == OsDriverSource.HardwareMaker && driver.CompanyId != ProductResearchCompany))
            if (models.TryGetValue(driver.HardwareId, out var model) && !version.DriverIsCertified(driver))
                TryCertifyDriver(driver.CompanyId, product.Id, version.Major, driver.HardwareId, model, studios);
    }
}
