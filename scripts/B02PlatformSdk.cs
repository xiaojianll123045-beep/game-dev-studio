using System;
using System.Collections.Generic;

public enum B02SdkMode { Buy, Rent, Loan, RenewProgram }

public sealed partial class TechAvailabilityState
{
    internal PlatformSdkReceipt B02SdkReceipt(PlatformSdkTarget target, string buyer) => _sdkRights.GetValueOrDefault((target, buyer));
    internal void B02SetSdkReceipt(PlatformSdkReceipt receipt) => _sdkRights[(receipt.Target, receipt.Buyer)] = receipt;
}

public partial class GameManager
{
    public PlatformSdkQuote B02PreviewSdk(string buyer, PlatformSdkTarget target, B02SdkMode mode) =>
        B02QuoteSdk(buyer, target, mode);

    public bool B02AcquireSdk(PlatformSdkQuote quote) => TryBuyPlatformSdk(quote, null);

    private static bool B02SdkProgramActive(PlatformSdkReceipt receipt, PlatformSdkTerms terms, int month) =>
        terms.B02ProgramMonths <= 0 || receipt != null && (receipt.B02ProgramExpiresMonth ??
            (long)receipt.Month + terms.B02ProgramMonths) > month;

    private bool B02SdkKitActive(SdkListing listing, string buyer, PlatformSdkReceipt receipt, PlatformSdkTerms terms) =>
        receipt != null && (receipt.B02KitExpiresMonth == null || receipt.B02KitExpiresMonth > GameMonth) ||
        receipt == null && IsLegacySdkAccess(listing, buyer, terms);

    private PlatformSdkTerms B02SdkTerms(SdkListing listing)
    {
        if (listing.System?.FindVersion(listing.Target.Version) is not { } version)
            return TechAvailability.SdkTerms(listing.Target, listing.Seller, listing.Terms);
        if (listing.System.OfferFor(version).OpenSource) return FixF01SdkBalance.Free;
        var terms = TechAvailability.SdkTerms(listing.Target, listing.Seller, listing.Terms);
        int level = PlatformNetworkTools(listing.System.Id, listing.System.CompanyId);
        return level switch
        {
            1 => terms with { B02LoanOffered = true, B02KitMonths = Math.Max(1, terms.B02KitMonths) },
            2 => terms with { KitPrice = 0 },
            3 => terms with { KitPrice = 0, ProgramFee = 0 },
            _ => terms
        };
    }

    private PlatformSdkQuote B02QuoteSdk(string buyer, PlatformSdkTarget target, B02SdkMode mode, AIStudio studio = null,
        SoftwareQuoteLookups lookups = null)
    {
        var listing = FindSdkListing(target, lookups);
        if (listing == null || string.IsNullOrEmpty(buyer) || !Enum.IsDefined(mode))
            return new(target, null, buyer, null, GameMonth, null, false, SdkUnavailable) { B02Mode = mode };
        var terms = B02SdkTerms(listing);
        var receipt = TechAvailability.B02SdkReceipt(target, buyer);
        bool kit = B02SdkKitActive(listing, buyer, receipt, terms);
        bool program = B02SdkProgramActive(receipt, terms, GameMonth);
        bool own = buyer == listing.Seller;
        bool access = own || kit && program;
        bool permanent = kit && receipt?.B02KitExpiresMonth == null;
        bool renewOnly = mode == B02SdkMode.RenewProgram;
        bool valid = mode switch
        {
            B02SdkMode.Buy => true,
            B02SdkMode.Rent => !kit && terms.B02RentalPrice > 0 && terms.B02KitMonths > 0,
            B02SdkMode.Loan => !kit && terms.B02LoanOffered && terms.B02KitMonths > 0,
            B02SdkMode.RenewProgram => receipt != null && !program,
            _ => false
        };
        int kitPrice = renewOnly || permanent || kit && program ? 0 : mode switch
        {
            B02SdkMode.Rent => terms.B02RentalPrice,
            B02SdkMode.Loan => 0,
            _ => kit ? 0 : terms.KitPrice
        };
        int programFee = program && (receipt != null || terms.B02ProgramMonths > 0) ? 0 : terms.ProgramFee;
        int? kitExpiry = renewOnly || kit && !program ? receipt?.B02KitExpiresMonth : mode is B02SdkMode.Rent or B02SdkMode.Loan ? GameMonth + terms.B02KitMonths : null;
        int? programExpiry = terms.B02ProgramMonths <= 0 ? null : program ? receipt?.B02ProgramExpiresMonth ??
            receipt?.Month + terms.B02ProgramMonths : GameMonth + terms.B02ProgramMonths;
        var payment = terms with { KitPrice = kitPrice, ProgramFee = programFee };
        studio ??= lookups == null ? SdkStudio(buyer) : lookups.SdkStudio(buyer);
        string reason = !SdkLicenseAllowed(listing, buyer) ? SdkClosed : access ? null : !valid ? SdkUnavailable :
            target.Kind == PlatformSdkTargetKind.System && target.Id == BallySystemId &&
                (buyer != PlayerTechCompany || !HistoricalConsoleOnSale(target.Id, HomeRegion, GameMonth)) ? SdkUnavailable :
            buyer != PlayerTechCompany && (studio == null || CourtFrozen(studio.Name)) ? SdkUnavailable :
            listing.Seller != null && listing.Seller != PlayerTechCompany &&
                (lookups == null ? SdkStudio(listing.Seller) : lookups.SdkStudio(listing.Seller)) == null ? SdkUnavailable :
            listing.SalesEnded && receipt == null ? SdkUnavailable : !terms.AcceptingDevelopers && receipt == null ? SdkClosed :
            !CanPaySdk(buyer, studio, payment.Total) ? SdkCash : null;
        return new(target, listing.Name, buyer, listing.Seller, GameMonth, access ? terms : payment, access && reason == null, reason)
        {
            B02Mode = mode,
            B02KitExpiresMonth = access ? receipt?.B02KitExpiresMonth : kitExpiry,
            B02ProgramExpiresMonth = programExpiry
        };
    }

    private bool B02SharesDeveloperPlan(IndustryPlatformTarget target)
    {
        var listing = FindSdkListing(CurrentModelSdkTarget(target));
        return listing != null && B02SdkTerms(listing).B02ProgramMonths > 0;
    }

    private bool B02PublicationProgram(IndustryPlatformTarget target, string owner)
    {
        var listing = FindSdkListing(CurrentModelSdkTarget(target));
        if (listing == null) return !IsConsoleKitModel(target);
        var terms = B02SdkTerms(listing);
        if (terms.B02ProgramMonths <= 0) return true;
        string buyer = owner == F02Player ? PlayerTechCompany : F02ChannelStudio(owner) is { } studio ? RivalTechCompany(studio.Name) : null;
        if (buyer == null) return false;
        return buyer == listing.Seller || B02SdkProgramActive(TechAvailability.B02SdkReceipt(listing.Target, buyer), terms, GameMonth);
    }

    private void B02LinkDeveloperPlan(string owner, string route, PlatformSdkTarget program)
    {
        var account = program == null ? null : F02.Account(owner, route);
        if (account != null && account.B02ProgramTarget != program) F02.Enroll(account with { B02ProgramTarget = program });
    }

    private void B02LinkGameDeveloperPlans(GameProject game, AIStudio studio)
    {
        foreach (var (route, _, _, program) in F02GamePlatforms(game, studio, F02Plan(game), CalendarYearAt(GameMonth)))
            B02LinkDeveloperPlan(F02Owner(studio), route, program);
    }

    private bool B02RenewPublicationProgram(FixF02Enrollment account, PlatformSdkTarget target, AIStudio studio)
    {
        var listing = FindSdkListing(target);
        if (listing == null) return false;
        string buyer = studio == null ? PlayerTechCompany : RivalTechCompany(studio.Name);
        var terms = B02SdkTerms(listing);
        if (buyer == listing.Seller || B02SdkProgramActive(TechAvailability.B02SdkReceipt(target, buyer), terms, GameMonth)) return true;
        return account.AutoRenew && TryBuyPlatformSdk(B02QuoteSdk(buyer, target, B02SdkMode.RenewProgram, studio), studio);
    }

    private PlatformSdkQuote B02BestStudioSdkQuote(AIStudio studio, PlatformSdkTarget target, SoftwareQuoteLookups lookups = null)
    {
        string buyer = RivalTechCompany(studio.Name);
        var buy = B02QuoteSdk(buyer, target, B02SdkMode.Buy, studio, lookups);
        if (buy.HasAccess || buy.CanBuy && buy.Due <= RivalResearchAvailableCash(studio)) return buy;
        var loan = B02QuoteSdk(buyer, target, B02SdkMode.Loan, studio, lookups);
        return loan.CanBuy ? loan : B02QuoteSdk(buyer, target, B02SdkMode.Rent, studio, lookups);
    }
}
