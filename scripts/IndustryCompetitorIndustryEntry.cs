using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal static string VentureAsset(EmpireKind kind) => kind switch {
        EmpireKind.Games => "studio", EmpireKind.Hardware => "hardware",
        EmpireKind.Engine => "lab", EmpireKind.OS => "os", EmpireKind.Fab => "foundry",
        EmpireKind.Cloud => "datacenter", EmpireKind.Store => "retail", EmpireKind.Legal => "pure_ip",
        EmpireKind.Software => "software", EmpireKind.AdvancedPackaging => "packaging",
        EmpireKind.ArchitectureLab => "architecture_lab", EmpireKind.Compiler => "compiler",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private bool VentureTechnologyReady(EmpireKind kind) => kind switch {
        EmpireKind.Cloud => CommercialInternetAvailable(),
        EmpireKind.Fab or EmpireKind.ArchitectureLab or EmpireKind.AdvancedPackaging => EquipmentMarketAvailable,
        EmpireKind.Compiler => PublishedCompilerAvailable,
        _ => true
    };

    // Only assign an existing, funded, uncommitted issuer. No new opening cash or staff.
    private void PlanOpeningIndustryEntry(HashSet<AIStudio> founders, HashSet<AIStudio> signedGames)
    {
        if (GameMonth != 0 || Population.ExchangeMigrated || OpeningSnapshot?.ServicesOnly == true) return;
        int seats = Population.OpeningSpecialistTarget - Population.Active.Count(c => c.Tier == CompetitorTier.Specialist);
        if (seats <= 0) return;
        int lead = FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty).MinProductionMonths;
        var teams = _competitor.OperatingStudios.Where(s => !founders.Contains(s) && !signedGames.Contains(s) &&
            s.FoundedMonth <= 0 && s.Releases.Count == 0 && s.EmployeeCount > 0 && !ControlsCorporateStudio(s) &&
            PopulationCompany(s.Name) == null && CanFundOpeningOffice(s, lead))
            .OrderBy(s => s.IsListed).ThenBy(s => CompetitorCompanyId(s.Name)).Take(seats).ToArray();
        var kinds = IndustryCompetitorPopulation.VentureKinds.Skip(2).Where(VentureTechnologyReady)
            .Where(k => !Population.Active.Any(c => c.Id > 0 && c.Divisions.Exists(d => d.Kind == k && d.Staff > 0)))
            .OrderBy(k => RivalDraw(MarketRivals.Seed, 0, "opening/venture/" + k, int.MaxValue)).ToList();
        foreach (var studio in teams) {
            if (kinds.Count == 0) break;
            var roster = Recruitment.Roster(studio.Name).ToArray();
            int index = kinds.FindIndex(k => roster.Length == 0 || roster.Any(p => p.Domain == AssetTalentDomain(k)));
            if (index < 0) continue;
            var kind = kinds[index];
            kinds.RemoveAt(index);
            AdmitPopulationCompany(CompetitorCompanyId(studio.Name), studio.Name, studio.FoundedMonth,
                CompetitorTier.Specialist, VentureAsset(kind));
        }
    }

    private HashSet<EmpireKind> StaffedVentureSectors()
    {
        var supply = new HashSet<EmpireKind>();
        foreach (var c in Population.Active) {
            if (c.Id <= 0 || c.InRestructuring || CourtFrozen(c.Id) || RivalStudio(c.Name) is not { IsOperating: true }) continue;
            foreach (var unit in c.Divisions) if (unit.Staff > 0) supply.Add(unit.Kind);
        }
        return supply;
    }

    internal static bool VentureDownstream(EmpireKind kind, HashSet<EmpireKind> supplied) => kind switch {
        EmpireKind.Fab or EmpireKind.ArchitectureLab => supplied.Contains(EmpireKind.Hardware),
        EmpireKind.AdvancedPackaging => supplied.Contains(EmpireKind.Fab),
        EmpireKind.Engine or EmpireKind.Store => supplied.Contains(EmpireKind.Games),
        EmpireKind.OS => supplied.Contains(EmpireKind.Hardware) || supplied.Contains(EmpireKind.Software),
        EmpireKind.Compiler => supplied.Contains(EmpireKind.OS) || supplied.Contains(EmpireKind.Engine),
        EmpireKind.Cloud => supplied.Contains(EmpireKind.Store) || supplied.Contains(EmpireKind.Software),
        EmpireKind.Software or EmpireKind.Legal => supplied.Count > 0,
        _ => false
    };

    private MonthlyGameTeam QuoteIndustryTeam(EmpireKind kind, string region, TalentApplicant[] people)
    {
        if (people.Length == 0 || kind != EmpireKind.Software && people.Length != PopRules.Founders ||
            people.Any(p => p.Salary <= 0)) return null;
        var office = new AIStudio().QuoteOffice(region, people.Length, GameMonth);
        int lead = Math.Max(3, FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty).MinProductionMonths);
        if (AssetTalentDomain(kind) == TalentMarketDomain.Hardware)
            lead = Math.Max(lead, IndustryHardwareDesign.LeadMonths(IndustryBid.Economy));
        decimal payroll = people.Sum(p => (decimal)p.Salary + (decimal)F19SocialInsurance(p.Salary, region, GameMonth));
        decimal admin = CompanyOperatingRules.AdministrativeCosts(people.Length, CurrentRegionalWageIndex(region),
            listed: false, restructuringMonths: 0);
        decimal cash = (decimal)office.MoveCost + (lead + 1m) * (payroll + admin + (decimal)office.AdditionalRent)
            + (decimal)CompetitorConfig.Value.Reserve(people.Length);
        return cash > 0 && cash <= PopRules.SeedCash ? new(people, office, (int)Math.Ceiling(cash)) : null;
    }
#if DEBUG
    internal string EcoEntryAudit()
    {
        if (!HasIndustryCampaign || !Population.ExchangeMigrated) throw new InvalidOperationException("Unbound exchange");
        var lookup = VentureApplicantIndex();
        foreach (string area in EconomicRegionCatalog.ActiveIds)
            foreach (var domain in Enum.GetValues<TalentMarketDomain>()) {
                var baseline = VentureApplicants(domain, area).Select(p => (p.Id, p.Salary));
                if (!baseline.SequenceEqual(VentureApplicants(domain, area, lookup).Select(p => (p.Id, p.Salary))))
                    throw new InvalidOperationException("Changed venture applicant order or wage");
            }
        PopulationInvestorClose[] original = [new(8, 80.5m), new(3, 80.5m), new(5, 20)];
        var indexed = new VentureSponsorBudgets();
        foreach (var investor in original) indexed.Add(investor, "NA", [VentureGames, 2]);
        indexed.Add(new(4, 1000), "EU", [VentureGames]);
        foreach (int amount in new[] { 81, 60, 60, 20, 20, 20, 1 }) {
            int expected = SelectPopulationInvestor(original, amount) ?? 0;
            var top = indexed.Largest(VentureGames, "NA");
            int actual = top.Available >= amount ? top.Id : 0;
            if (actual != expected || indexed.Largest(2, "NA") != top)
                throw new InvalidOperationException("Venture sponsor or wallet mismatch");
            if (actual > 0) indexed.Reserve(actual, amount);
            int pos = Array.FindIndex(original, p => p.Id == expected);
            if (pos >= 0) original[pos] = original[pos] with { Available = original[pos].Available - amount };
        }
        var signedAreas = new HashSet<(int, string)> { (VentureHardware, "NA") };
        var reserved = new HashSet<long> { 1, 2, 3, 4 };
        if (!VentureTeamAvailable(VentureHardware, "NA", [5, 6, 7, 8], signedAreas, reserved) ||
            VentureTeamAvailable(VentureHardware, "NA", [4, 6, 7, 8], signedAreas, reserved))
            throw new InvalidOperationException("Hardware team collision");
        var test = new HardwareVentureReservations();
        HardwareEntryClaim[] home = [new("NA", 4, 4, 60, 100)];
        if (!test.Fits(IndustryDevice.Home, home)) throw new InvalidOperationException("First claim failed");
        test.Reserve(IndustryDevice.Home, home);
        if (test.Fits(IndustryDevice.Home, [new("NA", 1, 4, 1, 100)]) ||
            !test.Fits(IndustryDevice.Home, [new("EU", 4, 4, 60, 100)]) ||
            !test.Fits(IndustryDevice.Desktop, [new("NA", 3, 3, 40, 100)]) ||
            test.Fits(IndustryDevice.Desktop, [new("NA", 3, 3, 41, 100)]))
            throw new InvalidOperationException("Invalid hardware reservation");
        var before = Population.Active.Select(c => (c.Id, c.Name, c.Asset, c.Founded)).ToArray();
        var founders = Population.OpeningFounders.ToArray();
        var signed = _competitor.UpcomingReleases.Select(q => q.studio.Name).ToHashSet(StringComparer.Ordinal);
        var orders = Population.VentureOrders.ToArray();
        var spent = Industry.F22EquityPoolSpent.ToArray();
        EnsureCompetitorPopulation();
        MigratePopulationExchange(restoringSave: true);
        if (!before.SequenceEqual(Population.Active.Select(c => (c.Id, c.Name, c.Asset, c.Founded))) ||
            !founders.SequenceEqual(Population.OpeningFounders) || !orders.SequenceEqual(Population.VentureOrders) ||
            !spent.SequenceEqual(Industry.F22EquityPoolSpent) || before.Select(x => x.Id).Distinct().Count() != before.Length ||
            before.Select(x => x.Name).Distinct().Count() != before.Length ||
            !signed.SetEquals(_competitor.UpcomingReleases.Select(q => q.studio.Name)))
            throw new InvalidOperationException("Rebinding changed the venture register");
        if (GameMonth == 0 && Population.Active.Any(c => c.Tier == CompetitorTier.Specialist &&
            (founders.Contains(c.Id) || signed.Contains(c.Name) && c.Asset != "studio")))
            throw new InvalidOperationException("Opening founder or signed studio reassigned");
        var kinds = IndustryCompetitorPopulation.VentureKinds;
        if (kinds.Distinct().Count() != Enum.GetValues<EmpireKind>().Length || kinds.Any(k => PopulationDepartment(VentureAsset(k)) != k) ||
            CanUseMonthlyVenturePool(13, 12, 2001, 2000, 2000) || CanUseMonthlyVenturePool(12, 12, 2000, 2000, 2001) ||
            !CanUseMonthlyVenturePool(12, 12, 2000, 2000, 2000)) throw new InvalidOperationException("Invalid venture contract");
        for (int s = 0; s < kinds.Length; s++) {
            string region = WorldOpening.RegionIds[0];
            var order = new CompetitorVentureOrder(-1, s, 12, PopRules.SeedCash) { MonthlyFunding = true,
                GameRegion = s == 0 ? region : null, HardwareRegion = s == 1 ? region : null, StartupRegion = s >= 2 ? region : null };
            string json = System.Text.Json.JsonSerializer.Serialize(order);
            if (System.Text.Json.JsonSerializer.Deserialize<CompetitorVentureOrder>(json) != order)
                throw new InvalidOperationException("Venture order lost on round trip");
        }
        return System.Text.Json.JsonSerializer.Serialize(new { GameMonth, Companies = before.Length, Founders = founders.Length,
            Signed = signed.Count, Orders = orders.Length, Sectors = kinds.Length, Rebind = true });
    }
#endif
}
