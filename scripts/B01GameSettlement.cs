using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const string B01HardwareRoyaltyPrefix = "industry.game.hardware/";

    internal (string Owner, double Rate, int? ContractSigned) B01GameRetailChannel(string region, string publisher)
    {
        if (!HasIndustryCampaign || OpeningRegionalRules.Regions.FirstOrDefault(r => r.Id == region) is not { } market)
            return default;

        var deal = publisher == PlayerGamePayee ? SelectedRegionalPublisher(market) : null;
        var dealer = RivalStudio(deal?.Name ?? DistributionOpponent(market, "PC").Name);
        if (dealer == null || dealer.Name == publisher) return default;
        return (dealer.Name, deal?.Fee ?? GameTradeRules.Settings.RetailRate, deal == null ? null : deal.B01SignedMonth ?? -1);
    }

    private bool B01SameRegionalContract(F05BuildCertificate certificate, F05ReleaseRoute route, GameTradeLine line)
    {
        if (line.Route != GameTradeRoute.Retail || line.Region != route.Region || line.ImportSource != null ||
            line.B01RegionalContractSigned == null || line.ChannelRate != route.Fee ||
            line.ChannelOwner == null || RivalTechCompany(line.ChannelOwner) != route.Publisher) return false;

        if (route.B01RegionalContractSigned is int signed) return line.B01RegionalContractSigned == signed;

        // Old certificates lack a source. Preserve an independently priced platform-publisher license.
        return !Industry.F05PublisherLicenses.Any(license => license.Model == certificate.Model && license.Region == route.Region &&
            license.Company == route.Publisher && license.Fee == route.Fee);
    }

    internal (string Id, int Major, string Owner, double Rate) B01GameSystemTerms(Platform form, string id, int major, int month)
    {
        if (!HasIndustryCampaign || form is not (Platform.PC or Platform.Mobile) || id == null ||
            OsProjects.FindProduct(id) is not { } system || system.FindVersion(major) is not { } version || version.ReleasedMonth > month)
            return default;

        string owner = system.CompanyId == ProductResearchCompany ? PlayerGamePayee :
            (HardwareCompanyStudio(system.CompanyId) ?? RivalResearchStudios().GetValueOrDefault(system.CompanyId))?.Name;
        double rate = Math.Min(GameTradeRules.Settings.Media[IndustryMedium.Digital].PlatformRate, GameTradeRules.Settings.MaxPlatformRate);
        return (id, major, owner, rate);
    }

    internal bool B01SameGameGroup(string payee, string publisher)
    {
        if (payee == publisher) return true;
        if (!HasIndustryCampaign) return false;

        string B01Controller(string company)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (seen.Add(company))
            {
                if (company == PlayerGamePayee || company == RivalPlayer ||
                    GameTradeStudio(company) is { } studio && ControlsCorporateStudio(studio)) return PlayerGamePayee;
                if (FindRivalFirm(company)?.Parent is not { Length: > 0 } parent) return company;
                company = parent;
            }
            return null;
        }

        return B01Controller(payee) is { } controller && controller == B01Controller(publisher);
    }

    private static double B01LineupCopies(IndustryHardwareProduct model, AIStudio.AIGameRelease game)
    {
        string target = RivalHardwareId(model);
        string cut = EngineeringCutId(target);
        long recorded = 0;
        long copies = 0;
        if (game.MarketSales?.Account is { } account)
            foreach (var line in account.Receipts.Where(r => r.Trade != null).SelectMany(r => r.Trade.Lines))
            {
                if (line.B01Device == null) continue;
                if (line.Sku.Model) recorded += line.Units;
                if (line.B01Device == target || line.B01Device == cut) copies += line.Units;
            }
        if (game.Distribution.Model.ProductId == model.Id)
            copies += Math.Max(0, game.Distribution.ModelCopies - recorded);
        return copies;
    }

    internal static long B01DeliveryShortfallCents(GameTradeClose trade) => (long)Math.Round(
        (trade?.Lines.Sum(line => line.B01DeliveryShortfall) ?? 0) * 100);

    internal void B01BookDeliveryShortfall(GameProject game, GameTradeClose trade, StudioGameSeller seller, OfficeFirm office)
    {
        long cents = B01DeliveryShortfallCents(trade);
        double shortfall = cents / 100d;
        if (shortfall <= 0) return;
        if (office != null)
        {
            office.B01DeliveryPayableCents = checked(office.B01DeliveryPayableCents + cents);
            B01PayOfficeDelivery(office);
        }
        else if (seller != null)
            seller.Owner.PostCash(-shortfall, StudioCashKind.Expense, game.DesktopId, exact: -(decimal)shortfall);
        else
            _res.B01PostDeliveryExpense((decimal)shortfall);
    }

    internal static void B01PayOfficeDelivery(OfficeFirm office)
    {
        long paid = Math.Min(office.Cash, office.B01DeliveryPayableCents / 100);
        office.Cash -= paid;
        office.B01DeliveryPaid = checked(office.B01DeliveryPaid + paid);
        office.B01DeliveryPayableCents -= paid * 100;
    }
}

public sealed partial class GameTradeIncomeBook
{
    public Dictionary<int, Dictionary<string, decimal>> B01HardwareReceipts { get; set; } = new();

    internal void B01RecordHardware(int month, string model, decimal amount)
    {
        foreach (int oldMonth in B01HardwareReceipts.Keys.Where(key => key < month - 2).ToArray())
            B01HardwareReceipts.Remove(oldMonth);
        if (!B01HardwareReceipts.TryGetValue(month, out var models))
            B01HardwareReceipts[month] = models = new(StringComparer.Ordinal);
        models[model] = models.GetValueOrDefault(model) + amount;
    }

    internal double B01MonthlyHardware(int month) => (double)B01HardwareReceipts
        .Where(a => a.Key >= month - 2 && a.Key <= month).Sum(a => a.Value.Values.Sum()) / 3;
}

public partial class ResourceManager
{
    internal void B01PostDeliveryExpense(decimal amount)
    {
        if (!_wallet.HasValue) RestoreOpeningWallet(OpeningAmount.FromFloat(Money));
        OpenMonthlyLedger();
        float posting = (float)amount;
        RecordCashChange(Money - posting, "publishing", reasonKey: "industry.game.delivery", posting: -posting, exactPosting: -amount);
        MonthlyExpense += posting;
    }
}
