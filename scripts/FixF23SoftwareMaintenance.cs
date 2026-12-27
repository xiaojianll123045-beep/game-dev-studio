using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private bool RivalSoftwareMaintaining(string companyId) => _rivalProductResearch.SoftwareLibrary.Any(product =>
        product.CompanyId == companyId && product.Release.MaintenanceDue > 0);

    private static HashSet<string> RankResearchStudios(IEnumerable<(string Id, int Staff)> candidates, int limit = 100)
    {
        var source = candidates.ToArray();
        var rows = new DmExposureDecision.Partner[source.Length];
        bool ordered = true;
        for (int i = 1; i < source.Length; i++)
            if (string.CompareOrdinal(source[i-1].Id, source[i].Id) > 0) { ordered = false; break; }
        if (!ordered) Array.Sort(source, (a,b) => string.CompareOrdinal(a.Id,b.Id));
        for (int i = 0; i < rows.Length; i++)
            rows[i] = new() { Priority = source[i].Staff, Id = i, Index = i };
        var rank = DmExposureDecision.Rank;
        if (rank == null) return source.OrderByDescending(p => p.Staff).ThenBy(p => p.Id, StringComparer.Ordinal)
            .Take(limit).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        int count = rows.Length == 0 ? 0 : rank(ref rows[0], rows.Length, limit);
        if (count != Math.Min(rows.Length, limit)) throw new InvalidOperationException("Research rank count");
        var result = new HashSet<string>(count, StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
            if (!result.Add(source[rows[i].Index].Id)) throw new InvalidOperationException("Duplicate research rank");
        return result;
    }
#if DEBUG
    internal static void CheckResearchPromotion()
    {
        var pool = Enumerable.Range(0, 99100).Select(i => (Id: i.ToString("D5", System.Globalization.CultureInfo.InvariantCulture), Staff: 99100 - i)).ToArray();
        var first = RankResearchStudios(pool);
        pool[100].Staff = 99101;
        var next = RankResearchStudios(pool.Reverse());
        if (first.Count != 100 || next.Count != 100 || first.Contains("00100") || !next.Contains("00100") ||
            !first.Contains("00099") || next.Contains("00099") || !next.SetEquals(RankResearchStudios(pool)))
            throw new InvalidOperationException("Research tier exchange failed");
        pool[100].Staff = pool[99].Staff;
        if (!RankResearchStudios(pool.Reverse()).SetEquals(first)) throw new InvalidOperationException("Research rank tie");
        var extended = pool.Append(("extra", 0)).ToArray();
        var active = RankResearchStudios(extended, 99100);
        extended[^1] = ("extra", 2);
        var promoted = RankResearchStudios(extended.Reverse(), 99100);
        if (active.Count != 99100 || active.Contains("extra") || !promoted.Contains("extra") || promoted.Contains("99099"))
            throw new InvalidOperationException("Background boundary mismatch");
        Godot.GD.Print("RESEARCH TIER PASS full=100 simple=99000 promotion=1 demotion=1 tie=stable backgroundExchange=1");
    }
#endif
    private HashSet<string> _researchLeaders;
    private HashSet<string> _researchEligible;
    private int _researchLeaderMonth;
    private object _researchLeaderCareer;
    private HashSet<string> DetailedPlanningStudios(IReadOnlyDictionary<string, AIStudio> studios)
    {
        if (_researchLeaders != null && _researchLeaderMonth == GameMonth && ReferenceEquals(_researchLeaderCareer, Industry))
            return _researchLeaders;
        var candidates = studios.Where(p => p.Value.IsOperating && p.Key != ProductResearchCompany)
            .Select(p => (Id: p.Key, Staff: p.Value.EmployeeCount)).ToArray();
        var next = RankResearchStudios(candidates);
        _researchEligible = candidates.Length > 99100 ? RankResearchStudios(candidates, 99100) : null;
        _researchLeaderMonth = GameMonth;
        _researchLeaderCareer = Industry;
#if DEBUG
        Godot.GD.Print($"AI TIER month={GameMonth} full={next.Count} simple={Math.Min(99100, candidates.Length)-next.Count} background={Math.Max(0, candidates.Length-99100)}");
#endif
        return _researchLeaders = next;
    }
    private bool CanPlanResearch(string id) => id != ProductResearchCompany && (_researchEligible == null || _researchEligible.Contains(id));
#if DEBUG
    private long _growthSystems, _growthValue, _growthQuotes, _growthCatalog, _growthTicks, _growthPortfolio;
#endif
    private void PlanRivalSoftwareMaintenance(IReadOnlyDictionary<string, AIStudio> studios)
    {
        var detailed = DetailedPlanningStudios(studios);
#if DEBUG
        _growthSystems = _growthValue = _growthQuotes = _growthCatalog = _growthTicks = _growthPortfolio = 0;
        int full = 0, rotating = 0, deferred = 0;
#endif
        var sharedPorts = new PortMarket { Leaders = detailed };
        var busy = _rivalProductResearch.Active.Where(p => p.Kind == RivalProductKind.Software)
            .Select(p => p.CompanyId).ToHashSet(StringComparer.Ordinal);
        foreach (var group in _rivalProductResearch.SoftwareLibrary.GroupBy(product => product.CompanyId))
        {
            string companyId = group.Key;
            if (!studios.TryGetValue(companyId, out var studio) || !studio.IsOperating || CourtFrozen(studio.Name) ||
                PopulationCompany(studio.Name)?.InRestructuring == true) continue;
            if ((ControlsCorporateStudio(studio) || FindRivalFirm(studio.Name) is { Parent.Length: > 0 }) &&
                !TechDepartmentActive(studio, EmpireKind.Software)) continue;
            if (busy.Contains(companyId)) continue;
            var team = RivalResearchRoster(studio, TalentMarketDomain.Software).Where(p => F19Work(p).Course == null).ToArray();
            if (team.Length == 0) continue;
            var releases = group.Select(product => product.Release).ToArray();
            bool tester = team.Any(worker => worker.Ability >= 60);
            if (releases.Any(release => release.MaintenanceDue > 0)) continue;
            bool considerPort = CanPlanResearch(companyId);
#if DEBUG
            _growthPortfolio += releases.Length;
            if (detailed.Contains(companyId)) full++; else if (considerPort) rotating++; else deferred++;
#endif
            foreach (var release in releases.Where(release => !release.ProductLine.Retired).OrderByDescending(release => release.Active))
                if (PlanRivalSoftwareMaintenance(studio, companyId, releases, release, team, tester, considerPort, sharedPorts, studios)) break;
        }
#if DEBUG
        if (detailed != null) Godot.GD.Print($"AI PORT month={GameMonth} detailed={detailed.Count} eligibleFull={full} rotating={rotating} deferred={deferred}");
        if (detailed != null) Godot.GD.Print($"GROWTH month={GameMonth} releases={_growthPortfolio} quotes={_growthQuotes} catalogRows={_growthCatalog} systems={_growthSystems} values={_growthValue} valueMs={1000.0*_growthTicks/System.Diagnostics.Stopwatch.Frequency:F1} auctions={Court.Auctions.Count}");
#endif
    }

    private bool PlanRivalSoftwareMaintenance(AIStudio studio, string companyId, SoftwareRelease[] releases,
        SoftwareRelease release, TalentApplicant[] team, bool tester, bool considerPort, PortMarket sharedPorts, IReadOnlyDictionary<string, AIStudio> studios)
    {
        var line = release.ProductLine;
        var plan = release.Plan;
        var rules = FixF23DecisionRules.Current;
        var category = (SoftwareCategory)plan.Genre;
        int threshold = SoftwareProductLine.MajorThreshold(category);
        int age = GameMonth - Math.Max(line.LaunchMonth, line.LastMajorMonth);
        int rating = Math.Clamp((SoftwareMarket.Rating(plan) + release.Rating) / 2, 0, 100);
        int upgradePrice = plan.Mode == SoftwareMode.Buyout ? (int)Math.Round(plan.Price * rules.SoftwareUpgradePriceRatio) : 0;
        int publicationMonth = checked(GameMonth + 1);
        if (age >= rules.SoftwareUpgradeInterval &&
            SoftwareProductLine.CanPublishMajorVersion(release, publicationMonth, upgradePrice, threshold, .35, rating))
        {
            if (B03PrepareSoftwareUpdate(release, major: true, studio) &&
                SoftwareProductLine.PublishMajorVersion(release, publicationMonth, upgradePrice, threshold, .35, rating))
                studio.Reputation = (int)Math.Clamp(studio.Reputation + (rating - 50) * .3f, 10, 100);
            return true;
        }

        var port = considerPort ? QuoteRivalSoftwarePort(studio, companyId, release, team, sharedPorts, studios) : null;
        if (port != null && PrepareRivalSoftware(studio, companyId, port.DeploymentPlan) &&
            port.Cost <= RivalResearchAvailableCash(studio) &&
            SoftwareProductLine.TrySchedule(releases, release, SoftwareUpdate.AdaptSystem, BusinessDay, port.Days, new(System: port.System), false))
        {
            if (TrySpendRivalResearch(studio, port.Cost, "software-port/" + plan.DesktopId))
            {
                ReserveSoftwareMaintenanceWork(release, port.Days);
                return true;
            }
            release.ProductLine.Work = null;
            release.Maintenance = SoftwareUpdate.None;
            release.MaintenanceDue = 0;
        }

        if (age >= rules.SoftwareUpgradeInterval && release.Active <= 0 &&
            !line.Contracts.Any(contract => contract.Status == SoftwareContractStatus.Active) &&
            line.SupportedSystems.All(target => OsProjects.FindProduct(target.SystemId)?.FindVersion(target.MajorVersion)?.SupportEndedMonth != null) &&
            SoftwareProductLine.StopMaintenance(release, BusinessDay))
        {
            studio.Reputation = Math.Max(10, studio.Reputation - 3);
            return true;
        }

        if (release.Active <= 0 || line.ContentUpdates >= threshold ||
            age < (line.ContentUpdates + 1) * rules.SoftwareUpgradeInterval / threshold) return false;
        int days = SoftwareMaintenanceDays(SoftwareUpdate.Content, tester, WorldTechnology.CanUse(companyId, "multithread"));
        // One signed software specialist works the update. Payroll for that seat is already booked by the company.
        decimal labor = team[0].Salary * (decimal)days / _calendar.MonthLength(GameMonth);
        if (RivalResearchAvailableCash(studio) < labor ||
            !SoftwareProductLine.TrySchedule(releases, release, SoftwareUpdate.Content, BusinessDay, days, null, false)) return false;
        ReserveSoftwareMaintenanceWork(release, days);
        return true;
    }

    private sealed record RivalSoftwarePort(SoftwareSystemSupport System, int Days, long Cost, SoftwareProject DeploymentPlan, double Value);

    private sealed class PortMarket
    {
        internal SoftwareRelease[] Catalog;
        internal HashSet<string> Leaders;
        internal string[] All, Player, Vector;
        internal int Salt;
    }

    private static IEnumerable<string> DrawPorts(string[] vector, string company, int salt)
    {
        if (vector.Length == 0) yield break;
        uint key = SharedRivalPoolKey(company, salt);
        for (int i = 0; i < 6; i++)
        {
            key = unchecked(key * 1664525u + 1013904223u);
            yield return vector[(int)(((ulong)key * (uint)vector.Length) >> 32)];
        }
    }
#if DEBUG
    internal static void CheckPortDraws()
    {
        var vector = Enumerable.Range(0, 64).Select(i => i.ToString()).ToArray();
        var first = DrawPorts(vector, "alpha", 701).ToArray();
        if (first.Length != 6 || !first.SequenceEqual(DrawPorts(vector, "alpha", 701)) ||
            first.SequenceEqual(DrawPorts(vector, "beta", 701)) || first.SequenceEqual(DrawPorts(vector, "alpha", 702)) ||
            DrawPorts([], "alpha", 701).Any()) throw new InvalidOperationException("Port draw mismatch");
        Godot.GD.Print("PORT DRAW PASS replay=1 company=1 month=1 empty=1");
    }
#endif
    private RivalSoftwarePort QuoteRivalSoftwarePort(AIStudio studio, string companyId, SoftwareRelease release, TalentApplicant[] team, PortMarket market, IReadOnlyDictionary<string, AIStudio> studios)
    {
        var plan = release.Plan;
        var line = release.ProductLine;
        var tech = new WizardTechnology(this, companyId, previewDeployment: true);
        var languages = plan.ProductLine.ReserveLanguageIds.Prepend(plan.ProductLine.LanguageId).Distinct(StringComparer.Ordinal);
        var size = new AdaptationProjectSize(Enumerable.Range(0, 3).Average(stage => SoftwareProductLine.BaseProjectDays(plan, stage)) / 30,
            team.Length, AdaptationProductKind.Software);
        decimal cash = RivalResearchAvailableCash(studio);
        decimal monthlyWage = team.Average(person => (decimal)person.Salary);
        var portfolio = market.Catalog ??= SoftwareMarketCatalog().Select(item => item.Release).Where(item => !item.ProductLine.Retired).ToArray();
        if (market.All == null)
        {
            ulong seed = ReplayStreams?.Seed ?? 0UL;
            int salt = unchecked(GameMonth ^ (int)seed ^ (int)(seed >> 32));
            var available = tech.GameTargetIds().Distinct(StringComparer.Ordinal).ToArray();
            var sample = available.OrderBy(id => SharedRivalPoolKey(id, salt)).ThenBy(id => id, StringComparer.Ordinal)
                .Take(64).ToHashSet(StringComparer.Ordinal);
            market.All = available.Where(id => sample.Contains(id) || !TechAvailability.IsSystemAvailable(id) ||
                TechAvailability.GetSystemPublisher(id) == PlayerTechCompany || TechAvailability.GetSystemPublisher(id) == ProductResearchCompany ||
                TechHistoryCatalog.Current.FindSystem(id) != null).ToArray();
            market.Salt = salt;
            market.Player = market.All.Where(id => TechAvailability.IsSystemAvailable(id) &&
                (TechAvailability.GetSystemPublisher(id) == PlayerTechCompany || TechAvailability.GetSystemPublisher(id) == ProductResearchCompany)).ToArray();
            var coverage = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var product in portfolio)
                foreach (var route in product.ProductLine.SupportedSystems)
                    coverage[route.SystemId] = coverage.GetValueOrDefault(route.SystemId) + 1;
            market.Vector = market.All.SelectMany(id => Enumerable.Repeat(id, 1 + Math.Min(7, coverage.GetValueOrDefault(id)))).ToArray();
        }
        IEnumerable<string> sharedPorts = market.Leaders.Contains(companyId) ? market.All
            : market.Player.Concat(DrawPorts(market.Vector, companyId, market.Salt));
        var candidates = sharedPorts.Concat(TechAvailability.DeployedSystemsBy(companyId).Where(TechAvailability.IsSystemAvailable))
            .Distinct(StringComparer.Ordinal).ToArray();
        RivalSoftwarePort best = null;
#if DEBUG
        _growthQuotes++; _growthCatalog += portfolio.Length;
#endif
        foreach (var row in languages.SelectMany(language => tech.PortSystems(language, plan.ProductLine.EngineId, candidates))
            .Where(row => row.Enabled).DistinctBy(row => row.Id))
        {
#if DEBUG
            _growthSystems++;
#endif
            int major = OsProjects.FindProduct(row.Id)?.LatestVersion?.Major ?? 0;
            if (line.Supports(row.Id, major)) continue;
            var system = B05PreviewSoftwareDeployment(companyId, new(row.Id, major), SoftwareTrainingPayroll(studio), cash, studio);
            if (!system.CanDeploy) continue;
            var target = new SoftwareAdaptationTarget(row.AdaptationTarget, major, 0);
            var port = QuoteReleasedSoftwarePort(release, null, target, size, LanguageResearchNumbers.PersonMonthCost(monthlyWage),
                vendor: studio);
            if (port.Days <= 0 || port.Cost + system.Cost > cash) continue;
#if DEBUG
            _growthValue++; long growthStart = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            double net = RivalSoftwareRouteValue(studio, release, row.Id, major, CalendarYearAt(GameMonth), portfolio, port.Cost + system.Cost);
#if DEBUG
            _growthTicks += System.Diagnostics.Stopwatch.GetTimestamp() - growthStart;
#endif
            if (net <= 0 || best != null && best.Value >= net) continue;
            var deployment = new SoftwareProject { ProductLine = new() { LanguageId = port.Route.DevelopmentLanguageId, Targets = new() { port.Route } } };
            best = new(port.Route, port.Days, port.Cost, deployment, net);
        }
        return best;
    }
}
