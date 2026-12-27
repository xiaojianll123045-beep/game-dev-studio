using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public partial class GameManager
{
    private sealed record DmFirmFreezeRow(int Id, DmFirmUnitKey Key, DmFirmUnitLevel Level, int LastFocus);

    internal void FreezeDmFirmUnits(int month)
    {
        var enterprise = DynamicMarket.Enterprise;
        if (enterprise?.OpenMonth != month) throw new InvalidOperationException("Firm units require an open enterprise month");
        var previous = enterprise.Units;
        if (previous.Month == month) return;
        if (previous.Month >= month) throw new InvalidOperationException("Firm units must advance in time");

        var priorFocus = previous.Independent.Where(row => row.LastFocusMonth >= 0).ToDictionary(row => row.CompanyId);
        var studios = (_competitor?.Studios ?? []).Where(studio => studio.IsOperating)
            .GroupBy(studio => studio.Name, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var priorities = DmFirmFocusedRivals(month);
        var rows = new List<DmFirmFreezeRow>(Population.Active.Count);
        foreach (var company in Population.Active)
        {
            if (company.Id == 0)
            {
                if (!_gameOver) rows.Add(new(0, DmFirmKey(company, EconomicRegionCatalog.CanonicalEconomy(HomeEconomy),
                    _empMgr?.Employees.Count ?? 0), DmFirmUnitLevel.Player, month));
                continue;
            }
            if (!studios.TryGetValue(company.Name, out var studio)) continue;
            // Region-only old records are intentionally not mapped to a representative country.
            string region = company.RegisteredOffice?.Region;
            var registration = previous.RegisteredCountries.GetValueOrDefault(company.Id);
            string economy = registration?.Region == region ? registration?.Economy : null;
            var key = DmFirmKey(company, economy, studio.EmployeeCount);
            bool focus = priorities.Contains(company.Id) || company.Tier == CompetitorTier.Full ||
                company.InRestructuring || company.ParentId >= 0 || studio.IsListed || studio.IsAcquired ||
                ControlsCorporateStudio(studio) || studio.SeniorPayrollDue > 0 ||
                !float.IsFinite(studio.Money) || !float.IsFinite(studio.MonthlyStaffCost) ||
                RivalResearchAvailableCash(studio) <= (decimal)Math.Max(0, studio.MonthlyStaffCost) ||
                company.Founded >= month - 1 || company.Divisions.Count > 1;
            int lastFocus = focus ? month : priorFocus.GetValueOrDefault(company.Id)?.LastFocusMonth ?? -1;
            var level = lastFocus >= 0 && month - lastFocus < 3 ? DmFirmUnitLevel.Focus :
                key == null ? DmFirmUnitLevel.PendingCountry : DmFirmUnitLevel.Grouped;
            rows.Add(new(company.Id, key, level, level == DmFirmUnitLevel.Focus ? lastFocus : -1));
        }

        var countries = rows.Where(row => row.Key != null).GroupBy(row => row.Key.Economy, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new DmFirmCountryCount(group.Key, group.LongCount(), DmCountryUnits.NominalSize(group.LongCount())))
            .ToArray();
        var sizes = countries.ToDictionary(row => row.Economy, row => row.NominalSize, StringComparer.Ordinal);
        var units = new List<DmFirmUnit>();
        foreach (var group in rows.Where(row => row.Level == DmFirmUnitLevel.Grouped).GroupBy(row => row.Key)
            .OrderBy(group => group.Key.Economy, StringComparer.Ordinal).ThenBy(group => group.Key.Industry)
            .ThenBy(group => group.Key.SizeBand).ThenBy(group => group.Key.TechnologyBand))
        {
            long size = sizes[group.Key.Economy];
            int ordinal = 0;
            foreach (var members in group.Select(row => row.Id).Order().Chunk((int)Math.Min(int.MaxValue, size)))
                units.Add(new(group.Key, size, ordinal++, members.LongLength < size, members));
        }
        enterprise.Units = new()
        {
            Month = month, RegisteredCountries = previous.RegisteredCountries, Countries = countries, Units = units.ToArray(),
            Independent = rows.Where(row => row.Level != DmFirmUnitLevel.Grouped).OrderBy(row => row.Id)
                .Select(row => new DmFirmUnitFocus(row.Id, row.Level, row.Key, row.LastFocus)).ToArray()
        };
    }

    private static DmFirmUnitKey DmFirmKey(CompetitorLegalCompany company, string economy, int staff)
    {
        if (economy == null) return null;
        EmpireKind kind = PopulationDepartment(company.Asset);
        double technology = company.Divisions.Where(division => division.Kind == kind).Select(division => division.Knowledge)
            .DefaultIfEmpty().Max();
        // Currency is the existing domestic company ledger currency. Complex contracts remain independent.
        return new(economy, kind, staff < 10 ? 0 : staff < 50 ? 1 : staff < 250 ? 2 : 3,
            technology < 10 ? 0 : technology < 30 ? 1 : technology < 60 ? 2 : 3, "SIM");
    }

    private HashSet<int> DmFirmFocusedRivals(int month)
    {
        var result = Court.Companies.Where(row => IsDmCourtFocus(row.Value)).Select(row => row.Key).ToHashSet();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var license in DynamicMarket.Business.Licenses.Values.Where(row => row.End == DmBusinessEnd.None && row.EndMonth >= month))
        {
            names.Add(license.BuyerId);
            names.Add(license.Quote.VendorId);
        }
        foreach (var contract in DynamicMarket.Survey.Contracts.Values.Where(row => row.Status == DmSurveyContractStatus.Signed))
        {
            names.Add(contract.Buyer);
            names.Add(contract.Supplier);
        }
        foreach (string id in names)
        {
            if (id == null) continue;
            int companyId = id.StartsWith("studio/", StringComparison.Ordinal) ? Industry.CompanyRegister.Find(id[7..]) :
                int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? parsed : -1;
            if (companyId > 0) result.Add(companyId);
        }
        foreach (var firm in MarketRivals.Firms)
            if (firm.Manufacturing != null)
            {
                int id = Industry.CompanyRegister.Find(IndustryReplay.StudioKey(firm.Name));
                if (id > 0) result.Add(id);
            }
        return result;
    }

    private static bool IsDmCourtFocus(CompetitorWorkout account) =>
        account.Stage is CompetitorCourtStage.Divestment or CompetitorCourtStage.Court ||
        account.Stage == CompetitorCourtStage.Monitoring &&
        (account.Denials > 0 || account.CoverageBreach || account.TermLoan?.Due > 0 ||
         account.BankCalled && account.BankPayoff > 0 || account.TermLoan == null && account.BankPrincipal > 0);

    internal DmFirmUnitsView ReadDmFirmUnits()
    {
        var enterprise = HasIndustryCampaign ? DynamicMarket.Enterprise : null;
        if (enterprise?.Units is not { Month: >= 0 } units || units.Month > enterprise.LastCommittedMonth) return null;
        return new(units.Month, Array.AsReadOnly(units.Countries.ToArray()), Array.AsReadOnly(units.Independent.ToArray()),
            Array.AsReadOnly(units.Units.Select(unit => new DmFirmUnitView(unit.Key, unit.NominalSize, unit.Ordinal, unit.Remainder,
                Array.AsReadOnly(unit.Members.ToArray()))).ToArray()));
    }

    private void RecordDmFirmCountry(int companyId, string region, string economy, int month)
    {
        if (economy == null || DynamicMarket.Enterprise is not { } enterprise) return;
        if (enterprise.OpenMonth != month) throw new InvalidOperationException("Enterprise registration outside its closing month");
        var book = enterprise.Units;
        if (companyId <= 0 || EconomicRegionCatalog.ForEconomy(economy) != region ||
            EconomicRegionCatalog.CanonicalEconomy(economy) != economy)
            throw new InvalidOperationException("Invalid enterprise country registration");
        var registration = new DmFirmCountryRegistration(economy, region, month);
        if (!book.RegisteredCountries.TryAdd(companyId, registration) && book.RegisteredCountries[companyId] != registration)
            throw new InvalidOperationException("Conflicting enterprise domicile registration");
    }
}
