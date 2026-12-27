using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record DmUnitPublishedViews(IndustryCampaignData Career,
        Dictionary<string, DmUnitCountrySnapshot> Countries, Dictionary<string, DmUnitRegionSnapshot> Regions,
        DmUnitCompanySnapshot PlayerCompany);

    private DmUnitPublishedViews _dmUnitPublishedViews;

    public DmUnitCountrySnapshot GetDmUnitCountrySnapshot(string countryCode) =>
        countryCode != null && _dmUnitPublishedViews is { } views && ReferenceEquals(views.Career, Industry)
            ? views.Countries.GetValueOrDefault(countryCode) : null;

    public DmUnitRegionSnapshot GetDmUnitRegionSnapshot(string regionId) =>
        regionId != null && _dmUnitPublishedViews is { } views && ReferenceEquals(views.Career, Industry)
            ? views.Regions.GetValueOrDefault(regionId) : null;

    public DmUnitCompanySnapshot GetDmUnitCompanySnapshot() => GetDmUnitCompanySnapshot(PlayerTechCompany);

    public DmUnitCompanySnapshot GetDmUnitCompanySnapshot(string companyId) =>
        companyId == PlayerTechCompany && _dmUnitPublishedViews is { } views && ReferenceEquals(views.Career, Industry)
            ? views.PlayerCompany : null;

    // Invoked by month commit and restore. Readers retain the last committed buffer during a close.
    internal void RefreshDmUnitReadModels(DmCountryUnitState countryUnits = null,
        IEnumerable<DmUnitCountryPublication> market = null, DmUnitPlayerRiskPublication playerRisk = null)
    {
        if (!HasIndustryCampaign)
        {
            _dmUnitPublishedViews = null;
            return;
        }
        if (Kernel.InFlight.HasValue || Kernel.Interrupted) return;

        int close = Kernel.Month;
        int marketMonth = DynamicMarket.LastClosedMonth;
        if (marketMonth < 0 || marketMonth != close || countryUnits?.Month != marketMonth) countryUnits = null;
        var publications = marketMonth >= 0 && marketMonth == close && market != null
            ? market.Where(row => row?.CountryCode != null && row.Month == marketMonth)
                .ToLookup(row => EconomicRegionCatalog.CanonicalEconomy(row.CountryCode), StringComparer.Ordinal)
            : null;
        int referenceYear = Math.Min(2030, CalendarYearAt(Math.Max(0, close - 1)));
        var countries = new Dictionary<string, DmUnitCountrySnapshot>(StringComparer.OrdinalIgnoreCase);
        foreach (var economy in EconomyData.All)
        {
            var country = new DmUnitCountrySnapshot(economy.Code);
            if (referenceYear >= 1960)
            {
                var reference = EconomyData.Get(economy.Code, referenceYear);
                if (reference.Population >= 0 && reference.Computers >= 0 && reference.Computers <= reference.Population)
                    country = country with { Reference = new(referenceYear, reference.Population, reference.Computers, economy.Estimated) };
            }
            if (countryUnits?.Economies.GetValueOrDefault(economy.Code) is { } population)
            {
                country = country with
                {
                    Month = marketMonth, PopulationSource = population.Source, Population = population.Population,
                    ComputerUsers = population.ComputerUsers, Potential = population.PotentialPopulation,
                    PopulationCoverage = population.Population.HasValue && population.ComputerUsers.HasValue ? DmUnitCoverage.Complete
                        : population.Population.HasValue || population.ComputerUsers.HasValue || population.RepresentedPopulation > 0
                            ? DmUnitCoverage.Partial : DmUnitCoverage.Missing
                };
            }
            var published = publications?[economy.Code].Take(2).ToArray();
            if (published is [var row]) country = ApplyDmUnitPublication(country, row);
            countries[economy.Code] = country;
            if (economy.Iso2 != null) countries.TryAdd(economy.Iso2, country);
        }

        var populationRegions = countryUnits?.Regions().ToDictionary(row => row.RegionId, StringComparer.Ordinal);
        var regions = new Dictionary<string, DmUnitRegionSnapshot>(StringComparer.OrdinalIgnoreCase);
        foreach (string region in EconomicRegionCatalog.ActiveIds)
        {
            var view = new DmUnitRegionSnapshot(region) { TotalEconomies = EconomicRegionCatalog.Economies(region).Count };
            if (populationRegions?.GetValueOrDefault(region) is { } population)
            {
                view = view with
                {
                    Month = close, Population = population.Population, ComputerUsers = population.ComputerUsers,
                    CoveredEconomies = population.CoveredEconomies,
                    CoveredPenetration = population.PopulationOfCoveredEconomies > 0
                        ? population.ComputerUsersOfCoveredEconomies / (decimal)population.PopulationOfCoveredEconomies : null,
                    PopulationCoverage = population.Population.HasValue && population.ComputerUsers.HasValue
                        ? DmUnitCoverage.Complete
                        : population.CoveredEconomies > 0 || population.Population.HasValue || population.ComputerUsers.HasValue
                            ? DmUnitCoverage.Partial : DmUnitCoverage.Missing
                };
            }
            if (ClosedConsumerDemand(region, close) is { } demand)
            {
                view = view with
                {
                    Month = close, Currency = "CNY", HouseholdBudgetMinor = demand.HouseholdBudgetCents,
                    HouseholdSpentMinor = demand.HouseholdSpentCents,
                    HardwareSavingsOpeningMinor = demand.HardwareSavingsOpeningCents,
                    HardwareSavingsSpentMinor = demand.HardwareSavingsSpentCents,
                    HardwareSavingsDepositedMinor = demand.HardwareSavingsDepositedCents,
                    HardwareSavingsClosingMinor = demand.HardwareSavingsClosingCents,
                    HardwareSavingsAvailableClosingMinor = demand.HardwareSavingsClosingCents - demand.HardwareSavingsWaitingAtCloseCents,
                    HardwareSavingsPendingClosingMinor = demand.HardwareSavingsWaitingAtCloseCents,
                    HardwareSavingsRefundedMinor = demand.HardwareSavingsRefundedCents,
                    HardwareSavingsPendingRefundMinor = demand.HardwareSavingsPendingRefundCents,
                    HardwareSavingsDeferredRefundMinor = demand.HardwareSavingsDeferredRefundCents,
                    HardwareOrdinaryRefundMinor = demand.HardwareOrdinaryRefundCents,
                    SavingsCoverage = DmUnitCoverage.Complete
                };
            }
            regions.Add(region, view);
        }
        _dmUnitPublishedViews = new(Industry, countries, regions, BuildDmUnitCompanySnapshot(close, playerRisk));
    }

    private static DmUnitCountrySnapshot ApplyDmUnitPublication(DmUnitCountrySnapshot country, DmUnitCountryPublication row)
    {
        bool marketVisible = row.MarketCoverage is DmUnitCoverage.Complete or DmUnitCoverage.Partial;
        long? purchased = marketVisible && row.Purchased >= 0 ? row.Purchased : null;
        long? blocked = marketVisible && row.Blocked >= 0 ? row.Blocked : null;
        long? stockout = marketVisible && row.Stockout >= 0 ? row.Stockout : null;
        DmUnitCoverage marketCoverage = row.MarketCoverage == DmUnitCoverage.Unauthorized ? DmUnitCoverage.Unauthorized
            : purchased == null && blocked == null && stockout == null ? DmUnitCoverage.Missing
            : row.MarketCoverage == DmUnitCoverage.Complete && purchased != null && blocked != null && stockout != null
                ? DmUnitCoverage.Complete : DmUnitCoverage.Partial;
        var bands = (row.SpendingCoverage is DmUnitCoverage.Complete or DmUnitCoverage.Partial) &&
            !string.IsNullOrWhiteSpace(row.Currency) ? CopyDmUnitBands(row.SpendingBands) : null;
        return country with
        {
            Month = row.Month, Purchased = purchased, Blocked = blocked, Stockout = stockout, MarketCoverage = marketCoverage,
            Currency = bands == null ? null : row.Currency, SpendingBands = bands,
            SpendingCoverage = bands != null ? row.SpendingCoverage : row.SpendingCoverage == DmUnitCoverage.Unauthorized
                ? DmUnitCoverage.Unauthorized : DmUnitCoverage.Missing
        };
    }

    private static IReadOnlyList<DmUnitSpendingBand> CopyDmUnitBands(IReadOnlyList<DmUnitSpendingBand> bands)
    {
        if (bands == null) return null;
        var copy = bands.ToArray();
        long? nextLower = 0;
        foreach (var band in copy)
        {
            if (band == null || nextLower == null || band.LowerMinor < nextLower.Value || band.Count < 0 ||
                band.UpperExclusiveMinor is long upper && upper <= band.LowerMinor) return null;
            nextLower = band.UpperExclusiveMinor;
        }
        return Array.AsReadOnly(copy);
    }

    private DmUnitCompanySnapshot BuildDmUnitCompanySnapshot(int month, DmUnitPlayerRiskPublication risk)
    {
        var view = new DmUnitCompanySnapshot(PlayerTechCompany);
        if (month <= 0 || KernelLastStatement is not { } row || row.Month != month) return view;
        view = new(PlayerTechCompany, month, "CNY", DmUnitMinor(row.Income), DmUnitMinor(row.Profit),
            DmUnitMinor(row.Receipts - row.Payments), row.CoverageBreach || row.StopLending ? DmUnitRisk.Warning : DmUnitRisk.Missing);
        var account = Industry.CompanyFinance?.GetValueOrDefault(0);
        if (account?.LastObserved == month)
        {
            if (account.Phase != CompanyFinancePhase.Healthy)
                view = view with { Risk = DmUnitRisk.Defaulted };
            else if (account.LendingSuspended)
                view = view with { Risk = DmUnitRisk.Warning };
        }
        // At the close boundary, the private bank/bond books can supply the next known installment.
        // On an intramonth restore these books may contain later commands, so use dated publications instead.
        if (GameMonth == month && SettledBusinessDays == _calendar.Start(month) && account?.LastObserved == month)
        {
            bool overdue = Loan.FirstDueExact > 0 || account.BondDue > 0;
            bool futureBankBill = Loan.HasActiveLoan && Loan.RemainingMonths > Loan.Installments.Count &&
                ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem);
            bool futureBondBill = account.Bonds.Any(bond => bond.Principal > 0 && bond.Months > 0 && bond.SignedMonth <= month);
            int? next = !account.Frozen && (futureBankBill || futureBondBill) ? month + 1 : null;
            view = view with
            {
                DebtCoverage = DmUnitCoverage.Partial,
                HasOverdueDebt = overdue ? true : null,
                NextBankOrBondDueMonth = next,
                HasUpcomingDebt = next != null ? true : null
            };
        }
        if (risk?.Month != month || !Enum.IsDefined(risk.Risk)) return view;
        return view with
        {
            Risk = risk.Risk == DmUnitRisk.Missing ? view.Risk : risk.Risk,
            RunwayMonth = risk.RunwayMonth >= month ? risk.RunwayMonth : null,
            HasUpcomingDebt = risk.HasUpcomingDebt ?? view.HasUpcomingDebt,
            DebtCoverage = risk.HasUpcomingDebt.HasValue ? DmUnitCoverage.Complete : view.DebtCoverage,
            NextDueMonth = risk.HasUpcomingDebt == true && risk.NextDueMonth >= month ? risk.NextDueMonth : null
        };
    }

    private static long? DmUnitMinor(double amount)
    {
        if (!double.IsFinite(amount) || amount < -1e17 || amount > 1e17) return null;
        decimal cents = decimal.Round((decimal)amount * 100m, 0, MidpointRounding.ToEven);
        return cents >= long.MinValue && cents <= long.MaxValue ? (long)cents : null;
    }
}
