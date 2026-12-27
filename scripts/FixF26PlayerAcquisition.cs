using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record FixF26Offer(int Id, int Revision, string Buyer, bool Hostile, int Deadline,
    int Shares, decimal ReferencePrice, decimal Price, decimal Limit, bool Countered, EmpireKind[] RestrictedBusiness);

public sealed record FixF26Settlement(int OfferId, int Month, string Buyer, string Seller, bool Hostile,
    decimal Price, decimal Debt, decimal FounderGross, decimal FounderTax, decimal FounderNet,
    int RestrictedUntil, EmpireKind[] RestrictedBusiness);

public sealed record FixF26EngineSubscription(string Seller, string Customer, float Fee, int PaidThrough);

public sealed partial class FixF26AcquisitionState
{
    public int Sequence { get; set; }
    public int NextReview { get; set; }
    public FixF26Offer Offer { get; set; }
    public FixF26Settlement Pending { get; set; }
    public List<FixF26Settlement> History { get; set; } = new();
    public string Region { get; set; }
    public EmpireKind Business { get; set; } = EmpireKind.Games;
    public decimal PersonalCash { get; set; }
    public decimal ShareBasis { get; set; }
    public List<FixF26EngineSubscription> EngineSubscriptions { get; set; } = new();
    public bool Ended { get; set; }
    public bool Due { get; set; }
}

public partial class IndustryCampaignData
{
    public FixF26AcquisitionState Acquisition { get; set; } = new();
}

internal sealed record FixF26OfferPreview(FixF26Offer Offer, decimal EquityPrice, decimal BuyerTotal,
    decimal Debt, decimal Premium, decimal FounderGross, decimal FounderTax, decimal FounderNet,
    decimal CashShare, int RetentionMonths, int NonCompeteMonths, string Unavailable)
{
    internal CorporateIntegration Integration { get; init; }
}

internal enum FixF26Reply { Unavailable, Accepted, Revised, Withdrawn, Rejected }

public partial class GameManager
{
    private static readonly Lazy<FixF26AcquisitionRules> AcquisitionRules = new(() => FixF26AcquisitionRules.Read(
        Godot.FileAccess.GetFileAsString("res://scripts/fix_f26_acquisition.json")));
    private FixF26AcquisitionState Acquisition => Industry.Acquisition;
    private bool AcquisitionCareerStopped => HasIndustryCampaign && (Acquisition.Pending != null || Acquisition.Ended);
    private int AcquisitionShares => Math.Max(1, IssuerShares);
    private int AcquisitionFounderShares => IssuerShares <= 0 ? 1 : Math.Clamp(IssuerFounderShares, 0, IssuerShares);
    private decimal AcquisitionDebt {
        get {
            decimal demand = B12PlayerIncomeTaxDue;
            decimal other = (decimal)Math.Max(0, IndustryCompanyDebt - Loan.GetEarlyPayoff() - (double)demand);
            decimal payable = Loan.Payoff + other + demand + Engineering.FoundryCommitments
                .Where(contract => (contract.OwnerId ?? PlayerTechCompany) == PlayerTechCompany).Sum(contract => contract.UnpaidMinimum);
            return Math.Ceiling(payable * 100) / 100;
        }
    }
    private decimal AcquisitionBasis => Acquisition.History.Count > 0 ? Acquisition.ShareBasis : ReadAcquisitionOpeningBasis();

    private decimal ReadAcquisitionOpeningBasis() => _opening != null &&
        decimal.TryParse(_opening.Capital, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal initial)
        ? initial * AcquisitionFounderShares / AcquisitionShares : 0;

    private EmpireKind[] AcquisitionBusinessLines() => Empire.Divisions.Select(d => d.Kind)
        .Append(Acquisition.Business).Concat(Hardware.Products.Count > 0 ? [EmpireKind.Hardware] : Array.Empty<EmpireKind>())
        .Concat(_software.Library.Count > 0 ? [EmpireKind.Software] : Array.Empty<EmpireKind>()).Distinct().Order().ToArray();

    private static string AcquisitionText(string key) => Loc.Tr("fix.f26." + key);

    private decimal AcquisitionWallet(AIStudio buyer) => Math.Min(RivalResearchAvailableCash(buyer),
        (decimal)CompetitorConfig.Value.Wallet(buyer.Money, buyer.EmployeeCount));

    private bool EligiblePlayerAcquirer(IndustryRivalFirm firm, EmpireKind[] businesses)
    {
        if (firm == null || !IndependentRival(firm) || RivalStudio(firm.Name) is not { } buyer) return false;
        int id = CompetitorCompanyId(firm.Name);
        if (id <= 0 || !CanApplyIndustryStudioAction(buyer, id)) return false;
        uint required = 0, allowed = 0;
        foreach (var business in businesses) {
            uint bit = AcquisitionDepartment(business);
            required |= bit;
            if (PopulationCanAcquire(firm.Name, business)) allowed |= bit;
        }
        return FixF26AcquisitionRules.CanAcquireDepartments(required, allowed) &&
            !(IndustryEndlessRuleEnabled("antitrust") && firm.MarketShare >= RivalLimit("rival_antitrust_share", .70f));
    }

    private decimal PlayerAcquisitionReference(EmpireValuation valuation, bool hostile)
    {
        if (_devMgr.IsListed && _devMgr.SharePrice > 0) return (decimal)_devMgr.SharePrice * AcquisitionShares;
        if (!hostile) return (decimal)Math.Clamp(CompanyEquityValue(0, null), 1, 1e15);
        double comparable = AcquisitionRules.Value.PrivateValue(_res.Money, _empMgr.Employees.Count, Gov.EmployerStanding);
        return (decimal)Math.Max(1, Math.Max(valuation.Value, comparable - (double)AcquisitionDebt));
    }

    private FixF26Offer QuotePlayerAcquisition(IndustryRivalFirm firm, EmpireValuation valuation, bool hostile, int deadline)
    {
        var businesses = AcquisitionBusinessLines();
        if (!EligiblePlayerAcquirer(firm, businesses)) return null;
        var buyer = RivalStudio(firm.Name);
        var rules = AcquisitionRules.Value;
        decimal reference = PlayerAcquisitionReference(valuation, hostile) / AcquisitionShares;
        decimal ask = FixF26AcquisitionRules.PerShare((decimal)rules.Ask((double)(reference * AcquisitionShares), hostile), AcquisitionShares);
        // Closely related operations can save duplicated production and distribution costs.
        double operatingProfit = Math.Max(0, valuation.Profit);
        double buyerContribution = Math.Max(0, buyer.LastQuarterProfit) * 4d;
        bool strategic = businesses.Contains(PopulationDepartment(firm.Asset)) ||
            businesses.Contains(EmpireKind.Games) && firm.Asset is "compiler" or "lab" or "retail";
        if (!hostile && (!strategic || valuation.Revenue <= 0)) return null;
        decimal strategicValue = (decimal)operatingProfit * rules.EarningsMultiple +
            (strategic ? (decimal)Math.Min(valuation.Revenue, buyerContribution) * rules.SynergyMultiple : 0);
        decimal integration = hostile ? 0 : (decimal)QuoteCorporateIntegration(null, buyer, false).Cost;
        decimal maximumEquity = Math.Min(AcquisitionWallet(buyer) - AcquisitionDebt - integration,
            Math.Max(reference * AcquisitionShares, strategicValue) +
            (hostile ? reference * AcquisitionShares * rules.HostilePremium : 0));
        decimal limit = Math.Floor(maximumEquity / AcquisitionShares * 100) / 100;
        if (limit < ask) return null;
        return new(Acquisition.Sequence + 1, 0, firm.Name, hostile, deadline, AcquisitionShares, reference, ask, limit, false,
            hostile ? Array.Empty<EmpireKind>() : businesses);
    }

    private void ReviewPlayerAcquisitions(EmpireValuation valuation)
    {
        if (AcquisitionCareerStopped || GlobalSettings.MultiplayerCareerSaves || _gameOver || CapitalControlled) return;
        if (Acquisition.Offer is { } prior && GameMonth > prior.Deadline) {
            if (!prior.Hostile) Acquisition.Offer = null;
            return;
        }
        if (Acquisition.Offer != null || Empire.BidUntil >= 0 || GameMonth < Acquisition.NextReview || GameMonth % 3 != 0) return;
        var best = MarketRivals.Firms.Where(IndependentRival)
            .Select(firm => QuotePlayerAcquisition(firm, valuation, false, GameMonth + AcquisitionRules.Value.OfferMonths))
            .Where(offer => offer != null).OrderByDescending(offer => offer.Limit - offer.Price)
            .ThenBy(offer => offer.Buyer, StringComparer.Ordinal).FirstOrDefault();
        if (best != null) PublishPlayerAcquisition(best);
    }

    private void PublishPlayerAcquisition(FixF26Offer offer)
    {
        Acquisition.Sequence = offer.Id;
        Acquisition.Offer = offer;
        Acquisition.NextReview = checked(offer.Deadline + AcquisitionRules.Value.RetryMonths);
    }

    private FixF26Offer ReadHostilePlayerAcquisition(string buyer, EmpireValuation valuation)
    {
        var firm = MarketRivals.Firms.Find(r => r.Name == buyer);
        return firm == null ? null : QuotePlayerAcquisition(firm, valuation, true, GameMonth + AcquisitionRules.Value.OfferMonths);
    }

    private bool CanAutoTenderPlayerShares => _devMgr.IsListed
        ? FixF26AcquisitionRules.ControlShares(IssuerShares, 0, IssuerPublicShares) > 0
        : FixF26AcquisitionRules.ControlShares(IssuerShares, 0, IssuerPrivateOutsideShares) > 0;

    private FixF26OfferPreview PreviewPlayerAcquisition(FixF26Offer offer, bool automatic)
    {
        if (offer == null) return null;
        string unavailable = null;
        if (AcquisitionCareerStopped || offer.Shares != AcquisitionShares || _gameOver || !AcquisitionCompanyNameAvailable(Founder.CompanyName) ||
            (!automatic && GameMonth > offer.Deadline) || (offer.Hostile && !automatic && Empire.BidUntil < GameMonth))
            unavailable = AcquisitionText("unavailable");
        var firm = MarketRivals.Firms.Find(r => r.Name == offer.Buyer);
        decimal debt = AcquisitionDebt, equity = offer.Price * offer.Shares;
        if (unavailable == null && !EligiblePlayerAcquirer(firm, AcquisitionBusinessLines()))
            unavailable = AcquisitionText("unavailable");
        var buyer = unavailable == null ? RivalStudio(offer.Buyer) : null;
        var integration = buyer == null || offer.Hostile ? null : QuoteCorporateIntegration(null, buyer, false);
        decimal total = equity + debt + (decimal)(integration?.Cost ?? 0);
        if (unavailable == null && !FixF26AcquisitionRules.CanFund(total, AcquisitionWallet(buyer)))
            unavailable = AcquisitionText("funding");
        if (unavailable == null && integration != null && !automatic && !CorporateAcquisitionApproved(buyer, (double)total))
            unavailable = Loc.Tr(CorporateGovernance.VoteDeclined);
        if (unavailable == null && (automatic && !CanAutoTenderPlayerShares || !automatic && _devMgr.IsListed &&
            FixF26AcquisitionRules.ControlShares(IssuerShares, 0, IssuerPublicShares + AcquisitionFounderShares) == 0))
            unavailable = AcquisitionText("consent");
        var proceeds = AcquisitionRules.Value.Proceeds(offer.Price, AcquisitionFounderShares, AcquisitionBasis);
        return new(offer, equity, total, debt, offer.Price / offer.ReferencePrice - 1,
            proceeds.Gross, proceeds.Tax, proceeds.Net, 1, 0,
            offer.RestrictedBusiness.Length == 0 ? 0 : AcquisitionRules.Value.NonCompeteMonths, unavailable) { Integration = integration };
    }

    internal FixF26OfferPreview PreviewPlayerAcquisition() =>
        !HasIndustryCampaign || Acquisition.Offer is not { } offer || offer.Hostile && Empire.BidUntil < GameMonth && !Acquisition.Due
            ? null : PreviewPlayerAcquisition(offer, false);

    private void ClearDefendedPlayerTender()
    {
        if (Acquisition.Offer is not { Hostile: true }) return;
        Acquisition.Offer = null;
        Acquisition.Due = false;
    }

    internal FixF26Reply CounterPlayerAcquisition(int id, int revision, decimal pricePerShare)
    {
        var preview = PreviewPlayerAcquisition();
        if (preview?.Offer is not { } offer || offer.Id != id || offer.Revision != revision || preview.Unavailable != null ||
            offer.Hostile || offer.Countered || pricePerShare <= offer.Price || decimal.Round(pricePerShare, 2) != pricePerShare)
            return FixF26Reply.Unavailable;
        decimal wallet = AcquisitionWallet(RivalStudio(offer.Buyer));
        decimal limit = Math.Min(offer.Limit, Math.Floor((wallet - preview.Debt - (decimal)(preview.Integration?.Cost ?? 0)) / offer.Shares * 100) / 100);
        decimal immediate = Math.Min(limit, offer.Price * (1 + AcquisitionRules.Value.NegotiationHeadroom));
        var counter = FixF26AcquisitionRules.Counter(offer.Price, pricePerShare, limit, immediate);
        if (counter == null) {
            Acquisition.Offer = null;
            return FixF26Reply.Withdrawn;
        }
        Acquisition.Offer = offer with { Price = counter.Value, Revision = revision + 1, Countered = true };
        if (counter.Value != pricePerShare) return FixF26Reply.Revised;
        return AcceptPlayerAcquisition(id, revision + 1) == null ? FixF26Reply.Accepted : FixF26Reply.Revised;
    }

    internal FixF26Reply RejectPlayerAcquisition(int id, int revision)
    {
        if (Acquisition.Offer is not { } offer || offer.Id != id || offer.Revision != revision || GameMonth > offer.Deadline)
            return FixF26Reply.Unavailable;
        if (CanAutoTenderPlayerShares && (offer.Hostile || !_devMgr.IsListed)) return FixF26Reply.Unavailable;
        if (offer.Hostile) return FixF26Reply.Rejected;
        Acquisition.Offer = null;
        return FixF26Reply.Rejected;
    }

    internal string AcceptPlayerAcquisition(int id, int revision)
    {
        var offer = Acquisition.Offer;
        if (offer == null || offer.Id != id || offer.Revision != revision || _closingMonth) return AcquisitionText("unavailable");
        var quote = PreviewPlayerAcquisition(offer, false);
        return quote.Unavailable ?? SettlePlayerAcquisition(quote);
    }

    private static void ValidatePlayerAcquisition(IndustryCampaignData state, int month)
    {
        var acquisition = state.Acquisition ?? throw new JsonException("Null acquisition state");
        if (acquisition.Due && acquisition.Offer == null || acquisition.Sequence < 0 || acquisition.NextReview < 0 || acquisition.PersonalCash < 0 || acquisition.ShareBasis < 0 ||
            acquisition.History == null || acquisition.History.Any(row => !ValidPlayerSettlement(row, month, acquisition.Sequence)) ||
            acquisition.History.Select(row => row.OfferId).Distinct().Count() != acquisition.History.Count ||
            acquisition.Pending is { } pending && (!ValidPlayerSettlement(pending, month, acquisition.Sequence) ||
                pending.OfferId != acquisition.Sequence || acquisition.Offer != null || acquisition.Ended ||
                acquisition.History.Any(row => row.OfferId >= pending.OfferId)) ||
            acquisition.Ended && (acquisition.History.Count == 0 || acquisition.Offer != null) ||
            acquisition.Subsidiaries == null || acquisition.Subsidiaries.Any(row => row == null || string.IsNullOrWhiteSpace(row.Name) ||
                EconomicRegionCatalog.LegacyId(row.Region) == null || row.RetainedStaff < 0 || row.CompanyRecords == null ||
                row.FacilitiesClosed < 0 || row.FacilitiesClosed > month || row.Estate is { Floors: null } ||
                !double.IsFinite(row.IdleServers) || row.IdleServers < 0 ||
                row.PublisherReputation is < 0 or > 1 || !float.IsFinite(row.PublisherReputation) ||
                row.FoundryContracts?.Any(contract => contract?.Valid(allowLegacyRegion: true) != true || contract.LastClose > month) == true ||
                row.DeferredGameReceipts?.Any(receipt => receipt == null || string.IsNullOrWhiteSpace(receipt.Project) ||
                    receipt.Due < 0 || !float.IsFinite(receipt.Amount) || receipt.Amount <= 0) == true ||
                row.SoftwareProduction?.Any(plan => plan == null || !SoftwareProject.ValidTitle(plan.Name) ||
                    !double.IsFinite(plan.Progress) || plan.Progress is < 0 or > 100 || plan.LaunchDay < 0) == true ||
                row.LegacySoftware?.Any(release => release?.Plan == null || release.ProductLine != null ||
                    !SoftwareProject.ValidTitle(release.Plan.Name)) == true) ||
            acquisition.Subsidiaries.Select(row => row.Name).Distinct(StringComparer.Ordinal).Count() != acquisition.Subsidiaries.Count ||
            acquisition.Subsidiaries.Count != acquisition.History.Count + (acquisition.Pending == null ? 0 : 1) ||
            acquisition.EngineSubscriptions == null || acquisition.EngineSubscriptions.Any(row => row == null ||
                string.IsNullOrWhiteSpace(row.Customer) || !acquisition.Subsidiaries.Any(studio => studio.Name == row.Seller) ||
                !float.IsFinite(row.Fee) || row.Fee < 0 || row.PaidThrough < 0 || row.PaidThrough > month) ||
            acquisition.EngineRoyaltyOwners?.Any(entry => string.IsNullOrWhiteSpace(entry.Key) ||
                !acquisition.Subsidiaries.Any(studio => studio.Name == entry.Value)) == true ||
            acquisition.Offer is { } offer && (offer.Id != acquisition.Sequence || offer.Id <= 0 || offer.Revision < 0 ||
                offer.Shares <= 0 || offer.ReferencePrice <= 0 || offer.Price <= 0 || offer.Limit < offer.Price ||
                offer.Deadline < 0 || string.IsNullOrWhiteSpace(offer.Buyer) || !ValidRestrictedBusinesses(offer.RestrictedBusiness)) ||
            acquisition.Region != null && !EconomicRegionCatalog.IsActive(acquisition.Region) || !Enum.IsDefined(acquisition.Business))
            throw new JsonException("Invalid acquisition state");
    }

    private static bool ValidPlayerSettlement(FixF26Settlement row, int month, int sequence) => row != null &&
        row.OfferId > 0 && row.OfferId <= sequence && row.Month >= 0 && row.Month <= month &&
        row.Price > 0 && row.Debt >= 0 && row.FounderGross >= 0 && row.FounderTax >= 0 && row.FounderNet >= 0 &&
        row.FounderGross == row.FounderTax + row.FounderNet && row.FounderGross <= row.Price &&
        row.RestrictedUntil >= row.Month && !string.IsNullOrWhiteSpace(row.Buyer) && !string.IsNullOrWhiteSpace(row.Seller) &&
        ValidRestrictedBusinesses(row.RestrictedBusiness);

    private static bool ValidRestrictedBusinesses(EmpireKind[] businesses) => businesses != null &&
        businesses.All(kind => Enum.IsDefined(kind)) && businesses.Distinct().Count() == businesses.Length;
}
