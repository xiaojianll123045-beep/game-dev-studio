using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record CareerTenure(string Employer, string Region, int Started, int Ended = -1);

// Knowledge is accumulated practice in skill-weighted person-months. It carries no IP rights.
public sealed record CareerExperience(int MonthsWorked, double Knowledge, int LastWorkMonth, CareerTenure[] History)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string OriginRegion { get; init; }
    internal const double KnowledgeLimit = 120;
    internal static readonly CareerExperience Empty = new(0, 0, -1, []);

    internal CareerExperience RecordWork(int month, double attendance, int ability)
    {
        if (month <= LastWorkMonth || attendance <= 0) return this;
        double practice = Math.Clamp(attendance, 0, 1) * (.25 + .75 * Math.Clamp(ability, 0, 100) / 100d);
        return this with { MonthsWorked = MonthsWorked == int.MaxValue ? int.MaxValue : MonthsWorked + 1,
            Knowledge = Math.Min(KnowledgeLimit, Knowledge + practice), LastWorkMonth = month };
    }

    internal CareerExperience Join(string employer, string region, int month)
    {
        if (History.LastOrDefault() is { Ended: -1 } current && current.Employer == employer && current.Region == region) return this;
        var closed = Leave(month).History;
        return this with { History = [..closed.TakeLast(7), new(employer, region, month)] };
    }

    internal CareerExperience Leave(int month)
    {
        if (History.LastOrDefault() is not { Ended: -1 } current) return this;
        return this with { History = [..History.Take(History.Length - 1), current with { Ended = month }] };
    }

    internal void Validate()
    {
        if (!CareerMobility.ValidRegion(OriginRegion) || MonthsWorked < 0 || LastWorkMonth < -1 || !double.IsFinite(Knowledge) || Knowledge is < 0 or > KnowledgeLimit ||
            History is not { Length: <= 8 }) throw new JsonException("Invalid career experience");
        int previousEnd = 0;
        for (int i = 0; i < History.Length; i++) {
            var job = History[i];
            if (job == null || string.IsNullOrWhiteSpace(job.Employer) || !CareerMobility.ValidRegion(job.Region) ||
                job.Started < previousEnd || (job.Ended == -1 ? i != History.Length - 1 : job.Ended < job.Started))
                throw new JsonException("Invalid career tenure");
            previousEnd = job.Ended;
        }
    }
}

internal readonly record struct CareerRegionWeight(string Region, double Weight);

internal static class CareerMobility
{
    internal static bool ValidRegion(string region) => region == null || region.Length is > 0 and <= 16 &&
        region.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    internal static string OriginRegion(uint roll, IReadOnlyList<CareerRegionWeight> areas)
    {
        if (areas == null || areas.Count == 0) return null;
        double threshold = roll / 4294967296d * areas.Sum(a => a.Weight);
        foreach (var area in areas) {
            threshold -= area.Weight;
            if (threshold < 0) return area.Region;
        }
        return areas[^1].Region;
    }

    // Relocation must compete with a local offer. Nominal salaries remain the wage ledger's unit.
    internal static double RelocationPremium(string home, string destination, int rank) =>
        home == null || destination == null || home == destination ? 0 : rank < 6 ? .15 : .10;

    internal static double MoveChance(double offer, double incumbent,
        double baseChance, double opportunityGain, double knowledge, double relocation)
    {
        if (offer <= incumbent || !double.IsFinite(baseChance)) return 0;
        double wageGain = (offer - incumbent) / Math.Max(1, incumbent);
        double chance = baseChance +
            .8 * Math.Clamp(wageGain - relocation, -.2, .4) + .18 * Math.Clamp(opportunityGain, -1, 1) +
            .05 * Math.Clamp(knowledge / CareerExperience.KnowledgeLimit, 0, 1);
        return Math.Clamp(chance, .02, .95);
    }

    internal static double StartupKnowledge(IEnumerable<CareerExperience> founders, double retention) =>
        founders.Average(person => Math.Clamp(person.Knowledge / 36, 0, 1)) * Math.Clamp(retention, 0, 1);

    internal static bool CanFundStartup(decimal spendable, int capital, decimal openingCosts, decimal monthlyCosts) =>
        capital > 0 && spendable >= capital && openingCosts >= 0 && monthlyCosts > 0 &&
        capital >= openingCosts + 3 * monthlyCosts;
}

public enum TalentMarketDomain { Games, Software, Languages, Systems, Hardware }
public enum TalentSource { Opening, Graduate, Supplement, Released }
public enum TalentOfferState { Ready, Counter, Rejected }
public sealed record TalentResearchAccess(string Employer, string Technology);
public sealed record TalentNonCompete(string Employer, TalentMarketDomain Domain, string Region, float Salary, int Until = -1);
public sealed record F19RivalTalentWork
{
    public string Profile { get; init; }
    public int TrainedMonth { get; init; } = -1;
    public int? Course { get; init; }
    public int ReturnMonth { get; init; } = -1;
    public int TrainingRoll { get; init; }
    public string RotationProject { get; init; }
    public int ResearchMonth { get; init; } = -1;
    public Dictionary<int, F19RotationProgress> Rotation { get; init; }
    public int ManagementAbility { get; init; } = -1;
    public int ManagementMonth { get; init; } = -1;
}

public sealed class F19RotationProgress
{
    public int Months { get; set; }
    public int LastMonth { get; set; } = -1;
    public double WorkThisMonth { get; set; }
}

public sealed record TalentApplicant(long Id, string Name, TalentMarketDomain Domain, int Rank, int Ability,
    int Salary, int Arrival, int LastOffer, TalentSource Source, string Origin = null, string EmployeeSnapshot = null,
    int Specialty = 0, bool Seen = false, int NonCompeteUntil = -1, int NonCompeteSalary = 0,
    float Satisfaction = 100, int RaiseProtectedUntil = -1, string Contract = null, int ReviewSince = -1, int MonthsWithoutResults = 0, int LastResultCount = 0)
{
    public TalentNonCompete NonCompete { get; init; }
    public TalentResearchAccess[] ResearchAccess { get; init; }
    public bool IsZero { get; init; }
    internal int StockGrade => IsZero ? 6 : Rank / 3;
    public F19RivalTalentWork F19Work { get; init; }
    public int F19ResearchProjects { get; init; }
    public int F19ResearchAchievements { get; init; }
    public string Region { get; init; }
    public CareerExperience Career { get; init; }
}
public sealed record TalentVacancy(int Id, string Company, TalentMarketDomain Domain, int MinRank, int MaxRank,
    int Remaining, int WageCap, int Attraction, int Month, bool GraduatesOnly, bool Temporary, bool Automatic = false)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long TargetId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SigningBonus { get; init; }
}
public sealed record TalentOffer(int VacancyId, long ApplicantId, int Salary, int Counter, int Month, TalentOfferState State,
    double RegionalIndex = 1);
public sealed record TalentHire(string Company, TalentApplicant Person, int StartMonth, int SignedMonth, bool Automatic = false)
{
    // Remaining unspent project cash. Missing or null uses the legacy start rule; zero is explicit.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? ProjectReserve { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SigningBonus { get; init; }
}
public sealed record TalentSearch(int Id, string Company, TalentMarketDomain Domain, int Rank, int Due,
    int ReferenceWage, long[] Results = null);
public sealed record TalentFilter(int MinAbility, string Experience, int MaxWage, int Sort, int Specialty = -1);

public sealed partial class TalentMarket
{
    public const string Player = "@player";
    // 数值稿 §4.4、§4.7。
    public const int PostingFee = 5000, OfferFee = 1000, OfferMonths = 1, StaleMonths = 12;
    public const int SearchMonths = 2, SearchMinRank = 12;
    private static readonly int[] PayBase = { 3000, 5000, 8500, 14000, 24000, 60000, 96000 }; // §4.3
    private static readonly double[] Scarcity = { 1, 1, 1, 1.05, 1.12, 1.25, 1.5 }; // §4.3
    private static readonly int[] OpeningCutoffs = { 450, 720, 870, 950, 985, 997 }; // §4.3
    private static readonly int[] SupplementCutoffs = { 300, 650, 850, 950, 990, 999 }; // §4.4
    private static readonly int[] LevelFloor = { 0, 20, 35, 50, 65, 80, 93 };
    private static readonly int[] LevelCeiling = { 19, 34, 49, 64, 79, 92, 100 };
    private static readonly int[] SmallStep = { 7, 5, 5, 5, 5, 4, 3 };

    private sealed record Cohort(int Arrival, TalentSource Source, long[] Seeds, string Region = null);
    private sealed record Employment(string Company, TalentApplicant Person);
    private sealed record Deal(TalentMarketDomain Domain, int Rank, int Month, int NormalizedWage);
    private sealed record Snapshot(ulong Seed, long NextPerson, int NextOrder, int LastSupply, int LastClose,
        double MonthlyFraction, double GraduateFraction, int BudgetYear, double AnnualSupply,
        Cohort[] Hidden, TalentApplicant[] Visible, TalentVacancy[] Jobs, TalentOffer[] Offers, TalentHire[] Pending,
        Employment[] Staff, Deal[] Deals, TalentSearch[] Searches, TalentFilter Filter, TalentMarketDomain CampusDomain, int CampusQuota, int CampusWagePercent);

    private readonly Dictionary<long, TalentApplicant> _people = new();
    private ILookup<TalentMarketDomain, long> _applicantsByDomain;
    private readonly Dictionary<string, List<TalentApplicant>> _staff = new(StringComparer.Ordinal);
    private readonly HashSet<long> _incumbentIds = new();
    private readonly List<TalentVacancy> _jobs = new();
    private readonly List<TalentOffer> _offers = new();
    private Dictionary<long, List<TalentOffer>> _offersByApplicant;
    private readonly List<TalentHire> _pending = new();
    private readonly List<Deal> _deals = new();
    private readonly Dictionary<(TalentMarketDomain Domain, int Rank), int?> _medianWages = new();
    private int? _medianWageMonth;
    private readonly List<TalentSearch> _searches = new();
    private ulong _seed;
    private long _nextPerson = 1;
    private int _nextOrder = 1, _lastSupply = -1, _lastClose = -1, _budgetYear = -1;
    private double _monthlyFraction, _graduateFraction, _annualSupply;

    internal Func<TalentApplicant, string, TalentMarketDomain, int, bool> CanRecruitApplicant { get; set; }
    internal Func<TalentApplicant, string, int, TalentApplicant> ReleaseIncumbent { get; set; }
    internal Func<string, string> EmployerRegion { get; set; }

    internal bool CanJoin(TalentApplicant person, string company, TalentMarketDomain job, int month) =>
        CanRecruitApplicant?.Invoke(person, company, job, month) ?? (person.NonCompete is {} term
            ? term.Until <= month || job != term.Domain || term.Employer == company
            : person.NonCompeteUntil <= month || person.Origin == company);

    public TalentMarket(ulong seed = 0) => _seed = seed;
#if DEBUG
    internal int PoolSizeForTiming => _people.Count;
#endif
    public IReadOnlyList<TalentApplicant> Applicants => _people.Values.OrderBy(p => p.Id).ToArray();
    internal IEnumerable<TalentApplicant> ApplicantsInDomain(TalentMarketDomain domain)
    {
        // Keep the dictionary traversal order used by Matches, including after slot reuse.
        _applicantsByDomain ??= _people.Values.ToLookup(p => p.Domain, p => p.Id);
        foreach (long id in _applicantsByDomain[domain])
            if (_people.TryGetValue(id, out var person) && person.Domain == domain) yield return person;
    }

    private void AddApplicant(TalentApplicant person)
    {
        _people.Add(person.Id, person);
        _applicantsByDomain = null;
    }

    private void RemoveApplicant(long id)
    {
        if (_people.Remove(id)) _applicantsByDomain = null;
    }

    private static bool Seeking(TalentApplicant p, int month) =>
        p.Arrival <= month && month - p.LastOffer < StaleMonths && p.NonCompeteUntil <= month;
    internal IEnumerable<TalentApplicant> ActiveJobseekers(int month) => _people.Values.Where(p => Seeking(p, month));
    internal IEnumerable<TalentApplicant> ActiveJobseekers(int month, long[] ids)
    {
        foreach (long id in ids)
            if (_people.TryGetValue(id, out var p) && Seeking(p, month)) yield return p;
    }
    public IReadOnlyList<TalentVacancy> Jobs => _jobs.AsReadOnly();
    public IReadOnlyList<TalentOffer> Offers => _offers.AsReadOnly();
    internal IReadOnlyList<TalentOffer> OffersForApplicant(long id)
    {
        if (_offersByApplicant == null) {
            _offersByApplicant = new();
            foreach (var offer in _offers) IndexOffer(offer);
        }
        return _offersByApplicant.TryGetValue(id, out var offers) ? offers : Array.Empty<TalentOffer>();
    }

    private void IndexOffer(TalentOffer offer)
    {
        if (_offersByApplicant == null) return;
        if (!_offersByApplicant.TryGetValue(offer.ApplicantId, out var offers))
            _offersByApplicant.Add(offer.ApplicantId, offers = new());
        offers.Add(offer);
    }

    private void RemoveOffers(Predicate<TalentOffer> remove)
    {
        if (_offers.RemoveAll(remove) > 0) _offersByApplicant = null;
    }

    public IReadOnlyList<TalentHire> Pending => _pending.AsReadOnly();
    public IReadOnlyList<TalentSearch> Searches => _searches.AsReadOnly();
    public TalentFilter Filter { get; set; } = new(0, "", int.MaxValue, 0);
    public int LastClose => _lastClose;
    internal int LastSupply => _lastSupply;
    public TalentMarketDomain CampusDomain { get; set; }
    public int CampusQuota { get; set; }
    public int CampusWagePercent { get; set; } = 120;
    public IReadOnlyList<TalentApplicant> Roster(string company) => _staff.TryGetValue(company, out var staff)
        ? staff.AsReadOnly() : Array.Empty<TalentApplicant>();
    public int Stock(TalentMarketDomain domain, int grade) => _people.Values.Concat(_pending.Select(h => h.Person))
        .Concat(_staff.Values.SelectMany(s => s)).Count(p => p.Domain == domain && p.StockGrade == grade);

    // Fixed integer mixing keeps generation stable across CLR versions and save/reload.
    private uint Draw(long id, int channel)
    {
        unchecked {
            ulong bits = (ulong)id + _seed + 0x9e3779b97f4a7c15UL * (ulong)(channel + 1);
            bits = (bits ^ (bits >> 30)) * 0xbf58476d1ce4e5b9UL;
            bits = (bits ^ (bits >> 27)) * 0x94d049bb133111ebUL;
            return (uint)((bits ^ (bits >> 31)) >> 32);
        }
    }

    public static int BaseWage(int rank) => (int)Math.Round(PayBase[rank / 3] * (1 + .06 * (rank % 3)));
    public static int FallbackWage(TalentApplicant person)
    {
        int grade = person.Rank / 3;
        double half = (LevelCeiling[grade] - LevelFloor[grade]) / 2.0;
        double adjustment = Math.Clamp(.85 + .3 * (person.Ability - LevelFloor[grade] - half) / half, .7, 1.15);
        return (int)Math.Round(BaseWage(person.Rank) * adjustment * Scarcity[grade]);
    }

    private TalentApplicant Generate(long id, int month, TalentSource source, string region = null)
    {
        var domain = (TalentMarketDomain)(Draw(id, 0) % 5);
        int roll = (int)(Draw(id, 1) % 1000);
        var cutoffs = source == TalentSource.Opening ? OpeningCutoffs : SupplementCutoffs;
        int grade = 0;
        if (source == TalentSource.Graduate) grade = roll < 850 ? 0 : 1;
        else foreach (int cutoff in cutoffs) if (roll >= cutoff) ++grade;
        int sub = (int)(Draw(id, 2) % 3);
        int low = LevelFloor[grade] + SmallStep[grade] * sub;
        int high = Math.Min(LevelCeiling[grade], low + SmallStep[grade] - 1);
        if (grade is 0 or 5 && sub == 2) high = LevelCeiling[grade];
        int level = low + (int)(Draw(id, 3) % (high - low + 1));
        if (source == TalentSource.Graduate) {
            level = grade == 0 ? 8 + (int)(Draw(id, 3) % 7) : 20;
            sub = (level - LevelFloor[grade]) / SmallStep[grade];
        }
        return new(id, null, domain, grade * 3 + sub, level, 0, month, month, source,
            Specialty: (int)(Draw(id, 4) % (domain == TalentMarketDomain.Games ? 6u : 5u))) { Region = region };
    }

    private void Fill(int count, int month, int year, TalentSource source, Func<TalentMarketDomain, int, int> outside,
        IReadOnlyList<CareerRegionWeight> regions)
    {
        for (int i = 0; i < count; i++) {
            var person = Generate(_nextPerson++, month, source);
            int grade = person.Rank / 3;
            if (grade >= 5) {
                if (Stock(person.Domain, grade) + (outside?.Invoke(person.Domain, grade) ?? 0) >= TalentProgression.StockLimit(grade, year)) continue;
            }
            AddApplicant(person with { Region = CareerMobility.OriginRegion(Draw(person.Id, 5), regions) });
        }
    }

    public void AdvanceSupply(int month, int year, int calendarMonth, int employed,
        Func<TalentMarketDomain, int, int> outside = null) => AdvanceRegionalSupply(month, year, calendarMonth, employed, outside, null);

    internal void AdvanceRegionalSupply(int month, int year, int calendarMonth, int employed,
        Func<TalentMarketDomain, int, int> outside, IReadOnlyList<CareerRegionWeight> regions)
    {
        if (month <= _lastSupply) return;
        if (_lastSupply < 0 && (month == 0 || regions == null)) Fill((int)Math.Round(employed * .04), month, year, TalentSource.Opening, outside, regions);
        _lastSupply = month;
        if (_budgetYear != year || regions != null) {
            _budgetYear = year;
            double growth = year < 1980 ? .12 : year < 1990 ? .10 : year < 2000 ? .08 : year < 2010 ? .06 : year < 2020 ? .05 : .04;
            // Regional schools and career entry persist even when industry payroll contracts.
            // This is a capped market inflow, not a minimum employer headcount. It reuses the
            // existing monthly and graduating cohorts rather than stacking a second cohort.
            int regionalIntake = regions is { Count: > 0 } ? 3 * EconomicRegionCatalog.LegacyIds.Count : 0;
            // Funded vacancies expand the next intake within the existing cohort budget.
            int seats = regions == null ? 0 : _jobs.Where(j => j.TargetId == 0 && month - j.Month <= 6)
                .Sum(j => Math.Min(12, j.Remaining));
            _annualSupply = Math.Max(employed * growth, regionalIntake) + Math.Min(regionalIntake, seats);
        }
        // Annual cohorts use a cumulative fractional carry, including sub-person monthly allotments.
        _monthlyFraction += _annualSupply / 36;
        int monthly = (int)Math.Floor(_monthlyFraction + 1e-9);
        _monthlyFraction -= monthly;
        Fill(monthly, month, year, TalentSource.Supplement, outside, regions);
        if (calendarMonth is 6 or 7) {
            _graduateFraction += _annualSupply * (2d / 3) * (calendarMonth == 6 ? .6 : .4);
            int graduates = (int)Math.Floor(_graduateFraction + 1e-9);
            _graduateFraction -= graduates;
            Fill(graduates, month, year, TalentSource.Graduate, outside, regions);
        }
        if (regions is { Count: > 0 }) RetrainForVacancies(month);
    }

    private void RetrainForVacancies(int month)
    {
        // One junior, once, after a quarter without an offer. Never rewrite an incumbent snapshot.
        var jobs = _jobs.Where(j => j.TargetId == 0 && month - j.Month <= 6).OrderBy(j => j.Id).ToArray();
        if (jobs.Length == 0) return;
        var offered = _offers.Select(o => o.ApplicantId).ToHashSet();
        var candidates = ActiveJobseekers(month).Where(p => p.Source is TalentSource.Graduate or TalentSource.Supplement &&
            p.Rank < 6 && p.Arrival + 3 == month && p.LastOffer == p.Arrival && !offered.Contains(p.Id) &&
            p.EmployeeSnapshot == null && p.Career == null && p.Origin == null && p.NonCompete == null)
            .OrderBy(p => p.Id).ToList();
        if (candidates.Count == 0) return;
        foreach (var job in jobs) {
            if (Matches(job, month).Take(job.Remaining).Count() >= job.Remaining) continue;
            var p = candidates.FirstOrDefault(x => x.Domain != job.Domain && !jobs.Any(j => Eligible(j, x)) &&
                Eligible(job, x with { Domain = job.Domain }) && CanJoin(x, job.Company, job.Domain, month));
            if (p == null) continue;
            // Explicit serialization keeps the new domain when restoring a formerly hidden seed.
            _people[p.Id] = p with { Domain = job.Domain, Specialty = p.Specialty % 5, Seen = true };
            _applicantsByDomain = null;
            candidates.Remove(p);
            if (candidates.Count == 0) break;
        }
    }

    private TalentApplicant Age(TalentApplicant person, int month)
    {
        if (month > person.Arrival && (month - person.Arrival) % 6 == 0 && Draw(person.Id, 10 + month / 6) % 5 == 0)
            return person with { Rank = Math.Max(0, person.Rank - 1) };
        return person;
    }

    public void NamePerson(long id, string name)
    {
        if (_people.TryGetValue(id, out var person)) _people[id] = person with { Name = name, Seen = true };
    }

    internal bool ClearApplicantCovenant(long id)
    {
        if (!_people.TryGetValue(id, out var person)) return false;
        _people[id] = person with { NonCompete = null, NonCompeteUntil = -1, NonCompeteSalary = 0 };
        return true;
    }

    public TalentApplicant Reveal(long id)
    {
        if (!_people.TryGetValue(id, out var current)) return null;
        return _people[id] = current with { Seen = true };
    }

    public TalentApplicant AddReleased(TalentApplicant person, int month)
    {
        if (person.Id > 0 && !CanBePlayerEmployee(person.Id)) throw new InvalidOperationException("Recruitment identity is already occupied");
        person = person with { Id = person.Id > 0 ? person.Id : _nextPerson++, Arrival = month, LastOffer = month,
            Source = TalentSource.Released, Seen = true, Contract = null, Career = person.Career?.Leave(month) };
        AddApplicant(person);
        return person;
    }

    public TalentApplicant UpdateName(string company, TalentApplicant person, string name)
    {
        person = person with { Name = name };
        UpdateIncumbent(company, person);
        return person;
    }

    public TalentApplicant AdoptIncumbent(string company, int month, TalentMarketDomain domain, int rank, int salary, string name = null, string contract = null)
    {
        var person = Generate(_nextPerson++, month, TalentSource.Opening);
        int grade = rank / 3;
        int level = Math.Min(LevelCeiling[grade], LevelFloor[grade] + (rank % 3) * SmallStep[grade]);
        string region = EmployerRegion?.Invoke(company);
        person = person with { Name = name, Domain = domain, Rank = rank, Ability = level, Salary = salary, Origin = company, Seen = true,
            Contract = contract, Region = region, Career = CareerExperience.Empty.Join(company, region, month) };
        Employ(company, person);
        return person;
    }

    internal TalentApplicant FindApplicant(long id) => _people.GetValueOrDefault(id);

    internal void DropApplicant(long id)
    {
        RemoveApplicant(id);
        RemoveOffers(o => o.ApplicantId == id);
    }

    internal void EmployApplicant(string company, long id, int month, string contract = null, int? agreedSalary = null)
    {
        if (agreedSalary is <= 0) throw new ArgumentOutOfRangeException(nameof(agreedSalary));
        var person = _people[id];
        DropApplicant(id);
        string source = contract ?? "market/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Employ(company, BeginCareerJob(company, person with { Contract = source, Salary = agreedSalary ?? person.Salary }, month));
    }

    internal TalentApplicant TakeIncumbent(string company, long id)
    {
        if (!_staff.TryGetValue(company, out var staff) || staff.Find(p => p.Id == id) is not {} person) return null;
        RemoveIncumbent(staff, person);
        return EndIncumbentAssignment(person);
    }

    internal bool CanBePlayerEmployee(long id) => id > 0 && id < _nextPerson && !_people.ContainsKey(id) &&
        !_incumbentIds.Contains(id) && !_pending.Any(hire => hire.Person.Id == id);

    public TalentApplicant RegisterStaff(string company, TalentApplicant person)
    {
        if (person.Id > 0 && !CanBePlayerEmployee(person.Id)) throw new InvalidOperationException("Recruitment identity is already occupied");
        person = person with { Id = person.Id > 0 ? person.Id : _nextPerson++, Seen = true };
        Employ(company, person);
        return person;
    }

    private static TalentApplicant EndIncumbentAssignment(TalentApplicant person) => person.F19Work is { } work
        ? person with { F19Work = work with { Course = null, ReturnMonth = -1, RotationProject = null, ResearchMonth = -1 } }
        : person;

    private void Employ(string company, TalentApplicant person)
    {
        if (!_staff.TryGetValue(company, out var staff)) _staff.Add(company, staff = new());
        staff.Add(person);
        _incumbentIds.Add(person.Id);
    }

    private void RemoveIncumbent(List<TalentApplicant> staff, TalentApplicant person)
    {
        if (staff.Remove(person)) _incumbentIds.Remove(person.Id);
    }

    public int Release(string company, int month, bool acquisition = false, bool friendly = false, string buyer = null,
        int count = int.MaxValue, Func<TalentApplicant, bool> retain = null, Func<TalentApplicant, bool> beforeRelease = null,
        Func<TalentApplicant, bool> select = null, Func<TalentApplicant, bool, TalentApplicant> moveSeat = null)
    {
        if (!acquisition && count == int.MaxValue) {
            foreach (var hire in _pending.Where(h => h.Company == company).ToArray()) {
                _pending.Remove(hire);
                AddReleased(hire.Person, month);
            }
            HashSet<int> cancelled = null;
            _jobs.RemoveAll(job => {
                if (job.Company != company) return false;
                if (_offers.Count != 0) (cancelled ??= new()).Add(job.Id);
                return true;
            });
            if (cancelled != null) RemoveOffers(offer => cancelled.Contains(offer.VacancyId));
        }
        if (!_staff.TryGetValue(company, out var staff)) return 0;
        int released = 0;
        foreach (var person in staff.AsEnumerable().Reverse().Where(p => select == null || select(p)).Take(count).ToArray()) {
            bool retained = acquisition && Draw(person.Id, 700 + month) % 100 < (friendly ? 60 : 30) + person.Rank / 3 * 5;
            if (retained && retain != null && !retain(person)) retained = false;
            if (retained && buyer == null) continue;
            if (!retained && beforeRelease != null && !beforeRelease(person)) continue;
            RemoveIncumbent(staff, person);
            var moved = EndIncumbentAssignment(moveSeat?.Invoke(person, retained) ?? person) with { Origin = company };
            if (!retained) { AddReleased(ReleaseIncumbent?.Invoke(moved, company, month) ?? moved, month); released++; }
            else if (buyer == Player) _pending.Add(new(Player, moved, month + 1, month));
            else Employ(buyer, BeginCareerJob(buyer, moved, month));
        }
        return released;
    }

    internal bool ReassignIncumbent(string company, string buyer, long id, string contract, Func<TalentApplicant, bool> reassignSeat, int month)
    {
        if (!_staff.TryGetValue(company, out var staff) || staff.Find(p => p.Id == id) is not {} person || !reassignSeat(person)) return false;
        RemoveIncumbent(staff, person);
        Employ(buyer, BeginCareerJob(buyer, EndIncumbentAssignment(person) with { Contract = contract, Origin = company }, month));
        return true;
    }

    public bool UpdateIncumbent(string company, TalentApplicant person)
    {
        if (!_staff.TryGetValue(company, out var staff)) return false;
        int index = staff.Count > 0 && staff[^1].Id == person.Id ? staff.Count - 1 : staff.FindIndex(p => p.Id == person.Id);
        if (index < 0) return false;
        staff[index] = person;
        return true;
    }

    public bool ResignIncumbent(string company, long id, int month, Func<TalentApplicant, bool> beforeRelease)
    {
        if (!_staff.TryGetValue(company, out var staff) || staff.Find(p => p.Id == id) is not {} person || !beforeRelease(person))
            return false;
        RemoveIncumbent(staff, person);
        AddReleased(EndIncumbentAssignment(ReleaseIncumbent?.Invoke(person, company, month) ?? person) with { Origin = company }, month);
        return true;
    }

    public bool Transfer(string source, string target, long id, int salary, int month, Func<bool> removeContract, bool nextWorkday = false, bool automatic = false, Func<TalentApplicant, TalentApplicant> prepare = null, double regionalIndex = 1)
    {
        if (source == target || salary <= 0 || !_staff.TryGetValue(source, out var staff) || staff.Find(p => p.Id == id) is not {} person || !removeContract())
            return false;
        RemoveIncumbent(staff, person);
        _pending.Add(new(target, EndIncumbentAssignment(prepare?.Invoke(person) ?? person) with { Salary = salary, Origin = source,
            NonCompeteUntil = -1, Contract = null, Career = person.Career?.Leave(month) }, month + (nextWorkday ? 0 : 1), month, automatic));
        RecordWage(person.Domain, person.Rank, month, salary, regionalIndex);
        return true;
    }

    internal TalentApplicant ApplicantById(long id) => _people.GetValueOrDefault(id);
    internal bool PlayerCommitment(long id) => _pending.Any(h => h.Company == Player && h.Person.Id == id) ||
        OffersForApplicant(id).Any(o => _jobs.Any(j => j.Id == o.VacancyId && j.Company == Player));

    // Fees buy placement. The optional signing bonus is payable only upon successful onboarding.
    internal bool TryTargetedBid(TalentApplicant p, int salary, int market, int attraction, int month,
        int benefits, double index, Func<int, bool> pay)
    {
        if (p == null || ApplicantById(p.Id) != p || PlayerCommitment(p.Id) || market <= 0 || salary <= 0 ||
            benefits < 0 || benefits > int.MaxValue - PostingFee - OfferFee || p.Arrival > month ||
            !CanJoin(p, Player, p.Domain, month)) return false;
        var job = new TalentVacancy(_nextOrder, Player, p.Domain, p.Rank, p.Rank, 1, salary, attraction,
            month, false, true) { TargetId = p.Id, SigningBonus = benefits };
        int expected = QuoteOffer(job, p, market);
        if (!Eligible(job, p) || salary < expected || !pay(PostingFee + OfferFee)) return false;
        _nextOrder++;
        _jobs.Add(job);
        var offer = new TalentOffer(job.Id, p.Id, salary, expected, month, TalentOfferState.Ready, index);
        _offers.Add(offer);
        IndexOffer(offer);
        _people[p.Id] = p with { LastOffer = month, Seen = true };
        return true;
    }

    public TalentVacancy Post(string company, TalentMarketDomain domain, int minRank, int maxRank, int count, int wageCap,
        int attraction, int month, Func<int, bool> pay, bool graduatesOnly = false, bool temporary = false, bool automatic = false)
    {
        if (string.IsNullOrEmpty(company) || !Enum.IsDefined(domain) || minRank < 0 || maxRank > 20 || minRank > maxRank ||
            count <= 0 || wageCap <= 0 || !pay(PostingFee)) return null;
        var job = new TalentVacancy(_nextOrder++, company, domain, minRank, maxRank, count, wageCap, attraction, month, graduatesOnly, temporary, automatic);
        _jobs.Add(job);
        return job;
    }

    public IEnumerable<TalentApplicant> Matches(TalentVacancy job, int month = int.MaxValue) => ApplicantsInDomain(job.Domain).Where(p =>
        p.Arrival <= month && Eligible(job, p) && CanJoin(p, job.Company, job.Domain, month));
    private static bool Eligible(TalentVacancy job, TalentApplicant p) => job.Domain == p.Domain &&
        (job.TargetId == 0 || job.TargetId == p.Id) &&
        p.Rank >= job.MinRank && p.Rank <= job.MaxRank && job.Attraction >= 30 + 10 * (p.Rank / 3) &&
        (!job.GraduatesOnly || p.Source == TalentSource.Graduate);

    public TalentOffer Offer(int vacancyId, long applicantId, int salary, int marketWage, int month, Func<int, bool> pay,
        double regionalIndex = 1)
    {
        var job = _jobs.Find(j => j.Id == vacancyId);
        if (job == null || !_people.TryGetValue(applicantId, out var person) || !Eligible(job, person) ||
            salary <= 0 || salary > job.WageCap || marketWage <= 0 || person.Arrival > month ||
            !CanJoin(person, job.Company, job.Domain, month)) return null;
        var previous = OffersForApplicant(applicantId).FirstOrDefault(o => o.VacancyId == vacancyId);
        if (previous != null && previous.Month == month && previous.Salary == salary) return previous;
        if (!pay(OfferFee)) return null;
        int expectation = QuoteOffer(job, person, marketWage);
        TalentOfferState state = salary >= expectation ? TalentOfferState.Ready : expectation <= job.WageCap
            ? TalentOfferState.Counter : TalentOfferState.Rejected;
        var offer = new TalentOffer(vacancyId, applicantId, salary, expectation, month, state, regionalIndex);
        if (previous != null && _offers.Remove(previous) && _offersByApplicant != null)
            _offersByApplicant[applicantId].Remove(previous);
        _offers.Add(offer);
        IndexOffer(offer);
        _people[applicantId] = person with { LastOffer = month, Seen = true };
        return offer;
    }

    public int QuoteOffer(TalentVacancy job, TalentApplicant person, int marketWage)
    {
        int strongest = OffersForApplicant(person.Id).Where(o => o.VacancyId != job.Id && o.State == TalentOfferState.Ready)
            .Select(o => o.Salary).DefaultIfEmpty(0).Max();
        double expected = Math.Round(marketWage * (1 + (30 + 10 * (person.Rank / 3) - job.Attraction) / 200d));
        double relocation = CareerMobility.RelocationPremium(person.Region, EmployerRegion?.Invoke(job.Company), person.Rank);
        return (int)Math.Min(int.MaxValue, Math.Max(Math.Ceiling(expected * (1 + relocation)), strongest));
    }

    public bool AcceptCounter(int job, long id, int month)
    {
        int i = _offers.FindIndex(o => o.VacancyId == job && o.ApplicantId == id && o.Month == month && o.State == TalentOfferState.Counter);
        if (i < 0) return false;
        var offer = _offers[i];
        var accepted = offer with { Salary = offer.Counter, State = TalentOfferState.Ready };
        _offers[i] = accepted;
        if (_offersByApplicant != null) {
            var offers = _offersByApplicant[id];
            offers[offers.IndexOf(offer)] = accepted;
        }
        return true;
    }

    public void Withdraw(string company)
    {
        var jobs = _jobs.Where(j => j.Company == company).Select(j => j.Id).ToHashSet();
        if (jobs.Count > 0) RemoveOffers(o => jobs.Contains(o.VacancyId));
    }

    public void CancelJob(int id, string company)
    {
        if (_jobs.RemoveAll(j => j.Id == id && j.Company == company) > 0) RemoveOffers(o => o.VacancyId == id);
    }

    public void CloseOffers(int month, Func<TalentVacancy, TalentOffer, bool> authorize = null, bool nextWorkday = false,
        Func<TalentVacancy, decimal?> projectReserve = null)
    {
        if (_lastClose >= month) return;
        _lastClose = month;
        var jobs = _jobs.ToDictionary(j => j.Id);
        var close = _offers.Where(o => o.State == TalentOfferState.Ready && month - o.Month <= OfferMonths && jobs.ContainsKey(o.VacancyId))
            .OrderByDescending(o => OfferValue(o, jobs[o.VacancyId])).ThenByDescending(o => jobs[o.VacancyId].Attraction)
            .ThenBy(o => o.Month).ThenBy(o => o.VacancyId).ThenBy(o => o.ApplicantId).ToArray();
        foreach (var offer in close) {
            var job = jobs[offer.VacancyId];
            if (job.Remaining <= 0 || !_people.TryGetValue(offer.ApplicantId, out var person) ||
                !Eligible(job, person) || !CanJoin(person, job.Company, job.Domain, month) ||
                (authorize != null && !authorize(job, offer))) continue;
            RemoveApplicant(person.Id);
            jobs[job.Id] = job with { Remaining = job.Remaining - 1 };
            _pending.Add(new(job.Company, person with { Salary = offer.Salary, Seen = true },
                month + (nextWorkday ? 0 : 1), month, job.Automatic) { ProjectReserve = projectReserve?.Invoke(job), SigningBonus = job.SigningBonus });
            RecordWage(person.Domain, person.Rank, month, offer.Salary, offer.RegionalIndex);
        }
        _jobs.RemoveAll(j => j.TargetId != 0 || jobs[j.Id].Remaining == 0 || j.Temporary && month - j.Month >= OfferMonths);
        var remainingJobs = new HashSet<int>();
        for (int i = 0; i < _jobs.Count; i++) {
            _jobs[i] = jobs[_jobs[i].Id];
            remainingJobs.Add(_jobs[i].Id);
        }
        RemoveOffers(o => !_people.ContainsKey(o.ApplicantId) || !remainingJobs.Contains(o.VacancyId) || month - o.Month >= OfferMonths);
        foreach (var p in _people.Values.ToArray()) {
            if (month - p.LastOffer >= StaleMonths) RemoveApplicant(p.Id);
            else _people[p.Id] = Age(p, month);
        }
        if (_deals.RemoveAll(d => d.Month < month - 2) > 0) _medianWages.Clear();
    }

    private double OfferValue(TalentOffer offer, TalentVacancy job)
    {
        string origin = _people.GetValueOrDefault(offer.ApplicantId)?.Region;
        int rank = _people.GetValueOrDefault(offer.ApplicantId)?.Rank ?? 0;
        double relocation = CareerMobility.RelocationPremium(origin, EmployerRegion?.Invoke(job.Company), rank);
        return offer.Salary * (1 + (job.Attraction - 50) / 500d) / (1 + relocation);
    }

    internal TalentApplicant BeginCareerJob(string company, TalentApplicant person, int month)
    {
        string region = EmployerRegion?.Invoke(company) ?? person.Region;
        var career = person.Career ?? CareerExperience.Empty;
        return person with { Region = region, Career = (career with { OriginRegion = career.OriginRegion ?? person.Region }).Join(company, region, month) };
    }

    public void StartHires(int month, Func<TalentHire, bool> start, Func<TalentHire, TalentApplicant> prepare = null)
    {
        foreach (var hire in _pending.Where(h => h.StartMonth <= month).ToArray()) {
            if (start(hire)) {
                _pending.Remove(hire);
                if (hire.Company != Player) Employ(hire.Company, BeginCareerJob(hire.Company, prepare?.Invoke(hire) ?? hire.Person, month));
            }
            // Same three-month waiting window as the legacy signed-hire path.
            else if (month - hire.SignedMonth >= 3) {
                _pending.Remove(hire);
                AddReleased(hire.Person, month);
            }
        }
    }

    internal void RecordWage(TalentMarketDomain domain, int rank, int month, int wage, double regionalIndex)
    {
        _deals.Add(new(domain, rank, month, (int)Math.Min(int.MaxValue, Math.Round(wage / Math.Max(.01, regionalIndex)))));
        _medianWages.Remove((domain, rank));
    }

    public int? MedianWage(TalentMarketDomain domain, int rank, int month)
    {
        if (_medianWageMonth != month) {
            _medianWageMonth = month;
            _medianWages.Clear();
        }
        if (_medianWages.TryGetValue((domain, rank), out int? wage)) return wage;
        var samples = _deals.Where(d => d.Domain == domain && d.Rank == rank && d.Month >= month - 2 && d.Month <= month)
            .Select(d => d.NormalizedWage).OrderBy(w => w).ToArray();
        return _medianWages[(domain, rank)] = samples.Length == 0 ? null :
            (int)(((long)samples[(samples.Length - 1) / 2] + samples[samples.Length / 2]) / 2);
    }

    public static int SearchFee(int wage) => (int)Math.Min(int.MaxValue, Math.Round(wage * 12d * .08));
    public static int SuccessFee(int wage) => (int)Math.Min(int.MaxValue, Math.Round(wage * 12d * .17));
    public TalentSearch Search(string company, TalentMarketDomain domain, int rank, int month, int wage, Func<int, bool> pay)
    {
        if (rank is < SearchMinRank or > 20 || wage <= 0 || !pay(SearchFee(wage))) return null;
        var search = new TalentSearch(_nextOrder++, company, domain, rank, month + SearchMonths, wage);
        _searches.Add(search);
        return search;
    }

    public void CloseSearches(int month, IReadOnlyList<TalentApplicant> playerStaff = null)
    {
        for (int i = 0; i < _searches.Count; i++) {
            var search = _searches[i];
            if (search.Results != null || month < search.Due) continue;
            int count = search.Rank / 3 >= 5 ? 1 + (int)(Draw(search.Id, 510) % 2) : 3 + (int)(Draw(search.Id, 510) % 3);
            var employed = _staff.Where(s => s.Key != search.Company && !s.Key.StartsWith(Player + "/", StringComparison.Ordinal))
                .SelectMany(s => s.Value);
            if (search.Company != Player && playerStaff != null) employed = employed.Concat(playerStaff);
            _searches[i] = search with { Results = employed.Where(p => p.Domain == search.Domain && p.Rank == search.Rank)
                .OrderBy(p => Draw(p.Id, search.Id))
                .Take(count).Select(p => p.Id).ToArray() };
        }
    }

    public void DismissSearch(int id, string company) => _searches.RemoveAll(s => s.Id == id && s.Company == company);
    public IEnumerable<(string Company, TalentApplicant Person)> SearchResults(TalentSearch search) => _staff
        .Where(s => s.Key != search.Company).SelectMany(s => s.Value.Where(p => search.Results?.Contains(p.Id) == true)
            .Select(p => (s.Key, p)));

    public string Save() => JsonSerializer.Serialize(CaptureSnapshot());
    private static readonly JsonSerializerOptions RecruitmentWriteOptions = CreateRecruitmentWriteOptions();
    private static JsonSerializerOptions CreateRecruitmentWriteOptions()
    {
        var resolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type != typeof(TalentApplicant)) return;
            foreach (var field in info.Properties)
            {
                field.ShouldSerialize = field.Name switch
                {
                    nameof(TalentApplicant.NonCompeteUntil) or nameof(TalentApplicant.RaiseProtectedUntil) or nameof(TalentApplicant.ReviewSince) => static (_, value) => (int)value != -1,
                    nameof(TalentApplicant.Satisfaction) => static (_, value) => (float)value != 100f,
                    _ when field.PropertyType == typeof(int) => static (_, value) => (int)value != 0,
                    _ when field.PropertyType == typeof(bool) => static (_, value) => (bool)value,
                    _ => static (_, value) => value != null
                };
            }
        });
        return new JsonSerializerOptions { TypeInfoResolver = resolver };
    }
    internal void WriteSnapshot(System.IO.Stream output)
    {
        var snapshot = CaptureSnapshot();
#if DEBUG
        if (Environment.GetEnvironmentVariable("GDT_VERIFY_APPLICANTS") == "1")
        {
            static void Compare<T>(T original)
            {
                var compact = JsonSerializer.SerializeToUtf8Bytes(original, RecruitmentWriteOptions);
                var restored = JsonSerializer.Deserialize<T>(compact);
                if (!JsonSerializer.SerializeToUtf8Bytes(original).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(restored)))
                    throw new JsonException("Recruitment snapshot differs");
            }
            Compare(new TalentApplicant(1, null, TalentMarketDomain.Games, 0, 0, 0, 0, 0, TalentSource.Opening,
                Satisfaction: 0, NonCompeteUntil: 0, RaiseProtectedUntil: 0, ReviewSince: 0));
            Compare(snapshot);
            Godot.GD.Print("RECRUITMENT COMPACT PASS");
        }
#endif
        JsonSerializer.Serialize(output, snapshot, RecruitmentWriteOptions);
    }
    private Snapshot CaptureSnapshot()
    {
        var all = Applicants;
        return new Snapshot(_seed, _nextPerson, _nextOrder, _lastSupply, _lastClose,
            _monthlyFraction, _graduateFraction, _budgetYear, _annualSupply,
            all.Where(p => !p.Seen).GroupBy(p => (p.Arrival, p.Source, p.Region))
                .Select(g => new Cohort(g.Key.Arrival, g.Key.Source, g.Select(p => p.Id).ToArray(), g.Key.Region)).ToArray(),
            all.Where(p => p.Seen).ToArray(), _jobs.ToArray(), _offers.ToArray(), _pending.ToArray(),
            _staff.OrderBy(k => k.Key, StringComparer.Ordinal).SelectMany(k => k.Value.Select(p => new Employment(k.Key, p))).ToArray(),
            _deals.ToArray(), _searches.ToArray(), Filter, CampusDomain, CampusQuota, CampusWagePercent);
    }

    public static TalentMarket Load(string json) => RestoreSnapshot(JsonSerializer.Deserialize<Snapshot>(json));
    internal static TalentMarket LoadElement(JsonElement element) => RestoreSnapshot(element.Deserialize<Snapshot>());
    internal static TalentMarket LoadSection(System.IO.Stream section) => RestoreSnapshot(JsonSerializer.Deserialize<Snapshot>(section));
    private static TalentMarket RestoreSnapshot(Snapshot s)
    {
        if (s == null) throw new JsonException("Missing recruitment market");
        if (s.NextPerson < 1 || s.NextOrder < 1 || s.LastSupply < -1 || s.LastClose < -1 ||
            s.Hidden == null || s.Visible == null || s.Jobs == null || s.Offers == null || s.Pending == null ||
            s.Staff == null || s.Deals == null || s.Searches == null || s.Filter == null)
            throw new JsonException("Invalid recruitment market");
        var market = new TalentMarket(s.Seed) { _nextPerson = s.NextPerson, _nextOrder = s.NextOrder,
            _lastSupply = s.LastSupply, _lastClose = s.LastClose, _monthlyFraction = s.MonthlyFraction,
            _graduateFraction = s.GraduateFraction, _budgetYear = s.BudgetYear, _annualSupply = s.AnnualSupply,
            Filter = s.Filter, CampusDomain = s.CampusDomain,
            CampusQuota = s.CampusQuota, CampusWagePercent = s.CampusWagePercent };
        int peopleCount = s.Visible.Length;
        foreach (var cohort in s.Hidden) peopleCount = checked(peopleCount + cohort.Seeds.Length);
        market._people.EnsureCapacity(peopleCount);
        var identities = new HashSet<long>(checked(peopleCount + s.Pending.Length + s.Staff.Length));
        void ValidatePerson(TalentApplicant person)
        {
            if (person == null || person.Id <= 0 || person.Id >= s.NextPerson || !identities.Add(person.Id) ||
                !CareerMobility.ValidRegion(person.Region)) throw new JsonException("Invalid or duplicate recruitment identity");
            person.Career?.Validate();
        }
        foreach (var row in s.Hidden) foreach (long id in row.Seeds) {
            var person = market.Generate(id, row.Arrival, row.Source, row.Region);
            ValidatePerson(person);
            for (int month = row.Arrival + 6; month <= s.LastClose; month += 6) person = market.Age(person, month);
            if (!market._people.TryAdd(id, person)) throw new JsonException("Duplicate recruitment seed");
        }
        foreach (var row in s.Visible) {
            ValidatePerson(row);
            market._people.Add(row.Id, row);
        }
        if (s.Jobs.Any(j => j.SigningBonus < 0 || j.SigningBonus > 0 && (j.Company != Player || j.TargetId <= 0 || j.SigningBonus > j.WageCap)))
            throw new JsonException("Invalid bid bonus");
        market._jobs.AddRange(s.Jobs);
        market._offers.AddRange(s.Offers);
        foreach (var row in s.Pending) {
            ValidatePerson(row?.Person);
            if (row.SigningBonus < 0 || row.SigningBonus > 0 && (row.Company != Player || row.SigningBonus > row.Person.Salary))
                throw new JsonException("Invalid signing bonus");
            if (row.ProjectReserve.HasValue && (row.ProjectReserve.Value < 0 || row.Company == Player ||
                !Enum.IsDefined(row.Person.Domain) || row.Person.Domain == TalentMarketDomain.Games))
                throw new JsonException("Invalid recruitment project reserve");
            market._pending.Add(row);
        }
        foreach (var row in s.Staff) {
            ValidatePerson(row?.Person);
            market.Employ(row.Company, row.Person);
        }
        market._deals.AddRange(s.Deals);
        market._searches.AddRange(s.Searches);
        return market;
    }
}
