using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record EcoFoundryDemandCoverage(int Buyer, string Order, int Units)
{
    public string Design { get; init; }
}

public sealed record EcoFoundryLine(int Owner, string Site, int Units, int Ready, int Expires, decimal Paid)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EcoFoundryDemandCoverage Coverage { get; init; }

    internal bool Pending(int month) => Paid > 0 && Units > 0 && Ready > month && Expires > Ready;

    internal const int CrewSize = 8;
    internal static int StaffedUnits(int units, int staff) => (int)((long)Math.Clamp(staff, 0, CrewSize) * units / CrewSize);

    internal int Capacity(int month, int staff) => Paid > 0 && Units > 0 && Ready >= 0 && month >= Ready && month < Expires
        ? StaffedUnits(Units, staff) : 0;
}

public sealed partial class IndustryHardwareDevelopmentState
{
    public List<EcoFoundryLine> EcoFoundries { get; set; } = new();
    public int EcoFoundryClose { get; set; } = -1;
}

public partial class GameManager
{
    private int EcoFabStaff(int owner)
    {
        var c = PopulationById(owner);
        if (c == null || c.InRestructuring || CourtFrozen(owner) || RivalStudio(c.Name) is not { IsOperating: true } studio ||
            ControlsCorporateStudio(studio) || !CompetitorOperatesDepartment(owner, EmpireKind.Fab)) return 0;
        return Math.Min(studio.EmployeeCount, c.Divisions.Find(d => d.Kind == EmpireKind.Fab)?.Staff ?? 0);
    }

    private IEnumerable<(EcoFoundryLine Line, int Units)> AllocateEcoFoundryCapacity(int month,
        IReadOnlySet<string> availableSites, EcoFoundryLine proposed = null, int? owner = null)
    {
        IEnumerable<EcoFoundryLine> lines = HardwareDevelopment.EcoFoundries;
        if (proposed != null) lines = lines.Append(proposed);
        if (owner is int ownerId) lines = lines.Where(line => line?.Owner == ownerId);
        var remaining = new Dictionary<int, int>();
        // OrderBy is stable. The saved list order breaks ties, and an unbuilt proposal comes last at its Ready month.
        foreach (var line in lines.Where(line => line is { Owner: > 0, Paid: > 0, Units: > 0, Ready: >= 0 } &&
            line.Ready <= month && month < line.Expires && availableSites.Contains(line.Site)).OrderBy(line => line.Ready)) {
            if (!remaining.TryGetValue(line.Owner, out int staff)) staff = Math.Max(0, EcoFabStaff(line.Owner));
            int crew = Math.Min(staff, EcoFoundryLine.CrewSize);
            remaining[line.Owner] = staff - crew;
            yield return (line, line.Capacity(month, crew));
        }
    }

    private HashSet<string> AvailableEcoFoundrySites() => FoundryMarketRules.Config.Value.Available(WorldTechnology.IsAvailable)
        .Select(site => site.Id).ToHashSet(StringComparer.Ordinal);

    private int EcoLineUnits(EcoFoundryLine line) => AllocateEcoFoundryCapacity(GameMonth, AvailableEcoFoundrySites(), owner: line.Owner)
        .FirstOrDefault(row => ReferenceEquals(row.Line, line)).Units;

    // Read-only approval quote. Use the existing roster and funded lines active at the proposed opening.
    internal int PreviewEcoFoundryCommissioningUnits(int owner, string site, int units, int readyMonth) =>
        PreviewEcoFoundryCommissioningUnits(owner, site, units, readyMonth, AvailableEcoFoundrySites());

    private int PreviewEcoFoundryCommissioningUnits(int owner, string site, int units, int readyMonth,
        IReadOnlySet<string> availableSites)
    {
        if (!HasIndustryCampaign || readyMonth < GameMonth) return 0;
        var proposed = new EcoFoundryLine(owner, site, units, readyMonth, int.MaxValue, 1m);
        return AllocateEcoFoundryCapacity(readyMonth, availableSites, proposed, owner: owner)
            .FirstOrDefault(row => ReferenceEquals(row.Line, proposed)).Units;
    }

    partial void RunEcoDeviceSettlementProbe();

#if DEBUG
    private string _ecoFoundryFirstRejection;
#endif

    [System.Diagnostics.Conditional("DEBUG")]
    private void NoteEcoFoundryRejection(string reason)
    {
#if DEBUG
        _ecoFoundryFirstRejection ??= reason;
#endif
    }

    private void EcoFoundryRecoveryMonth()
    {
        if (!HasIndustryCampaign || HardwareDevelopment.EcoFoundryClose >= GameMonth) return;
        HardwareDevelopment.EcoFoundryClose = GameMonth;
        RunEcoDeviceSettlementProbe();
        HardwareDevelopment.EcoFoundries.RemoveAll(line => line == null || line.Expires <= GameMonth);

        var pressure = HardwareDevelopment.ReadPriorFoundryInquiryPressure(GameMonth);
        var sites = FoundryMarketRules.Config.Value.Available(WorldTechnology.IsAvailable)
            .ToDictionary(site => site.Id, StringComparer.Ordinal);
        var proposals = FreezeEcoFoundryProposals(pressure, sites);
#if DEBUG
        EcoFoundryProposalsFrozen?.Invoke(GameMonth, proposals);
        var reviewCounts = Godot.OS.GetEnvironment("GDT_DM_FOUNDRY_INQUIRIES") == "1"
            ? new Dictionary<(string Type, string Result), int>() : null;
        int reviewed = 0;
#endif
        foreach (var proposal in proposals) {
#if DEBUG
            _ecoFoundryFirstRejection = null;
#endif
            var line = ReviewEcoFoundryProposal(proposal, sites[proposal.Site]);
#if DEBUG
            if (reviewCounts != null) {
                var key = (proposal.Owner == 0 ? "startup" : "incumbent",
                    line != null ? "approved" : _ecoFoundryFirstRejection ?? "unclassified");
                reviewCounts[key] = reviewCounts.GetValueOrDefault(key) + 1;
                reviewed++;
            }
            EcoFoundryProposalReviewed?.Invoke(GameMonth, proposal, line);
#endif
        }
#if DEBUG
        if (reviewCounts != null) {
            var counts = reviewCounts.OrderBy(row => row.Key.Type, StringComparer.Ordinal)
                .ThenBy(row => row.Key.Result, StringComparer.Ordinal)
                .Select(row => $"{row.Key.Type}/{row.Key.Result}={row.Value}");
            Godot.GD.Print($"FOUNDRY_APPROVAL month={GameMonth} proposals={proposals.Length} reviewed={reviewed} " +
                $"classified={reviewCounts.Values.Sum()} {string.Join(" ", counts)}");
        }
#endif
    }

    private ImmutableArray<EcoFoundryProposal> FreezeEcoFoundryProposals(FoundryInquiryPressureSnapshot pressure,
        Dictionary<string, RegionalFoundry> sites)
    {
        if (pressure == null || pressure.ObservedMonth != GameMonth - 1 ||
            !VentureTechnologyReady(EmpireKind.Fab)) return [];

        // Choose a single advertised bucket for each location. The bands are signals, never unit forecasts.
        var opportunities = pressure.Rows.Where(row => row.HighUtilization && row.VolumeBand > 0 &&
                sites.TryGetValue(row.Site, out var site) && B08FoundryNodeCapacity(site, row.Process) > 0)
            .OrderByDescending(row => row.VolumeBand).ThenBy(row => row.Site, StringComparer.Ordinal)
            .ThenBy(row => row.Process).ToLookup(row => sites[row.Site].Region, StringComparer.Ordinal);
        var proposals = new List<EcoFoundryProposal>();
        var availableSites = sites.Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var company in Population.Active.Where(company => company.Id > 0).OrderBy(company => company.Id)) {
            if (!CanProposeEcoFoundryBuild(company, out _, out _) || HasOwnEcoFoundryBuild(company.Id, availableSites)) continue;
            string hub = company.Divisions.Find(division => division.Kind == EmpireKind.Fab)?.Hub;
            var row = opportunities[hub].FirstOrDefault();
            if (row == null) continue;
            int units = EcoFoundryNewLineUnits(sites[row.Site]);
            if (PreviewEcoFoundryCommissioningUnits(company.Id, row.Site, units, GameMonth + EcoFoundryBuildMonths, availableSites) > 0)
                proposals.Add(new(pressure.ObservedMonth, row.Site, row.Process, row.VolumeBand, company.Id, [], units));
        }

        if (!GlobalSettings.MultiplayerCareerSaves && opportunities.Count > 0) {
            var domain = AssetTalentDomain(EmpireKind.Fab);
            var applicants = VentureApplicantIndex();
            foreach (var local in opportunities.OrderBy(group => group.Key, StringComparer.Ordinal)) {
                var row = local.First();
                int units = EcoFoundryNewLineUnits(sites[row.Site]);
                if (EcoFoundryLine.StaffedUnits(units, PopRules.Founders) <= 0) continue;
                foreach (var team in VentureRankedApplicants(applicants[(domain, local.Key)], local.Key).Chunk(PopRules.Founders)) {
                    if (team.Length != PopRules.Founders || !CanHireVentureFounders(team)) continue;
                    proposals.Add(new(pressure.ObservedMonth, row.Site, row.Process, row.VolumeBand, 0,
                        team.Select(person => person.Id).Order().ToImmutableArray(), units));
                }
            }
        }
        // Founder teams are disjoint in the frozen local pool, so the first ID orders entire teams unambiguously.
        return proposals.OrderBy(proposal => proposal.Site, StringComparer.Ordinal)
            .ThenBy(proposal => proposal.Owner == 0).ThenBy(proposal => proposal.Owner)
            .ThenBy(proposal => proposal.FounderIds.IsEmpty ? 0L : proposal.FounderIds[0])
            .ThenBy(proposal => proposal.Process).ToImmutableArray();
    }

    private bool HasOwnEcoFoundryBuild(int owner, IReadOnlySet<string> availableSites) =>
        HardwareDevelopment.EcoFoundries.Any(line => line?.Owner == owner && availableSites.Contains(line.Site) && line.Pending(GameMonth));

    private bool CanProposeEcoFoundryBuild(CompetitorLegalCompany company, out AIStudio studio, out int staff)
    {
        studio = company == null ? null : RivalStudio(company.Name);
        staff = studio == null ? 0 : EcoFabStaff(company.Id);
        return staff > 0 && !studio.IsAcquired && FindRivalFirm(company.Name) is not { Parent.Length: > 0 } &&
            FindRivalFirm(company.Name)?.Manufacturing == null;
    }

    private static int EcoFoundryNewLineUnits(RegionalFoundry site) => Math.Clamp(site.MonthlyUnits / 5, 1, 500);

    private EcoFoundryLine ReviewEcoFoundryProposal(EcoFoundryProposal proposal, RegionalFoundry site)
    {
        if (!VentureTechnologyReady(EmpireKind.Fab)) {
            NoteEcoFoundryRejection("fab_technology_unavailable");
            return null;
        }
        if (proposal.Site != site.Id || B08FoundryNodeCapacity(site, proposal.Process) <= 0) {
            NoteEcoFoundryRejection("site_or_process_unavailable");
            return null;
        }
        if (proposal.Owner == 0) {
            var quote = QuoteEcoFoundryEntry(site, proposal);
            return quote == null ? null : CommitEcoFoundryEntry(site, quote);
        }

        var company = PopulationById(proposal.Owner);
        var availableSites = AvailableEcoFoundrySites();
        if (!CanProposeEcoFoundryBuild(company, out var studio, out int staff)) {
            NoteEcoFoundryRejection("incumbent_ineligible");
            return null;
        }
        if (company.Divisions.Find(division => division.Kind == EmpireKind.Fab)?.Hub != site.Region) {
            NoteEcoFoundryRejection("fab_hub_mismatch");
            return null;
        }
        if (HasOwnEcoFoundryBuild(proposal.Owner, availableSites)) {
            NoteEcoFoundryRejection("own_build_pending");
            return null;
        }

        int addedEffectiveUnits = PreviewEcoFoundryCommissioningUnits(
            proposal.Owner, site.Id, proposal.Units, GameMonth + EcoFoundryBuildMonths, availableSites);
        if (addedEffectiveUnits <= 0) {
            NoteEcoFoundryRejection("zero_commissioning_capacity");
            return null;
        }

        decimal cost = (decimal)IndustryHardwareFactory.LinePrice(0, 1);
        // This expansion uses the existing Fab crew at its current hub. Its ongoing costs belong to the liquidity reserve.
        if (!EcoFoundryInvestmentPaysBack(proposal, addedEffectiveUnits, cost, movingCost: 0m,
            constructionOperatingCost: 0m, monthlyIncrementalOperatingCost: 0m)) return null;
        decimal reserve = EcoFoundryOperatingMonths * ((decimal)studio.MonthlyStaffCost + RivalCompanyAdministration(studio)) +
            (decimal)CompetitorConfig.Value.Reserve(staff) + (decimal)studio.StaffPayable + RivalResearchDebtDue(studio);
        if (studio.Wallet.Available < cost + reserve) {
            NoteEcoFoundryRejection("incumbent_wallet_shortfall");
            return null;
        }
        studio.PostCash(-(double)cost, StudioCashKind.Investment, "eco-foundry/" + site.Id, exact: -cost);
        return RecordEcoFoundryBuild(proposal.Owner, site.Id, proposal.Units, cost);
    }

    private EcoFoundryLine RecordEcoFoundryBuild(int owner, string site, int units, decimal cost)
    {
        var line = new EcoFoundryLine(owner, site, units, GameMonth + EcoFoundryBuildMonths, GameMonth + 100, cost);
        HardwareDevelopment.EcoFoundries.Add(line);
        return line;
    }

    private void EcoPayFoundryOperators(RegionalFoundry supplier, decimal paid)
    {
        if (paid <= 0 || supplier.MonthlyUnits <= 0) return;
        ObserveDmFoundryOwnCapacity(supplier);
        if (supplier.EcoCapacity.IsDefaultOrEmpty) return;
        foreach (var (line, units) in supplier.EcoCapacity) {
            // The regional operator retains material, logistics and base-factory proceeds.
            decimal fee = decimal.Floor(paid * units / supplier.MonthlyUnits * .25m * 100m) / 100m;
            if (fee > 0 && PopulationById(line.Owner) is { } company && RivalStudio(company.Name) is { } studio) {
                studio.PostCash((double)fee, StudioCashKind.Contract, "eco-foundry/" + supplier.Id, exact: fee);
                RecordDmFoundryOwnPayout(supplier.Id, line.Owner, fee);
            }
        }
    }
}
