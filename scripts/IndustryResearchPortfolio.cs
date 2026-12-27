using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using ResearchPortfolio;

internal sealed record PortfolioLabor(int CloseMonth, ImmutableArray<LeadAssignment> Assignments,
    ImmutableArray<LeadView> Leads, ImmutableArray<Worker> Hours,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<ResearchOrganizationSeat> Organization = default);
internal sealed record PortfolioBook(ResearchPolicy Policy, LegacyFunding Migration, PortfolioLabor Labor,
    ImmutableArray<ResearchClose> Closed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ImmutableSortedDictionary<string,Ratio> OsCredits = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ImmutableSortedDictionary<string,Ratio> DeliveryCredit = null,
    bool UnstaffedPlanNoticeShown = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ImmutableSortedDictionary<string, ResearchTargetChoice> Targets = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ImmutableSortedDictionary<string, double> CoolingCredits = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ResearchOrganizationHistory Organization = null);
internal sealed record ResearchTargetChoice(string Priority, ImmutableSortedSet<string> Excluded);

public partial class IndustryCampaignData
{
    internal PortfolioBook Portfolio { get; set; }

    internal ImmutableSortedDictionary<int, ResearchPolicy> AiResearchPolicies { get; set; } = ImmutableSortedDictionary<int, ResearchPolicy>.Empty;

    internal void ReadAiPolicySection(System.IO.Stream source) =>
        AiResearchPolicies = JsonSerializer.Deserialize<ImmutableSortedDictionary<int, ResearchPolicy>>(source, PortfolioRules.ReadOptions)
            ?? throw new JsonException("Missing AI research portfolio book.");

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? AiResearchPortfolioBook
    {
        get => AiResearchPolicies.Count == 0 ? null : JsonSerializer.SerializeToElement(AiResearchPolicies);
        set => AiResearchPolicies = value.HasValue
            ? value.Value.Deserialize<ImmutableSortedDictionary<int, ResearchPolicy>>(PortfolioRules.ReadOptions)
                ?? throw new JsonException("Missing AI research portfolio book.")
            : ImmutableSortedDictionary<int, ResearchPolicy>.Empty;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? ResearchPortfolioBook
    {
        get => Portfolio == null ? null : JsonSerializer.SerializeToElement(Portfolio);
        set => Portfolio = value.HasValue ? value.Value.Deserialize<PortfolioBook>(PortfolioRules.ReadOptions) : null;
    }
}

public partial class GameManager
{
    private const string PortfolioArchitecture = "processor_architecture", PortfolioProcess = "process_technology",
        PortfolioTools = "compilers_and_development_tools", PortfolioOs = "operating_systems";
    private IndustryCampaignData _researchNotesCareer;
    private static readonly Lazy<PortfolioRules> PortfolioConfig = new(() => PortfolioRules.Read(
        Godot.FileAccess.GetFileAsString("res://scripts/research_portfolio/portfolio_rules.json")));
    private static PortfolioRules ResearchRules => PortfolioConfig.Value;
    private static string PortfolioDomain(string bucket) => bucket switch {
        "architecture" => PortfolioArchitecture, "process" => PortfolioProcess, "compiler" => PortfolioTools,
        _ => throw new ArgumentOutOfRangeException(nameof(bucket))
    };
    internal static double ResearchNumber(Ratio value) => (double)value.Numerator / (double)value.Denominator;
    private static Ratio ResearchFraction(double value)
    {
        if (!double.IsFinite(value) || value <= 0) return Ratio.Zero;
        return ParseResearchDecimal(value.ToString("0.######", CultureInfo.InvariantCulture));
    }
    private static Ratio ParseResearchDecimal(string input)
    {
        string[] pieces = input.Trim().Split('.');
        if (pieces.Length > 2 || pieces[0].Length > 31 || (pieces.Length == 2 && pieces[1].Length is < 1 or > 12)) return null;
        string digits = string.Concat(pieces);
        return BigInteger.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? new Ratio(n, pieces.Length == 1 ? 1 : BigInteger.Pow(10, pieces[1].Length)) : null;
    }
    private static PortfolioBook CreateResearchPortfolio(int close)
    {
        var share = Ratio.One / ResearchRules.DomainIds.Length;
        var policy = new ResearchPolicy(0, Math.Max(1, close), BudgetMode.Fixed, 0, Ratio.Zero,
            [.. ResearchRules.DomainIds.Select(id => new DomainShare(id, share))], []);
        return new(policy, null, null, []);
    }

    private static PortfolioBook ConvertResearchPortfolio(JsonElement oldTech, int close)
    {
        // One-shot compatibility boundary for saves that predate ResearchPortfolioBook.
        var read = LegacyPortfolioReader.Read(null, oldTech, TechRoadmap.FundingLevels, 0, close, ResearchRules);
        return new(read.Policy, read.Legacy, null, []);
    }
    private static void ReadResearchPortfolio(IndustryCampaignData state, JsonElement campaign, int month)
    {
        ValidateAiResearchPortfolios(state, month);
        if (!campaign.TryGetProperty(nameof(state.ResearchPortfolioBook), out _)) {
            JsonElement old = campaign.TryGetProperty(nameof(state.Technology), out var raw) ? raw : JsonSerializer.SerializeToElement(state.Technology);
            state.Portfolio = ConvertResearchPortfolio(old, month + 1);
            return;
        }
        var b = state.Portfolio ?? throw new JsonException("Null research portfolio book.");
        if (b.Policy == null || b.Policy.CompanyId != 0 || b.Policy.EffectiveCloseMonth > month + 1 || b.Closed.IsDefault ||
            b.Closed.Length > 36 || b.Closed.Any(c => c == null || c.CompanyId != 0 || c.CloseMonth < 1 ||
                c.CloseMonth > state.Technology.LastSettledMonth || c.Quote == null || c.PortfolioPaid < 0 ||
                c.PortfolioPaid > c.Quote.Payable || c.Domains.IsDefault || c.Leads.IsDefault || c.Workers.IsDefault || c.Grants.IsDefault ||
                c.Domains.Length != ResearchRules.DomainIds.Length ||
                !c.Domains.Select(row => row?.DomainId).Order(StringComparer.Ordinal).SequenceEqual(ResearchRules.DomainIds.Order(StringComparer.Ordinal)) ||
                c.Domains.Any(row => row.PortfolioPaid < 0 || row.GrantPaid == null || row.ResearchHours == null || row.Capacity == null || row.EffectiveInvestment == null) ||
                c.Domains.Aggregate(BigInteger.Zero, (sum, row) => sum + row.PortfolioPaid) != c.PortfolioPaid) ||
            b.Closed.Zip(b.Closed.Skip(1)).Any(pair => pair.First.CloseMonth >= pair.Second.CloseMonth)) throw new JsonException("Invalid research portfolio book.");
        ResearchRules.CheckPolicy(b.Policy);
        if (b.Targets?.Any(entry => !ResearchRules.DomainIds.Contains(entry.Key) || entry.Value?.Excluded == null ||
                entry.Value.Priority != null && entry.Value.Excluded.Contains(entry.Value.Priority)) == true ||
            b.CoolingCredits?.Values.Any(value => !double.IsFinite(value) || value < 0) == true)
            throw new JsonException("Invalid research target settings or cooling credit.");
        if (b.OsCredits != null && b.OsCredits.Keys.Any(id => !HardwareEngineeringBalance.Nodes.Value.Any(node => node.Id == id)))
            throw new JsonException("Unknown OS research credit target.");
        if (b.DeliveryCredit != null && b.DeliveryCredit.Any(row => string.IsNullOrWhiteSpace(row.Key) || row.Value.CompareTo(Ratio.One) >= 0))
            throw new JsonException("Invalid subsidiary delivery credit.");
        ResearchOrganization.ValidateHistory(b.Organization, ResearchRules.DomainIds, state.Technology.LastSettledMonth);
        if (b.Organization is { } history)
        {
            var close = b.Closed.FirstOrDefault(c => c.CloseMonth == history.CloseMonth);
            if (close != null)
            {
                var booked = history.Seats.ToLookup(s => s.DomainId, StringComparer.Ordinal);
                if (close.Domains.Any(row => booked[row.DomainId].Aggregate(Ratio.Zero, (sum, seat) => sum + seat.ObservedHours)
                    .CompareTo(row.ResearchHours) != 0)) throw new JsonException("Research organization history disagrees with the posted hours.");
            }
            else if (b.Closed.IsEmpty || history.CloseMonth > b.Closed[^1].CloseMonth - 36)
                throw new JsonException("Unsettled research organization history.");
            state.Portfolio = b = b with { Organization = history with { Debt = history.Debt.WithComparers(StringComparer.Ordinal) } };
        }
        if (b.Labor is not {} labor) return;
        if (labor.CloseMonth != month + 1 || labor.Hours.IsDefault || labor.Leads.IsDefault || labor.Assignments.IsDefault)
            throw new JsonException("Invalid locked research labor period.");
        var locked = b.Policy with { EffectiveCloseMonth = labor.CloseMonth, Assignments = labor.Assignments };
        PortfolioMath.Evaluate(ResearchRules, locked, new(0, labor.CloseMonth, null, 0, labor.Hours, labor.Leads), 0, []);
        if (!labor.Organization.IsDefault)
        {
            ResearchOrganization.ValidateSeats(labor.Organization, ResearchRules.DomainIds);
            var expected = ResearchOrganization.Bookings(labor.Assignments, labor.Leads).ToArray();
            if (expected.Length != labor.Organization.Length || !expected.Zip(labor.Organization).All(p =>
                p.First.Domain == p.Second.DomainId && p.First.Worker == p.Second.WorkerId && p.First.Share.CompareTo(p.Second.Share) == 0))
                throw new JsonException("Research organization seats do not match the locked work bookings.");
        }
    }
    private PortfolioBook ReadCurrentPortfolio() => Industry.Portfolio ?? CreateResearchPortfolio(GameMonth + 1);

    private bool TryCheckResearchPlan(ResearchPolicy policy, int quotedMonth, out string[] unstaffed)
    {
        unstaffed = [];
        if (!HasIndustryCampaign || _gameOver || _closingMonth || ModDecisionReadOnly || quotedMonth != GameMonth || policy?.CompanyId != 0) return false;
        if (policy.Assignments.IsDefault || policy.Assignments.Any(a => a == null)) return false;
        policy = policy with { EffectiveCloseMonth = GameMonth + 1 };
        try {
            // Check the saved future assignment against the current owners and overlapping headcount.
            ResearchRules.CheckPolicy(policy);
            var roster = CapturePortfolioLabor(GameMonth + 1, policy.Assignments);
            var next = ResearchInput(roster, initialHours: true);
            var preview = PortfolioMath.PreviewStaffed(ResearchRules, policy, next with { SpendableCash = 0 }, []);
            unstaffed = UnstaffedResearchDomains(policy, preview);
        }
        catch (Exception e) when (e is InvalidDataException or OverflowException) { return false; }
        return true;
    }
    private static string[] UnstaffedResearchDomains(ResearchPolicy policy, ResearchClose close)
    {
        var weighted = policy.Domains.Where(d => d.Share.Numerator.Sign > 0).ToArray();
        return weighted.Any(d => close.Domains.Any(row => row.DomainId == d.DomainId && row.HasActiveLead))
            ? [] : weighted.Select(d => d.DomainId).ToArray();
    }

    internal bool TrySetResearchPortfolio(ResearchPolicy policy, int quotedMonth)
    {
        if (!TryCheckResearchPlan(policy, quotedMonth, out _)) return false;
        Industry.Portfolio = ReadCurrentPortfolio() with
        {
            Policy = policy with { EffectiveCloseMonth = GameMonth + 1 }, UnstaffedPlanNoticeShown = true
        };
        return true;
    }
    private void ChangeLegacyResearchAllocation(string area, bool selected)
    {
        var plan = ReadCurrentPortfolio().Policy;
        string target = PortfolioDomain(area);
        var existing = plan.Domains.First(share => share.DomainId == target).Share;
        if (!selected && (existing.CompareTo(Ratio.Zero) == 0 || existing.CompareTo(Ratio.One) == 0)) return;
        var shares = plan.Domains.Select(share => share with { Share = selected
            ? (share.DomainId == target ? Ratio.One : Ratio.Zero)
            : (share.DomainId == target ? Ratio.Zero : share.Share / (Ratio.One - existing)) });
        TrySetResearchPortfolio(plan with { Domains = [..shares] }, GameMonth);
    }
    private static LeadId PortfolioTeam(Team team) => new("team", team.DesktopId);
    private static LeadId PortfolioDivision(EmpireKind kind) => new("division", kind.ToString());
    private static LeadId PortfolioSubsidiary(int company) => new("subsidiary", company.ToString(CultureInfo.InvariantCulture));
    private static string PortfolioWorker(Employee employee) => employee.Id.ToString(CultureInfo.InvariantCulture);
    private static string PortfolioPool(LeadId id) => id.Kind + "/" + id.Id;
    private IEnumerable<(string Id, string Name, int Staff, Ability Factors)> DlcResearchRoster()
    {
        if (CorporateDlc is not {} dlc || !dlc.HasMethod("research_studio_roster")) yield break;
        foreach (var value in dlc.Call("research_studio_roster").AsGodotArray()) {
            var row=value.AsGodotDictionary();
            Ratio Factor(string key, double missing) => ResearchFraction(row.TryGetValue(key, out var value) &&
                value.VariantType is Godot.Variant.Type.Float or Godot.Variant.Type.Int && double.IsFinite(value.AsDouble()) &&
                value.AsDouble() >= 0 ? value.AsDouble() : missing);
            string hub = row.TryGetValue("region", out var region) ? region.AsString() : HomeRegion;
            yield return (row["id"].AsString(), row["name"].AsString(), row["staff"].AsInt32(), new(
                Factor("skill", 1), Factor("lab", 1), Factor("computer", WorkRules.Value.NeutralDevice),
                Factor("trait", 1), ResearchRegionCapacity(hub)));
        }
    }
    private IEnumerable<(LeadId Id, string Title)> ResearchLeadChoices()
    {
        foreach (var team in _teamMgr.Teams.Where(t => t.Members.Count > 0).OrderBy(t => t.DesktopId, StringComparer.Ordinal))
            yield return (PortfolioTeam(team), team.Name);
        foreach (var division in Empire.Divisions.OrderBy(d => d.Kind))
            yield return (PortfolioDivision(division.Kind), EmpireName(division.Kind));
        foreach (var studio in DlcResearchRoster()) yield return (new("corporate_subsidiary",studio.Id),studio.Name);
        if (_competitor != null)
            foreach (var studio in _competitor.Studios.Where(ControlsCorporateStudio)) {
                int id = Industry.CompanyRegister.Find(IndustryReplay.StudioKey(studio.Name));
                if (id > 0) yield return (PortfolioSubsidiary(id), studio.Name);
            }
    }
    private PortfolioLabor CapturePortfolioLabor(int close, ImmutableArray<LeadAssignment> assignments)
    {
        var leads = ImmutableArray.CreateBuilder<LeadView>();
        var workers = new SortedDictionary<string, Worker>(StringComparer.Ordinal);
        foreach (var id in assignments.Select(a => a.Lead).Distinct().OrderBy(l => l.Kind, StringComparer.Ordinal).ThenBy(l => l.Id, StringComparer.Ordinal)) {
            if (id.Kind == "team" && _teamMgr.Teams.FirstOrDefault(t => t.DesktopId == id.Id && t.Members.Count > 0) is {} team) {
                var staff = team.Members.OrderBy(m => m.Id).ToArray();
                foreach (var member in staff) workers.TryAdd(PortfolioWorker(member), new(PortfolioWorker(member), Ratio.Zero));
                leads.Add(new(0,id,[..staff.Select(PortfolioWorker)],new(
                    ResearchFraction(staff.Select(e => e.Skills.TryGetValue(SkillType.Program,out var value) ? (double)value.Efficiency : .5d).DefaultIfEmpty().Average()),
                    ResearchFraction(1 + staff.Select(e=>WorkplaceSiteStats(_workplace?.People.GetValueOrDefault(e.Id)?.Campus??1).Lab).DefaultIfEmpty().Average()), ResearchFraction(staff.Select(WorkplaceResearchRate).DefaultIfEmpty().Average()),
                    ResearchFraction(staff.Select(e => (double)e.GetTraitEfficiencyMod()).DefaultIfEmpty().Average()), ResearchFraction(staff.Select(e=>EmpireRules.Value.Regions.First(r=>r.Id==WorkRegion(_workplace?.People.GetValueOrDefault(e.Id)?.Campus??1)).Labor).DefaultIfEmpty(1).Average()))));
            }
            else if (id.Kind == "division" && Enum.TryParse<EmpireKind>(id.Id, out var kind) && Empire.Find(kind) is { Staff: > 0 } division) {
                string pool = PortfolioPool(id);
                workers.Add(pool, new(pool, Ratio.Zero));
                leads.Add(new(0, id, [pool], DivisionPortfolioAbility(division)));
            }
            else if (id.Kind == "corporate_subsidiary" && DlcResearchRoster().FirstOrDefault(r => r.Id == id.Id) is { Staff: > 0 } roster) {
                string pool = PortfolioPool(id);
                workers.Add(pool, new(pool, Ratio.Zero));
                leads.Add(new(0, id, [pool], roster.Factors));
            }
            else if (id.Kind == "subsidiary" && PortfolioControlledStudio(id) is { EmployeeCount: > 0 } studio) {
                string pool = PortfolioPool(id);
                workers.Add(pool, new(pool, Ratio.Zero));
                var company = PopulationById(int.Parse(id.Id, CultureInfo.InvariantCulture));
                leads.Add(new(0, id, [pool], SubsidiaryPortfolioAbility(company, studio)));
            }
        }
        var frozenLeads = leads.ToImmutable();
        if (frozenLeads.IsEmpty) return new(close, assignments, frozenLeads, [], []);
        var people = _empMgr.Employees.ToDictionary(PortfolioWorker, StringComparer.Ordinal);
        var seats = ResearchOrganization.Bookings(assignments, frozenLeads).Select(row => new ResearchOrganizationSeat(
            row.Domain, row.Worker, row.Share, people.TryGetValue(row.Worker, out var person)
                ? ResearchEmployeeFit(person, row.Domain) : ResearchPoolFit(row.Worker, row.Domain)));
        return new(close, assignments, frozenLeads, [..workers.Values], [..seats]);
    }
    // Role fit is a domain-specific measure, distinct from the portfolio's general lab/device/skill factors.
    private static int ResearchEmployeeFit(Employee employee, string domain)
    {
        var (primary, secondary) = domain switch
        {
            "processor_architecture" => (TalentAbility.Microarchitecture, TalentAbility.InstructionSet),
            "process_technology" or "semiconductor_manufacturing_equipment" => (TalentAbility.ProcessYield, TalentAbility.HardwareValidation),
            "packaging_and_integration" or "memory_and_storage" or "battery_and_power" or "cooling" => (TalentAbility.BoardSystems, TalentAbility.HardwareValidation),
            "display_and_graphics" or "input_devices" => (TalentAbility.InterfacesGraphics, TalentAbility.DriverFirmware),
            "audio" => (TalentAbility.Audio, TalentAbility.DriverFirmware),
            "wired_networking" or "wireless_networking" => (TalentAbility.Protocols, TalentAbility.Network),
            PortfolioTools => (TalentAbility.Compiler, TalentAbility.LanguageDesign),
            PortfolioOs => (TalentAbility.Kernel, TalentAbility.DriverFirmware),
            "artificial_intelligence" => (TalentAbility.AI, TalentAbility.Program),
            "security" => (TalentAbility.DataSecurity, TalentAbility.SoftwareArchitecture),
            "cloud_and_virtualization" => (TalentAbility.SoftwareArchitecture, TalentAbility.Kernel),
            "game_genres_and_themes" => (TalentAbility.Planning, TalentAbility.Interaction),
            _ => (TalentAbility.SoftwareArchitecture, TalentAbility.Program)
        };
        double lead = Math.Clamp(ProductSkill(employee, primary) / 55d, 0, 1);
        double support = Math.Clamp(ProductSkill(employee, secondary) / 55d, 0, 1);
        return (int)Math.Round(ResearchOrganization.Scale * (.20 + .60 * Math.Max(lead, .85 * support) + .20 * Math.Min(lead, support)));
    }
    private static int ResearchPoolFit(string worker, string domain)
    {
        const string prefix = "division/";
        // Subsidiaries do not expose individual roles; keep an explicit aggregate baseline.
        if (!worker.StartsWith(prefix, StringComparison.Ordinal) || !Enum.TryParse<EmpireKind>(worker[prefix.Length..], out var kind)) return 700;
        bool native = domain switch
        {
            "processor_architecture" => kind is EmpireKind.ArchitectureLab or EmpireKind.Hardware,
            "process_technology" or "semiconductor_manufacturing_equipment" => kind == EmpireKind.Fab,
            "packaging_and_integration" => kind is EmpireKind.AdvancedPackaging or EmpireKind.Fab,
            "memory_and_storage" or "battery_and_power" or "cooling" => kind is EmpireKind.Hardware or EmpireKind.Fab,
            "display_and_graphics" or "input_devices" or "audio" => kind is EmpireKind.Hardware or EmpireKind.Engine,
            PortfolioTools => kind == EmpireKind.Compiler,
            PortfolioOs => kind == EmpireKind.OS,
            "wired_networking" or "wireless_networking" or "cloud_and_virtualization" => kind == EmpireKind.Cloud,
            "game_genres_and_themes" => kind == EmpireKind.Games,
            _ => kind is EmpireKind.Software or EmpireKind.Engine
        };
        return native ? 925 : 480;
    }
    private Ratio ResearchRegionCapacity(string id) => ResearchFraction(EmpireRules.Value.Regions.FirstOrDefault(r => r.Id == id)?.Labor ?? 1);
    private Ability DivisionPortfolioAbility(EmpireDivision division)
    {
        var sites = WorkplaceDivisionSplit(division).ToArray();
        var adviser = division.NamedDirection ? _empMgr.Employees.FirstOrDefault(e => e.Id == division.NamedLeadId) : null;
        double skill = 1 + division.Knowledge;
        double trait = 1;
        if (adviser != null) {
            if (adviser.Skills.TryGetValue(SkillType.Program, out var programming))
                skill += ((double)programming.Efficiency - skill) / division.Staff;
            trait += (adviser.GetTraitEfficiencyMod() - 1d) / division.Staff;
        }
        double lab = sites.Sum(p => p.Count * (p.Site == 0 ? 0 : WorkplaceSiteStats(p.Site).Lab)) / division.Staff;
        double region = sites.Sum(p => p.Count * ResearchNumber(ResearchRegionCapacity(p.Site == 0 ? division.Hub : WorkRegion(p.Site)))) / division.Staff;
        double missing = WorkRules.Value.NeutralDevice;
        ReadDivisionComputerRate([], ref missing);
        double computers = sites.Sum(p => {
            var seats = _workSeats.Where(kv => kv.Value.Campus == p.Site && !IsStudioSeat(kv.Key) && !_workOccupants.ContainsKey(kv.Key))
                .Select(kv => kv.Key).Take(p.Count).ToArray();
            double rate = missing;
            ReadDivisionComputerRate(seats, ref rate);
            return seats.Length * rate + (p.Count - seats.Length) * missing;
        }) / division.Staff;
        return new(ResearchFraction(skill), ResearchFraction(1 + Math.Max(division.Labs, lab)),
            ResearchFraction(computers), ResearchFraction(trait), ResearchFraction(region));
    }

    private Ability SubsidiaryPortfolioAbility(CompetitorLegalCompany company, AIStudio studio)
    {
        var divisions = (company?.Divisions ?? []).Where(d => d.Staff > 0).ToArray();
        int staff = divisions.Sum(d => d.Staff);
        double skills = staff == 0 ? 1 : divisions.Sum(d => d.Staff * (1 + d.Knowledge)) / staff;
        double labs = staff == 0 ? 1 : divisions.Sum(d => d.Staff * (1 + d.Labs)) / staff;
        double region = staff == 0 ? ResearchNumber(ResearchRegionCapacity(StudioOfficeRegion(studio) ?? HomeRegion)) : divisions.Sum(d =>
            d.Staff * ResearchNumber(ResearchRegionCapacity(d.Hub))) / staff;
        // The legal-company model records occupied office capacity but has no rival device serials or trait roster.
        double baselineComputer = WorkRules.Value.NeutralDevice;
        double computers = studio.OfficeSeats is long seats ? baselineComputer * Math.Min(1, (double)seats / studio.EmployeeCount) : baselineComputer;
        int mentors = MarketRivals.Scientists.Count(s => s.Employer == studio.Name && s.Mentor && s.VacancyUntil == 0);
        double trait = 1 + ResearchDecisions.Value.ResearchMentorBonus * Math.Min(1, (double)mentors / studio.EmployeeCount);
        return new(ResearchFraction(skills), ResearchFraction(labs), ResearchFraction(computers), ResearchFraction(trait), ResearchFraction(region));
    }
    private AIStudio PortfolioControlledStudio(LeadId id)
    {
        if (_competitor == null || !int.TryParse(id.Id, NumberStyles.None, CultureInfo.InvariantCulture, out int company) ||
            company <= 0 || company > Industry.CompanyRegister.Companies.Count) return null;
        string key = Industry.CompanyRegister.Companies[company - 1];
        return _competitor.Studios.FirstOrDefault(s => IndustryReplay.StudioKey(s.Name) == key && ControlsCorporateStudio(s));
    }
    private double StudioResearchNet(Employee e) => LeadershipPresent(e)
        ? LeadershipUnallocatedDelivery(e) * (1 - LeadershipParallelFraction(e)) : 0;
    private double EstimateResearchWorker(string id)
    {
        if (int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int worker))
            return _empMgr.Employees.FirstOrDefault(e => e.Id == worker) is {} e ? StudioResearchNet(e) : 0;
        if (id.StartsWith("division/", StringComparison.Ordinal) && Enum.TryParse<EmpireKind>(id[9..], out var kind) && Empire.Find(kind) is {} division) {
            int staff = Math.Max(0, division.Staff - Empire.MaintenanceStaff(division));
            return EmpireExploration.SplitStaff(staff, Math.Min(division.Quota, LeadershipQuotaCap)).Delivery;
        }
        const string dlcPrefix = "corporate_subsidiary/";
        if (id.StartsWith(dlcPrefix,StringComparison.Ordinal)) return DlcResearchRoster().FirstOrDefault(r=>r.Id==id[dlcPrefix.Length..]).Staff;
        return id.StartsWith("subsidiary/", StringComparison.Ordinal)
            ? PortfolioControlledStudio(new("subsidiary",id[11..]))?.EmployeeCount ?? 0 : 0;
    }
    private void RecordResearchLaborDay()
    {
        if (!HasIndustryCampaign)
        {
            _techMgr.RecordTeamResearchDay(GameMonth, _calendar.MonthLength(GameMonth));
            return;
        }
        var book = Industry.Portfolio ?? ReadCurrentPortfolio();
        if (book.Labor == null && book.Policy.Assignments.IsEmpty) return;
        int close = GameMonth + 1;
        var labor = book.Labor ?? CapturePortfolioLabor(close, book.Policy.Assignments);
        if (labor.CloseMonth != close) throw new InvalidOperationException("Research labor belongs to a different accounting month.");
        if (labor.Hours.Length == 0 && ReferenceEquals(labor, book.Labor)) return;
        Ratio day = ResearchRules.ReferenceHours / _calendar.MonthLength(GameMonth);
        var hours = labor.Hours.Select(w => w with { NetHours = w.NetHours + ResearchFraction(EstimateResearchWorker(w.Id)) * day }).ToImmutableArray();
        Industry.Portfolio = book with { Labor = labor with { Hours = hours } };
    }
    private PortfolioLabor ActivePortfolioLabor => Industry.Portfolio?.Labor;
    private double ResearchWorkerReserved(string id)
    {
        if (ActivePortfolioLabor is not {} labor) return 0;
        double share = 0;
        foreach (var lead in labor.Leads) {
            if (!lead.Workers.Contains(id)) continue;
            foreach (var a in labor.Assignments) if (a.Lead == lead.Lead) share += ResearchNumber(a.TimeShare);
        }
        return Math.Clamp(share,0,1);
    }
    private double ResearchEmployeeReserved(Employee employee) => PlayerCollaborationReservation(ResearchWorkerReserved(PortfolioWorker(employee)));
    private double ResearchDivisionReserved(EmpireKind kind)
    {
        double reserved = ResearchWorkerReserved(PortfolioPool(PortfolioDivision(kind)));
        return CollaborationDivision(kind) ? PlayerCollaborationReservation(reserved) : reserved;
    }

    private void CloseCorporateResearchMonth()
    {
        if (!HasIndustryCampaign || CorporateDlc is not {} dlc || !dlc.HasMethod("close_research_month")) {
            CallCorporateDlc("close_month",GameMonth);
            return;
        }
        var shares=new Godot.Collections.Dictionary();
        foreach (var studio in DlcResearchRoster())
            shares[studio.Id]=ResearchWorkerReserved(PortfolioPool(new("corporate_subsidiary",studio.Id)));
        dlc.Call("close_research_month",GameMonth,shares);
    }
    internal bool AdvanceSubsidiaryTitle(AIStudio studio, AIStudio.AIGameRelease game)
    {
        if (!HasIndustryCampaign || Industry.Portfolio is not {} book || !ControlsCorporateStudio(studio)) return true;
        int id=Industry.CompanyRegister.Find(IndustryReplay.StudioKey(studio.Name));
        var reserved=ResearchFraction(ResearchWorkerReserved(PortfolioPool(PortfolioSubsidiary(id))));
        if (reserved.Numerator.IsZero) return true;
        string key=CompetitorAI.GetRivalWorkId(studio,game);
        var credits=book.DeliveryCredit ?? ImmutableSortedDictionary.Create<string,Ratio>(StringComparer.Ordinal);
        Ratio credit=credits.GetValueOrDefault(key,Ratio.Zero)+Ratio.One-reserved;
        bool advance=credit.CompareTo(Ratio.One)>=0;
        Industry.Portfolio=book with { DeliveryCredit=credits.SetItem(key,advance?credit-Ratio.One:credit) };
        return advance;
    }

    private long? ResearchProfit(int close)
    {
        if (close <= 1) return null;
        var statement = Kernel.Finance.Statements.LastOrDefault(s => s.Month == close - 1);
        if (statement != null) return SignedResearchMoney(statement.Profit);
        foreach (var row in _devMgr.MonthlyProfitLog)
            if (row.month == close - 1) return SignedResearchMoney((double)row.revenue - row.expense);
        return null;
    }
    private static long SignedResearchMoney(double amount) => (long)Math.Clamp(Math.Truncate(amount), -9_223_372_036_854_775_808d, Math.BitDecrement(9_223_372_036_854_775_808d));
    private CompanyMonth ResearchInput(PortfolioLabor labor, bool initialHours) => new(0, labor.CloseMonth, ResearchProfit(labor.CloseMonth),
        _res.ResearchSpendableCash(StudioDue), initialHours
            ? [..labor.Hours.Select(w=>w with { NetHours = ResearchFraction(EstimateResearchWorker(w.Id)) * ResearchRules.ReferenceHours })]
            : labor.Hours, labor.Leads);
    private ImmutableArray<ReleasedGrant> ResearchGrants(int close)
    {
        var grants = ImmutableArray.CreateBuilder<ReleasedGrant>();
        foreach (string bucket in TechRoadmap.Focuses) {
            double amount = TechnologyBudgetAt(bucket, close);
            if (amount > 0) grants.Add(new(FormattableString.Invariant($"governance/{close}/{bucket}"),0,close,PortfolioDomain(bucket),ResearchFraction(amount)));
        }
        return grants.ToImmutable();
    }
    private (ResearchPolicy Plan, ResearchClose Close) PreviewResearchPortfolio(ResearchPolicy draft = null)
    {
        var (policy, close, _) = ProjectResearchPortfolio(draft, includeSpecialists: false);
        return (policy, close);
    }

    internal IReadOnlyList<ResearchOrganizationView> GetResearchOrganizationPreview(ResearchPolicy draft = null) =>
        HasIndustryCampaign ? ProjectResearchPortfolio(draft).Organization : [];

    private (ResearchPolicy Plan, ResearchClose Close, ImmutableArray<ResearchOrganizationView> Organization) ProjectResearchPortfolio(
        ResearchPolicy draft, bool includeSpecialists = true)
    {
        var book = ReadCurrentPortfolio();
        var policy = draft ?? book.Policy;
        int due = GameMonth + 1;
        var labor = book.Labor ?? CapturePortfolioLabor(due,policy.Assignments);
        policy = policy with { Assignments = labor.Assignments };
        var input = ResearchInput(labor, initialHours:true);
        if (book.Labor != null) {
            int length = _calendar.MonthLength(GameMonth);
            int remaining = Math.Clamp(_calendar.Start(due) - SettledBusinessDays, 0, length);
            input = input with { Workers = [..input.Workers.Zip(labor.Hours, (estimate, actual) => estimate with {
                NetHours = actual.NetHours + estimate.NetHours * new Ratio(remaining,length)
            })] };
        }
        var baseline = PrepareResearchFunding(policy, input, ResearchGrants(due));
        var (close, organization) = ResearchOrganization.Apply(ResearchRules, baseline, input.Workers, labor.Organization, book.Organization);
        if (includeSpecialists)
        {
            var projectedLabor = labor with { Hours = input.Workers };
            organization = [..organization.Select(row => row.DomainId is PortfolioTools or PortfolioOs
                ? row with { Specialist = PreviewPortfolioSpecialist(projectedLabor, close, row.DomainId, row.PortfolioPaid) }
                : row)];
        }
        return (policy, close, organization);
    }
    private static ResearchClose PrepareResearchFunding(ResearchPolicy policy, CompanyMonth input, ImmutableArray<ReleasedGrant> grants)
    {
        return PortfolioMath.PreviewStaffed(ResearchRules, policy, input, grants);
    }
    private static double ResearchFloatDebit(float old,long payable)
    {
        if (payable == 0) return 0;
        float balance = (float)((double)old - payable);
        if ((double)old - balance > payable) balance = MathF.BitIncrement(balance);
        double debit = (double)old - balance;
        if (debit <= 0 || debit >= 9_223_372_036_854_775_808d || Math.Truncate(debit) != debit || (double)(float)debit != debit || old-(float)debit != balance) return 0;
        return debit;
    }
    private void FinishResearchLabor()
    {
        ReviewAiResearchPortfolios();
        if (Industry.Portfolio is not {} book) return;
        var activeTitles = _competitor?.UpcomingReleases.Select(r=>CompetitorAI.GetRivalWorkId(r.studio,r.game)).ToHashSet(StringComparer.Ordinal);
        var credits = book.DeliveryCredit;
        if (credits != null) credits = activeTitles == null ? null : credits.RemoveRange(credits.Keys.Where(key=>!activeTitles.Contains(key)));
        if (credits?.Count == 0) credits=null;
        Industry.Portfolio=book with { Labor=book.Labor?.CloseMonth <= GameMonth ? null : book.Labor, DeliveryCredit=credits };
    }
    private ResearchClose CloseResearchPortfolio(int close, bool settleObservedMonth, bool deferLanguage, bool deferSystem)
    {
        var book = Industry.Portfolio ?? CreateResearchPortfolio(close);
        var previous = book.Closed.LastOrDefault();
        if (previous?.CloseMonth == close) return previous;
        var labor = settleObservedMonth && book.Labor?.CloseMonth == close ? book.Labor : new PortfolioLabor(close,[],[],[]);
        var policy = book.Policy with { Assignments = labor.Assignments, EffectiveCloseMonth = Math.Min(book.Policy.EffectiveCloseMonth,close) };
        var input = ResearchInput(labor,false);
        var grants = settleObservedMonth ? ResearchGrants(close) : [];
        if (!settleObservedMonth || close < book.Policy.EffectiveCloseMonth)
            input = input with { SpendableCash = 0 };
        // Resolve validity and the domain amounts before debiting. The month undo owns both books.
        var receipt = PrepareResearchFunding(policy, input, grants);
        bool Deferred(DomainClose row) => deferLanguage && row.DomainId == PortfolioTools || deferSystem && row.DomainId == PortfolioOs;
        long payment = receipt.Domains.Where(row => !Deferred(row)).Sum(row => row.PortfolioPaid);
        if (payment > 0 && !_res.SpendResearchPortfolio(payment))
            receipt = PortfolioMath.Evaluate(ResearchRules, policy, input, 0, grants) with
                { Quote = receipt.Quote, UnstaffedShares = receipt.UnstaffedShares, CashShortfall = true };
        receipt = ResearchOrganization.Apply(ResearchRules, receipt, input.Workers, labor.Organization, book.Organization).Close;
        if (settleObservedMonth && (deferLanguage || deferSystem)) return receipt;
        return StoreF19PortfolioClose(book, receipt, settleObservedMonth);
    }

    private ResearchClose FinalizeF19PortfolioClose(ResearchClose receipt, long? language, long? system, IReadOnlySet<string> specialistWork)
    {
        if (!language.HasValue && !system.HasValue) return receipt;
        var rows = receipt.Domains.Select(row =>
        {
            long? payment = row.DomainId == PortfolioTools ? language : row.DomainId == PortfolioOs ? system : null;
            if (!payment.HasValue) return row;
            var original = (Ratio)row.PortfolioPaid + row.GrantPaid;
            var effective = original.Numerator.IsZero ? Ratio.Zero : row.EffectiveInvestment *
                ((Ratio)payment.Value + row.GrantPaid) / original;
            return row with { PortfolioPaid = payment.Value, EffectiveInvestment = effective };
        }).ToImmutableArray();
        var actualSpecialistWork = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (language.HasValue) actualSpecialistWork[PortfolioTools] = specialistWork.Contains(PortfolioTools);
        if (system.HasValue) actualSpecialistWork[PortfolioOs] = specialistWork.Contains(PortfolioOs);
        return StoreF19PortfolioClose(Industry.Portfolio ?? CreateResearchPortfolio(receipt.CloseMonth),
            receipt with { Domains = rows, PortfolioPaid = rows.Sum(row => row.PortfolioPaid) }, true, actualSpecialistWork);
    }

    private ResearchClose StoreF19PortfolioClose(PortfolioBook book, ResearchClose receipt, bool settleObservedMonth,
        IReadOnlyDictionary<string, bool> specialistWork = null)
    {
        int close = receipt.CloseMonth;
        if (book.Closed.LastOrDefault() is { } previous && previous.CloseMonth == close) return previous;
        if (settleObservedMonth && ResearchFundingNotice(receipt) is { } notice)
        {
            receipt = receipt with { NoticeDay = BusinessDay, NoticeBalance = _res.Money, NoticeExactBalance = _res.ExactCash };
            _res.RecordResearchFundingNotice(receipt, notice);
        }
        var organization = book.Organization;
        if (settleObservedMonth && book.Labor is { } labor && labor.CloseMonth == close && !labor.Organization.IsDefault)
            organization = ResearchOrganization.Settle(organization, receipt, labor.Organization, labor.Hours, ResearchRules.ReferenceHours, specialistWork);
        Industry.Portfolio = book with { Closed = [..book.Closed.Where(row => row.CloseMonth > close - 36), receipt], Organization = organization };
        if (settleObservedMonth)
            foreach (var domain in receipt.Domains.Where(row => row.PortfolioPaid > 0)) {
                var legacy = TechRoadmap.Focuses.FirstOrDefault(area=>PortfolioDomain(area)==domain.DomainId);
                if (legacy != null) Gov.Record(Math.Max(0,close-(_closingMonth?1:0)),legacy,domain.PortfolioPaid);
            }
        return receipt;
    }

    private void RestoreResearchFundingNotices()
    {
        if (_res == null || ReferenceEquals(_researchNotesCareer, Industry)) return;
        _researchNotesCareer = Industry;
        if (Industry.Portfolio is {} book)
            _res.RestoreResearchFundingNotices(book.Closed.Select(row => (row, ResearchFundingNotice(row))));
    }
}

public partial class ResourceManager
{
    private const string ResearchNoteKey = "research_portfolio.heading";
    private static bool IsResearchFundingMemo(CashEntry entry) => entry.Category == "research" &&
        entry.ReasonKey == ResearchNoteKey && entry.AccountingMonth is >= 0;

    private static CashEntry ResearchFundingEntry(ResearchClose close, string detail) =>
        new(close.NoticeDay, 0, close.NoticeBalance, "research", detail, ResearchNoteKey, close.CloseMonth, close.NoticeExactBalance);

    internal void RecordResearchFundingNotice(ResearchClose close, string detail)
    {
        _cashbook.Add(ResearchFundingEntry(close, detail));
        if (_cashbook.Count > CashbookLimit) _cashbook.RemoveAt(0);
        CashbookRevision++;
    }

    internal void RestoreResearchFundingNotices(IEnumerable<(ResearchClose Close, string Detail)> notices)
    {
        var entries = notices.Where(item => item.Detail != null && item.Close.NoticeDay > 0 &&
            !_cashbook.Any(entry => entry.ReasonKey == ResearchNoteKey && entry.AccountingMonth == item.Close.CloseMonth))
            .Select(item => ResearchFundingEntry(item.Close, item.Detail)).ToArray();
        if (entries.Length == 0) return;
        var merged = _cashbook.Concat(entries).OrderBy(entry => entry.Day).TakeLast(CashbookLimit).ToArray();
        _cashbook.Clear();
        _cashbook.AddRange(merged);
        CashbookRevision++;
    }

    internal long ResearchSpendableCash(float obligations)
    {
        if (!float.IsFinite(obligations) || (!_wallet.HasValue && !float.IsFinite(Money))) return 0;
        if (obligations <= 0) return (long)AvailableForBank(long.MaxValue);

        var wallet = _wallet ?? OpeningAmount.FromFloat(Money);
        var available = wallet.Plus(OpeningAmount.FromFloat(-obligations));
        if (available.CompareTo(default) <= 0) return 0;
        string digits = available.ToString();
        int dot = digits.IndexOf('.');
        var integer = dot < 0 ? digits.AsSpan() : digits.AsSpan(0, dot);
        return long.TryParse(integer, NumberStyles.None, CultureInfo.InvariantCulture, out long amount) ? amount : long.MaxValue;
    }

    internal bool SpendResearchPortfolio(long amount, string detail = null)
    {
        if (amount <= 0 || (!_wallet.HasValue && !float.IsFinite(Money))) return false;
        var wallet = _wallet ?? OpeningAmount.FromFloat(Money);
        var debit = BankAmount(amount);
        if (wallet.CompareTo(debit) < 0) return false;
        // Legacy saves start using the decimal wallet on their first positive research payment.
        if (!_wallet.HasValue) RestoreOpeningWallet(wallet);
        SpendOperatingMoney(amount, "research", detail, "industry.tech.tx.lab", debit);
        return true;
    }
}
