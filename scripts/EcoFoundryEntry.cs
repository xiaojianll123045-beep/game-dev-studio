using System;
using System.Collections.Immutable;
using System.Linq;

public partial class GameManager
{
    private const int EcoFoundryBuildMonths = 4;
    private const int EcoFoundryOperatingMonths = EcoFoundryBuildMonths + 1;

    internal sealed record EcoFoundryProposal(int ObservedMonth, string Site, int Process, int VolumeBand,
        int Owner, ImmutableArray<long> FounderIds, int Units);

#if DEBUG
    internal Action<int, ImmutableArray<EcoFoundryProposal>> EcoFoundryProposalsFrozen;
    internal Action<int, EcoFoundryProposal, EcoFoundryLine> EcoFoundryProposalReviewed;
#endif

    private sealed record EcoFoundryEntryQuote(TalentApplicant[] Founders, StudioOfficeOrder Office,
        int Capital, decimal LineCost, decimal OperatingReserve, int Units);

    private EcoFoundryEntryQuote QuoteEcoFoundryEntry(RegionalFoundry site, EcoFoundryProposal proposal)
    {
        if (GlobalSettings.MultiplayerCareerSaves || !VentureTechnologyReady(EmpireKind.Fab) ||
            proposal.FounderIds.Length != PopRules.Founders) {
            NoteEcoFoundryRejection("startup_ineligible");
            return null;
        }
        // Automatic foundry entries share the bounded background budget. Existing/player lines are separate.
        if (!CanAdmitBackgroundStartup()) {
            NoteEcoFoundryRejection("background_entry_cap");
            return null;
        }

        int sector = Array.IndexOf(IndustryCompetitorPopulation.VentureKinds, EmpireKind.Fab);
        int window = Industry.F22LastEquityClose;
        if (sector < 0 || window <= 0 || Industry.CapitalWindow is not { } capitalWindow ||
            capitalWindow.Close != window || capitalWindow.Year != Industry.F22EquityPoolYear) {
            NoteEcoFoundryRejection("funding_window_unavailable");
            return null;
        }
        decimal available = MonthlyVenturePool(sector, GameMonth);
        decimal lineCost = (decimal)IndustryHardwareFactory.LinePrice(0, 1);
        if (available < lineCost) {
            NoteEcoFoundryRejection("window_below_line_cost");
            return null;
        }

        // Requote exactly the submitted people. Earlier approvals may already have hired them.
        var founders = VentureApplicants(AssetTalentDomain(EmpireKind.Fab), site.Region,
            founderIds: proposal.FounderIds.ToArray());
        if (founders.Length != proposal.FounderIds.Length || !CanHireVentureFounders(founders)) {
            NoteEcoFoundryRejection("founders_unavailable");
            return null;
        }
        int addedUnits = EcoFoundryLine.StaffedUnits(proposal.Units, founders.Length);
        if (addedUnits <= 0) {
            NoteEcoFoundryRejection("zero_commissioning_capacity");
            return null;
        }
        var office = new AIStudio { CashManager = this }.QuoteOffice(site.Region, founders.Length, GameMonth);
        decimal payroll = founders.Sum(person => (decimal)person.Salary +
            (decimal)F19SocialInsurance(person.Salary, site.Region, GameMonth));
        decimal administration = CompanyOperatingRules.AdministrativeCosts(founders.Length,
            CurrentRegionalWageIndex(site.Region), listed: false, restructuringMonths: 0);
        decimal rent = (office.Full?.ExactRent ?? 0) + (office.Tail?.ExactRent ?? 0);
        decimal monthlyOperatingCost = payroll + administration + rent;
        decimal movingCost = (decimal)office.MoveCost;
        decimal operatingReserve = EcoFoundryOperatingMonths * monthlyOperatingCost +
            (decimal)CompetitorConfig.Value.Reserve(founders.Length);
        decimal capital = decimal.Ceiling(lineCost + movingCost + operatingReserve);
        if (capital > available || capital > int.MaxValue) {
            NoteEcoFoundryRejection("startup_capital_shortfall");
            return null;
        }
        if (!EcoFoundryInvestmentPaysBack(proposal, addedUnits, lineCost, movingCost,
            EcoFoundryBuildMonths * monthlyOperatingCost, monthlyOperatingCost)) return null;

        return new(founders, office, (int)capital, lineCost, operatingReserve, proposal.Units);
    }

    private EcoFoundryLine CommitEcoFoundryEntry(RegionalFoundry site, EcoFoundryEntryQuote quote)
    {
        if (!CanAdmitBackgroundStartup()) return null;
        // The close owns all mutations below. Let failures escape to the month transaction so
        // registration, applicant offers, paid-in cash, the F22 draw and the line restore together.
        var studio = FundPopulationStartup(EmpireKind.Fab, null, null, 0, null,
            externalCapital: quote.Capital, officeRegion: site.Region);
        if (studio is not { Audited: true } || studio.CashCompany is not { Id: > 0 } company ||
            company.ParentId != -1 || company.RegisteredOffice?.Region != site.Region)
            throw new InvalidOperationException("Fab startup incorporation failed");

        HireVentureFounders(studio, quote.Office, quote.Founders);
        if (EcoFabStaff(company.Id) != quote.Founders.Length ||
            !company.Divisions.Any(division => division.Kind == EmpireKind.Fab && division.Hub == site.Region) ||
            studio.Wallet.Available < quote.LineCost + quote.OperatingReserve)
            throw new InvalidOperationException("Fab startup roster, site or operating reserve disagrees with the quote");

        RecordF22Startup(CompanyEquityRound.Venture, quote.Capital, company.Id);
        studio.PostCash(-(double)quote.LineCost, StudioCashKind.Investment, "eco-foundry/" + site.Id, exact: -quote.LineCost);
        return RecordEcoFoundryBuild(company.Id, site.Id, quote.Units, quote.LineCost);
    }
}
