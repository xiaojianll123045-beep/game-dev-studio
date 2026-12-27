using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record VentureTeamContribution(int CompanyId, int Month, string Region, int Capital);

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<VentureTeamContribution> VentureTeamFunding { get; set; }
}

public partial class GameManager
{
    private const string VentureTeamSavingsPrefix = "external/team-savings/";
    private static string VentureTeamAccount(string region) => VentureTeamSavingsPrefix + region;

    // The frozen account is the balance after annual payroll, consumption and historical incorporations.
    // Monthly contributions spend that same regional balance and leave the historical snapshot intact.
    private static Dictionary<string, decimal> ReadVentureTeamSavings(IndustryCampaignData state)
    {
        var remaining = new Dictionary<string, decimal>(StringComparer.Ordinal);
        if (state.AnnualHistory?.Snapshot?.ExternalAccounts is { } accounts)
            foreach (var account in accounts)
                if (account.NetCash > 0 && account.Id.StartsWith(VentureTeamSavingsPrefix, StringComparison.Ordinal))
                {
                    string region = account.Id[VentureTeamSavingsPrefix.Length..];
                    if (EconomicRegionCatalog.IsActive(region)) remaining.Add(region, account.NetCash);
                }
        return remaining;
    }

    private Dictionary<string, decimal> AvailableVentureTeamSavings()
    {
        var remaining = ReadVentureTeamSavings(Industry);
        if (Industry.VentureTeamFunding is { } payments)
            foreach (var row in payments) remaining[row.Region] -= row.Capital;
        return remaining;
    }

    private static bool VentureTeamCanSelfFund(int sector) =>
        IndustryCompetitorPopulation.VentureKinds[sector] is EmpireKind.Games or EmpireKind.Software;

    private static void ValidateVentureTeamFunding(IndustryCampaignData state, int month)
    {
        bool IsTeamFunding(CompetitorLegalCompany company) => company.Funding is { InvestorId: > 0 } funding &&
            state.CompanyRegister.Companies[funding.InvestorId - 1].StartsWith(VentureTeamSavingsPrefix, StringComparison.Ordinal);
        if (state.VentureTeamFunding is not { } payments)
        {
            if (state.Population.Active.Any(IsTeamFunding)) throw new JsonException("Missing venture team savings journal");
            return;
        }
        var remaining = ReadVentureTeamSavings(state);
        var active = state.Population.Active.ToDictionary(row => row.Id);
        var archived = state.Population.Archive.ToDictionary(row => row.Id);
        var companies = new HashSet<int>();
        int priorMonth = 0;
        foreach (var row in payments)
        {
            if (row == null || row.Month < priorMonth || row.Month < 2 || row.Month > month || row.Capital <= 0 ||
                row.Region == null || !remaining.TryGetValue(row.Region, out decimal balance) || balance < row.Capital ||
                !companies.Add(row.CompanyId)) throw new JsonException("Invalid venture team savings contribution");
            int source = state.CompanyRegister.Find(VentureTeamAccount(row.Region));
            if (source <= 0 || active.GetValueOrDefault(row.CompanyId)?.Funding != new CompetitorFunding(source, row.Month, row.Capital) &&
                archived.GetValueOrDefault(row.CompanyId)?.Founded != row.Month)
                throw new JsonException("Missing venture team savings recipient");
            remaining[row.Region] = balance - row.Capital;
            priorMonth = row.Month;
        }
        foreach (var company in active.Values)
            if (IsTeamFunding(company) && !companies.Contains(company.Id))
                throw new JsonException("Unfunded venture team incorporation");
    }
}
