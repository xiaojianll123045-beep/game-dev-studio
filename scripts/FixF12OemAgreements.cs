using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record FixF12OemAgreement(string SystemId, int MajorVersion, string HardwareId, string BuyerId,
    double UnitFee, int StartMonth, int EndMonth)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string SupplierId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string MarketKey { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string CpuFamily { get; init; }
}

public sealed partial class OsProjectState
{
    [JsonInclude] public List<FixF12OemAgreement> OemAgreements { get; private set; } = new();

    private IEnumerable<FixF12OemAgreement> ActiveOemAgreements(string id, int major, string hardware, string buyer, int month) =>
        OemAgreements.Where(contract => contract.SystemId == id && contract.MajorVersion == major && contract.HardwareId == hardware &&
            contract.BuyerId == buyer && contract.StartMonth <= month && month < contract.EndMonth);

    internal FixF12OemAgreement FindOemAgreement(string id, int major, string hardware, string buyer, int month) =>
        ActiveOemAgreements(id, major, hardware, buyer, month).FirstOrDefault();

    internal FixF12OemAgreement FindOemAgreement(string id, int major, string hardware, string buyer, int month, string marketKey) =>
        ActiveOemAgreements(id, major, hardware, buyer, month).FirstOrDefault(contract => contract.MarketKey == null || contract.MarketKey == marketKey);

    internal FixF12OemAgreement SignOemAgreement(string id, int major, string hardware, string buyer, int month)
    {
        var signed = FindOemAgreement(id, major, hardware, buyer, month, null);
        if (signed != null) return signed;
        if (!CanDistribute(id, major, hardware, buyer, OsDistributionChannel.Oem)) return null;
        var product = FindProduct(id);
        var version = product.FindVersion(major);
        return SignQuotedOemAgreement(id, major, hardware, buyer, month, null, product.ChannelFee(version, OsDistributionChannel.Oem, buyer).Value,
            product.CompanyId);
    }

    internal bool CanSignOemAgreement(OsProduct product, OsVersion version, string buyer, int month) =>
        buyer != product.CompanyId && month >= version.ReleasedMonth &&
        month <= int.MaxValue - FixF12OsRules.Balance.OemAgreementMonths &&
        (version.ScheduledSupportEndMonth ?? int.MaxValue) >= month + FixF12OsRules.Balance.OemAgreementMonths;

    internal FixF12OemAgreement SignQuotedOemAgreement(string id, int major, string hardware, string buyer, int month,
        string marketKey, double unitFee, string supplier, string cpuFamily = null)
    {
        var signed = FindOemAgreement(id, major, hardware, buyer, month, marketKey);
        if (signed != null) return signed;
        var product = FindProduct(id);
        if (product?.FindVersion(major) is not { OnSale: true } version || !product.SupportsHardware(hardware, major) ||
            !ValidId(buyer) || !ValidId(supplier) || !double.IsFinite(unitFee) || unitFee < 0 ||
            !CanSignOemAgreement(product, version, buyer, month)) return null;
        signed = new(id, major, hardware, buyer, unitFee, month, month + FixF12OsRules.Balance.OemAgreementMonths)
        { MarketKey = marketKey, SupplierId = supplier, CpuFamily = cpuFamily };
        OemAgreements.Add(signed);
        return signed;
    }

    internal bool CanFulfillOemAgreement(string id, int major, string hardware, string buyer, int month) =>
        FindOemAgreement(id, major, hardware, buyer, month) != null && FindProduct(id)?.SupportsHardware(hardware, major) == true;
}

public partial class GameManager
{
    private static string OsOemMarketKey(PressureMarketKey market) => market == null ? null :
        $"{market.RegionId}/{market.DeviceForm}/{market.ProductClass}";

    private OsChannelQuote QuoteOsOemAgreement(string osId, int major, string hardwareId, string buyer, PressureMarketKey market,
        int month, IndustryHardwareBlueprint actualBoard)
    {
        var product = OsProjects.FindProduct(osId);
        var quote = QuoteOsChannel(product, major, hardwareId, buyer, OsDistributionChannel.Oem, market, month, actualBoard);
        return quote != null && (quote.Contract != null || quote.SpecialAccess || buyer == product.CompanyId ||
            OsProjects.CanSignOemAgreement(product, product.FindVersion(major), buyer, month)) ? quote : null;
    }

    internal FixF12OsActionQuote PreviewOsOemAgreement(string osId, int major, string hardwareId, string buyer,
        PressureMarketKey market, IndustryHardwareBlueprint actualBoard) =>
        QuoteOsOemAgreement(osId, major, hardwareId, buyer, market, GameMonth, actualBoard) is { } quote
            ? new(null, quote.UnitFee) : new("fix.f12.unavailable");

    internal bool SignOsOemAgreement(string osId, int major, string hardwareId, string buyer, PressureMarketKey market,
        IndustryHardwareBlueprint actualBoard)
    {
        var quote = QuoteOsOemAgreement(osId, major, hardwareId, buyer, market, GameMonth, actualBoard);
        if (quote == null) return false;
        var product = OsProjects.FindProduct(osId);
        return quote.Contract != null || quote.SpecialAccess || buyer == product.CompanyId ||
            OsProjects.SignQuotedOemAgreement(osId, major, OsHardwareTargetId(product, major, hardwareId), buyer, GameMonth,
                OsOemMarketKey(market), quote.UnitFee, quote.Supplier,
                OsTargetFromBlueprint(hardwareId, actualBoard ?? OsHardwareBlueprint(hardwareId))?.CpuFamily) != null;
    }

    private bool PayF12FactoryOsLicense(string buyer, double fee, string batch)
    {
        if (buyer == ProductResearchCompany) return _res.PostExactCorporateCash(-(decimal)fee, "engine_license", "industry.os.cash.oem");
        var studio = HardwareCompanyStudio(buyer) ?? RivalResearchStudios().GetValueOrDefault(buyer);
        if (studio == null || !studio.IsOperating || studio.Wallet.Available < (decimal)fee) return false;
        studio.PostCash(-fee, StudioCashKind.Royalty, batch, exact: -(decimal)fee);
        return true;
    }

    public FixF12OemAgreement ReadOsOemAgreement(string os, int major, string hardware, string buyer) =>
        OsProjects.FindProduct(os) is { } product
            ? OsProjects.FindOemAgreement(os, major, OsHardwareTargetId(product, major, hardware), buyer, GameMonth) : null;
}
