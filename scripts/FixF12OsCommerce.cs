using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record FixF12OsOffer(bool FirstParty, double? OemFee, double? RetailFee, double? UpgradeFee,
    double? EnterpriseSeatFee, bool OpenSource = false)
{
    internal static FixF12OsOffer FromLicense(OsLicenseTerms license) => license.Policy switch
    {
        OsLicensePolicy.FirstPartyPreinstall => new(true, null, null, null, null),
        OsLicensePolicy.OemLicense => new(false, license.UnitFee, null, null, null),
        OsLicensePolicy.Retail => new(false, null, license.UnitFee, null, license.UnitFee),
        OsLicensePolicy.OpenSource => new(false, null, null, null, null, true),
        _ => new(false, null, null, null, null)
    };
}

internal sealed record FixF12RivalOsPrices(double? ConsoleOemFee, double? PhoneOemFee, double? ComputerOemFee,
    double? ComputerRetailFee, double? ComputerUpgradeFee, double? ComputerEnterpriseFee)
{
    private static readonly Lazy<FixF12RivalOsPrices> Configured = new(Read);

    private static FixF12RivalOsPrices Read()
    {
        using var document = JsonDocument.Parse(FixF12OsRules.ReadConfig());
        return document.RootElement.TryGetProperty("RivalLaunchPrices", out var prices) && prices.ValueKind == JsonValueKind.Object
            ? prices.Deserialize<FixF12RivalOsPrices>() : new(null, null, null, null, null, null);
    }

    internal static OsLicenseTerms LaunchLicense(OsLicensePolicy policy, OsHardwareKind kind)
    {
        var balance = FixF12OsRules.Balance;
        var prices = Configured.Value;
        return policy switch
        {
            OsLicensePolicy.OemLicense => new(policy, (kind switch
            {
                OsHardwareKind.Console or OsHardwareKind.Handheld => prices.ConsoleOemFee,
                OsHardwareKind.Phone => prices.PhoneOemFee,
                OsHardwareKind.HomeComputer or OsHardwareKind.ServerWorkstation => prices.ComputerOemFee,
                _ => null
            }) ?? balance.LaunchOemFee),
            OsLicensePolicy.Retail => new(policy, prices.ComputerRetailFee ?? balance.LaunchRetailFee),
            _ => new(policy)
        };
    }

    internal static FixF12OsOffer LaunchOffer(OsLicenseTerms license, OsHardwareKind kind)
    {
        var offer = FixF12OsOffer.FromLicense(license);
        if (license.Policy != OsLicensePolicy.OemLicense) return offer;
        offer = offer with { FirstParty = true };
        if (kind is not (OsHardwareKind.HomeComputer or OsHardwareKind.ServerWorkstation)) return offer;

        var balance = FixF12OsRules.Balance;
        var prices = Configured.Value;
        double retail = prices.ComputerRetailFee ?? balance.LaunchRetailFee;
        return offer with
        {
            RetailFee = retail,
            UpgradeFee = prices.ComputerUpgradeFee ?? retail * balance.UpgradeDiscount,
            EnterpriseSeatFee = prices.ComputerEnterpriseFee ?? balance.LaunchEnterpriseFee
        };
    }
}

public sealed record FixF12OsActionQuote(string ReasonKey, double Fee = 0, double PersonYears = 0, double ProviderCost = 0)
{
    public bool Available => ReasonKey == null;
    public string DisabledReason => Available ? "" : Loc.Tr(ReasonKey);
}

public sealed partial class OsVersion
{
    public bool? AcceptsNewLicenses { get; set; }
    public FixF12OsOffer CommercialOffer { get; set; }
    internal bool OnSale => !SupportEndedMonth.HasValue && (AcceptsNewLicenses ?? true);
}

public sealed partial class OsProduct
{
    internal FixF12OsOffer OfferFor(OsVersion version)
    {
        if (version.CommercialOffer is { } offer) return offer;
        if (License.Policy == OsLicensePolicy.OemLicense && CompanyId != TechAvailabilityState.PlayerCompanyId &&
            Versions.FirstOrDefault()?.Hardware.FirstOrDefault() is { } target)
            return FixF12RivalOsPrices.LaunchOffer(License, target.Kind);
        return FixF12OsOffer.FromLicense(License);
    }

    internal double? ChannelFee(OsVersion version, OsDistributionChannel channel, string distributor)
    {
        var offer = OfferFor(version);
        return channel switch
        {
            OsDistributionChannel.FirstPartyPreinstall when offer.FirstParty && distributor == CompanyId => 0,
            OsDistributionChannel.Oem when offer.OemFee.HasValue => distributor == CompanyId ? 0 : offer.OemFee,
            OsDistributionChannel.Retail when distributor == CompanyId => offer.RetailFee,
            OsDistributionChannel.OpenSource when offer.OpenSource => 0,
            OsDistributionChannel.Enterprise when distributor == CompanyId && !version.SupportEndedMonth.HasValue => offer.EnterpriseSeatFee,
            _ => null
        };
    }
}

public sealed partial class OsProjectState
{
    public bool SetCommercialOffer(string owner, string id, int major, FixF12OsOffer offer, bool? onSale)
    {
        if (!ValidCommercialOffer(owner, id, major, offer)) return false;
        var version = FindProduct(id).FindVersion(major);
        version.CommercialOffer = offer;
        version.AcceptsNewLicenses = onSale;
        return true;
    }

    internal bool ValidCommercialOffer(string owner, string id, int major, FixF12OsOffer offer) =>
        FindProduct(id) is { } product && product.CompanyId == owner && product.FindVersion(major) != null && offer != null &&
        (offer.OpenSource || !Network.TryGetValue(id, out var network) || !network.Policy.OpenSource) &&
        (!offer.OpenSource || !offer.OemFee.HasValue && !offer.RetailFee.HasValue && !offer.EnterpriseSeatFee.HasValue) &&
        (!offer.UpgradeFee.HasValue || offer.RetailFee.HasValue) &&
        new[] { offer.OemFee, offer.RetailFee, offer.UpgradeFee, offer.EnterpriseSeatFee }.All(fee =>
            !fee.HasValue || double.IsFinite(fee.Value) && fee.Value >= 0 && fee.Value <= FixF12OsRules.Balance.MaximumFee);
}

public partial class GameManager
{
    public FixF12OsActionQuote PreviewPlayerOsLaunch(OsProjectProposal proposal, out OsDevelopmentProject projection)
    {
        if (!TryQuotePlayerSystem(proposal, out projection)) return new("fix.f12.unavailable");
        return new(null, projection.EstimatedCost, projection.RequiredPersonYears);
    }

    public OsQuality PreviewOsDeviceQuality(OsDevelopmentProject projection, string hardwareId)
    {
        var target = projection?.Targets.FirstOrDefault(hardware => hardware.Id == hardwareId);
        if (target == null) return null;
        return projection.Design == null
            ? FixF12OsRules.DeviceQuality(projection.Quality, projection.Architecture, projection.GraphicalInterface, target)
            : OsProjectRules.DesignDeviceQuality(projection.Design, projection.Quality, target);
    }

    private OsMaintenanceTerms PlayerOsMaintenanceTerms(OsProduct product, OsVersion version, double monthlyPersonYears) =>
        (version.Maintenance ?? OsProjectState.DefaultPlayerMaintenance(PlayerOsFirstReleaseEffort(product),
            OsProjectRules.CostPerPersonYear((double)PlayerResearchWage()))) with { MonthlyPersonYears = monthlyPersonYears };

    public FixF12OsActionQuote PreviewPlayerOsMaintenance(string id, int major, double monthlyPersonYears)
    {
        var product = OsProjects.FindProduct(id);
        if (!CanStartPlayerProductResearch || product?.CompanyId != ProductResearchCompany ||
            product.FindVersion(major) is not { SupportEndedMonth: null } version) return new("fix.f12.unavailable");
        var terms = PlayerOsMaintenanceTerms(product, version, monthlyPersonYears);
        var release = OsProjects.ReleaseProject(product);
        double minimum = release == null ? FixF12OsRules.Balance.MinimumMaintenanceYears :
            OsProjectState.DefaultPlayerMaintenance(release.RequiredPersonYears, release.CostPerPersonYear).MonthlyPersonYears;
        return terms.Valid && monthlyPersonYears >= minimum
            ? new(null, monthlyPersonYears * terms.CostPerPersonYear, monthlyPersonYears) : new("fix.f12.invalid_offer");
    }

    public bool TrySetPlayerOsMaintenance(string id, int major, double monthlyPersonYears)
    {
        if (!PreviewPlayerOsMaintenance(id, major, monthlyPersonYears).Available) return false;
        var product = OsProjects.FindProduct(id);
        return OsProjects.ConfigureMaintenance(ProductResearchCompany, id, major,
            PlayerOsMaintenanceTerms(product, product.FindVersion(major), monthlyPersonYears));
    }

    public FixF12OsActionQuote PreviewPlayerOsOffer(string id, int major, FixF12OsOffer offer, bool? onSale) =>
        new(CanStartPlayerProductResearch && OsProjects.ValidCommercialOffer(ProductResearchCompany, id, major, offer)
            ? null : "fix.f12.invalid_offer");

    public bool TrySetPlayerOsOffer(string id, int major, FixF12OsOffer offer, bool? onSale) =>
        PreviewPlayerOsOffer(id, major, offer, onSale).Available &&
        OsProjects.SetCommercialOffer(ProductResearchCompany, id, major, offer, onSale);

    public FixF12OsOffer ReadOsOffer(string id, int major) =>
        OsProjects.FindProduct(id) is { } product && product.FindVersion(major) is { } version ? product.OfferFor(version) : null;

    public FixF12OsActionQuote PreviewPlayerOsSupportEnd(string id, int major, int? dueMonth) =>
        new(CanStartPlayerProductResearch && OsProjects.CanScheduleSupportEnd(ProductResearchCompany, id, major, GameMonth, dueMonth)
            ? null : "fix.f12.unavailable");
}
